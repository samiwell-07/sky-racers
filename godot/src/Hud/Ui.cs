using System;
using Godot;

namespace SkyRacers;

/// <summary>Colors and small helpers shared by every screen.</summary>
public static class Ui
{
    public static readonly Color Accent = new(1.0f, 0.55f, 0.16f), Text = new(0.95f, 0.96f, 0.97f), Soft = new(0.70f, 0.75f, 0.80f), Glass = new(0.025f, 0.035f, 0.05f, 0.74f), Line = new(1, 1, 1, 0.12f);
    public static readonly Font Bold = new FontVariation { BaseFont = Ink.Font, VariationEmbolden = 0.55f, SpacingGlyph = 1 };
    public static readonly Font Slanted = new FontVariation { BaseFont = Ink.Font, VariationEmbolden = 0.9f, SpacingGlyph = 4, VariationTransform = new Transform2D(new Vector2(1, 0.2f), new Vector2(0, 1), Vector2.Zero) };

    public static StyleBoxFlat Box(Color fill, int radius = 4, int margin = 0, Color? border = null)
    {
        var s = new StyleBoxFlat { BgColor = fill };
        s.SetCornerRadiusAll(radius);
        s.SetContentMarginAll(margin);
        if (border is { } b)
        {
            s.BorderColor = b;
            s.SetBorderWidthAll(1);
        }
        return s;
    }

    public static Label Label(string text, int size = 22, Color? color = null, Font? font = null, bool wrap = false)
    {
        var l = new Label { Text = text, AutowrapMode = wrap ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off, MouseFilter = Control.MouseFilterEnum.Ignore };
        l.AddThemeFontOverride("font", font ?? Ink.Font);
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", color ?? Text);
        return l;
    }

    public static Control Gap(float height) => new() { CustomMinimumSize = new Vector2(0, height), MouseFilter = Control.MouseFilterEnum.Ignore };

    /// <summary>Text drawn from its left edge (or right edge) around the vertical middle `y`.</summary>
    public static void Write(CanvasItem c, Font font, float x, float y, string text, int size, Color color, HorizontalAlignment align = HorizontalAlignment.Left, float width = 900)
    {
        float at = align switch { HorizontalAlignment.Right => x - width, HorizontalAlignment.Center => x - width / 2, _ => x };
        c.DrawString(font, new Vector2(at, y + size * 0.36f), text, align, width, size, color);
    }

    public static string Clock(double hour) => $"{(int)hour % 24}:{(int)(hour % 1 * 60 + 0.5) % 60:00}";
    public static string Percent(double v) => $"{Math.Round(v * 100)}%";
}

/// <summary>Something in a menu that can be chosen: lights up smoothly, and explains itself in the footer.</summary>
public abstract partial class MenuItem : Control
{
    private float hot;
    private bool over;

    protected MenuItem(string hint)
    {
        Hint = hint;
        FocusMode = FocusModeEnum.All;
        MouseEntered += () =>
        {
            over = true;
            if (!Disabled) GrabFocus();
        };
        MouseExited += () => over = false;
        FocusEntered += () => Sounds?.Invoke(false);
    }

    /// <summary>Called when an item is reached (false) or used (true); the sound system listens.</summary>
    public static Action<bool>? Sounds { get; set; }

    public string Hint { get; set; }
    private readonly bool disabled;
    public bool Disabled
    {
        get => disabled;
        init
        {
            disabled = value;
            if (value) FocusMode = FocusModeEnum.None;
        }
    }

    /// <summary>Selected first when its screen opens.</summary>
    public bool Preferred { get; init; }
    protected float Hot => hot;
    protected bool Over => over;

    public override void _Process(double dt)
    {
        float target = HasFocus() ? 1 : 0;
        if (Mathf.IsEqualApprox(hot, target)) return;
        hot = Mathf.MoveToward(hot, target, (float)dt * 7);
        QueueRedraw();
    }

    protected static bool Accepts(InputEvent e) => e.IsActionPressed("ui_accept");
}

