using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Skyrunner.Sim.Util;

namespace Skyrunner.Sim.Tests
{
    /// <summary>
    /// PyRandom and NpRandom against the reference values printed by CPython 3.11 <c>random</c> and numpy's
    /// default_rng: the same numbers as tests/test_rng.gd, compared exactly here (C# parses the literals exactly,
    /// GDScript doesn't). If these hold, every seeded draw the game makes can be replayed in C#.
    /// </summary>
    public class RandomTests
    {
        private static PyRandom Py(long seed) => new PyRandom(seed);

        private static double[] Take(int n, System.Func<double> f) => Enumerable.Range(0, n).Select(_ => f()).ToArray();

        [Test]
        public void Python_random_floats()
        {
            var r = Py(7);
            Assert.That(Take(5, r.Random), Is.EqualTo(new[] { 0.32383276483316237, 0.15084917392450192, 0.6509344730398537, 0.07243628666754276, 0.5358820043066892 }));
            r = Py(123456789012);
            Assert.That(Take(3, r.Random), Is.EqualTo(new[] { 0.37701448538609916, 0.02069602357922562, 0.14040538980009454 }), "64-bit seed");
            r = Py(0);
            Assert.That(Take(2, r.Random), Is.EqualTo(new[] { 0.8444218515250481, 0.7579544029403025 }), "seed 0");
            r = Py(-5);
            Assert.That(Take(2, r.Random), Is.EqualTo(new[] { 0.6229016948897019, 0.7417869892607294 }), "a negative seed uses abs");
            Assert.That(Take(3, new PyRandom().Random), Is.EqualTo(Take(3, Py(0).Random)), "the default seed is 0");
        }

        [Test]
        public void Python_integer_and_sequence_methods()
        {
            var r = Py(42);
            var got = new List<long>();
            for (int i = 0; i < 10; i++)
                got.Add(r.RandInt(1, 6));
            for (int i = 0; i < 3; i++)
                got.Add(r.RandInt(0, 1000000));
            Assert.That(got, Is.EqualTo(new long[] { 6, 1, 1, 6, 3, 2, 2, 2, 6, 1, 709570, 776646, 935518 }), "randint");

            r = Py(42);
            Assert.That(Take(3, () => r.Uniform(-1200, 1200)), Is.EqualTo(new[] { 334.62431629892103, -1139.9741874655992, -539.9296359141138 }), "uniform");

            r = Py(9);
            Assert.That(Take(3, () => r.Gauss(0, 1)), Is.EqualTo(new[] { -0.9407568840284877, 0.22268633975498442, 1.2934773612320982 }), "gauss");

            r = Py(9);
            var letters = new[] { "a", "b", "c", "d", "e" };
            Assert.That(Enumerable.Range(0, 8).Select(_ => r.Choice(letters)), Is.EqualTo(new[] { "d", "e", "c", "c", "b", "b", "a", "c" }), "choice");

            r = Py(3);
            Assert.That(r.Shuffle(Enumerable.Range(0, 10).ToList()), Is.EqualTo(new[] { 1, 5, 6, 0, 9, 4, 7, 2, 8, 3 }), "shuffle");

            r = Py(3);
            Assert.That(r.ChoicesIndex(new double[] { 1, 2, 3, 4 }, 8), Is.EqualTo(new[] { 1, 2, 2, 3, 3, 0, 0, 3 }), "weighted choices");

            r = Py(3);
            Assert.That(r.ChoicesUniformIndex(5, 6), Is.EqualTo(new[] { 1, 2, 1, 3, 3, 0 }), "unweighted choices");

            r = Py(11);
            Assert.That(new[] { r.GetRandBits(40), r.GetRandBits(40), r.GetRandBits(40) }, Is.EqualTo(new long[] { 951130727789, 943002041895, 858667946125 }), "getrandbits(40)");
        }

        [Test]
        public void Python_float_seed_goes_through_hash()
        {
            // police.py seeded sub-generators with random.Random(self.rng.random())
            var r = new PyRandom();
            r.SeedFloat(0.32383276483316237);
            Assert.That(Take(2, r.Random), Is.EqualTo(new[] { 0.48435692281856413, 0.7306917957403222 }));
        }

        [Test]
        public void Python_hash_of_a_float()
        {
            // values printed by CPython 3.11: hash(x)
            Assert.That(PyRandom.PyHashDouble(0.5), Is.EqualTo(1152921504606846976));
            Assert.That(PyRandom.PyHashDouble(1.5), Is.EqualTo(1152921504606846977));
            Assert.That(PyRandom.PyHashDouble(-1.0), Is.EqualTo(-2), "-1 is reserved, so hash(-1.0) is -2");
            Assert.That(PyRandom.PyHashDouble(0.0), Is.EqualTo(0));
            Assert.That(PyRandom.PyHashDouble(double.PositiveInfinity), Is.EqualTo(314159));
        }

        [Test]
        public void State_round_trips_mid_stream()
        {
            var r = Py(5);
            Take(700, r.Random); // past one full twist
            r.Gauss(0, 1); // leaves a gauss value waiting
            object[] state = r.GetState();
            var want = Take(10, () => r.Gauss(0, 1));
            var back = new PyRandom();
            back.SetState(state);
            Assert.That(Take(10, () => back.Gauss(0, 1)), Is.EqualTo(want));
            Assert.That(state.Length, Is.EqualTo(627), "624 words, the index, the gauss flag and value");
        }

        [Test]
        public void Numpy_pcg64()
        {
            var g = new NpRandom(7);
            Assert.That(g.RandomArray(5), Is.EqualTo(new[] { 0.625095466604667, 0.8972138009695755, 0.7756856902451935, 0.22520718999059186, 0.30016628491122543 }), "default_rng(7)");
            g.Seed(8);
            Assert.That(g.UniformArray(4, -16000, 16000), Is.EqualTo(new[] { -5536.887148622058, 15592.858986813619, -5801.253168463465, 9233.565946240928 }), "uniform");
            g.Seed((1L << 40) + 3);
            Assert.That(new[] { g.Random(), g.Random() }, Is.EqualTo(new[] { 0.7736560850714245, 0.9958573802012665 }), "multi-word seed");
        }
    }
}
