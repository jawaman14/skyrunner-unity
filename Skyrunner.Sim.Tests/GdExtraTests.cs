using NUnit.Framework;

namespace Skyrunner.Sim.Tests
{
    /// <summary>The cases the shared table can't hold because the engine itself answers differently by platform.</summary>
    public class GdExtraTests
    {
        [Test]
        public void Round_follows_c_and_linux_just_below_a_half()
        {
            // Godot's round() is the C library's. glibc (Linux, what CI's parity runs use) is exact; the official
            // Windows build links MinGW's, which computes ceil(x) - x, loses the last bit and rounds these up to 1.
            Assert.That(Gd.Round(0.49999999999999994), Is.EqualTo(0.0));
            Assert.That(Gd.Round(-0.49999999999999994), Is.EqualTo(-0.0));
            Assert.That(double.IsNegative(Gd.Round(-0.49999999999999994)), Is.True, "keeps the sign of zero");
            Assert.That(Gd.Round(0.5), Is.EqualTo(1.0));
        }

        [Test]
        public void Int_of_an_out_of_range_float_is_the_x86_answer()
        {
            Assert.That(Gd.Int(1e20), Is.EqualTo(long.MinValue));
            Assert.That(Gd.Int(-1e20), Is.EqualTo(long.MinValue));
            Assert.That(Gd.Int(double.NaN), Is.EqualTo(long.MinValue));
            Assert.That(Gd.Int(-9223372036854775808.0), Is.EqualTo(long.MinValue), "-2^63 itself is in range");
        }
    }
}
