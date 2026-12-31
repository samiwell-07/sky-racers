using System;
using System.Collections.Generic;
using System.Linq;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>
/// Makes every sound of the game from noise and waves, so no recordings are needed. Values run from
/// -1 to 1. Loops end exactly where they begin. Safe to use on any thread.
/// </summary>
public static class Synth
{
    public const int Rate = 32000;

    /// <summary>A second-order filter (after the well-known audio cookbook by R. Bristow-Johnson).</summary>
    private sealed class Filter
    {
        private double b0, b1, b2, a1, a2, x1, x2, y1, y2;

        public static Filter Low(double hz, double q = 0.7) => new Filter().Set(hz, q, 0);
        public static Filter High(double hz, double q = 0.7) => new Filter().Set(hz, q, 1);
        public static Filter Band(double hz, double q) => new Filter().Set(hz, q, 2);

        public Filter Set(double hz, double q, int kind)
        {
            double w = 2 * Math.PI * Math.Min(hz, Rate * 0.45) / Rate, c = Math.Cos(w), alpha = Math.Sin(w) / (2 * q), a0 = 1 + alpha;
            (b0, b1, b2) = kind switch { 0 => ((1 - c) / 2, 1 - c, (1 - c) / 2), 1 => ((1 + c) / 2, -(1 + c), (1 + c) / 2), _ => (alpha, 0, -alpha) };
            (b0, b1, b2, a1, a2) = (b0 / a0, b1 / a0, b2 / a0, -2 * c / a0, (1 - alpha) / a0);
            return this;
        }

        public double Next(double x)
        {
            double y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
            (x2, x1, y2, y1) = (x1, x, y1, y);
            return y;
        }
    }

    private sealed class Random01
    {
        private readonly Func<double> next;
        public Random01(uint seed) => next = Rng.Mulberry32(seed);
        public double Value => next();
        public double Noise => next() * 2 - 1;
    }

    private static double Sin(double cycles) => Math.Sin(cycles * Math.PI * 2);

    /// <summary>Brings the loudest moment to `peak`. `Drive` above 1 presses the peaks down, so that all the rest gets louder and denser.</summary>
    private static float[] Level(double[] v, double peak, double drive = 0)
    {
        // Rumble below what anyone can hear only wastes loudness.
        Filter cut = Filter.High(38);
        double most = 1e-9;
        for (int k = 0; k < 2; k++) for (int i = k == 0 ? Math.Max(0, v.Length - Rate / 2) : 0; i < v.Length; i++) if (k == 0) cut.Next(v[i]); else most = Math.Max(most, Math.Abs(v[i] = cut.Next(v[i])));
        double top = drive > 0 ? Math.Tanh(drive) : 1;
        var result = new float[v.Length];
        for (int i = 0; i < v.Length; i++) result[i] = (float)((drive > 0 ? Math.Tanh(v[i] / most * drive) / top : v[i] / most) * peak);
        return result;
    }

    /// <summary>A sound without beginning or end: what comes after the end is blended into the start.</summary>
    private static float[] Loop(double seconds, double peak, Func<int, double> sample, double drive = 0)
    {
        int n = (int)(seconds * Rate), blend = Rate / 3, warm = Rate / 4;
        for (int i = -warm; i < 0; i++) sample(i);
        var v = new double[n];
        for (int i = 0; i < n + blend; i++)
        {
            double x = sample(i);
            if (i < n) v[i] = x;
            else
            {
                double t = (i - n) / (double)blend;
                v[i - n] = v[i - n] * Math.Sqrt(t) + x * Math.Sqrt(1 - t);
            }
        }
        return Level(v, peak, drive);
    }

    private static float[] Once(double seconds, double peak, Func<double, double> sample, double drive = 0)
    {
        var v = new double[(int)(seconds * Rate)];
        int fade = Math.Min(v.Length / 8, Rate / 50);
        for (int i = 0; i < v.Length; i++) v[i] = sample(i / (double)Rate) * Math.Min(1, (v.Length - i) / (double)fade);
        return Level(v, peak, drive);
    }

