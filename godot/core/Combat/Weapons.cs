using System;
using System.Collections.Generic;
using System.Linq;

namespace SkyRacers.Core;

/// <summary>Geometry of a fight (combat/math.ts).</summary>
public static class Aim
{
    public const double Gravity = 9.81;

    /// <summary>
    /// Closest distance between two points that move in a straight line during one step.
    /// Solved as seen from the target, so that nothing fast can jump over it.
    /// </summary>
    public static double Closest(Vec3 p0, Vec3 p1, Vec3 c0, Vec3 c1)
    {
        Vec3 r = new Vec3().SubVectors(p0, c0), d = new Vec3().SubVectors(p1, c1).Sub(r);
        double a = d.LengthSq(), t = a < 1e-12 ? 0 : Math.Clamp(-r.Dot(d) / a, 0, 1);
        return r.AddScaledVector(d, t).Length();
    }

    /// <summary>Angle between a direction and the way from one point to another.</summary>
    public static double Off(Vec3 from, Vec3 direction, Vec3 to)
    {
        Vec3 way = new Vec3().SubVectors(to, from);
        double l = way.Length() * direction.Length();
        return l < 1e-9 ? 0 : Math.Acos(Math.Clamp(way.Dot(direction) / l, -1, 1));
    }

    public static Vec3 Forward(Quat turn) => new Vec3(0, 0, -1).ApplyQuaternion(turn);

    /// <summary>A random direction inside a cone.</summary>
    public static Vec3 Spread(Vec3 direction, double angle, Func<double> random)
    {
        Vec3 side = new Vec3().CrossVectors(direction, Math.Abs(direction.Y) < 0.9 ? new Vec3(0, 1) : new Vec3(1)).Normalize(), up = new Vec3().CrossVectors(side, direction);
        double a = angle * Math.Sqrt(random()), around = random() * Math.PI * 2;
        return direction.Clone().MultiplyScalar(Math.Cos(a)).AddScaledVector(side, Math.Sin(a) * Math.Cos(around)).AddScaledVector(up, Math.Sin(a) * Math.Sin(around)).Normalize();
    }

    /// <summary>
    /// Where to point the gun so that the rounds meet the target; null if it is out of reach.
    /// Rounds inherit the jet's own movement, so only the movement between the two counts.
    /// </summary>
    public static Vec3? Lead(Combatant self, ITarget target)
    {
        Vec3 way = new Vec3().SubVectors(target.Position, self.Position), moving = new Vec3().SubVectors(target.Velocity, self.Velocity);
        double t = way.Length() / GunRules.MuzzleSpeed;
        for (int i = 0; i < 4; i++) t = way.Clone().AddScaledVector(moving, t).Length() / GunRules.MuzzleSpeed;
        if (t * GunRules.MuzzleSpeed > GunRules.Range) return null;
        return target.Position.Clone().AddScaledVector(moving, t).Add(new Vec3(0, 0.5 * Gravity * t * t));
    }
}

/// <summary>The trigger and how hot the gun is.</summary>
public sealed class GunHeat
{
    public double Heat { get; private set; }
    public bool Overheated { get; private set; }
    private double next;

    public void Reset() => (Heat, Overheated, next) = (0, false, 0);

    /// <summary>For each round that left the barrel in this step: how long ago (s).</summary>
    public List<double> Update(double dt, bool trigger)
    {
        var fired = new List<double>();
        if (trigger)
        {
            while (next < dt && !Overheated)
            {
                double at = Math.Max(0, next);
                fired.Add(dt - at);
                next = at + 1 / GunRules.Rate;
                Heat += GunRules.HeatPerShot;
                if (Heat >= 1) (Heat, Overheated) = (1, true);
            }
            next = Math.Max(0, next - dt);
        }
        else next = Math.Max(0, next - dt);
        Heat = Math.Max(0, Heat - GunRules.CoolRate * dt);
        if (Overheated && Heat < GunRules.Recovered) Overheated = false;
        return fired;
    }
}

