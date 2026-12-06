"""Prepare private terrain fixtures, retrain the local model and run V2 comparisons."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys

HERE = Path(__file__).resolve().parent
# The suffixes pin the source payloads. Keep training deposits out of evaluation.
TERRAIN = {
    "01": "ore-spike-01-009be278dd8873e4",
    "02": "ore-spike-02-39f94e73bb772178",
    "03": "ore-spike-03-08547bdff02f1b64",
    "07": "ore-spike-07-intact-c85ba830788f798a",
    "08": "ore-spike-08-in-game-test-809d1a108dd4f00b",
}
# cache, product, center x/y, destination x/y, depth, landscaping scale
IRON = "07.bin Product_IronOre 1464 1768 1424 1616"
CASES = {
    "nh30": f"{IRON} 30 1",
    "nh20": f"{IRON} 20 1",
    "dt30": "01.bin Product_IronOre 3236 1188 3376 1152 30 1",
    "nh30-low": f"{IRON} 30 0.25",
    "nh30-high": f"{IRON} 30 4",
    "cu20": "03.bin Product_CopperOre 3748 1312 3892 1304 20 1",
    "cluster": None,  # Full qualified access replay with an independent oracle.
}
MODES = ("ordinary", "geometry", "neural")


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def parse(text):
    line, = (line for line in text.splitlines() if line.startswith("mode="))
    return dict(word.split("=", 1) for word in line.split() if "=" in word)


def compare(rows, hybrid=False):
    """Quality is defined only for materialized, in-budget pairs at the same scale."""
    base = rows[0]
    modes = (*MODES, "hybrid") if hybrid else MODES
    for mode, row in zip(modes, rows, strict=True):
        if (row["mode"] != mode or row["budgetSeconds"] != "60"
                or row["scale"] != base["scale"]):
            raise ValueError("Mismatched trial settings")
        if mode == "hybrid":
            check_hybrid(row, rows[:-1])
        if row["success"] != "True":
            continue
        if float(row.get("bestMs", row["elapsedMs"])) > 60000 or row["hash"] == "none":
            raise ValueError("Invalid successful result")
        if base["success"] == "True":
            row["matchesOrdinary"] = row["hash"] == base["hash"]
            row["secondsSaved"] = round((float(base["elapsedMs"]) - float(row["elapsedMs"])) / 1000, 3)
            if float(base["cost"]) > 0:
                row["costDeltaPercent"] = round(100 * (float(row["cost"]) / float(base["cost"]) - 1), 3)


def check_hybrid(row, controls):
    """Check the anytime result against each pass, including interrupted refinements."""
    accepted = []
    end = 0
    for phase, deadline in (("narrow", 15000), ("neural", 39000), ("ordinary", 60000)):
        if phase + "EndMs" in row:
            finish = float(row[phase + "EndMs"])
            if not end <= finish <= float(row["elapsedMs"]):
                raise ValueError(f"Invalid shared clock for {phase}")
            end = finish
        if accepted and phase + "Limit" in row:
            if float(row[phase + "Limit"]) != min(cost for cost, _, _ in accepted):
                raise ValueError(f"Lost incumbent before {phase}")
        if row[phase + "Status"] == "feasible":
            cost = float(row[phase + "Cost"])
            if phase + "EndMs" not in row or end > deadline or not 0 <= cost <= float(row[phase + "Limit"]):
                raise ValueError(f"Invalid {phase} result")
            accepted.append((cost, end, phase))
    if bool(accepted) != (row["success"] == "True"):
        raise ValueError("Inconsistent hybrid outcome")
    if not accepted:
        return
    first = (float(row["firstCost"]), float(row["firstMs"]), row["firstSource"])
    final = (float(row["cost"]), float(row["bestMs"]), row["source"])
    if first != accepted[0] or final != min(accepted, key=lambda attempt: attempt[0]):
        raise ValueError("First or cheapest feasible plan was lost")
    if final[1] > float(row["elapsedMs"]) or row["firstHash"] == "none":
        raise ValueError("Invalid hybrid timing or plan identity")
    row["underTenSeconds"] = first[1] < 10000
    early = [candidate for candidate in accepted if candidate[1] < 10000]
    if early:
        row["costByTenSeconds"], row["readyMsByTenSeconds"], row["sourceByTenSeconds"] = min(
            early, key=lambda candidate: candidate[0])
    # Never pass a control result into the solver. If V2 timed out, name
    # the alternative explicitly instead of implying a comparison with V2.
    valid = [c for c in controls if c["success"] == "True"]
    if valid:
        ref = valid[0] if valid[0]["mode"] == "ordinary" else min(valid, key=lambda c: float(c["cost"]))
        row["referenceMode"] = ref["mode"]
        cost = float(ref["cost"])
        if cost > 0:
            row["firstDeltaPercent"] = round(100 * (first[0] / cost - 1), 3)
            row["finalDeltaPercent"] = round(100 * (final[0] / cost - 1), 3)
            row["meetsBothTargets"] = row["underTenSeconds"] and first[0] <= 1.25 * cost
            row["withinToleranceByTenSeconds"] = any(r[0] <= 1.25 * cost for r in early)
            within = [r for r in accepted if r[0] <= 1.25 * cost]
            row["firstWithinToleranceMs"] = within[0][1] if within else None
        row["firstSecondsSaved"] = round((float(ref["elapsedMs"]) - first[1]) / 1000, 3)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("runner", "dll", "managed", "lab", "output"):
        parser.add_argument(name, type=Path)
    parser.add_argument("--prepare", action="store_true", help="Extract the five mining captures")
    parser.add_argument("--train", action="store_true", help="Train a separate model in the output directory")
    parser.add_argument("--cases", nargs="*", choices=CASES, default=list(CASES))
    parser.add_argument("--smoke", action="store_true", help="Require a finite deep proposal within a short run")
    parser.add_argument("--summarize", action="store_true", help="Read existing logs without rerunning trials")
    parser.add_argument("--hybrid", action="store_true", help="Include narrow, neural and unmasked refinement")
    parser.add_argument("--controls", type=Path, help="Reuse the three control rows from a previous results.json")
    parser.add_argument("--padding", type=int, default=3, choices=range(9))
    args = parser.parse_args()
    if args.summarize and (args.smoke or args.train or args.prepare):
        parser.error("--summarize only reads completed trials")
    if args.controls and not args.hybrid:
        parser.error("--controls requires --hybrid")
    if args.hybrid and (args.padding < 2 or args.smoke):
        parser.error("Hybrid trials need at least two refinement cells and the full budget")
    out = args.output.resolve()
    out.mkdir(exist_ok=True, parents=True)
    # Managed game dependencies use APIs missing from the desktop CLR.
    runtime = out / "corpus.runtimeconfig.json"
    runtime.write_text(json.dumps({"runtimeOptions": {"tfm": "net8.0", "framework": {
        "name": "Microsoft.NETCore.App", "version": "8.0.0"}}}), encoding="ascii")
    inbox = args.lab / "inbox"
    model = HERE / "deep-band-cost.model"

    def run(action, *params):
        cmd = ["dotnet", "exec", "--runtimeconfig", runtime, args.runner, action,
               args.dll, args.managed, *map(str, params)]
        with subprocess.Popen(cmd, stdout=subprocess.PIPE, text=True, encoding="utf-8",
                              errors="replace", env={**os.environ, "DOTNET_TieredPGO": "1"}) as child:
            lines = []
            for line in child.stdout:
                lines.append(line)
                if line.startswith("candidate="):
                    print(line.rstrip(), flush=True)
            if child.wait():
                raise subprocess.CalledProcessError(child.returncode, cmd)
        text = "".join(lines)
        print(text.splitlines()[-1], flush=True)
        return text

    if args.prepare:
        for key, name in TERRAIN.items():
            source = inbox / (name + ".atd-access-case")
            manifest = json.loads((source / "manifest.json").read_text(encoding="utf-8-sig"))
            if not manifest["payloadSha256"].startswith(name.split("-")[-1]):
                raise ValueError(f"Unexpected capture for {name}")
            run("mining-terrain", source, out / f"{key}.bin")
    if args.train:
        samples = []
        for key, name in [("08", "coal"), ("02", "quartz"), (None, "copper")]:
            if key:
                source = out / (name + ".mine")
                source.write_text(f"{key}.bin\n", encoding="ascii")
            else:
                source = inbox / "access-02-copper-climb-53e102539004ad44.atd-access-case"
            samples.append(out / (name + ".csv"))
            run("neural-samples", source, samples[-1])
        model = out / "expanded.model"
        subprocess.run([sys.executable, HERE / "train_band_cost.py", model, *samples], check=True)

    report = {"model": digest(model), "assembly": digest(args.dll), "padding": args.padding, "cases": {}}
    modes = (*MODES, "hybrid") if args.hybrid else MODES
    if args.controls:
        controls = json.loads(args.controls.read_text(encoding="utf-8"))
        if controls["model"] != report["model"] or controls["padding"] != args.padding:
            raise ValueError("Control model or padding differs")
        report["controlAssembly"] = controls["assembly"]
        modes = ("hybrid",)
    for case in args.cases:
        spec = CASES[case]
        if spec:
            source = out / f"{case}.mine"
            if args.summarize:
                if source.read_text(encoding="utf-8-sig").strip() != spec:
                    raise ValueError(f"Changed recipe for {case}")
            else:
                source.write_text(spec + "\n", encoding="ascii")
        else:
            source = args.lab / "corpus/cases/access-01-cluster2-a0e7cf9164a1f694.atd-access-case"
        print(case, flush=True)
        if args.smoke:
            row = parse(run("neural-experiment", source, 6, model, "neural", args.padding))
            if row["source"] == "ordinary" or row["estimate"] == "Infinity":
                raise RuntimeError(f"No guided proposal for {case}")
            continue
        rows = []
        if args.controls:
            control = controls["cases"][case]
            if control["recipe"] != spec:
                raise ValueError(f"Different control recipe for {case}")
            rows.extend(control["results"][:len(MODES)])
        for mode in modes:
            log = out / f"run-{case}-{mode}.log"
            if args.summarize:
                text = log.read_text(encoding="utf-8-sig")
            else:
                text = run("neural-experiment", source, 60, model, mode, args.padding)
                log.write_text(text, encoding="utf-8")
            row = parse(text)
            if ("sha256=" + report["assembly"] not in text
                    or int(row.get("padding", args.padding)) != args.padding):
                raise ValueError(f"Mismatched binary or padding for {log}")
            rows.append(row)
        compare(rows, args.hybrid)
        report["cases"][case] = {"recipe": spec, "results": rows}
        filename = "hybrid-results.json" if args.hybrid else "results.json"
        (out / filename).write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
