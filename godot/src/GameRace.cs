using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>Races and what they share with the online modes: the others in the air, the start, the results.</summary>
public sealed partial class Game
{
    private static readonly string[] CallSigns = { "Falcon", "Nova", "Blaze", "Echo", "Rook", "Storm", "Comet", "Lynx" };
    /// <summary>The jets of computer pilots: those that turn well enough for a race.</summary>
    private static readonly string[] RacingJets = { "f16", "f22", "su57", "typhoon", "gripen", "su47", "f15", "fa18", "f35" };
    private const double StartCountdown = 4;
    private static readonly (double Aside, double Up)[] Lanes = { (-17, 9), (17, -8), (-16, -9), (17, 9), (0, 14) };

    private GameMode mode;
    /// <summary>What the host chose, while flying online; it does not touch the player's own settings.</summary>
    private RoomSettings? rules;
    private readonly List<OtherJet> others = new();
    private readonly RecordBook book = new();
    private readonly System.Random dice = new();
    private Task<CourseDef>? inventing;
    private CourseDef? plan;
    private ResolvedCourse? course;
    private GateView? gates;
    private RaceProgress? race;
    private GhostData? ghost, recording;
    private OtherJet? ghostJet;
    private double raceTime, countdown, raceSpeed, resultsIn;
    private int mySlot, called, myPlace;
    private AiPilot? autopilot;
    private readonly Vec3[] pointsBefore = new Vec3[Aircraft.PointCount];
    private string loadingText = "";
    /// <summary>I have finished, or somebody has won.</summary>
    private bool roundOver;

    private double Hour => rules?.Hour ?? settings.TimeOfDay;
    private double Rainfall => rules?.Rain ?? settings.Rain;
    private double Cloudiness => rules?.Clouds ?? settings.Clouds;
    private WeatherSettings Winds => rules is { } r ? new WeatherSettings(r.Wind, r.WindFrom, r.Gusts) : settings.Weather;
    private string MyJet => rules is { Jet.Length: > 0 } r ? r.Jet : settings.JetId;
    private RaceDifficulty Difficulty => rules?.Difficulty ?? (Enum.TryParse(settings.Difficulty, true, out RaceDifficulty d) ? d : RaceDifficulty.Medium);
    private bool LoopCourse => rules?.Loop ?? settings.Layout == "loop";
    private int RaceLaps => plan!.Laps(rules?.Laps ?? settings.Laps);
    private bool Racing => mode == GameMode.Race && race is not null;
    /// <summary>The results are on screen, or a menu while friends fly on: a computer pilot holds the stick.</summary>
    private bool HandsOff => autopilot is not null;

    private void StartRace()
    {
        (mode, rules) = (GameMode.Race, null);
        settings.Save();
        LoadRound(ChosenWorld());
    }

    /// <summary>The loading screen, and behind it everything a flight needs.</summary>
    private void LoadRound(WorldSpec spec)
    {
        ClearRound();
        Load(spec, TakeOver);
        if (scene is null || spec != shownWorld) return;
        // The same world as before: only the rest is missing.
        whenReady = () =>
        {
            ApplySettings();
            whenReady = TakeOver;
        };
    }

    /// <summary>Removes everything that belongs to one race or fight.</summary>
    private void ClearRound()
    {
        foreach (OtherJet o in others) Remove(o);
        others.Clear();
        if (ghostJet is not null) Remove(ghostJet);
        ghostJet = null;
        gates?.QueueFree();
        arms?.QueueFree();
        (gates, arms, weapons) = (null, null, null);
        (inventing, plan, course, race, ghost, recording, autopilot) = (null, null, null, null, null, null, null);
        (countdown, resultsIn, raceTime, called, roundOver) = (0, 0, 0, 0, false);
        hud.Top.Clear();
        hud.Tags.Clear();
        hud.Fight = null;
        hud.NextGate = null;
        data.Gate = null;
        data.Line1 = data.Line2 = "";
    }

    private void Remove(OtherJet o)
    {
        if (o.View.GetParent() is { } p) p.RemoveChild(o.View);
        o.View.QueueFree();
    }

