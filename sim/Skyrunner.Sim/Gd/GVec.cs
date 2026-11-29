using System;

namespace Skyrunner.Sim
{
    // Godot's Vector2 and Vector3 as the sim uses them (docs/UNITY_PORT.md section 5). Components are float32 (real_t
    // in the standard engine build): a double is rounded to float on the way in, and every operation runs in float32,
    // in the engine's own order of operations, so the results are bit for bit Godot's (tests/fixtures/gd_semantics.json).
    // Reading a component gives the float; GDScript widens it to a double, and C#'s float-to-double conversion is the same
    // exact widening. A scalar multiplier or divisor is rounded to float first, as the engine's operator does.
    //
    // Only exact IEEE arithmetic and sqrt are here. angle(), rotated() and the like call the platform's sinf, cosf and
    // atan2f and are left out until something in the sim needs them.

    /// <summary>Godot's <c>Vector2</c>: two float32 components.</summary>
    public readonly struct GVec2 : IEquatable<GVec2>
    {
        public readonly float X;
        public readonly float Y;

        public GVec2(float x, float y)
        {
            X = x;
            Y = y;
        }

        /// <summary><c>Vector2(x, y)</c> from GDScript floats: each double rounded to the nearest float.</summary>
        public GVec2(double x, double y)
        {
            X = (float)x;
            Y = (float)y;
        }

        public static readonly GVec2 Zero = new GVec2(0f, 0f);

        public static GVec2 operator +(GVec2 a, GVec2 b) => new GVec2(a.X + b.X, a.Y + b.Y);
        public static GVec2 operator -(GVec2 a, GVec2 b) => new GVec2(a.X - b.X, a.Y - b.Y);
        public static GVec2 operator -(GVec2 a) => new GVec2(-a.X, -a.Y);
        public static GVec2 operator *(GVec2 a, GVec2 b) => new GVec2(a.X * b.X, a.Y * b.Y);
        public static GVec2 operator /(GVec2 a, GVec2 b) => new GVec2(a.X / b.X, a.Y / b.Y);

        public static GVec2 operator *(GVec2 a, double s)
        {
            float f = (float)s;
            return new GVec2(a.X * f, a.Y * f);
        }

        public static GVec2 operator *(double s, GVec2 a) => a * s;

        public static GVec2 operator /(GVec2 a, double s)
        {
            float f = (float)s;
            return new GVec2(a.X / f, a.Y / f);
        }

        public static bool operator ==(GVec2 a, GVec2 b) => a.X == b.X && a.Y == b.Y;
        public static bool operator !=(GVec2 a, GVec2 b) => !(a == b);

        public float LengthSquared() => X * X + Y * Y;

        public float Length() => (float)Math.Sqrt(X * X + Y * Y);

        public float DistanceTo(GVec2 b) => (float)Math.Sqrt((X - b.X) * (X - b.X) + (Y - b.Y) * (Y - b.Y));

        public float DistanceSquaredTo(GVec2 b) => (X - b.X) * (X - b.X) + (Y - b.Y) * (Y - b.Y);

        public float Dot(GVec2 b) => X * b.X + Y * b.Y;

        public float Cross(GVec2 b) => X * b.Y - Y * b.X;

        /// <summary><c>normalized()</c>: unchanged when zero.</summary>
        public GVec2 Normalized()
        {
            float l = X * X + Y * Y;
            if (l == 0)
                return this;
            l = (float)Math.Sqrt(l);
            return new GVec2(X / l, Y / l);
        }

        public GVec2 Abs() => new GVec2(Math.Abs(X), Math.Abs(Y));

        /// <summary><c>min(with)</c>, per component as the engine's MIN(a, b): a &lt; b ? a : b.</summary>
        public GVec2 Min(GVec2 with) => new GVec2(X < with.X ? X : with.X, Y < with.Y ? Y : with.Y);

        /// <summary><c>max(with)</c>, per component as the engine's MAX(a, b): a &gt; b ? a : b.</summary>
        public GVec2 Max(GVec2 with) => new GVec2(X > with.X ? X : with.X, Y > with.Y ? Y : with.Y);

        /// <summary><c>orthogonal()</c>: rotated 90 degrees counter-clockwise, (y, -x).</summary>
        public GVec2 Orthogonal() => new GVec2(Y, -X);

        /// <summary><c>lerp(to, weight)</c>, per component from + (to - from) * weight, in float32.</summary>
        public GVec2 Lerp(GVec2 to, double weight)
        {
            float w = (float)weight;
            return new GVec2(X + (to.X - X) * w, Y + (to.Y - Y) * w);
        }

        /// <summary><c>move_toward(to, delta)</c>: to itself once within delta (or within CMP_EPSILON).</summary>
        public GVec2 MoveToward(GVec2 to, double delta)
        {
            float d = (float)delta;
            GVec2 vd = to - this;
            float len = vd.Length();
            return len <= d || len < (float)Gd.CmpEpsilon ? to : this + vd / len * d;
        }

        /// <summary><c>limit_length(length)</c>.</summary>
        public GVec2 LimitLength(double length)
        {
            float pLen = (float)length;
            float l = Length();
            GVec2 v = this;
            if (l > 0 && pLen < l)
            {
                v /= l;
                v *= pLen;
            }
            return v;
        }

        /// <summary><c>clamp(min, max)</c>, per component with clampf's order of tests.</summary>
        public GVec2 Clamp(GVec2 min, GVec2 max) =>
            new GVec2(X < min.X ? min.X : (X > max.X ? max.X : X), Y < min.Y ? min.Y : (Y > max.Y ? max.Y : Y));

        public bool Equals(GVec2 other) => this == other;

        public override bool Equals(object? obj) => obj is GVec2 v && this == v;

        public override int GetHashCode() => BitConverter.SingleToInt32Bits(X) * 31 + BitConverter.SingleToInt32Bits(Y);
    }