/// <summary>A button. The big ones make up the main menu.</summary>
public sealed partial class MenuButton : MenuItem
{
    private readonly string text;
    private readonly Action click;
    private readonly bool big, strong;
    /// <summary>Letter height; small for rows of many buttons.</summary>
    public int Letters { get; init; } = 22;
    private readonly string tag;

    public MenuButton(string text, string hint, Action click, bool big = false, bool strong = false, string tag = "") : base(hint)
    {
        (this.text, this.click, this.big, this.strong, this.tag) = (text, click, big, strong, tag);
        CustomMinimumSize = new Vector2(big ? 440 : 150, big ? 66 : 52);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
    }

    public override void _GuiInput(InputEvent e)
    {
        bool clicked = e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true };
        if (!clicked && !Accepts(e)) return;
        AcceptEvent();
        if (Disabled) return;
        Sounds?.Invoke(true);
        click();
    }

    public override void _Draw()
    {
        float mid = Size.Y / 2, h = Hot;
        if (big)
        {
            Color ink = Disabled ? new Color(1, 1, 1, 0.34f) : Ui.Text.Lerp(Colors.White, h);
            if (h > 0)
            {
                // A bar of light sweeps in from the left.
                DrawPolygon(new[] { new Vector2(0, 0), new Vector2(Size.X * h, 0), new Vector2(Size.X * h, Size.Y), new Vector2(0, Size.Y) },
                    new[] { Ui.Accent with { A = 0.62f * h }, Ui.Accent with { A = 0 }, Ui.Accent with { A = 0 }, Ui.Accent with { A = 0.62f * h } });
                DrawRect(new Rect2(0, 0, 5, Size.Y), Ui.Accent with { A = h });
            }
            Ui.Write(this, Ui.Bold, 24 + 14 * h, mid, text, 34, ink);
            if (tag.Length > 0) Ui.Write(this, Ink.Font, Size.X - 18, mid, tag, 18, new Color(1, 1, 1, 0.4f), HorizontalAlignment.Right);
            return;
        }
        Color fill = strong ? Ui.Accent.Darkened(0.12f * (1 - h)) : new Color(1, 1, 1, 0.07f + 0.13f * h);
        DrawStyleBox(Ui.Box(Disabled ? new Color(1, 1, 1, 0.03f) : fill, 5, 0, h > 0 ? Colors.White with { A = 0.75f * h } : null), new Rect2(Vector2.Zero, Size));
        Ui.Write(this, Ui.Bold, Size.X / 2, mid, text, Letters, Disabled ? new Color(1, 1, 1, 0.3f) : strong ? new Color(0.09f, 0.05f, 0.02f) : Ui.Text, HorizontalAlignment.Center);
    }
}

/// <summary>
/// One line of settings: a name, and a value changed with left and right, by clicking, or by dragging.
/// Used for choices, switches and sliders alike, so every screen works with any device.
/// </summary>
public sealed partial class Row : MenuItem
{
    private const float ValueWidth = 0.54f;
    private readonly string name;
    private readonly Func<string> value;
    private readonly Action<int> step;
    private readonly Func<double>? fill;
    private readonly Action<double>? slide;
    private readonly Action? press;
    private bool dragging;

    private Row(string name, string hint, Func<string> value, Action<int> step, Func<double>? fill = null, Action<double>? slide = null, Action? press = null) : base(hint)
    {
        (this.name, this.value, this.step, this.fill, this.slide, this.press) = (name, value, step, fill, slide, press);
        CustomMinimumSize = new Vector2(420, 46);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
    }

    public static Row Choice<T>(string name, string hint, (T Value, string Text)[] options, Func<T> get, Action<T> set)
    {
        int Index() => Math.Max(0, Array.FindIndex(options, o => Equals(o.Value, get())));
        return new Row(name, hint, () => options[Index()].Text, by => set(options[(Index() + by + options.Length) % options.Length].Value));
    }

    public static Row Switch(string name, string hint, Func<bool> get, Action<bool> set) => new(name, hint, () => get() ? "On" : "Off", _ => set(!get()));

    public static Row Slider(string name, string hint, double min, double max, double by, Func<double> get, Action<double> set, Func<double, string> text)
    {
        void Set(double v) => set(Math.Round(Math.Clamp(Math.Round(v / by) * by, min, max), 4));
        return new Row(name, hint, () => text(get()), k => Set(get() + k * by), () => (get() - min) / (max - min), f => Set(min + f * (max - min)));
    }

