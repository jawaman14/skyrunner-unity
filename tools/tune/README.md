# The balance lab and the tuner

Two halves (ROADMAP E3, T1):

- **`sim/Skyrunner.Lab`**, the headless game. A .NET console over `Skyrunner.Sim` with no client. It plays whole
  campaigns on the Costa Brava map over many seeds at once, one per core, and reports what happened as numbers: each
  outfit's crew, cash, income by ledger reason, heat and holdings, raids by the law and the gangs, falls and endings.
  It runs the real sim. The AI outfits and the law play through their usual commands. The player stays home, or follows
  a script of shell commands. The lab never changes the rules: it sets the balance knobs through `Game.New(map, seed,
  balance)`, then watches the ledger, the public state and the event log.
- **`tools/tune/tune.py`**, the search. Optuna's TPE proposes knob values and the lab plays a batch of seeds for each
  trial and scores it against a targets file. The best trials are then replayed on held-out seeds.

## The lab

```bash
dotnet run --project sim/Skyrunner.Lab -c Release -- run --seeds 1-12 --days 60     # the soak report
dotnet run --project sim/Skyrunner.Lab -c Release -- run --targets tools/tune/targets_e3.json --json out.json --csv days.csv
dotnet run --project sim/Skyrunner.Lab -c Release -- run --set HeatDecay=2 --set RebuildFloor=6   # try a number
dotnet run --project sim/Skyrunner.Lab -c Release -- run --script tools/tune/scripts/supply_runner.txt
dotnet run --project sim/Skyrunner.Lab -c Release -- knobs                          # what can be set, with defaults
```

| Option | Default | |
|---|---|---|
| `--seeds` | `1-12` | ranges and lists: `1-6,20` |
| `--days` | `60` | |
| `--start` | `boss` | `boss` runs the takeover at once (the sandbox from day 0); `prologue` starts at the beginning |
| `--answer` | `flee` | how the player answers an encounter (a refused answer falls back to fight, then surrender) |
| `--knobs file` / `--set Name=value` | the game's | knob values: a JSON object, or the tuner's `*_best.json` |
| `--script file` | none | the player's commands, see below |
| `--targets file` | none | adds the score to the report |
| `--json file` / `--csv file` | none | every metric per seed and the aggregates; the daily curve per seed and outfit |
| `--jobs N` | one per core | campaigns at once; the numbers don't depend on it |
| `--map dir` | `godot/data/maps/costa_brava` | any map in the same three files (`districts.json`, `strips.json`, `roads_plan.json`) |

It exits 1 when a campaign fails: the sim threw, or the books stopped balancing (the same checks as
`EmpireTests.AssertBooks`, made every game day). A failed seed is reported with the reason, and the other seeds still
run.