    /// <summary>
    /// Godot's <c>Vector2i</c>: two 32-bit ints. A GDScript int (64-bit) is cut to its low 32 bits on the way in, as the
    /// engine does (2147483648 becomes -2147483648). The sim keys its grids by it.
    /// </summary>
    public readonly struct GVec2i : IEquatable<GVec2i>
    {
        public readonly int X;
        public readonly int Y;

        public GVec2i(int x, int y)
        {
            X = x;
            Y = y;
        }

        /// <summary><c>Vector2i(x, y)</c> from GDScript ints: each truncated to 32 bits.</summary>
        public GVec2i(long x, long y)
        {
            X = unchecked((int)x);
            Y = unchecked((int)y);
        }

        public static bool operator ==(GVec2i a, GVec2i b) => a.X == b.X && a.Y == b.Y;
        public static bool operator !=(GVec2i a, GVec2i b) => !(a == b);

        public bool Equals(GVec2i other) => this == other;

        public override bool Equals(object? obj) => obj is GVec2i v && this == v;

        public override int GetHashCode() => unchecked(X * 31 + Y);
    }

    /// <summary>Godot's <c>Vector3</c>: three float32 components.</summary>
    public readonly struct GVec3 : IEquatable<GVec3>
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Z;

        public GVec3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        /// <summary><c>Vector3(x, y, z)</c> from GDScript floats: each double rounded to the nearest float.</summary>
        public GVec3(double x, double y, double z)
        {
            X = (float)x;
            Y = (float)y;
            Z = (float)z;
        }

        public static readonly GVec3 Zero = new GVec3(0f, 0f, 0f);

        public static GVec3 operator +(GVec3 a, GVec3 b) => new GVec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static GVec3 operator -(GVec3 a, GVec3 b) => new GVec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static GVec3 operator -(GVec3 a) => new GVec3(-a.X, -a.Y, -a.Z);
        public static GVec3 operator *(GVec3 a, GVec3 b) => new GVec3(a.X * b.X, a.Y * b.Y, a.Z * b.Z);

        public static GVec3 operator *(GVec3 a, double s)
        {
            float f = (float)s;
            return new GVec3(a.X * f, a.Y * f, a.Z * f);
        }

        public static GVec3 operator *(double s, GVec3 a) => a * s;

        public static GVec3 operator /(GVec3 a, double s)
        {
            float f = (float)s;
            return new GVec3(a.X / f, a.Y / f, a.Z / f);
        }

        public static bool operator ==(GVec3 a, GVec3 b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z;
        public static bool operator !=(GVec3 a, GVec3 b) => !(a == b);

        public float LengthSquared() => X * X + Y * Y + Z * Z;

        public float Length() => (float)Math.Sqrt(X * X + Y * Y + Z * Z);

        /// <summary><c>distance_to(b)</c> = (b - this).length().</summary>
        public float DistanceTo(GVec3 b) => (b - this).Length();

        public float Dot(GVec3 b) => X * b.X + Y * b.Y + Z * b.Z;

        public GVec3 Cross(GVec3 b) => new GVec3(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);

        /// <summary><c>normalized()</c>: the zero vector stays zero.</summary>
        public GVec3 Normalized()
        {
            float lengthsq = LengthSquared();
            if (lengthsq == 0)
                return Zero;
            float length = (float)Math.Sqrt(lengthsq);
            return new GVec3(X / length, Y / length, Z / length);
        }

        /// <summary><c>lerp(to, weight)</c>, per component from + (to - from) * weight, in float32.</summary>
        public GVec3 Lerp(GVec3 to, double weight)
        {
            float w = (float)weight;
            return new GVec3(X + (to.X - X) * w, Y + (to.Y - Y) * w, Z + (to.Z - Z) * w);
        }

        public bool Equals(GVec3 other) => this == other;

        public override bool Equals(object? obj) => obj is GVec3 v && this == v;

        public override int GetHashCode() =>
            (BitConverter.SingleToInt32Bits(X) * 31 + BitConverter.SingleToInt32Bits(Y)) * 31 + BitConverter.SingleToInt32Bits(Z);
    }
}
