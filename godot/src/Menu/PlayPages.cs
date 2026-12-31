using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

public sealed record ResultRow(int Place, string Name, string Jet, string Value, bool Me);

/// <param name="Best">The best times on this course, and which of them is new (-1 = none).</param>
public sealed record Results(string Title, string About, IReadOnlyList<ResultRow> Rows, string Medal, IReadOnlyList<BestTime> Best, int New, bool Online);

/// <summary>The screens for races and for flying with friends.</summary>
public sealed partial class Menus
{
    public Action? Race, Again, LeaveRoom, BackToRoom;
    public Action<GameMode>? OpenRoom;
    public Action<System.Net.IPEndPoint>? Join;
    public Func<Results>? Standings;
    /// <summary>What the loading screen is doing.</summary>
    public Func<string>? Doing;
    public Online? Net { get; set; }

    private GameMode wanted = GameMode.Race;
    private RoomSettings draft = new();
    private (bool, GameMode, bool, bool) shape;
    private VBoxContainer? found;
    private string foundNow = "";
    private double lookAgain;

    private static readonly (GameMode, string)[] Modes = { (GameMode.Free, "Free flight"), (GameMode.Race, "Race"), (GameMode.Dogfight, "Dogfight") };
    private static readonly (RaceDifficulty, string)[] Levels = { (RaceDifficulty.Easy, "Easy"), (RaceDifficulty.Medium, "Medium"), (RaceDifficulty.Hard, "Hard") };
    private static readonly (bool, string)[] Layouts = { (true, "Circuit"), (false, "Sprint") };
    private static readonly (double, string)[] Rains = { (0.0, "Dry"), (0.35, "Light rain"), (0.7, "Rain"), (1.0, "Thunderstorm") };

    private static LineEdit Field(string text, string empty, int most, Action<string> changed)
    {
        LineEdit e = new() { Text = text, PlaceholderText = empty, MaxLength = most, CustomMinimumSize = new Vector2(260, 46), SizeFlagsHorizontal = SizeFlags.ExpandFill, CaretBlink = true };
        e.AddThemeFontOverride("font", Ui.Bold);
        e.AddThemeFontSizeOverride("font_size", 21);
        e.AddThemeStyleboxOverride("normal", Ui.Box(new Color(1, 1, 1, 0.07f), 5, 12));
        e.AddThemeStyleboxOverride("focus", Ui.Box(new Color(1, 1, 1, 0.05f), 5, 12, Ui.Accent));
        e.AddThemeStyleboxOverride("read_only", Ui.Box(new Color(1, 1, 1, 0.02f), 5, 12));
        e.TextChanged += t => changed(t);
        return e;
    }

    private static Label Caption(string text)
    {
        Label l = Ui.Label($"  {text}", 21, Ui.Soft);
        l.CustomMinimumSize = new Vector2(170, 0);
        return l;
    }

    /// <summary>Which world: shared by free flights and races.</summary>
    private void WorldRows(VBoxContainer list)
    {
        LineEdit seed = Field(settings.Seed, "random", 32, t => settings.Seed = t);
        seed.Editable = !settings.ClassicWorld;
        list.AddChild(Row.Choice("World", "The classic canyon is hand made. An endless world is different for every seed.", new[] { (false, "Endless world"), (true, "Classic canyon") }, () => settings.ClassicWorld, v =>
        {
            settings.ClassicWorld = v;
            seed.Editable = !v;
        }));
        list.AddChild(Ui.Gap(6));
        list.AddChild(Side(Caption("Seed"), seed, new MenuButton("New", "A new random world.", () => seed.Text = settings.Seed = GD.Randi().ToString())));
        list.AddChild(Ui.Gap(6));
        list.AddChild(Row.Choice("Jet", "Paint it in the hangar.", JetCatalog.All.Select(j => (j.Id, j.Name)).ToArray(), () => settings.JetId, Keep<string>(v => settings.JetId = v)));
    }

