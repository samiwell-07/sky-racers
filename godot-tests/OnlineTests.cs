using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using SkyRacers.Core;
using Xunit;

namespace SkyRacers.Tests;

public class CombatTests
{
    private const double Dt = 1 / 120.0;
    private static double Sea(double x, double z) => 0;

    private static Combatant Jet(int id, double x, double y, double z, double speed, double yaw = 0)
    {
        var c = new Combatant(id);
        c.Position.Set(x, y, z);
        c.Orientation.SetFromEulerYXZ(0, yaw, 0);
        c.Velocity.Copy(Aim.Forward(c.Orientation)).MultiplyScalar(speed);
        return c;
    }

    /// <summary>Flies two pilots against each other and lets them tell each other everything.</summary>
    private static void Fly(double seconds, WeaponSystem a, Combatant ja, WeaponSystem b, Combatant jb, Func<double, Trigger> hands, Func<double, Trigger>? other = null, Action<double>? move = null)
    {
        for (double t = 0; t < seconds; t += Dt)
        {
            foreach (Combatant c in new[] { ja, jb }) c.Position.AddScaledVector(c.Velocity, Dt);
            move?.Invoke(t);
            a.Update(Dt, ja, new[] { jb }, hands(t), Sea);
            b.Update(Dt, jb, new[] { ja }, other?.Invoke(t) ?? default, Sea);
            foreach (CombatMessage m in a.Outbox) b.Receive(ja.Id, m);
            foreach (CombatMessage m in b.Outbox) a.Receive(jb.Id, m);
            a.Outbox.Clear();
            b.Outbox.Clear();
        }
    }

    private static double Damage(WeaponSystem w) => w.Events.Where(e => e.Kind == CombatEventKind.Damaged).Sum(e => e.Damage);

    [Fact]
    public void TheGunHitsWhereTheLeadMarkPoints()
    {
        Combatant me = Jet(1, 0, 1000, 0, 200), him = Jet(2, 80, 1000, -600, 180, -0.6);
        Vec3 mark = Aim.Lead(me, him)!;
        me.Orientation.SetFromUnitVectors(new Vec3(0, 0, -1), new Vec3().SubVectors(mark, me.Position).Normalize());
        WeaponSystem mine = new(1, 1) { Muzzle = new Vec3() }, his = new(2, 2);
        Fly(1.2, mine, me, his, him, t => new Trigger(t < 0.1, false, false, false));
        Assert.True(Damage(his) >= GunRules.Damage, "no round hit");
        Assert.DoesNotContain(mine.Events, e => e.Kind == CombatEventKind.Damaged);
    }

    [Fact]
    public void TheGunOverheatsAndRecovers()
    {
        var gun = new GunHeat();
        double t = 0;
        while (!gun.Overheated && t < 20) { gun.Update(Dt, true); t += Dt; }
        Assert.InRange(t, 3, 9);
        Assert.Empty(gun.Update(Dt, true));
        for (int i = 0; i < 600; i++) gun.Update(Dt, false);
        Assert.NotEmpty(gun.Update(Dt, true));
    }

    [Fact]
    public void ALockedMissileCatchesATurningJetAndWarnsHim()
    {
        Combatant me = Jet(1, 0, 2000, 0, 220), him = Jet(2, 100, 2050, -1800, 220);
        WeaponSystem mine = new(1, 1), his = new(2, 2);
        bool warned = false;
        Fly(14, mine, me, his, him, t => new Trigger(false, t is > 1.5 and < 1.51, false, false), move: t =>
        {
            warned |= his.Incoming is not null;
            if (t < 3) return;
            // A steady 5 G turn.
            him.Velocity.ApplyQuaternion(new Quat().SetFromAxisAngle(new Vec3(0, 1, 0), 5 * 9.81 / 220 * Dt));
        });
        Assert.True(warned);
        Assert.Equal(MissileRules.Damage, Damage(his), 6);
        Assert.Equal(MissileRules.Count - 1, mine.MissilesLeft);
        Assert.Empty(his.Foreign);
    }

