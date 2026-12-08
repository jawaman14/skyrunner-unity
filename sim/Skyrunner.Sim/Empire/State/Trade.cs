using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    /// <summary>
    /// A buyer's order (the Godot game's DESIGN.md section 49): a quantity of a good wanted at a town by a deadline, for
    /// a premium on top of the street quote. Any outfit can fill it by selling there; the first to deliver takes it on.
    /// </summary>
    public sealed class BuyerOrder
    {
        public string Id = "";
        /// <summary>Who wants it (fictional and nameless: a hotel buyer, a yacht crowd).</summary>
        public string Buyer = "";
        /// <summary>The town site where it is delivered, by selling there.</summary>
        public string Town = "";
        public string Good = "";
        public long Lb;
        public long Filled;
        /// <summary>The share paid on top of the street quote for what arrives in time.</summary>
        public double Premium;
        public double Posted;
        public double Due;
        /// <summary>Posted where the street was hungry (demand over supply 1.25 or more): a short deadline, a big premium.</summary>
        public bool Rush;
        /// <summary>The outfit that delivered first; only it can deliver the rest.</summary>
        public string By = "";
        /// <summary>Premiums paid out on this order.</summary>
        public long Paid;
        /// <summary>Empty while open; then filled, short (part delivered by the deadline) or lapsed (nothing came).</summary>
        public string Outcome = "";
    }

    public enum WarKind { Undercut, Flood, Cut }

    /// <summary>
    /// A price war or a supply cut (the Godot game's DESIGN.md section 78). One at a time. An undercut and a flood hold one
    /// market's supply of a good high; a cut holds every market's supply of a good low and raises its wholesale.
    /// </summary>
    public sealed class PriceWar
    {
        public WarKind Kind;
        /// <summary>The outfit behind it, or empty (the Company's pipeline; upstream trouble).</summary>
        public string By = "";
        /// <summary>The market (undercut, flood), or empty (a cut hits the whole island).</summary>
        public string District = "";
        public string Good = "";
        public double Start;
        public double Until;
        /// <summary>Each outfit's answer: "match" (sell cheap, keep the custom, shorten the war) or "hold" (keep the stock back).</summary>
        public Dictionary<string, string> Answers = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>Hours some outfit spent matching.</summary>
        public double MatchedHours;
        /// <summary>Empty while on; then how it ended, for the record.</summary>
        public string Outcome = "";
    }
}