    /// <summary>Time of day and weather.</summary>
    private void SkyRows(VBoxContainer list)
    {
        list.AddChild(Heading("Sky"));
        list.AddChild(Row.Slider("Time of day", "Sunrise is about 6:00 and sunset about 18:00.", 0, 23.75, 0.25, () => settings.TimeOfDay, Keep<double>(v => settings.TimeOfDay = v), Ui.Clock));
        var times = new HBoxContainer();
        times.AddThemeConstantOverride("separation", 6);
        foreach (var (hour, name) in Times)
        {
            times.AddChild(new MenuButton(name, $"{name}: {Ui.Clock(hour)}.", () =>
            {
                settings.TimeOfDay = hour;
                Changed?.Invoke();
                foreach (Node n in list.GetChildren()) (n as MenuItem)?.QueueRedraw();
            }) { CustomMinimumSize = new Vector2(name.Length * 9 + 14, 40), Letters = 17 });
        }
        list.AddChild(Ui.Gap(4));
        list.AddChild(times);
        list.AddChild(Ui.Gap(4));
        list.AddChild(Row.Slider("Clouds", "How much of the sky is covered.", 0, 1, 0.05, () => settings.Clouds, Keep<double>(v => settings.Clouds = v), Ui.Percent));
        list.AddChild(Row.Choice("Rain", "Dark clouds, rain and wet ground. A thunderstorm adds lightning.", Rains, () => settings.Rain, Keep<double>(v => settings.Rain = v)));
        list.AddChild(Heading("Wind"));
        list.AddChild(Row.Slider("Speed", "Strong wind pushes the jet sideways and raises waves.", 0, 25, 1, () => settings.WindSpeed, v => settings.WindSpeed = v, v => $"{v:0} m/s"));
        list.AddChild(Row.Slider("Direction", "Where the wind blows to: 0 is north, 90 is east.", 0, 355, 5, () => settings.WindDirection, v => settings.WindDirection = v, v => $"{v:0}°"));
        list.AddChild(Row.Slider("Turbulence", "Bumps in the air, strongest near the ground.", 0, 1, 0.05, () => settings.Turbulence, v => settings.Turbulence = v, Ui.Percent));
    }

    // ------------------------------------------------------------------ race

    private Control RacePage()
    {
        var (root, list, foot) = Panel("RACE", "Fly through the gates faster than the others. A missed gate costs 3 seconds.", 860);
        list.AddChild(Row.Choice("Course", "A circuit is flown several times, a sprint leads from A to B.", Layouts, () => settings.Layout == "loop", v => settings.Layout = v ? "loop" : "sprint"));
        list.AddChild(Row.Choice("Difficulty", "Harder courses are tighter, lower and lead through narrower places. The classic canyon has one course of each kind.", Levels, () => Enum.TryParse(settings.Difficulty, true, out RaceDifficulty d) ? d : RaceDifficulty.Medium, v => settings.Difficulty = v.ToString().ToLowerInvariant()));
        list.AddChild(Row.Slider("Laps", "Only for circuits.", 1, 5, 1, () => settings.Laps, v => settings.Laps = (int)v, v => $"{v:0}"));
        list.AddChild(Row.Slider("Opponents", "Computer pilots that race against you. On a slow computer, fewer run smoother.", 0, 5, 1, () => settings.Rivals, v => settings.Rivals = (int)v, v => v == 0 ? "None" : $"{v:0}"));
        list.AddChild(Row.Slider("Their skill", "How fast and how cleanly they fly.", 0.2, 1, 0.05, () => settings.RivalSkill, v => settings.RivalSkill = v, Ui.Percent));
        list.AddChild(Row.Switch("Your best flight", "A see-through jet shows your best race on this course.", () => settings.ShowGhost, v => settings.ShowGhost = v));
        list.AddChild(Heading("Place"));
        WorldRows(list);
        SkyRows(list);
        foot.AddChild(Side(new MenuButton("TO THE START", "The first time, laying out a new course takes a moment.", () => Race?.Invoke(), strong: true) { CustomMinimumSize = new Vector2(320, 58), Preferred = true }, new MenuButton("Back", "", () => Back())));
        return root;
    }