    /// <summary>Called every frame of the loading screen once the world stands; true when the flight can begin.</summary>
    private bool Prepared()
    {
        loadingText = "Building the world";
        if (mode == GameMode.Race && course is null)
        {
            loadingText = "Laying out the course";
            if (plan is null)
            {
                if (net is not null && !net.IsHost) return false;
                WorldSpec spec = shownWorld;
                RaceDifficulty difficulty = Difficulty;
                bool loop = LoopCourse;
                inventing ??= Task.Run(() => RecordBook.Course(spec, difficulty, loop));
                if (!inventing.IsCompleted) return false;
                if (inventing.IsFaulted)
                {
                    GD.PushError($"No course: {inventing.Exception}");
                    if (net is not null) LeaveRoom("This race could not be prepared.");
                    else ToMenu();
                    return false;
                }
                // Online, the course comes back from the room, so that everyone surely has the same.
                if (net is null) plan = inventing.Result;
                else if (!courseSent)
                {
                    courseSent = true;
                    net.SendCourse(inventing.Result);
                }
                return false;
            }
            course = new ResolvedCourse(plan, world.Ground);
            gates = new GateView(course);
            scene!.AddChild(gates);
            return false;
        }
        if (net is not null) return PreparedOnline();
        if (mode != GameMode.Race) return true;
        // One jet per frame, so that the loading bar keeps moving.
        loadingText = "Calling the pilots";
        if (others.Count < settings.Rivals)
        {
            AddRival(others.Count);
            return false;
        }
        return true;
    }

    private void AddRival(int slot)
    {
        string[] free = RacingJets.Where(id => others.All(o => o.Jet.Definition.Id != id)).ToArray();
        JetDefinition def = JetCatalog.Get(free[dice.Next(free.Length)]);
        string name = CallSigns.Where(n => others.All(o => o.Pilot != n)).OrderBy(_ => dice.Next()).First();
        Wrap[] wraps = Enum.GetValues<Wrap>();
        var look = new JetLook(wraps[dice.Next(wraps.Length)], dice.Next(3) == 0, CanopyTint.Factory, dice.Next(1, 100).ToString());
        double skill = Math.Clamp(settings.RivalSkill + (dice.NextDouble() - 0.5) * 0.14, 0.1, 1);
        var o = new OtherJet(-1 - slot, name, def, look, world.Air, false)
        {
            Slot = slot, Brain = new AiPilot(skill, (uint)dice.Next(), world.Ground, world.Props) { TargetSpeed = AiSpeed.For(def, Difficulty) * (0.88 + 0.14 * skill) },
        };
        scene!.AddChild(o.View);
        others.Add(o);
    }

    /// <summary>Everyone to the start.</summary>
    private void ResetRace()
    {
        race = new RaceProgress(course!.Gates.Count, RaceLaps);
        (raceTime, resultsIn, called, autopilot, myPlace, roundOver) = (0, 0, 0, null, -1, false);
        if (net is null) mySlot = others.Count;
        raceSpeed = Math.Clamp(AiSpeed.For(jet.Definition, Difficulty), 150, 220);
        foreach (OtherJet o in others)
        {
            o.Race = new RaceProgress(course.Gates.Count, RaceLaps);
            if (o.Brain is null) continue;
            o.Brain.Reset();
            (o.Flying, o.Away) = (true, 0);
            o.View.ResetTrails();
            var (at, turn, v) = course.Grid(o.Slot, raceSpeed, countdown);
            o.Jet.Reset(at, turn, raceSpeed, 0.75);
        }
        string key = RecordBook.Key(plan!, RaceLaps);
        recording = new GhostData { JetId = jet.Definition.Id };
        ghost = settings.ShowGhost ? book.Ghost(key) : null;
        if (ghostJet is not null && ghostJet.Jet.Definition.Id != ghost?.JetId)
        {
            Remove(ghostJet);
            ghostJet = null;
        }
        if (ghost is not null && ghostJet is null) scene!.AddChild((ghostJet = new OtherJet(-100, "Best", JetCatalog.Get(ghost.JetId), JetLook.Factory, world.Air, false, 0.3f)).View);
    }

    // ------------------------------------------------------------------ every physics step