    /// <summary>Turning compressors and turbines: many thin tones that wobble a little, over a hiss.</summary>
    public static float[] Turbine()
    {
        const double length = 4;
        var r = new Random01(11);
        double[] tones = { 148, 233, 311, 466.5, 622, 700.5, 933, 1244.5, 1866, 2489, 3110.5, 3732 }, size = { 0.5, 0.45, 1, 0.5, 0.8, 0.28, 0.42, 0.46, 0.30, 0.2, 0.12, 0.10 };
        var phase = new double[tones.Length];
        var beat = new double[tones.Length];
        for (int i = 0; i < tones.Length; i++) (phase[i], beat[i]) = (r.Value, (1 + (int)(r.Value * 11)) / length);
        Filter hiss = Filter.Band(2100, 1.4);
        return Loop(length, 0.7, i =>
        {
            double t = i / (double)Rate, sum = hiss.Next(r.Noise) * 1.5;
            for (int k = 0; k < tones.Length; k++) sum += Sin(tones[k] * t + phase[k] + 0.10 * Sin(beat[k] * t)) * size[k] * (0.78 + 0.22 * Sin(beat[k] * t + phase[k]));
            return sum;
        });
    }

    /// <summary>The exhaust: broad, deep noise that never sits quite still.</summary>
    public static float[] Roar()
    {
        var r = new Random01(23);
        Filter low = Filter.Low(260), body = Filter.Band(520, 0.7), air = Filter.Band(1900, 0.6), slow = Filter.Low(5);
        return Loop(6, 0.8, _ =>
        {
            double n = r.Noise, swell = 1 + slow.Next(r.Noise) * 9;
            return (low.Next(n) * 2.6 + body.Next(n) * 1.0 + air.Next(n) * 0.16) * Math.Clamp(swell, 0.4, 1.7);
        }, 1.4);
    }

    /// <summary>The afterburner: very deep, and torn by crackling where the exhaust is faster than sound.</summary>
    public static float[] Burner()
    {
        var r = new Random01(37);
        Filter deep = Filter.Low(120, 0.9), body = Filter.Band(360, 0.5), dull = Filter.Low(2600), slow = Filter.Low(7);
        double crack = 0;
        return Loop(6, 0.85, _ =>
        {
            if (r.Value < 150.0 / Rate) crack += Math.Pow(r.Value, 3) * 3.4;
            crack *= 0.9955;
            double n = r.Noise, swell = Math.Clamp(1 + slow.Next(r.Noise) * 8, 0.5, 1.6);
            return (deep.Next(n) * 4.0 + body.Next(n) * 2.3) * swell + dull.Next(crack * (0.25 + 0.75 * r.Noise)) * 1.5;
        }, 2.2);
    }

    /// <summary>Air rushing past.</summary>
    public static float[] Wind()
    {
        var r = new Random01(41);
        Filter a = Filter.Band(700, 0.55), b = Filter.Band(2300, 0.6), hiss = Filter.High(4200), slow = Filter.Low(2.2);
        return Loop(7, 0.7, _ =>
        {
            double n = r.Noise, gust = Math.Clamp(1 + slow.Next(r.Noise) * 14, 0.45, 1.6);
            return (a.Next(n) * 1.2 + b.Next(n) * 0.75) * gust + hiss.Next(n) * 0.13;
        });
    }

    /// <summary>Torn air shaking the airframe.</summary>
    public static float[] Buffet()
    {
        var r = new Random01(53);
        Filter low = Filter.Low(75, 1.1), rattle = Filter.Band(260, 1.2), beat = Filter.Band(13, 1.6);
        return Loop(4, 0.8, _ =>
        {
            double shake = Math.Min(1.8, Math.Abs(beat.Next(r.Noise)) * 60), n = r.Noise;
            return (low.Next(n) * 3 + rattle.Next(n) * 0.8) * (0.25 + shake);
        }, 2);
    }

