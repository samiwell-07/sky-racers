using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

public enum GameAction
{
    NoseDown, NoseUp, RollLeft, RollRight, ThrottleUp, ThrottleDown, Airbrake, Gear, Lights, Camera, Respawn, Pause, Help, Fullscreen,
    Gun, Missile, Flares, RadarZoom, LookBack,
}

/// <summary>Keyboard, controller, mouse and throttle lever, merged into flight controls and button presses.</summary>
public sealed partial class Controls : Node
{
    /// <summary>Added to an axis number to tell a trigger from a button.</summary>
    public const int TriggerBase = 100;

    private static readonly Dictionary<GameAction, Key[]> DefaultKeys = new()
    {
        [GameAction.NoseDown] = new[] { Key.W }, [GameAction.NoseUp] = new[] { Key.S }, [GameAction.RollLeft] = new[] { Key.A }, [GameAction.RollRight] = new[] { Key.D },
        [GameAction.ThrottleUp] = new[] { Key.Up, Key.Shift }, [GameAction.ThrottleDown] = new[] { Key.Down, Key.Ctrl }, [GameAction.Airbrake] = new[] { Key.B },
        [GameAction.Gear] = new[] { Key.G }, [GameAction.Lights] = new[] { Key.L }, [GameAction.Camera] = new[] { Key.C }, [GameAction.Respawn] = new[] { Key.R },
        [GameAction.Pause] = new[] { Key.P, Key.Escape }, [GameAction.Help] = new[] { Key.H }, [GameAction.Fullscreen] = new[] { Key.F }, [GameAction.Gun] = new[] { Key.Space },
        [GameAction.Missile] = new[] { Key.Q }, [GameAction.Flares] = new[] { Key.E }, [GameAction.RadarZoom] = new[] { Key.Z }, [GameAction.LookBack] = new[] { Key.X },
    };

    private static readonly Dictionary<GameAction, int> DefaultButtons = new()
    {
        [GameAction.ThrottleUp] = TriggerBase + (int)JoyAxis.TriggerRight, [GameAction.ThrottleDown] = TriggerBase + (int)JoyAxis.TriggerLeft, [GameAction.Airbrake] = (int)JoyButton.A,
        [GameAction.Gear] = (int)JoyButton.B, [GameAction.Lights] = (int)JoyButton.DpadUp, [GameAction.Camera] = (int)JoyButton.Y, [GameAction.Respawn] = (int)JoyButton.Back,
        [GameAction.Pause] = (int)JoyButton.Start, [GameAction.Help] = (int)JoyButton.DpadLeft, [GameAction.RadarZoom] = (int)JoyButton.DpadDown, [GameAction.Gun] = (int)JoyButton.RightShoulder,
        [GameAction.Missile] = (int)JoyButton.LeftShoulder, [GameAction.Flares] = (int)JoyButton.X, [GameAction.LookBack] = (int)JoyButton.RightStick,
    };

    public static readonly Dictionary<GameAction, string> Labels = new()
    {
        [GameAction.NoseDown] = "Nose down", [GameAction.NoseUp] = "Nose up", [GameAction.RollLeft] = "Roll left", [GameAction.RollRight] = "Roll right",
        [GameAction.ThrottleUp] = "Throttle up", [GameAction.ThrottleDown] = "Throttle down", [GameAction.Airbrake] = "Airbrake (hold)", [GameAction.Gear] = "Landing gear",
        [GameAction.Lights] = "Lights on / off", [GameAction.Camera] = "Chase / cockpit view", [GameAction.Respawn] = "Respawn / restart", [GameAction.Pause] = "Pause menu",
        [GameAction.Help] = "Show help", [GameAction.Fullscreen] = "Fullscreen", [GameAction.Gun] = "Gun (hold)", [GameAction.Missile] = "Missile", [GameAction.Flares] = "Flares",
        [GameAction.RadarZoom] = "Radar range", [GameAction.LookBack] = "Look back (hold)",
    };

    private readonly Settings settings;
    private readonly HashSet<GameAction> held = new(), pressed = new();
    private double keyPitch, keyRoll, mousePitch, mouseRoll, wheel;
    private Vector2 look;
    /// <summary>As far as a strapped-in pilot can look around: 120 degrees to each side.</summary>
    private const float Shoulder = 2.09f;
    private double resting;
    private float behind;
    private Action<Key>? captureKey;
    private Action<int>? captureButton;

    public Controls(Settings settings)
    {
        this.settings = settings;
        Name = "Controls";
        ProcessPriority = -100;
    }

    /// <summary>False while a menu is open: nothing reaches the jet.</summary>
    public bool Flying { get; set; }
    public bool PadConnected => Input.GetConnectedJoypads().Count > 0;
    public bool Capturing => captureKey is not null || captureButton is not null;