    /// <summary>Computer pilots, friends and the ghost.</summary>
    private void MoveOthers(double dt)
    {
        foreach (OtherJet o in others)
        {
            if (o.Brain is null)
            {
                bool away = !o.Flying;
                o.Follow(poseClock, dt);
                if (away && o.Flying) weapons?.Moved(o.Id);
                continue;
            }
            if (countdown > 0)
            {
                var (at, turn, v) = course!.Grid(o.Slot, raceSpeed, countdown);
                o.Jet.Carry(at, turn, v);
                continue;
            }
            if (!o.Flying)
            {
                if ((o.Away -= dt) > 0) continue;
                var (at, heading) = course!.Before(o.Race!.GateIndex, world.Ground);
                o.Jet.Reset(at, new Quat().SetFromEulerYXZ(0, heading, 0), Math.Min(o.Brain.TargetSpeed, 190), 0.7);
                o.Brain.Reset();
                o.View.ResetTrails();
                o.Flying = true;
            }
            weather.Apply(o.Jet.Flight, 200);
            o.Jet.FixedUpdate(dt, Steer(o.Brain, o.Jet, o.Race, dt, o.Slot));
            if (Racing && !o.Race!.Finished) o.CountGates(course!.Gates, raceTime, dt);
            Vec3 p = o.Jet.Position;
            if (p.Y > world.Ground.GetSurfaceHeight(p.X, p.Z) + 1.5) continue;
            (o.Flying, o.Away) = (false, 2.5);
            wrecks.Explode(ToGodot(p), ToGodot(o.Jet.Flight.State.Velocity), world.World.WaterLevelAt(p.X, p.Z) > world.World.HeightAt(p.X, p.Z), o.Jet.Definition.Paint);
            Far("explosion", ToGodot(p), 900);
        }
        if (ghostJet is null || ghost is null || countdown > 0) return;
        var place = new Vec3();
        var pose = new Quat();
        ghostJet.Flying = ghost.Sample(raceTime, place, pose) && raceTime > 0;
        if (ghostJet.Flying) ghostJet.Jet.Carry(place, pose, new Vec3());
    }

    /// <summary>A computer pilot's stick: through the gates, or straight on once there are none left.</summary>
    /// <param name="lane">Everyone has his own way through the gates, so that they do not fly through each other.</param>
    private FlightControls Steer(AiPilot brain, Aircraft plane, RaceProgress? p, double dt, int lane = -1)
    {
        Waypoint Through(Gate g)
        {
            var (aside, up) = lane < 0 ? (0, 0) : Lanes[lane % Lanes.Length];
            return new Waypoint(g.Center.Clone().AddScaledVector(g.Side, aside).Add(new Vec3(0, up)), g.Normal);
        }
        if (course is not null && p is not null && (!p.Finished || plan!.Loop))
        {
            int n = course.Gates.Count, i = p.Finished ? NearestGate(plane) : p.GateIndex;
            bool more = plan!.Loop || i + 1 < n;
            return brain.Fly(plane, Through(course.Gates[i]), more ? Through(course.Gates[(i + 1) % n]) : null, dt);
        }
        FlightState s = plane.Flight.State;
        Vec3 ahead = Aim.Forward(s.Orientation).SetY(0);
        if (ahead.LengthSq() < 1e-4) ahead.Set(0, 0, -1);
        ahead.Normalize();
        // Friends' fights and free flights stay near their middle.
        Vec3 home = new Vec3(world.World.AirSpawn.X, 0, world.World.AirSpawn.Z).Sub(s.Position).SetY(0);
        if (home.Length() > 2400) ahead.Lerp(home.Normalize(), 0.5).Normalize();
        Vec3 to = s.Position.Clone().AddScaledVector(ahead, 1800);
        to.Y = Math.Max(world.Ground.GetSurfaceHeight(to.X, to.Z), world.Ground.GetSurfaceHeight(s.Position.X, s.Position.Z)) + 450;
        return brain.Fly(plane, new Waypoint(to, ahead), null, dt);
    }

    /// <summary>The gate a jet that flies on after the race meets next.</summary>
    private int NearestGate(Aircraft plane)
    {
        Vec3 f = Aim.Forward(plane.Flight.State.Orientation);
        int best = 0;
        double least = double.PositiveInfinity;
        for (int i = 0; i < course!.Gates.Count; i++)
        {
            Vec3 way = new Vec3().SubVectors(course.Gates[i].Center, plane.Position);
            double far = way.Length() * (way.Dot(f) < 0 ? 4 : 1);
            if (far < least) (least, best) = (far, i);
        }
        return best;
    }

    /// <summary>The field flies toward the line while the numbers run down.</summary>
    private void CountDown(double dt)
    {
        countdown -= dt;
        int number = (int)Math.Ceiling(countdown);
        if (number != called && number is > 0 and <= 3)
        {
            called = number;
            hud.Say(number.ToString(), 0.9);
            sound.Play("count", 0.6f);
        }
        Vec3 at, v;
        Quat turn;
        if (mode == GameMode.Race) (at, turn, v) = course!.Grid(mySlot, raceSpeed, Math.Max(0, countdown));
        else (at, turn, v) = FightPlace(Math.Max(0, countdown));
        jet.Carry(at, turn, v);
        jet.Flight.Telemetry.Speed = v.Length();
        jet.Flight.State.Throttle = 0.75;
        if (countdown > 0) return;
        countdown = 0;
        jet.Reset(at, turn, v.Length(), 0.8);
        foreach (OtherJet o in others) if (o.Brain is not null) o.Jet.Reset(o.Jet.Position.Clone(), o.Jet.Flight.State.Orientation.Clone(), raceSpeed, 0.8);
        hud.Say("GO!", 1.2);
        sound.Play("go", 0.7f);
    }