/// <summary>A round in the air. Those of others are only seen: their shooter decides whether they hit.</summary>
public sealed class Round
{
    public Vec3 Position { get; } = new();
    public Vec3 Previous { get; } = new();
    public Vec3 Velocity { get; } = new();
    public double Travelled { get; private set; }
    public bool Alive { get; set; } = true;
    public bool Mine { get; }

    public Round(Vec3 at, Vec3 velocity, bool mine)
    {
        Position.Copy(at);
        Previous.Copy(at);
        Velocity.Copy(velocity);
        Mine = mine;
    }

    /// <summary>Returns true if it struck the ground; its position is then the point of impact.</summary>
    public bool Step(double dt, Func<double, double, double> ground)
    {
        Previous.Copy(Position);
        Velocity.Y -= Aim.Gravity * dt;
        Position.AddScaledVector(Velocity, dt);
        Travelled += Velocity.Length() * dt;
        double below = Position.Y - ground(Position.X, Position.Z);
        if (below > 0)
        {
            Alive = Travelled < GunRules.Range;
            return false;
        }
        double above = Previous.Y - ground(Previous.X, Previous.Z);
        Position.LerpVectors(Previous, Position, above > 0 ? Math.Clamp(above / (above - below), 0, 1) : 0);
        Alive = false;
        return true;
    }
}

public sealed class Flare : ITarget
{
    public Vec3 Position { get; } = new();
    public Vec3 Velocity { get; } = new();
    public double Age { get; private set; }
    public bool Alive => Age < FlareRules.Life;

    /// <summary>
    /// A salvo, left and right behind the jet. It depends only on the jet's place and speed,
    /// so everyone sees the same flares.
    /// </summary>
    public static List<Flare> Salvo(Vec3 at, Vec3 velocity, int count)
    {
        Vec3 ahead = velocity.LengthSq() < 1e-6 ? new Vec3(0, 0, -1) : velocity.Clone().Normalize(), right = new Vec3().CrossVectors(ahead, new Vec3(0, 1));
        if (right.LengthSq() < 1e-6) right.Set(1, 0, 0);
        right.Normalize();
        var flares = new List<Flare>();
        for (int i = 0; i < count; i++)
        {
            var f = new Flare();
            f.Position.Copy(at).AddScaledVector(ahead, -6).Add(new Vec3(0, -1));
            f.Velocity.Copy(velocity).MultiplyScalar(0.85).AddScaledVector(right, (i % 2 == 0 ? -1 : 1) * (18 + 4 * (i / 2))).Add(new Vec3(0, -12));
            flares.Add(f);
        }
        return flares;
    }

    public void Step(double dt, Func<double, double, double> ground)
    {
        Velocity.MultiplyScalar(1 / (1 + FlareRules.Drag * Velocity.Length() * dt));
        Velocity.Y -= Aim.Gravity * dt;
        Position.AddScaledVector(Velocity, dt);
        double g = ground(Position.X, Position.Z);
        if (Position.Y <= g)
        {
            Position.Y = g;
            Velocity.Set(0, 0, 0);
        }
        Age += dt;
    }
}

public enum MissileEnd { None, Ground, Expired }

/// <summary>A heat-seeking missile: steers so that the direction to its target stops changing.</summary>
public sealed class Missile
{
    public int Id { get; }
    public int Target { get; private set; }
    /// <summary>The flare it was fooled by.</summary>
    public Flare? Decoy { get; private set; }
    public Vec3 Position { get; } = new();
    public Vec3 Previous { get; } = new();
    public Vec3 Velocity { get; } = new();
    public double Age { get; private set; }
    public double Travelled { get; private set; }
    public bool Alive { get; set; } = true;
    public bool Burning => Age < MissileRules.BurnTime;
    public bool Armed => Travelled >= MissileRules.MinRange;
    private Vec3? targetWas;

