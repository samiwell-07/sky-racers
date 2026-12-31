using System;
using System.Linq;
using Godot;

namespace SkyRacers;

// The settings screen and its tabs.
public sealed partial class Menus
{
    private static readonly string[] Tabs = { "Picture", "Sound", "Flying", "Buttons" };

    private Control SettingsPage()
    {
        var (root, list, foot) = Panel("SETTINGS", "", 940);
        var tabs = new HBoxContainer();
        tabs.AddThemeConstantOverride("separation", 8);
        for (int i = 0; i < Tabs.Length; i++)
        {
            int at = i;
            tabs.AddChild(new MenuButton(Tabs[i], "", () =>
            {
                tab = at;
                Show(Screen.Settings);
            }, strong: i == tab));
        }
        Node all = list.GetParent().GetParent();
        all.AddChild(tabs);
        all.MoveChild(tabs, 1);
        switch (tab)
        {
            case 0: PictureTab(list); break;
            case 1: SoundTab(list); break;
            case 2: FlyingTab(list); break;
            default: ButtonsTab(list); break;
        }
        foot.AddChild(Side(new MenuButton("DONE", "Settings are saved.", () =>
        {
            settings.Save();
            if (!Back()) Resume?.Invoke();
        }, strong: true)));
        return root;
    }

    private void PictureTab(VBoxContainer list)
    {
        list.AddChild(Row.Choice("Quality", "Lower quality draws fewer pixels, trees and cloud details, and runs faster.", new[] { (Quality.Low, "Low"), (Quality.Medium, "Medium"), (Quality.High, "High") }, () => settings.Quality, Keep<Quality>(v => settings.Quality = v)));
        list.AddChild(Row.Choice("Keep it smooth", "Draws the world with fewer pixels whenever the frame rate drops below this. Text stays sharp.", new[] { (0.0, "Off"), (30.0, "30 per second"), (40.0, "40 per second"), (60.0, "60 per second") }, () => settings.SmoothGoal, Keep<double>(v => settings.SmoothGoal = v)));
        list.AddChild(Row.Slider("Motion blur", "How much the ground smears when you fly fast and low. 0% turns it off.", 0, 2, 0.1, () => settings.BlurStrength, Keep<double>(v => settings.BlurStrength = v), Ui.Percent));
        list.AddChild(Row.Switch("Sunbeams", "Light rays past mountains and clouds when the sun is low. Not in Low quality.", () => settings.Sunbeams, Keep<bool>(v => settings.Sunbeams = v)));
        list.AddChild(Row.Switch("Movie lens", "A wide streak of light and soft reflections when you look toward the sun.", () => settings.LensFlare, Keep<bool>(v => settings.LensFlare = v)));
        list.AddChild(Row.Switch("Fullscreen", "Also with the F key.", () => settings.Fullscreen, Keep<bool>(v => settings.Fullscreen = v)));
        list.AddChild(Heading("On-screen instruments"));
        list.AddChild(Row.Slider("Size", "Size of speed, altitude, radar and the other instruments.", 0.75, 1.5, 0.05, () => settings.HudScale, Keep<double>(v => settings.HudScale = v), Ui.Percent));
        list.AddChild(Row.Switch("Radar", "The round map at the bottom left. The cockpit always has its own.", () => settings.ShowRadar, Keep<bool>(v => settings.ShowRadar = v)));
        list.AddChild(Row.Choice("Radar range", "Also with the Z key while flying.", new[] { (2000.0, "2 km"), (5000.0, "5 km"), (10000.0, "10 km"), (20000.0, "20 km") }, () => settings.RadarRange, Keep<double>(v => settings.RadarRange = v)));
        list.AddChild(Row.Switch("Start in the cockpit", "Otherwise you start behind the jet. C switches at any time.", () => settings.CockpitView, Keep<bool>(v => settings.CockpitView = v)));
    }

    private void SoundTab(VBoxContainer list)
    {
        list.AddChild(Ui.Label("There is no sound yet: it is still being built.", 20, Ui.Accent));
        list.AddChild(Ui.Gap(8));
        list.AddChild(Row.Slider("Everything", "", 0, 1, 0.05, () => settings.MasterVolume, Keep<double>(v => settings.MasterVolume = v), Ui.Percent));
        list.AddChild(Row.Slider("Engine", "Your own jet.", 0, 1, 0.05, () => settings.EngineVolume, Keep<double>(v => settings.EngineVolume = v), Ui.Percent));
        list.AddChild(Row.Slider("Effects", "Gates, crashes and other jets.", 0, 1, 0.05, () => settings.EffectsVolume, Keep<double>(v => settings.EffectsVolume = v), Ui.Percent));
        list.AddChild(Row.Slider("Warnings", "Stall and pull up.", 0, 1, 0.05, () => settings.WarningsVolume, Keep<double>(v => settings.WarningsVolume = v), Ui.Percent));
    }

