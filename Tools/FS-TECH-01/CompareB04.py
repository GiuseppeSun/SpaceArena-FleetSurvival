import argparse
import json
from pathlib import Path

from SummarizeB04 import rows, summarize


SETTINGS = (
    "scenario", "cpu", "gpu", "graphicsApi", "driver", "os", "unity", "quality", "pipeline",
    "width", "height", "msaa", "vSync", "frameLimit", "ships", "mounts", "firstStep", "finalStep",
    "fixedStepMs", "cellMetres", "seed", "cameraPosition", "cameraRotation", "arenaRadius",
    "renderScale", "dense", "replenish", "visible", "development",
)
WORKLOAD = ("step", "fired", "finished", "active", "ships", "mounts", "hits", "blocks", "lost", "replaced",
            "contacts", "raw", "exact")


def verify(before_path, after_path):
    before, after = [json.loads((path / "run.json").read_text()) for path in (before_path, after_path)]
    settings = [key for key in SETTINGS if before[key] != after[key]]
    if settings:
        raise ValueError(f"Inconsistent run settings: {', '.join(settings)}")

    original, candidate = [rows(path / "ticks.csv") for path in (before_path, after_path)]
    if len(original) != len(candidate):
        raise ValueError("Different number of ticks")
    for old, new in zip(original, candidate):
        changes = [f"{key}={old[key]}/{new[key]}" for key in WORKLOAD if old[key] != new[key]]
        if changes:
            raise ValueError(f"Combat counters differ at step {old['step']}: {', '.join(changes)}")

    old_file, new_file = (path / "audit.csv" for path in (before_path, after_path))
    if not old_file.exists() and not new_file.exists():
        return "counters"
    original, candidate = rows(old_file), rows(new_file)
    if len(original) != len(candidate) or len(original) != before["finalStep"]:
        raise ValueError("Unexpected audit length")
    for old, new in zip(original, candidate):
        if old != new:
            raise ValueError(f"Combat digest differs at step {old['step']}: {old} vs {new}")
    return "counters, projectile events, and bitwise checkpoints"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("before", type=Path)
    parser.add_argument("after", type=Path)
    args = parser.parse_args()
    equality = verify(args.before, args.after)
    before, after = map(summarize, (args.before, args.after))
    print(f"Load-{before['ships']}, seed {before['seed']}: {equality} match")
    for key in ("fps", "tempo_pct", "frame_ms_p50_p95_p99", "tick_ms_p50_p95_p99"):
        old, new = before[key], after[key]
        if isinstance(old, list):
            delta = [round(100 * (b / a - 1), 2) for a, b in zip(old, new)]
        else:
            delta = round(100 * (new / old - 1), 2)
        print(f"{key}: {old} -> {new} ({delta}%)")


if __name__ == "__main__":
    main()