    public Missile(int id, int target, Vec3 at, Vec3 velocity)
    {
        (Id, Target) = (id, target);
        Position.Copy(at);
        Previous.Copy(at);
        Velocity.Copy(velocity);
    }

    public bool Sees(Vec3 point, double angle) => Aim.Off(Position, Velocity, point) <= angle;

    public void Lose() => (Target, Decoy, targetWas) = (-1, null, null);

    public void Fool(Flare flare) => (Target, Decoy, targetWas) = (-1, flare, null);

    public MissileEnd Step(double dt, ITarget? target, Func<double, double, double> ground)
    {
        Previous.Copy(Position);
        if (target is not null && (!target.Alive || !Sees(target.Position, MissileRules.TrackAngle)))
        {
            Lose();
            target = null;
        }
        var push = new Vec3();
        if (target is not null)
        {
            push = Steer(target, targetWas is null || dt <= 0 ? null : new Vec3().SubVectors(target.Velocity, targetWas).DivideScalar(dt));
            targetWas = target.Velocity.Clone();
        }
        double speed = Velocity.Length();
        if (speed > 1e-6) push.AddScaledVector(Velocity, (Burning ? MissileRules.BoostSpeed / MissileRules.BurnTime : -MissileRules.Drag * speed * speed) / speed);
        push.Y -= Aim.Gravity;
        Velocity.AddScaledVector(push, dt);
        Position.AddScaledVector(Velocity, dt);
        Travelled += Velocity.Length() * dt;
        Age += dt;
        MissileEnd end = Position.Y <= ground(Position.X, Position.Z) ? MissileEnd.Ground : Age >= MissileRules.MaxLife ? MissileEnd.Expired : MissileEnd.None;
        if (end != MissileEnd.None) Alive = false;
        return end;
    }

    private Vec3 Steer(ITarget target, Vec3? turning)
    {
        Vec3 way = new Vec3().SubVectors(target.Position, Position), moving = new Vec3().SubVectors(target.Velocity, Velocity);
        Vec3 swing = new Vec3().CrossVectors(way, moving).DivideScalar(Math.Max(way.LengthSq(), 1)), to = way.Clone().Normalize();
        double closing = Math.Max(-to.Dot(moving), 0.2 * Velocity.Length());
        Vec3 push = new Vec3().CrossVectors(swing, to).MultiplyScalar(MissileRules.NavGain * closing);
        if (turning is not null) push.AddScaledVector(turning, MissileRules.NavGain / 2);
        push.Y += Aim.Gravity;
        // Fins only push sideways, and only so hard.
        Vec3 along = Velocity.Clone().Normalize();
        push.AddScaledVector(along, -push.Dot(along));
        double strength = push.Length(), most = MissileRules.MaxG * Aim.Gravity;
        return strength > most ? push.MultiplyScalar(most / strength) : push;
    }
}

/// <summary>A friend's missile, told about ten times a second and moved on in between.</summary>
public sealed class ForeignMissile
{
    public required int Owner { get; init; }
    public required int Id { get; init; }
    public required int Target { get; init; }
    public Vec3 Position { get; } = new();
    public Vec3 Velocity { get; } = new();
    /// <summary>What is left of the last correction, blended in over a few frames.</summary>
    public Vec3 Correction { get; } = new();
    public double Age { get; set; }
    public double Heard { get; set; }
}

/// <summary>The missiles' eye: a target that stays near the nose for a moment is locked.</summary>
public sealed class Seeker
{
    public int Target { get; private set; } = -1;
    public double Progress { get; private set; }
    public bool Locked => Target >= 0 && Progress >= 1;
    public void Reset() => (Target, Progress) = (-1, 0);

