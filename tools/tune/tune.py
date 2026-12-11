#!/usr/bin/env python3
"""Tunes the sim's balance knobs with Optuna, against the headless lab (sim/Skyrunner.Lab).

The lab plays whole campaigns and scores them against a targets file; this script only searches. It starts one
`skyrunner-lab serve` process for the whole study (so the JIT and the map load happen once), sends it one batch of
seeds per trial, and maximises the score. At the end it replays the best trials on held-out seeds, so a set of numbers
that only fits the training seeds shows up, and writes the winner where `skyrunner-lab run --knobs` reads it.

    python3 tools/tune/tune.py --trials 200                      # the E3 targets over the E3b knobs, seeds 1-6, holdout 7-12
    python3 tools/tune/tune.py --study e3c --space tools/tune/space_e3b.json --targets tools/tune/targets_e3.json

Studies are kept in SQLite under tools/tune/out/ (git-ignored): run the same --study again to add trials to it, and
open it with optuna-dashboard to look around. Needs Python 3.9+, `pip install -r tools/tune/requirements.txt` and the
.NET SDK (global.json).
"""

from __future__ import annotations

import argparse
import json
import os
import subprocess
import sys
import time
import warnings
from pathlib import Path

try:
    import optuna
except ImportError:  # pragma: no cover - the message is the point
    sys.exit("tune.py needs Optuna: pip install -r tools/tune/requirements.txt")

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
LAB_DLL = ROOT / "sim" / "artifacts" / "bin" / "Skyrunner.Lab" / "release" / "skyrunner-lab.dll"


def parse_args(argv: list[str]) -> argparse.Namespace:
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("--study", default="e3", help="study name; its database is tools/tune/out/<study>.db")
    p.add_argument("--storage", help="an Optuna storage URL instead of tools/tune/out/<study>.db")
    p.add_argument("--space", default=str(HERE / "space_e3b.json"), help="the knobs to search and their ranges")
    p.add_argument("--targets", default=str(HERE / "targets_e3.json"), help="what the lab scores against")
    p.add_argument("--trials", type=int, default=100, help="trials to add to the study")
    p.add_argument("--timeout", type=float, help="stop adding trials after this many seconds")
    p.add_argument("--seeds", default="1-6", help="training seeds, e.g. 1-6 or 1,3,5")
    p.add_argument("--holdout", default="7-12", help="seeds the best trials are replayed on ('' to skip)")
    p.add_argument("--top", type=int, default=5, help="how many of the best trials to replay on the holdout seeds")
    p.add_argument("--days", type=int, default=60)
    p.add_argument("--start", default="boss", choices=["boss", "prologue"])
    p.add_argument("--answer", default="flee", choices=["flee", "fight", "bribe", "surrender"])
    p.add_argument("--script", help="a player script for every campaign (see sim/README.md, the lab)")
    p.add_argument("--stake", type=int, default=0, help="money the player starts with on top (half bank, half safe)")
    p.add_argument("--also", action="append", default=[], metavar="TARGETS[,script=F][,stake=N][,set=KNOB=V]...",
                   help="another scenario scored in every trial, with its own targets file, player script, stake and "
                        "pinned knobs; the trial's score is the sum (e.g. an expanding player beside the idle one)")
    p.add_argument("--jobs", type=int, default=0, help="campaigns at once inside the lab (0: one per core)")
    p.add_argument("--map", help="map directory (default: godot/data/maps/costa_brava)")
    p.add_argument("--sampler-seed", type=int, default=1, help="TPE's own seed, so a study can be repeated")
    p.add_argument("--no-build", action="store_true", help="use the lab as built (sim/artifacts) without building it")
    p.add_argument("--lab", default=str(LAB_DLL), help="path to skyrunner-lab.dll")
    return p.parse_args(argv)


# ---------------------------------------------------------------------------------------------------- the lab


def build_lab() -> None:
    print("building the lab (Release)...", flush=True)
    r = subprocess.run(["dotnet", "build", str(ROOT / "sim" / "Skyrunner.Lab"), "-c", "Release", "--nologo", "-v", "q"],
                       cwd=ROOT, capture_output=True, text=True)
    if r.returncode != 0:
        sys.exit("the lab didn't build:\n" + r.stdout[-4000:] + r.stderr[-2000:])


