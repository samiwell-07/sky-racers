using System;

namespace SkyRacers.Core;

/// <summary>Mutable double-precision quaternion with Three.js's methods and formulas (see <see cref="Vec3"/>).</summary>
public sealed class Quat
{
    public double X, Y, Z, W;

    public Quat(double x = 0, double y = 0, double z = 0, double w = 1) { X = x; Y = y; Z = z; W = w; }

    public Quat Set(double x, double y, double z, double w) { X = x; Y = y; Z = z; W = w; return this; }
    public Quat Copy(Quat q) { X = q.X; Y = q.Y; Z = q.Z; W = q.W; return this; }
    public Quat Clone() => new(X, Y, Z, W);
    public Quat Identity() => Set(0, 0, 0, 1);

    public double Dot(Quat q) => X * q.X + Y * q.Y + Z * q.Z + W * q.W;
    public double Length() => Math.Sqrt(X * X + Y * Y + Z * Z + W * W);
    public double AngleTo(Quat q) => 2 * Math.Acos(Math.Abs(Math.Clamp(Dot(q), -1, 1)));

    public Quat Normalize()
    {
        double l = Length();
        if (l == 0) return Identity();
        l = 1 / l;
        X *= l; Y *= l; Z *= l; W *= l;
        return this;
    }

    /// <summary>Conjugate: the inverse of a unit quaternion.</summary>
    public Quat Invert() { X = -X; Y = -Y; Z = -Z; return this; }

    public Quat Multiply(Quat q) => MultiplyQuaternions(this, q);
    public Quat Premultiply(Quat q) => MultiplyQuaternions(q, this);

    public Quat MultiplyQuaternions(Quat a, Quat b)
    {
        double ax = a.X, ay = a.Y, az = a.Z, aw = a.W, bx = b.X, by = b.Y, bz = b.Z, bw = b.W;
        X = ax * bw + aw * bx + ay * bz - az * by;
        Y = ay * bw + aw * by + az * bx - ax * bz;
        Z = az * bw + aw * bz + ax * by - ay * bx;
        W = aw * bw - ax * bx - ay * by - az * bz;
        return this;
    }

    public Quat SetFromAxisAngle(Vec3 axis, double angle)
    {
        double s = Math.Sin(angle / 2);
        return Set(axis.X * s, axis.Y * s, axis.Z * s, Math.Cos(angle / 2));
    }

    public Quat SetFromUnitVectors(Vec3 from, Vec3 to)
    {
        double r = from.Dot(to) + 1;
        if (r < 1e-8)
        {
            if (Math.Abs(from.X) > Math.Abs(from.Z)) Set(-from.Y, from.X, 0, 0);
            else Set(0, -from.Z, from.Y, 0);
        }
        else
        {
            Set(from.Y * to.Z - from.Z * to.Y, from.Z * to.X - from.X * to.Z, from.X * to.Y - from.Y * to.X, r);
        }
        return Normalize();
    }

    /// <summary>Euler order YXZ: heading (y), then pitch (x), then bank (z).</summary>
    public Quat SetFromEulerYXZ(double x, double y, double z)
    {
        double c1 = Math.Cos(x / 2), c2 = Math.Cos(y / 2), c3 = Math.Cos(z / 2);
        double s1 = Math.Sin(x / 2), s2 = Math.Sin(y / 2), s3 = Math.Sin(z / 2);
        return Set(s1 * c2 * c3 + c1 * s2 * s3, c1 * s2 * c3 - s1 * c2 * s3, c1 * c2 * s3 - s1 * s2 * c3, c1 * c2 * c3 + s1 * s2 * s3);
    }

    /// <summary>Inverse of <see cref="SetFromEulerYXZ"/>.</summary>
    public (double X, double Y, double Z) ToEulerYXZ()
    {
        double m11 = 1 - 2 * (Y * Y + Z * Z), m13 = 2 * (X * Z + W * Y);
        double m21 = 2 * (X * Y + W * Z), m22 = 1 - 2 * (X * X + Z * Z), m23 = 2 * (Y * Z - W * X);
        double m31 = 2 * (X * Z - W * Y), m33 = 1 - 2 * (X * X + Y * Y);
        double x = Math.Asin(-Math.Clamp(m23, -1, 1));
        return Math.Abs(m23) < 0.9999999
            ? (x, Math.Atan2(m13, m33), Math.Atan2(m21, m22))
            : (x, Math.Atan2(-m31, m11), 0);
    }

    public Quat Slerp(Quat q, double t)
    {
        double x = q.X, y = q.Y, z = q.Z, w = q.W, dot = Dot(q);
        if (dot < 0) { x = -x; y = -y; z = -z; w = -w; dot = -dot; }
        double s = 1 - t;
        bool near = dot >= 0.9995;
        if (!near)
        {
            double theta = Math.Acos(dot), sin = Math.Sin(theta);
            s = Math.Sin(s * theta) / sin;
            t = Math.Sin(t * theta) / sin;
        }
        Set(X * s + x * t, Y * s + y * t, Z * s + z * t, W * s + w * t);
        return near ? Normalize() : this;
    }

    public Quat SlerpQuaternions(Quat a, Quat b, double t) => Copy(a).Slerp(b, t);
}