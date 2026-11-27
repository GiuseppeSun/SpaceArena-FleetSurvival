"""Independently reproduce the benchmark statistics from the Player's raw ticks."""
import argparse
import csv
import itertools
import math
import statistics
from collections import defaultdict
from pathlib import Path


def read(path):
    with path.open(encoding="utf-8-sig", newline="") as src:
        yield from csv.DictReader(src)


def quantile(values, q):
    ordered = sorted(values)
    return ordered[math.ceil(len(values)*q)-1]


def aggregate(directory, raw_name, summary_name, count, warmup):
    summaries = {row["scenario"]:row for row in read(directory/summary_name)}
    output = []
    seen = set()
    for scenario_id, group in itertools.groupby(read(directory/raw_name), lambda r:r["scenario"]):
        assert scenario_id not in seen, scenario_id
        seen.add(scenario_id)
        rows = list(group)
        summary = summaries[scenario_id]
        n = int(summary["shots"])
        assert len(rows) == count
        times = [float(row["totalMs"]) for row in rows]
        for k, value in (("p50",quantile(times,.5)),("p95",quantile(times,.95)),("p99",quantile(times,.99)),
                         ("max",max(times)),("mean",statistics.fmean(times))):
            assert math.isclose(value,float(summary[k]),abs_tol=1e-9), (scenario_id,k)
        hits = 0
        for i,row in enumerate(rows):
            finished = sum(int(row[k]) for k in ("hits","blocked","ttl","boundary"))
            assert int(row["tick"]) == warmup+i+1
            assert int(row["activeBefore"]) == n
            assert int(row["activeAfter"]) == n-finished == int(row["created"])-int(row["finished"])
            assert int(row["created"]) == n+int(row["refills"])
            assert int(row["rawCandidates"]) >= int(row["candidates"]) >= int(row["exact"])
            assert float(row["totalMs"]) > 0
            hits += int(row["hits"])
        assert hits > 0 and sum(int(row["ttl"]) for row in rows)>0, scenario_id
        assert hits == int(summary["hits"])
        assert sum(int(row["allocBytes"]) for row in rows) == int(summary["allocBytes"])
        output.append(dict(summary,
            minActive=min(int(row["activeBefore"]) for row in rows),
            maxActive=max(int(row["activeBefore"]) for row in rows),
            endActive=int(rows[-1]["activeAfter"]),
            exits=sum(int(row["boundary"]) for row in rows),
            blocked=sum(int(row["blocked"]) for row in rows),
            ttl=sum(int(row["ttl"]) for row in rows),
            managedMin=min(int(row["managedBytes"]) for row in rows),
            managedMax=max(int(row["managedBytes"]) for row in rows),
            unityUsedMin=min(int(row["unityUsed"]) for row in rows),
            unityUsedMax=max(int(row["unityUsed"]) for row in rows),
            unityReservedMax=max(int(row["unityReserved"]) for row in rows),
            rawPerTick=statistics.fmean(int(row["rawCandidates"]) for row in rows),
            traverseMs=statistics.fmean(float(row["traversalMs"]) for row in rows),
            generatorMs=statistics.fmean(float(row["generatorMs"]) for row in rows)))
    assert seen == set(summaries)
    return output


