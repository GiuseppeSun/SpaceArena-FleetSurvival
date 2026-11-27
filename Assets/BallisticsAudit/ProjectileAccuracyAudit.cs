using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using Unity.Mathematics;
using Random = System.Random;

namespace FleetSurvival.BallisticsAudit
{
    // Offline comparison. The optimized run receives the reference births and
    // the very same target snapshots, even if a projectile retires on a different tick.
    public static class ProjectileAccuracyAudit
    {
        const int Warmup = 200, Measured = 1000;
        const string DirectoryName = "TestResults/FS-P0-04";
        static string Number(double x) => x.ToString("R", CultureInfo.InvariantCulture);

        sealed class Comparison
        {
            readonly Dictionary<long, FlightEnd> waitingForGrid = new();
            readonly Dictionary<long, FlightEnd> waitingForReference = new();
            public long MatchedFlights, ReferenceHits, GridHits, Missing, Spurious, WrongObject;
            public long UnmatchedReferenceTarget, SameContact, TimeOutside, PositionOutside, EndReasonChanges;
            public double MaxTime, MaxPosition;

            public void Accept(ProjectileRun reference, ProjectileRun grid)
            {
                for (int i = 0; i < reference.EventCount; i++)
                {
                    var e = reference.Events[i];
                    if (waitingForReference.TryGetValue(e.Shot.Id.Value, out var other))
                    {
                        waitingForReference.Remove(e.Shot.Id.Value);
                        Compare(e, other);
                    }
                    else waitingForGrid.Add(e.Shot.Id.Value, e);
                }
                for (int i = 0; i < grid.EventCount; i++)
                {
                    var e = grid.Events[i];
                    if (waitingForGrid.TryGetValue(e.Shot.Id.Value, out var other))
                    {
                        waitingForGrid.Remove(e.Shot.Id.Value);
                        Compare(other, e);
                    }
                    else waitingForReference.Add(e.Shot.Id.Value, e);
                }
            }

            public void Compare(in FlightEnd a, in FlightEnd b)
            {
                if (a.Tick <= Warmup || a.Tick > Warmup + Measured) return;
                MatchedFlights++;
                bool aHit = a.Reason == EndReason.Hit, bHit = b.Reason == EndReason.Hit;
                bool aContact = aHit || a.Reason == EndReason.Obstacle;
                bool bContact = bHit || b.Reason == EndReason.Obstacle;
                if (aHit) ReferenceHits++;
                if (bHit) GridHits++;
                if (aHit && !bContact) Missing++;
                if (bHit && !aContact) Spurious++;
                if (a.Reason != b.Reason) EndReasonChanges++;
                bool sameObject = aContact && bContact && a.Reason == b.Reason && a.Target == b.Target;
                if (aContact && bContact && !sameObject) WrongObject++;
                // Conservative policy numerator also counts a valid reference hit
                // that was replaced by a different first object.
                if (aHit && !sameObject) UnmatchedReferenceTarget++;
                if (!sameObject) return;
                SameContact++;
                double dt = Math.Abs((a.Tick - b.Tick) * ContinuousContact.Step + (a.Time - b.Time));
                double dx = math.distance(a.Shot.Position, b.Shot.Position);
                MaxTime = Math.Max(MaxTime, dt);
                MaxPosition = Math.Max(MaxPosition, dx);
                if (dt > .00001) TimeOutside++;
                if (dx > .1) PositionOutside++;
            }

            public void CheckDrained()
            {
                if (waitingForGrid.Count != 0 || waitingForReference.Count != 0)
                    throw new InvalidDataException("Unpaired projectile IDs after draining both runs.");
            }
        }

        sealed class Timing
        {
            readonly double[] samples = new double[Measured];
            public long Allocations;
            public void Advance(ProjectileRun run, Body[] bodies, int count, int index)
            {
                long start = GC.GetAllocatedBytesForCurrentThread();
                run.Advance(bodies, count);
                long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
                if (index < 0 || index >= Measured) return;
                samples[index] = run.Metrics.Milliseconds;
                Allocations += bytes;
            }
            public double P95() { Array.Sort(samples); return samples[949]; }
        }