    /// <summary>Drops on metal and glass.</summary>
    public static float[] Rain()
    {
        var r = new Random01(103);
        Filter hiss = Filter.Band(4300, 0.5), tap = Filter.Band(1500, 1.6);
        double drop = 0;
        return Loop(4, 0.6, _ =>
        {
            if (r.Value < 420.0 / Rate) drop += Math.Pow(r.Value, 2) * r.Noise * 5;
            drop *= 0.93;
            return hiss.Next(r.Noise) * 0.7 + tap.Next(drop) * 1.3;
        });
    }

    /// <summary>A crack that rolls away between the clouds.</summary>
    public static float[] ThunderRoll()
    {
        var r = new Random01(107);
        Filter crack = Filter.Low(1300), roll = Filter.Low(130, 0.8), far = Filter.Band(280, 0.6);
        (double At, double Size, double Long)[] peals = { (0, 1, 0.35), (0.35, 0.8, 0.6), (1.1, 0.65, 0.8), (2.0, 0.75, 0.9), (3.3, 0.4, 1.2), (4.6, 0.25, 1.4) };
        return Once(7.5, 0.95, t =>
        {
            double size = 0;
            foreach (var (at, big, last) in peals) if (t >= at) size += big * Math.Min(1, (t - at) * 14) * Math.Exp(-(t - at) / last);
            double n = r.Noise;
            return crack.Next(n) * Math.Exp(-t * 7) * 1.6 + (roll.Next(n) * 3.6 + far.Next(n) * 1.5) * size;
        }, 2.2);
    }

    /// <summary>Metal over ground.</summary>
    public static float[] Scrape()
    {
        var r = new Random01(59);
        Filter a = Filter.Band(1350, 2.2), b = Filter.Band(3100, 2), low = Filter.Low(180), beat = Filter.Low(26);
        return Loop(2, 0.8, _ =>
        {
            double n = r.Noise, grind = Math.Clamp(0.5 + beat.Next(r.Noise) * 14, 0, 1.5);
            return (a.Next(n) + b.Next(n) * 0.7) * grind + low.Next(n) * 2;
        });
    }

    /// <summary>Fans and transformers in the cockpit.</summary>
    public static float[] Hum()
    {
        var r = new Random01(61);
        Filter fan = Filter.Band(780, 0.8);
        return Loop(3, 0.5, i =>
        {
            double t = i / (double)Rate;
            return Sin(120 * t) * 0.35 + Sin(240 * t) * 0.16 + Sin(400 * t) * 0.10 + fan.Next(r.Noise) * 0.9;
        });
    }

    /// <summary>Two cracks close together, one from the nose and one from the tail, and thunder after them.</summary>
    public static float[] Boom()
    {
        var r = new Random01(67);
        Filter round = Filter.Low(1500), roll = Filter.Low(110, 0.9), far = Filter.Band(330, 0.5);
        double Crack(double t) => t is < 0 or > 0.075 ? 0 : Math.Min(1, t / 0.0015) * (1 - t / 0.0375);
        return Once(3.2, 0.95, t => round.Next(Crack(t) + Crack(t - 0.115) * 0.85) * 1.6 + (roll.Next(r.Noise) * 3.4 + far.Next(r.Noise) * 1.6) * Math.Exp(-t * 1.7) * Math.Min(1, t * 25), 2.6);
    }

    /// <summary>Fuel catching fire in the exhaust.</summary>
    public static float[] Ignite()
    {
        var r = new Random01(71);
        Filter low = Filter.Low(300);
        return Once(0.9, 0.8, t => Sin(74 * t - 30 * t * t) * Math.Exp(-t * 6.5) + low.Next(r.Noise) * 2.6 * Math.Exp(-t * 4.5) * Math.Min(1, t * 60));
    }

