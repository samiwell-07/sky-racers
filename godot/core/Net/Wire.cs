using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace SkyRacers.Core;

public enum GameMode : byte { Free, Race, Dogfight }
public enum ForcedView : byte { Any, Outside, Cockpit }
public enum RoomPhase : byte { Lobby, Loading, Playing }

/// <summary>What the host chose for everyone (net/lobbyTypes.ts).</summary>
public sealed record RoomSettings
{
    public string Name { get; init; } = "Sky race";
    public GameMode Mode { get; init; } = GameMode.Race;
    public int MaxPlayers { get; init; } = 8;
    public string World { get; init; } = "classic";
    /// <summary>What was typed for the world; only shown.</summary>
    public string Seed { get; init; } = "";
    public double Hour { get; init; } = 14;
    public double Clouds { get; init; } = 0.4;
    public double Rain { get; init; }
    public double Wind { get; init; } = 6;
    public double WindFrom { get; init; } = 90;
    public double Gusts { get; init; } = 0.5;
    public RaceDifficulty Difficulty { get; init; } = RaceDifficulty.Medium;
    public bool Loop { get; init; } = true;
    public int Laps { get; init; } = 2;
    public int KillsToWin { get; init; } = DogfightRules.DefaultKills;
    /// <summary>Everyone flies this jet; empty = as they like.</summary>
    public string Jet { get; init; } = "";
    public ForcedView View { get; init; }

    /// <summary>Within its limits, whatever a stranger's game sent.</summary>
    public RoomSettings Checked()
    {
        double In(double v, double min, double max, double or) => double.IsFinite(v) ? Math.Clamp(v, min, max) : or;
        return this with
        {
            Name = NetRules.CleanName(Name, 28, "Sky race"),
            Mode = Enum.IsDefined(Mode) ? Mode : GameMode.Free,
            MaxPlayers = Math.Clamp(MaxPlayers, 2, Mode == GameMode.Dogfight ? DogfightRules.MaxPlayers : NetRules.MaxPlayers),
            World = WorldSpec.Parse(World ?? "") is null ? "classic" : World!,
            Seed = NetRules.CleanName(Seed, 32, ""),
            Hour = In(Hour, 0, 24, 14), Clouds = In(Clouds, 0, 1, 0.4), Rain = In(Rain, 0, 1, 0),
            Wind = In(Wind, 0, 25, 6), WindFrom = In(WindFrom, 0, 360, 90), Gusts = In(Gusts, 0, 1, 0.5),
            Difficulty = Enum.IsDefined(Difficulty) ? Difficulty : RaceDifficulty.Medium,
            Laps = Math.Clamp(Laps, 1, 5), KillsToWin = Math.Clamp(KillsToWin, 1, 10),
            Jet = JetCatalog.All.Any(j => j.Id == Jet) ? Jet : "",
            View = Enum.IsDefined(View) ? View : ForcedView.Any,
        };
    }
}

/// <summary>One pilot in the room, with how he is doing.</summary>
public sealed record RoomPlayer
{
    public int Id { get; init; }
    public string Name { get; init; } = "Pilot";
    public string Jet { get; init; } = "f16";
    /// <summary>Paint and markings, as the game wrote them.</summary>
    public string Look { get; init; } = "";
    public bool Ready { get; init; }
    /// <summary>Flying in the current round.</summary>
    public bool Playing { get; init; }
    public bool Loaded { get; init; }
    /// <summary>Place at the start.</summary>
    public int Slot { get; init; }
    public int Kills { get; init; }
    public int Deaths { get; init; }
    public int Gates { get; init; }
    public double Penalties { get; init; }
    /// <summary>Race time with penalties once finished.</summary>
    public double? Finish { get; init; }
}

public sealed record RoomState
{
    public int Host { get; init; }
    public RoomPhase Phase { get; init; }
    public int Round { get; init; }
    public RoomSettings Settings { get; init; } = new();
    public IReadOnlyList<RoomPlayer> Players { get; init; } = Array.Empty<RoomPlayer>();
    /// <summary>Who won the dogfight; 0 = nobody yet.</summary>
    public int Winner { get; init; }

    public RoomPlayer? Find(int id) => Players.FirstOrDefault(p => p.Id == id);

    /// <summary>Best first: by kills, or by race time and then by gates.</summary>
    public IEnumerable<RoomPlayer> Ranking() => Settings.Mode == GameMode.Race
        ? Players.Where(p => p.Playing).OrderBy(p => p.Finish ?? double.MaxValue).ThenByDescending(p => p.Gates).ThenBy(p => p.Id)
        : Players.Where(p => p.Playing).OrderByDescending(p => p.Kills).ThenBy(p => p.Deaths).ThenBy(p => p.Id);
}

/// <summary>Said by a game that wants to join.</summary>
public sealed record Greeting(int Version, string Name, string Jet, string Look);

public sealed record RaceReport(int Gates, double Penalties, double? Finish);