    private Control ResultsPage()
    {
        Results r = Standings!();
        var (root, list, foot) = Panel(r.Title, r.About, 900);
        list.AddChild(new ResultTable(Standings));
        if (r.Online)
        {
            foot.AddChild(Side(new MenuButton("BACK TO THE ROOM", Net?.Client?.IsHost == true ? "Takes everyone back, for another round." : "The others fly on until the host ends the round.", () => BackToRoom?.Invoke(), strong: true) { CustomMinimumSize = new Vector2(320, 58), Preferred = true },
                new MenuButton("Leave", "Out of this room.", () => LeaveRoom?.Invoke())));
            return root;
        }
        foot.AddChild(Side(new MenuButton("RACE AGAIN", "The same course and the same pilots.", () => Again?.Invoke(), strong: true) { CustomMinimumSize = new Vector2(280, 58), Preferred = true },
            new MenuButton("Change race", "Other course, other weather.", () =>
            {
                Leave?.Invoke();
                Open(Screen.Race);
            }), new MenuButton("Main menu", "", () => Leave?.Invoke())));
        return root;
    }

    /// <summary>Who came where, the medal, and the best times ever on this course. Others may still be flying, so it keeps looking.</summary>
    private sealed partial class ResultTable : Control
    {
        private readonly Func<Results> now;
        private Results r;
        private double again;

        public ResultTable(Func<Results> now)
        {
            this.now = now;
            r = now();
            CustomMinimumSize = new Vector2(0, r.Rows.Count * 46 + (r.Medal.Length > 0 ? 96 : 20) + (r.Best.Count > 0 ? 60 + r.Best.Count * 36 : 0));
            MouseFilter = MouseFilterEnum.Ignore;
        }

        public override void _Process(double dt)
        {
            if ((again -= dt) > 0) return;
            again = 0.5;
            r = now();
            QueueRedraw();
        }

        public override void _Draw()
        {
            float y = 24, w = Size.X;
            foreach (ResultRow row in r.Rows)
            {
                if (row.Me) DrawStyleBox(Ui.Box(Ui.Accent with { A = 0.22f }, 5), new Rect2(0, y - 21, w, 42));
                Ui.Write(this, Ui.Bold, 18, y, row.Place.ToString(), 26, row.Place == 1 ? Ui.Accent : Ui.Soft);
                Ui.Write(this, Ui.Bold, 66, y, row.Name, 24, Ui.Text);
                Ui.Write(this, Ink.Font, 300, y, row.Jet, 19, Ui.Soft);
                Ui.Write(this, Ui.Bold, w - 18, y, row.Value, 24, Ui.Text, HorizontalAlignment.Right);
                y += 46;
            }
            if (r.Medal.Length > 0)
            {
                y += 14;
                Color c = r.Medal switch { "GOLD" => new Color(1, 0.8f, 0.25f), "SILVER" => new Color(0.82f, 0.87f, 0.92f), "BRONZE" => new Color(0.85f, 0.52f, 0.28f), _ => Ui.Soft with { A = 0.5f } };
                DrawCircle(new Vector2(36, y + 8), 20, c, true, -1, true);
                DrawArc(new Vector2(36, y + 8), 14, 0, Mathf.Tau, 32, new Color(0, 0, 0, 0.3f), 2, true);
                Ui.Write(this, Ui.Bold, 72, y + 8, r.Medal is "GOLD" or "SILVER" or "BRONZE" ? $"{r.Medal} MEDAL" : r.Medal, 24, c with { A = 1 });
                y += 62;
            }
            if (r.Best.Count == 0) return;
            Ui.Write(this, Ui.Bold, 0, y + 6, "BEST TIMES ON THIS COURSE", 18, Ui.Accent);
            y += 40;
            for (int i = 0; i < r.Best.Count; i++)
            {
                BestTime b = r.Best[i];
                Color c = i == r.New ? Ui.Accent : Ui.Text;
                Ui.Write(this, Ink.Font, 18, y, $"{i + 1}", 20, Ui.Soft);
                Ui.Write(this, Ui.Bold, 66, y, Game.Clock(b.Time), 22, c);
                Ui.Write(this, Ink.Font, 200, y, JetCatalog.Get(b.Jet).Name, 19, Ui.Soft);
                Ui.Write(this, Ink.Font, w - 18, y, i == r.New ? "NEW" : b.Day, 19, i == r.New ? Ui.Accent : Ui.Soft, HorizontalAlignment.Right);
                y += 36;
            }
        }
    }

