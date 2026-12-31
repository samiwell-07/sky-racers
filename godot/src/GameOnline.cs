using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>Flying with friends: the room, their jets, and dogfights.</summary>
public sealed partial class Game
{
    private const int PoseEvery = 6;
    private readonly Online online = new();
    private GameClient? net => online.Client;
    private GameClient? heard;
    /// <summary>This round is being loaded or flown.</summary>
    private bool roundOn, courseSent, loadedSent;
    private double? go;
    private double poseClock, shieldLeft, outside, hurtAt = -99;
    private int poseIn, hurtBy = -1, shotBefore;
    private DeathCause fate = DeathCause.Crash;
    private WeaponSystem? weapons;
    private ArmsView? arms;
    private Combatant? fighter;
    private readonly List<Combatant> enemies = new();

    // ------------------------------------------------------------------ the room

    private Greeting Hello => new(NetRules.Version, settings.PlayerName, settings.JetId, JsonSerializer.Serialize(settings.Look));

    private static JetLook LookOf(string text)
    {
        try
        {
            if (text.Length > 0 && JsonSerializer.Deserialize<JetLook>(text) is { } l && Enum.IsDefined(l.Wrap) && Enum.IsDefined(l.Canopy)) return l with { Number = string.Concat((l.Number ?? "").Where(char.IsAsciiDigit).Take(3)) };
        }
        catch (JsonException) { }
        return JetLook.Factory;
    }

    private void HostRoom(GameMode wanted)
    {
        WorldSpec spec = ChosenWorld();
        settings.Save();
        var s = new RoomSettings
        {
            Name = $"{settings.PlayerName}'s room", Mode = wanted, MaxPlayers = wanted == GameMode.Dogfight ? DogfightRules.MaxPlayers : NetRules.MaxPlayers, World = spec.Key, Seed = spec.IsClassic ? "" : settings.Seed,
            Hour = settings.TimeOfDay, Clouds = settings.Clouds, Rain = settings.Rain, Wind = settings.WindSpeed, WindFrom = settings.WindDirection, Gusts = settings.Turbulence,
            Difficulty = Enum.TryParse(settings.Difficulty, true, out RaceDifficulty d) ? d : RaceDifficulty.Medium, Loop = settings.Layout == "loop", Laps = settings.Laps,
        };
        online.Notice = "";
        if (online.Open(s, Hello, settings.OpenToInternet)) menus.Open(Screen.Room);
    }

    private void JoinRoom(System.Net.IPEndPoint at)
    {
        settings.Save();
        online.Notice = "";
        online.Join(at, Hello);
        menus.Open(Screen.Room);
    }

    /// <summary>Out of the room, back to the list of rooms.</summary>
    private void LeaveRoom(string why = "")
    {
        bool flying = roundOn;
        online.Leave();
        online.Notice = why;
        EndRound();
        if (flying || menus.Current is Screen.Room or Screen.Results or Screen.Pause)
        {
            ToMenu();
            menus.Open(Screen.Online);
        }
    }

    private void EndRound()
    {
        ClearRound();
        (roundOn, courseSent, loadedSent, go, rules, mode) = (false, false, false, null, null, GameMode.Free);
    }

    /// <summary>Every frame, whatever is on screen.</summary>
    private void Listen()
    {
        if (net is not { } n) return;
        if (heard != n)
        {
            heard = n;
            n.RoomChanged += RoomChanged;
            n.Go += seconds => go = seconds;
            n.CourseCame += c => plan ??= c;
            n.Moved += (id, p) => others.Find(o => o.Id == id)?.Poses.Add(p, n.Now);
            n.Fought += Fought;
        }
        n.Update();
    }

    private void RoomChanged()
    {
        if (net is not { } n) return;
        Report(n);
        if (n.Link == Link.Ended)
        {
            LeaveRoom(n.Reason);
            return;
        }
        RoomPlayer? me = n.Self;
        bool playing = me is { Playing: true } && n.Room.Phase != RoomPhase.Lobby;
        if (playing && !roundOn)
        {
            EndRound();
            (roundOn, rules, mode, mySlot) = (true, n.Room.Settings, n.Room.Settings.Mode, me!.Slot);
            LoadRound(WorldSpec.Parse(rules.World) ?? WorldSpec.Classic);
        }
        else if (!playing && roundOn)
        {
            EndRound();
            ToMenu();
            menus.Open(Screen.Room);
        }
        else if (roundOn && phase == Phase.Flying)
        {
            MatchFriends();
            if (mode == GameMode.Dogfight && n.Room.Winner != 0 && !roundOver)
            {
                hud.Say(n.Room.Winner == n.Me ? "YOU WIN THE FIGHT" : $"{n.Room.Find(n.Room.Winner)?.Name} wins the fight", 3);
                sound.Play("go", 0.7f, 1.2f);
                TakeStick();
                roundOver = true;
                resultsIn = 3;
            }
        }
        menus.RoomChanged();
    }