    public IReadOnlyList<Key> KeysOf(GameAction a) => settings.Keys.TryGetValue(a.ToString(), out List<long>? k) ? k.Select(v => (Key)v).ToList() : DefaultKeys[a];
    public int? ButtonOf(GameAction a) => settings.Buttons.TryGetValue(a.ToString(), out int b) ? (b < 0 ? null : b) : DefaultButtons.TryGetValue(a, out int d) ? d : null;
    public static bool HasButton(GameAction a) => DefaultButtons.ContainsKey(a);

    public string KeyLabel(GameAction a) => KeysOf(a).Count == 0 ? "none" : string.Join(" / ", KeysOf(a).Select(k => k switch { Key.Up => "↑", Key.Down => "↓", Key.Escape => "Esc", _ => OS.GetKeycodeString(k) }));

    public string ButtonLabel(GameAction a) => a switch
    {
        GameAction.NoseDown or GameAction.NoseUp => "left stick ↕",
        GameAction.RollLeft or GameAction.RollRight => "left stick ↔",
        _ => ButtonOf(a) switch
        {
            null => "none",
            >= TriggerBase => ButtonOf(a) == TriggerBase + (int)JoyAxis.TriggerRight ? "RT" : "LT",
            0 => "A", 1 => "B", 2 => "X", 3 => "Y", 4 => "Back", 6 => "Start", 7 => "L-stick", 8 => "R-stick", 9 => "LB", 10 => "RB", 11 => "D-pad ↑", 12 => "D-pad ↓", 13 => "D-pad ←", 14 => "D-pad →",
            { } b => $"Button {b}",
        },
    };

    /// <summary>Gives the action a new key and takes that key away from any other action.</summary>
    public void Bind(GameAction a, Key key)
    {
        foreach (GameAction other in Enum.GetValues<GameAction>())
            if (other != a && KeysOf(other).Contains(key)) settings.Keys[other.ToString()] = KeysOf(other).Where(k => k != key).Select(k => (long)k).ToList();
        settings.Keys[a.ToString()] = new List<long> { (long)key };
        settings.Save();
    }

    public void BindButton(GameAction a, int button)
    {
        foreach (GameAction other in DefaultButtons.Keys) if (other != a && ButtonOf(other) == button) settings.Buttons[other.ToString()] = -1;
        settings.Buttons[a.ToString()] = button;
        settings.Save();
    }

    public void ResetBindings()
    {
        settings.Keys.Clear();
        settings.Buttons.Clear();
        settings.Save();
    }

    /// <summary>The next key (or controller button) goes to `done` instead of the game. Escape cancels.</summary>
    public void CaptureKey(Action<Key> done) => captureKey = done;
    public void CaptureButton(Action<int> done) => captureButton = done;
    public void CancelCapture() => (captureKey, captureButton) = (null, null);

    public bool Held(GameAction a) => held.Contains(a);

    /// <summary>True once per press.</summary>
    public bool Pressed(GameAction a) => pressed.Remove(a);

    /// <summary>Drops everything held or pressed, so menu keys never reach the jet.</summary>
    public void Clear()
    {
        held.Clear();
        // A key that is still down, like the Escape that closed a menu, counts only when pressed again.
        foreach (GameAction a in Enum.GetValues<GameAction>()) if (Down(a)) held.Add(a);
        pressed.Clear();
        keyPitch = keyRoll = mousePitch = mouseRoll = wheel = 0;
        look = Vector2.Zero;
        behind = 0;
    }