    // ------------------------------------------------------------------ friends

    public void OpenOnline(GameMode mode)
    {
        wanted = mode;
        Open(Screen.Online);
    }

    private Control OnlinePage()
    {
        var (root, list, foot) = Panel("WITH FRIENDS", "One of you opens a room, the others join. Everyone needs the same version of the game.", 860);
        if (Net is { Notice.Length: > 0 }) list.AddChild(Ui.Label(Net.Notice, 21, new Color(1, 0.62f, 0.4f), wrap: true));
        list.AddChild(Side(Caption("Your name"), Field(settings.PlayerName, "Pilot", 16, t => settings.PlayerName = NetRules.CleanName(t, 16, "Pilot"))));
        list.AddChild(Heading("Open a room"));
        list.AddChild(Row.Choice("What to play", "You can change it in the room. Dogfights are for 2 to 4 pilots, everything else for up to 8.", Modes, () => wanted, v => wanted = v));
        list.AddChild(Row.Choice("Who can join", "Over the internet: your router lets friends in through one port while the room is open, and only those who know the code find it.", new[] { (false, "Friends on my Wi-Fi"), (true, "Also over the internet") }, () => settings.OpenToInternet, v => settings.OpenToInternet = v));
        list.AddChild(Ui.Gap(8));
        list.AddChild(new MenuButton("OPEN A ROOM", "Windows may ask whether the game may use the network: allow it, or nobody can join.", () => OpenRoom?.Invoke(wanted), strong: true) { Preferred = true });
        list.AddChild(Heading("Join a friend"));
        found = new VBoxContainer();
        found.AddThemeConstantOverride("separation", 6);
        foundNow = "?";
        list.AddChild(found);
        list.AddChild(Ui.Gap(8));
        LineEdit code = Field("", "code, such as K7QM-29XA", 21, _ => { });
        Label wrong = Ui.Label("", 19, new Color(1, 0.62f, 0.4f));
        void Go()
        {
            if (JoinCode.Decode(code.Text) is { } at) Join?.Invoke(at);
            else wrong.Text = "That code is not complete or has a typing mistake.";
        }
        code.TextSubmitted += _ => Go();
        list.AddChild(Side(Caption("Code"), code, new MenuButton("Join", "Join the room with this code.", Go)));
        list.AddChild(wrong);
        foot.AddChild(Side(new MenuButton("Back", "", () => Back())));
        return root;
    }

    private void LookForRooms(double dt)
    {
        if (Current != Screen.Online || found is null || Net is null || (lookAgain -= dt) > 0) return;
        lookAgain = 0.5;
        IReadOnlyList<FoundRoom> rooms = Net.Rooms;
        string now = string.Join("|", rooms.Select(r => $"{r.Id}{r.Name}{r.Mode}{r.Players}{r.Most}{r.Playing}"));
        if (now == foundNow) return;
        foundNow = now;
        foreach (Node n in found.GetChildren()) n.QueueFree();
        if (rooms.Count == 0) found.AddChild(Ui.Label("  No open room on this Wi-Fi yet. It appears here by itself.", 19, Ui.Soft));
        foreach (FoundRoom r in rooms)
        {
            string mode = Modes.First(m => m.Item1 == r.Mode).Item2;
            found.AddChild(new MenuButton($"{r.Name}   ·   {mode}   ·   {r.Players} of {r.Most}{(r.Playing ? "   ·   flying" : "")}", r.Version == NetRules.Version ? "Join this room." : "This room runs another version of the game.", () => Join?.Invoke(r.Address)));
        }
    }

    private RoomState? Room => Net?.Client?.Room;

    /// <summary>The room or its pilots changed.</summary>
    public void RoomChanged()
    {
        if (Current != Screen.Room || Room is null) return;
        var now = (Net!.Client!.IsHost, Room.Settings.Mode, Room.Settings.World == "classic", Net.Client.Link == Link.Open);
        if (now != shape && !(page is not null && page.FindChildren("*", "LineEdit", true, false).Any(n => ((LineEdit)n).HasFocus()))) Show(Screen.Room);
        else if (page is not null) foreach (Node n in page.FindChildren("*", "", true, false)) (n as MenuItem)?.QueueRedraw();
    }

