# Owner decisions (the Unity version)

The owner's ledger for Skyrunner on Unity. From 6 December 2026, all work goes into this repository, docs included, and
the Godot repository is read-only reference (owner, 6 December 2026: "start putting all the work into the unity repo from
now on"). D-01 to D-121 stay where they were made, in the Godot ledger:
[skyrunner `docs/DECISIONS.md`](https://github.com/jawaman14/skyrunner/blob/main/docs/DECISIONS.md) (the `godot/`
submodule holds a copy as of its pin). New decisions continue the numbering here, from D-122.

**Rules** (carried over from the Godot ledger):

1. Whoever hears a decision adds a row here in the same session, in the owner's words where they matter.
2. Every row says where its work is tracked: a slice in [ROADMAP.md](ROADMAP.md) (`ROADMAP: <slice>`), or a PR or issue
   number.
3. A roadmap rewrite starts by reading this table and the Godot ledger: every row that is not `done` or `superseded`
   must appear in it.
4. Status is one of: `planned`, `in-pr`, `done`, `open` (the owner has not decided yet), `superseded`.

| ID | Date | Decision | Status | Tracked in |
|---|---|---|---|---|
| D-122 | 2026-12-06 | The Unity look is realistic, with the period palette kept: real PBR terrain, water, sky and lighting. The asset bible's period rules (1979 to 1982), colour palette, vegetation list, CC0-first provenance and strategic-map legibility still hold, and the neon HUD (`ui_style.gd`'s style) stays. The asset bible's "low-poly, not photorealism, no heavy PBR" line is retired for the Unity version. Owner, 6 December 2026, answering "Which art rule wins for the Unity look?": "Realistic, period palette kept". The faction style guide image of D-108 has been asked for and is not in either repository yet | planned | ROADMAP: U3 |
| D-123 | 2026-12-06 | When an outfit's headquarters falls but it still holds a stash house, the boss and the hall fall back to the house with the most men on guard, and that house becomes the HQ. The taker carries off a third of the safe, the garrison is lost, and renown is halved. With no house left the outfit is finished, and for the player that ends the run. This is the HQ-fall case; D-119's "a man from the hall steps up" still covers an empty line of succession while the outfit holds ground. Owner, 6 December 2026, chosen on a decision card | in-pr | #19 |
| D-124 | 2026-12-08 | Rivals grow more aggressive the more of the island the player takes, so a takeover is never an easy win. Rival lieutenants do not waver because their outfit is losing ground (the lab's proposal, turned down). The strength of the pushback is a set of `Balance` fields for the lab to tune | done | ROADMAP: E4f |
| D-125 | 2026-12-11 | The Company is on the island's horizon from the start, 1980: the cove source on Isla Fortuna and the price-war text ("The Company is flooding ...") name it from the first year. This replaces D-120's "the Company arrives in 1985" for the Unity version; the rest of D-120 (the island, the offstage world, the Hotel Cielo on Isla Soberana) stands. Owner, 11 December 2026, answering whether the Company arrives in 1980 or 1985: "yes 1980" | done | #45 |
| D-126 | 2026-12-11 | The balance pass eases the early game so a good expanding player can reach about a third of the markets, and the pushback (D-124) bites above that (owner, 11 December 2026, choosing option 2). Markets are won and held through guarded stash houses: outfits garrison their houses, and a guarded house counts enough to hold its town; the lab tunes how much (owner, 11 December 2026, card "How should a player win and hold a market?": "Guarded houses hold ground"). Every market town gets a house | done | ROADMAP: E3 |
| D-127 | 2026-12-12 | The rival outfits push back on each other as they spread, as they do on the player (D-124): a rival past a share of the markets draws the others' hate, raids, backing and extra men. A big name brings rare hits on the boss, from Feared up, always warned first: the word gets out days before, the men around the boss cut the odds, and a landed hit kills (the line of succession, D-119) or wounds. Owner, 12 December 2026, answering both: "yes" | done | ROADMAP: E4g |