    [Fact]
    public void FlaresFoolMostMissiles()
    {
        int hits = 0;
        for (uint seed = 0; seed < 20; seed++)
        {
            Combatant me = Jet(1, 0, 2000, 0, 220), him = Jet(2, 0, 2000, -2200, 220);
            WeaponSystem mine = new(1, seed), his = new(2, seed + 100);
            Fly(14, mine, me, his, him, t => new Trigger(false, t is > 1.5 and < 1.51, false, false), t => new Trigger(false, false, false, t is > 4 and < 4.01 or > 5 and < 5.01));
            if (Damage(his) > 0) hits++;
        }
        Assert.InRange(hits, 0, 6);
    }

    [Fact]
    public void PickupsRefillOnceAndAreGoneForEveryone()
    {
        Combatant me = Jet(1, 0, 500, 300, 200), him = Jet(2, 5000, 500, 0, 200);
        Pickup[] Set() => new[] { new Pickup { Kind = PickupKind.Missiles, Position = new Vec3(0, 500, 0) } };
        WeaponSystem mine = new(1, 1) { Pickups = Set() }, his = new(2, 2) { Pickups = Set() };
        Fly(0.5, mine, me, his, him, t => new Trigger(false, t == 0, false, false));
        Assert.Equal(3, mine.MissilesLeft);
        Fly(1.5, mine, me, his, him, _ => default);
        Assert.Equal(4, mine.MissilesLeft);
        Assert.True(his.Pickups[0].Away > 20);
    }

    [Fact]
    public void PilotsStartApartFacingTheMiddle()
    {
        for (int n = 2; n <= 4; n++)
            for (int i = 0; i < n; i++)
            {
                var (x, z, heading) = DogfightRules.Place(100, -200, i, n);
                Vec3 ahead = Aim.Forward(new Quat().SetFromEulerYXZ(0, heading, 0));
                double r = DogfightRules.ZoneRadius(n) - DogfightRules.SpawnMargin;
                Assert.Equal(0, MathUtil.Hypot(x + ahead.X * r - 100, z + ahead.Z * r + 200), 6);
            }
    }
}

public class NetTests
{
    private static Greeting Pilot(string name) => new(NetRules.Version, name, "f22", "{}");

    private static void Until(Func<bool> done, params GameClient[] clients)
    {
        for (int i = 0; i < 1500; i++)
        {
            foreach (GameClient c in clients) c.Update();
            if (done()) return;
            Thread.Sleep(10);
        }
        Assert.Fail("It never happened. " + string.Join(", ", clients.Select(c => $"{c.Link} {c.Room.Phase} {c.Reason}")));
    }

    private static (GameHost Host, GameClient Boss, IPEndPoint At) Open(RoomSettings s)
    {
        var host = new GameHost(s, "secret", 0);
        var at = new IPEndPoint(IPAddress.Loopback, host.Port);
        var boss = new GameClient(at, Pilot("Boss"), "secret");
        Until(() => boss.IsHost, boss);
        return (host, boss, at);
    }