    /// <summary>One jet for every friend who is flying, and none for those who left.</summary>
    /// <returns>True when all are there.</returns>
    private bool MatchFriends(int most = 99)
    {
        RoomState room = net!.Room;
        foreach (OtherJet gone in others.Where(o => room.Find(o.Id) is not { Playing: true }).ToArray())
        {
            if (gone.Flying) hud.Say($"{gone.Pilot} left", 2);
            Remove(gone);
            others.Remove(gone);
            enemies.Remove(gone.Fighter);
        }
        foreach (RoomPlayer p in room.Players)
        {
            if (!p.Playing || p.Id == net.Me) continue;
            OtherJet? o = others.Find(x => x.Id == p.Id);
            if (o is null)
            {
                if (most-- <= 0) return false;
                o = new OtherJet(p.Id, p.Name, JetCatalog.Get(rules!.Jet.Length > 0 ? rules.Jet : p.Jet), LookOf(p.Look), world.Air, mode == GameMode.Dogfight) { Slot = p.Slot };
                if (course is not null) o.Race = new RaceProgress(course.Gates.Count, RaceLaps);
                scene!.AddChild(o.View);
                others.Add(o);
                enemies.Add(o.Fighter);
                if (phase == Phase.Flying) hud.Say($"{p.Name} joins", 2);
            }
            o.Race?.Set(p.Gates, p.Penalties, p.Finish is not null, p.Finish ?? 0);
        }
        return true;
    }

    private bool PreparedOnline()
    {
        if (!MatchFriends(1)) return false;
        if (mode == GameMode.Dogfight && weapons is null)
        {
            SpawnPoint s = world.World.AirSpawn;
            int pilots = net!.Room.Players.Count(p => p.Playing);
            double zone = DogfightRules.ZoneRadius(pilots);
            weapons = new WeaponSystem(net.Me, (uint)dice.Next()) { Pickups = Pickup.Around(s.X, s.Z, zone, world.Ground) };
            JetDesign shape = JetDesign.Get(jet.Definition.Id);
            weapons.Muzzle = new Vec3(0.9, 0.1, -shape.Center + 2.2);
            fighter = new Combatant(net.Me);
            arms = new ArmsView(weapons, world.Air, new Vector3((float)s.X, 0, (float)s.Z), (float)zone);
            scene!.AddChild(arms);
        }
        if (!world.Settled && go is null) return false;
        if (!loadedSent)
        {
            loadedSent = true;
            net!.Loaded();
        }
        string[] slow = net!.Room.Players.Where(p => p.Playing && !p.Loaded).Select(p => p.Name).ToArray();
        loadingText = slow.Length == 0 ? "Everyone is here" : $"Waiting for {string.Join(", ", slow)}";
        return go is not null;
    }

    // ------------------------------------------------------------------ every physics step

    private void TellPose(double dt)
    {
        if (net is not { } n || !roundOn) return;
        // An even clock: several steps are worked out in one go, but they are not the same moment.
        poseClock += dt;
        double off = n.Now - poseClock;
        poseClock = Math.Abs(off) > 0.5 ? n.Now : poseClock + off * 0.02;
        shieldLeft = Math.Max(0, shieldLeft - dt);
        if (--poseIn > 0) return;
        poseIn = PoseEvery;
        n.SendPose(jet.Snapshot(poseClock) with { Lights = jetView.LightsOn, Alive = respawn <= 0, Shield = shieldLeft > 0 });
    }

    /// <summary>The player's place at the edge of the fight.</summary>
    private (Vec3 At, Quat Turn, Vec3 Velocity) FightPlace(double left)
    {
        SpawnPoint s = world.World.AirSpawn;
        int pilots = Math.Max(2, others.Count + 1);
        // Later on, everyone comes back as far from the others as possible.
        int slot = countdown > 0 || others.Count == 0 ? mySlot : Enumerable.Range(0, pilots).OrderByDescending(i =>
        {
            var (px, pz, _) = DogfightRules.Place(s.X, s.Z, i, pilots);
            return others.Where(o => o.Flying).Select(o => MathUtil.Hypot(o.Jet.Position.X - px, o.Jet.Position.Z - pz)).DefaultIfEmpty(0).Min();
        }).First();
        var (x, z, heading) = DogfightRules.Place(s.X, s.Z, slot % pilots, pilots);
        double top = double.NegativeInfinity, speed = Math.Clamp(StartSpeed, 170, 220), dx = -Math.Sin(heading), dz = -Math.Cos(heading);
        for (int k = -4; k <= 6; k++) top = Math.Max(top, world.Ground.GetSurfaceHeight(x + dx * k * 200, z + dz * k * 200));
        return (new Vec3(x - dx * speed * left, top + DogfightRules.SpawnHeight, z - dz * speed * left), new Quat().SetFromEulerYXZ(0, heading, 0), new Vec3(dx * speed, 0, dz * speed));
    }

