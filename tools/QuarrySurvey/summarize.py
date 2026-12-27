"""Summarize complete QuarrySurvey --matched JSONL batches using Python 3."""
import json
from collections import Counter
from statistics import median
import sys

ARMS = ("Minimal", "Supplied", "Considered")
SITES = ("thuins-old-quarry", "ktt-old-quarry")


def load(path):
    rows = {}
    with open(path, encoding="utf-8") as source:
        for line in source:
            row = json.loads(line)
            key = row["seed"], row["site"], row["arm"]
            if key in rows or key[1] not in SITES or key[2] not in ARMS:
                raise ValueError(f"Unexpected or duplicate entry {key}")
            rows[key] = row
    seeds = sorted({key[0] for key in rows})
    if not seeds or len(rows) != len(seeds) * len(SITES) * len(ARMS):
        raise ValueError("Incomplete batch, expected six records per seed")
    return seeds, rows


def summary(trips):
    if not trips:
        return {"trips": 0}
    totals = {k: sum(t[k] for t in trips) for k in (
        "sent", "arrived", "missingAtDue", "returned", "noReturn", "wipedOut",
        "wounded", "fights", "retreats", "treasure", "tavern", "bait", "unlocked")}
    totals.update({k: sum(len(t[k]) for t in trips) for k in (
        "confirmed", "missing", "deadAtDue", "deaths", "stranded", "captive")})
    return dict(trips=len(trips), **totals,
                overdueTrips=sum(t["missingAtDue"] > 0 for t in trips),
                noReturnAtDue=sum(t["arrived"] == 0 for t in trips),
                lateReturns=totals["returned"] - totals["arrived"],
                unresolved=sum(len(set(t["missing"]) - set(t["deaths"])) for t in trips),
                tripsWithFights=sum(t["fights"] > 0 for t in trips),
                tavernOver500=sum(t["tavern"] > 500 for t in trips),
                medians={k: median(t[k] for t in trips) for k in (
                    "treasure", "tavern", "rooms", "passages", "turns")},
                tools=Counter(action for t in trips for action in t["tools"]),
                deathSeeds=[t["seed"] for t in trips if t["deaths"]],
                missingSeeds=[t["seed"] for t in trips if t["missing"]],
                noReturnSeeds=[t["seed"] for t in trips if t["noReturn"]])


def compare(path):
    seeds, rows = load(path)
    result = {"seeds": seeds}
    for site in SITES:
        matched = []
        for seed in seeds:
            group = [rows[seed, site, arm] for arm in ARMS]
            if any("skipped" in row for row in group):
                continue
            if len({(row["departure"], row["dueTick"], row["sent"]) for row in group}) != 1:
                continue
            if set(group[0]["ids"]) != set(group[1]["ids"]):
                continue
            matched.append(seed)
        result[site] = {"matchedSeeds": matched}
        for arm in ARMS:
            records = [rows[seed, site, arm] for seed in seeds]
            pairs = [rows[seed, site, arm] for seed in matched]
            result[site][arm] = {
                "skipped": {t["seed"]: t["skipped"] for t in records if "skipped" in t},
                "all": summary([t for t in records if "skipped" not in t]),
                "matched": summary(pairs),
                "matchedFour": summary([t for t in pairs if t["sent"] == 4]),
            }
    return result


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit("Usage: python3 tools/QuarrySurvey/summarize.py BATCH.jsonl")
    print(json.dumps(compare(sys.argv[1]), indent=2))
