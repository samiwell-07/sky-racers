using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace SkyRacers.Core;

public enum Link { Connecting, Open, Ended }

/// <summary>One game's connection to a room. Everything arrives in Update(), on the caller's own thread.</summary>
public sealed class GameClient : IDisposable
{
    private const string NoAnswer = "Nobody answers there. Is the room still open?", Lost = "The connection was lost.";
    private readonly CancellationTokenSource stop = new();
    private readonly ConcurrentQueue<(Tag Tag, byte[] Content)> arrived = new();
    private readonly Channel<byte[]> leaving = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });
    private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    private readonly Timer pulse;
    private TcpClient? socket;
    private volatile string? failure;
    private long heard = Environment.TickCount64;

    public GameClient(IPEndPoint address, Greeting hello, string hostKey = "")
    {
        _ = Run(address, hello, hostKey);
        // Sent from a thread of its own, so that a computer that is busy building a world does not look dead.
        pulse = new Timer(_ => Beat(), null, 500, 1000);
    }

    public Link Link { get; private set; } = Link.Connecting;
    /// <summary>Why it ended, in words for the player.</summary>
    public string Reason { get; private set; } = "";
    public int Me { get; private set; }
    public RoomState Room { get; private set; } = new();
    public RoomPlayer? Self => Room.Find(Me);
    public bool IsHost => Me != 0 && Room.Host == Me;
    /// <summary>There and back (s).</summary>
    public double RoundTrip { get; private set; }
    /// <summary>This game's clock, for positions.</summary>
    public double Now => clock.Elapsed.TotalSeconds;

    public event Action? RoomChanged;
    /// <summary>Everyone has loaded; the number is the countdown in seconds.</summary>
    public event Action<double>? Go;
    public event Action<CourseDef>? CourseCame;
    public event Action<int, Pose>? Moved;
    public event Action<int, CombatMessage>? Fought;

    private async Task Run(IPEndPoint address, Greeting hello, string hostKey)
    {
        try
        {
            socket = new TcpClient { NoDelay = true };
            using (var patience = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
            {
                patience.CancelAfter(8000);
                await socket.ConnectAsync(address, patience.Token).ConfigureAwait(false);
            }
            NetworkStream stream = socket.GetStream();
            byte[] key = Encoding.UTF8.GetBytes(hostKey);
            await stream.WriteAsync(Wire.Pack(Tag.Hello, w =>
            {
                w.Write((byte)key.Length);
                w.Write(key);
                w.Write(Wire.Bytes(hello));
            }), stop.Token).ConfigureAwait(false);
            _ = Speak(stream);
            while (true)
            {
                arrived.Enqueue(await Wire.Read(stream, stop.Token).ConfigureAwait(false));
                Interlocked.Exchange(ref heard, Environment.TickCount64);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException) { failure ??= NoAnswer; }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidDataException or InvalidOperationException) { failure ??= Lost; }
    }

    private async Task Speak(NetworkStream stream)
    {
        try
        {
            await foreach (byte[] m in leaving.Reader.ReadAllAsync(stop.Token).ConfigureAwait(false)) await stream.WriteAsync(m, stop.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException or InvalidOperationException) { }
    }

    private void Beat()
    {
        if (stop.IsCancellationRequested) return;
        Send(Wire.Pack(Tag.Ping, w => w.Write(Now)));
        if (Environment.TickCount64 - Interlocked.Read(ref heard) <= NetRules.Silence * 1000) return;
        failure ??= Lost;
        socket?.Dispose();
    }

    private void Send(byte[] message) => leaving.Writer.TryWrite(message);

    public void SendProfile(Greeting g) => Send(Wire.PackJson(Tag.Profile, g));
    public void SendReady(bool ready) => Send(Wire.Pack(Tag.Ready, w => w.Write(ready)));
    public void SendSettings(RoomSettings s) => Send(Wire.PackJson(Tag.Settings, s));
    public void Begin() => Send(Wire.Pack(Tag.Begin));
    /// <summary>The host takes everyone back to the room, others only themselves.</summary>
    public void Back() => Send(Wire.Pack(Tag.Back));
    public void Loaded() => Send(Wire.Pack(Tag.Loaded));
    public void Kick(int id) => Send(Wire.Pack(Tag.Kick, w => w.Write((byte)id)));
    public void SendCourse(CourseDef c) => Send(Wire.PackJson(Tag.Course, c));
    public void SendProgress(RaceReport r) => Send(Wire.PackJson(Tag.Progress, r));
    public void SendPose(Pose p) => Send(Wire.Pack(0, p));
    public void SendCombat(CombatMessage m) => Send(Wire.Pack(0, m));

    /// <summary>Hands over what has arrived. Call once per frame.</summary>
    public void Update()
    {
        while (Link != Link.Ended && arrived.TryDequeue(out var m))
        {
            try
            {
                Take(m.Tag, m.Content);
            }
            catch (Exception e) when (e is JsonException or InvalidDataException or IOException or NotSupportedException)
            {
                End("The host's game said something this game does not understand.");
            }
        }
        if (Link != Link.Ended && failure is { } why && arrived.IsEmpty) End(why);
    }

    private void Take(Tag tag, byte[] content)
    {
        switch (tag)
        {
            case Tag.Welcome when content.Length > 0:
                Me = content[0];
                Link = Link.Open;
                break;
            case Tag.Refused:
            case Tag.Closed:
                End(Wire.ReadJson<string>(content));
                break;
            case Tag.Room:
                Room = Wire.ReadJson<RoomState>(content);
                RoomChanged?.Invoke();
                break;
            case Tag.Go when content.Length >= 8:
                Go?.Invoke(BitConverter.ToDouble(content, 0));
                break;
            case Tag.Course:
                CourseCame?.Invoke(Wire.ReadJson<CourseDef>(content));
                break;
            case Tag.Pong when content.Length >= 8:
                double trip = Now - BitConverter.ToDouble(content, 0);
                RoundTrip = RoundTrip == 0 ? trip : RoundTrip + (trip - RoundTrip) * 0.3;
                break;
            case Tag.Pose:
                var (who, pose) = Wire.ReadPose(content);
                Moved?.Invoke(who, pose);
                break;
            case Tag.Combat:
                var (from, message) = Wire.ReadCombat(content);
                Fought?.Invoke(from, message);
                break;
        }
    }

    private void End(string why)
    {
        (Link, Reason) = (Link.Ended, why);
        Close();
        RoomChanged?.Invoke();
    }

    private void Close()
    {
        if (stop.IsCancellationRequested) return;
        pulse.Dispose();
        stop.Cancel();
        socket?.Dispose();
    }

    public void Dispose()
    {
        Link = Link.Ended;
        Close();
    }
}

/// <summary>
/// Plays a friend's flight a moment late, so that it stays smooth although his positions arrive unevenly
/// (net/SnapshotBuffer.ts).
/// </summary>
public sealed class PoseBuffer
{
    private readonly List<Pose> poses = new();
    private double offset = double.NaN, late = 0.03, shift = double.NaN, shown;

    /// <summary>How far in the past he is shown, beyond the time his message needs (s): more on a shaky connection.</summary>
    public double Delay => Math.Clamp(0.06 + late * 2, 0.08, 0.35);
    public Pose? Newest => poses.Count > 0 ? poses[^1] : null;

    public void Clear()
    {
        poses.Clear();
        offset = shift = double.NaN;
    }

    /// <param name="now">This game's clock when it arrived.</param>
    public void Add(Pose p, double now)
    {
        // The fastest message tells how the two clocks differ; it may drift slowly.
        double gap = now - p.Time;
        if (double.IsNaN(offset) || gap < offset || gap > offset + 5) offset = gap;
        else offset += (gap - offset) * 0.002;
        late += (gap - offset - late) * 0.05;
        int i = poses.Count;
        while (i > 0 && poses[i - 1].Time > p.Time) i--;
        if (i > 0 && poses[i - 1].Time == p.Time) return;
        poses.Insert(i, p);
        if (poses.Count > 40) poses.RemoveAt(0);
    }

    /// <summary>Where he is now; null before anything has arrived.</summary>
    public Pose? At(double now)
    {
        if (poses.Count == 0) return null;
        // Time itself never jumps: it only runs a little faster or slower until the delay is right again.
        double wanted = offset + Delay, most = Math.Max(0, now - shown) * 0.04;
        shift = double.IsNaN(shift) || Math.Abs(wanted - shift) > 0.5 ? wanted : Math.Clamp(wanted, shift - most, shift + most);
        shown = now;
        double t = now - shift;
        Pose last = poses[^1];
        // Nothing new yet: straight on for a moment.
        if (t >= last.Time) return last with { At = last.At.Clone().AddScaledVector(last.Velocity, Math.Min(t - last.Time, 0.4)) };
        if (t <= poses[0].Time) return poses[0];
        int i = poses.Count - 2;
        while (poses[i].Time > t) i--;
        Pose a = poses[i], b = poses[i + 1];
        double h = b.Time - a.Time, k = (t - a.Time) / h;
        // After a respawn he jumps; nothing may be drawn between the two places.
        if (a.At.DistanceTo(b.At) > 200 + (a.Velocity.Length() + b.Velocity.Length()) * h) return k < 0.5 ? a : b;
        double k2 = k * k, k3 = k2 * k;
        // A curve that also has the right speed at both ends, so that turns stay round.
        Vec3 at = a.At.Clone().MultiplyScalar(2 * k3 - 3 * k2 + 1).AddScaledVector(a.Velocity, (k3 - 2 * k2 + k) * h).AddScaledVector(b.At, 3 * k2 - 2 * k3).AddScaledVector(b.Velocity, (k3 - k2) * h);
        double Mix(double x, double y) => x + (y - x) * k;
        return (k < 0.5 ? a : b) with
        {
            Time = t, At = at, Turn = new Quat().SlerpQuaternions(a.Turn, b.Turn, k), Velocity = new Vec3().LerpVectors(a.Velocity, b.Velocity, k),
            Throttle = Mix(a.Throttle, b.Throttle), Pitch = Mix(a.Pitch, b.Pitch), Roll = Mix(a.Roll, b.Roll),
        };
    }
}

/// <summary>A room found on the same network.</summary>
public sealed record FoundRoom(string Id, string Name, GameMode Mode, int Players, int Most, bool Playing, int Version, int Port)
{
    [JsonIgnore] public IPEndPoint Address { get; init; } = new(IPAddress.Loopback, 0);
    [JsonIgnore] public long Seen { get; init; }
}

/// <summary>Rooms on the same Wi-Fi find each other: the seeker calls out, and every host answers.</summary>
public static class Discovery
{
    public const int Port = 47790;
    private static readonly byte[] Call = Encoding.ASCII.GetBytes("SKYRACERS?");

    /// <summary>Answers for a host until disposed. Null if another program has the port: then only the code works.</summary>
    public static IDisposable? Answer(GameHost host, int port = Port)
    {
        UdpClient udp;
        try
        {
            udp = new UdpClient(new IPEndPoint(IPAddress.Any, port));
        }
        catch (SocketException)
        {
            return null;
        }
        _ = Loop();
        return udp;

        async Task Loop()
        {
            while (true)
            {
                try
                {
                    UdpReceiveResult r = await udp.ReceiveAsync().ConfigureAwait(false);
                    if (r.Buffer.AsSpan().SequenceEqual(Call)) await udp.SendAsync(Wire.Bytes(host.Summary), r.RemoteEndPoint).ConfigureAwait(false);
                }
                catch (ObjectDisposedException) { return; }
                // Windows reports an earlier answer that could not be delivered.
                catch (SocketException) { if (udp.Client is null) return; }
            }
        }
    }

    /// <summary>Calls out once a second and keeps the list of rooms that answered lately.</summary>
    public sealed class Seeker : IDisposable
    {
        private readonly UdpClient udp = new(new IPEndPoint(IPAddress.Any, 0)) { EnableBroadcast = true };
        private readonly ConcurrentDictionary<string, FoundRoom> rooms = new();
        private readonly Timer timer;
        private readonly int port;

        public Seeker(int port = Port)
        {
            this.port = port;
            _ = Loop();
            timer = new Timer(_ => Shout(), null, 0, 1000);
        }

        public IReadOnlyList<FoundRoom> Rooms
        {
            get
            {
                long now = Environment.TickCount64;
                foreach (var (k, r) in rooms) if (now - r.Seen > 3500) rooms.TryRemove(k, out _);
                var list = new List<FoundRoom>(rooms.Values);
                list.Sort((a, b) => string.CompareOrdinal(a.Name + a.Id, b.Name + b.Id));
                return list;
            }
        }

        private void Shout()
        {
            foreach (IPAddress to in new[] { IPAddress.Broadcast, IPAddress.Loopback })
            {
                try { udp.Send(Call, Call.Length, new IPEndPoint(to, port)); }
                catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException) { }
            }
        }

        private async Task Loop()
        {
            while (true)
            {
                try
                {
                    UdpReceiveResult r = await udp.ReceiveAsync().ConfigureAwait(false);
                    if (r.Buffer.Length > 1000) continue;
                    FoundRoom room = Wire.ReadJson<FoundRoom>(r.Buffer);
                    if (room.Port is < 1 or > 65535 || room.Id is not { Length: > 0 }) continue;
                    // A room on this computer answers under two addresses; under its number it counts once.
                    rooms[room.Id] = room with { Name = NetRules.CleanName(room.Name, 28, "Room"), Address = new IPEndPoint(r.RemoteEndPoint.Address, room.Port), Seen = Environment.TickCount64 };
                }
                catch (Exception e) when (e is JsonException or InvalidDataException) { }
                catch (ObjectDisposedException) { return; }
                catch (SocketException) { if (udp.Client is null) return; }
            }
        }

        public void Dispose()
        {
            timer.Dispose();
            udp.Dispose();
        }
    }
}
