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
///   --expect n   with --host: start once n pilots are ready
///   --guest free|race|dogfight   join a room whose host is a stand-in inside this same game
///   --join address   join the room at this address and be ready
///   --kills n   wins needed;  --stay   do not start the round
///   --until s   end the game this long after its start; useful with Godot's --headless
///   --fire   hold the gun's trigger
///   --self   a computer pilot flies the player's jet
/// </summary>
public sealed partial class Game
{
    private readonly List<StandIn> standIns = new();
    private bool begun;
    private GameHost? standInRoom;

    /// <summary>True if one of these options starts something of its own.</summary>
    private bool StartDevelopmentRound()
    {
        book.Stored = false;
        settings.Laps = (int)Number("laps", 1);
        settings.Rivals = (int)Number("rivals", 3);
        settings.Difficulty = options.GetValueOrDefault("level", "medium");
        settings.Layout = options.GetValueOrDefault("race", "loop");
        if (options.ContainsKey("host") || options.ContainsKey("join") || options.ContainsKey("guest")) ToMenu();
        if (Enum.TryParse(options.GetValueOrDefault("host", ""), true, out GameMode m))
        {
            HostRoom(m);
            for (int i = 0; i < Number("friends", 1); i++) standIns.Add(new StandIn(i, new IPEndPoint(IPAddress.Loopback, int.Parse(options.GetValueOrDefault("port", NetRules.Port.ToString())))));
            return true;
        }
        if (Enum.TryParse(options.GetValueOrDefault("guest", ""), true, out GameMode g))
        {
            // One copy is enough: the room and its host are stand-ins, and this game is the friend who joins.
            const string key = "stand-in";
            standInRoom = new GameHost(new RoomSettings { Name = "Ann's room", Mode = g, World = ChosenWorld().Key, Loop = settings.Layout == "loop", Laps = settings.Laps }, key, 0);
            var at0 = new IPEndPoint(IPAddress.Loopback, standInRoom.Port);
            standIns.Add(new StandIn(0, at0, key));
            JoinRoom(at0);
            return true;
        }
        if (options.TryGetValue("join", out string? at) && JoinCode.Decode(at) is { } room)
        {
            JoinRoom(room);
            return true;
        }
        if (!options.ContainsKey("race")) return false;
        StartRace();
        return true;
    }

    private void DevelopRound(double dt)
    {
        if (options.ContainsKey("until") && Time.GetTicksMsec() / 1000.0 > Number("until", 60))
        {
            GD.Print($"END {phase}, screen {menus.Current}, others {string.Join("; ", others.Select(o => $"{o.Pilot} {(o.Flying ? "flying" : "away")} {o.Jet.Position.DistanceTo(jet.Position):0} m off, {o.Jet.Flight.Telemetry.Speed:0} m/s"))}");
            GetTree().Quit();
        }
        if (options.ContainsKey("self") && phase == Phase.Flying && autopilot is null)
        {
            TakeStick();
            selfFlown = true;
        }
        foreach (StandIn s in standIns) s.Update(dt, world, jet, net);
        if (net is not { Link: Link.Open } n || n.Room.Phase != RoomPhase.Lobby) return;
        if ((options.ContainsKey("join") || options.ContainsKey("guest")) && n.Self?.Ready == false) n.SendReady(true);
        if (options.ContainsKey("kills") && n.IsHost && n.Room.Settings.KillsToWin != (int)Number("kills", 3)) n.SendSettings(n.Room.Settings with { KillsToWin = (int)Number("kills", 3) });
        if (options.ContainsKey("host") && !options.ContainsKey("stay") && !begun && n.Room.Players.Count >= Number("expect", Number("friends", 1) + 1) && Blockless(n))
        {
            begun = true;
            n.Begin();
        }
    }

    private string reported = "";

    /// <summary>Writes down every change of the room.</summary>
    private void Report(GameClient n)
    {
        if (!development) return;
        string now = $"ROUND I am {n.Me}, {n.Link} {n.Reason} {n.Room.Phase} {n.Room.Settings.Mode}, winner {n.Room.Winner}: " + string.Join("; ", n.Room.Players.Select(p => $"{p.Id} {p.Jet}{(p.Ready ? " ready" : "")}{(p.Playing ? " playing" : "")}{(p.Loaded ? " loaded" : "")} gates {p.Gates} won {p.Kills}/{p.Deaths} {p.Finish:0.0}"));
        if (now != reported) GD.Print($"{Time.GetTicksMsec() / 1000.0:0.0} s, {phase}, {others.Count} others: {reported = now}");
    }

    private bool selfFlown;
    private static bool Blockless(GameClient n) => n.Room.Players.All(p => p.Id == n.Me || p.Ready);

    /// <summary>A second pilot without a second game, to see what friends look like. Never part of a real flight.</summary>
    private sealed class StandIn
    {
        private readonly GameClient client;
        private readonly int number;
        private double time, tell;
        private bool loaded, go, started;
        private int shots;

        public StandIn(int number, IPEndPoint at, string key = "")
        {
            this.number = number;
            string[] jets = { "su57", "typhoon", "f14", "f22", "gripen", "f35", "f15" };
            client = new GameClient(at, new Greeting(NetRules.Version, new[] { "Ann", "Ben", "Cleo", "Dan", "Eva", "Finn", "Gus" }[number % 7], jets[number % jets.Length], "{\"Wrap\":" + (number + 1) % 4 + "}"), key);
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
                if (client.IsHost && room.Players.Count > 1 && Blockless(client) && !started)
                {
                    started = true;
                    client.Begin();
                }
                return;
            }
            if (!loaded)
            {
                loaded = true;
                client.Loaded();
                if (client.IsHost && room.Settings.Mode == GameMode.Race) client.SendCourse(ClassicCourses.All.First(c => c.Loop == room.Settings.Loop));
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
            if (shots == 70) client.SendCombat(new CombatMessage(CombatKind.Launch, host.Me, 1, p.Clone().AddScaledVector(f, 1500).Add(new Vec3(0, 60)), f.Clone().MultiplyScalar(-600)));
            if (shots == 150) client.SendCombat(new CombatMessage(CombatKind.GunHit, host.Me, Damage: 0.3));
            if (shots == 200 && number == 0) client.SendCombat(new CombatMessage(CombatKind.Destroyed, host.Me, At: at, Cause: DeathCause.Gun));
        }
    }
}
