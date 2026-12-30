using System;

namespace SkyRacers.Core;

/// <summary>
/// Mutable double-precision vector with the same methods as Three.js's Vector3, so ported code reads
/// line for line like the original. It is a class on purpose: assigning it shares it, Copy() copies it.
/// </summary>
public sealed class Vec3
{
    public double X, Y, Z;

    public Vec3(double x = 0, double y = 0, double z = 0) { X = x; Y = y; Z = z; }

    public Vec3 Set(double x, double y, double z) { X = x; Y = y; Z = z; return this; }
    public Vec3 SetY(double y) { Y = y; return this; }
    public Vec3 SetScalar(double s) { X = Y = Z = s; return this; }
    public Vec3 Copy(Vec3 v) { X = v.X; Y = v.Y; Z = v.Z; return this; }
    public Vec3 Clone() => new(X, Y, Z);

    public Vec3 Add(Vec3 v) { X += v.X; Y += v.Y; Z += v.Z; return this; }
    public Vec3 AddVectors(Vec3 a, Vec3 b) { X = a.X + b.X; Y = a.Y + b.Y; Z = a.Z + b.Z; return this; }
    public Vec3 AddScaledVector(Vec3 v, double s) { X += v.X * s; Y += v.Y * s; Z += v.Z * s; return this; }
    public Vec3 Sub(Vec3 v) { X -= v.X; Y -= v.Y; Z -= v.Z; return this; }
    public Vec3 SubVectors(Vec3 a, Vec3 b) { X = a.X - b.X; Y = a.Y - b.Y; Z = a.Z - b.Z; return this; }
    public Vec3 MultiplyScalar(double s) { X *= s; Y *= s; Z *= s; return this; }
    public Vec3 DivideScalar(double s) => MultiplyScalar(1 / s);
    public Vec3 Negate() { X = -X; Y = -Y; Z = -Z; return this; }

    public double Dot(Vec3 v) => X * v.X + Y * v.Y + Z * v.Z;
    public double LengthSq() => X * X + Y * Y + Z * Z;
    public double Length() => Math.Sqrt(X * X + Y * Y + Z * Z);

    public Vec3 Normalize()
    {
        double l = Length();
        return DivideScalar(l == 0 ? 1 : l);
    }

    public Vec3 SetLength(double l) => Normalize().MultiplyScalar(l);
    public Vec3 Cross(Vec3 v) => CrossVectors(this, v);

    public Vec3 CrossVectors(Vec3 a, Vec3 b)
    {
        double ax = a.X, ay = a.Y, az = a.Z, bx = b.X, by = b.Y, bz = b.Z;
        X = ay * bz - az * by;
        Y = az * bx - ax * bz;
        Z = ax * by - ay * bx;
        return this;
    }

    public double DistanceToSquared(Vec3 v)
    {
        double dx = X - v.X, dy = Y - v.Y, dz = Z - v.Z;
        return dx * dx + dy * dy + dz * dz;
    }

    public double DistanceTo(Vec3 v) => Math.Sqrt(DistanceToSquared(v));

    public Vec3 Lerp(Vec3 v, double t) { X += (v.X - X) * t; Y += (v.Y - Y) * t; Z += (v.Z - Z) * t; return this; }

    public Vec3 LerpVectors(Vec3 a, Vec3 b, double t)
    {
        X = a.X + (b.X - a.X) * t;
        Y = a.Y + (b.Y - a.Y) * t;
        Z = a.Z + (b.Z - a.Z) * t;
        return this;
    }

    /// <summary>Rotates by a unit quaternion.</summary>
    public Vec3 ApplyQuaternion(Quat q)
    {
        double vx = X, vy = Y, vz = Z;
        double tx = 2 * (q.Y * vz - q.Z * vy);
        double ty = 2 * (q.Z * vx - q.X * vz);
        double tz = 2 * (q.X * vy - q.Y * vx);
        X = vx + q.W * tx + q.Y * tz - q.Z * ty;
        Y = vy + q.W * ty + q.Z * tx - q.X * tz;
        Z = vz + q.W * tz + q.X * ty - q.Y * tx;
        return this;
    }

    public override string ToString() => $"({X:0.###}, {Y:0.###}, {Z:0.###})";
}