    [Fact]
    public void ADogfightFromTheRoomToTheWinner()
    {
        var (host, boss, at) = Open(new RoomSettings { Mode = GameMode.Dogfight, KillsToWin = 2, MaxPlayers = 3 });
        using var _ = host;
        using var a = new GameClient(at, Pilot("Ann"));
        using var b = new GameClient(at, Pilot("  Bob [b]\n"));
        Until(() => boss.Room.Players.Count == 3 && a.Link == Link.Open && b.Link == Link.Open, boss, a, b);
        Assert.Equal("Bob b", boss.Room.Find(b.Me)!.Name);
        using var late = new GameClient(at, Pilot("Late"));
        Until(() => late.Link == Link.Ended, late);
        Assert.Contains("full", late.Reason);

        // Not everyone is ready, and only the host may start.
        boss.Begin();
        a.SendReady(true);
        a.Begin();
        Until(() => boss.Room.Find(a.Me)!.Ready, boss, a, b);
        Assert.Equal(RoomPhase.Lobby, boss.Room.Phase);
        b.SendReady(true);
        Until(() => boss.Room.Find(b.Me)!.Ready, boss, a, b);
        boss.Begin();
        double go = -1;
        a.Go += s => go = s;
        Until(() => a.Room.Phase == RoomPhase.Loading, boss, a, b);
        foreach (GameClient c in new[] { boss, a, b }) c.Loaded();
        Until(() => go >= 0, boss, a, b);
        Assert.Equal(NetRules.Countdown, go);
        Assert.Equal(new[] { 0, 1, 2 }, a.Room.Players.Select(p => p.Slot));

        (int From, Pose Pose)? seen = null;
        (int From, CombatMessage Message)? heard = null;
        b.Moved += (id, p) => seen = (id, p);
        b.Fought += (id, m) => heard = (id, m);
        a.SendPose(new Pose(3.5, new Vec3(1, 2, 3), new Quat(), new Vec3(0, 0, -200)) { Throttle = 0.6, Gear = true });
        a.SendCombat(new CombatMessage(CombatKind.Launch, b.Me, 7, new Vec3(1, 2, 3), new Vec3(4, 5, 6)));
        Until(() => seen is not null && heard is not null, boss, a, b);
        Assert.Equal((a.Me, 3.5, 2, true, true), (seen!.Value.From, seen.Value.Pose.Time, seen.Value.Pose.At.Y, seen.Value.Pose.Gear, seen.Value.Pose.Alive));
        Assert.Equal((a.Me, b.Me, 7, 6), (heard!.Value.From, heard.Value.Message.Target, heard.Value.Message.Id, heard.Value.Message.Velocity!.Z));

        // Two kills for Ann; crashing alone gives nobody a point.
        b.SendCombat(new CombatMessage(CombatKind.Destroyed, a.Me, Cause: DeathCause.Missile));
        b.SendCombat(new CombatMessage(CombatKind.Destroyed, -1));
        Until(() => b.Room.Find(b.Me)!.Deaths == 2, boss, a, b);
        boss.SendCombat(new CombatMessage(CombatKind.Destroyed, a.Me, Cause: DeathCause.Gun));
        Until(() => b.Room.Winner != 0, boss, a, b);
        Assert.Equal((a.Me, 2), (b.Room.Winner, b.Room.Ranking().First().Kills));
        Assert.Equal(2, b.Room.Find(b.Me)!.Deaths);
        boss.Back();
        Until(() => a.Room.Phase == RoomPhase.Lobby && b.Room.Phase == RoomPhase.Lobby, boss, a, b);
        host.Dispose();
        Until(() => a.Link == Link.Ended, boss, a, b);
        Assert.Contains("closed", a.Reason);
    }

    [Fact]
    public void ARaceWaitsForTheCourseAndCountsBestTimesFirst()
    {
        var (host, boss, at) = Open(new RoomSettings { Mode = GameMode.Race });
        using var _ = host;
        using var a = new GameClient(at, Pilot("Ann"));
        Until(() => a.Link == Link.Open, boss, a);
        a.SendReady(true);
        Until(() => boss.Room.Find(a.Me)?.Ready == true, boss, a);
        boss.Begin();
        CourseDef? course = null;
        bool go = false;
        a.CourseCame += c => course = c;
        a.Go += _ => go = true;
        a.Loaded();
        boss.Loaded();
        Until(() => a.Room.Players.All(p => p.Loaded), boss, a);
        Assert.False(go);
        boss.SendCourse(ClassicCourses.All[1]);
        Until(() => go && course is not null, boss, a);
        Assert.Equal(ClassicCourses.All[1].Gates, course!.Gates);
        Assert.Equal(ClassicCourses.All[1].Start, course.Start);
        boss.SendProgress(new RaceReport(20, 3, 95.5));
        a.SendProgress(new RaceReport(20, 0, 93.25));
        Until(() => a.Room.Players.All(p => p.Finish is not null), boss, a);
        Assert.Equal(new[] { a.Me, boss.Me }, a.Room.Ranking().Select(p => p.Id));
    }