    /// <summary>After the player's own step: did he pass a gate?</summary>
    private void CountMyGates(double dt)
    {
        if (race is not { Finished: false } p) return;
        recording?.Record(raceTime, jet.Position, jet.Flight.State.Orientation);
        jet.WorldPoints(pointsBefore, true);
        GateResult r = p.Update(pointsBefore, points, course!.Gates, raceTime, dt);
        if (!r.Happened) return;
        gates?.Flash(r.Gate);
        int done = p.GatesDone - 1;
        string gap = ghost?.Gap(done, p.Splits[done], p.PenaltySplits[done]) is { } g ? $"  {g:+0.0;-0.0} s" : "";
        if (r.Missed) hud.Say("Missed a gate: 3 s penalty", 2);
        else if (r.LapDone && !r.Finished) hud.Say(p.Lap == p.Laps ? $"Last lap{gap}" : $"Lap {p.Lap}{gap}", 2);
        else if (gap.Length > 0 && !r.Finished) hud.Say(gap.Trim(), 1.1);
        sound.Play(r.Missed ? "miss" : "gate", 0.6f, r.LapDone ? 1.33f : 1);
        net?.SendProgress(new RaceReport(p.GatesDone, p.Penalties, p.Finished ? p.FinishTime : null));
        if (r.Finished) FinishRace();
    }

    private void FinishRace()
    {
        RaceProgress p = race!;
        string key = RecordBook.Key(plan!, RaceLaps);
        GhostData? old = book.Ghost(key);
        if (development) book.Stored = false;
        myPlace = book.Add(key, p.FinishTime, jet.Definition.Id);
        if (recording is not null && (old is null || p.FinishTime < old.Time))
        {
            recording.Time = p.FinishTime;
            recording.Splits.AddRange(p.Splits);
            recording.Penalties.AddRange(p.PenaltySplits);
            book.SaveGhost(key, recording);
        }
        recording = null;
        hud.Say($"FINISHED  {Clock(p.FinishTime)}", 3);
        sound.Play("go", 0.7f, 1.2f);
        TakeStick();
        roundOver = true;
        resultsIn = 2.6;
    }

    /// <summary>A computer pilot takes over, so that the world goes on behind a menu.</summary>
    private void TakeStick() => autopilot ??= new AiPilot(0.8, 7, world.Ground, world.Props) { TargetSpeed = Math.Clamp(raceSpeed, 170, 230) };

    public static string Clock(double t) => t < 0 ? "-" : $"{(int)(t / 60)}:{t % 60:00.0}";

    // ------------------------------------------------------------------ every frame

    private void ShowOthers(double dt)
    {
        double alpha = Engine.GetPhysicsInterpolationFraction();
        Vector3 eye = view.Camera.GlobalPosition;
        foreach (OtherJet o in others) o.Show(alpha, eye, dt);
        ghostJet?.Show(alpha, eye, dt);
        wrecks.Refresh(dt);
        hud.Tags.Clear();
        foreach (OtherJet o in others)
        {
            if (!o.Flying || mode == GameMode.Dogfight) continue;
            double far = o.Place.DistanceTo(jetView.Model.Root.GlobalPosition);
            if (far > 25) hud.Tags.Add((o.Place + Vector3.Up * 7, o.Pilot, FlightData.ColorOf(o.Brain is null ? ContactKind.Player : ContactKind.Rival), far));
        }
        if (Racing) ShowRace(dt);
        if (weapons is not null) ShowFight(dt);
        if (resultsIn <= 0 || (resultsIn -= dt) > 0) return;
        controls.Flying = false;
        hud.Visible = false;
        Input.MouseMode = Input.MouseModeEnum.Visible;
        menus.Open(Screen.Results);
    }

    /// <summary>Place in the race: 1 is first.</summary>
    private int MyPlace()
    {
        double mine = race!.Rank(jet.Position, course!.Gates);
        return 1 + others.Count(o => o.Race is { } r && r.Rank(o.Jet.Position, course.Gates) > mine);
    }

