"""Recalculate the multicore binary results from the CSV files beside this script."""
import csv
from pathlib import Path
from statistics import geometric_mean, median


def read(name):
    with Path(__file__).with_name(name + ".csv").open() as f:
        rows = list(csv.DictReader(f))
    assert all(row["verdict"] == "s VERIFIED" for row in rows)
    return rows


def summarize(name, phase):
    rows = read(name)
    cases = sorted({row["proof"] for row in rows})
    assert len(cases) == 9 and len(rows) == 72
    print(name)
    for metric in ("wall_s", phase, "cpu_s", "peak_MiB"):
        ratios = []
        wins = 0
        for case in cases:
            pairs = {}
            for row in rows:
                if row["proof"] == case:
                    baseline = row["build"] == "original"
                    pairs.setdefault(row["pair"], {})[baseline] = float(row[metric])
            assert len(pairs) == 4
            before = median(p[True] for p in pairs.values())
            after = median(p[False] for p in pairs.values())
            if metric == "wall_s":
                print(f"  {case}  {before:.4f} -> {after:.4f} seconds")
            ratios.append(after / before)
            wins += sum(p[False] < p[True] for p in pairs.values())
        print(f"{metric} reduction {1 - geometric_mean(ratios):.1%}, lower in {wins}/36 pairs")


def sweep():
    rows = read("threads")
    cases = sorted({r["case"] for r in rows})
    assert len(cases) == 9 and len(rows) == 405
    for metric in ("wall_s", "rss_MiB"):
        def value(case, size):
            runs = [float(r[metric]) for r in rows if r["case"] == case
                    and r["threads"] == "8" and r["batch_MiB"] == size]
            assert len(runs) == 3
            return median(runs)
        change = geometric_mean(value(c, "128") / value(c, "64") for c in cases) - 1
        print(f"128 vs 64 MiB, eight threads, {metric} change {change:+.1%}")


if __name__ == "__main__":
    sweep()
    summarize("varint", "parse_s")
    summarize("propagate", "check_s")