def lab_knobs(lab: str, map_dir: str | None) -> dict[str, dict]:
    cmd = ["dotnet", lab, "knobs", "--json"] + (["--map", map_dir] if map_dir else [])
    out = subprocess.run(cmd, cwd=ROOT, capture_output=True, text=True, check=True).stdout
    return {k["name"]: k for k in json.loads(out)["knobs"]}


class LabDied(Exception):
    """The serve process is gone: stop the study rather than fail every trial after it."""


class Lab:
    """One `skyrunner-lab serve` process: a request line in, an answer line out."""

    def __init__(self, lab: str, targets: str, jobs: int, map_dir: str | None):
        cmd = ["dotnet", lab, "serve", "--targets", targets, "--jobs", str(jobs)] + (["--map", map_dir] if map_dir else [])
        self.proc = subprocess.Popen(cmd, cwd=ROOT, stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, bufsize=1)
        self.n = 0

    def ask(self, request: dict) -> dict:
        self.n += 1
        request = dict(request, id=self.n)
        assert self.proc.stdin and self.proc.stdout
        self.proc.stdin.write(json.dumps(request) + "\n")
        self.proc.stdin.flush()
        line = self.proc.stdout.readline()
        if not line:
            raise LabDied("the lab stopped (exit code %s)" % self.proc.poll())
        answer = json.loads(line)
        if answer.get("id") != self.n:
            raise LabDied("the lab answered request %s, not %s" % (answer.get("id"), self.n))
        return answer

    def close(self) -> None:
        if self.proc.stdin:
            self.proc.stdin.close()
        try:
            self.proc.wait(timeout=10)
        except subprocess.TimeoutExpired:
            self.proc.kill()


# ---------------------------------------------------------------------------------------------------- the search


def load_space(path: str, knobs: dict[str, dict]) -> dict[str, dict]:
    space = json.loads(Path(path).read_text())["knobs"]
    problems = []
    for name, r in space.items():
        if name not in knobs:
            problems.append(f"{name}: the lab has no such knob (`skyrunner-lab knobs` lists them)")
            continue
        r["kind"] = knobs[name]["kind"]
        r["default"] = knobs[name]["default"]
        if "value" in r:
            continue
        if r["kind"] != "bool" and not (r["low"] < r["high"]):
            problems.append(f"{name}: low must be below high")
    if problems:
        sys.exit("bad search space " + path + ":\n  " + "\n  ".join(problems))
    return space


def suggest(trial: optuna.Trial, space: dict[str, dict]) -> dict[str, float]:
    values = {}
    for name, r in space.items():
        if "value" in r:
            continue  # fixed for the whole study: see fixed()
        if r["kind"] == "bool":
            values[name] = trial.suggest_categorical(name, [0, 1])
        elif r["kind"] in ("int", "long"):
            values[name] = trial.suggest_int(name, int(r["low"]), int(r["high"]), log=bool(r.get("log")))
        else:
            values[name] = trial.suggest_float(name, float(r["low"]), float(r["high"]), log=bool(r.get("log")))
    return values


def defaults_in_range(space: dict[str, dict]) -> dict[str, float]:
    """The game as it is, as trial 0, so every study measures the baseline (clipped into the search ranges)."""
    d = {}
    for name, r in space.items():
        if "value" in r:
            continue
        v = r["default"]
        if r["kind"] != "bool":
            v = min(max(v, r["low"]), r["high"])
        d[name] = int(v) if r["kind"] in ("int", "long", "bool") else v
    return d


FIXED: dict[str, float] = {}


def fixed(space: dict[str, dict]) -> dict[str, float]:
    """Knobs a space pins with "value" (a switch turned on for the study, say): sent with every trial, never searched."""
    return {name: r["value"] for name, r in space.items() if "value" in r}


def request(args: argparse.Namespace, seeds: str, knobs: dict[str, float], script: str | None,
            stake: int = 0, pins: dict[str, float] | None = None) -> dict:
    knobs = {**FIXED, **knobs, **(pins or {})}
    req = {"seeds": seeds, "days": args.days, "start": args.start, "answer": args.answer, "knobs": knobs}
    if script:
        req["script"] = script
    if stake:
        req["stake"] = stake
    return req


