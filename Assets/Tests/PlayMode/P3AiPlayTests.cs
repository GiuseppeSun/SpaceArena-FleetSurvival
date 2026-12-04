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
    public sealed class P3AiPlayTests
    {
        private static P3AiProfile Profile(int hull) => SurvivalCatalog.Stock.AiProfiles.DefaultFor((FleetHullClass)hull);

        private sealed class Battle : IDisposable
        {
            internal readonly CombatRun Combat = new();
            internal readonly P3WeaponRun Weapons;
            internal readonly P3AiDiagnosticRating Ratings = new();
            internal readonly P3AiRun Ai;

            internal Battle(bool stagger = true)
            {
                Weapons = new P3WeaponRun(Combat, seed: 41);
                Ai = Weapons.EnableAi(Ratings, stagger);
            }

            internal (ShipMotor Motor, P3Battery Battery) Add(int index, Vector3 position, ShipSide side = ShipSide.Player,
                double? br = 400, bool configure = true, HullInstallation[] mounts = null, bool reverse = false)
            {
                var hull = SurvivalCatalog.Stock.FleetHulls.Ships[index];
                var pose = new ShipKinematics(position, reverse ? Quaternion.Euler(0, 180, 0) : Quaternion.identity,
                    Vector3.zero, Vector3.zero);
                var motor = hull.Spawn(Combat, pose, side);
                var battery = Weapons.Attach(motor, hull.Class, mounts ?? Array.Empty<HullInstallation>());
                var stock = motor.Snapshot.Stats.P3Resources;
                Assert.That(Combat.TrySetP3Resources(battery.Source, new P3ResourceProfile(stock.MaxHullHP, 1000, 0, 3, 1000, 0)), Is.True);
                if (br.HasValue)
                    Ratings.Set(battery.Source, br.Value);
                if (configure)
                    Assert.That(Ai.Configure(battery, Profile(index)), Is.True);
                return (motor, battery);
            }

            internal InstanceId Target(int index, Vector3 position, double? br = 1000) =>
                Add(index, position, ShipSide.Enemy, br, configure: false).Battery.Source;

            internal void Advance(int steps)
            {
                for (int i = 0; i < steps; i++)
                    Combat.AdvanceStep();
            }

            internal P3AiSnapshot Read(P3Battery battery) => Ai.Capture(battery.Source);

            internal void Resources(P3Battery battery, float shield, double energy)
            {
                Assert.That(Combat.TrySetDiagnosticP3Shield(battery.Source, shield), Is.True);
                Assert.That(Combat.TrySetDiagnosticP3Energy(battery.Source, energy), Is.True);
            }

            internal void Kill(InstanceId target) =>
                Assert.That(Combat.QueueP3DiagnosticHit(target, float.MaxValue, float.MaxValue), Is.True);

            public void Dispose()
            {
                Weapons.Dispose();
                Combat.Dispose();
            }
        }

        private static HullInstallation Mount(string name, InstallationCalibre calibre, Vector3 position,
            float yaw = 0, int barrels = 1, InstallationKind kind = InstallationKind.Turret) =>
            new(new DefinitionId("mount.c1." + name), kind, calibre, position, Quaternion.Euler(0, yaw, 0),
                barrels, 900, 12, 45, -35, 45);

        private static P3WeaponModel Gun(InstallationCalibre calibre, float range = 6000, double cost = 1,
            P3FirePattern? pattern = null) =>
            new(new DefinitionId("weapon.c1.test"), "Test", calibre,
                new P3WeaponStats(cost, pattern.HasValue ? 0 : 60, range,
                    pattern?.IsBeam == true ? 0 : 900, 1, 1, pattern: pattern));

        private static void Equip(Battle battle, P3Battery battery, int install, P3WeaponModel gun, int count = 1) =>
            Assert.That(battle.Weapons.EquipVolley(battery.Mounts[install], gun, gun.BaseStats, count), Is.True);

        [Test]
        public void C1_T06_T08_T21_T25_T32_IndependentStateAndDestroyCleanup()
        {
            using var battle = new Battle();
            var (_, a) = battle.Add(0, Vector3.zero);
            var (_, b) = battle.Add(0, new Vector3(1500, 0, 0));
            var first = battle.Target(6, new Vector3(0, 0, 9000));
            var second = battle.Target(0, new Vector3(0, 0, -9000));
            Assert.That(battle.Ai.Configure(a, Profile(6)), Is.False);
            battle.Advance(25);

            Assert.That(battle.Read(a).Profile, Is.SameAs(battle.Read(b).Profile));
            Assert.That(battle.Read(a).Task.Target, Is.EqualTo(first));
            Assert.That(battle.Read(b).Task.Target, Is.EqualTo(first));
            Assert.That(battle.Ai.SetForcedAttackTarget(b.Source, a.Source), Is.False);
            Assert.That(battle.Ai.SetForcedAttackTarget(b.Source, second), Is.True);
            battle.Advance(1);
            Assert.That(battle.Read(b).Task.Source, Is.EqualTo(P3AiTargetSource.ForcedAttack));
            Assert.That(battle.Read(a).Task.Target, Is.EqualTo(first));

            battle.Kill(b.Source);
            battle.Kill(first);
            battle.Advance(1);
            Assert.That(battle.Read(b), Is.Null);
            Assert.That(battle.Ai.AssignedTo(first, ShipSide.Player), Is.Zero);
            Assert.That(battle.Ai.AssignedTo(second, ShipSide.Player), Is.Zero);
            Assert.That(battle.Read(a).Task.Target.IsValid, Is.False);
            battle.Advance(25);
            Assert.That(battle.Read(a).Task.Target, Is.EqualTo(second));
        }

        [Test]
        public void C1_T09_T20_EquippedCalibreRangeOverridesAndEffectiveWeaponRevisions()
        {
            using var battle = new Battle();
            var (_, source) = battle.Add(6, Vector3.zero, mounts: new[] {
                Mount("one", InstallationCalibre.XL, Vector3.forward * 600),
                Mount("two", InstallationCalibre.XL, Vector3.forward * 600),
                Mount("three", InstallationCalibre.XL, Vector3.forward * 600),
                Mount("empty", InstallationCalibre.XL, Vector3.forward * 600) });
            Assert.That(battle.Read(source).Loadout.Source, Is.EqualTo(P3AiCalibreSource.Unarmed));
            Equip(battle, source, 0, Gun(InstallationCalibre.M, 6000));
            Equip(battle, source, 1, Gun(InstallationCalibre.M, 4500));
            Equip(battle, source, 2, Gun(InstallationCalibre.M, 8000));
            battle.Advance(1);
            Assert.That(battle.Read(source).Loadout.Calibre, Is.EqualTo(InstallationCalibre.M));
            Assert.That(battle.Read(source).Loadout.WorkingRange, Is.EqualTo(4050).Within(1e-8));

            var original = Profile(6);
            Assert.That(battle.Ai.Configure(source, original.WithDiagnostics(Array.Empty<P3ModuleCarrier>(),
                InstallationCalibre.L, 4200, 2)), Is.True);
            Assert.That(battle.Read(source).Loadout.Source, Is.EqualTo(P3AiCalibreSource.OverrideUnavailable));
            Assert.That(battle.Read(source).Loadout.WorkingRange, Is.EqualTo(4200));
            var torpedo = SurvivalCatalog.Stock.GuidedWeapons.Models[1];
            Equip(battle, source, 3, torpedo);
            Assert.That(battle.Ai.Configure(source, original.WithDiagnostics(Array.Empty<P3ModuleCarrier>(),
                InstallationCalibre.M, null, 2)), Is.True);
            Assert.That(battle.Read(source).Loadout.Calibre, Is.EqualTo(InstallationCalibre.M));
            Assert.That(battle.Read(source).Loadout.Source, Is.EqualTo(P3AiCalibreSource.Override));
            Assert.That(battle.Ai.Configure(source, original), Is.True);
            Assert.That(battle.Read(source).Loadout.Calibre, Is.EqualTo(InstallationCalibre.L));
            Assert.That(battle.Read(source).Loadout.WorkingRange, Is.EqualTo(torpedo.BaseStats.RangeMetres * .9));
            Assert.Throws<InvalidOperationException>(() => original.WithDiagnostics(Array.Empty<P3ModuleCarrier>(),
                null, double.NaN, 2));
            Assert.That(battle.Read(source).Profile, Is.SameAs(original));
        }

        [TestCase(2400, false)]
        [TestCase(2100, true)]
        [TestCase(2250, true)]
        [TestCase(3000, false)]
        public void C1_T37_T44_ReassessmentUsesHysteresisAndForcedTargetWins(float distance, bool switches)
        {
            using var battle = new Battle();
            var (_, source) = battle.Add(3, Vector3.zero);
            var current = battle.Target(0, new Vector3(0, 0, 3000));
            battle.Advance(25);
            Assert.That(battle.Read(source).Task.Target, Is.EqualTo(current));
            var alternative = battle.Target(0, new Vector3(distance, 0, 0));
            battle.Advance(24);
            Assert.That(battle.Read(source).Task.Target, Is.EqualTo(current));
            battle.Advance(4);
            Assert.That(battle.Read(source).Task.Target, Is.EqualTo(switches ? alternative : current));
            Assert.That(battle.Ai.SetForcedAttackTarget(source.Source, current), Is.True);
            battle.Advance(100);
            Assert.That(battle.Read(source).Task.Target, Is.EqualTo(current));
            battle.Kill(current);
            battle.Advance(25);
            Assert.That(battle.Read(source).ForcedAttackTarget.IsValid, Is.False);
            Assert.That(battle.Read(source).Task.Target, Is.EqualTo(alternative));
        }

        [Test]
        public void C1_T30_T36_CategoryPreferenceFallbackAndAttackRunRetention()
        {
            using var battle = new Battle();
            var (_, source) = battle.Add(0, Vector3.zero, mounts: new[] { Mount("priority", InstallationCalibre.S, Vector3.forward * 40) });
            Equip(battle, source, 0, Gun(InstallationCalibre.S, 30));
            var heavy = battle.Target(6, new Vector3(0, 0, 2000));
            var distant = battle.Target(2, new Vector3(5000, 0, 0));
            battle.Advance(30);
            Assert.That(battle.Read(source).Task.Target, Is.EqualTo(distant));
            var near = battle.Target(0, new Vector3(1200, 0, 0));
            battle.Advance(55);
            Assert.That(battle.Read(source).Task.Target, Is.EqualTo(distant));
            battle.Kill(distant);
            battle.Advance(25);
            Assert.That(battle.Read(source).Task.Target, Is.EqualTo(near));
            battle.Kill(near);
            battle.Advance(25);
            Assert.That(battle.Read(source).Task.Target, Is.EqualTo(heavy));
        }

        [Test]
        public void C1_T33_T45_T58_BrDistributionForceOversubscriptionAndMissingRating()
        {
            using var battle = new Battle();
            var owners = Enumerable.Range(0, 6).Select(i => battle.Add(0, new Vector3((i - 3) * 100, 0, 0)).Battery).ToArray();
            var near = battle.Target(0, new Vector3(0, 0, 7000));
            var far = battle.Target(0, new Vector3(0, 0, 8500));
            battle.Advance(25);
            Assert.That(battle.Ai.AssignedTo(near, ShipSide.Player), Is.EqualTo(2000));
            Assert.That(battle.Ai.AssignedTo(far, ShipSide.Player), Is.EqualTo(400));
            var diverted = owners.Single(owner => battle.Read(owner).Task.Target == far);
            Assert.That(battle.Ai.SetForcedAttackTarget(diverted.Source, near), Is.True);
            battle.Advance(1);
            Assert.That(battle.Ai.AssignedTo(near, ShipSide.Player), Is.EqualTo(2400));
            Assert.That(battle.Ai.AssignedTo(far, ShipSide.Player), Is.Zero);
            Assert.That(battle.Read(diverted).Concentration, Is.EqualTo(P3AiConcentration.Exceeded));

            var (_, missing) = battle.Add(0, new Vector3(1100, 0, 0), br: null);
            battle.Advance(25);
            Assert.That(battle.Read(missing).Task.Target, Is.EqualTo(near));
            Assert.That(battle.Read(missing).Concentration, Is.EqualTo(P3AiConcentration.MissingRating));

            var (_, extra) = battle.Add(0, new Vector3(-1700, 0, 0), br: 6000);
            battle.Kill(far);
            battle.Advance(25);
            Assert.That(battle.Read(extra).Task.Target, Is.EqualTo(near));
            Assert.That(battle.Ai.AssignedTo(near, ShipSide.Player), Is.EqualTo(8400));
        }

        [Test]
        public void C1_T59_T67_T89_SynchronizedMountsKeepLocalTargetsAndFireDuringRetreat()
        {
            using var battle = new Battle();
            var (_, source) = battle.Add(6, Vector3.zero, mounts: new[] {
                Mount("main", InstallationCalibre.XL, Vector3.forward * 1100, barrels: 2),
                Mount("alt", InstallationCalibre.M, Vector3.right * 550, yaw: 90) });
            Equip(battle, source, 0, Gun(InstallationCalibre.XL), 2);
            Equip(battle, source, 1, Gun(InstallationCalibre.M));
            var main = battle.Target(6, new Vector3(0, 0, 4200));
            var local = battle.Target(0, new Vector3(2500, 0, 0));

            battle.Resources(source, 200, 1000);
            battle.Advance(30);
            var read = battle.Read(source);
            Assert.That(read.Intent.Mode, Is.EqualTo(P3AiMode.Retreat));
            Assert.That(read.Task.Target, Is.EqualTo(main));
            Assert.That(read.LocalTargets.Select(row => row.Target), Is.EqualTo(new[] { main, local }));
            Assert.That(source.Mounts[0].LastVolley.Projectiles.Count, Is.EqualTo(2));
            Assert.That(source.Mounts[1].LastVolley.Projectiles.Count, Is.EqualTo(1));
            Assert.That(source.Mounts[0].LastVolley.Origin, Is.EqualTo(ShotOrigin.Automatic));
        }

        [Test]
        public void C1_T34_T61_T66_T67_ForcedHeavyTargetStillRespectsEnergyAndFriendlyObstacles()
        {
            using var battle = new Battle(stagger: false);
            var (_, source) = battle.Add(3, Vector3.zero, mounts: new[] {
                Mount("safety", InstallationCalibre.S, Vector3.forward * 100, barrels: 2) });
            var (blocker, _) = battle.Add(3, new Vector3(0, 0, 550), configure: false);
            battle.Target(0, new Vector3(500, 0, 650));
            var forced = battle.Target(6, new Vector3(0, 0, 2200));
            Equip(battle, source, 0, Gun(InstallationCalibre.S), 2);
            battle.Ai.SetForcedAttackTarget(source.Source, forced);
            battle.Resources(source, 1000, 1.5);
            battle.Advance(5);
            var mount = source.Mounts[0];
            Assert.That(mount.LockedTarget, Is.EqualTo(forced));
            Assert.That(mount.LastAttempt, Is.EqualTo(P3ShotStatus.NoEnergy));
            Assert.That(battle.Weapons.Flights.Count, Is.Zero);
            Assert.That(battle.Read(source).Task.Target, Is.EqualTo(forced));
            battle.Resources(source, 1000, 10);
            battle.Advance(35);
            Assert.That(mount.LastVolley.Projectiles.Count, Is.EqualTo(2));
            Assert.That(blocker.Snapshot.Resources.Shield, Is.EqualTo(1000));
            Assert.That(battle.Weapons.Flights.Count, Is.Zero);
        }

        [Test]
        public void C1_T68_T70_ActiveBeamKeepsItsLockAndB9RevisionDoesNotResetTheAction()
        {
            using var battle = new Battle();
            var (_, source) = battle.Add(3, Vector3.zero, mounts: new[] {
                Mount("beam", InstallationCalibre.S, Vector3.forward * 250) });
            var pattern = new P3FirePattern(P3FireMode.Continuous, 2, durationSeconds: 1);
            Equip(battle, source, 0, Gun(InstallationCalibre.S, pattern: pattern));
            var original = battle.Target(0, new Vector3(0, 0, 3000));
            var alternate = battle.Target(1, new Vector3(500, 0, 2800));
            Assert.That(battle.Ai.SetForcedAttackTarget(source.Source, original), Is.True);
            battle.Advance(5);
            var mount = source.Mounts[0];
            var prior = mount.Snapshot(source.Source, 5);
            Assert.That(prior.Phase, Is.EqualTo(P3MountPhase.ActiveBeam));
            Assert.That(battle.Ai.SetForcedAttackTarget(source.Source, alternate), Is.True);
            var buff = SurvivalCatalog.Stock.EquipmentModules.Find(new DefinitionId("module.b9.test.targeting"));
            Assert.That(battle.Weapons.Equipment.TryApplyDiagnostic(source.Source, new[] {
                new P3EquipmentPlacement(default, buff, Vector2Int.zero, 0) }, out var error), Is.True, error);
            battle.Advance(5);
            Assert.That(battle.Read(source).Task.Target, Is.EqualTo(alternate));
            Assert.That(battle.Read(source).Loadout.WorkingRange, Is.EqualTo(5940).Within(.01));
            Assert.That(mount.LockedTarget, Is.EqualTo(original));
            Assert.That(mount.Phase(10), Is.EqualTo(P3MountPhase.ActiveBeam));
            battle.Kill(original);
            battle.Advance(5);
            Assert.That(mount.Phase(15), Is.EqualTo(P3MountPhase.Cooldown));
            battle.Advance(5);
            Assert.That(mount.LockedTarget, Is.EqualTo(alternate));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void C1_T68_T70_ChargingBurstAndSequentialKeepTheirAcquiredTarget(int action)
        {
            using var battle = new Battle(stagger: false);
            var (_, source) = battle.Add(3, Vector3.zero, mounts: new[] {
                Mount("active", InstallationCalibre.S, Vector3.forward * 250, barrels: 2) });
            var pattern = action switch
            {
                0 => new P3FirePattern(P3FireMode.Charged, 2, durationSeconds: .4),
                1 => new P3FirePattern(P3FireMode.Burst, 2, shots: 3, shotIntervalSeconds: .2),
                _ => new P3FirePattern(P3FireMode.Single, 2, sequence: P3BarrelSequence.Sequential, barrelIntervalSeconds: .2)
            };
            Equip(battle, source, 0, Gun(InstallationCalibre.S, pattern: pattern), 2);
            var primary = battle.Target(0, new Vector3(0, 0, 1600));
            var alternate = battle.Target(1, new Vector3(600, 0, 1400));
            battle.Ai.SetForcedAttackTarget(source.Source, primary);
            battle.Advance(5);
            var mount = source.Mounts[0];
            var expected = new[] { P3MountPhase.Charging, P3MountPhase.Burst, P3MountPhase.SequentialVolley };
            Assert.That(mount.Phase(5), Is.EqualTo(expected[action]));
            battle.Ai.SetForcedAttackTarget(source.Source, alternate);
            battle.Advance(5);
            Assert.That(mount.LockedTarget, Is.EqualTo(primary));
            Assert.That(mount.Phase(10), Is.EqualTo(expected[action]));
            battle.Advance(25);
            Assert.That(mount.LockedTarget, Is.EqualTo(alternate));
            Assert.That(mount.Phase(35), Is.EqualTo(P3MountPhase.Cooldown));
        }

        [Test]
        public void C1_T19_T111_T112_AllWeaponFamiliesAndB9RangeEffectShareTheCombatPhase()
        {
            using var battle = new Battle(stagger: false);
            var target = battle.Target(3, new Vector3(0, 250, 1400));
            var (support, supportBattery) = battle.Add(3, new Vector3(0, 0, -350));
            var (ally, _) = battle.Add(0, new Vector3(0, 0, -550), configure: false);
            var equipment = SurvivalCatalog.Stock.EquipmentModules;
            P3EquipmentPlacement Module(string id, int x) =>
                new(default, equipment.Find(new DefinitionId(id)), new Vector2Int(x, 0), 0);
            var condition = new P3ConditionDefinition(new DefinitionId("c1.shield"), P3ConditionResource.Shield,
                P3ConditionOperator.AtMost, .25, .2, 1, new[] {
                    new P3EquipmentEffect(new DefinitionId("c1.range"), P3EquipmentStat.WeaponRange, P3ModifierKind.Relative, .2) });
            var booster = new P3EquipmentModel(new DefinitionId("module.c1.temporary"), "Range", P3EquipmentCategory.Weapon,
                new[] { Vector2Int.zero }, 255, conditions: new[] { condition });
            Assert.That(battle.Weapons.Equipment.TryApplyDiagnostic(supportBattery.Source, new[] {
                Module("module.b7.test.pd.1x1", 0), Module("module.b7.test.repair", 2),
                Module("module.b9.test.reserve", 4) }, out var error), Is.True, error);
            battle.Resources(supportBattery, 0, 0);
            battle.Combat.QueueP3DiagnosticHit(ally.Snapshot.Id, float.MaxValue, 500);
            int beams = 0, repairs = 0;
            battle.Weapons.BeamApplied += _ => beams++;
            battle.Weapons.Modules.RepairApplied += _ => repairs++;
            var keys = new[] { "weapon.b8.test.energy", "weapon.b8.test.ballistic", "weapon.b6.test.missile",
                "weapon.b6.test.torpedo", "weapon.b8.test.beam.pulse" };
            var shooters = new List<P3Battery>();
            for (int i = 0; i < keys.Length; i++)
            {
                var (_, battery) = battle.Add(1, new Vector3((i - 2) * 145, 0, 0), mounts: new[] {
                    Mount("mixed", InstallationCalibre.XL, Vector3.up * 250) });
                var model = SurvivalCatalog.Stock.P3Weapons.Models.Single(entry => entry.Id.Value == keys[i]);
                Equip(battle, battery, 0, model);
                battle.Ai.SetForcedAttackTarget(battery.Source, target);
                shooters.Add(battery);
            }
            Assert.That(battle.Weapons.Equipment.TryApplyDiagnostic(shooters[0].Source, new[] {
                new P3EquipmentPlacement(default, booster, Vector2Int.zero, 0) }, out error), Is.True, error);
            battle.Resources(shooters[0], 200, 1000);
            var range = shooters[0].Mounts[0].EquippedWeapon.Stats.RangeMetres;
            battle.Advance(5);
            Assert.That(shooters.Select(battery => battery.Mounts[0].LastAttempt), Is.All.EqualTo(P3ShotStatus.Fired));
            Assert.That(beams, Is.EqualTo(1));
            Assert.That(repairs, Is.GreaterThanOrEqualTo(1));
            Assert.That(battle.Weapons.Flights.Count, Is.EqualTo(4));
            Assert.That(battle.Weapons.Flights.GuidedCount, Is.EqualTo(2));
            Assert.That(battle.Weapons.Equipment.Read(support.Snapshot.Id).Conditions.Values
                .Any(state => state.Phase == P3ConditionPhase.Active), Is.True);
            Assert.That(battle.Read(shooters[0]).Loadout.WorkingRange, Is.EqualTo(range * 1.08).Within(.01));
            battle.Advance(10);
            Assert.That(battle.Read(shooters[0]).Loadout.WorkingRange, Is.EqualTo(range * .9).Within(.01));
        }

        [TestCase(199f, 900d, 1)]
        [TestCase(950f, 99d, 2)]
        [TestCase(200f, 100d, 3)]
        [TestCase(250f, 200d, 0)]
        public void C1_T71_T79_T88_T91_ThresholdsAndBothResourcesMustRecover(float shield, double energy,
            int expectedReason)
        {
            var expected = (P3AiRetreatReason)expectedReason;
            using var battle = new Battle();
            var (_, source) = battle.Add(3, Vector3.zero);
            var target = battle.Target(0, new Vector3(0, 0, 4800));
            battle.Ai.SetForcedAttackTarget(source.Source, target);
            battle.Advance(10);
            battle.Resources(source, shield, energy);
            var transitions = new List<P3AiResourceEvent>();
            battle.Ai.ResourceChanged += transitions.Add;
            battle.Advance(5);
            Assert.That(battle.Read(source).RetreatReason, Is.EqualTo(expected));
            if (expected == P3AiRetreatReason.None)
            {
                Assert.That(transitions, Is.Empty);
                return;
            }

            Assert.That(transitions.Single().Reason, Is.EqualTo(expected));
            Assert.That(battle.Read(source).SavedTask.Target, Is.EqualTo(target));
            battle.Resources(source, 799, 1000);
            battle.Advance(5);
            Assert.That(battle.Read(source).Intent.Mode, Is.EqualTo(P3AiMode.Retreat));
            battle.Resources(source, 800, 590);
            battle.Advance(5);
            Assert.That(battle.Read(source).Intent.Mode, Is.EqualTo(P3AiMode.Retreat));
            battle.Resources(source, 800, 600);
            battle.Advance(5);
            Assert.That(battle.Read(source).Intent.Mode, Is.EqualTo(P3AiMode.Combat));
            Assert.That(battle.Read(source).Task.Target, Is.EqualTo(target));
        }

        [Test]
        public void C1_T75_T80_T87_ManualEnemyAbsentResourcesAndEffectiveB9Maxima()
        {
            using var battle = new Battle(stagger: false);
            var (motor, source) = battle.Add(3, Vector3.zero);
            var (_, enemy) = battle.Add(3, new Vector3(0, 0, 6000), ShipSide.Enemy);
            battle.Resources(source, 280, 1000);
            battle.Resources(enemy, 0, 0);
            var reserve = SurvivalCatalog.Stock.EquipmentModules.Find(new DefinitionId("module.b9.test.reserve"));
            Assert.That(battle.Weapons.Equipment.TryApplyDiagnostic(source.Source,
                new[] { new P3EquipmentPlacement(default, reserve, Vector2Int.zero, 0) }, out _), Is.True);
            battle.Advance(5);
            var b9 = battle.Weapons.Equipment.Read(source.Source);
            Assert.That(b9.Permanent.MaxShield, Is.EqualTo(1000));
            Assert.That(b9.Effective.MaxShield, Is.EqualTo(1500));
            Assert.That(battle.Read(source).ShieldRatio, Is.EqualTo(280d / 1500));
            Assert.That(battle.Read(source).Intent.Mode, Is.EqualTo(P3AiMode.Retreat));
            Assert.That(battle.Read(enemy).Intent.Mode, Is.EqualTo(P3AiMode.Combat));

            Assert.That(battle.Ai.SetManualOverride(source.Source, true), Is.True);
            battle.Advance(1);
            Assert.That(battle.Read(source).Intent.Mode, Is.EqualTo(P3AiMode.ManualOverride));
            Assert.That(battle.Read(source).Intent.RetreatDirection, Is.EqualTo(Vector3.zero));
            Assert.That(battle.Ai.SetManualOverride(source.Source, false), Is.True);
            battle.Advance(1);
            Assert.That(battle.Read(source).Intent.Mode, Is.EqualTo(P3AiMode.Retreat));

            Assert.That(battle.Weapons.Equipment.TryApplyDiagnostic(source.Source, Array.Empty<P3EquipmentPlacement>(), out _), Is.True);
            Assert.That(battle.Combat.TrySetP3Resources(source.Source, new P3ResourceProfile(1000, 0, 0, 0, 0, 0)), Is.True);
            battle.Combat.QueueP3DiagnosticHit(source.Source, 0, 990);
            battle.Advance(5);
            Assert.That(motor.Snapshot.Resources.Hull, Is.EqualTo(10));
            Assert.That(battle.Read(source).ShieldRatio, Is.Null);
            Assert.That(battle.Read(source).EnergyRatio, Is.Null);
            Assert.That(battle.Read(source).Intent.Mode, Is.EqualTo(P3AiMode.Combat));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void C1_T82_T83_OnlyThePresentResourceGatesRecovery(bool hasShield)
        {
            using var battle = new Battle(stagger: false);
            var (_, source) = battle.Add(3, Vector3.zero);
            var maxima = new P3ResourceProfile(1000, hasShield ? 1000 : 0, 0, 0, hasShield ? 0 : 1000, 0);
            Assert.That(battle.Combat.TrySetP3Resources(source.Source, maxima), Is.True);
            battle.Resources(source, hasShield ? 200 : 0, hasShield ? 0 : 100);
            battle.Advance(5);
            var retreat = battle.Read(source);
            Assert.That(retreat.Intent.Mode, Is.EqualTo(P3AiMode.Retreat));
            Assert.That(retreat.RetreatReason, Is.EqualTo(hasShield ? P3AiRetreatReason.Shield : P3AiRetreatReason.Energy));
            battle.Resources(source, hasShield ? 800 : 0, hasShield ? 0 : 600);
            battle.Advance(5);
            Assert.That(battle.Read(source).Intent.Mode, Is.EqualTo(P3AiMode.Combat));
        }

        [Test]
        public void C1_T24_T90_PointDefenseContinuesInRetreatAndKeepsOrdnanceOutOfShipTargets()
        {
            using var battle = new Battle(stagger: false);
            var (_, source) = battle.Add(3, Vector3.zero);
            var equipment = SurvivalCatalog.Stock.EquipmentModules;
            var pd = equipment.Find(new DefinitionId("module.b7.test.pd.1x1"));
            Assert.That(battle.Weapons.Equipment.TryApplyDiagnostic(source.Source, new[] {
                new P3EquipmentPlacement(default, pd, Vector2Int.zero, 0) }, out var error), Is.True, error);
            battle.Resources(source, 0, 0);
            battle.Advance(5);
            Assert.That(battle.Read(source).Intent.Mode, Is.EqualTo(P3AiMode.Retreat));

            var fixture = new DefinitionId("weapon.c1.pd-fixture");
            var hostile = new InstanceId(100001);
            var guidance = new GuidedParameters(GuidedFamily.Missile, GuidedFuse.Contact, 0, 1, 1, 25,
                20, 18000, 50, 0, 250, 0, true);
            var shot = new GuidedLaunch(hostile, ShipSide.Enemy, ShotOrigin.Manual, fixture, fixture, hostile, 0,
                1, source.Source, new double3(0, 200, 200), new double3(0, 0, 1), default, 2500, 1, 1,
                guidance, 100, 60);
            var launched = new InstanceId[1];
            Assert.That(battle.Weapons.Flights.TryLaunchGuidedBatch(new[] { shot }, launched, () => true), Is.True);
            Assert.That(battle.Ai.SetForcedAttackTarget(source.Source, launched[0]), Is.False);
            var interceptions = new List<P3PointDefenseEvent>();
            battle.Weapons.Modules.Interception += interceptions.Add;
            battle.Advance(20);
            Assert.That(interceptions.Single().Ordnance, Is.EqualTo(launched[0]));
            Assert.That(interceptions.Single().Destroyed, Is.True);
            Assert.That(battle.Read(source).Intent.Mode, Is.EqualTo(P3AiMode.Retreat));
            Assert.That(battle.Read(source).Task.Target.IsValid, Is.False);
        }

        [Test]
        public void C1_T93_T98_WeightedThreatsIgnoreCoincidentCentresWithoutPhysics()
        {
            using var battle = new Battle();
            battle.Add(3, Vector3.zero);
            battle.Target(0, Vector3.right * 100);
            battle.Target(0, Vector3.forward * 200);
            battle.Target(0, Vector3.zero);
            var contacts = new List<P3AiContact>();
            battle.Combat.CaptureAiContacts(contacts);
            var result = new P3AiGeometry().Retreat(contacts[0], contacts, Profile(3));
            Assert.That(result.x, Is.EqualTo(-2 / Math.Sqrt(5)).Within(1e-6));
            Assert.That(result.z, Is.EqualTo(-1 / Math.Sqrt(5)).Within(1e-6));
            Assert.That(result.magnitude, Is.EqualTo(1).Within(1e-6));
        }

        [Test]
        public void C1_T92_T101_RetreatDirectionAndOrientationAreFiniteAndDeterministic()
        {
            using var battle = new Battle();
            var (_, source) = battle.Add(3, Vector3.zero, mounts: new[] {
                Mount("aft", InstallationCalibre.S, Vector3.back * 200, yaw: 180, barrels: 2) });
            Equip(battle, source, 0, Gun(InstallationCalibre.S), 2);
            var first = battle.Target(0, new Vector3(0, 0, 3500));
            var second = battle.Target(0, new Vector3(0, 0, -3500));
            battle.Resources(source, 0, 1000);
            battle.Advance(30);
            var state = battle.Read(source);
            Assert.That(state.Intent.RetreatDirection, Is.EqualTo(Vector3.back));
            Assert.That(Vector3.Dot(state.Intent.PreferredOrientation.Value * Vector3.forward, Vector3.forward), Is.LessThan(-.9f));
            battle.Kill(first);
            battle.Advance(5);
            Assert.That(battle.Read(source).Intent.RetreatDirection, Is.EqualTo(Vector3.forward));
            battle.Kill(second);
            battle.Advance(5);
            Assert.That(battle.Read(source).Intent.RetreatDirection, Is.EqualTo(Vector3.zero));
        }

        [Test]
        public void C1_T102_T110_FixedPhasesFrameRateAndPause()
        {
            using var a = new Battle();
            using var b = new Battle();
            for (int i = 0; i < 10; i++)
            {
                a.Add(3, new Vector3(i * 650, 0, 0));
                b.Add(3, new Vector3(i * 650, 0, 0));
            }
            a.Target(0, new Vector3(0, 0, 8000));
            b.Target(0, new Vector3(0, 0, 8000));
            a.Combat.Movement.Paused = true;
            a.Combat.AdvanceFrame(1);
            Assert.That(a.Ai.Metrics.ResourceChecks, Is.Zero);
            a.Combat.Movement.Paused = false;
            for (int i = 0; i < 40; i++) a.Combat.AdvanceFrame(1d / 20);
            for (int i = 0; i < 240; i++) b.Combat.AdvanceFrame(1d / 120);
            Assert.That(a.Combat.Movement.StepNumber, Is.EqualTo(100));
            Assert.That(a.Ai.Metrics.ResourceChecks, Is.EqualTo(200));
            Assert.That(a.Ai.Metrics.Searches, Is.EqualTo(10));
            Assert.That(a.Ai.Metrics.Reassessments, Is.EqualTo(10));
            Assert.That(a.Ai.Metrics.TargetChanges, Is.EqualTo(b.Ai.Metrics.TargetChanges));
            Assert.That(a.Ai.Capture(new InstanceId(1)).Task.Target, Is.EqualTo(b.Ai.Capture(new InstanceId(1)).Task.Target));
            Assert.That(Enumerable.Range(1, 10).Select(i => a.Ai.Capture(new InstanceId(i)).NextResource).Distinct().Count(),
                Is.EqualTo(5));
        }

        [TestCase(12)]
        [TestCase(50)]
        [TestCase(100)]
        [TestCase(200)]
        public void C1_T102_T109_P3ProfilingSeed41(int ships)
        {
            foreach (bool stagger in new[] { true, false })
            {
                using var battle = new Battle(stagger);
                var random = new System.Random(41);
                var fixture = new[] { Mount("profile", InstallationCalibre.S, Vector3.forward * 45, kind: InstallationKind.Gimbal) };
                for (int i = 0; i < ships; i++)
                {
                    bool enemy = i % 2 == 1;
                    int slot = i / 2;
                    var position = new Vector3((slot % 20 - 10) * 390 + random.Next(-40, 41), 0,
                        (enemy ? 1 : -1) * (2400 + 300 * (slot / 20)) + random.Next(-40, 41));
                    var (_, battery) = battle.Add(i % 4 == 2 ? 3 : 0, position,
                        enemy ? ShipSide.Enemy : ShipSide.Player, mounts: fixture, reverse: enemy);
                    Equip(battle, battery, 0, Gun(InstallationCalibre.S, 7500));
                }

                var samples = new long[100];
                long battleTicks = 0;
                for (int i = 0; i < samples.Length; i++)
                {
                    battle.Advance(1);
                    var sample = battle.Ai.Metrics;
                    samples[i] = sample.LastStrategicTime + sample.LastLocalTime;
                    battleTicks += battle.Weapons.BattleMetrics.BattleTime;
                }
                var totals = battle.Ai.Metrics;
                Array.Sort(samples);
                double ms = 1000d / Clock.Frequency;
                TestContext.WriteLine(string.Join(" ", new[]
                {
                    $"C1-PROFILE ships={ships} phase={stagger} active={battle.Ai.Count} search={totals.Searches} reassess={totals.Reassessments}",
                    $"strategicCandidates={totals.StrategicCandidates} localCandidates={totals.LocalCandidates} requests={totals.LocalRequests}",
                    $"assignments={battle.Ai.AssignmentCount} changes={totals.TargetChanges} resourceChecks={totals.ResourceChecks} transitions={totals.ResourceTransitions}",
                    FormattableString.Invariant($"searchMs={totals.SearchTime * ms:F4} localMs={totals.LocalTime * ms:F4} ratingMs={totals.RatingTime * ms:F4}"),
                    FormattableString.Invariant($"resourceMs={totals.ResourceTime * ms:F4} intentMs={totals.IntentTime * ms:F4} meanMs={samples.Average() * ms:F4}"),
                    FormattableString.Invariant($"p95Ms={samples[94] * ms:F4} maxUpdates={totals.MaximumUpdatesPerTick} combatMs={battleTicks * ms:F4}")
                }));
                Assert.That(battle.Ai.AssignmentCount, Is.EqualTo(ships));
                Assert.That(totals.ResourceChecks, Is.EqualTo(ships * 20));
                Assert.That(totals.LocalRequests, Is.GreaterThan(0));
            }
        }
    }
}