    private Control RoomPage()
    {
        GameClient client = Net!.Client!;
        RoomState room = client.Room;
        shape = (client.IsHost, room.Settings.Mode, room.Settings.World == "classic", client.Link == Link.Open);
        if (client.Link != Link.Open)
        {
            var (wait, _, footer) = Panel("JOINING", "Looking for the room...", 700);
            footer.AddChild(Side(new MenuButton("Cancel", "", () => LeaveRoom?.Invoke()) { Preferred = true }));
            return wait;
        }
        bool host = client.IsHost;
        draft = room.Settings;
        var (root, list, foot) = Panel(room.Settings.Name.ToUpperInvariant(), host ? "You decide what is played. Start when everyone is ready." : "The host decides what is played.", 800);
        RoomSettings S() => host ? draft : client.Room.Settings;
        void Set(RoomSettings s)
        {
            draft = s;
            client.SendSettings(s);
        }
        Control Pick<T>(string name, string hint, (T, string)[] options, Func<RoomSettings, T> get, Func<RoomSettings, T, RoomSettings> set)
        {
            string Text() => options.FirstOrDefault(o => Equals(o.Item1, get(S()))).Item2 ?? "-";
            return host ? Row.Choice(name, hint, options, () => get(S()), v => Set(set(S(), v))) : Row.Info(name, Text);
        }
        list.AddChild(Pick("Mode", "Dogfights are for 2 to 4 pilots.", Modes, s => s.Mode, (s, v) => s with { Mode = v, MaxPlayers = v == GameMode.Dogfight ? DogfightRules.MaxPlayers : NetRules.MaxPlayers }));
        if (room.Settings.Mode == GameMode.Race)
        {
            list.AddChild(Pick("Course", "A circuit is flown several times, a sprint leads from A to B.", Layouts, s => s.Loop, (s, v) => s with { Loop = v }));
            if (room.Settings.World != "classic") list.AddChild(Pick("Difficulty", "Harder courses are tighter and lower.", Levels, s => s.Difficulty, (s, v) => s with { Difficulty = v }));
            list.AddChild(Pick("Laps", "Only for circuits.", Enumerable.Range(1, 5).Select(n => (n, n.ToString())).ToArray(), s => s.Laps, (s, v) => s with { Laps = v }));
        }
        if (room.Settings.Mode == GameMode.Dogfight) list.AddChild(Pick("Wins needed", "Whoever shoots down this many first wins.", Enumerable.Range(1, 10).Select(n => (n, n.ToString())).ToArray(), s => s.KillsToWin, (s, v) => s with { KillsToWin = v }));
        list.AddChild(Pick("Jets", "Everyone in the jet he likes, or all in the same one.", JetCatalog.All.Select(j => (j.Id, $"All: {j.Name}")).Prepend(("", "Everyone his own")).ToArray(), s => s.Jet, (s, v) => s with { Jet = v }));
        list.AddChild(Pick("View", "The same view for everyone is fairer.", new[] { (ForcedView.Any, "As you like"), (ForcedView.Cockpit, "Cockpit only"), (ForcedView.Outside, "From behind only") }, s => s.View, (s, v) => s with { View = v }));
        list.AddChild(Heading("Place"));
        list.AddChild(Pick("World", "The classic canyon is hand made. An endless world is different for every seed.", new[] { (false, room.Settings.Seed.Length > 0 ? $"World {room.Settings.Seed}" : "Endless world"), (true, "Classic canyon") }, s => s.World == "classic", (s, v) =>
        {
            string seed = v ? "" : GD.Randi().ToString();
            return s with { Seed = seed, World = v ? "classic" : WorldSpec.Seeded(Rng.SeedFromText(seed)).Key };
        }));
        if (host && room.Settings.World != "classic")
        {
            LineEdit seed = Field(draft.Seed, "", 32, _ => { });
            void Use(string t)
            {
                seed.Text = t = NetRules.CleanName(t, 32, GD.Randi().ToString());
                Set(draft with { Seed = t, World = WorldSpec.Seeded(Rng.SeedFromText(t)).Key });
            }
            seed.TextSubmitted += Use;
            list.AddChild(Ui.Gap(4));
            list.AddChild(Side(Caption("Seed"), seed, new MenuButton("Use", "Fly in the world of this seed.", () => Use(seed.Text)), new MenuButton("New", "A new random world.", () => Use(""))));
            list.AddChild(Ui.Gap(4));
        }
        list.AddChild(Pick("Time of day", "", Times.Concat(Times.All(t => t.Item1 != room.Settings.Hour) ? new[] { (room.Settings.Hour, Ui.Clock(room.Settings.Hour)) } : Array.Empty<(double, string)>()).ToArray(), s => s.Hour, (s, v) => s with { Hour = v }));
        list.AddChild(Pick("Rain", "A thunderstorm adds lightning.", Rains, s => s.Rain, (s, v) => s with { Rain = v }));
        list.AddChild(host ? Row.Slider("Clouds", "How much of the sky is covered.", 0, 1, 0.05, () => draft.Clouds, v => Set(draft with { Clouds = v }), Ui.Percent) : Row.Info("Clouds", () => Ui.Percent(S().Clouds)));
        list.AddChild(host ? Row.Slider("Wind", "Strong wind pushes the jets sideways.", 0, 25, 1, () => draft.Wind, v => Set(draft with { Wind = v }), v => $"{v:0} m/s") : Row.Info("Wind", () => $"{S().Wind:0} m/s"));
        MenuButton main = host
            ? new MenuButton("START", "Everyone starts together.", () => { if (Blocked(client).Length == 0) client.Begin(); }, strong: true) { CustomMinimumSize = new Vector2(260, 58), Preferred = true }
            : new MenuButton("READY", "Tell the others that you are ready, or take it back.", () => client.SendReady(client.Self?.Ready != true), strong: true) { CustomMinimumSize = new Vector2(260, 58), Preferred = true };
        foot.AddChild(Side(main, new MenuButton("Hangar", "Choose and paint your jet.", () => Open(Screen.Hangar)), new MenuButton(host ? "Close room" : "Leave", host ? "Sends everyone home." : "Out of this room.", () => LeaveRoom?.Invoke())));
        var card = new RoomCard(Net);
        card.SetAnchorsAndOffsetsPreset(LayoutPreset.RightWide);
        (card.OffsetLeft, card.OffsetRight, card.OffsetTop, card.OffsetBottom) = (-1000, -80, 70, -90);
        root.AddChild(card);
        return root;
    }