    public static bool InBox(Combatant self, Combatant c)
    {
        if (c.Id == self.Id || !c.Alive) return false;
        Vec3 way = new Vec3().SubVectors(c.Position, self.Position);
        if (way.Length() > MissileRules.LockRange) return false;
        way.ApplyQuaternion(self.Orientation.Clone().Invert());
        double ahead = -way.Z, t = Math.Tan(MissileRules.LockAngle);
        return ahead > 1e-6 && Math.Abs(way.X) <= ahead * t && Math.Abs(way.Y) <= ahead * t;
    }

    public void Update(double dt, Combatant self, IReadOnlyList<Combatant> others, bool active)
    {
        Combatant? target = null;
        if (active && self.Alive) target = others.FirstOrDefault(c => c.Id == Target && InBox(self, c)) ?? others.Where(c => InBox(self, c)).MinBy(c => c.Position.DistanceTo(self.Position));
        if (target is null)
        {
            Reset();
            return;
        }
        if (target.Id != Target) (Target, Progress) = (target.Id, 0);
        Progress = Math.Min(1, Progress + (target.Hot ? MissileRules.HotLock : 1) / MissileRules.LockTime * dt);
    }
}

public enum CombatEventKind { Shot, Impact, Launch, Flares, Hit, Damaged, Explosion, Decoyed, Pickup }

/// <summary>Something to see, to hear or to react to.</summary>
/// <param name="Who">Who did it: for Damaged the attacker, for Hit the pilot who was hit.</param>
public sealed record CombatEvent(CombatEventKind Kind, bool Mine, Vec3 At, int Who = -1, double Damage = 0, DeathCause Cause = DeathCause.Gun, int Index = 0);

public readonly record struct Trigger(bool Gun, bool Missile, bool MissileHeld, bool Flares);

/// <summary>
/// One pilot's weapons and everything in the air around him (combat/WeaponSystem.ts). Update() once per physics step,
/// after the jets have moved; Receive() for what the others say; Outbox for what they have to be told.
/// </summary>
public sealed class WeaponSystem
{
    private readonly Func<double> random;
    private readonly Dictionary<int, Vec3> before = new();
    private readonly Dictionary<int, bool> hot = new();
    private double reload, flareWait, sinceTold;
    private bool waiting;
    private int launched;

    public WeaponSystem(int self, uint seed) => (Self, random) = (self, Rng.Mulberry32(seed));

    public int Self { get; }
    public GunHeat Gun { get; } = new();
    public Seeker Seeker { get; } = new();
    public List<Round> Rounds { get; } = new();
    public List<Missile> Missiles { get; } = new();
    public List<ForeignMissile> Foreign { get; } = new();
    public List<Flare> Flares { get; } = new();
    public Pickup[] Pickups { get; set; } = Array.Empty<Pickup>();
    public int MissilesLeft { get; private set; } = MissileRules.Count;
    public int FlaresLeft { get; private set; } = FlareRules.Count;
    /// <summary>The missile that is after us, if any.</summary>
    public ForeignMissile? Incoming { get; private set; }
    /// <summary>Where the gun and the missiles sit on this jet.</summary>
    public Vec3 Muzzle { get; set; } = new(1.2, 0, -6);
    public Vec3 Rail { get; set; } = new(0, -1.2, -2);
    public List<CombatMessage> Outbox { get; } = new();
    public List<CombatEvent> Events { get; } = new();

    /// <summary>Full again, for a new jet. What is already in the air flies on.</summary>
    public void Refill()
    {
        Gun.Reset();
        Seeker.Reset();
        (MissilesLeft, FlaresLeft, reload, flareWait, waiting) = (MissileRules.Count, FlareRules.Count, 0, 0, false);
    }

