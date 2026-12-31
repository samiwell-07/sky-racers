using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace SkyRacers.Core;

/// <summary>
/// The room, run inside the host's own game (server/relay.mjs). It keeps the list of pilots and the score and passes on
/// what they say; the host's game connects to it like everyone else. Works on its own threads.
/// </summary>
public sealed class GameHost : IDisposable
{
    private sealed class Seat
    {
        public required TcpClient Socket;
        public RoomPlayer Player = new();
        public bool Joined;
        public long Heard = Environment.TickCount64;
        /// <summary>One slow friend must not make the others wait.</summary>
        public readonly Channel<byte[]> Out = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });
        public int Waiting;
    }

    private readonly TcpListener listener;
    private readonly CancellationTokenSource stop = new();
    private readonly object door = new();
    private readonly List<Seat> seats = new();
    private readonly Timer watch;
    private readonly string key;
    private RoomSettings settings;
    private RoomPhase phase;
    private int nextId = 1, round, hostId, winner;
    private long loadingSince;
    private bool hasCourse;

    /// <param name="hostKey">Known only to the host's own game: whoever says it is in charge of the room.</param>
    /// <param name="port">0 = any free one.</param>
    public GameHost(RoomSettings settings, string hostKey, int port = NetRules.Port)
    {
        this.settings = settings.Checked();
        key = hostKey;
        listener = Open(port);
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = Accept();
        watch = new Timer(_ => Watch(), null, 1000, 1000);
    }

    public int Port { get; }
    public string Id { get; } = Guid.NewGuid().ToString("N");

    /// <summary>For the list of games on the same network.</summary>
    public FoundRoom Summary
    {
        get { lock (door) return new FoundRoom(Id, settings.Name, settings.Mode, seats.Count(s => s.Joined), settings.MaxPlayers, phase != RoomPhase.Lobby, NetRules.Version, Port); }
    }

    /// <summary>The usual port, or one of the next if another game has it.</summary>
    private static TcpListener Open(int port)
    {
        for (int i = 0; ; i++)
        {
            var l = new TcpListener(IPAddress.Any, port == 0 ? 0 : port + i) { ExclusiveAddressUse = true };
            try
            {
                l.Start(16);
                return l;
            }
            catch (SocketException) when (port != 0 && i < NetRules.Ports - 1) { }
        }
    }

    private async Task Accept()
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient socket;
            try
            {
                socket = await listener.AcceptTcpClientAsync(stop.Token).ConfigureAwait(false);
            }
            catch (SocketException) when (!stop.IsCancellationRequested) { continue; }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException or InvalidOperationException) { return; }
            socket.NoDelay = true;
            var seat = new Seat { Socket = socket };
            lock (door)
            {
                // Twice the room is enough for everyone who is still saying hello.
                if (seats.Count >= NetRules.MaxPlayers * 2)
                {
                    socket.Dispose();
                    continue;
                }
                seats.Add(seat);
            }
            _ = Listen(seat);
            _ = Speak(seat);
        }
    }

    private async Task Listen(Seat seat)
    {
        try
        {
            NetworkStream stream = seat.Socket.GetStream();
            while (true)
            {
                var (tag, content) = await Wire.Read(stream, stop.Token).ConfigureAwait(false);
                Interlocked.Exchange(ref seat.Heard, Environment.TickCount64);
                lock (door)
                {
                    if (!Handle(seat, tag, content)) break;
                }
            }
        }
        // The connection ended, or a stranger sent nonsense of whatever kind: he is out, and the room goes on.
        catch (Exception) { }
        Leave(seat);
    }

    private async Task Speak(Seat seat)
    {
        try
        {
            NetworkStream stream = seat.Socket.GetStream();
            await foreach (byte[] m in seat.Out.Reader.ReadAllAsync(stop.Token).ConfigureAwait(false))
            {
                Interlocked.Decrement(ref seat.Waiting);
                await stream.WriteAsync(m, stop.Token).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException or InvalidOperationException) { }
        seat.Socket.Dispose();
    }

    private static void Send(Seat seat, byte[] message, bool important = true)
    {
        // Old positions are worthless: a pilot who cannot keep up skips some.
        if (!important && seat.Waiting > 60) return;
        if (seat.Out.Writer.TryWrite(message)) Interlocked.Increment(ref seat.Waiting);
    }

    private void SendAll(byte[] message, Seat? except = null, bool important = true)
    {
        foreach (Seat s in seats) if (s.Joined && s != except) Send(s, message, important);
    }

    private void Tell() => SendAll(Wire.PackJson(Tag.Room, new RoomState
    {
        Host = hostId, Phase = phase, Round = round, Settings = settings, Winner = winner, Players = seats.Where(s => s.Joined).Select(s => s.Player).ToArray(),
    }));

    private void Leave(Seat seat)
    {
        lock (door)
        {
            if (!seats.Remove(seat)) return;
            seat.Out.Writer.TryComplete();
            if (!seat.Joined) return;
            if (seat.Player.Id == hostId) hostId = 0;
            Fewer(seat.Player.Playing);
            Tell();
        }
    }

    /// <summary>After someone stopped flying: nobody may wait for him.</summary>
    private void Fewer(bool played)
    {
        if (phase == RoomPhase.Lobby || !played) return;
        var left = seats.Where(s => s.Joined && s.Player.Playing).ToList();
        if (left.Count == 0) EndRound();
        else if (settings.Mode == GameMode.Dogfight && winner == 0 && left.Count == 1) winner = left[0].Player.Id;
        StartIfLoaded();
    }

    private void Watch()
    {
        lock (door)
        {
            long now = Environment.TickCount64;
            foreach (Seat s in seats) if (now - Interlocked.Read(ref s.Heard) > (s.Joined ? NetRules.Silence : 5) * 1000) s.Socket.Dispose();
            StartIfLoaded();
        }
    }

    /// <summary>False ends the connection.</summary>
    private bool Handle(Seat seat, Tag tag, byte[] content)
    {
        if (!seat.Joined) return tag == Tag.Hello && Welcome(seat, content);
        bool host = seat.Player.Id == hostId;
        switch (tag)
        {
            case Tag.Ping when content.Length <= 16:
                Send(seat, Wire.Pack(Tag.Pong, w => w.Write(content)));
                break;
            case Tag.Profile:
                seat.Player = Introduce(seat.Player, Wire.ReadJson<Greeting>(content));
                Tell();
                break;
            case Tag.Ready when content.Length > 0:
                seat.Player = seat.Player with { Ready = content[0] != 0 };
                if (content[0] != 0) JoinFlight(seat);
                Tell();
                break;
            case Tag.Settings when host && phase == RoomPhase.Lobby:
                RoomSettings next = Wire.ReadJson<RoomSettings>(content).Checked();
                settings = next with { MaxPlayers = Math.Max(next.MaxPlayers, seats.Count(s => s.Joined)) };
                Tell();
                break;
            case Tag.Kick when host && content.Length > 0 && content[0] != hostId:
                if (seats.Find(s => s.Joined && s.Player.Id == content[0]) is { } gone)
                {
                    Send(gone, Wire.PackJson(Tag.Closed, "The host asked you to leave."));
                    gone.Out.Writer.TryComplete();
                }
                break;
            case Tag.Begin when host && phase == RoomPhase.Lobby:
                Begin();
                break;
            case Tag.Back when host && phase != RoomPhase.Lobby:
                EndRound();
                Tell();
                break;
            case Tag.Back when seat.Player.Playing:
                // Back to the room alone, while the others fly on.
                seat.Player = seat.Player with { Playing = false, Loaded = false, Ready = false };
                Fewer(true);
                Tell();
                break;
            case Tag.Loaded:
                Loaded(seat);
                break;
            case Tag.Course when host && phase == RoomPhase.Loading:
                hasCourse = true;
                SendAll(Wire.Pack(Tag.Course, w => w.Write(content)));
                StartIfLoaded();
                break;
            case Tag.Progress when phase == RoomPhase.Playing && seat.Player is { Playing: true, Finish: null }:
                RaceReport r = Wire.ReadJson<RaceReport>(content);
                if (!double.IsFinite(r.Penalties) || r.Finish is { } f && !(f > 0 && f < 36000)) return false;
                seat.Player = seat.Player with { Gates = Math.Clamp(r.Gates, 0, 1000), Penalties = Math.Clamp(r.Penalties, 0, 3600), Finish = r.Finish };
                Tell();
                break;
            case Tag.Pose when seat.Player.Playing:
                // Read and written again, so that only sound poses under his own number go out.
                SendAll(Wire.Pack(seat.Player.Id, Wire.ReadPose(content).Pose), seat, false);
                break;
            case Tag.Combat when seat.Player.Playing && settings.Mode == GameMode.Dogfight && phase == RoomPhase.Playing:
                CombatMessage m = Wire.ReadCombat(content).Message;
                SendAll(Wire.Pack(seat.Player.Id, m), seat);
                if (m.Kind == CombatKind.Destroyed) Count(seat, m.Target);
                break;
        }
        return true;
    }

    private static RoomPlayer Introduce(RoomPlayer p, Greeting g) => p with
    {
        Name = NetRules.CleanName(g.Name, 16, "Pilot"), Jet = JetCatalog.Get(g.Jet ?? "").Id, Look = g.Look is { Length: <= 300 } look ? look : "",
    };

    private bool Welcome(Seat seat, byte[] content)
    {
        int n = content[0];
        bool isHost = hostId == 0 && Encoding.UTF8.GetString(content, 1, n) == key;
        Greeting g = Wire.ReadJson<Greeting>(content.AsSpan(1 + n));
        string? no = g.Version < NetRules.Version ? "Your game is older than the host's. Get the newest version."
            : g.Version > NetRules.Version ? "The host's game is older than yours. The host needs the newest version."
            : !isHost && seats.Count(s => s.Joined) >= settings.MaxPlayers ? "This room is full." : null;
        if (no is not null)
        {
            // Speak() hangs up once the answer has gone out.
            Send(seat, Wire.PackJson(Tag.Refused, no));
            seat.Out.Writer.TryComplete();
            return true;
        }
        seat.Joined = true;
        seat.Player = Introduce(new RoomPlayer { Id = nextId++ }, g);
        if (isHost) hostId = seat.Player.Id;
        Send(seat, Wire.Pack(Tag.Welcome, w => w.Write((byte)seat.Player.Id)));
        JoinFlight(seat);
        Tell();
        return true;
    }

    /// <summary>A free flight is open to everyone at any time.</summary>
    private void JoinFlight(Seat seat)
    {
        if (settings.Mode != GameMode.Free || phase == RoomPhase.Lobby || seat.Player.Playing) return;
        int slot = Enumerable.Range(0, NetRules.MaxPlayers).First(i => !seats.Any(s => s.Player.Playing && s.Player.Slot == i));
        seat.Player = seat.Player with { Playing = true, Loaded = false, Slot = slot };
    }

    private void Begin()
    {
        var all = seats.Where(s => s.Joined).ToList();
        if (settings.Mode == GameMode.Dogfight && all.Count is < DogfightRules.MinPlayers or > DogfightRules.MaxPlayers) return;
        if (all.Any(s => s.Player.Id != hostId && !s.Player.Ready)) return;
        for (int i = 0; i < all.Count; i++) all[i].Player = all[i].Player with { Playing = true, Loaded = false, Slot = i, Kills = 0, Deaths = 0, Gates = 0, Penalties = 0, Finish = null };
        (phase, winner, hasCourse, loadingSince) = (RoomPhase.Loading, 0, false, Environment.TickCount64);
        round++;
        Tell();
    }

    private void Loaded(Seat seat)
    {
        if (!seat.Player.Playing || seat.Player.Loaded) return;
        seat.Player = seat.Player with { Loaded = true };
        // Someone who joined a free flight later starts on his own.
        if (phase == RoomPhase.Playing) Send(seat, Wire.Pack(Tag.Go, w => w.Write(0.0)));
        StartIfLoaded();
        Tell();
    }

    private void StartIfLoaded()
    {
        if (phase != RoomPhase.Loading || settings.Mode == GameMode.Race && !hasCourse) return;
        var playing = seats.Where(s => s.Joined && s.Player.Playing).ToList();
        // After three minutes the others stop waiting for a very slow computer.
        bool late = Environment.TickCount64 - loadingSince > 180_000 && playing.Any(s => s.Player.Loaded);
        if (playing.Count == 0 || !late && playing.Any(s => !s.Player.Loaded)) return;
        phase = RoomPhase.Playing;
        double countdown = settings.Mode == GameMode.Free ? 0 : NetRules.Countdown;
        SendAll(Wire.Pack(Tag.Go, w => w.Write(countdown)));
        Tell();
    }

    private void Count(Seat victim, int by)
    {
        if (winner != 0) return;
        victim.Player = victim.Player with { Deaths = victim.Player.Deaths + 1 };
        if (seats.Find(s => s.Joined && s.Player.Playing && s.Player.Id == by && s != victim) is { } killer)
        {
            killer.Player = killer.Player with { Kills = killer.Player.Kills + 1 };
            if (killer.Player.Kills >= settings.KillsToWin) winner = by;
        }
        Tell();
    }

    private void EndRound()
    {
        phase = RoomPhase.Lobby;
        foreach (Seat s in seats) s.Player = s.Player with { Playing = false, Loaded = false, Ready = false };
    }

    public void Dispose()
    {
        if (stop.IsCancellationRequested) return;
        watch.Dispose();
        lock (door)
        {
            foreach (Seat s in seats)
            {
                if (s.Joined) Send(s, Wire.PackJson(Tag.Closed, "The host closed the room."));
                s.Out.Writer.TryComplete();
            }
        }
        // A moment for the goodbye to go out.
        stop.CancelAfter(400);
        listener.Stop();
    }
}
