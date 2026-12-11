using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Lab
{
    /// <summary>One number or switch the lab can set before a campaign starts.</summary>
    public sealed class Knob
    {
        /// <summary>The field's name, as written in the sim (<c>HeatDecay</c>, <c>OrdersOn</c>).</summary>
        public string Name = "";
        /// <summary><c>balance</c>: a field of the sim's Balance table. <c>switch</c>: a public bool field of Game named *On.</summary>
        public string Group = "";
        /// <summary><c>double</c>, <c>int</c>, <c>long</c> or <c>bool</c>.</summary>
        public string Kind = "";
        /// <summary>The value in a new game; a bool is 1 or 0.</summary>
        public double Default;
        internal FieldInfo Field = null!;
    }

    /// <summary>
    /// The numbers a balance run can change: the public fields of the sim's <c>Balance</c> table (ROADMAP E3), and the
    /// game's on/off switches (public bool fields of <see cref="Game"/> whose names end in <c>On</c>, such as E4's
    /// <c>OrdersOn</c>). They are found by reflection, so a new balance field or switch needs no change here, and the lab
    /// runs on a build of the sim that has neither (it then refuses any setting, with the reason).
    /// <para>None of this touches the rules: the values go into <c>Game.New(map, seed, balance)</c> and the switches are
    /// set on the new game, exactly as a test would. They are not saved; a loaded game plays with the defaults.</para>
    /// </summary>
    public sealed class Knobs
    {
        public const string BalanceTypeName = "Skyrunner.Sim.Empire.Balance";

        private readonly Type? _balance;
        private readonly MethodInfo? _newWithBalance;
        private readonly Dictionary<string, Knob> _byName = new Dictionary<string, Knob>(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<Knob> All { get; }

        /// <summary>Whether this build of the sim has a Balance table that <c>Game.New</c> takes.</summary>
        public bool HasBalance => _balance != null && _newWithBalance != null;

        /// <summary>The knobs of the sim this lab was built against.</summary>
        public static Knobs ForSim() => new Knobs(typeof(Game).Assembly.GetType(BalanceTypeName), typeof(Game));

        /// <param name="balance">The balance table's type, or null when the sim has none.</param>
        /// <param name="game">The type whose public bool <c>*On</c> fields are switches (the sim's Game; tests may pass another).</param>
        public Knobs(Type? balance, Type game)
        {
            var all = new List<Knob>();
            if (balance != null)
            {
                _balance = balance;
                _newWithBalance = typeof(Game).GetMethod("New", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(WorldMap), typeof(long), balance }, null);
                object defaults = Activator.CreateInstance(balance)!;
                foreach (FieldInfo f in balance.GetFields(BindingFlags.Public | BindingFlags.Instance).OrderBy(f => f.MetadataToken))
                {
                    string? kind = KindOf(f.FieldType);
                    if (kind == null || f.IsInitOnly)
                        continue;
                    all.Add(new Knob { Name = f.Name, Group = "balance", Kind = kind, Default = ToDouble(f.GetValue(defaults)!), Field = f });
                }
            }
            object? game0 = null;
            foreach (FieldInfo f in game.GetFields(BindingFlags.Public | BindingFlags.Instance).OrderBy(f => f.MetadataToken))
            {
                if (f.FieldType == typeof(double) && !f.IsInitOnly && f.Name.StartsWith("Pinned", StringComparison.Ordinal))
                {
                    // A test hook the sim reads instead of measuring (Game.PinnedShare: the share the rivals see), -1 = measured.
                    game0 ??= game == typeof(Game) ? null : Activator.CreateInstance(game);
                    all.Add(new Knob { Name = f.Name, Group = "pin", Kind = "double", Default = game0 != null ? ToDouble(f.GetValue(game0)!) : double.NaN, Field = f });
                    continue;
                }
                if (f.FieldType != typeof(bool) || f.IsInitOnly || !f.Name.EndsWith("On", StringComparison.Ordinal))
                    continue;
                // A switch's default is whatever a new game holds; read it off a bare instance when the type allows.
                game0 ??= game == typeof(Game) ? null : Activator.CreateInstance(game);
                all.Add(new Knob { Name = f.Name, Group = "switch", Kind = "bool", Default = game0 != null ? ToDouble(f.GetValue(game0)!) : double.NaN, Field = f });
            }
            foreach (Knob k in all)
                _byName[k.Name] = k;
            All = all;
        }

        /// <summary>Reads a switch's default off a real new game (the sim's Game has no public constructor).</summary>
        public void ReadSwitchDefaults(Game g)
        {
            foreach (Knob k in All)
                if ((k.Group == "switch" || k.Group == "pin") && k.Field.DeclaringType == typeof(Game))
                    k.Default = ToDouble(k.Field.GetValue(g)!);
        }

        public Knob? Find(string name) => _byName.TryGetValue(name, out Knob? k) ? k : null;

        /// <summary>
        /// Checks a set of values: every name must be a knob, a whole-number knob takes a whole number, a switch takes
        /// 0 or 1. Returns the reason for the first problem, or null.
        /// </summary>
        public string? Check(IReadOnlyDictionary<string, double> values)
        {
            foreach (var kv in values)
            {
                Knob? k = Find(kv.Key);
                if (k == null)
                {
                    if (!HasBalance && All.Count == 0)
                        return "this build of the sim has no Balance table (" + BalanceTypeName + ") and no switches, so " + kv.Key + " can't be set";
                    return "no knob called " + kv.Key + " (see `skyrunner-lab knobs`)" +
                           (HasBalance ? "" : "; this build of the sim has no Balance table (" + BalanceTypeName + "), only switches");
                }
                if (double.IsNaN(kv.Value) || double.IsInfinity(kv.Value))
                    return k.Name + " must be a finite number";
                if ((k.Kind == "int" || k.Kind == "long") && kv.Value != Math.Floor(kv.Value))
                    return k.Name + " is a whole number, not " + kv.Value.ToString("R", CultureInfo.InvariantCulture);
                if (k.Kind == "int" && (kv.Value < int.MinValue || kv.Value > int.MaxValue))
                    return k.Name + " is out of range";
                if (k.Kind == "bool" && kv.Value != 0 && kv.Value != 1)
                    return k.Name + " is a switch: 1 (on) or 0 (off)";
                if (k.Group == "balance" && !HasBalance)
                    return "Game.New takes no " + BalanceTypeName + " in this build of the sim";
            }
            return null;
        }

        /// <summary>A new game with these values (checked first: an unchecked set throws).</summary>
        public Game NewGame(WorldMap map, long seed, IReadOnlyDictionary<string, double> values)
        {
            string? bad = Check(values);
            if (bad != null)
                throw new ArgumentException(bad);
            Game g;
            var balance = values.Where(kv => Find(kv.Key)!.Group == "balance").ToList();
            if (balance.Count > 0)
            {
                object table = Activator.CreateInstance(_balance!)!;
                foreach (var kv in balance)
                {
                    Knob k = Find(kv.Key)!;
                    k.Field.SetValue(table, FromDouble(k.Kind, kv.Value));
                }
                try
                {
                    g = (Game)_newWithBalance!.Invoke(null, new object[] { map, seed, table })!;
                }
                catch (TargetInvocationException e) when (e.InnerException != null)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                    throw;
                }
            }
            else
                g = Game.New(map, seed);
            foreach (var kv in values)
            {
                Knob k = Find(kv.Key)!;
                if (k.Group == "switch" && k.Field.DeclaringType == typeof(Game))
                    k.Field.SetValue(g, kv.Value != 0);
                else if (k.Group == "pin" && k.Field.DeclaringType == typeof(Game))
                    k.Field.SetValue(g, kv.Value);
            }
            return g;
        }

        private static string? KindOf(Type t) =>
            t == typeof(double) ? "double" : t == typeof(int) ? "int" : t == typeof(long) ? "long" : t == typeof(bool) ? "bool" : null;

        private static double ToDouble(object v) => v switch
        {
            bool b => b ? 1 : 0,
            _ => Convert.ToDouble(v, CultureInfo.InvariantCulture),
        };

        private static object FromDouble(string kind, double v) => kind switch
        {
            "int" => (object)(int)v,
            "long" => (long)v,
            "bool" => v != 0,
            _ => v,
        };
    }
}
