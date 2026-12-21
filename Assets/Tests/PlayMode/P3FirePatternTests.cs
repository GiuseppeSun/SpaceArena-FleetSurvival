using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.PlayMode.Tests
{
    public sealed class P3FirePatternTests
    {
        [Test]
        public void AlphaRestoresPrepaidManualSalvoWithSamePilotAndNoSecondDebit()
        {
            using var original = new Battle("sequential",barrels:3,manual:true);
            original.Fire();
            var saved = original.Mount.CaptureForSave();
            using var restored = new Battle("sequential",barrels:3,manual:true);
            restored.Advance();
            restored.Battery.Piloted = false;
            restored.Mount.RestoreFromSave(saved,restored.Weapons.Equipment,
                original.Combat.Movement.RunIds.LastReserved,new HashSet<long>(),_=>false,restored.Step);
            restored.Battery.Piloted = true;
            double before = restored.Energy;
            restored.Advance(60);
            Assert.AreEqual(2,restored.Volleys.Count);
            Assert.IsTrue(restored.Volleys.All(v=>v.CostMJ==0 && v.Origin==ShotOrigin.Manual));
            Assert.AreEqual(before,restored.Energy);
        }

        private sealed class Battle : IDisposable
        {
            internal readonly CombatRun Combat = new();
            internal readonly P3WeaponRun Weapons;
            internal readonly List<P3BeamEvent> Beams = new();
            internal readonly List<P3WeaponActionEvent> Actions = new();
            internal readonly List<P3Volley> Volleys = new();
            internal readonly ShipMotor Shooter;
            internal readonly P3Battery Battery;
            internal P3Mount Mount => Battery.Mounts[0];
            internal int Step => Combat.Movement.StepNumber;
            internal double Energy => Shooter.Snapshot.P3WeaponEnergyMJ;

            internal Battle(string model, double energy = 2000, int barrels = 1, bool manual = false,
                Algorithm algorithm = Algorithm.Grid, double duration = 0, float spread = 0,
                double interval = 0, bool repeat = false)
            {
                Weapons = new P3WeaponRun(Combat, seed: 41, algorithm: algorithm);
                Weapons.BeamApplied += Beams.Add;
                Weapons.ActionChanged += Actions.Add;
                Shooter = Add(1, Vector3.zero, ShipSide.Player, shield: 0, energy: (float)energy);
                var installation = new HullInstallation(new DefinitionId("diagnostic.b8.mount"),
                    manual ? InstallationKind.Gimbal : InstallationKind.Turret,
                    barrels == 3 ? InstallationCalibre.XL : barrels == 2 ? InstallationCalibre.L : InstallationCalibre.M,
                    new Vector3(0, 250, 0), Quaternion.identity, barrels, 180, 0, 180, -20, 70);
                Battery = Weapons.Attach(Shooter, FleetHullClass.D, new[] { installation });
                Battery.Piloted = manual;
                Battery.VolleyFired += Volleys.Add;
                var definition = SurvivalCatalog.Stock.P3Weapons.Models.First(row => row.Id.Value == "weapon.b8.test." + model);
                var baseStats = definition.BaseStats;
                var pattern = baseStats.Pattern.Value;
                if (duration > 0 || interval > 0)
                    pattern = new P3FirePattern(pattern.Mode, pattern.CooldownSeconds,
                        duration > 0 ? duration : pattern.DurationSeconds, pattern.Shots,
                        interval > 0 && pattern.Mode == P3FireMode.Burst ? interval : pattern.ShotIntervalSeconds,
                        pattern.Sequence, interval > 0 && pattern.Sequence == P3BarrelSequence.Sequential
                            ? interval : pattern.BarrelIntervalSeconds);
                var stats = new P3WeaponStats(baseStats.ShotCostMJ, 0, baseStats.RangeMetres, baseStats.SpeedMetresPerSecond,
                    baseStats.ShieldDamageF, baseStats.HullDamageHP, spread, pattern: pattern);
                Assert.That(Weapons.EquipVolley(Mount, definition, stats, barrels), Is.True);
                Mount.Target = new Vector3(0, 250, 600);
                Mount.RepeatAutomatic = repeat;
            }

            internal ShipMotor Add(int model, Vector3 position, ShipSide side, float shield = 500,
                float energy = 0, float hull = 20000, Vector3 velocity = default, bool station = false,
                Quaternion? rotation = null)
            {
                var definition = SurvivalCatalog.Stock.FleetHulls.Ships[model];
                var pose = new ShipKinematics(position, rotation ?? Quaternion.identity, velocity, Vector3.zero);
                var motor = station ? Combat.AddShip(definition.Configuration, pose, side, new Vector3(20, 20, 40))
                    : definition.Spawn(Combat, pose, side);
                var resources = new P3ResourceProfile(hull, shield, 0, 3, energy, 0);
                Assert.That(Combat.TrySetP3Resources(motor.Snapshot.Id, resources), Is.True);
                return motor;
            }

            internal ShipMotor Target(ShipSide side = ShipSide.Enemy, float z = 600, int model = 0,
                float shield = 500, float hull = 20000, Vector3 velocity = default, bool station = false) =>
                Add(model, new Vector3(0, 250, z), side, shield, hull: hull, velocity: velocity, station: station);

            internal void Request() => Assert.That(Battery.Request(0, Battery.AllowedOrigin(Mount)), Is.True);
            internal void Advance(int ticks = 5)
            {
                for (int i = 0; i < ticks; i++) Combat.AdvanceStep();
            }
            internal void Fire()
            {
                Request();
                Advance();
            }

            internal P3MountSnapshot State() => Mount.Snapshot(Shooter.Snapshot.Id, Step);

            public void Dispose()
            {
                Weapons.Dispose();
                Combat.Dispose();
            }
        }

        [TestCase("burst")]
        [TestCase("beam.charged")]
        [TestCase("beam.continuous")]
        public void WorkshopReplacementStopsActionWithoutRefund(string model)
        {
            using var battle = new Battle(model);
            battle.Target();
            battle.Fire();
            Assert.True(battle.Mount.HasAction);
            double retained = battle.Energy;
            battle.Mount.RefitSlots(battle.Weapons, battle.Step, new P3InstalledWeapon[1]);
            Assert.False(battle.Mount.HasAction);
            Assert.AreEqual(retained, battle.Energy);
            battle.Advance(1);
            Assert.AreEqual(P3ActionEventKind.Cancelled, battle.Actions.Last().Kind);
        }

        [Test]
        public void B8_T12_T23_T24_T27_T28_T29_T59_ImpulseUsesB3ImmediatelyOnce()
        {
            using var battle = new Battle("beam.pulse", energy: 600);
            var target = battle.Target();
            battle.Fire();
            var beam = battle.Beams.Single();
            Assert.That(beam.Step, Is.EqualTo(5));
            Assert.That(beam.Target, Is.EqualTo(target.Snapshot.Id));
            Assert.That(beam.Contact, Is.EqualTo(P3BeamContact.Hit));
            Assert.That(beam.End.z, Is.LessThan(600));
            Assert.That(beam.Normal.z, Is.EqualTo(-1).Within(1e-6));
            Assert.That(beam.ShieldLostF, Is.EqualTo(500));
            Assert.That(beam.HullLostHP, Is.EqualTo(300));
            Assert.That(battle.Energy, Is.EqualTo(300));
            Assert.That(battle.Weapons.Flights.Created, Is.Zero);
            battle.Fire();
            Assert.That(battle.Mount.LastAttempt, Is.EqualTo(P3ShotStatus.Cooldown));
            Assert.That(battle.Beams.Count, Is.EqualTo(1));
            Assert.That(battle.Energy, Is.EqualTo(300));
        }

        [TestCase(false, 0, false, P3BeamContact.Hit, false)]
        [TestCase(false, 3, false, P3BeamContact.Blocked, true)]
        [TestCase(true, 0, false, P3BeamContact.Hit, true)]
        [TestCase(false, 0, true, P3BeamContact.Blocked, true)]
        [TestCase(true, 0, true, P3BeamContact.Blocked, true)]
        public void B8_T13_To_T22_T60_DirectFirePolicy(bool manual, int hull, bool station, object contact, bool near)
        {
            using var battle = new Battle("beam.pulse", manual: manual);
            var ally = battle.Target(ShipSide.Player, 320, hull, station: station);
            var enemy = battle.Target();
            var before = ally.Snapshot.Resources;
            battle.Fire();
            var beam = battle.Beams.Single();
            Assert.That(beam.Contact, Is.EqualTo(contact));
            Assert.That(beam.Target, Is.EqualTo((near ? ally : enemy).Snapshot.Id));
            if ((P3BeamContact)contact == P3BeamContact.Blocked)
            {
                Assert.That(ally.Snapshot.Resources.Shield, Is.EqualTo(before.Shield));
                Assert.That(ally.Snapshot.Resources.Hull, Is.EqualTo(before.Hull));
                Assert.That(beam.HullLostHP, Is.Zero);
            }
            if (near) Assert.That(enemy.Snapshot.Resources.Shield, Is.EqualTo(500));
        }

        [TestCase(599, 0)]
        [TestCase(600, 2)]
        public void B8_T25_T26_T54_T58_PulseAtomicallyPaysAndCommitsSpread(int energy, int count)
        {
            using var battle = new Battle("beam.pulse", energy, 2, spread: 0.3f);
            battle.Target();
            ulong rng = battle.Weapons.SpreadState;
            battle.Fire();
            Assert.That(battle.Beams.Count, Is.EqualTo(count));
            Assert.That(battle.Energy, Is.EqualTo(count == 0 ? energy : 0));
            Assert.That(battle.Weapons.SpreadState == rng, Is.EqualTo(count == 0));
            if (count != 0)
                Assert.That(battle.Beams[0].Direction, Is.Not.EqualTo(battle.Beams[1].Direction));
        }

        [TestCase(2, 20, 1000, 2000, 400)]
        [TestCase(0.25, 3, 125, 250, 50)]
        public void B8_T30_To_T35_T38_ContinuousPaysEachSliceIncludingFractionalTail(double duration, int slices,
            double cost, double nominalShield, double nominalHull)
        {
            using var battle = new Battle("beam.continuous", duration: duration);
            battle.Target(shield: 0);
            battle.Fire();
            Assert.That(battle.Beams.Single().CostMJ, Is.EqualTo(50));
            Assert.That(battle.Beams[0].ShieldF, Is.EqualTo(100));
            Assert.That(battle.Beams[0].HullHP, Is.EqualTo(20));
            battle.Advance(5 * (slices - 1));
            Assert.That(battle.Beams.Count, Is.EqualTo(slices));
            Assert.That(battle.Beams.Sum(beam => beam.Seconds), Is.EqualTo(duration).Within(1e-10));
            Assert.That(battle.Beams.Sum(beam => beam.CostMJ), Is.EqualTo(cost).Within(1e-9));
            Assert.That(battle.Beams.Sum(beam => beam.ShieldF), Is.EqualTo(nominalShield).Within(1e-6));
            Assert.That(battle.Beams.Sum(beam => beam.HullHP), Is.EqualTo(nominalHull).Within(1e-6));
            Assert.That(battle.Energy, Is.EqualTo(2000 - cost).Within(1e-9));
            Assert.That(battle.State().Phase, Is.EqualTo(P3MountPhase.Cooldown));
        }

        [Test]
        public void B8_T36_T37_T38_T42_ContinuousEnergyShortfallIsAtomicAndPauseFreezesAction()
        {
            using var battle = new Battle("beam.continuous", energy: 299, barrels: 3);
            battle.Target();
            battle.Fire();
            Assert.That(battle.Beams.Count, Is.EqualTo(3));
            Assert.That(battle.Energy, Is.EqualTo(149));
            battle.Combat.Movement.Paused = true;
            battle.Weapons.CancelManual();
            battle.Advance(100);
            Assert.That(battle.Step, Is.EqualTo(5));
            Assert.That(battle.State().Phase, Is.EqualTo(P3MountPhase.ActiveBeam));
            battle.Combat.Movement.Paused = false;
            battle.Advance();
            Assert.That(battle.Beams.Count, Is.EqualTo(3));
            Assert.That(battle.Energy, Is.EqualTo(149));
            Assert.That(battle.Actions.Last().Reason, Is.EqualTo(P3ShotStatus.NoEnergy));
            Assert.That(battle.State().Phase, Is.EqualTo(P3MountPhase.Cooldown));
        }

        [Test]
        public void B8_T39_T40_T55_To_T57_ContinuousRecomputesContactAndKeepsSpread()
        {
            using var battle = new Battle("beam.continuous", spread: 0.02f);
            battle.Target(velocity: new Vector3(0, 0, 20));
            battle.Fire();
            ulong committed = battle.Weapons.SpreadState;
            var first = battle.Beams.Single();
            battle.Advance();
            Assert.That(battle.Beams.Last().End.z, Is.GreaterThan(first.End.z));
            Assert.That(battle.Beams.Last().Direction, Is.EqualTo(first.Direction));
            var blocker = battle.Target(ShipSide.Player, 240, station: true);
            battle.Advance();
            Assert.That(battle.Beams.Last().Target, Is.EqualTo(blocker.Snapshot.Id));
            Assert.That(battle.Beams.Last().Contact, Is.EqualTo(P3BeamContact.Blocked));
            Assert.That(battle.Weapons.SpreadState, Is.EqualTo(committed));
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void B8_T43_To_T53_ChargingRechecksEnergyAndGeometry(bool energyFails, bool aimFails)
        {
            using var battle = new Battle("beam.charged", energy: 900);
            battle.Target();
            battle.Fire();
            Assert.That(battle.State().Phase, Is.EqualTo(P3MountPhase.Charging));
            Assert.That(battle.Energy, Is.EqualTo(900));
            battle.Advance(95);
            Assert.That(battle.Beams, Is.Empty);
            Assert.That(battle.State().ChargeSeconds, Is.EqualTo(1.9).Within(1e-8));
            if (energyFails) Assert.That(battle.Combat.TrySpendP3Energy(battle.Shooter.Snapshot.Id, 1), Is.True);
            if (aimFails) battle.Mount.Target = null;
            battle.Advance();
            bool success = !energyFails && !aimFails;
            Assert.That(battle.Beams.Count, Is.EqualTo(success ? 1 : 0));
            Assert.That(battle.Energy, Is.EqualTo(success ? 0 : energyFails ? 899 : 900));
            Assert.That(battle.State().ChargeSeconds, Is.Zero);
            Assert.That(battle.Actions.Last().Kind, Is.EqualTo(success ? P3ActionEventKind.Finished : P3ActionEventKind.Cancelled));
            battle.Advance();
            Assert.That(battle.State().Phase, Is.EqualTo(success ? P3MountPhase.Cooldown : P3MountPhase.Ready));
        }

        [TestCase(0.2, 15, 25)]
        [TestCase(0.15, 15, 20)]
        [TestCase(0.03, 10, 15)]
        public void B8_T62_To_T66_T69_T71_BurstUsesOneSynchronousVolleyPerDueTick(double interval, int second, int third)
        {
            using var battle = new Battle("burst", energy: 2400, barrels: 2, interval: interval, repeat: true);
            battle.Advance(third);
            Assert.That(battle.Volleys.Select(volley => volley.Step), Is.EqualTo(new[] { 5, second, third }));
            Assert.That(battle.Volleys.All(volley => volley.Projectiles.Count == 2 && volley.CostMJ == 600), Is.True);
            Assert.That(battle.Energy, Is.EqualTo(600));
            Assert.That(battle.State().NextStep, Is.EqualTo(third + 100));
            battle.Advance(100);
            Assert.That(battle.Volleys.Last().Step, Is.EqualTo(third + 100));
            Assert.That(battle.State().Fired, Is.EqualTo(1));
        }

        [Test]
        public void B8_T67_T68_T70_FailedBurstHasFullCooldownAndNoLateShots()
        {
            using var battle = new Battle("burst", energy: 1199, barrels: 2, repeat: true);
            battle.Advance(15);
            Assert.That(battle.Volleys.Count, Is.EqualTo(1));
            Assert.That(battle.Energy, Is.EqualTo(599));
            Assert.That(battle.State().NextStep, Is.EqualTo(115));
            Assert.That(battle.Actions.Last().Reason, Is.EqualTo(P3ShotStatus.NoEnergy));
            battle.Advance(110);
            Assert.That(battle.Volleys.Count, Is.EqualTo(1));
        }

        [TestCase(899, false, 0)]
        [TestCase(900, false, 3)]
        [TestCase(900, true, 1)]
        public void B8_T72_To_T81_SequentialPrepaysAndRechecks(int energy, bool invalidate, int releases)
        {
            using var battle = new Battle("sequential", energy, 3);
            battle.Fire();
            if (energy >= 900)
            {
                Assert.That(battle.State().Prepaid, Is.True);
                Assert.That(battle.State().NextBarrel, Is.EqualTo(1));
                Assert.That(battle.Weapons.Flights.At(0).Ordinary.Launch.Barrel, Is.Zero);
            }
            if (invalidate) battle.Mount.Target = null;
            battle.Advance(20);
            Assert.That(battle.Volleys.Count, Is.EqualTo(releases));
            Assert.That(battle.Energy, Is.EqualTo(energy < 900 ? energy : 0));
            if (releases == 3)
            {
                Assert.That(battle.Volleys.Select(volley => volley.Step), Is.EqualTo(new[] { 5, 15, 25 }));
                Assert.That(battle.Volleys.Select(volley => volley.CostMJ), Is.EqualTo(new[] { 900d, 0, 0 }));
                Assert.That(battle.Volleys.All(volley => volley.WeaponStats.HullDamageHP == 600), Is.True);
            }
            if (invalidate) Assert.That(battle.Actions.Last().Reason, Is.EqualTo(P3ShotStatus.InvalidTarget));
        }

        [TestCase("beam.continuous", true)]
        [TestCase("beam.charged", true)]
        [TestCase("burst", true)]
        [TestCase("sequential", false)]
        public void B8_T41_T80_T83_To_T86_T89_RefitAndControlLossKeepCompletedWork(string model, bool manual)
        {
            using var battle = new Battle(model, barrels: manual ? 1 : 3, manual: manual);
            battle.Target();
            battle.Fire();
            int emissions = battle.Beams.Count;
            long launched = battle.Weapons.Flights.Created;
            double energy = battle.Energy;
            Assert.That(battle.State().Equipped[0].Id.IsValid, Is.True);
            if (manual) battle.Weapons.CancelManual(loseControl: true);
            else Assert.That(battle.Weapons.Equip(battle.Mount, 2, null), Is.True);
            battle.Advance(20);
            Assert.That(battle.Weapons.Flights.Created, Is.EqualTo(launched));
            Assert.That(battle.Beams.Count, Is.EqualTo(emissions));
            Assert.That(battle.Energy, Is.EqualTo(energy));
            Assert.That(battle.Actions.Last().Kind, Is.EqualTo(P3ActionEventKind.Cancelled));
        }

        [Test]
        public void B8_T61_T82_T87_LethalBeamPreventsLaterInstallationFromFiring()
        {
            using var battle = new Battle("beam.pulse", energy: 300);
            var enemy = battle.Target(shield: 0, hull: 1);
            var definition = new HullInstallation(new DefinitionId("diagnostic.enemy"), InstallationKind.Turret,
                InstallationCalibre.M, new Vector3(0, 40, 0), Quaternion.identity, 1, 180, 0, 180, -20, 70);
            var battery = battle.Weapons.Attach(enemy, FleetHullClass.F, new[] { definition });
            Assert.That(battle.Weapons.Equip(battery.Mounts[0], 0, SurvivalCatalog.Stock.DiagnosticWeapons.Models[0]), Is.True);
            battle.Combat.TrySetP3Resources(enemy.Snapshot.Id, new P3ResourceProfile(1, 0, 0, 0, 300, 0));
            battery.Mounts[0].Target = new Vector3(0, 290, 1000);
            battery.Mounts[0].RepeatAutomatic = true;
            battle.Fire();
            Assert.That(battle.Beams.Single().Destroyed, Is.True);
            Assert.That(battle.Weapons.Flights.Created, Is.Zero);
            Assert.That(enemy.Snapshot.Resources.LifeStatus, Is.EqualTo(ShipLifeStatus.Destroyed));
        }

        [Test]
        public void B8_T12_T14_T17_T18_MissUsesMaximumRangeAndEqualContactPrioritizesBlocker()
        {
            using (var miss = new Battle("beam.pulse"))
            {
                miss.Add(0, new Vector3(100, 250, 600), ShipSide.Enemy, rotation: Quaternion.Euler(0, 40, 0));
                miss.Fire();
                var ray = miss.Beams.Single();
                Assert.That(ray.Contact, Is.EqualTo(P3BeamContact.Miss));
                Assert.That(ray.ContactPoint.HasValue, Is.False);
                var axis = miss.Mount.Barrel(miss.Shooter.Snapshot.Kinematics, 0).Direction;
                Assert.That(ray.Direction, Is.EqualTo(math.normalize((double3)(float3)axis)));
                Assert.That(math.distance(ray.End, ray.Start), Is.EqualTo(6000).Within(1e-8));
                Assert.That(miss.Energy, Is.EqualTo(1700));
            }
            using var tie = new Battle("beam.pulse");
            var enemy = tie.Target(z: 300, station: true);
            var ally = tie.Target(ShipSide.Player, z: 300, station: true);
            tie.Fire();
            Assert.That(tie.Beams.Single().Contact, Is.EqualTo(P3BeamContact.Blocked));
            Assert.That(tie.Beams.Single().Target, Is.EqualTo(ally.Snapshot.Id));
            Assert.That(enemy.Snapshot.Resources.Shield, Is.EqualTo(500));
        }

        [Test]
        public void B8_T41_T84_T88_T89_FrameRateDoesNotChangeBeamRngOrState()
        {
            (int Step, double Energy, ulong Rng, P3BeamEvent[] Beams) Simulate(int fps)
            {
                using var battle = new Battle("beam.continuous", spread: 0.02f);
                battle.Target(velocity: new Vector3(0, 0, 15));
                battle.Request();
                for (int frame = 0; frame < 2 * fps; frame++) battle.Combat.AdvanceFrame(1d / fps);
                var state = battle.Weapons.CaptureWeaponState();
                Assert.That(state.Mounts.Single().Phase, Is.EqualTo(P3MountPhase.Cooldown));
                return (state.Step, battle.Energy, state.SpreadState, battle.Beams.ToArray());
            }
            var slow = Simulate(20);
            var fast = Simulate(120);
            Assert.That(slow.Step, Is.EqualTo(100));
            Assert.That(fast.Step, Is.EqualTo(slow.Step));
            Assert.That(fast.Energy, Is.EqualTo(slow.Energy));
            Assert.That(fast.Rng, Is.EqualTo(slow.Rng));
            Assert.That(fast.Beams.Select(beam => beam.End), Is.EqualTo(slow.Beams.Select(beam => beam.End)));

            using var renderer = new Battle("beam.continuous", manual: true);
            renderer.Request();
            renderer.Weapons.CancelManual();
            renderer.Advance();
            Assert.That(renderer.Beams, Is.Empty);
            renderer.Fire();
            renderer.Combat.QueueP3DiagnosticHit(renderer.Shooter.Snapshot.Id, float.MaxValue, float.MaxValue);
            renderer.Advance();
            Assert.That(renderer.Beams.Count, Is.EqualTo(1));
            Assert.That(renderer.Actions.Last().Reason, Is.EqualTo(P3ShotStatus.InvalidLaunch));
        }

        [Test]
        public void B8_T90_MixedPerformanceSeed41()
        {
            using var battle = new Battle("beam.continuous", barrels: 2, repeat: true);
            var target = battle.Target(shield: 3000, model: 4);
            var stock = SurvivalCatalog.Stock;
            var seed = new System.Random(41);
            int[] peak = new int[9];
            long candidates = 0, exact = 0, beamTicks = 0, weaponTicks = 0, battleTicks = 0;
            int hits = 0, impulses = 0, interceptions = 0, repairs = 0;
            battle.Weapons.Modules.Interception += _ => interceptions++;
            battle.Weapons.Modules.RepairApplied += _ => repairs++;
            var carriers = new List<ShipMotor>();
            for (int i = 0; i < 16; i++)
                carriers.Add(battle.Add(i == 0 ? 3 : i == 1 ? 0 : i % 7,
                    new Vector3(-1200 - i * 1200, 0, seed.Next(-150, 150)), ShipSide.Player,
                    energy: 6000, shield: 0));
            var repair = stock.DiagnosticModules.Find(new DefinitionId("module.b7.test.repair"));
            var pd = stock.DiagnosticModules.Find(new DefinitionId("module.b7.test.pd.1x1"));
            var repairCarrier = carriers[0];
            var repairPose = repairCarrier.Snapshot.Kinematics.Position;
            var damaged = carriers[1];
            Assert.That(battle.Weapons.Modules.TryEquip(repairCarrier.Snapshot.Id,
                repair.WithDiagnosticStats(new P3ModuleStats(1500, Vector3.zero, repairPerSecond: 300)), out _), Is.True);
            Assert.That(battle.Weapons.Modules.TryEquip(repairCarrier.Snapshot.Id, pd, out _), Is.True);
            battle.Combat.QueueP3DiagnosticHit(damaged.Snapshot.Id, 0, 200);
            var decoy = new GuidedParameters(GuidedFamily.Missile, GuidedFuse.Contact, 1, 10, 1, 25,
                20, 18000, 100, 0, 250, 0, true);
            var key = new DefinitionId("diagnostic.b8.decoy");
            var launch = new GuidedLaunch(target.Snapshot.Id, ShipSide.Enemy, ShotOrigin.Manual, key, key,
                target.Snapshot.Id, 0, 0, repairCarrier.Snapshot.Id,
                (float3)(repairPose + new Vector3(0, 250, 200)), new double3(0, 0, 1), default,
                2500, 1, 1, decoy, 100, 60);
            Assert.That(battle.Weapons.Flights.TryLaunchGuidedBatch(new[] { launch }, new InstanceId[1], () => true), Is.True);
            string[] keys = { "energy", "ballistic", "beam.pulse", "beam.charged", "burst", "sequential" };
            var models = keys.Select(keyName => stock.P3Weapons.B8Models.First(m => m.Id.Value == $"weapon.b8.test.{keyName}"))
                .Concat(stock.GuidedWeapons.Models).ToArray();
            for (int i = 0; i < models.Length; i++)
            {
                var carrier = carriers[i + 2];
                int barrels = i == 5 ? 3 : 1;
                var mount = new HullInstallation(new DefinitionId("diagnostic.b8.mixed"), InstallationKind.Turret,
                    InstallationCalibre.XL, new Vector3(0, 1200, 0), Quaternion.identity, barrels, 180, 0, 180, -20, 70);
                var battery = battle.Weapons.Attach(carrier, FleetHullClass.U, new[] { mount });
                var weapon = battery.Mounts[0];
                Assert.That(battle.Weapons.EquipVolley(weapon, models[i], models[i].BaseStats, barrels), Is.True);
                weapon.Target = carrier.Snapshot.Kinematics.Position + new Vector3(0, 1200, 3000);
                if (models[i].Mechanism == P3WeaponMechanism.Guided)
                {
                    var enemy = battle.Add(0, carrier.Snapshot.Kinematics.Position + new Vector3(0, 1200, 2000), ShipSide.Enemy);
                    weapon.LockedTarget = enemy.Snapshot.Id;
                }
                weapon.RepeatAutomatic = true;
            }
            for (int step = 1; step <= 120; step++)
            {
                battle.Advance(1);
                var metrics = battle.Weapons.BattleMetrics;
                int[] values = { metrics.Ordinary, metrics.Missiles, metrics.Torpedoes, metrics.ActiveBeams,
                    metrics.Charging, metrics.Bursts, metrics.Sequential, metrics.Installations, metrics.Targets };
                for (int i = 0; i < peak.Length; i++) peak[i] = Math.Max(peak[i], values[i]);
                hits += metrics.BeamHits;
                impulses += metrics.BeamImpulses;
                candidates += metrics.BeamCandidates;
                exact += metrics.BeamExact;
                beamTicks += metrics.BeamTime;
                weaponTicks += metrics.WeaponTime;
                battleTicks += metrics.BattleTime;
            }
            Assert.That(peak.Take(8).All(value => value > 0), Is.True, string.Join(",", peak));
            Assert.That(impulses, Is.GreaterThanOrEqualTo(2));
            Assert.That(hits, Is.GreaterThan(0));
            Assert.That(interceptions, Is.GreaterThan(0));
            Assert.That(repairs, Is.GreaterThan(0));
            double Milliseconds(long ticks) => ticks * 1000d / Clock.Frequency;
            TestContext.WriteLine(FormattableString.Invariant($"seed=41; steps=120; ships=20; mounts={peak[7]}; ordinaryPeak={peak[0]}; missilesPeak={peak[1]}; torpedoesPeak={peak[2]}; continuousPeak={peak[3]}; impulses={impulses}; chargingPeak={peak[4]}; burstsPeak={peak[5]}; sequentialPeak={peak[6]}; candidates={candidates}; exact={exact}; hits={hits}; interceptions={interceptions}; repairs={repairs}; beamMs={Milliseconds(beamTicks):F3}; weaponMs={Milliseconds(weaponTicks):F3}; combatMs={Milliseconds(battleTicks):F3}"));
        }

        [Test]
        public void B8_T88_T90_SpatialIndexMatchesExhaustiveAtFixedSeed()
        {
            List<P3BeamEvent> Simulate(Algorithm algorithm)
            {
                using var battle = new Battle("beam.continuous", barrels: 2, algorithm: algorithm, spread: 0.05f);
                var rng = new System.Random(41);
                for (int i = 0; i < 10; i++)
                    battle.Add(i % 7, new Vector3(1300 + i * 1200, 250, rng.Next(350, 700)), ShipSide.Enemy,
                        rotation: Quaternion.Euler(0, rng.Next(0, 360), 0));
                battle.Target(velocity: new Vector3(0, 0, 15));
                battle.Fire();
                long candidates = 0, exact = 0, beamTime = 0, weaponTime = 0, total = 0;
                int hits = 0;
                for (int i = 0; i < 19; i++)
                {
                    battle.Advance();
                    var tick = battle.Weapons.BattleMetrics;
                    candidates += tick.BeamCandidates;
                    exact += tick.BeamExact;
                    hits += tick.BeamHits;
                    beamTime += tick.BeamTime;
                    weaponTime += tick.WeaponTime;
                    total += tick.BattleTime;
                }
                TestContext.WriteLine(FormattableString.Invariant($"{algorithm}: ships=12 mounts=1 candidates={candidates} exact={exact} hits={hits} beam_ms={beamTime * 1000d / Clock.Frequency:F3} weapon_ms={weaponTime * 1000d / Clock.Frequency:F3} battle_on_weapon_ticks_ms={total * 1000d / Clock.Frequency:F3}"));
                return battle.Beams;
            }
            var grid = Simulate(Algorithm.Grid);
            var brute = Simulate(Algorithm.Exhaustive);
            Assert.That(grid.Count, Is.EqualTo(40));
            Assert.That(brute.Count, Is.EqualTo(grid.Count));
            for (int i = 0; i < grid.Count; i++)
            {
                Assert.That(grid[i].Target, Is.EqualTo(brute[i].Target));
                Assert.That(grid[i].Step, Is.EqualTo(brute[i].Step));
                Assert.That(math.distance(grid[i].End, brute[i].End), Is.LessThan(1e-8));
                Assert.That(grid[i].ShieldLostF, Is.EqualTo(brute[i].ShieldLostF));
                Assert.That(grid[i].HullLostHP, Is.EqualTo(brute[i].HullLostHP));
            }
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void PausedBeamInspectionIsReadOnlyAndMatchesEachBarrel(int barrels)
        {
            using var battle=new Battle("beam.continuous",barrels:barrels,spread:.02f);
            var victim=battle.Target();
            battle.Fire();
            battle.Combat.Movement.Paused=true;
            var state=victim.Snapshot.Resources;
            var spread=battle.Weapons.SpreadState;
            var energy=battle.Energy;
            Assert.AreEqual(barrels,battle.Beams.Count);
            for(int repeat=0;repeat<3;repeat++)
            for(int j=0;j<barrels;j++)
            {
                var ray=battle.Weapons.InspectBeam(battle.Mount,battle.Shooter.Snapshot,j);
                var actual=battle.Beams.Single(x=>x.Barrel==ray.Barrel);
                Assert.That(math.distance(ray.Start,actual.Start),Is.LessThan(1e-6));
                Assert.That(math.distance(ray.End,actual.End),Is.LessThan(1e-6));
                Assert.AreEqual(actual.Target,ray.Target);
            }
            Assert.AreEqual(barrels,battle.Beams.Count);
            Assert.AreEqual(spread,battle.Weapons.SpreadState);
            Assert.AreEqual(energy,battle.Energy);
            Assert.AreEqual(state.Shield,victim.Snapshot.Resources.Shield);
            Assert.AreEqual(state.Hull,victim.Snapshot.Resources.Hull);
        }

        [Test]
        public void FlightThrustReportsAccelerationAndBrakingWithoutContactVelocity()
        {
            using var battle=new Battle("ballistic");
            var motor=battle.Shooter;
            Assert.AreEqual(Vector3.zero,motor.FlightThrust);
            motor.Command=new MovementCommand(Vector3.forward,Vector3.zero);
            battle.Advance(3);
            Assert.Positive(motor.FlightThrust.z);
            motor.Command=new MovementCommand(Vector3.zero,Vector3.zero,true);
            battle.Advance(1);
            Assert.Negative(motor.FlightThrust.z);
            battle.Advance(10);
            Assert.That(motor.FlightThrust.magnitude,Is.LessThan(.001f));
        }

        [Test]
        public void ExchangingGunKeepsPivotAndBarrelCoordinates()
        {
            using var battle=new Battle("beam.pulse",barrels:3);
            var pose=battle.Shooter.Snapshot.Kinematics;
            var mount=battle.Mount;
            var before=Enumerable.Range(0,3).Select(i=>mount.Barrel(pose,i)).ToArray();
            mount.Geometry(pose,out var pivot,out var frame);
            var gun=SurvivalCatalog.Stock.P3Weapons.Models.Single(x=>x.Id.Value=="weapon.b8.test.ballistic");
            Assert.True(battle.Weapons.EquipVolley(mount,gun,gun.BaseStats,3));
            mount.Geometry(pose,out var next,out var rotation);
            Assert.AreEqual(pivot,next);
            Assert.AreEqual(frame,rotation);
            for(int j=0;j<3;j++)
            {
                Assert.AreEqual(before[j],mount.Barrel(pose,j));
                Assert.AreNotEqual(before[j].Muzzle,before[(j+1)%3].Muzzle);
            }
        }
    }
}
