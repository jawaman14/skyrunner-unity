using System;
using System.IO;
using NUnit.Framework;

namespace Skyrunner.Sim.Tests
{
    /// <summary>
    /// Paths in this repository, found from the test binary by walking up to the folder that holds godot/project.godot:
    /// the Godot game, a submodule pinned to the commit the port is proved against.
    /// </summary>
    internal static class Repo
    {
        private static readonly Lazy<string> RootPath = new Lazy<string>(() =>
        {
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "sim", "Skyrunner.Sim")))
                dir = dir.Parent;
            if (dir == null)
                throw new InvalidOperationException("sim/Skyrunner.Sim not found above " + TestContext.CurrentContext.TestDirectory);
            if (!File.Exists(Path.Combine(dir.FullName, "godot", "project.godot")))
                throw new InvalidOperationException("the Godot reference is missing: run `git submodule update --init --depth 1` in " + dir.FullName);
            return dir.FullName;
        });

        /// <summary>This repository's root.</summary>
        public static string Root => RootPath.Value;

        /// <summary>The Godot game at its pinned commit (the godot/ submodule).</summary>
        public static string Godot => Path.Combine(Root, "godot");

        /// <summary>A file under the Godot game's tests/fixtures/: the same fixtures its own suite reads.</summary>
        public static string Fixture(string name) => Path.Combine(Godot, "tests", "fixtures", name);
    }
}