class Scenario:
    """One way of playing the campaigns (a targets file, a player script, a stake, pinned knobs) and its lab."""

    def __init__(self, name: str, lab: "Lab", script: str | None, stake: int, pins: dict[str, float]):
        self.name, self.lab, self.script, self.stake, self.pins = name, lab, script, stake, pins


def parse_also(spec: str) -> tuple[str, str | None, int, dict[str, float]]:
    parts = spec.split(",")
    targets, script, stake, pins = parts[0], None, 0, {}
    for p in parts[1:]:
        key, _, value = p.partition("=")
        if key == "script":
            script = value
        elif key == "stake":
            stake = int(value)
        elif key == "set":
            name, _, v = value.partition("=")
            pins[name] = float(v)
        else:
            sys.exit(f"--also {spec}: unknown part {p} (script=, stake=, set=)")
    return targets, script, stake, pins


def ask_all(args: argparse.Namespace, scenarios: list[Scenario], seeds: str, values: dict[str, float]) -> dict:
    """Plays every scenario and sums their scores: one answer, its targets named after their scenario."""
    total = {"ok": True, "seconds": 0.0, "score": {"score": 0.0, "max": 0.0, "valid": True, "why": "", "targets": []}}
    for sc in scenarios:
        a = sc.lab.ask(request(args, seeds, values, sc.script, sc.stake, sc.pins))
        if not a.get("ok"):
            return a
        s = a["score"]
        total["seconds"] += a.get("seconds", 0)
        total["score"]["score"] += s["score"]
        total["score"]["max"] += s["max"]
        total["score"]["valid"] = total["score"]["valid"] and s["valid"]
        if s.get("why"):
            total["score"]["why"] += ("; " if total["score"]["why"] else "") + sc.name + ": " + s["why"]
        prefix = sc.name + ": " if len(scenarios) > 1 else ""
        total["score"]["targets"] += [dict(t, name=prefix + t["name"]) for t in s["targets"]]
    return total


def describe(answer: dict) -> str:
    s = answer["score"]
    misses = [t["name"] for t in s["targets"] if t["credit"] < 1]
    return "%.3f/%g%s" % (s["score"], s["max"], "" if s["valid"] else " INVALID") + (" (short: " + "; ".join(misses) + ")" if misses else "")