    public void Update(double dt, Combatant self, IReadOnlyList<Combatant> others, Trigger trigger, Func<double, double, double> ground)
    {
        foreach (Combatant c in others) hot[c.Id] = c.Hot;
        FireGun(dt, self, trigger.Gun && self.Alive);
        Seeker.Update(dt, self, others, MissilesLeft > 0);
        Launch(dt, self, trigger);
        DropFlares(dt, self, trigger.Flares);
        foreach (Round r in Rounds) StepRound(r, dt, others, ground);
        foreach (Flare f in Flares) f.Step(dt, ground);
        StepMissiles(dt, others, ground);
        StepForeign(dt, self);
        Collect(dt, self);
        Rounds.RemoveAll(r => !r.Alive);
        Flares.RemoveAll(f => !f.Alive);
        Missiles.RemoveAll(m => !m.Alive);
        foreach (Combatant c in others)
        {
            if (!before.TryGetValue(c.Id, out Vec3? was)) before[c.Id] = was = new Vec3();
            was.Copy(c.Position);
        }
    }

    /// <summary>Forgets where a jet was, after it jumped to another place.</summary>
    public void Moved(int id) => before.Remove(id);

    private Vec3 Was(Combatant c, double dt) => before.TryGetValue(c.Id, out Vec3? v) ? v : c.Position.Clone().AddScaledVector(c.Velocity, -dt);

    private static Vec3 Place(Combatant c, Vec3 offset) => offset.Clone().ApplyQuaternion(c.Orientation).Add(c.Position);

    private void FireGun(double dt, Combatant self, bool trigger)
    {
        List<double> ages = Gun.Update(dt, trigger);
        if (ages.Count == 0) return;
        Vec3 muzzle = Place(self, Muzzle), ahead = Aim.Forward(self.Orientation);
        foreach (double age in ages)
        {
            Vec3 v = Aim.Spread(ahead, GunRules.Spread, random).MultiplyScalar(GunRules.MuzzleSpeed).Add(self.Velocity);
            // Set back by one step, which the round makes up for right away.
            Rounds.Add(new Round(muzzle.Clone().AddScaledVector(v, age - dt).AddScaledVector(self.Velocity, -age), v, true));
            Outbox.Add(new CombatMessage(CombatKind.Shot, At: muzzle, Velocity: v));
        }
        Events.Add(new CombatEvent(CombatEventKind.Shot, true, muzzle, self.Id));
    }

    private void StepRound(Round r, double dt, IReadOnlyList<Combatant> others, Func<double, double, double> ground)
    {
        bool struck = r.Step(dt, ground);
        if (r.Mine)
        {
            foreach (Combatant c in others)
            {
                if (!c.Alive || Aim.Closest(r.Previous, r.Position, Was(c, dt), c.Position) > GunRules.HitRadius) continue;
                r.Alive = false;
                Outbox.Add(new CombatMessage(CombatKind.GunHit, c.Id, Damage: GunRules.Damage));
                Events.Add(new CombatEvent(CombatEventKind.Hit, true, c.Position.Clone(), c.Id, GunRules.Damage));
                return;
            }
        }
        if (struck) Events.Add(new CombatEvent(CombatEventKind.Impact, r.Mine, r.Position.Clone()));
    }

    /// <summary>A short press fires at once; held down, the missile waits for its lock.</summary>
    private void Launch(double dt, Combatant self, Trigger trigger)
    {
        reload = Math.Max(0, reload - dt);
        if (!self.Alive || MissilesLeft <= 0)
        {
            waiting = false;
            return;
        }
        if (trigger.Missile && reload <= 0) waiting = true;
        if (!waiting || !Seeker.Locked && Seeker.Target >= 0 && trigger.MissileHeld) return;
        waiting = false;
        int target = Seeker.Locked ? Seeker.Target : -1;
        MissilesLeft--;
        reload = MissileRules.Reload;
        Vec3 at = Place(self, Rail), v = self.Velocity.Clone().AddScaledVector(Aim.Forward(self.Orientation), MissileRules.EjectSpeed);
        var m = new Missile(++launched, target, at, v);
        Missiles.Add(m);
        Outbox.Add(new CombatMessage(CombatKind.Launch, target, m.Id, at, v));
        Events.Add(new CombatEvent(CombatEventKind.Launch, true, at, self.Id));
        Seeker.Reset();
    }

