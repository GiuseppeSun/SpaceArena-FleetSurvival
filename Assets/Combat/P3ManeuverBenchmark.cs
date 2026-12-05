using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using UnityEngine;
using Unity.Profiling;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.Combat
{
    internal static class P3ManeuverBenchmark
    {
        private struct Sample
        {
            internal long C1, C2, C3, Physics, Allocation, Allocations;
            internal int Ordinary, Guided, Plans;
        }

        internal static bool TryStart(MonoBehaviour host, string[] args)
        {
            string orderCount = Read(args, "-fleet-c3-benchmark");
            string count = orderCount ?? Read(args, "-fleet-c2-benchmark");
            if (count == null)
                return false;
            try
            {
                var name = Read(args, "-fleet-c2-bench-profile") ?? "short";
                int ticks = int.Parse(Read(args, "-fleet-c2-ticks") ?? (name == "short" ? "100" : "800"),
                    CultureInfo.InvariantCulture);
                int ships = int.Parse(count, CultureInfo.InvariantCulture);
                if (ships is < 2 or > 200 || ticks is < 100 or > 10000 || name is not ("short" or "long" or "dense" or "ordnance"))
                    throw new ArgumentOutOfRangeException(nameof(args), "Expected 2–200 ships, 100–10000 ticks and a C2 workload.");
                bool churn = orderCount != null && Array.IndexOf(args, "-fleet-c3-churn") >= 0;
                host.StartCoroutine(Record(name, ships, ticks, Read(args, "-fleet-c2-results"), orderCount != null, churn));
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                Application.Quit(2);
            }
            return true;
        }

        private static IEnumerator Record(string name, int count, int ticks, string output, bool orders, bool churn)
        {
            using var frameBytes = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 4);
            using var frameCount = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocation In Frame Count", 4);
            yield return null;
            long heapBefore = GC.GetTotalMemory(false);
            string report = null;
            try
            {
                report = Run(name, count, ticks, output != null, orders, churn);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                Application.Quit(2);
            }
            if (report == null)
                yield break;
            long heapAfter = GC.GetTotalMemory(false);
            yield return null;
            long bytes = frameBytes.Valid && frameBytes.Count > 0 ? frameBytes.LastValue : -1;
            long allocations = frameCount.Valid && frameCount.Count > 0 ? frameCount.LastValue : -1;
            var memory = FormattableString.Invariant(
                $"frameBytes={bytes} frameAllocations={allocations} heapBefore={heapBefore} heapAfter={heapAfter}");
            if (output != null)
                report = report.Insert(report.IndexOf("tick,c1_ms", StringComparison.Ordinal), memory + Environment.NewLine);
            else
                report += memory + Environment.NewLine;
            try
            {
                Debug.Log(string.Join(Environment.NewLine, report.Split('\n').Take(4)));
                if (!string.IsNullOrEmpty(output))
                    File.WriteAllText(output, report);
                Application.Quit();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                Application.Quit(2);
            }
        }

        private static string Read(string[] args, string name)
        {
            int index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }

        private static string Run(string name, int count, int ticks, bool includeSamples, bool orders, bool churn)
        {
            const int seed = 41;
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat, seed: seed);
            var rating = new P3AiDiagnosticRating();
            var ai = weapons.EnableAi(rating);
            var maneuvers = weapons.EnableManeuvers(seed);
            var random = new System.Random(seed);
            var catalog = SurvivalCatalog.Stock;
            var motors = new ShipMotor[count];
            var classes = new int[catalog.FleetHulls.Ships.Count];
            var shortMount = new HullInstallation(new DefinitionId("mount.c2.profile"), InstallationKind.Gimbal,
                InstallationCalibre.S, Vector3.forward * 45, Quaternion.identity, 1, 900, 12, 45, -35, 45);
            var shortWeapon = new P3WeaponModel(new DefinitionId("weapon.c2.profile"), "P3 profile", InstallationCalibre.S,
                new P3WeaponStats(1, 60, 7500, 900, 1, 1));
            int mounted = 0;
            bool shortRun = name == "short";
            for (int i = 0; i < count; i++)
            {
                bool enemy = (i & 1) == 1;
                int slot = i / 2;
                int hullIndex = shortRun ? i % 4 == 2 ? 3 : 0 : (slot + (enemy ? 2 : 0)) % classes.Length;
                classes[hullIndex]++;
                float spacing = name == "dense" ? 110f : shortRun ? 390f : 950f;
                var position = new Vector3((slot % 20 - 10) * spacing + random.Next(-40, 41),
                    shortRun ? 0 : (slot / 20) * 520f, (enemy ? 1 : -1) * ((name == "dense" ? 750 : 2400) +
                    300 * (slot / 20)) + random.Next(-40, 41));
                var pose = new ShipKinematics(position, Quaternion.Euler(0, enemy ? 180 : 0, 0), Vector3.zero, Vector3.zero);
                var hull = catalog.FleetHulls.Ships[hullIndex];
                var motor = hull.Spawn(combat, pose, enemy ? ShipSide.Enemy : ShipSide.Player);
                motors[i] = motor;
                var battery = weapons.Attach(motor, hull.Class, shortRun ? new[] { shortMount } : hull.Installations);
                if (shortRun)
                {
                    var stock = motor.Snapshot.Stats.P3Resources;
                    combat.TrySetP3Resources(battery.Source, new P3ResourceProfile(stock.MaxHullHP, 1000, 0, 3, 1000, 0));
                }
                foreach (var mount in battery.Mounts)
                {
                    var model = shortRun ? shortWeapon : catalog.DiagnosticWeapons.Models[(int)mount.Definition.Calibre];
                    weapons.Equip(mount, 0, model);
                    mounted++;
                }
                rating.Set(battery.Source, 400);
                ai.Configure(battery, catalog.AiProfiles.DefaultFor(hull.Class));
            }

            if (orders)
                for (int i = 0; i < count; i++)
                {
                    var own = motors[i].Snapshot;
                    int opponent = i ^ 1;
                    var enemy = motors[opponent < count ? opponent : 0].Snapshot;
                    var ally = motors[i >= 2 ? i - 2 : (i + 2) % count].Snapshot;
                    var request = (i % 5) switch
                    {
                        0 => new P3OrderRequest(P3OrderKind.AttackEnemies),
                        1 => new P3OrderRequest(P3OrderKind.AttackTarget, enemy.Id),
                        2 => new P3OrderRequest(P3OrderKind.MoveTo, point: own.Kinematics.Position + Vector3.up * 110),
                        3 => new P3OrderRequest(P3OrderKind.Follow, enemy.Id),
                        _ => new P3OrderRequest(P3OrderKind.Protect, ally.Id)
                    };
                    ai.IssueOrder(own.Id, request, P3OrderMode.Replace);
                }

            var samples = new Sample[ticks];
            using var allocated = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
            using var allocations = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocation In Frame Count");
            long physical = 0;
            combat.Movement.MeasureStep = elapsed => physical = elapsed;
            int collectionCount = GC.CollectionCount(0);
            long wall = Clock.GetTimestamp();
            for (int i = 0; i < ticks; i++)
            {
                if (name == "ordnance" && i % 30 == 0)
                    LaunchWorkload(motors, weapons.Flights);
                long bytesBefore = allocated.Valid ? allocated.CurrentValue : -1;
                long eventsBefore = allocations.Valid ? allocations.CurrentValue : -1;
                long mutationTime = 0;
                if (churn)
                {
                    long editing = Clock.GetTimestamp();
                    var subject = motors[i % count].Snapshot;
                    var next = subject.Kinematics.Position + Vector3.up * (i % 10 == 0 ? 10 : 130);
                    ai.IssueOrder(subject.Id, new P3OrderRequest(P3OrderKind.MoveTo, point: next), P3OrderMode.Replace);
                    ai.IssueOrder(subject.Id, new P3OrderRequest(P3OrderKind.AttackEnemies), P3OrderMode.Append);
                    mutationTime = Clock.GetTimestamp() - editing;
                }
                combat.AdvanceStep();
                samples[i].Allocation = allocated.Valid ? allocated.CurrentValue - bytesBefore : -1;
                samples[i].Allocations = allocations.Valid ? allocations.CurrentValue - eventsBefore : -1;
                var c1 = ai.Metrics;
                var c2 = maneuvers.Metrics;
                samples[i].C1 = c1.LastStrategicTime + c1.LastLocalTime;
                samples[i].C2 = c2.LastTickTime;
                samples[i].C3 = ai.OrderMetrics.LastTicks + mutationTime;
                samples[i].Physics = physical;
                samples[i].Ordinary = weapons.Flights.Count - weapons.Flights.GuidedCount;
                samples[i].Guided = weapons.Flights.GuidedCount;
                samples[i].Plans = c2.PlannedThisTick;
            }
            double elapsed = (Clock.GetTimestamp() - wall) / (double)Clock.Frequency;
            int collections = GC.CollectionCount(0) - collectionCount;
            long allocatedBytes = allocated.Valid ? samples.Sum(row => row.Allocation) : -1;
            long allocationCount = allocations.Valid ? samples.Sum(row => row.Allocations) : -1;
            if (allocatedBytes <= 0 && collections > 0)
                allocatedBytes = allocationCount = -1;
            var m = maneuvers.Metrics;
            double Ms(double value) => value * (1000d / Clock.Frequency);
            double P95(Func<Sample, long> selector) => Ms(samples.Select(selector).OrderBy(value => value).ElementAt((int)Math.Ceiling(ticks * 0.95) - 1));
            var message = new StringBuilder();
            message.Append(FormattableString.Invariant($"C2-PROFILE {name} seed={seed} ships={count} ticks={ticks} classes={string.Join("/", classes)} mounts={mounted} active={m.Active} "));
            message.AppendLine(FormattableString.Invariant($"ordinaryPeak={samples.Max(row => row.Ordinary)} guidedPeak={samples.Max(row => row.Guided)} launched={weapons.Flights.Created} plans={m.Plans} peakPlans={m.PeakPlans}"));
            message.Append(FormattableString.Invariant($"c1MeanMs={Ms(samples.Average(row => row.C1)):F4} c2MeanMs={Ms(samples.Average(row => row.C2)):F4} c1P95Ms={P95(row => row.C1):F4} c2P95Ms={P95(row => row.C2):F4} "));
            message.Append(FormattableString.Invariant($"jointP95Ms={P95(row => row.C1 + row.C2):F4} physicsMeanMs={Ms(samples.Average(row => row.Physics)):F4} physicsP95Ms={P95(row => row.Physics):F4} "));
            message.AppendLine(FormattableString.Invariant($"bytes={allocatedBytes} allocations={allocationCount} collections={collections} tempo={ticks * 0.02 / elapsed:F3}"));
            message.Append(FormattableString.Invariant($"queries={m.Queries} candidates={m.Candidates} exact={m.Exact} threats={m.DetectedThreats} evasions={m.Evasions} avoidance={m.Avoidances} "));
            message.AppendLine(FormattableString.Invariant($"indexMs={Ms(m.IndexTime):F4} queryMs={Ms(m.QueryTime):F4} geometryMs={Ms(m.GeometryTime):F4} planMs={Ms(m.PlanTime):F4} threatMs={Ms(m.ThreatTime):F4} controllerMs={Ms(m.ControllerTime):F4}"));
            if (orders)
            {
                var totals = ai.OrderMetrics;
                var activeOrders = ai.OrderCounts();
                message.AppendLine(FormattableString.Invariant(
                    $"C3-PROFILE queues={activeOrders.Queues} orders={activeOrders.Orders} replace={totals.Replacements} append={totals.Appends} completed={totals.Completed} skipped={totals.Skipped} checks={totals.Checks} activations={totals.Activations} c3MeanMs={Ms(samples.Average(row => row.C3)):F6} c3P95Ms={P95(row => row.C3):F6} c3MaxMs={Ms(samples.Max(row => row.C3)):F6} churn={churn}"));
            }
            if (includeSamples)
            {
                message.AppendLine(orders ? "tick,c1_ms,c2_ms,physics_ms,bytes,allocations,ordinary,guided,plans,c3_ms" :
                    "tick,c1_ms,c2_ms,physics_ms,bytes,allocations,ordinary,guided,plans");
                for (int i = 0; i < samples.Length; i++)
                {
                    var row = samples[i];
                    long bytes = allocatedBytes >= 0 ? row.Allocation : -1;
                    long countEvents = allocationCount >= 0 ? row.Allocations : -1;
                    message.Append(FormattableString.Invariant($"{i + 1},{Ms(row.C1):F6},{Ms(row.C2):F6},{Ms(row.Physics):F6},{bytes},{countEvents},{row.Ordinary},{row.Guided},{row.Plans}"));
                    if (orders)
                        message.Append(FormattableString.Invariant($",{Ms(row.C3):F6}"));
                    message.AppendLine();
                }
            }
            return message.ToString();
        }

        private static void LaunchWorkload(ShipMotor[] motors, ProjectileRun flights)
        {
            for (int index = 0; index < motors.Length; index++)
            {
                var target = motors[index].Snapshot;
                if (target.Resources.LifeStatus != ShipLifeStatus.Alive)
                    continue;
                var source = motors[(index + 1) % motors.Length].Snapshot;
                var position = target.Kinematics.Position;
                if (position.sqrMagnitude > 400000000f)
                    continue;
                P3ManeuverFixture.LaunchOrdinary(flights, source.Id, source.Side, ShotOrigin.Manual,
                    position - Vector3.forward * 1650f, Vector3.forward);
                if (index % 3 == 0 && source.Side != target.Side)
                    P3ManeuverFixture.LaunchGuided(flights, source.Id, target.Id, source.Side,
                        position + new Vector3(150, 0, -850f), (index & 1) == 0 ? GuidedFamily.Missile : GuidedFamily.Torpedo);
            }
        }
    }
}