        // Deterministic examples validate the reporter, independently of flight simulation.
        static void ValidateCounters()
        {
            FlightEnd Event(EndReason reason, long target = 0) => new FlightEnd {
                Tick = Warmup + 1, Reason = reason, Target = target == 0 ? default : new InstanceId(target)
            };
            var hit = Event(EndReason.Hit, 2);
            var different = Event(EndReason.Hit, 3);
            var block = Event(EndReason.Obstacle, 4);
            var expiry = Event(EndReason.Lifetime);
            var late = hit;
            late.Time = .00002;
            late.Shot.Position = new double3(.2, 0, 0);
            var example = new Comparison();
            example.Compare(hit, expiry);
            example.Compare(expiry, hit);
            example.Compare(hit, different);
            example.Compare(hit, block);
            example.Compare(block, hit);
            example.Compare(hit, late);
            if (example.ReferenceHits != 4 || example.GridHits != 4 || example.Missing != 1 ||
                example.Spurious != 1 || example.WrongObject != 3 || example.UnmatchedReferenceTarget != 3 ||
                example.SameContact != 1 || example.TimeOutside != 1 || example.PositionOutside != 1)
                throw new InvalidDataException("Incorrect classification of controlled event pairs.");
        }

        public static void Execute()
        {
            var audit = RunAll("HitAccuracy-Editor.csv");
            while (audit.MoveNext()) { }
        }

        public static IEnumerator RunAll(string outputName)
        {
            ValidateCounters();
            Directory.CreateDirectory(DirectoryName);
            int cell = int.Parse(File.ReadAllText(Path.Combine(DirectoryName, "SelectedCell.txt")));
            using var file = new StreamWriter(Path.Combine(DirectoryName, outputName));
            file.WriteLine("profile,ships,shots,dense,seed,cell,warmup,measured,pairs,referenceHits,gridHits,missingContact,spuriousContact,wrongFirstObject,unmatchedValidHit,missRate,sameContact,maxTimeErrorS,maxPositionErrorM,timeOverLimit,positionOverLimit,reasonChanges,minWorldBirthSpeed,maxWorldBirthSpeed,refP95ms,gridP95ms,refAlloc,gridAlloc");
            bool fullReplay = Array.IndexOf(Environment.GetCommandLineArgs(), "-fs-all-profiles") >= 0;
            foreach (int ships in new[] {10, 100, 300})
            foreach (int shots in new[] {100, 1000, 5000, 10000})
            foreach (bool dense in new[] {false, true})
            foreach (int seed in new[] {41, 42, 43})
            {
                if (!fullReplay && (ships != 300 || shots != 10000 || seed != 41)) continue;
                var profile = Profile(file, false, ships, shots, dense, seed, cell);
                while (profile.MoveNext()) yield return null;
            }
            foreach (bool dense in new[] {false, true})
            foreach (int seed in new[] {41, 42, 43})
            {
                var profile = Profile(file, true, 300, 10000, dense, seed, cell);
                while (profile.MoveNext()) yield return null;
            }
            UnityEngine.Debug.Log("Completed per-projectile hit accuracy audit.");
        }