    private void FlyingTab(VBoxContainer list)
    {
        list.AddChild(Row.Slider("Stick strength", "How strongly the jet answers.", 0.3, 1.5, 0.05, () => settings.Sensitivity, Keep<double>(v => settings.Sensitivity = v), Ui.Percent));
        list.AddChild(Row.Switch("Swap up and down", "On: the nose-down key lifts the nose.", () => settings.InvertPitch, Keep<bool>(v => settings.InvertPitch = v)));
        list.AddChild(Heading("Mouse"));
        list.AddChild(Row.Choice("The mouse", "Look around the cockpit, or steer the jet.", new[] { (false, "Looks around"), (true, "Flies the jet") }, () => settings.MouseFlight, Keep<bool>(v => settings.MouseFlight = v)));
        list.AddChild(Row.Slider("Mouse speed", "Only for flying with the mouse.", 0.2, 3, 0.1, () => settings.MouseSensitivity, Keep<double>(v => settings.MouseSensitivity = v), v => $"{v:0.0}"));
        list.AddChild(Heading("Controller"));
        list.AddChild(Row.Slider("Dead zone", "Raise it if the jet drifts while you do not touch the stick.", 0, 0.4, 0.01, () => settings.DeadZone, Keep<double>(v => settings.DeadZone = v), Ui.Percent));
        list.AddChild(Row.Slider("Softness", "Makes small movements finer without losing full deflection.", 0, 1, 0.05, () => settings.Expo, Keep<double>(v => settings.Expo = v), Ui.Percent));
        list.AddChild(Heading("Throttle lever"));
        list.AddChild(Row.Switch("Use a lever", "For a flight stick or throttle with its own lever.", () => settings.UseLever, Keep<bool>(v => settings.UseLever = v)));
        list.AddChild(Row.Choice("Lever axis", "Move the lever: the number below should change.", Enumerable.Range(0, 8).Select(i => (i, $"Axis {i}")).ToArray(), () => settings.LeverAxis, Keep<int>(v => settings.LeverAxis = v)));
        Row now = Row.Info("Lever now", () => controls.LeverRaw is { } v ? $"{v:+0.00;-0.00;0.00}" : "nothing connected");
        list.AddChild(now);
        var ticker = new Timer { WaitTime = 0.05, Autostart = true };
        ticker.Timeout += now.QueueRedraw;
        list.AddChild(ticker);
        void Capture(Action<double> set)
        {
            if (controls.LeverRaw is { } v) Keep(set)(v);
        }
        list.AddChild(Row.Action("Idle position", "Pull the lever all the way back, then press Enter.", () => $"{settings.LeverIdle:+0.00;-0.00;0.00}", () => Capture(v => settings.LeverIdle = v)));
        list.AddChild(Row.Action("Full position", "Push the lever all the way forward, then press Enter.", () => $"{settings.LeverFull:+0.00;-0.00;0.00}", () => Capture(v => settings.LeverFull = v)));
    }

    private void ButtonsTab(VBoxContainer list)
    {
        var rows = new System.Collections.Generic.List<Row>();
        void Refresh() => rows.ForEach(r => r.QueueRedraw());
        GameAction? waiting = null;
        bool waitingPad = false;
        list.AddChild(Heading("Keyboard"));
        foreach (GameAction a in Enum.GetValues<GameAction>())
        {
            Row r = Row.Action(Controls.Labels[a], "Press Enter, then the new key. Escape keeps the old one.", () => waiting == a && !waitingPad ? "press a key" : controls.KeyLabel(a), () =>
            {
                controls.CancelCapture();
                (waiting, waitingPad) = (a, false);
                // Wait for the Enter key itself to pass.
                Callable.From(() => controls.CaptureKey(k =>
                {
                    waiting = null;
                    if (k != Key.None) controls.Bind(a, k);
                    Refresh();
                })).CallDeferred();
                Refresh();
            });
            rows.Add(r);
            list.AddChild(r);
        }
        list.AddChild(Heading("Controller"));
        foreach (GameAction a in Enum.GetValues<GameAction>().Where(Controls.HasButton))
        {
            Row r = Row.Action(Controls.Labels[a], "Press Enter, then the new controller button.", () => waiting == a && waitingPad ? "press a button" : controls.ButtonLabel(a), () =>
            {
                controls.CancelCapture();
                (waiting, waitingPad) = (a, true);
                Callable.From(() => controls.CaptureButton(b =>
                {
                    waiting = null;
                    controls.BindButton(a, b);
                    Refresh();
                })).CallDeferred();
                Refresh();
            });
            rows.Add(r);
            list.AddChild(r);
        }
        list.AddChild(Ui.Gap(12));
        list.AddChild(new MenuButton("Put back the original keys and buttons", "", () =>
        {
            controls.ResetBindings();
            Refresh();
        }));
    }
}