    /// <summary>Why the host cannot start yet; empty = he can.</summary>
    private static string Blocked(GameClient c)
    {
        RoomState r = c.Room;
        if (r.Settings.Mode == GameMode.Dogfight && r.Players.Count < DogfightRules.MinPlayers) return "A dogfight needs at least two pilots.";
        if (r.Settings.Mode == GameMode.Dogfight && r.Players.Count > DogfightRules.MaxPlayers) return "A dogfight is for at most four pilots.";
        string[] slow = r.Players.Where(p => p.Id != r.Host && !p.Ready).Select(p => p.Name).ToArray();
        return slow.Length == 0 ? "" : $"Not ready yet: {string.Join(", ", slow)}";
    }

    /// <summary>The code to tell friends, and who is here.</summary>
    private sealed partial class RoomCard : Control
    {
        private readonly Online net;

        public RoomCard(Online net)
        {
            this.net = net;
            MouseFilter = MouseFilterEnum.Ignore;
        }

        public override void _Process(double dt) => QueueRedraw();

        public override void _Draw()
        {
            if (net.Client is not { } c) return;
            float w = Size.X, y = 34;
            RoomState room = c.Room;
            if (net.Hosting)
            {
                bool web = net.WebCode.Length > 0;
                float h = net.WebState.Length > 0 || web ? 168 : 118;
                DrawStyleBox(Ui.Box(Ui.Glass, 10, 0, Ui.Line), new Rect2(0, 0, w, h));
                Ui.Write(this, Ink.Font, 28, y, web ? "TELL YOUR FRIENDS THIS CODE" : "CODE FOR FRIENDS ON YOUR WI-FI", 18, Ui.Soft);
                Ui.Write(this, Ui.Bold, 28, y + 44, web ? net.WebCode : net.WifiCode, 54, Ui.Accent);
                if (web) Ui.Write(this, Ink.Font, 28, y + 100, $"Friends on your own Wi-Fi: {net.WifiCode}", 19, Ui.Soft);
                else if (net.WebState.Length > 0) Ui.Write(this, Ink.Font, 28, y + 100, net.WebState, 19, new Color(1, 0.72f, 0.45f), width: w - 50);
                y += h + 16;
            }
            float tall = 74 + room.Players.Count * 62;
            DrawStyleBox(Ui.Box(Ui.Glass, 10, 0, Ui.Line), new Rect2(0, y - 34, w, tall));
            Ui.Write(this, Ink.Font, 28, y, $"PILOTS   {room.Players.Count} OF {room.Settings.MaxPlayers}", 18, Ui.Soft);
            y += 52;
            foreach (RoomPlayer p in room.Players)
            {
                string jet = room.Settings.Jet.Length > 0 ? room.Settings.Jet : p.Jet;
                JetSketch sketch = JetSketch.Of(jet);
                sketch.Draw(this, new Vector2(56, y), Math.Min(46 / sketch.Size.X, 50 / sketch.Size.Y), Ui.Soft);
                Ui.Write(this, Ui.Bold, 100, y - 11, p.Id == c.Me ? $"{p.Name}  (you)" : p.Name, 25, Ui.Text);
                Ui.Write(this, Ink.Font, 100, y + 15, JetCatalog.Get(jet).Name, 17, Ui.Soft);
                bool host = p.Id == room.Host, ready = host || p.Ready;
                Ui.Write(this, Ui.Bold, w - 28, y, p.Playing ? "FLYING" : host ? "HOST" : ready ? "READY" : "NOT READY", 20, p.Playing || ready ? new Color(0.4f, 1, 0.6f) : Ui.Soft, HorizontalAlignment.Right);
                y += 62;
            }
            string line = room.Phase != RoomPhase.Lobby ? "A round is being flown. You are in for the next one." : c.IsHost ? Blocked(c) : c.Self?.Ready == true ? "Waiting for the host to start." : "Press READY when you want to fly.";
            if (room.Phase != RoomPhase.Lobby && room.Settings.Mode == GameMode.Free) line = "Your friends are flying already. Press READY to join them.";
            Ui.Write(this, Ink.Font, 28, y + 14, line, 21, Ui.Text, width: w - 40);
            if (!c.IsHost && c.RoundTrip > 0) Ui.Write(this, Ink.Font, w - 28, y + 46, $"{c.RoundTrip * 1000:0} ms to the host", 17, Ui.Soft, HorizontalAlignment.Right);
        }
    }

