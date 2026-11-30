import argparse
import csv
import json
import math
import statistics
from pathlib import Path


def rows(path):
    with path.open(encoding="utf-8-sig", newline="") as file:
        return list(csv.DictReader(file, skipinitialspace=True))


def percentile(values, p):
    ordered = sorted(values)
    return ordered[math.ceil(p * len(ordered)) - 1]


def percentiles(values):
    return [round(percentile(values, p), 4) for p in (0.50, 0.95, 0.99)]


def utilization(directory, wall_seconds):
    samples = rows(directory / "cpu.csv")
    cpu = []
    # Exclude startup and exit/CSV writes. The Player's clock starts after scene initialization.
    for first, last in zip(samples, samples[1:]):
        start, end = float(first["elapsed_s"]), float(last["elapsed_s"])
        if start >= 10 and end <= wall_seconds:
            used = float(last["player_cpu_s"]) - float(first["player_cpu_s"])
            cpu.append(100 * used / (end - start) / int(last["logical_cpus"]))

    gpu_file = directory / "gpu-system.csv"
    gpu = []
    if gpu_file.exists() and gpu_file.stat().st_size:
        for index, sample in enumerate(rows(gpu_file)):
            elapsed = float(sample.get("elapsed_s", index))
            value = sample.get("utilization.gpu [%]", "").strip()
            if 10 <= elapsed <= wall_seconds and value.isdecimal():
                gpu.append(int(value))
    return {
        "cpu_average_pct": round(statistics.mean(cpu), 2) if cpu else None,
        "cpu_samples": len(cpu),
        "gpu_average_pct": round(statistics.mean(gpu), 2) if gpu else None,
        "gpu_samples": len(gpu),
    }


def summarize(directory):
    meta = json.loads((directory / "run.json").read_text(encoding="utf-8-sig"))
    frames, ticks, mem = (rows(directory / f"{name}.csv") for name in ("frames", "ticks", "memory"))
    if meta["status"] != "complete" or meta["errors"] or len(ticks) != meta["lastStep"]:
        raise ValueError(f"Incomplete or inconsistent result at {directory}")
    hz = meta["clockFrequency"]
    ms = 1000 / hz
    wall = meta["wallTicks"] / hz
    fixed_step = meta["fixedStepMs"] / 1000
    delta = [int(b["wall"]) - int(a["wall"]) for a, b in zip(frames, frames[1:])]
    mean = lambda name: statistics.mean(int(row[name]) for row in ticks)
    last = ticks[-1]
    data = {
        "ships": meta["ships"],
        "seed": meta["seed"],
        "ticks": len(ticks),
        "frames": len(delta),
        "wall_s": round(wall, 3),
        "fps": round(len(delta) / wall, 2),
        "frame_ms_p50_p95_p99": percentiles([v * ms for v in delta]),
        "tick_ms_p50_p95_p99": percentiles([int(row["total"]) * ms for row in ticks]),
        "tempo_pct": round(100 * len(ticks) * fixed_step / wall, 2),
        "limited_frames_pct": round(100 * meta["limitedFrames"] / len(delta), 2),
        "presentation_ms_per_frame": round(sum(int(row["presentation"]) for row in frames) * ms / len(delta), 4),
        "phase_ms_per_tick": {
            phase: round(mean(phase) * ms, 4)
            for phase in ("total", "ai", "weapons", "ballistics", "grid", "traverse", "broad", "narrow", "replenish")
        },
        "projectiles_avg": round(mean("active"), 1),
        "projectiles_peak": max(int(row["active"]) for row in ticks),
        "broad_raw_total": sum(int(row["raw"]) for row in ticks),
        "narrow_exact_total": sum(int(row["exact"]) for row in ticks),
        "active_physics_contacts_peak": max(int(row["contacts"]) for row in ticks),
        "outcome": {column: int(last[column]) for column in ("fired", "hits", "blocks", "lost", "replaced")},
        "peak_private_mib": round(max(int(row["private"]) for row in mem) / 2**20, 2),
        "peak_managed_mib": round(max(int(row["managed_used"]) for row in mem) / 2**20, 2),
        "gc": [int(mem[-1][f"gc{i}"]) - int(mem[0][f"gc{i}"]) for i in range(3)],
        **utilization(directory, wall),
    }
    alloc = mem[-1].get("main_thread_allocated")
    if alloc is not None and int(alloc) > int(mem[0]["main_thread_allocated"]):
        allocated = int(alloc) - int(mem[0]["main_thread_allocated"])
        data["main_thread_alloc_mib_per_s"] = round(allocated / (wall * 2**20), 4)
        data["main_thread_alloc_mib_per_1000_ticks"] = round(allocated / (len(ticks) * 2**20) * 1000, 4)

    gpu_timing = directory / "gpu.csv"
    if gpu_timing.exists():
        data["gpu_ms_p50_p95_p99"] = percentiles([float(row["gpu_ms"]) for row in rows(gpu_timing)])
    profile = directory / "profile.csv"
    if profile.exists():
        data["profile_ms_per_tick"] = {
            row["section"]: round(int(row["clock_ticks"]) * ms / len(ticks), 4) for row in rows(profile)
        }
    allocations = directory / "allocations.csv"
    if allocations.exists():
        sample = rows(allocations)[0]
        data["development_gc_mib_per_1000_ticks"] = round(int(sample["bytes"]) * 1000 / (len(ticks) * 2**20), 4)
        data["development_gc_kib_per_frame"] = round(int(sample["bytes"]) / (int(sample["frames"]) * 2**10), 4)
    return data


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("directories", type=Path, nargs="+")
    args = parser.parse_args()
    data = {}
    for directory in args.directories:
        runs = [directory] if (directory / "run.json").exists() else sorted(directory.glob("Load-*"))
        for run in runs:
            if (run / "run.json").exists():
                data[str(run)] = summarize(run)
    print(json.dumps(data, indent=2))


if __name__ == "__main__":
    main()
