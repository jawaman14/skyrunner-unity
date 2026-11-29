using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Skyrunner.Sim.Tests
{
    /// <summary>
    /// The C# twin of tests/test_switches.gd's scan: the simulation library draws no ambient randomness, reads no clock,
    /// knows no engine, and uses none of the .NET calls whose answers differ from Godot's or between runtimes.
    /// </summary>
    public class SimPurityTests
    {
        private static readonly (string pattern, string why)[] Banned =
        {
            ("UnityEngine", "the sim knows nothing of Unity (the Godot repo's docs/UNITY_PORT.md section 4)"),
            ("System.Random", "seeded streams only: PyRandom, NpRandom"),
            ("new Random(", "seeded streams only: PyRandom, NpRandom"),
            ("DateTime.Now", "no clock reads in the sim"),
            ("DateTime.UtcNow", "no clock reads in the sim"),
            ("Environment.TickCount", "no clock reads in the sim"),
            ("Stopwatch", "no clock reads in the sim"),
            ("Guid.NewGuid", "no ambient randomness"),
            (".GetHashCode()", "string hashes are randomised per process in .NET: use Gd.Hash"),
            ("Math.Round(", "banker's rounding by default: use Gd.Round, Gd.Snappedf"),
            ("MathF.Round(", "banker's rounding by default: use Gd.Round"),
            ("Math.Clamp(", "throws when lo > hi, Godot doesn't: use Gd.Clampf, Gd.Clampi"),
            ("double.Parse", "correctly rounded, the engine isn't: use Gd.ToFloat"),
            ("double.TryParse", "correctly rounded, the engine isn't: use Gd.ToFloat"),
            ("float.Parse", "use Gd.ToFloat"),
            ("string.Format(", "culture- and runtime-dependent: use Gd.Format"),
            (".ToString(\"F", "runtime-dependent float formatting: use Gd.Format, Gd.Str"),
            (".ToString(\"E", "runtime-dependent float formatting: use Gd.Format, Gd.Str"),
            (".ToString(\"N", "runtime-dependent float formatting: use Gd.Format, Gd.Str"),
            (".ToString(\"G", "runtime-dependent float formatting: use Gd.Format, Gd.Str"),
            (".ToString(\"R", "runtime-dependent float formatting: use Gd.Format, Gd.Str"),
        };

        [Test]
        public void The_sim_library_uses_no_ambient_or_runtime_dependent_calls()
        {
            string src = Path.Combine(Repo.Root, "sim", "Skyrunner.Sim");
            var files = Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                    && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
                .ToList();
            Assert.That(files, Is.Not.Empty);
            var hits = (from f in files
                        from line in File.ReadAllLines(f).Select((text, i) => (text, n: i + 1))
                        where !line.text.TrimStart().StartsWith("//") && !line.text.TrimStart().StartsWith("///")
                        from b in Banned
                        where line.text.Contains(b.pattern)
                        select Path.GetRelativePath(Repo.Root, f) + ":" + line.n + ": " + b.pattern + " (" + b.why + ")").ToList();
            Assert.That(hits, Is.Empty, string.Join("\n", hits));
        }
    }
}
