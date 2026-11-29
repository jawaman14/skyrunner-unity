using System;

namespace Skyrunner.Sim
{
    /// <summary>
    /// Godot's <c>RandomNumberGenerator</c> (RandomPCG over PCG32), which draws the map layout's parcels: each parcel
    /// seeds one with <c>String.hash()</c> of its id (costa_brava_plan.gd). Bit for bit with the engine
    /// (tests/fixtures/gd_semantics.json, "rng_seq"). randf() is float32, and randf_range works in float32 too.
    /// Its own stream, like every other: never shared with PyRandom or NpRandom.
    /// </summary>
    public sealed class GdRng
    {
        private const ulong DefaultSeed = 12047754176567800795UL;
        private const ulong DefaultInc = 1442695040888963407UL; // PCG_DEFAULT_INC_64
        private const ulong Multiplier = 6364136223846793005UL;

        private ulong _state;
        private ulong _inc;

        /// <summary>
        /// A generator at the engine's default seed. (RandomNumberGenerator.new() in GDScript is randomised; the sim
        /// always sets a seed, so the port starts from the fixed default instead of a clock.)
        /// </summary>
        public GdRng()
        {
            SetSeed(DefaultSeed);
        }

        public GdRng(ulong seed)
        {
            SetSeed(seed);
        }

        /// <summary><c>rng.seed = s</c>: GDScript's int is taken as its unsigned 64-bit pattern, so -1 is 2^64 - 1.</summary>
        public void Seed(long seed)
        {
            SetSeed(unchecked((ulong)seed));
        }

        private void SetSeed(ulong seed)
        {
            // pcg32_srandom_r(seed, inc)
            _state = 0;
            _inc = (DefaultInc << 1) | 1UL;
            Next();
            _state = unchecked(_state + seed);
            Next();
        }

        private uint Next()
        {
            ulong old = _state;
            _state = unchecked(old * Multiplier + _inc);
            uint xorshifted = (uint)(((old >> 18) ^ old) >> 27);
            int rot = (int)(old >> 59);
            return (xorshifted >> rot) | (xorshifted << ((-rot) & 31));
        }

        private uint Bounded(uint bound)
        {
            uint threshold = unchecked((uint)-bound) % bound;
            while (true)
            {
                uint r = Next();
                if (r >= threshold)
                    return r % bound;
            }
        }

        /// <summary><c>randi()</c>: the next raw 32 bits, as a non-negative int.</summary>
        public long Randi()
        {
            return Next();
        }

        private static int LeadingZeros(uint v)
        {
            if (v == 0)
                return 32;
            int n = 0;
            while ((v & 0x80000000u) == 0)
            {
                n++;
                v <<= 1;
            }
            return n;
        }

        /// <summary>
        /// <c>randf()</c>: a float32 in [0, 1], built from a 32-bit fraction with its top and bottom bits set and an
        /// exponent from the leading zeros of another draw (ldexpf; exact, since 2^-k stays a normal float here).
        /// </summary>
        public double Randf()
        {
            return RandfSingle();
        }

        private float RandfSingle()
        {
            uint protoExpOffset = Next();
            if (protoExpOffset == 0)
                return 0f;
            float significand = Next() | 0x80000001u;
            int k = 32 + LeadingZeros(protoExpOffset); // at most 63
            return significand * BitConverter.Int32BitsToSingle((127 - k) << 23);
        }

        /// <summary><c>randf_range(from, to)</c>: randf() * (to - from) + from, all in float32.</summary>
        public double RandfRange(double from, double to)
        {
            float f = (float)from;
            float t = (float)to;
            return RandfSingle() * (t - f) + f;
        }

        /// <summary>
        /// <c>randi_range(from, to)</c>, both ends included and either order. The engine takes 32-bit ints, so larger
        /// GDScript ints are truncated to 32 bits on the way in, as they are there.
        /// </summary>
        public long RandiRange(long from, long to)
        {
            int pFrom = unchecked((int)from);
            int pTo = unchecked((int)to);
            if (pFrom == pTo)
                return pFrom;
            long min = Math.Min(pFrom, pTo);
            long max = Math.Max(pFrom, pTo);
            uint diff = unchecked((uint)(max - min));
            if (diff == uint.MaxValue)
                return unchecked((int)(Next() + min));
            return unchecked((int)(Bounded(diff + 1u) + min));
        }
    }
}
