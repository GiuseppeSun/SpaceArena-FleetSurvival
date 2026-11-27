"""Independent 70-decimal-digit SLERP reference for the planar B01 inputs.

For the moving fixture the contact takes place on the side of the capsule.
On [0, 0.01] the signed normal projection grows monotonically from below
-radius to zero. Bound: cos(theta)*(vx-omega*z) - omega*x*sin(theta) > 0
with vx=1300, z=3, |theta|<=pi/6, |x|<=13 and omega<=53/s.
For the stationary fixtures the signed angle decreases monotonically up to
alignment. A tangent has its unique minimum at exact midpoint by symmetry.
"""
import argparse
import csv
from decimal import Decimal as D, getcontext
from pathlib import Path

getcontext().prec = 70
STEP = D("0.02")


def atan_small(x):
    # Half-angle reduction also gives fast convergence for the 60-degree case.
    reduced = x / (1 + (1 + x*x).sqrt())
    term = reduced
    total = term
    for k in range(1, 100):
        term *= -reduced*reduced
        total += term / (2*k + 1)
    return 2*total


def sincos(x):
    sine, cosine = x, D(1)
    s, c = sine, cosine
    for k in range(1, 50):
        s *= -x*x / ((2*k)*(2*k+1))
        c *= -x*x / ((2*k)*(2*k-1))
        sine += s
        cosine += c
    return sine, cosine


def solve(row):
    p, v, start, end = ([D(x) for x in row[k].split()]
                        for k in ("start", "velocity", "center0", "center1"))
    q0, q1 = ([D(x) for x in row[k].split()] for k in ("q0", "q1"))
    t0, t1 = (2*atan_small(q[1]/q[3]) for q in (q0,q1))
    half = D(row["length"])/2-D(row["radius"])
    radius2 = D(row["radius"])**2

    def clearance(t):
        pos = [p[i]+v[i]*t-start[i]-(end[i]-start[i])*t/STEP for i in range(3)]
        sine, cosine = sincos(t0+(t1-t0)*t/STEP)
        axial = max(-half,min(half,pos[0]*sine+pos[2]*cosine))
        return (pos[0]-axial*sine)**2+pos[1]**2+(pos[2]-axial*cosine)**2-radius2

    lo, hi = D(0), STEP/2
    at_minimum = clearance(hi)
    if at_minimum > 0:
        return None
    if at_minimum == 0:
        return hi
    for _ in range(190):
        mid = (lo+hi)/2
        if clearance(mid) <= 0:
            hi = mid
        else:
            lo = mid
    return hi


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("directory", type=Path)
    args = parser.parse_args()
    failures = 0
    with (args.directory/"B01-Geometry.csv").open() as src, (args.directory/"B01-RotationOracle.csv").open("w",newline="") as dst:
        out = csv.writer(dst)
        out.writerow(["case","algorithm","referenceTime","actualTime","absoluteSeconds","positionErrorM","pass"])
        for row in csv.DictReader(src):
            if not row["case"].startswith("rotation"):
                continue
            ref = solve(row)
            actual = D(row["actualTime"]) if row["actualTime"] else None
            dt = abs(ref-actual) if ref is not None and actual is not None else None
            speed = sum(D(x)**2 for x in row["velocity"].split()).sqrt()
            dx = dt*speed if dt is not None else None
            ok = (ref is None and actual is None) or (dt is not None and dt<=D(".00001") and dx<=D(".1"))
            out.writerow([row["case"],row["algorithm"],ref,actual,dt,dx,ok])
            failures += not ok
    return int(bool(failures))


if __name__ == "__main__":
    raise SystemExit(main())
