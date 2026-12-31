using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>
/// Development options for races and for flying with friends:
///   --race loop|sprint [--level easy] [--laps n] [--rivals n]   start a race
///   --host free|race|dogfight --friends n   open a room; n stand-ins join, fly circles and, in a dogfight, shoot
///   --join address   join the room at this address and be ready
///   --self   a computer pilot flies the player's jet
/// </summary>
public sealed partial class Game
{
    private readonly List<StandIn> standIns = new();
    private bool begun;

    /// <summary>True if one of these options starts something of its own.</summary>
    private bool StartDevelopmentRound()
    {
        book.Stored = false;
        settings.Laps = (int)Number("laps", 1);
        settings.Rivals = (int)Number("rivals", 3);
        settings.Difficulty = options.GetValueOrDefault("level", "medium");
        settings.Layout = options.GetValueOrDefault("race", "loop");
        if (options.ContainsKey("race"))
        {
            StartRace();
            return true;
        }
        if (Enum.TryParse(options.GetValueOrDefault("host", ""), true, out GameMode m))
        {
            HostRoom(m);
            for (int i = 0; i < Number("friends", 1); i++) standIns.Add(new StandIn(i, new IPEndPoint(IPAddress.Loopback, int.Parse(options.GetValueOrDefault("port", NetRules.Port.ToString())))));
            return true;
        }
        if (options.TryGetValue("join", out string? at) && JoinCode.Decode(at) is { } room)
        {
            JoinRoom(room);
            return true;
        }
        return false;
    }

    private void DevelopRound(double dt)
    {
        if (options.ContainsKey("self") && phase == Phase.Flying && autopilot is null)
        {
            TakeStick();
            selfFlown = true;
        }
        foreach (StandIn s in standIns) s.Update(dt, world, jet, net);
        if (net is not { Link: Link.Open } n || n.Room.Phase != RoomPhase.Lobby) return;
        if (options.ContainsKey("join") && n.Self?.Ready == false) n.SendReady(true);
        if (options.ContainsKey("host") && !begun && n.Room.Players.Count > Number("friends", 1) && Blockless(n))
        {
            begun = true;
            n.Begin();
        }
    }

    private bool selfFlown;
    private static bool Blockless(GameClient n) => n.Room.Players.All(p => p.Id == n.Me || p.Ready);

    /// <summary>A second pilot without a second game, to see what friends look like. Never part of a real flight.</summary>
    private sealed class StandIn
    {
        private readonly GameClient client;
        private readonly int number;
        private double time, tell;
        private bool loaded, go;
        private int shots;

        public StandIn(int number, IPEndPoint at)
        {
            this.number = number;
            string[] jets = { "su57", "typhoon", "f14", "f22", "gripen", "f35", "f15" };
            client = new GameClient(at, new Greeting(NetRules.Version, new[] { "Ann", "Ben", "Cleo", "Dan", "Eva", "Finn", "Gus" }[number % 7], jets[number % jets.Length], "{\"Wrap\":" + (number + 1) % 4 + "}"));
            client.Go += _ => go = true;
        }

        public void Update(double dt, WorldView world, Aircraft player, GameClient? host)
        {
            client.Update();
            if (client.Link != Link.Open) return;
            RoomState room = client.Room;
            if (room.Phase == RoomPhase.Lobby)
            {
                (loaded, go) = (false, false);
                if (client.Self?.Ready == false) client.SendReady(true);
                return;
            }
            if (!loaded)
            {
                loaded = true;
                client.Loaded();
            }
            if (!go) return;
            time += dt;
            if ((tell -= dt) > 0) return;
            tell = 0.05;
            // A weaving circle ahead of the player, close enough to be seen.
            double a = time * 0.16 + number * 1.3, r = 620 + number * 90, speed = r * 0.16 + 60;
            Vec3 f = Aim.Forward(player.Flight.State.Orientation), p = player.Position.Clone().AddScaledVector(f, 420 + number * 60);
            Vec3 at = new(p.X + Math.Sin(a) * (70 + number * 40), p.Y + 12 + Math.Cos(a * 1.7) * 18, p.Z + Math.Cos(a * 1.3) * 40);
            var turn = player.Flight.State.Orientation.Clone().Multiply(new Quat().SetFromEulerYXZ(0.04, Math.Sin(a) * 0.1, Math.Cos(a) * 0.7));
            client.SendPose(new Pose(client.Now, at, turn, player.Flight.State.Velocity.Clone()) { Throttle = 0.95, Afterburner = Math.Sin(a) > 0, Health = number == 0 ? 0.55 : 1, Lights = true });
            if (room.Settings.Mode != GameMode.Dogfight || host is null) return;
            shots++;
            if (shots % 60 < 14) client.SendCombat(new CombatMessage(CombatKind.Shot, At: at, Velocity: f.Clone().MultiplyScalar(1100)));
            if (shots % 90 == 20) client.SendCombat(new CombatMessage(CombatKind.Flares, Id: 2, At: at, Velocity: player.Flight.State.Velocity.Clone()));
            if (shots == 70) client.SendCombat(new CombatMessage(CombatKind.Launch, host.Me, 1, new Vec3(at.X, at.Y + 30, at.Z), player.Flight.State.Velocity.Clone().AddScaledVector(f, 40)));
            if (shots == 150) client.SendCombat(new CombatMessage(CombatKind.GunHit, host.Me, Damage: 0.3));
            if (shots == 200 && number == 0) client.SendCombat(new CombatMessage(CombatKind.Destroyed, host.Me, At: at, Cause: DeathCause.Gun));
        }
    }
}