        static IEnumerator Profile(StreamWriter file, bool bounded, int ships, int shots, bool dense, int seed, int cell)
        {
            var scenario = new StressScenario(ships, bounded ? 1 : shots, dense, seed, Algorithm.Exhaustive, cell);
            long reserved = bounded ? ships + 2 : scenario.Run.At(0).Id.Value - 1;
            var reference = bounded ? new ProjectileRun(shots, ships + 1, new RunInstanceIds(reserved),
                Algorithm.Exhaustive, cell) : scenario.Run;
            var grid = new ProjectileRun(shots * 3, ships + 1, new RunInstanceIds(reserved), Algorithm.Grid, cell);
            var a = new Timing(); var b = new Timing();
            var score = new Comparison();
            var rng = new Random(seed);
            double minSpeed = double.PositiveInfinity, maxSpeed = 0;
            for (int step = 0; ; step++)
            {
                bool feeding = step < Warmup + Measured;
                if (!feeding && reference.Count == 0 && grid.Count == 0) break;
                if (step > Warmup + Measured + 102) throw new InvalidDataException("A flight survived the drain window.");
                scenario.Prepare();
                if (feeding)
                {
                    if (bounded)
                    {
                        while (reference.Count < shots)
                            SpawnBounded(reference, grid, scenario, dense, rng, ref minSpeed, ref maxSpeed);
                    }
                    else
                    {
                        int firstNew = step == 0 ? 0 : reference.Count;
                        scenario.Fill();
                        for (int i = firstNew; i < reference.Count; i++)
                        {
                            var shot = reference.At(i);
                            var id = grid.Spawn(shot.Source, shot.Side, shot.Origin, shot.Position, default,
                                shot.Velocity, shot.Lifetime, shot.Shield, shot.Hull);
                            if (id != shot.Id) throw new InvalidDataException("Replay ID mismatch.");
                            Observe(shot.Velocity, ref minSpeed, ref maxSpeed);
                        }
                    }
                }
                a.Advance(reference, scenario.Bodies, ships + 1, step - Warmup);
                b.Advance(grid, scenario.Bodies, ships + 1, step - Warmup);
                score.Accept(reference, grid);
                if (bounded) scenario.Run.Advance(scenario.Bodies, ships + 1);
                if ((step & 31) == 31) yield return null;
            }
            score.CheckDrained();
            if (score.ReferenceHits == 0) throw new InvalidDataException("Empty hit denominator.");
            file.WriteLine(string.Join(",", bounded ? "world-range" : "B02", ships, shots, dense, seed, cell,
                Warmup, Measured, score.MatchedFlights, score.ReferenceHits, score.GridHits, score.Missing,
                score.Spurious, score.WrongObject, score.UnmatchedReferenceTarget,
                Number((double)score.UnmatchedReferenceTarget / score.ReferenceHits), score.SameContact,
                Number(score.MaxTime), Number(score.MaxPosition), score.TimeOutside, score.PositionOutside,
                score.EndReasonChanges, Number(minSpeed), Number(maxSpeed), Number(a.P95()), Number(b.P95()),
                a.Allocations, b.Allocations));
            file.Flush();
        }

        static void Observe(double3 velocity, ref double min, ref double max)
        {
            double speed = math.length(velocity);
            min = Math.Min(min, speed); max = Math.Max(max, speed);
        }

        static void SpawnBounded(ProjectileRun a, ProjectileRun b, StressScenario scenario, bool dense,
            Random rng, ref double min, ref double max)
        {
            double half = dense ? 250 : 5000;
            double3 position = new double3(rng.NextDouble(), rng.NextDouble(), rng.NextDouble()) * (2 * half) - half;
            int band = (int)(a.Created % 8), axis = rng.Next(3);
            double speed = band == 0 ? 500 : band == 1 ? 10000 : band < 5 ? 3000 : 500 + 9500 * rng.NextDouble();
            double3 world = default;
            world[axis] = rng.Next(2) == 0 ? speed : -speed;
            if (rng.Next(4) == 0)
            {
                ref var target = ref scenario.Bodies[2 * rng.Next((scenario.Ships + 1) / 2)];
                double t = .002 + .016 * rng.NextDouble();
                var point = math.lerp(target.Start, target.End, t / ContinuousContact.Step);
                if (Math.Abs(point[axis] - world[axis] * t) > half) world[axis] *= -1;
                position = point - world * t;
            }
            double3 carrier = default;
            carrier[(axis + 1) % 3] = 100 + 250 * rng.NextDouble();
            var muzzle = world - carrier;
            double ttl = rng.Next(4) == 0 ? .5 + 1.5 * rng.NextDouble() : 2;
            var source = new InstanceId(1);
            var first = a.Spawn(source, ShipSide.Player, ShotOrigin.Diagnostic, position, carrier, muzzle, ttl, 3, 4);
            var second = b.Spawn(source, ShipSide.Player, ShotOrigin.Diagnostic, position, carrier, muzzle, ttl, 3, 4);
            if (first != second) throw new InvalidDataException("World-range ID mismatch.");
            Observe(a.At(a.Count - 1).Velocity, ref min, ref max);
        }
    }
}