    private void StepMissiles(double dt, IReadOnlyList<Combatant> others, Func<double, double, double> ground)
    {
        bool tell = (sinceTold += dt) >= 0.1;
        if (tell) sinceTold = 0;
        foreach (Missile m in Missiles)
        {
            ITarget? target = m.Decoy ?? (ITarget?)others.FirstOrDefault(c => c.Id == m.Target);
            if (target is null && m.Target >= 0) m.Lose();
            MissileEnd end = m.Step(dt, target, ground);
            int hit = -1;
            bool burst = false;
            if (m.Armed)
            {
                if (m.Decoy is { } flare) burst = Aim.Closest(m.Previous, m.Position, flare.Position.Clone().AddScaledVector(flare.Velocity, -dt), flare.Position) <= MissileRules.FuseRadius;
                else
                {
                    Combatant? near = others.FirstOrDefault(c => c.Alive && (m.Target < 0 || c.Id == m.Target) && Aim.Closest(m.Previous, m.Position, Was(c, dt), c.Position) <= MissileRules.FuseRadius);
                    if (near is not null) (hit, burst) = (near.Id, true);
                }
            }
            if (burst || end != MissileEnd.None)
            {
                m.Alive = false;
                double damage = hit >= 0 ? MissileRules.Damage : 0;
                Outbox.Add(new CombatMessage(CombatKind.End, hit, m.Id, m.Position.Clone(), Damage: damage));
                Events.Add(new CombatEvent(CombatEventKind.Explosion, true, m.Position.Clone()));
                if (hit >= 0) Events.Add(new CombatEvent(CombatEventKind.Hit, true, m.Position.Clone(), hit, damage, DeathCause.Missile));
            }
            else if (tell) Outbox.Add(new CombatMessage(CombatKind.Track, m.Target, m.Id, m.Position.Clone(), m.Velocity.Clone()));
        }
    }

    private void StepForeign(double dt, Combatant self)
    {
        double k = MathUtil.DampFactor(12, dt);
        Incoming = null;
        foreach (ForeignMissile m in Foreign)
        {
            m.Age += dt;
            m.Position.AddScaledVector(m.Velocity, dt).AddScaledVector(m.Correction, k);
            m.Correction.MultiplyScalar(1 - k);
            if (m.Target != Self || !self.Alive || Aim.Off(m.Position, m.Velocity, self.Position) > MissileRules.TrackAngle) continue;
            Vec3 way = new Vec3().SubVectors(self.Position, m.Position);
            if (way.Dot(new Vec3().SubVectors(m.Velocity, self.Velocity)) <= 0) continue;
            if (Incoming is null || way.Length() < Incoming.Position.DistanceTo(self.Position)) Incoming = m;
        }
        // Not heard of for a while: its end got lost.
        Foreign.RemoveAll(m => m.Age - m.Heard > 2);
    }

    private void DropFlares(double dt, Combatant self, bool pressed)
    {
        flareWait = Math.Max(0, flareWait - dt);
        if (!pressed || !self.Alive || FlaresLeft <= 0 || flareWait > 0) return;
        int n = Math.Min(FlareRules.Salvo, FlaresLeft);
        FlaresLeft -= n;
        flareWait = FlareRules.Cooldown;
        Flares.AddRange(Flare.Salvo(self.Position, self.Velocity, n));
        Outbox.Add(new CombatMessage(CombatKind.Flares, Id: n, At: self.Position.Clone(), Velocity: self.Velocity.Clone()));
        Events.Add(new CombatEvent(CombatEventKind.Flares, true, self.Position.Clone(), self.Id));
    }

