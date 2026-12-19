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
            internal long C1, C2, C3, C4, Physics, Allocation, Allocations, ManagedBytes;
            internal int Ordinary, Guided, Plans;
        }

        internal static bool TryStart(MonoBehaviour host, string[] args)
        {
            string orderCount = Read(args, "-fleet-c3-benchmark");
            string groupCount = Read(args, "-fleet-c4-benchmark");
            string count = groupCount ?? orderCount ?? Read(args, "-fleet-c2-benchmark");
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
                string shape = groupCount == null ? null : Read(args, "-fleet-c4-shape") ?? "mixed";
                if (shape is not (null or "small" or "mixed" or "large" or "reserves" or "detached" or "churn"))
                    throw new ArgumentOutOfRangeException(nameof(args), "Unknown C4 group layout.");
                bool piloting = Array.IndexOf(args, "-fleet-c5-bench-manual") >= 0;
                host.StartCoroutine(Record(name, ships, ticks, Read(args, "-fleet-c2-results"), orderCount != null, churn, shape, piloting));
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                Application.Quit(2);
            }
            return true;
        }

        private static IEnumerator Record(string name, int count, int ticks, string output, bool orders, bool churn, string shape, bool piloting)
        {
            using var frameBytes = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 4);
            using var frameCount = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocation In Frame Count", 4);
            yield return null;
            long heapBefore = GC.GetTotalMemory(false);
            string report = null;
            try
            {
                report = Run(name, count, ticks, output != null, orders, churn, shape, piloting);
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
                Debug.Log(string.Join(Environment.NewLine, report.Split('\n').Take(shape == null ? 4 : 5)));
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

        private static string Run(string name, int count, int ticks, bool includeSamples, bool orders, bool churn, string shape, bool piloting)
        {
            const int seed = 41;
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat, seed: seed);
            var rating = weapons.Ratings;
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

                ai.Configure(battery, catalog.AiProfiles.DefaultFor(hull.Class));
            }

            long cold = Clock.GetTimestamp();
            foreach (var motor in motors) rating.Read(motor.Snapshot.Id);
            cold = Clock.GetTimestamp() - cold;
            long cached = Clock.GetTimestamp();
            for (int n = 0; n < 100; n++)
                foreach (var motor in motors) rating.Read(motor.Snapshot.Id);
            cached = Clock.GetTimestamp() - cached;
            int builds = rating.Calculations;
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

            var groups = shape == null ? null : ai.EnableFleetGroups();
            var groupIds = groups == null ? null : ConfigureGroups(shape, groups, ai, combat, motors);
            using var pilot = piloting ? new P3PilotRun(combat, ai, maneuvers) : null;
            using var pilotSamples = piloting ? new P3PilotMeasurements(ticks * 3) : null;
            if (pilot != null)
                pilot.Measurements = pilotSamples;
            if (shape == "reserves")
                combat.AdvanceStep();
            int aliveAtStart = groups?.MemberCount ?? count;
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
                if (pilot != null)
                {
                    if (i % 7 == 0)
                        pilot.RequestPilot(motors[(i / 7 * 2) % count].Snapshot.Id);
                    using (pilot.Measurements.Begin(P3PilotMetric.Input))
                        pilot.Sample(PilotButtons.Forward | (i % 2 == 0 ? PilotButtons.Fire : PilotButtons.Left),
                            0, Vector2.zero, 900);
                }
                long bytesBefore = allocated.Valid ? allocated.CurrentValue : -1;
                long eventsBefore = allocations.Valid ? allocations.CurrentValue : -1;
                long mutationTime = 0;
                long groupTime = 0;
                long managed = groups == null ? 0 : GC.GetAllocatedBytesForCurrentThread();
                if (shape == "churn")
                {
                    long editing = Clock.GetTimestamp();
                    var ship = motors[(i * 13) % count].Snapshot;
                    if (ship.Resources.LifeStatus == ShipLifeStatus.Alive)
                    {
                        var from = groups.GroupOf(ship.Id);
                        var possible = groupIds[(int)ship.Side - 1];
                        var to = from == possible[0] ? possible[1] : possible[0];
                        if (from.IsValid)
                            groups.Transfer(to, ship.Id);
                        else
                            groups.Add(to, ship.Id);
                        groups.AssignFlagship(to, ship.Id);
                    }
                    groupTime = Clock.GetTimestamp() - editing;
                }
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
                if (groups != null)
                {
                    samples[i].C4 = groups.Metrics.LastTicks + groupTime;
                    samples[i].ManagedBytes = GC.GetAllocatedBytesForCurrentThread() - managed;
                }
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
            double Percentile(Func<Sample, long> selector, double percentile) =>
                Ms(samples.Select(selector).OrderBy(value => value).ElementAt((int)Math.Ceiling(ticks * percentile) - 1));
            double P95(Func<Sample, long> selector) => Percentile(selector, 0.95);
            var message = new StringBuilder();
            message.Append(FormattableString.Invariant($"C2-PROFILE {name} seed={seed} ships={count} ticks={ticks} classes={string.Join("/", classes)} mounts={mounted} active={m.Active} "));
            message.AppendLine(FormattableString.Invariant($"ordinaryPeak={samples.Max(row => row.Ordinary)} guidedPeak={samples.Max(row => row.Guided)} launched={weapons.Flights.Created} plans={m.Plans} peakPlans={m.PeakPlans}"));
            message.Append(FormattableString.Invariant($"c1MeanMs={Ms(samples.Average(row => row.C1)):F4} c2MeanMs={Ms(samples.Average(row => row.C2)):F4} c1P95Ms={P95(row => row.C1):F4} c2P95Ms={P95(row => row.C2):F4} "));
            message.Append(FormattableString.Invariant($"jointP95Ms={P95(row => row.C1 + row.C2):F4} physicsMeanMs={Ms(samples.Average(row => row.Physics)):F4} physicsP95Ms={P95(row => row.Physics):F4} "));
            message.AppendLine(FormattableString.Invariant($"bytes={allocatedBytes} allocations={allocationCount} collections={collections} tempo={ticks * 0.02 / elapsed:F3}"));
            message.Append(FormattableString.Invariant($"queries={m.Queries} candidates={m.Candidates} exact={m.Exact} threats={m.DetectedThreats} evasions={m.Evasions} avoidance={m.Avoidances} "));
            message.AppendLine(FormattableString.Invariant($"fuseScans={m.FuseScans} fuseReuses={m.FuseReuses} brColdMs={Ms(cold):F5} brCache100Ms={Ms(cached):F5} brBuilds={builds} brExtra={rating.Calculations-builds} indexMs={Ms(m.IndexTime):F4} queryMs={Ms(m.QueryTime):F4} geometryMs={Ms(m.GeometryTime):F4} planMs={Ms(m.PlanTime):F4} threatMs={Ms(m.ThreatTime):F4} controllerMs={Ms(m.ControllerTime):F4}"));
            if (orders)
            {
                var totals = ai.OrderMetrics;
                var activeOrders = ai.OrderCounts();
                message.AppendLine(FormattableString.Invariant(
                    $"C3-PROFILE queues={activeOrders.Queues} orders={activeOrders.Orders} replace={totals.Replacements} append={totals.Appends} completed={totals.Completed} skipped={totals.Skipped} checks={totals.Checks} activations={totals.Activations} c3MeanMs={Ms(samples.Average(row => row.C3)):F6} c3P95Ms={P95(row => row.C3):F6} c3MaxMs={Ms(samples.Max(row => row.C3)):F6} churn={churn}"));
            }
            if (groups != null)
            {
                var totals = groups.Metrics;
                var state = groups.CaptureRun().Groups;
                int members = groups.MemberCount, slots = state.Sum(group => group.Slots.Length);
                int activeOrders = state.Count(group => group.Orders.Length != 0);
                long managedBytes = samples.Sum(row => row.ManagedBytes);
                message.AppendLine(FormattableString.Invariant(
                    $"C4-PROFILE shape={shape} aliveAtStart={aliveAtStart} groups={groups.Count} members={members} slots={slots} reserves={slots - members} activeOrders={activeOrders} commandChanges={totals.CommandChanges} formationUpdates={totals.FormationUpdates} membershipOps={totals.MembershipOperations} providerQueries={totals.ProviderQueries} c4MeanMs={Ms(samples.Average(row => row.C4)):F6} c4P95Ms={P95(row => row.C4):F6} c4P99Ms={Percentile(row => row.C4, 0.99):F6} c4MaxMs={Ms(samples.Max(row => row.C4)):F6} simulationThreadBytes={(managedBytes > 0 ? managedBytes : -1)}"));
            }
            if (includeSamples)
            {
                message.Append("tick,c1_ms,c2_ms,physics_ms,bytes,allocations,ordinary,guided,plans");
                if (orders)
                    message.Append(",c3_ms");
                if (groups != null)
                    message.Append(",c4_ms,simulation_thread_bytes");
                message.AppendLine();
                for (int i = 0; i < samples.Length; i++)
                {
                    var row = samples[i];
                    long bytes = allocatedBytes >= 0 ? row.Allocation : -1;
                    long countEvents = allocationCount >= 0 ? row.Allocations : -1;
                    message.Append(FormattableString.Invariant($"{i + 1},{Ms(row.C1):F6},{Ms(row.C2):F6},{Ms(row.Physics):F6},{bytes},{countEvents},{row.Ordinary},{row.Guided},{row.Plans}"));
                    if (orders)
                        message.Append(FormattableString.Invariant($",{Ms(row.C3):F6}"));
                    if (groups != null)
                        message.Append(FormattableString.Invariant($",{Ms(row.C4):F6},{(allocatedBytes < 0 && row.ManagedBytes == 0 ? -1 : row.ManagedBytes)}"));
                    message.AppendLine();
                }
            }
            if (pilot != null)
                message.Append(pilot.Measurements.Results());
            return message.ToString();
        }

        private static P3GroupId[][] ConfigureGroups(string shape, P3FleetGroups groups, P3AiRun ai,
            CombatRun combat, ShipMotor[] motors)
        {
            var sides = new[] { ShipSide.Player, ShipSide.Enemy };
            var result = new P3GroupId[sides.Length][];
            for (int i = 0; i < sides.Length; i++)
            {
                var side = sides[i];
                var ships = motors.Where(motor => motor.Snapshot.Side == side).ToArray();
                int size = shape switch { "small" => 3, "large" => 12, "reserves" => 6, "detached" => 7, _ => 5 };
                int count = Math.Max(shape == "churn" ? 2 : 1, (ships.Length + size - 1) / size);
                var ids = new P3GroupId[count];
                result[i] = ids;
                for (int index = 0; index < count; index++)
                    ids[index] = groups.Create(side, $"Profile {index + 1}", Color.cyan);
                for (int j = 0; j < ships.Length; j++)
                {
                    var ship = ships[j].Snapshot;
                    var group = ids[j / size];
                    groups.Add(group, ship.Id);
                    if (j % size == 0)
                    {
                        var point = ship.Kinematics.Position + (side == ShipSide.Player ? 1 : -1) * Vector3.forward * 2200;
                        groups.IssueGroup(group, new P3OrderRequest(P3OrderKind.MoveTo, point: point), P3OrderMode.Replace);
                    }
                    if (shape == "detached" && j % size == 1)
                        ai.IssueOrder(ship.Id, new P3OrderRequest(P3OrderKind.AttackEnemies), P3OrderMode.Replace);
                    if (shape == "reserves" && j % size == 2)
                    {
                        groups.SetDesired(group, ship.HullId, size);
                        combat.QueueP3DiagnosticHit(ship.Id, float.MaxValue, float.MaxValue);
                    }
                }
            }
            return result;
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