    /// <summary>A line whose value changes in its own way, such as a key waiting to be pressed.</summary>
    public static Row Action(string name, string hint, Func<string> value, Action press) => new(name, hint, value, _ => press(), press: press);

    /// <summary>A line that only shows something.</summary>
    public static Row Info(string name, Func<string> value) => new(name, "", value, _ => { }) { FocusMode = FocusModeEnum.None };

    private Rect2 Bar => new(Size.X * (1 - ValueWidth) + 8, 0, Size.X * ValueWidth - 96, Size.Y);

    private void Change(int by)
    {
        Sounds?.Invoke(true);
        step(by);
        QueueRedraw();
    }

    public override void _GuiInput(InputEvent e)
    {
        if (press is not null)
        {
            if (!Accepts(e) && e is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }) return;
            AcceptEvent();
            Sounds?.Invoke(true);
            press();
            QueueRedraw();
            return;
        }
        if (e.IsActionPressed("ui_left", true) || e.IsActionPressed("ui_right", true))
        {
            AcceptEvent();
            Change(e.IsAction("ui_left") ? -1 : 1);
        }
        else if (Accepts(e))
        {
            AcceptEvent();
            if (slide is null) Change(1);
        }
        else if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b)
        {
            AcceptEvent();
            dragging = b.Pressed && slide is not null;
            if (dragging) Drag(b.Position);
            else if (b.Pressed) Change(b.Position.X > Size.X * (1 - ValueWidth) && b.Position.X < Size.X * (1 - ValueWidth / 2) ? -1 : 1);
        }
        else if (dragging && e is InputEventMouseMotion m)
        {
            AcceptEvent();
            Drag(m.Position);
        }
    }

    private void Drag(Vector2 at)
    {
        slide!(Mathf.Clamp((at.X - Bar.Position.X) / Bar.Size.X, 0, 1));
        QueueRedraw();
    }

    public override void _Draw()
    {
        float mid = Size.Y / 2, h = Hot, left = Size.X * (1 - ValueWidth);
        if (h > 0)
        {
            DrawStyleBox(Ui.Box(new Color(1, 1, 1, 0.09f * h), 4), new Rect2(Vector2.Zero, Size));
            DrawRect(new Rect2(0, 6, 3, Size.Y - 12), Ui.Accent with { A = h });
        }
        else DrawRect(new Rect2(12, Size.Y - 1, Size.X - 24, 1), new Color(1, 1, 1, 0.06f));
        Ui.Write(this, Ink.Font, 16, mid, name, 21, Ui.Soft.Lerp(Colors.White, h));
        if (fill is not null)
        {
            Rect2 b = Bar;
            float at = b.Position.X + b.Size.X * Mathf.Clamp((float)fill(), 0, 1);
            DrawLine(new Vector2(b.Position.X, mid), new Vector2(b.End.X, mid), new Color(1, 1, 1, 0.22f), 4);
            DrawLine(new Vector2(b.Position.X, mid), new Vector2(at, mid), Ui.Accent, 4);
            DrawCircle(new Vector2(at, mid), 7 + 2 * h, Colors.White, true, -1, true);
            Ui.Write(this, Ui.Bold, Size.X - 14, mid, value(), 20, Ui.Text, HorizontalAlignment.Right);
            return;
        }
        float center = left + Size.X * ValueWidth / 2;
        Ui.Write(this, Ui.Bold, center, mid, value(), 21, Ui.Text, HorizontalAlignment.Center, Size.X * ValueWidth - 60);
        if (press is not null || FocusMode == FocusModeEnum.None) return;
        foreach (int s in new[] { -1, 1 })
        {
            var tip = new Vector2(s < 0 ? left + 12 : Size.X - 14, mid);
            DrawPolyline(new[] { tip - new Vector2(s * 8, 8), tip, tip - new Vector2(s * 8, -8) }, Ui.Soft.Lerp(Ui.Accent, h), 2.5f, true);
        }
    }
}
