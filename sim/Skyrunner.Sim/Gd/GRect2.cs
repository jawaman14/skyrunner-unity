using System;

namespace Skyrunner.Sim
{
    /// <summary>
    /// Godot's <c>Rect2</c>: a float32 position and size (real_t, like <see cref="GVec2"/>), with the engine's own
    /// formulas, comparisons and order of operations (core/math/rect2.h), so the results are bit for bit Godot's
    /// (tests/fixtures/gd_semantics.json, "rect2_*"). The sim builds road segment bounds, district outlines and corridor
    /// tests from it. A debug build of the engine prints an error for a negative size in has_point, intersects,
    /// encloses, merge, intersection and expand; the port computes the same arithmetic without the message.
    /// </summary>
    public readonly struct GRect2 : IEquatable<GRect2>
    {
        public readonly GVec2 Position;
        public readonly GVec2 Size;

        public GRect2(GVec2 position, GVec2 size)
        {
            Position = position;
            Size = size;
        }

        /// <summary><c>Rect2(x, y, width, height)</c> from GDScript floats: each double rounded to the nearest float.</summary>
        public GRect2(double x, double y, double width, double height)
        {
            Position = new GVec2(x, y);
            Size = new GVec2(width, height);
        }

        /// <summary><c>end</c>: position + size.</summary>
        public GVec2 End => Position + Size;

        /// <summary><c>get_center()</c>: position + size * 0.5.</summary>
        public GVec2 GetCenter() => Position + Size * 0.5;

        /// <summary><c>get_area()</c>: width * height.</summary>
        public float GetArea() => Size.X * Size.Y;

        /// <summary><c>has_area()</c>: both sides strictly positive.</summary>
        public bool HasArea() => Size.X > 0 && Size.Y > 0;

        /// <summary><c>abs()</c>: the same rect with a non-negative size.</summary>
        public GRect2 Abs() =>
            new GRect2(new GVec2(Position.X + (Size.X < 0 ? Size.X : 0f), Position.Y + (Size.Y < 0 ? Size.Y : 0f)), Size.Abs());

        /// <summary><c>grow(amount)</c>: every side moved out by the amount (in by a negative one).</summary>
        public GRect2 Grow(double amount)
        {
            float a = (float)amount;
            return new GRect2(new GVec2(Position.X - a, Position.Y - a), new GVec2(Size.X + a * 2, Size.Y + a * 2));
        }

        /// <summary><c>has_point(point)</c>: the left and top edges are inside, the right and bottom ones are not.</summary>
        public bool HasPoint(GVec2 p)
        {
            if (p.X < Position.X)
                return false;
            if (p.Y < Position.Y)
                return false;
            if (p.X >= Position.X + Size.X)
                return false;
            if (p.Y >= Position.Y + Size.Y)
                return false;
            return true;
        }

        /// <summary><c>intersects(rect, include_borders)</c>: touching edges count only with include_borders.</summary>
        public bool Intersects(GRect2 r, bool includeBorders = false)
        {
            if (includeBorders)
            {
                if (Position.X > r.Position.X + r.Size.X)
                    return false;
                if (Position.X + Size.X < r.Position.X)
                    return false;
                if (Position.Y > r.Position.Y + r.Size.Y)
                    return false;
                if (Position.Y + Size.Y < r.Position.Y)
                    return false;
            }
            else
            {
                if (Position.X >= r.Position.X + r.Size.X)
                    return false;
                if (Position.X + Size.X <= r.Position.X)
                    return false;
                if (Position.Y >= r.Position.Y + r.Size.Y)
                    return false;
                if (Position.Y + Size.Y <= r.Position.Y)
                    return false;
            }
            return true;
        }

        /// <summary><c>encloses(rect)</c>: rect lies wholly inside, edges included.</summary>
        public bool Encloses(GRect2 r) =>
            r.Position.X >= Position.X && r.Position.Y >= Position.Y
            && r.Position.X + r.Size.X <= Position.X + Size.X && r.Position.Y + r.Size.Y <= Position.Y + Size.Y;

        /// <summary><c>merge(rect)</c>: the smallest rect holding both.</summary>
        public GRect2 Merge(GRect2 r)
        {
            float px = r.Position.X < Position.X ? r.Position.X : Position.X;
            float py = r.Position.Y < Position.Y ? r.Position.Y : Position.Y;
            float ex = Max(r.Position.X + r.Size.X, Position.X + Size.X);
            float ey = Max(r.Position.Y + r.Size.Y, Position.Y + Size.Y);
            return new GRect2(new GVec2(px, py), new GVec2(ex - px, ey - py));
        }

        /// <summary><c>intersection(rect)</c>: the overlap, or an empty rect at the origin when there is none.</summary>
        public GRect2 Intersection(GRect2 r)
        {
            if (!Intersects(r))
                return default;
            GVec2 position = r.Position.Max(Position);
            GVec2 rEnd = r.Position + r.Size;
            GVec2 end = Position + Size;
            return new GRect2(position, rEnd.Min(end) - position);
        }

        /// <summary><c>expand(to)</c>: grown just enough to hold the point.</summary>
        public GRect2 Expand(GVec2 to)
        {
            float bx = Position.X;
            float by = Position.Y;
            float ex = Position.X + Size.X;
            float ey = Position.Y + Size.Y;
            if (to.X < bx)
                bx = to.X;
            if (to.Y < by)
                by = to.Y;
            if (to.X > ex)
                ex = to.X;
            if (to.Y > ey)
                ey = to.Y;
            return new GRect2(new GVec2(bx, by), new GVec2(ex - bx, ey - by));
        }

        private static float Max(float a, float b) => a > b ? a : b;

        public static bool operator ==(GRect2 a, GRect2 b) => a.Position == b.Position && a.Size == b.Size;
        public static bool operator !=(GRect2 a, GRect2 b) => !(a == b);

        public bool Equals(GRect2 other) => this == other;

        public override bool Equals(object? obj) => obj is GRect2 r && this == r;

        public override int GetHashCode() =>
            ((BitConverter.SingleToInt32Bits(Position.X) * 31 + BitConverter.SingleToInt32Bits(Position.Y)) * 31
                + BitConverter.SingleToInt32Bits(Size.X)) * 31 + BitConverter.SingleToInt32Bits(Size.Y);
    }
}