    public static float[] Explosion()
    {
        var r = new Random01(73);
        Filter low = Filter.Low(1500), deep = Filter.Low(85), crackle = Filter.Band(1700, 0.8);
        int count = 0;
        return Once(4.2, 0.95, t =>
        {
            if (count++ % 32 == 0) low.Set(90 + 2600 * Math.Exp(-t * 5.5), 0.7, 0);
            double n = r.Noise, late = r.Value < 0.0012 * Math.Exp(-t) ? r.Noise * 5 : 0;
            return low.Next(n) * 1.5 * Math.Exp(-t * 1.25) + deep.Next(n) * 5 * Math.Exp(-t * 1.0) + Sin(52 * t - 9 * t * t) * Math.Exp(-t * 4) * 1.2 + crackle.Next(late) * Math.Min(1, t * 5);
        }, 3);
    }

    public static float[] Splash()
    {
        var r = new Random01(79);
        Filter body = Filter.Band(900, 0.5), hiss = Filter.High(2800), deep = Filter.Low(130);
        return Once(3.2, 0.9, t => deep.Next(r.Noise) * 4 * Math.Exp(-t * 5) + body.Next(r.Noise) * 1.5 * Math.Min(1, t * 22) * Math.Exp(-t * 2.1) + hiss.Next(r.Noise) * 0.16 * Math.Min(1, t * 7) * Math.Exp(-t * 1.5), 1.6);
    }

    /// <summary>Something hard against thin metal.</summary>
    public static float[] Hit()
    {
        var r = new Random01(83);
        Filter low = Filter.Low(900);
        return Once(0.8, 0.9, t => low.Next(r.Noise) * 2.2 * Math.Exp(-t * 16) + Sin(171 * t) * 0.6 * Math.Exp(-t * 9) + Sin(413 * t) * 0.35 * Math.Exp(-t * 12) + Sin(739 * t) * 0.22 * Math.Exp(-t * 15) + Sin(1187 * t) * 0.12 * Math.Exp(-t * 20));
    }

    /// <summary>Hydraulics moving the wheels, then the lock.</summary>
    public static float[] Gear()
    {
        var r = new Random01(89);
        Filter oil = Filter.Band(640, 1.6), thud = Filter.Low(240);
        return Once(2.5, 0.75, t =>
        {
            double run = Math.Min(1, t * 6) * MathUtil.Clamp((2.0 - t) * 9, 0, 1), lift = 1 + 0.06 * Math.Min(1, t * 2), clunk = t < 2.03 ? 0 : Math.Exp(-(t - 2.03) * 15);
            double tone = 0;
            for (int k = 1; k <= 6; k++) tone += Sin(97 * lift * k * t + 0.02 * k * Sin(9 * t)) / k;
            return (tone * 0.34 + oil.Next(r.Noise) * 1.5) * run + (thud.Next(r.Noise) * 6 + Sin(88 * t) * 1.2) * clunk;
        });
    }

    public static float[] Tires()
    {
        var r = new Random01(97);
        Filter rub = Filter.Band(1250, 5), low = Filter.Low(170);
        return Once(0.7, 0.8, t => (rub.Next(r.Noise) * 3 + Sin((1010 - 260 * t) * t) * 0.35) * Math.Min(1, t * 80) * Math.Exp(-t * 6.5) + low.Next(r.Noise) * 5 * Math.Exp(-t * 14));
    }

    /// <summary>Four short beeps per second.</summary>
    public static float[] Stall()
    {
        var v = new double[Rate / 2];
        for (int i = 0; i < v.Length; i++)
        {
            double t = i / (double)Rate, at = t % 0.25, on = MathUtil.Clamp(at * 250, 0, 1) * MathUtil.Clamp((0.10 - at) * 250, 0, 1);
            v[i] = (Sin(1450 * t) + Sin(4350 * t) * 0.22) * on;
        }
        return Level(v, 0.6);
    }