/// <summary>One moment of a jet.</summary>
/// <param name="Time">On the sender's own clock (s).</param>
public sealed record Pose(double Time, Vec3 At, Quat Turn, Vec3 Velocity)
{
    public double Throttle { get; init; }
    public double Health { get; init; } = 1;
    public double Pitch { get; init; }
    public double Roll { get; init; }
    public bool Afterburner { get; init; }
    public bool Gear { get; init; }
    public bool Lights { get; init; }
    public bool Airbrake { get; init; }
    public bool Alive { get; init; } = true;
    /// <summary>Just respawned; nothing can hurt him.</summary>
    public bool Shield { get; init; }
}

public enum Tag : byte
{
    // From a pilot to the host.
    Hello = 1, Profile, Ready, Settings, Begin, Back, Loaded, Progress, Ping, Kick,
    // Both ways; the host passes them on.
    Pose = 32, Combat, Course,
    // From the host to the pilots.
    Welcome = 64, Refused, Room, Go, Pong, Closed,
}

public static class NetRules
{
    /// <summary>Raise when the messages, the courses or the worlds change: both games must be the same.</summary>
    public const int Version = 1;
    public const int MaxPlayers = 8, Port = 47800, Ports = 8, MaxMessage = 32 * 1024;
    public const double Countdown = 4;
    /// <summary>A game that is silent this long is gone (s).</summary>
    public const double Silence = 45;

    public static string CleanName(string? text, int length, string or)
    {
        var clean = new StringBuilder();
        foreach (char c in text ?? "") if (!char.IsControl(c) && c is not ('[' or ']' or '<' or '>') && !char.IsSurrogate(c)) clean.Append(c);
        string s = clean.ToString().Trim();
        if (s.Length > length) s = s[..length].TrimEnd();
        return s.Length == 0 ? or : s;
    }
}

