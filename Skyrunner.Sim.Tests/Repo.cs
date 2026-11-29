using System;
using System.IO;
using NUnit.Framework;

namespace Skyrunner.Sim.Tests
{
    /// <summary>Paths in the repository, found from the test binary by walking up to project.godot.</summary>
    internal static class Repo
    {
        private static readonly Lazy<string> RootPath = new Lazy<string>(() =>
        {
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "project.godot")))
                dir = dir.Parent;
            if (dir == null)
                throw new InvalidOperationException("project.godot not found above " + TestContext.CurrentContext.TestDirectory);
            return dir.FullName;
        });

        public static string Root => RootPath.Value;

        /// <summary>A file under tests/fixtures/, shared with the Godot suite.</summary>
        public static string Fixture(string name) => Path.Combine(Root, "tests", "fixtures", name);
    }
}