    public override void _Input(InputEvent e)
    {
        if (captureKey is not null && e is InputEventKey { Pressed: true } ck)
        {
            Action<Key> done = captureKey;
            captureKey = null;
            if (ck.PhysicalKeycode != Key.Escape) done(ck.PhysicalKeycode);
            else done(Key.None);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (captureButton is not null && e is InputEventJoypadButton { Pressed: true } cb)
        {
            Action<int> done = captureButton;
            captureButton = null;
            done((int)cb.ButtonIndex);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (e is InputEventMouseMotion m && Input.MouseMode == Input.MouseModeEnum.Captured && Flying)
        {
            if (settings.MouseFlight)
            {
                double gain = 0.004 * settings.MouseSensitivity;
                mouseRoll = Math.Clamp(mouseRoll + m.Relative.X * gain, -1, 1);
                mousePitch = Math.Clamp(mousePitch + (settings.InvertPitch ? -1 : 1) * m.Relative.Y * gain, -1, 1);
            }
            else
            {
                resting = 0;
                look = new Vector2(Math.Clamp(look.X - m.Relative.X * 0.0022f, -Shoulder, Shoulder), Math.Clamp(look.Y - m.Relative.Y * 0.0022f, -1.0f, 1.2f));
            }
        }
        if (e is InputEventMouseButton { Pressed: true } w && Flying)
        {
            if (w.ButtonIndex == MouseButton.WheelUp) wheel = Math.Min(1, wheel + 0.1);
            if (w.ButtonIndex == MouseButton.WheelDown) wheel = Math.Max(-1, wheel - 0.1);
        }
    }

    private static bool KeyDown(Key k) => Input.IsPhysicalKeyPressed(k);

    private bool PadDown(int button)
    {
        foreach (int id in Input.GetConnectedJoypads())
            if (button >= TriggerBase ? Input.GetJoyAxis(id, (JoyAxis)(button - TriggerBase)) > 0.35f : Input.IsJoyButtonPressed(id, (JoyButton)button)) return true;
        return false;
    }

    /// <summary>Alt+F4 and Alt+Tab are not for the jet.</summary>
    private bool Down(GameAction a) => !Capturing && !KeyDown(Key.Alt) && (KeysOf(a).Any(KeyDown) || (ButtonOf(a) is { } b && PadDown(b)));

    public override void _Process(double dt)
    {
        foreach (GameAction a in Enum.GetValues<GameAction>())
        {
            bool down = Down(a);
            if (down && held.Add(a)) pressed.Add(a);
            else if (!down) held.Remove(a);
        }
        double Axis(GameAction minus, GameAction plus) => (Held(plus) ? 1 : 0) - (Held(minus) ? 1 : 0);
        double Ramp(double current, double target)
        {
            double step = (target == 0 || Math.Sign(target) != Math.Sign(current) ? 12 : 5) * dt;
            return Math.Clamp(current + Math.Clamp(target - current, -step, step), -1, 1);
        }
        keyPitch = Ramp(keyPitch, Axis(GameAction.NoseDown, GameAction.NoseUp));
        keyRoll = Ramp(keyRoll, Axis(GameAction.RollLeft, GameAction.RollRight));
        double spring = Math.Exp(-2.5 * dt);
        mousePitch *= spring;
        mouseRoll *= spring;
        // The head stays where you turned it while the mouse moves, and goes back to the front soon after it rests.
        resting += dt;
        if (!settings.MouseFlight) look *= (float)Math.Exp(-1.1 * MathUtil.Smoothstep(0.6, 1.4, resting) * dt);
        // Looking over the shoulder takes a moment, there and back.
        behind = Mathf.MoveToward(behind, Held(GameAction.LookBack) ? 1 : 0, (float)dt * 2.6f);
    }

    private double Curve(double v)
    {
        double size = Math.Min(Math.Abs(v), 1);
        if (size <= settings.DeadZone) return 0;
        v = Math.Sign(v) * (size - settings.DeadZone) / (1 - settings.DeadZone);
        return (1 - settings.Expo) * v + settings.Expo * v * v * v;
    }

    private static double PadAxis(JoyAxis axis)
    {
        double best = 0;
        foreach (int id in Input.GetConnectedJoypads())
        {
            double v = Input.GetJoyAxis(id, axis);
            if (Math.Abs(v) > Math.Abs(best)) best = v;
        }
        return best;
    }

    /// <summary>Raw position of the lever's axis, for calibration; null without a device.</summary>
    public double? LeverRaw => PadConnected ? PadAxis((JoyAxis)settings.LeverAxis) : null;

    /// <summary>Where the pilot looks: yaw to the left and pitch up, in radians.</summary>
    public Vector2 Look
    {
        get
        {
            var stick = new Vector2((float)-Curve(PadAxis(JoyAxis.RightX)) * 2.2f, (float)-Curve(PadAxis(JoyAxis.RightY)) * 0.9f);
            Vector2 to = (look + stick).Lerp(new Vector2(Shoulder, 0.1f), Mathf.SmoothStep(0, 1, behind));
            return to with { X = Math.Clamp(to.X, -Shoulder, Shoulder) };
        }
    }

    public FlightControls Read()
    {
        if (!Flying) return default;
        double flip = settings.InvertPitch ? -1 : 1;
        double pitch = keyPitch * flip + Curve(PadAxis(JoyAxis.LeftY)) * flip + mousePitch;
        double roll = keyRoll + Curve(PadAxis(JoyAxis.LeftX)) + mouseRoll;
        double throttle = (KeysOf(GameAction.ThrottleUp).Any(KeyDown) ? 1 : 0) - (KeysOf(GameAction.ThrottleDown).Any(KeyDown) ? 1 : 0) + wheel * 8;
        wheel = 0;
        foreach (var (a, sign) in new[] { (GameAction.ThrottleUp, 1), (GameAction.ThrottleDown, -1) })
        {
            if (ButtonOf(a) is not { } b) continue;
            throttle += sign * (b >= TriggerBase ? Math.Max(0, PadAxis((JoyAxis)(b - TriggerBase))) : PadDown(b) ? 1 : 0);
        }
        var c = new FlightControls { Pitch = Math.Clamp(pitch * settings.Sensitivity, -1, 1), Roll = Math.Clamp(roll * settings.Sensitivity, -1, 1), Throttle = Math.Clamp(throttle, -1, 1) };
        if (settings.UseLever && LeverRaw is { } raw && settings.LeverFull != settings.LeverIdle)
        {
            c.Throttle = 0;
            c.ThrottleLever = Math.Clamp((raw - settings.LeverIdle) / (settings.LeverFull - settings.LeverIdle), 0, 1);
        }
        return c;
    }
}