    private void Collect(double dt, Combatant self)
    {
        for (int i = 0; i < Pickups.Length; i++)
        {
            Pickup p = Pickups[i];
            p.Away = Math.Max(0, p.Away - dt);
            if (p.Away > 0 || !self.Alive || Aim.Closest(self.Position.Clone().AddScaledVector(self.Velocity, -dt), self.Position, p.Position, p.Position) > Pickup.Radius) continue;
            p.Away = Pickup.BackAfter;
            if (p.Kind == PickupKind.Missiles) MissilesLeft = Math.Min(MissileRules.Count, MissilesLeft + 2);
            if (p.Kind == PickupKind.Flares) FlaresLeft = Math.Min(FlareRules.Count, FlaresLeft + 10);
            Outbox.Add(new CombatMessage(CombatKind.Pickup, Id: i));
            Events.Add(new CombatEvent(CombatEventKind.Pickup, true, p.Position.Clone(), self.Id, Index: i));
        }
    }

    /// <summary>What another pilot said.</summary>
    public void Receive(int from, CombatMessage m)
    {
        Vec3 at = m.At ?? new Vec3(), v = m.Velocity ?? new Vec3();
        switch (m.Kind)
        {
            case CombatKind.Shot:
                Rounds.Add(new Round(at, v, false));
                Events.Add(new CombatEvent(CombatEventKind.Shot, false, at, from));
                break;
            case CombatKind.GunHit when m.Target == Self:
                Events.Add(new CombatEvent(CombatEventKind.Damaged, false, at, from, m.Damage));
                break;
            case CombatKind.Launch:
                var missile = new ForeignMissile { Owner = from, Id = m.Id, Target = m.Target };
                missile.Position.Copy(at);
                missile.Velocity.Copy(v);
                Foreign.Add(missile);
                Events.Add(new CombatEvent(CombatEventKind.Launch, false, at, from));
                break;
            case CombatKind.Track when Foreign.FindIndex(x => x.Owner == from && x.Id == m.Id) is >= 0 and int i:
                ForeignMissile f = Foreign[i];
                if (f.Target != m.Target) Foreign[i] = f = Retarget(f, m.Target);
                f.Correction.SubVectors(at, f.Position);
                f.Velocity.Copy(v);
                f.Heard = f.Age;
                break;
            case CombatKind.End:
                Foreign.RemoveAll(x => x.Owner == from && x.Id == m.Id);
                Events.Add(new CombatEvent(CombatEventKind.Explosion, false, at, from));
                if (m.Target == Self) Events.Add(new CombatEvent(CombatEventKind.Damaged, false, at, from, m.Damage, DeathCause.Missile));
                break;
            case CombatKind.Flares:
                List<Flare> salvo = Flare.Salvo(at, v, Math.Clamp(m.Id, 0, FlareRules.Salvo));
                Flares.AddRange(salvo);
                Events.Add(new CombatEvent(CombatEventKind.Flares, false, at, from));
                double chance = FlareRules.DecoyChance * (hot.GetValueOrDefault(from) ? FlareRules.HotFactor : 1);
                foreach (Missile mine in Missiles)
                {
                    if (!mine.Alive || mine.Target != from || random() >= chance) continue;
                    if (salvo.Find(x => mine.Sees(x.Position, MissileRules.SeekerAngle)) is not { } flare) continue;
                    mine.Fool(flare);
                    Events.Add(new CombatEvent(CombatEventKind.Decoyed, true, mine.Position.Clone(), from));
                }
                break;
            case CombatKind.Pickup when m.Id >= 0 && m.Id < Pickups.Length:
                Pickups[m.Id].Away = Pickup.BackAfter;
                Events.Add(new CombatEvent(CombatEventKind.Pickup, false, Pickups[m.Id].Position.Clone(), from, Index: m.Id));
                break;
        }
    }

    private static ForeignMissile Retarget(ForeignMissile f, int target)
    {
        var m = new ForeignMissile { Owner = f.Owner, Id = f.Id, Target = target, Age = f.Age, Heard = f.Heard };
        m.Position.Copy(f.Position);
        m.Velocity.Copy(f.Velocity);
        return m;
    }
}
