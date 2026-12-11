using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    /// <summary>
    /// Every dollar in the game is a named transfer between two accounts (the Godot game's scripts/sim/ledger.gd, D-65):
    /// money never appears or vanishes. Accounts are strings: <c>org:&lt;id&gt;:clean</c> (the bank), <c>org:&lt;id&gt;:dirty</c>
    /// (the cash in the headquarters' safe), <c>party:&lt;id&gt;</c> (cash a party carries), <c>stash:&lt;id&gt;</c> (a stash's till)
    /// and <c>outside:*</c> (the world beyond the island: growers, the state, landlords, shoppers). Amounts are whole
    /// dollars, so the sums are exact.
    /// <para>Invariants (tested): the balances sum to zero; only outside accounts and an org's clean account may be
    /// negative (a negative bank balance is that org's debt); every transfer has a reason from <see cref="Reasons"/>.</para>
    /// </summary>
    public sealed class Ledger
    {
        /// <summary>The closed list of reasons. A transfer with any other reason is refused.</summary>
        public static readonly string[] Reasons =
        {
            "start", "wholesale", "street_sale", "dealer_sale", "wages", "recruit", "vehicle", "business_buy",
            "business_revenue", "rent", "launder", "launder_fee", "tribute", "deposit", "withdraw", "collect",
            "loot", "seizure", "bribe", "lawyer", "ransom", "loan", "loan_repay", "truce", "takeover", "police_budget",
            "raid", "hire", "upkeep", "fence", "order_premium", "works", "skim", "nights", "backing",
        };

        private static readonly HashSet<string> ReasonSet = new HashSet<string>(Reasons, StringComparer.Ordinal);

        public sealed class Transfer
        {
            public long Serial;
            public double T;
            public string From = "";
            public string To = "";
            public long Amount;
            public string Reason = "";
            public string Actor = "";
        }

        /// <summary>How many recent transfers the log keeps; balances are kept exactly regardless.</summary>
        public const int LogMax = 4000;

        private readonly Dictionary<string, long> _balance = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly List<string> _accounts = new List<string>();
        public readonly List<Transfer> Log = new List<Transfer>();
        public long Serial;

        /// <summary>Raised after every transfer (books, goals and tests listen).</summary>
        public event Action<Transfer>? OnTransfer;

        public static string Clean(string org) => "org:" + org + ":clean";
        public static string Dirty(string org) => "org:" + org + ":dirty";
        public static string Party(string party) => "party:" + party;
        public static string Stash(string site) => "stash:" + site;

        public static bool MayGoNegative(string account) =>
            account.StartsWith("outside:", StringComparison.Ordinal) || account.EndsWith(":clean", StringComparison.Ordinal);

        public long Balance(string account) => _balance.TryGetValue(account, out long v) ? v : 0;

        /// <summary>Every account ever touched, in the order first seen (stable, so saves and digests are).</summary>
        public IReadOnlyList<string> Accounts => _accounts;

        /// <summary>
        /// Moves <paramref name="amount"/> from one account to another. Returns false, and changes nothing, when the
        /// amount is not positive, the reason is unknown, or the source would go negative where it may not.
        /// </summary>
        public bool Move(double t, string from, string to, long amount, string reason, string actor)
        {
            if (amount <= 0 || from == to || !ReasonSet.Contains(reason))
                return false;
            if (!MayGoNegative(from) && Balance(from) < amount)
                return false;
            Add(from, -amount);
            Add(to, amount);
            var tr = new Transfer { Serial = ++Serial, T = t, From = from, To = to, Amount = amount, Reason = reason, Actor = actor };
            Log.Add(tr);
            if (Log.Count > LogMax)
                Log.RemoveRange(0, Log.Count - LogMax);
            OnTransfer?.Invoke(tr);
            return true;
        }

        /// <summary>Moves as much as the source holds, up to <paramref name="amount"/>; returns what moved.</summary>
        public long MoveUpTo(double t, string from, string to, long amount, string reason, string actor)
        {
            long take = MayGoNegative(from) ? amount : Math.Min(amount, Balance(from));
            return take > 0 && Move(t, from, to, take, reason, actor) ? take : 0;
        }

        private void Add(string account, long delta)
        {
            if (!_balance.ContainsKey(account))
            {
                _balance[account] = 0;
                _accounts.Add(account);
            }
            _balance[account] += delta;
        }

        /// <summary>The sum of every balance: zero, always.</summary>
        public long Total()
        {
            long s = 0;
            foreach (string a in _accounts)
                s += _balance[a];
            return s;
        }

        /// <summary>Accounts that hold a negative balance they may not.</summary>
        public List<string> Violations()
        {
            var bad = new List<string>();
            foreach (string a in _accounts)
                if (_balance[a] < 0 && !MayGoNegative(a))
                    bad.Add(a);
            return bad;
        }

        internal void Restore(string account, long balance)
        {
            if (!_balance.ContainsKey(account))
                _accounts.Add(account);
            _balance[account] = balance;
        }
    }
}