    private void StepFight(double dt)
    {
        if (weapons is not { } w || fighter is not { } me) return;
        FlightState s = jet.Flight.State;
        me.Position.Copy(s.Position);
        me.Velocity.Copy(s.Velocity);
        me.Orientation.Copy(s.Orientation);
        (me.Hot, me.Alive) = (jet.Flight.Telemetry.Afterburner, respawn <= 0);
        bool armed = !HandsOff && net!.Room.Winner == 0;
        var trigger = armed ? new Trigger(controls.Held(GameAction.Gun) || options.ContainsKey("fire"), controls.Pressed(GameAction.Missile), controls.Held(GameAction.Missile), controls.Pressed(GameAction.Flares)) : default;
        w.Update(dt, me, enemies, trigger, world.Ground.GetSurfaceHeight);
        foreach (CombatMessage m in w.Outbox) net!.SendCombat(m);
        w.Outbox.Clear();
        SpawnPoint c = world.World.AirSpawn;
        bool outsideNow = respawn <= 0 && !HandsOff && (MathUtil.Hypot(s.Position.X - c.X, s.Position.Z - c.Z) > DogfightRules.ZoneRadius(others.Count + 1) || s.Position.Y > DogfightRules.Ceiling);
        outside = outsideNow ? outside + dt : Math.Max(0, outside - dt * 4);
        if (outside < DogfightRules.OutOfZoneSeconds) return;
        outside = 0;
        fate = DeathCause.Zone;
        Crash(CrashReason.Building);
    }

    /// <summary>The player's jet is lost: whoever hit it last gets the point.</summary>
    private void TellLoss()
    {
        if (mode != GameMode.Dogfight || net is not { } n) return;
        int by = time - hurtAt < DogfightRules.KillCreditSeconds ? hurtBy : -1;
        n.SendCombat(new CombatMessage(CombatKind.Destroyed, by, At: jet.Position.Clone(), Cause: fate));
        hud.Say(by >= 0 && n.Room.Find(by) is { } p ? $"{p.Name} got you" : fate == DeathCause.Zone ? "You left the fight" : "You crashed", 2.6);
        (hurtBy, hurtAt, fate) = (-1, -99, DeathCause.Crash);
    }

    private void Fought(int from, CombatMessage m)
    {
        if (!roundOn || weapons is null) return;
        if (m.Kind != CombatKind.Destroyed)
        {
            if (m.Kind != CombatKind.Respawned) weapons.Receive(from, m);
            return;
        }
        OtherJet? o = others.Find(x => x.Id == from);
        Vector3 at = m.At is { } p ? ToGodot(p) : o?.Place ?? Vector3.Zero;
        float ground = (float)world.Ground.GetSurfaceHeight(at.X, at.Z);
        bool high = at.Y > ground + 25;
        if (o is not null)
        {
            o.Flying = o.Fighter.Alive = false;
            wrecks.Explode(at with { Y = Math.Max(at.Y, ground) }, ToGodot(o.Jet.Flight.State.Velocity), !high && world.World.WaterLevelAt(at.X, at.Z) > world.World.HeightAt(at.X, at.Z), o.Jet.Definition.Paint, high);
        }
        Far("explosion", at, 2600);
        string name = o?.Pilot ?? "Someone";
        hud.Say(m.Target == net!.Me ? $"You shot down {name}" : net.Room.Find(m.Target) is { } by ? $"{by.Name} shot down {name}" : $"{name} crashed", 2.6);
        if (m.Target == net.Me) sound.Play("go", 0.6f, 1.1f);
    }

    // ------------------------------------------------------------------ every frame

