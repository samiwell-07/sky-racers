using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

public enum Screen { None, Main, FreeFlight, Settings, Pause, Hangar, Loading }

/// <summary>All menu screens. It only shows and changes settings; the game itself listens to the events.</summary>
public sealed partial class Menus : Control
{
    private readonly Settings settings;
    private readonly Controls controls;
    private readonly Label hint;
    private readonly Stack<Screen> behind = new();
    private Control? page;
    private int tab;
    private float fade;
    private string shownHint = "";

    /// <summary>The player starts a flight, goes on, starts over, leaves the flight, or quits.</summary>
    public Action? Fly, Resume, Restart, Leave, Quit;
    /// <summary>A setting changed; it should show at once.</summary>
    public Action? Changed;
    /// <summary>The hangar shows this jet with this look.</summary>
    public Action<string, JetLook>? ShowJet;
    public Action<Screen>? Opened;
    /// <summary>0..1 while a world is being built.</summary>
    public Func<float>? Progress;

    public Menus(Settings settings, Controls controls)
    {
        (this.settings, this.controls) = (settings, controls);
        Name = "Menus";
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        hint = Ui.Label("", 20, Ui.Soft);
        hint.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomLeft, LayoutPresetMode.KeepSize);
        hint.Position = new Vector2(96, -62);
        AddChild(hint);
    }

    public Screen Current { get; private set; }

    public void Open(Screen s)
    {
        if (Current is not (Screen.None or Screen.Loading) && s != Current) behind.Push(Current);
        Show(s);
    }

    /// <summary>Closes every screen.</summary>
    public void Close()
    {
        behind.Clear();
        Show(Screen.None);
    }

    /// <summary>One screen back; false if there is none.</summary>
    public bool Back()
    {
        if (controls.Capturing)
        {
            controls.CancelCapture();
            return true;
        }
        if (Current == Screen.Hangar) settings.Save();
        if (behind.Count == 0) return false;
        Show(behind.Pop());
        return true;
    }

    private void Show(Screen s)
    {
        page?.QueueFree();
        page = null;
        Current = s;
        fade = 0;
        hint.Text = shownHint = "";
        Opened?.Invoke(s);
        page = s switch
        {
            Screen.Main => MainPage(),
            Screen.FreeFlight => FreeFlightPage(),
            Screen.Settings => SettingsPage(),
            Screen.Pause => PausePage(),
            Screen.Hangar => HangarPage(),
            Screen.Loading => new LoadingPage(() => Progress?.Invoke() ?? 0),
            _ => null,
        };
        if (page is null) return;
        page.Modulate = new Color(1, 1, 1, 0);
        AddChild(page);
        MoveChild(page, 0);
        (First(page, true) ?? First(page, false))?.CallDeferred(Control.MethodName.GrabFocus);
    }

    private static MenuItem? First(Node n, bool preferred)
    {
        foreach (Node c in n.GetChildren())
        {
            if (c is MenuItem { FocusMode: FocusModeEnum.All } i && (i.Preferred || !preferred)) return i;
            if (First(c, preferred) is { } deeper) return deeper;
        }
        return null;
    }

    public override void _Process(double dt)
    {
        if (page is null) return;
        if (fade < 1)
        {
            fade = Math.Min(1, fade + (float)dt * 5);
            float t = 1 - (1 - fade) * (1 - fade);
            page.Modulate = new Color(1, 1, 1, t);
            page.Position = new Vector2((t - 1) * 26, 0);
        }
        string now = (GetViewport().GuiGetFocusOwner() as MenuItem)?.Hint ?? "";
        if (now != shownHint) hint.Text = shownHint = now;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (Current is Screen.None or Screen.Loading) return;
        if (e.IsActionPressed("ui_cancel"))
        {
            GetViewport().SetInputAsHandled();
            if (!Back() && Current == Screen.Pause) Resume?.Invoke();
        }
        else if (Current == Screen.Settings && e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.LeftShoulder or JoyButton.RightShoulder } b)
        {
            GetViewport().SetInputAsHandled();
            tab = (tab + (b.ButtonIndex == JoyButton.LeftShoulder ? Tabs.Length - 1 : 1)) % Tabs.Length;
            Show(Screen.Settings);
        }
    }

    public void NextTab()
    {
        tab = (tab + 1) % Tabs.Length;
        Show(Screen.Settings);
    }

    // ------------------------------------------------------------------ pieces

    /// <summary>A dark panel on the left with a title and a scrolling list.</summary>
    private static (Control Page, VBoxContainer List, VBoxContainer Foot) Panel(string title, string about, float width)
    {
        var root = new Control { MouseFilter = MouseFilterEnum.Ignore };
        root.SetAnchorsPreset(LayoutPreset.FullRect);
        var back = new PanelContainer();
        back.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = Ui.Glass, ContentMarginLeft = 80, ContentMarginRight = 48, ContentMarginTop = 64, ContentMarginBottom = 92, BorderColor = Ui.Accent with { A = 0.5f }, BorderWidthRight = 2 });
        back.SetAnchorsPreset(LayoutPreset.LeftWide);
        back.CustomMinimumSize = new Vector2(width, 0);
        root.AddChild(back);
        var all = new VBoxContainer();
        all.AddThemeConstantOverride("separation", 6);
        back.AddChild(all);
        all.AddChild(Ui.Label(title, 50, Ui.Text, Ui.Slanted));
        if (about.Length > 0) all.AddChild(Ui.Label(about, 20, Ui.Soft, wrap: true));
        all.AddChild(Ui.Gap(14));
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        all.AddChild(scroll);
        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 2);
        scroll.AddChild(list);
        var foot = new VBoxContainer();
        foot.AddThemeConstantOverride("separation", 10);
        all.AddChild(Ui.Gap(8));
        all.AddChild(foot);
        return (root, list, foot);
    }

    private static HBoxContainer Side(params Control[] items)
    {
        var box = new HBoxContainer();
        box.AddThemeConstantOverride("separation", 12);
        foreach (Control c in items) box.AddChild(c);
        return box;
    }

    private static Control Heading(string text)
    {
        var box = new VBoxContainer();
        box.AddChild(Ui.Gap(16));
        box.AddChild(Ui.Label(text.ToUpperInvariant(), 18, Ui.Accent, Ui.Bold));
        box.AddChild(Ui.Gap(2));
        return box;
    }

    /// <summary>Stores a setting and shows its effect at once.</summary>
    private Action<T> Keep<T>(Action<T> set) => v =>
    {
        set(v);
        Changed?.Invoke();
    };

    // ------------------------------------------------------------------ main menu

    private Control MainPage()
    {
        var root = new Control { MouseFilter = MouseFilterEnum.Ignore };
        root.SetAnchorsPreset(LayoutPreset.FullRect);
        // Darker on the left, so the words stand out while the jet flies on the right.
        var shade = new TextureRect
        {
            Texture = new GradientTexture2D { Width = 256, Height = 4, FillTo = new Vector2(1, 0), Gradient = new Gradient { Offsets = new[] { 0f, 0.55f, 1f }, Colors = new[] { new Color(0.01f, 0.02f, 0.04f, 0.86f), new Color(0.01f, 0.02f, 0.04f, 0.45f), new Color(0.01f, 0.02f, 0.04f, 0) } } },
            StretchMode = TextureRect.StretchModeEnum.Scale, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, MouseFilter = MouseFilterEnum.Ignore,
        };
        shade.SetAnchorsPreset(LayoutPreset.LeftWide);
        shade.CustomMinimumSize = new Vector2(1000, 0);
        root.AddChild(shade);
        var box = new VBoxContainer { Position = new Vector2(96, 118), CustomMinimumSize = new Vector2(520, 0) };
        box.AddThemeConstantOverride("separation", 5);
        root.AddChild(box);
        box.AddChild(Ui.Label("SKY", 124, Colors.White, Ui.Slanted));
        Label second = Ui.Label("RACERS", 124, Ui.Accent, Ui.Slanted);
        box.AddThemeConstantOverride("separation", 4);
        box.AddChild(second);
        box.AddChild(Ui.Gap(34));
        box.AddChild(new MenuButton("FREE FLIGHT", "Fly wherever you like, in the classic canyon or an endless world.", () => Open(Screen.FreeFlight), true));
        box.AddChild(new MenuButton("RACE", "", () => { }, true, tag: "being built") { Disabled = true });
        box.AddChild(new MenuButton("DOGFIGHT", "", () => { }, true, tag: "being built") { Disabled = true });
        box.AddChild(new MenuButton("HANGAR", "Choose your jet, its paint, and your gloves.", () => Open(Screen.Hangar), true));
        box.AddChild(new MenuButton("SETTINGS", "Picture, sound and controls.", () => Open(Screen.Settings), true));
        box.AddChild(new MenuButton("QUIT", "Back to Windows.", () => Quit?.Invoke(), true));
        var card = new JetCard(JetCatalog.Get(settings.JetId), settings.PlayerName);
        card.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomRight);
        (card.OffsetLeft, card.OffsetTop, card.OffsetRight, card.OffsetBottom) = (-548, -180, -48, -48);
        root.AddChild(card);
        return root;
    }

    // ------------------------------------------------------------------ free flight

    public static readonly (double, string)[] Times = { (6.4, "Sunrise"), (9, "Morning"), (12.5, "Noon"), (15.5, "Afternoon"), (17.2, "Golden hour"), (18, "Sunset"), (21, "Night") };

    private Control FreeFlightPage()
    {
        var (root, list, foot) = Panel("FREE FLIGHT", "Pick a world and the weather, then take off.", 860);
        LineEdit seed = new() { Text = settings.Seed, PlaceholderText = "random", MaxLength = 32, CustomMinimumSize = new Vector2(300, 46), SizeFlagsHorizontal = SizeFlags.ExpandFill, Editable = !settings.ClassicWorld, CaretBlink = true };
        seed.AddThemeFontOverride("font", Ui.Bold);
        seed.AddThemeFontSizeOverride("font_size", 21);
        seed.AddThemeStyleboxOverride("normal", Ui.Box(new Color(1, 1, 1, 0.07f), 5, 12));
        seed.AddThemeStyleboxOverride("focus", Ui.Box(new Color(1, 1, 1, 0.05f), 5, 12, Ui.Accent));
        seed.AddThemeStyleboxOverride("read_only", Ui.Box(new Color(1, 1, 1, 0.02f), 5, 12));
        seed.TextChanged += t => settings.Seed = t;
        list.AddChild(Row.Choice("World", "The classic canyon is hand made. An endless world is different for every seed.", new[] { (false, "Endless world"), (true, "Classic canyon") }, () => settings.ClassicWorld, v =>
        {
            settings.ClassicWorld = v;
            seed.Editable = !v;
        }));
        list.AddChild(Ui.Gap(6));
        Label seedName = Ui.Label("   Seed", 21, Ui.Soft);
        seedName.CustomMinimumSize = new Vector2(150, 0);
        list.AddChild(Side(seedName, seed, new MenuButton("New", "A new random world.", () =>
        {
            seed.Text = settings.Seed = GD.Randi().ToString();
        })));
        list.AddChild(Ui.Gap(6));
        list.AddChild(Row.Choice("Jet", "Paint it in the hangar.", JetCatalog.All.Select(j => (j.Id, j.Name)).ToArray(), () => settings.JetId, Keep<string>(v => settings.JetId = v)));
        list.AddChild(Row.Choice("Start", "On the runway you take off yourself: full throttle, then pull gently.", new[] { (true, "On the runway"), (false, "In the air") }, () => settings.StartOnRunway, v => settings.StartOnRunway = v));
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
        list.AddChild(Row.Choice("Rain", "Dark clouds, rain and wet ground. A thunderstorm adds lightning.", new[] { (0.0, "Dry"), (0.35, "Light rain"), (0.7, "Rain"), (1.0, "Thunderstorm") }, () => settings.Rain, Keep<double>(v => settings.Rain = v)));
        list.AddChild(Heading("Wind"));
        list.AddChild(Row.Slider("Speed", "Strong wind pushes the jet sideways and raises waves.", 0, 25, 1, () => settings.WindSpeed, v => settings.WindSpeed = v, v => $"{v:0} m/s"));
        list.AddChild(Row.Slider("Direction", "Where the wind blows to: 0 is north, 90 is east.", 0, 355, 5, () => settings.WindDirection, v => settings.WindDirection = v, v => $"{v:0}°"));
        list.AddChild(Row.Slider("Turbulence", "Bumps in the air, strongest near the ground.", 0, 1, 0.05, () => settings.Turbulence, v => settings.Turbulence = v, Ui.Percent));
        foot.AddChild(Side(new MenuButton("TAKE OFF", "Start flying.", () =>
        {
            settings.Save();
            Fly?.Invoke();
        }, strong: true) { CustomMinimumSize = new Vector2(320, 58), Preferred = true }, new MenuButton("Back", "", () => Back())));
        return root;
    }

    // ------------------------------------------------------------------ pause

    private Control PausePage()
    {
        var (root, list, _) = Panel("PAUSED", "", 620);
        list.AddChild(Ui.Gap(20));
        list.AddChild(new MenuButton("RESUME", "Go on flying.", () => Resume?.Invoke(), true));
        list.AddChild(new MenuButton("START OVER", "Back to where this flight began.", () => Restart?.Invoke(), true));
        list.AddChild(new MenuButton("SETTINGS", "Picture, sound and controls.", () => Open(Screen.Settings), true));
        list.AddChild(new MenuButton("MAIN MENU", "End this flight.", () => Leave?.Invoke(), true));
        var keys = new KeyCard(controls);
        keys.SetAnchorsAndOffsetsPreset(LayoutPreset.CenterRight);
        Vector2 size = KeyCard.Measure(controls);
        (keys.OffsetLeft, keys.OffsetRight, keys.OffsetTop, keys.OffsetBottom) = (-size.X - 120, -120, -size.Y / 2, size.Y / 2);
        root.AddChild(keys);
        return root;
    }

    // ------------------------------------------------------------------ hangar

    public static readonly (GloveColor, string)[] Gloves = { (GloveColor.Olive, "Olive"), (GloveColor.Sand, "Sand"), (GloveColor.Black, "Black"), (GloveColor.Navy, "Navy"), (GloveColor.Orange, "Rescue orange") };

    private Control HangarPage()
    {
        var (root, list, foot) = Panel("HANGAR", "", 660);
        JetDefinition jet = JetCatalog.Get(settings.JetId);
        var strip = new JetStrip(() => settings.JetId, v =>
        {
            settings.JetId = v;
            Show(Screen.Hangar);
        }) { Preferred = true };
        strip.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomWide);
        (strip.OffsetLeft, strip.OffsetRight, strip.OffsetTop, strip.OffsetBottom) = (690, -30, -198, -30);
        root.AddChild(strip);
        void Look(Func<JetLook, JetLook> change)
        {
            settings.Looks[jet.Id] = change(settings.Look);
            ShowJet?.Invoke(jet.Id, settings.Look);
        }
        list.AddChild(Ui.Label(jet.Name, jet.Name.Length > 20 ? 31 : 36, Ui.Accent, Ui.Bold));
        list.AddChild(Ui.Label($"{jet.Country}   ·   first flight {jet.FirstFlight}", 18, Ui.Soft));
        list.AddChild(Ui.Gap(8));
        Label about = Ui.Label(jet.Description, 20, Ui.Soft, wrap: true);
        about.CustomMinimumSize = new Vector2(0, 84);
        list.AddChild(about);
        list.AddChild(new Bars(jet));
        list.AddChild(Heading("Paint"));
        list.AddChild(Row.Choice("Pattern", "Camouflage painted over the whole jet.", new[] { (Wrap.Factory, "Factory"), (Wrap.Tactical, "Tactical"), (Wrap.Splinter, "Splinter"), (Wrap.Woodland, "Woodland") }, () => settings.Look.Wrap, v => Look(l => l with { Wrap = v })));
        list.AddChild(Row.Choice("Finish", "Matte looks military; gloss shines like a show jet.", new[] { (false, "Matte"), (true, "Gloss") }, () => settings.Look.Gloss, v => Look(l => l with { Gloss = v })));
        list.AddChild(Row.Choice("Canopy", "Tint of the cockpit glass.", new[] { (CanopyTint.Factory, "Factory"), (CanopyTint.Smoke, "Smoke"), (CanopyTint.Amber, "Amber"), (CanopyTint.Blue, "Blue") }, () => settings.Look.Canopy, v => Look(l => l with { Canopy = v })));
        (string, string)[] numbers = new[] { ("", "None") }.Concat(Enumerable.Range(0, 100).Select(n => (n.ToString(), n.ToString()))).ToArray();
        list.AddChild(Row.Choice("Number", "Your number on the tail.", numbers, () => settings.Look.Number, v => Look(l => l with { Number = v })));
        list.AddChild(Heading("Pilot"));
        list.AddChild(Row.Choice("Gloves", "What you wear in the cockpit.", Gloves, () => settings.Gloves, Keep<GloveColor>(v => settings.Gloves = v)));
        foot.AddChild(Side(new MenuButton("CHOOSE THIS JET", "Keep this jet and its paint.", () => Back(), strong: true), new MenuButton("Factory paint", "Removes pattern, number and tint.", () =>
        {
            Look(_ => JetLook.Factory);
            foreach (Node n in list.GetChildren()) (n as MenuItem)?.QueueRedraw();
        })));
        ShowJet?.Invoke(jet.Id, settings.Look);
        return root;
    }

    /// <summary>How the jet flies compared with the others.</summary>
    private sealed partial class Bars : Control
    {
        private readonly (string Name, string Text, float Value)[] bars;

        public Bars(JetDefinition jet)
        {
            Airframe a = jet.Flight.Real!;
            double Climb(Airframe f) => f.ClimbRate > 0 ? f.ClimbRate : Enumerable.Range(20, 79).Max(m => f.SpareClimb(0, m / 100.0));
            float Share(Func<JetDefinition, double> of) => (float)(of(jet) / JetCatalog.All.Max(of));
            bars = new[]
            {
                ("Top speed", $"Mach {a.HighMach:0.00}", Share(j => j.Flight.Real!.HighMach)),
                ("Low down", $"{a.LowMach * 1225:0} km/h", Share(j => j.Flight.Real!.LowMach)),
                ("Climb", $"{Climb(a):0} m/s", Share(j => Climb(j.Flight.Real!))),
                ("Turn limit", $"{jet.Flight.MaxG:0.#} G", Share(j => j.Flight.MaxG)),
                ("Roll", $"{jet.Flight.MaxRollRate * MathUtil.Rad2Deg:0}°/s", Share(j => j.Flight.MaxRollRate)),
                ("Thrust / weight", $"{a.WetThrust / a.Mass / 9.81:0.00}", Share(j => j.Flight.Real!.WetThrust / j.Flight.Real!.Mass)),
            };
            CustomMinimumSize = new Vector2(0, bars.Length * 32);
            MouseFilter = MouseFilterEnum.Ignore;
        }

        public override void _Draw()
        {
            for (int i = 0; i < bars.Length; i++)
            {
                float y = i * 32 + 16, x = 170, w = Size.X - x - 130;
                Ui.Write(this, Ink.Font, 16, y, bars[i].Name, 19, Ui.Soft);
                DrawRect(new Rect2(x, y - 3, w, 6), new Color(1, 1, 1, 0.13f));
                DrawRect(new Rect2(x, y - 3, w * bars[i].Value, 6), Ui.Accent);
                Ui.Write(this, Ui.Bold, Size.X - 14, y, bars[i].Text, 19, Ui.Text, HorizontalAlignment.Right);
            }
        }
    }

    /// <summary>Shown while a world is built.</summary>
    private sealed partial class LoadingPage : Control
    {
        private static readonly string[] Tips =
        {
            "Fly low over water and look back: your jet tears up the sea.", "Break Mach 1 below 5000 m to see the cone of vapor.", "The SR-71 needs height: climb to 20 km, then let it run to Mach 3.", "The A-10 turns best below 500 km/h.", "The F-14 folds its wings back as it gets faster.",
            "Roll first, then pull: that is how a jet turns.", "Slow down before a tight canyon: B opens the airbrake.", "Put the landing gear away after takeoff. It costs speed.",
            "Press C to switch between the cockpit and the view from behind.", "Pulling too hard for too long makes the pilot black out.", "The circle with wings shows where you are really flying to.",
        };
        private readonly Func<float> progress;
        private readonly string tip = Tips[GD.Randi() % Tips.Length];
        private float shown;

        public LoadingPage(Func<float> progress)
        {
            this.progress = progress;
            SetAnchorsPreset(LayoutPreset.FullRect);
        }

        public override void _Process(double dt)
        {
            shown = Math.Max(shown, Mathf.Lerp(shown, progress(), Math.Min(1, (float)dt * 6)));
            QueueRedraw();
        }

        public override void _Draw()
        {
            DrawRect(new Rect2(-100, -100, Size + new Vector2(200, 200)), new Color(0.012f, 0.018f, 0.028f));
            Vector2 mid = Size / 2;
            Ui.Write(this, Ui.Slanted, mid.X, mid.Y - 60, "SKY RACERS", 76, Ui.Text, HorizontalAlignment.Center, 1400);
            DrawRect(new Rect2(mid.X - 260, mid.Y + 20, 520, 4), new Color(1, 1, 1, 0.14f));
            DrawRect(new Rect2(mid.X - 260, mid.Y + 20, 520 * shown, 4), Ui.Accent);
            Ui.Write(this, Ink.Font, mid.X, mid.Y + 52, "Building the world", 20, Ui.Soft, HorizontalAlignment.Center);
            Ui.Write(this, Ink.Font, mid.X, Size.Y - 90, tip, 22, Ui.Soft, HorizontalAlignment.Center, 1400);
        }
    }
}
