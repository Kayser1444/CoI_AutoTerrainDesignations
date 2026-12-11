"""Extract ATD benchmark results from one or more game logs."""
import csv
import re
import sys
from pathlib import Path


def fields(line):
    return dict(re.findall(r"(\w+)=([^\s]+)", line))


def records(path):
    case = {}
    timings = {}
    coverage = {}
    budget = 30
    for line in Path(path).read_text(encoding="utf-8-sig", errors="replace").splitlines():
        if " -> Lab start " in line:
            case = {"tag": line.split("Lab start ")[1].split()[0], **fields(line)}
            mode = case["mode"]
            if mode not in ("edit", "view"):
                budget = int(mode[2:]) if mode.startswith("ms") else 30
            case.setdefault("budgetMs", budget)
            timings = {}
        elif " ~Mai: atd_farmland_probe_show true" in line and case:
            case = {**case, "tag": case["tag"] + "-reopen"}
        elif "Loading save file " in line:
            case = {}
            coverage = {}
        elif "[ATD] Terrain bench " in line:
            timings = fields(line)
        elif "[ATD] Lab done " in line:
            tag = line.split("Lab done ")[1].split()[0]
            if tag != case.get("tag"):
                raise ValueError(f"Unexpected completion {tag}")
            data = fields(line)
            # Only isolated material controls sample a single fill origin.
            if case["shape"] not in ("dump", "steep", "tower", "towers", "tower-steep"):
                data.pop("h", None)
                data.pop("slope", None)
            if case["mode"] != "plain" and not timings:
                raise ValueError(f"Missing timings for {tag}")
            for key in ("cuts", "fills", "shared", "warnings"):
                if key in timings and data[key] != timings[key]:
                    raise ValueError(f"Inconsistent {key} for {tag}")
            coverage = data
            yield {**case, **timings, **coverage}
            timings = {}
        elif "[ATD] Terrain reuse " in line and case:
            yield {**case, **fields(line), **coverage, "mode": "reuse"}
        elif "Terrain disturbance visibility: layers=None baseline=False" in line and case.get("view") == "none":
            yield {**case, **coverage, "mode": "hidden"}


def visible(row):
    """Derive displayed stripe counts from the published disjoint groups."""
    view = row["view"]
    both = view == "both"
    overlap = int(row["shared"]) if both else 0
    row["cutStripes"] = int(row["cuts"]) - overlap if both or view in ("cut", "baseline", "posts") else 0
    row["fillStripes"] = int(row["fills"]) - overlap if both or view == "fill" else 0
    row["checks"] = overlap
    row["redChecks"] = int(row["warnings"]) if both else 0
    return row


if __name__ == "__main__":
    rows = [visible(row) for path in sys.argv[1:] for row in records(path)]
    columns = list(dict.fromkeys(k for row in rows for k in row))
    writer = csv.DictWriter(sys.stdout, columns, lineterminator="\n")
    writer.writeheader()
    writer.writerows(rows)