/// <summary>
/// Every message is its length (2 bytes), its kind (1 byte) and its content: numbers for what is sent all the time,
/// JSON for the rest.
/// </summary>
public static class Wire
{
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public static byte[] Pack(Tag tag, Action<BinaryWriter>? content = null)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream, Encoding.UTF8);
        w.Write((ushort)0);
        w.Write((byte)tag);
        content?.Invoke(w);
        w.Flush();
        int length = (int)stream.Length - 3;
        if (length > NetRules.MaxMessage) throw new InvalidDataException($"Message {tag} is too long: {length}");
        byte[] bytes = stream.ToArray();
        (bytes[0], bytes[1]) = ((byte)length, (byte)(length >> 8));
        return bytes;
    }

    public static byte[] PackJson<T>(Tag tag, T value) => Pack(tag, w => w.Write(Bytes(value)));

    public static byte[] Bytes<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, Json);

    /// <summary>Throws JsonException or InvalidDataException for nonsense.</summary>
    public static T ReadJson<T>(ReadOnlySpan<byte> content) => JsonSerializer.Deserialize<T>(content, Json) ?? throw new InvalidDataException("Empty message");

    /// <summary>Waits for the next message; throws when the connection ends.</summary>
    public static async Task<(Tag Tag, byte[] Content)> Read(Stream stream, CancellationToken stop)
    {
        var head = new byte[3];
        await stream.ReadExactlyAsync(head, stop).ConfigureAwait(false);
        int length = head[0] | head[1] << 8;
        if (length > NetRules.MaxMessage) throw new InvalidDataException("Message too long");
        var content = new byte[length];
        await stream.ReadExactlyAsync(content, stop).ConfigureAwait(false);
        return ((Tag)head[2], content);
    }

    private static void Put(BinaryWriter w, Vec3 v)
    {
        w.Write((float)v.X);
        w.Write((float)v.Y);
        w.Write((float)v.Z);
    }

    /// <summary>A place or speed; what is no number or far outside the world is refused.</summary>
    private static Vec3 Vector(BinaryReader r)
    {
        float x = r.ReadSingle(), y = r.ReadSingle(), z = r.ReadSingle();
        const float Far = 1e6f;
        if (!(Math.Abs(x) < Far && Math.Abs(y) < Far && Math.Abs(z) < Far)) throw new InvalidDataException("Not a place");
        return new Vec3(x, y, z);
    }

    private static byte Share(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
    private static sbyte Stick(double v) => (sbyte)Math.Round(Math.Clamp(v, -1, 1) * 127);

    public static byte[] Pack(int from, Pose p) => Pack(Tag.Pose, w =>
    {
        w.Write((byte)from);
        w.Write(p.Time);
        Put(w, p.At);
        w.Write((float)p.Turn.X);
        w.Write((float)p.Turn.Y);
        w.Write((float)p.Turn.Z);
        w.Write((float)p.Turn.W);
        Put(w, p.Velocity);
        w.Write(Share(p.Throttle));
        w.Write(Share(p.Health));
        w.Write(Stick(p.Pitch));
        w.Write(Stick(p.Roll));
        w.Write((byte)((p.Afterburner ? 1 : 0) | (p.Gear ? 2 : 0) | (p.Lights ? 4 : 0) | (p.Airbrake ? 8 : 0) | (p.Alive ? 16 : 0) | (p.Shield ? 32 : 0)));
    });

    public static (int From, Pose Pose) ReadPose(byte[] content)
    {
        using var r = new BinaryReader(new MemoryStream(content));
        int from = r.ReadByte();
        double time = r.ReadDouble();
        Vec3 at = Vector(r);
        var turn = new Quat(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        if (!double.IsFinite(time) || !(turn.Length() is > 0.5 and < 2)) throw new InvalidDataException("Not a pose");
        Vec3 velocity = Vector(r);
        double throttle = r.ReadByte() / 255.0, health = r.ReadByte() / 255.0, pitch = r.ReadSByte() / 127.0, roll = r.ReadSByte() / 127.0;
        int flags = r.ReadByte();
        return (from, new Pose(time, at, turn.Normalize(), velocity)
        {
            Throttle = throttle, Health = health, Pitch = pitch, Roll = roll,
            Afterburner = (flags & 1) != 0, Gear = (flags & 2) != 0, Lights = (flags & 4) != 0, Airbrake = (flags & 8) != 0, Alive = (flags & 16) != 0, Shield = (flags & 32) != 0,
        });
    }

    public static byte[] Pack(int from, CombatMessage m) => Pack(Tag.Combat, w =>
    {
        w.Write((byte)from);
        w.Write((byte)m.Kind);
        w.Write((sbyte)m.Target);
        w.Write(m.Id);
        w.Write((float)m.Damage);
        w.Write((byte)m.Cause);
        w.Write((byte)((m.At is null ? 0 : 1) | (m.Velocity is null ? 0 : 2)));
        if (m.At is not null) Put(w, m.At);
        if (m.Velocity is not null) Put(w, m.Velocity);
    });

    public static (int From, CombatMessage Message) ReadCombat(byte[] content)
    {
        using var r = new BinaryReader(new MemoryStream(content));
        int from = r.ReadByte();
        var kind = (CombatKind)r.ReadByte();
        int target = r.ReadSByte(), id = r.ReadInt32();
        double damage = r.ReadSingle();
        var cause = (DeathCause)r.ReadByte();
        int has = r.ReadByte();
        Vec3? at = (has & 1) != 0 ? Vector(r) : null, velocity = (has & 2) != 0 ? Vector(r) : null;
        if (!Enum.IsDefined(kind) || !Enum.IsDefined(cause) || !double.IsFinite(damage)) throw new InvalidDataException("Not a combat message");
        return (from, new CombatMessage(kind, target, id, at, velocity, Math.Clamp(damage, 0, 1), cause));
    }
}

/// <summary>
/// The host's address as eight letters and digits that are easy to read out loud, such as "K7QM-29XA":
/// 32 bits address, 3 bits port and 5 bits that reveal typing mistakes.
/// </summary>
public static class JoinCode
{
    private const string Letters = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    public static string Encode(IPAddress address, int port)
    {
        byte[] b = address.MapToIPv4().GetAddressBytes();
        ulong bits = ((ulong)b[0] << 24 | (ulong)b[1] << 16 | (ulong)b[2] << 8 | b[3]) << 3 | (uint)(port - NetRules.Port) & 7;
        bits = bits << 5 | Check(bits);
        var code = new char[8];
        for (int i = 7; i >= 0; i--, bits >>= 5) code[i] = Letters[(int)(bits & 31)];
        return $"{new string(code, 0, 4)}-{new string(code, 4, 4)}";
    }

    /// <summary>Reads a code or a plain address such as 192.168.1.20 or 192.168.1.20:47801.</summary>
    public static IPEndPoint? Decode(string text)
    {
        text = text.Trim();
        if (text.Contains('.'))
        {
            string[] parts = text.Split(':');
            int port = NetRules.Port;
            if (parts.Length > 2 || parts.Length == 2 && !(int.TryParse(parts[1], out port) && port is > 0 and < 65536)) return null;
            return parts[0].Count(c => c == '.') == 3 && IPAddress.TryParse(parts[0], out IPAddress? address) ? new IPEndPoint(address, port) : null;
        }
        ulong bits = 0;
        int count = 0;
        foreach (char c in text.ToUpperInvariant())
        {
            if (c is '-' or ' ') continue;
            int v = Letters.IndexOf(c);
            if (v < 0 || ++count > 8) return null;
            bits = bits << 5 | (uint)v;
        }
        if (count != 8 || Check(bits >> 5) != (bits & 31)) return null;
        bits >>= 5;
        uint ip = (uint)(bits >> 3);
        return new IPEndPoint(new IPAddress(new[] { (byte)(ip >> 24), (byte)(ip >> 16), (byte)(ip >> 8), (byte)ip }), NetRules.Port + (int)(bits & 7));
    }

    /// <summary>Each letter counts with another odd factor, so one wrong letter always shows.</summary>
    private static ulong Check(ulong bits)
    {
        ulong sum = 7;
        for (int i = 1; bits > 0; i++, bits >>= 5) sum += (bits & 31) * (ulong)(2 * i + 1);
        return sum & 31;
    }
}