**Knobs.** These are the public fields of the sim's `Balance` table (E3b), plus any public bool field of `Game` whose
name ends in `On` (E4's `OrdersOn`, `WarsOn`). They are found by reflection, so a new field is a knob with no change to
the lab. On a sim with no `Balance` table, the lab runs the defaults and refuses a setting with the reason.

**Metrics.** Each name has the form `what.outfit[.when]`, and an outfit is `player`, `cuervos`, `moretti` or `police`.

| Metric | Meaning |
|---|---|
| `standing.X`, `fell.X`, `fell_day.X` | 1 or 0 at the end; the day it fell (the campaign's length if it never did) |
| `men.X.d7/.d14/.d30/.d60/.d90`, `.end`, `.peak`, `.min` | men at 08:00 on that day; `.min` is the low point after day 7 |
| `cash.X.end`, `.min`, `.dN` | dirty plus clean money |
| `in.X.reason`, `out.X.reason` | money into and out of the outfit by ledger reason (transfers inside one outfit don't count) |
| `income.X`, `spend.X`, `net.X`, `net_week.X` | the totals, and the net per week |
| `heat.X.mean`, `.max` | the outfit's heat, hourly |
| `stash_heat.X.max`, `garrison.X.mean` | the hottest stash it held; men waiting at its headquarters (the law raids only with officers to spare) |
| `districts.X.end`, `stashes.X.end`, `dealers.X.end` | holdings at the end |
| `raids.law.stash`, `raids.law.hq`, `raids.law.per_week`, `raids.gang`, `raids.gang.per_week` | raids launched |
| `events.fight.per_week`, `events.law.per_week` | fight and law entries in the event log |
| `supply.scarce.share`, `supply.mul.mean` | with supply on: the share of source shelves (one per source and good, hourly) priced above normal, and the mean wholesale multiplier |
| `loyalty.rivals.low.share` | the share of hours in which some rival lieutenant sat below `TroubleBelow` |
| `takeover_day`, `ending`, `ending_day` | the first ending, if any (its day is censored at the length) |

**Scripts.** A player script holds one shell command per line (`help` in the console client lists them). A line runs
at the start, or at a game time when it begins with `@day` or `@day:hour`, counted from the campaign's start at 08:00.
Lines starting with `#` are comments. The answers go into the JSON (`runs[].script`). Commands that pass time (`go`,
`wait`) work, but the probe counts the hours inside them as a single step.

**Serve.** `skyrunner-lab serve --targets file` reads one JSON request per line and writes one answer per line:
`{"id":7,"seeds":"1-6","days":60,"knobs":{...}}` in, then `{"id":7,"ok":true,"score":{...},"aggregate":{...},"runs":[...]}`
out. A bad request gets `{"ok":false,"error":...}` and the server keeps going. This is the tuner's link: the JIT and the
map load happen once per study.

## The tuner

```bash
python3 -m venv .venv && .venv/bin/pip install -r tools/tune/requirements.txt
.venv/bin/python tools/tune/tune.py --study e3 --trials 150            # seeds 1-6, holdout 7-12, 60 days
.venv/bin/python tools/tune/tune.py --study e3 --trials 100            # adds 100 more to the same study
```

- **What it searches:** a space file such as `space_e3d.json` (E3d, the current one; `space_e3b.json` and
  `space_e3c.json` are the earlier passes): the knobs with their ranges (`log` for a log scale). Whole-number knobs are
  searched as integers. `{"value": 1}` pins a knob for the whole study (E3d turns `SupplyOn` on that way).
- **What it wants:** `targets_e3d.json` adds four targets to `targets_e3.json`: the rivals pay their way without
  hoarding, an idle player doesn't get rich, source shelves run short now and then, and rival lieutenants waver.
- **What it wants:** `targets_e3.json`. Each target is a band on one aggregate metric. It scores 1 inside the band, and
  the score falls linearly to 0 at `scale` outside it. The trial's score is the weighted sum. A batch with a failed
  campaign scores 0, so the search never prefers numbers that crash or break the books. Edit the targets to change
  what "balanced" means; the lab and the tuner read the same file.
- **The baseline:** trial 0 of every study is the game as it is (the defaults, clipped into the ranges).
- **The holdout:** at the end the best `--top` trials and the baseline are replayed on the holdout seeds. The winner is
  the best on the holdout, and it is written to `tools/tune/out/<study>_best.json`. The script prints the `run` command
  that gives its soak report for the PR.
- **What mattered:** after 20 trials or more it prints each knob's importance (PED-ANOVA) and saves it in the best
  file. A knob near 0 did nothing in its range, which often means its rule is gated by something the search can't reach.
- **Repeatable:** TPE is seeded (`--sampler-seed`), and the lab is deterministic per seed. Studies live in
  `tools/tune/out/<study>.db` (git-ignored); `optuna-dashboard sqlite:///tools/tune/out/e3.db` browses one.

A tuned number goes into `Balance`'s defaults only through a PR that carries the lab's soak report (ROADMAP E3).