def main(argv: list[str]) -> int:
    args = parse_args(argv)
    if not args.no_build:
        build_lab()
    if not Path(args.lab).exists():
        sys.exit(f"no lab at {args.lab}: build it with `dotnet build sim/Skyrunner.Lab -c Release`")
    knobs = lab_knobs(args.lab, args.map)
    if not knobs:
        sys.exit("this build of the sim has no Balance table or switches: there is nothing to tune")
    space = load_space(args.space, knobs)
    FIXED.update(fixed(space))
    script = Path(args.script).read_text() if args.script else None

    out = HERE / "out"
    out.mkdir(exist_ok=True)
    storage = args.storage or f"sqlite:///{out / (args.study + '.db')}"
    optuna.logging.set_verbosity(optuna.logging.WARNING)
    warnings.filterwarnings("ignore", category=optuna.exceptions.ExperimentalWarning)  # multivariate TPE
    study = optuna.create_study(study_name=args.study, storage=storage, direction="maximize", load_if_exists=True,
                                sampler=optuna.samplers.TPESampler(seed=args.sampler_seed, multivariate=True, n_startup_trials=20))
    study.set_user_attr("seeds", args.seeds)
    study.set_user_attr("days", args.days)
    study.set_user_attr("targets", os.path.relpath(args.targets, ROOT))
    if len(study.trials) == 0:
        study.enqueue_trial(defaults_in_range(space), user_attrs={"baseline": True})

    lab = Lab(args.lab, args.targets, args.jobs, args.map)
    scenarios = [Scenario("main", lab, script, args.stake, {})]
    for spec in args.also:
        targets, sc_script, stake, pins = parse_also(spec)
        scenarios.append(Scenario(Path(targets).stem, Lab(args.lab, targets, args.jobs, args.map),
                                  Path(sc_script).read_text() if sc_script else None, stake, pins))
    t0 = time.time()

    def objective(trial: optuna.Trial) -> float:
        values = suggest(trial, space)
        answer = ask_all(args, scenarios, args.seeds, values)
        if not answer.get("ok"):
            raise RuntimeError("the lab refused trial %d: %s" % (trial.number, answer.get("error")))
        s = answer["score"]
        trial.set_user_attr("valid", s["valid"])
        trial.set_user_attr("why", s["why"])
        trial.set_user_attr("credits", {t["name"]: round(t["credit"], 4) for t in s["targets"]})
        trial.set_user_attr("lab_seconds", answer["seconds"])
        best = max([t.value for t in study.trials if t.value is not None] + [s["score"]])
        print("trial %4d  %-60s best %.3f  (%.0fs)" % (trial.number, describe(answer), best, time.time() - t0), flush=True)
        return s["score"]

    try:
        study.optimize(objective, n_trials=args.trials, timeout=args.timeout, catch=(RuntimeError,))
    except KeyboardInterrupt:
        print("\nstopped; replaying the best trials so far", flush=True)

    done = [t for t in study.trials if t.value is not None and t.state == optuna.trial.TrialState.COMPLETE]
    if not done:
        for sc in scenarios:
            sc.lab.close()
        sys.exit("no trial finished")
    baseline = next((t for t in done if t.user_attrs.get("baseline")), None)
    top = sorted(done, key=lambda t: t.value, reverse=True)[: max(1, args.top)]
    if baseline and baseline not in top:
        top.append(baseline)

    rows = []
    for t in top:
        held = ask_all(args, scenarios, args.holdout, t.params) if args.holdout else None
        rows.append((t, held))
    for sc in scenarios:
        sc.lab.close()

    def held_score(row):
        return row[1]["score"]["score"] if row[1] and row[1].get("ok") else row[0].value

    rows.sort(key=lambda r: (held_score(r), r[0].value), reverse=True)
    print("\ntrial   train   holdout   (seeds %s, holdout %s, %d days)" % (args.seeds, args.holdout or "-", args.days))
    for t, held in rows:
        tag = "  baseline (the game as it is)" if t.user_attrs.get("baseline") else ""
        print("%5d   %5.3f   %s%s" % (t.number, t.value, describe(held) if held and held.get("ok") else "-", tag))

    # Which knobs moved the score (PED-ANOVA: no extra packages). A knob near 0 did nothing in these ranges, which
    # can mean the rule it feeds is gated by something outside the search space.
    importance = {}
    if len(done) >= 20:
        try:
            importance = optuna.importance.get_param_importances(study, evaluator=optuna.importance.PedAnovaImportanceEvaluator())
            print("\nknob importance (PED-ANOVA over %d trials)" % len(done))
            for name, v in importance.items():
                print("  %-18s %.3f  %s" % (name, v, "#" * int(round(v * 40))))
        except Exception as e:  # importance is a guide, never a reason to lose the result
            print("\n(no knob importance: %s)" % e)

    best, held = rows[0]
    result = {
        "study": args.study,
        "trial": best.number,
        "params": {**FIXED, **best.params},
        "train": {"seeds": args.seeds, "score": best.value, "credits": best.user_attrs.get("credits")},
        "holdout": {"seeds": args.holdout, "score": held["score"]["score"], "max": held["score"]["max"],
                    "targets": held["score"]["targets"]} if held and held.get("ok") else None,
        "days": args.days,
        "targets": os.path.relpath(args.targets, ROOT),
        "also": args.also,
        "space": os.path.relpath(args.space, ROOT),
        "importance": {k: round(v, 4) for k, v in importance.items()},
    }
    best_path = out / f"{args.study}_best.json"
    best_path.write_text(json.dumps(result, indent=2) + "\n")
    print(f"\nbest: trial {best.number}, written to {os.path.relpath(best_path, ROOT)}")
    print("the soak report for the PR:\n  dotnet run --project sim/Skyrunner.Lab -c Release -- run --seeds 1-12 --days %d --knobs %s --targets %s"
          % (args.days, os.path.relpath(best_path, ROOT), os.path.relpath(args.targets, ROOT)))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