    private void ShowRace(double dt)
    {
        RaceProgress p = race!;
        gates!.Refresh(p.GateIndex, plan!.Loop, p.Lap == p.Laps, p.Finished, dt);
        Gate next = course!.Gates[p.GateIndex];
        hud.NextGate = p.Finished ? null : ToGodot(next.Center);
        data.Gate = null;
        if (!p.Finished)
        {
            Vec3 way = new Vec3().SubVectors(next.Center, jet.Position);
            double far = way.Length();
            way.ApplyQuaternion(jet.Flight.State.Orientation.Clone().Invert());
            data.Gate = (far, Math.Atan2(way.X, -way.Z) * MathUtil.Rad2Deg, Math.Atan2(way.Y, MathUtil.Hypot(way.X, way.Z)) * MathUtil.Rad2Deg);
        }
        double time = p.Finished ? p.FinishTime : countdown > 0 ? 0 : raceTime + p.Penalties;
        hud.Top.Clear();
        int all = others.Count + 1;
        if (all > 1) hud.Top.Add(("POSITION", $"{MyPlace()} / {all}"));
        if (p.Laps > 1) hud.Top.Add(("LAP", $"{p.Lap} / {p.Laps}"));
        hud.Top.Add(("GATE", $"{(p.Finished ? p.GateCount : p.GateIndex)} / {p.GateCount}"));
        hud.Top.Add(("TIME", Clock(time)));
        if (ghost is not null) hud.Top.Add(("BEST", Clock(ghost.Time)));
        data.Line1 = p.Laps > 1 ? $"LAP {p.Lap}/{p.Laps}" : $"GATE {Math.Min(p.GateIndex + 1, p.GateCount)}/{p.GateCount}";
        data.Line2 = Clock(time);
    }

    /// <summary>A sound that gets weaker with distance.</summary>
    private void Far(string name, Vector3 at, float reach, float pitch = 1)
    {
        float v = 1 / (1 + Mathf.Pow(at.DistanceTo(view.Camera.GlobalPosition) / (reach * 0.35f), 2));
        if (v > 0.03f) sound.Play(name, v, pitch);
    }

    /// <summary>What the results screen shows.</summary>
    private Results Standings()
    {
        var rows = new List<ResultRow>();
        if (net is { } n && rules is not null)
        {
            int place = 1;
            foreach (RoomPlayer r in n.Room.Ranking()) rows.Add(new ResultRow(place++, r.Name, JetCatalog.Get(r.Jet).Name, mode == GameMode.Dogfight ? $"{r.Kills} won, {r.Deaths} lost" : r.Finish is { } f ? Clock(f) : $"gate {r.Gates}", r.Id == n.Me));
            string title = mode == GameMode.Dogfight ? n.Room.Winner == n.Me ? "YOU WIN" : $"{n.Room.Find(n.Room.Winner)?.Name.ToUpperInvariant() ?? "NOBODY"} WINS" : "RACE RESULTS";
            return new Results(title, plan?.Name ?? "", rows, plan is null ? "" : MedalText(), Array.Empty<BestTime>(), -1, true);
        }
        if (race is null || plan is null) return new Results("", "", rows, "", Array.Empty<BestTime>(), -1, false);
        var everyone = others.Where(o => o.Race is not null).Select(o => (Name: o.Pilot, Jet: o.Jet.Definition.Name, Race: o.Race!, Rank: o.Race!.Rank(o.Jet.Position, course!.Gates), Me: false)).Append((Name: settings.PlayerName, Jet: jet.Definition.Name, Race: race, Rank: race.Rank(jet.Position, course!.Gates), Me: true)).OrderByDescending(e => e.Rank).ToList();
        for (int i = 0; i < everyone.Count; i++)
        {
            var e = everyone[i];
            rows.Add(new ResultRow(i + 1, e.Name, e.Jet, e.Race.Finished ? Clock(e.Race.FinishTime) : "still flying", e.Me));
        }
        int mine = everyone.FindIndex(e => e.Me);
        string heading = everyone.Count == 1 ? "FINISHED" : mine == 0 ? "YOU WIN" : $"PLACE {mine + 1} OF {everyone.Count}";
        return new Results(heading, $"{plan.Name}  ·  {Difficulty}  ·  {(RaceLaps > 1 ? $"{RaceLaps} laps" : $"{plan.LapLength / 1000:0.0} km")}", rows, MedalText(), book.Times(RecordBook.Key(plan, RaceLaps)), myPlace, false);
    }

    private string MedalText()
    {
        if (race is not { Finished: true } p) return "";
        Medals m = plan!.MedalsFor(AiSpeed.For(jet.Definition, Difficulty));
        double lap = p.FinishTime / p.Laps;
        return lap <= m.Gold ? "GOLD" : lap <= m.Silver ? "SILVER" : lap <= m.Bronze ? "BRONZE" : $"Bronze needs {Clock(m.Bronze * p.Laps)}";
    }
}