    /// <summary>The rising "whoop" that tells every pilot to pull.</summary>
    public static float[] PullUp()
    {
        const double period = 0.45;
        var v = new double[(int)(Rate * period * 2)];
        double phase = 0;
        for (int i = 0; i < v.Length; i++)
        {
            double at = i / (double)Rate % period, f = at / 0.34;
            phase += (430 + 900 * f * f) / Rate;
            v[i] = f >= 1 ? 0 : (Sin(phase) + 0.35 * Sin(phase * 2) + 0.18 * Sin(phase * 3)) * Math.Min(1, at * 120) * MathUtil.Clamp((1 - f) * 12, 0, 1);
        }
        return Level(v, 0.65);
    }

    public static float[] Tick() => Once(0.045, 0.35, t => (Sin(1900 * t) + 0.5 * Sin(3100 * t)) * Math.Exp(-t * 150));
    public static float[] Choose() => Once(0.20, 0.45, t => (t < 0.06 ? Sin(740 * t) * Math.Exp(-t * 25) : Sin(1110 * t) * Math.Exp(-(t - 0.06) * 26)) * Math.Min(1, t * 400));
    /// <summary>A switch in the cockpit.</summary>
    public static float[] Click()
    {
        var r = new Random01(101);
        Filter f = Filter.Band(2400, 1.3);
        return Once(0.09, 0.5, t => f.Next(r.Noise) * (Math.Exp(-t * 260) + (t > 0.035 ? 0.7 * Math.Exp(-(t - 0.035) * 300) : 0)) + Sin(310 * t) * 0.15 * Math.Exp(-t * 90));
    }

    /// <summary>The gun: 25 rounds a second, each a crack and a thump. Loops without a seam.</summary>
    public static float[] Cannon()
    {
        var r = new Random01(103);
        Filter crack = Filter.Band(1500, 0.7), low = Filter.Low(210), tail = Filter.Band(480, 0.6);
        const double each = 1 / 25.0;
        return Loop(0.8, 0.85, i =>
        {
            double at = i / (double)Rate % each;
            return crack.Next(r.Noise) * 1.7 * Math.Exp(-at * 150) + low.Next(r.Noise) * 7 * Math.Exp(-at * 55) + tail.Next(r.Noise) * 0.9 + Sin(96 * at) * 0.7 * Math.Exp(-at * 60);
        }, 1.8);
    }

    /// <summary>Another jet's gun, from outside.</summary>
    public static float[] Shot()
    {
        var r = new Random01(107);
        Filter crack = Filter.Band(1100, 0.8), low = Filter.Low(260);
        return Once(0.35, 0.8, t => crack.Next(r.Noise) * 2 * Math.Exp(-t * 60) + low.Next(r.Noise) * 5 * Math.Exp(-t * 18));
    }

    /// <summary>A missile leaves its rail and rushes away.</summary>
    public static float[] Launch()
    {
        var r = new Random01(109);
        Filter body = Filter.Band(700, 0.5), hiss = Filter.High(2600), deep = Filter.Low(150);
        int count = 0;
        return Once(2.6, 0.9, t =>
        {
            if (count++ % 64 == 0) body.Set(1500 - 1000 * Math.Min(1, t / 1.6), 0.5, 2);
            double go = Math.Min(1, t * 28) * Math.Exp(-t * 1.5);
            return (body.Next(r.Noise) * 1.9 + hiss.Next(r.Noise) * 0.30 + deep.Next(r.Noise) * 4) * go + Sin(120 * t) * 0.8 * Math.Exp(-t * 26);
        }, 2);
    }

    public static float[] FlarePop()
    {
        var r = new Random01(113);
        Filter thump = Filter.Low(420), fizz = Filter.High(3000);
        return Once(1.0, 0.7, t => thump.Next(r.Noise) * 4 * (Math.Exp(-t * 32) + (t > 0.09 ? Math.Exp(-(t - 0.09) * 32) : 0)) + fizz.Next(r.Noise) * 0.28 * Math.Min(1, t * 14) * Math.Exp(-t * 4.5));
    }