    [Fact]
    public void FriendsJoinAFreeFlightLateAndStrangersNonsenseHurtsNobody()
    {
        var (host, boss, at) = Open(new RoomSettings { Mode = GameMode.Free });
        using var _ = host;
        boss.Begin();
        Until(() => boss.Room.Phase == RoomPhase.Loading, boss);
        boss.Loaded();
        Until(() => boss.Room.Phase == RoomPhase.Playing, boss);
        using (var stranger = new TcpClient())
        {
            stranger.Connect(at);
            stranger.GetStream().Write(new byte[] { 3, 0, 1, 250, 9, 9, 80, 79, 83, 84 });
        }
        using var a = new GameClient(at, Pilot("Ann"));
        bool go = false;
        a.Go += _ => go = true;
        Until(() => a.Self?.Playing == true, boss, a);
        a.Loaded();
        Until(() => go, boss, a);
        a.Back();
        Until(() => boss.Room.Find(a.Me)?.Playing == false, boss, a);
        Assert.Equal(RoomPhase.Playing, boss.Room.Phase);
        a.SendReady(true);
        Until(() => a.Self?.Playing == true, boss, a);
        a.Dispose();
        Until(() => boss.Room.Players.Count == 1, boss);
        Assert.Equal(Link.Open, boss.Link);
    }

    [Fact]
    public void RoomsOnTheSameNetworkFindEachOther()
    {
        using var host = new GameHost(new RoomSettings { Name = "Canyon <crew>", Mode = GameMode.Free }, "x", 0);
        const int port = 47993;
        using IDisposable? answer = Discovery.Answer(host, port);
        using var seeker = new Discovery.Seeker(port);
        for (int i = 0; i < 500 && seeker.Rooms.Count == 0; i++) Thread.Sleep(10);
        FoundRoom room = Assert.Single(seeker.Rooms);
        Assert.Equal(("Canyon crew", GameMode.Free, host.Port, host.Port), (room.Name, room.Mode, room.Port, room.Address.Port));
    }

    [Fact]
    public void JoinCodesSurviveATripAndCatchTypingMistakes()
    {
        foreach (string ip in new[] { "192.168.1.20", "8.8.4.4", "255.255.255.255", "10.0.0.1", "81.243.17.202" })
        {
            string code = JoinCode.Encode(IPAddress.Parse(ip), NetRules.Port + 3);
            Assert.Equal(new IPEndPoint(IPAddress.Parse(ip), NetRules.Port + 3), JoinCode.Decode(code.ToLowerInvariant().Replace("-", " ")));
            for (int i = 0; i < code.Length; i++)
            {
                if (code[i] == '-') continue;
                Assert.Null(JoinCode.Decode(code[..i] + (code[i] == 'K' ? 'M' : 'K') + code[(i + 1)..]));
            }
        }
        Assert.Equal(new IPEndPoint(IPAddress.Parse("192.168.1.20"), NetRules.Port), JoinCode.Decode("192.168.1.20"));
        Assert.Null(JoinCode.Decode("192.168.1"));
        Assert.Null(JoinCode.Decode("hello"));
    }

    /// <summary>A friend in a hard turn over a connection whose messages arrive unevenly.</summary>
    [Fact]
    public void AFriendFliesSmoothlyOverAShakyConnection()
    {
        const double speed = 250, rate = 0.3, radius = speed / rate;
        Vec3 Place(double t) => new(Math.Cos(t * rate) * radius, 1000, Math.Sin(t * rate) * radius);
        var random = new Random(4);
        var mail = new List<(double Arrives, Pose Pose)>();
        for (double t = 0; t < 12; t += 0.05) mail.Add((t + 100 + 0.04 + random.NextDouble() * 0.05, new Pose(t, Place(t), new Quat(), new Vec3(-Math.Sin(t * rate) * speed, 0, Math.Cos(t * rate) * speed))));
        var buffer = new PoseBuffer();
        Vec3? last = null;
        double worst = 0, off = 0;
        for (double now = 100; now < 111; now += 1 / 60.0)
        {
            foreach (var m in mail.Where(m => m.Arrives <= now).ToList())
            {
                buffer.Add(m.Pose, now);
                mail.Remove(m);
            }
            if (buffer.At(now) is not { } p) continue;
            if (now > 102)
            {
                off = Math.Max(off, Math.Abs(MathUtil.Hypot(p.At.X, p.At.Z) - radius));
                worst = Math.Max(worst, Math.Abs(p.At.DistanceTo(last!) * 60 - speed));
            }
            last = p.At;
        }
        Assert.InRange(off, 0, 0.3);
        // Never more than a tenth faster or slower than he really is.
        Assert.InRange(worst, 0, speed * 0.1);
        Assert.InRange(buffer.Delay, 0.05, 0.2);
    }
}