def main():
    parser=argparse.ArgumentParser()
    parser.add_argument("directory",type=Path)
    args=parser.parse_args()
    directory=args.directory
    calibration=aggregate(directory,"B02-CalibrationTicks.csv","B02-GridCalibrationSummary.csv",1000,200)
    results=aggregate(directory,"B02-RawTicks.csv","B02-BenchmarkSummary.csv",1000,200)
    long=aggregate(directory,"B03-LongRun.csv","B03-LongRunSummary.csv",15000,200)
    assert len(calibration)==20 and len(results)==144 and len(long)==1
    expected=set(itertools.product(("Exhaustive","Grid"),(10,100,300),(100,1000,5000,10000),
                                   ("False","True"),(41,42,43)))
    assert {(r["algorithm"],int(r["ships"]),int(r["shots"]),r["dense"],int(r["seed"])) for r in results}==expected
    cell=int((directory/"SelectedCell.txt").read_text())
    assert all(int(r["cell"])==cell for r in results if r["algorithm"]=="Grid")
    for name in ("B02-GridCalibrationCorrectnessComparison.csv","B02-BenchmarkCorrectnessComparison.csv"):
        assert all(int(r["differences"])==0 and int(r["ticks"])==1200 for r in read(directory/name))
    # Compare all measured hashes independently of the summary hashes.
    for name in ("B02-CalibrationTicks.csv","B02-RawTicks.csv"):
        reference=None
        for identifier,group in itertools.groupby(read(directory/name),lambda r:r["scenario"]):
            sequence=[row["eventHash"] for row in group]
            if "Exhaustive" in identifier: reference=sequence
            else: assert sequence==reference,identifier
    for filename,table in (("B02-Verified.csv",results),("B03-LongRunVerified.csv",long)):
        with (directory/filename).open("w",newline="") as dst:
            writer=csv.DictWriter(dst,fieldnames=list(table[0]))
            writer.writeheader()
            writer.writerows(table)
    confirmation=list(read(directory/"B03-PresentationComparison.csv"))
    assert len(confirmation)==24
    assert all(float(r["wallSeconds"])>=60 and int(r["differences"])==0 for r in confirmation)
    assert all(int(r["commonTicks"])>=3500 for r in confirmation if r["visible"]=="True")
    for identifier,group in itertools.groupby(read(directory/"B03-Frames.csv"),lambda r:r["scenario"]):
        values=[float(r["frameMs"]) for r in group]
        row=next(r for r in confirmation if r["scenario"]==identifier)
        assert len(values)==int(row["frames"])
        assert math.isclose(quantile(values,.95),float(row["p95FrameMs"]),abs_tol=1e-8)
        assert math.isclose(quantile(values,.99),float(row["p99FrameMs"]),abs_tol=1e-8)
    for identifier, group in itertools.groupby(read(directory/"B03-WindowTicks.csv"),lambda r:r["scenario"]):
        values=[float(r["totalMs"]) for r in group]
        row=next(r for r in confirmation if r["scenario"]==identifier)
        assert len(values)==int(row["steps"])
        assert math.isclose(quantile(values,.95),float(row["tickP95"]),abs_tol=1e-8)
    audit=list(read(directory/"HitAccuracy.csv"))
    assert len(audit) in (8,78)
    b02={(r["ships"],r["shots"],r["dense"],r["seed"],r["algorithm"]):r for r in results}
    audit_keys=set()
    for r in audit:
        key=(r["ships"],r["shots"],r["dense"],r["seed"])
        assert (r["profile"],key) not in audit_keys
        audit_keys.add((r["profile"],key))
        valid=int(r["referenceHits"])
        assert valid>0 and math.isclose(float(r["missRate"]),int(r["unmatchedValidHit"])/valid)
        assert int(r["pairs"])>=valid and float(r["missRate"])<=.005
        for column in ("missingContact","spuriousContact","wrongFirstObject","unmatchedValidHit","timeOverLimit","positionOverLimit","reasonChanges"):
            assert int(r[column])==0, (r["profile"],key,column,r[column])
        assert float(r["maxTimeErrorS"]) <= .00001 and float(r["maxPositionErrorM"]) <= .1
        if r["profile"]=="B02":
            assert valid==int(b02[key+("Exhaustive",)]["hits"])
            assert int(r["gridHits"])==int(b02[key+("Grid",)]["hits"])
        else:
            assert r["profile"]=="world-range" and key[:2]==("300","10000")
            assert float(r["minWorldBirthSpeed"])==500 and float(r["maxWorldBirthSpeed"])==10000
    expected_b02=2 if len(audit)==8 else 72
    assert sum(1 for r in audit if r["profile"]=="B02")==expected_b02
    if expected_b02==2:
        assert {k for name,k in audit_keys if name=="B02"}=={("300","10000",d,"41") for d in ("True","False")}
    print(f"Verified 20 calibration runs, 144 matrix runs, 15000 long-run ticks, 24 window runs and {len(audit)} paired accuracy profiles.")


if __name__=="__main__":
    main()