    /// <summary>Pause while friends fly on.</summary>
    private Control OnlinePausePage()
    {
        bool host = Net!.Client!.IsHost;
        var (root, list, _) = Panel("MENU", "Your friends fly on. A computer pilot holds your stick meanwhile.", 660);
        list.AddChild(Ui.Gap(20));
        list.AddChild(new MenuButton("GO ON", "Take the stick again.", () => Resume?.Invoke(), true));
        list.AddChild(new MenuButton("SETTINGS", "Picture, sound and controls.", () => Open(Screen.Settings), true));
        list.AddChild(new MenuButton("BACK TO THE ROOM", host ? "Ends this round for everyone." : "The others fly on without you.", () => BackToRoom?.Invoke(), true));
        list.AddChild(new MenuButton(host ? "CLOSE ROOM" : "LEAVE ROOM", host ? "Sends everyone home." : "Out of this room.", () => LeaveRoom?.Invoke(), true));
        var keys = new KeyCard(controls);
        keys.SetAnchorsAndOffsetsPreset(LayoutPreset.CenterRight);
        Vector2 size = KeyCard.Measure(controls);
        (keys.OffsetLeft, keys.OffsetRight, keys.OffsetTop, keys.OffsetBottom) = (-size.X - 120, -120, -size.Y / 2, size.Y / 2);
        root.AddChild(keys);
        return root;
    }
}