    /// <summary>A gate was passed: two clear notes.</summary>
    public static float[] GateTone() => Once(0.75, 0.5, t => Bell(784, t) + (t > 0.085 ? Bell(1175, t - 0.085) * 0.9 : 0));
    public static float[] Miss() => Once(0.55, 0.5, t => (Sin(196 * t) + 0.5 * Sin(392 * t) + 0.35 * Sin(207 * t)) * Math.Min(1, t * 90) * Math.Exp(-t * 5.5));
    public static float[] Count() => Once(0.3, 0.5, t => (Sin(660 * t) + 0.25 * Sin(1320 * t)) * Math.Min(1, t * 200) * Math.Exp(-t * 11));
    public static float[] Go() => Once(1.1, 0.6, t => (Bell(880, t) + Bell(1108.7, t) * 0.8 + Bell(1318.5, t) * 0.8) * 0.7);
    /// <summary>A round found its target.</summary>
    public static float[] Mark() => Once(0.10, 0.45, t => (Sin(2300 * t) + 0.5 * Sin(3450 * t)) * Math.Exp(-t * 55));
    private static double Bell(double hz, double t) => (Sin(hz * t) + 0.3 * Sin(hz * 2.01 * t) * Math.Exp(-t * 6) + 0.12 * Sin(hz * 3.98 * t) * Math.Exp(-t * 12)) * Math.Min(1, t * 300) * Math.Exp(-t * 6);

    /// <summary>The seeker growls while it looks at a target, and sings once it is sure.</summary>
    public static float[] Seeking() => Beeps(0.25, 0.09, 720);
    public static float[] Locked() => Level(Enumerable.Range(0, Rate / 5).Select(i => Sin(1100.0 * i / Rate) + 0.25 * Sin(2200.0 * i / Rate) + 0.2 * Sin(1105.0 * i / Rate)).ToArray(), 0.5);
    /// <summary>A missile is on its way here.</summary>
    public static float[] Inbound() => Beeps(0.10, 0.055, 1750);

    private static float[] Beeps(double every, double on, double hz)
    {
        var v = new double[(int)(Rate * every)];
        for (int i = 0; i < v.Length; i++)
        {
            double t = i / (double)Rate;
            v[i] = (Sin(hz * t) + 0.3 * Sin(hz * 2 * t)) * MathUtil.Clamp(t * 300, 0, 1) * MathUtil.Clamp((on - t) * 300, 0, 1);
        }
        return Level(v, 0.55);
    }

    /// <summary>All sounds by name; true = plays in a loop.</summary>
    public static readonly IReadOnlyDictionary<string, (Func<float[]> Make, bool Loops)> All = new Dictionary<string, (Func<float[]>, bool)>
    {
        ["turbine"] = (Turbine, true), ["roar"] = (Roar, true), ["burner"] = (Burner, true), ["wind"] = (Wind, true), ["buffet"] = (Buffet, true), ["scrape"] = (Scrape, true), ["hum"] = (Hum, true), ["rain"] = (Rain, true), ["thunder"] = (ThunderRoll, false),
        ["stall"] = (Stall, true), ["pullup"] = (PullUp, true),
        ["boom"] = (Boom, false), ["ignite"] = (Ignite, false), ["explosion"] = (Explosion, false), ["splash"] = (Splash, false), ["hit"] = (Hit, false), ["gear"] = (Gear, false), ["tires"] = (Tires, false),
        ["cannon"] = (Cannon, true), ["seeking"] = (Seeking, true), ["locked"] = (Locked, true), ["inbound"] = (Inbound, true),
        ["shot"] = (Shot, false), ["launch"] = (Launch, false), ["flare"] = (FlarePop, false), ["mark"] = (Mark, false), ["gate"] = (GateTone, false), ["miss"] = (Miss, false), ["count"] = (Count, false), ["go"] = (Go, false),
        ["tick"] = (Tick, false), ["choose"] = (Choose, false), ["click"] = (Click, false),
    };
}