    private void ShowFight(double dt)
    {
        WeaponSystem w = weapons!;
        foreach (CombatEvent e in w.Events)
        {
            Vector3 at = ToGodot(e.At);
            switch (e.Kind)
            {
                case CombatEventKind.Shot when e.Mine:
                    arms!.Fire(at);
                    view.Impulse = Math.Max(view.Impulse, 0.12);
                    break;
                case CombatEventKind.Shot when ++shotBefore % 3 == 0:
                    Far("shot", at, 700, 0.92f + GD.Randf() * 0.12f);
                    break;
                case CombatEventKind.Impact:
                    arms!.Strike(at);
                    break;
                case CombatEventKind.Launch:
                    if (e.Mine) sound.Play("launch", 0.8f);
                    else Far("launch", at, 1500, 0.9f);
                    break;
                case CombatEventKind.Flares:
                    if (e.Mine) sound.Play("flare", 0.6f);
                    break;
                case CombatEventKind.Hit:
                    hud.Fight?.Hit();
                    sound.Play("mark", 0.5f, e.Cause == DeathCause.Missile ? 0.8f : 1.2f);
                    break;
                case CombatEventKind.Damaged:
                    Hurt(e);
                    break;
                case CombatEventKind.Explosion:
                    arms!.Burst(at);
                    Far("explosion", at, 1300, 1.25f);
                    break;
                case CombatEventKind.Decoyed:
                    hud.Say("Your missile follows a flare", 1.6);
                    break;
                case CombatEventKind.Pickup when e.Mine:
                    if (w.Pickups[e.Index].Kind == PickupKind.Repair) jet.Damage.Heal(0.5);
                    hud.Say(w.Pickups[e.Index].Kind switch { PickupKind.Repair => "Repaired", PickupKind.Missiles => "Two more missiles", _ => "Ten more flares" }, 1.6);
                    sound.Play("gate", 0.6f, 1.2f);
                    break;
            }
        }
        w.Events.Clear();
        double ahead = respawn > 0 || phase != Phase.Flying ? 0 : (Engine.GetPhysicsInterpolationFraction() - 1) / Engine.PhysicsTicksPerSecond;
        arms!.Refresh(view.Camera.GlobalPosition, ahead, dt);
        FightPicture f = hud.Fight ??= new FightPicture();
        (f.Heat, f.Overheated, f.Missiles, f.Flares, f.Lock, f.Locked) = (w.Gun.Heat, w.Gun.Overheated, w.MissilesLeft, w.FlaresLeft, w.Seeker.Progress, w.Seeker.Locked);
        f.OutsideLeft = outside > 0.2 ? DogfightRules.OutOfZoneSeconds - outside : null;
        f.Shield = shieldLeft;
        f.Incoming = w.Incoming is { } m ? (ToGodot(m.Position), m.Position.DistanceTo(jet.Position)) : null;
        f.Jets.Clear();
        f.Lead = null;
        // Once somebody has won, only the names stay.
        if (roundOver) (f.Lock, f.Locked, f.Incoming, f.OutsideLeft) = (0, false, null, null);
        foreach (OtherJet o in others)
        {
            if (!o.Flying) continue;
            bool target = !roundOver && o.Id == w.Seeker.Target;
            double far = o.Jet.Position.DistanceTo(jet.Position);
            f.Jets.Add((o.Place, o.Pilot, far, target, o.Jet.Damage.Health, o.Shield));
            if (far < GunRules.Range && fighter is not null && Aim.Off(jet.Position, Aim.Forward(jet.Flight.State.Orientation), o.Jet.Position) < 0.6 && Aim.Lead(fighter, o.Fighter) is { } lead) f.Lead = ToGodot(lead);
        }
        hud.Top.Clear();
        foreach (RoomPlayer p in net!.Room.Ranking()) hud.Top.Add((p.Id == net.Me ? "YOU" : p.Name.ToUpperInvariant(), $"{p.Kills}"));
        data.Line1 = $"MSL {w.MissilesLeft}  FLR {w.FlaresLeft}";
        data.Line2 = w.Gun.Overheated ? "GUN HOT" : $"GUN {100 - w.Gun.Heat * 100:0}%";
    }

    private void Hurt(CombatEvent e)
    {
        if (shieldLeft > 0 || respawn > 0 || HandsOff) return;
        (hurtBy, hurtAt) = (e.Who, time);
        view.Impulse = e.Cause == DeathCause.Missile ? 1.6 : Math.Max(view.Impulse, 0.55);
        sound.Play("hit", e.Cause == DeathCause.Missile ? 1 : 0.7f, 0.9f + GD.Randf() * 0.2f);
        if (!jet.Damage.Apply(e.Damage)) return;
        fate = e.Cause;
        Crash(CrashReason.Ground);
    }

    private void FightContacts()
    {
        foreach (OtherJet o in others)
            if (o.Flying) data.Contacts.Add(new Contact(mode == GameMode.Dogfight ? ContactKind.Enemy : o.Brain is null ? ContactKind.Player : ContactKind.Rival, o.Jet.Position, o.Pilot));
        if (course is not null && race is { Finished: false } p)
        {
            for (int i = 0; i < course.Gates.Count; i++) if (i != p.GateIndex) data.Contacts.Add(new Contact(ContactKind.Gate, course.Gates[i].Center));
            data.Contacts.Add(new Contact(ContactKind.NextGate, course.Gates[p.GateIndex].Center));
        }
        if (weapons is null) return;
        foreach (Pickup k in weapons.Pickups) if (k.Away <= 0) data.Contacts.Add(new Contact(ContactKind.Pickup, k.Position));
        foreach (ForeignMissile m in weapons.Foreign) data.Contacts.Add(new Contact(ContactKind.Missile, m.Position));
    }
}
