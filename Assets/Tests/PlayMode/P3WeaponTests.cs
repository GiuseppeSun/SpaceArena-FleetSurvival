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

namespace FleetSurvival.PlayMode.Tests
{
    public sealed class P3WeaponTests
    {
        private static FleetHull Hull(string id) =>
            SurvivalCatalog.Stock.FleetHulls.Get(new DefinitionId("hull.p3." + id));
        private static P3WeaponModel Model(InstallationCalibre calibre = InstallationCalibre.S) =>
            SurvivalCatalog.Stock.DiagnosticWeapons.Models[(int)calibre];
        private static ShipKinematics Pose(Quaternion rotation) =>
            new(Vector3.zero, rotation, Vector3.zero, Vector3.zero);

        private static void ConfigureEnergy(CombatRun combat, ShipMotor motor, float energy)
        {
            var profile = motor.Snapshot.Stats.P3Resources;
            Assert.That(combat.TrySetP3Resources(motor.Snapshot.Id, new P3ResourceProfile(profile.MaxHullHP,
                profile.MaxShieldF, profile.ShieldRecoveryFPerSecond, profile.ShieldRecoveryDelaySeconds,
                energy, 0)), Is.True);
        }

        private static void Step(CombatRun combat, int steps = 5)
        {
            for (int i = 0; i < steps; i++)
                combat.AdvanceStep();
        }

        private static void Aim(P3Mount mount, ShipMotor motor, float azimuth = 0, float elevation = 0,
            float range = 350)
        {
            mount.Geometry(motor.Snapshot.Kinematics, out var pivot, out var frame);
            mount.Target = pivot + frame * P3MountAim.Direction(azimuth, elevation) * range;
        }

        [Test]
        public void B4_T01_T02_CalibresAndDiagnosticModels()
        {
            var models = SurvivalCatalog.Stock.DiagnosticWeapons.Models;
            Assert.That(models.Count, Is.EqualTo(4));
            for (int mount = 0; mount < 4; mount++)
                for (int weapon = 0; weapon < 4; weapon++)
                    Assert.That(P3WeaponModel.Fits(models[weapon].Calibre, models[mount].Calibre), Is.EqualTo(weapon <= mount));
            foreach (var unknown in new[] { (InstallationCalibre)(-1), (InstallationCalibre)4 })
            {
                Assert.That(P3WeaponModel.Fits(unknown, InstallationCalibre.XL), Is.False);
                Assert.That(P3WeaponModel.Fits(InstallationCalibre.S, unknown), Is.False);
            }
            Assert.That(Model(InstallationCalibre.XL).Preferences,
                Is.EqualTo(P3TargetClasses.E | P3TargetClasses.A | P3TargetClasses.Base));
            var json = Resources.Load<TextAsset>(P3DiagnosticWeaponCatalog.ResourceName).text;
            Assert.Throws<InvalidOperationException>(() => new P3DiagnosticWeaponCatalog(new CatalogDocument(
                P3DiagnosticWeaponCatalog.ResourceName, json.Replace("\"calibre\": \"XL\"", "\"calibre\": \"M10\""))));
        }

        [TestCase("wasp", "S", "", 1)]
        [TestCase("ural", "MM", "", 2)]
        [TestCase("mercury", "MM", "M", 3)]
        [TestCase("broiler", "MMM", "MM", 5)]
        [TestCase("kurdyches", "MMMMMMM", "LLL", 13)]
        [TestCase("viser", "", "LLLLLLLLM", 17)]
        [TestCase("gautam", "LLLLLL", "XXX", 15)]
        public void B4_T03_AcceptedMountMap(string id, string gimbals, string turrets, int barrels)
        {
            var mounts = Hull(id).Installations;
            Assert.That(string.Concat(mounts.Where(m => m.Kind == InstallationKind.Gimbal)
                .Select(m => m.Calibre.ToString()[0])), Is.EqualTo(gimbals));
            Assert.That(string.Concat(mounts.Where(m => m.Kind == InstallationKind.Turret)
                .Select(m => m.Calibre.ToString()[0])), Is.EqualTo(turrets));
            Assert.That(mounts.Sum(m => m.Barrels), Is.EqualTo(barrels));
            Assert.That(SurvivalCatalog.Stock.FleetHulls.Base.ProvisionalInstallations
                .Sum(p => p.BarrelsPerInstallation * p.Count), Is.EqualTo(17));
        }

        [TestCase("kurdyches", 2)]
        [TestCase("gautam", 3)]
        public void B4_T04_To_T10_AtomicSlotChanges(string id, int capacity)
        {
            var spec = Hull(id).Installations.First(d => d.Kind == InstallationKind.Turret);
            var mount = new P3Mount(spec);
            var another = new P3Mount(spec);
            var model = Model();
            var first = new P3InstalledWeapon(new InstanceId(1), model, model.BaseStats);
            var second = new P3InstalledWeapon(new InstanceId(2), model, model.BaseStats);
            var differentModel = new P3WeaponModel(new DefinitionId("weapon.fixture.s"), "fixture",
                InstallationCalibre.S, model.BaseStats);
            var differentStats = new P3WeaponStats(301, 60, 4000, 900, 1, 1);
            Assert.That(mount.TrySetSlot(capacity - 1, first), Is.True);
            Assert.That(mount.TrySetSlot(capacity, second), Is.False);
            Assert.That(mount.TryEquip(new P3InstalledWeapon[capacity + 1]), Is.False);
            Assert.That(mount.TrySetSlot(0, first), Is.False);
            Assert.That(mount.TrySetSlot(0, new P3InstalledWeapon(second.Id, Model(InstallationCalibre.M),
                model.BaseStats)), Is.False);
            Assert.That(mount.TrySetSlot(0, new P3InstalledWeapon(second.Id, differentModel, model.BaseStats)), Is.False);
            Assert.That(mount.TrySetSlot(0, new P3InstalledWeapon(second.Id, model, differentStats)), Is.False);
            Assert.That(mount.TrySetSlot(0, new P3InstalledWeapon(second.Id, model,
                new P3WeaponStats(double.NaN, 60, 4000, 900, 1, 1))), Is.False);
            Assert.That(mount.At(0), Is.Null);
            Assert.That(mount.At(capacity - 1), Is.SameAs(first));
            Assert.That(mount.CostMJ, Is.EqualTo(300));
            Assert.That(another.EquippedCount, Is.Zero);
            Assert.That(mount.TrySetSlot(0, second), Is.True);
            Assert.That(spec.SlotId(0), Is.Not.EqualTo(spec.SlotId(capacity - 1)));
        }

        [TestCase("wasp", "nose.1", 180)]
        [TestCase("ural", "nose.1", 120)]
        [TestCase("gautam", "port.1", 60)]
        [TestCase("mercury", "dorsal", 60)]
        [TestCase("kurdyches", "dorsal.1", 30)]
        [TestCase("gautam", "dorsal.1", 10)]
        public void B4_T11_T14_InstallationControlsAngularSpeed(string id, string mountId, float speed)
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat);
            var hull = Hull(id);
            var motor = hull.Spawn(combat, Pose(Quaternion.Euler(12, -42, 33)));
            var mount = weapons.Attach(motor, hull.Class, hull.Installations).Mounts.First(m => m.Definition.Id.Value == mountId);
            Assert.That(weapons.Equip(mount, 0, Model()), Is.True);
            Aim(mount, motor, 28);
            Step(combat, 4);
            Assert.That(mount.LocalAim, Is.EqualTo(Vector3.forward));
            Step(combat, 1);
            Assert.That(P3MountAim.Angle(Vector3.forward, mount.LocalAim), Is.EqualTo(speed * 0.1f).Within(0.001f));
            Assert.That(mount.AimStatus, Is.EqualTo(P3ShotStatus.Traversing));
        }

        [Test]
        public void B4_T12_T13_SectorBoundariesAndElevationStop()
        {
            var gimbal = Hull("wasp").Installations[0];
            var turret = Hull("gautam").Installations.Last();
            Assert.That(P3MountAim.Contains(gimbal, P3MountAim.Direction(30, 0)), Is.True);
            Assert.That(P3MountAim.Contains(gimbal, P3MountAim.Direction(0, 30.05f)), Is.False);
            foreach (float yaw in new[] { -180f, -90f, 0f, 90f, 180f })
            {
                Assert.That(P3MountAim.Contains(turret, P3MountAim.Direction(yaw, -20)), Is.True);
                Assert.That(P3MountAim.Contains(turret, P3MountAim.Direction(yaw, 70)), Is.True);
                Assert.That(P3MountAim.Contains(turret, P3MountAim.Direction(yaw, -20.05f)), Is.False);
                Assert.That(P3MountAim.Contains(turret, P3MountAim.Direction(yaw, 70.05f)), Is.False);
            }
            var current = P3MountAim.Direction(-90, 70);
            var target = P3MountAim.Direction(90, 70);
            for (int i = 0; i < 80; i++)
            {
                var next = P3MountAim.Advance(turret, current, target, 0.1f);
                Assert.That(P3MountAim.Contains(turret, next), Is.True);
                Assert.That(P3MountAim.Angle(current, next), Is.LessThanOrEqualTo(1.001f));
                current = next;
            }
            Assert.That(P3MountAim.Angle(current, target), Is.LessThan(0.001f));
        }

        [Test]
        public void B4_T16_T19_DiagnosticInputsAcceptSignedAngles()
        {
            Assert.That(FleetHullArena.TryAimAngles("-180", "-20", out var angles), Is.True);
            Assert.That(angles, Is.EqualTo(new Vector2(-180, -20)));
            Assert.That(FleetHullArena.TryAimAngles("180", "70", out _), Is.True);
            Assert.That(FleetHullArena.TryAimAngles("0", "-30", out _), Is.True,
                "The simulator should report an outside-sector diagnostic after parsing.");
            Assert.That(FleetHullArena.TryAimAngles("181", "0", out _), Is.False);
            Assert.That(FleetHullArena.TryAimAngles("0", "-91", out _), Is.False);
            Assert.That(FleetHullArena.TryAimAngles("NaN", "0", out _), Is.False);
        }

        [TestCase("kurdyches", "port.1", -1, 0, 0)]
        [TestCase("kurdyches", "starboard.1", 1, 0, 0)]
        [TestCase("kurdyches", "aft", 0, 0, -1)]
        [TestCase("gautam", "port.1", -1, 0, 0)]
        [TestCase("gautam", "starboard.1", 1, 0, 0)]
        [TestCase("viser", "aft", 0, 0, -1)]
        [TestCase("broiler", "ventral", 0, -1, 0)]
        public void B4_T15_To_T19_RotatedHullAndPhysicalShielding(string id, string mountId,
            float x, float y, float z)
        {
            using var combat = new CombatRun();
            var rotation = Quaternion.Euler(17, 26, -32);
            var hull = Hull(id);
            var motor = hull.Spawn(combat, Pose(rotation));
            var mount = new P3Mount(hull.Installations.First(m => m.Id.Value == mountId));
            var pose = motor.Snapshot.Kinematics;
            mount.Geometry(pose, out var pivot, out var frame);
            var outward = rotation * new Vector3(x, y, z);
            var box = (BoxCollider)motor.HullCollider;
            if (mount.Definition.Kind == InstallationKind.Gimbal)
                Assert.That(Vector3.Dot(frame * Vector3.forward, outward), Is.GreaterThan(0.999f));
            else if (mountId == "ventral")
                Assert.That(Vector3.Dot(frame * Vector3.up, outward), Is.GreaterThan(0.999f));
            else
                Assert.That(Vector3.Dot(frame * Vector3.forward, outward), Is.GreaterThan(0.999f));
            var normal = frame * (mount.Definition.Kind == InstallationKind.Gimbal ? Vector3.forward : Vector3.up);
            Assert.That(P3OwnHullLine.Blocked(box, pivot, normal, 4000), Is.False);
            Assert.That(P3OwnHullLine.Blocked(box, pivot, -normal, 4000), Is.True);
        }

        [Test]
        public void B4_T20_OneBlockedBarrelRejectsWholeVolley()
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat);
            var motor = Hull("ural").Spawn(combat, Pose(Quaternion.identity));
            ConfigureEnergy(combat, motor, 600);
            var def = new HullInstallation(new DefinitionId("edge"), InstallationKind.Turret, InstallationCalibre.L,
                new Vector3(4.7f, 2.5f, 0), Quaternion.identity, 2, 30, 0, 180, -20, 70);
            var battery = weapons.Attach(motor, FleetHullClass.D, new[] { def });
            var mount = battery.Mounts[0];
            Assert.That(weapons.Equip(mount, 0, Model()), Is.True);
            Assert.That(weapons.Equip(mount, 1, Model()), Is.True);
            Aim(mount, motor, 0, -12);
            Step(combat, 25);
            var box = (BoxCollider)motor.HullCollider;
            var a = mount.Barrel(motor.Snapshot.Kinematics, 0);
            var b = mount.Barrel(motor.Snapshot.Kinematics, 1);
            Assert.That(P3OwnHullLine.Blocked(box, a.Breech, a.Direction, 4000), Is.True);
            Assert.That(P3OwnHullLine.Blocked(box, b.Breech, b.Direction, 4000), Is.False);
            Assert.That(battery.Request(0, ShotOrigin.Automatic), Is.True);
            Step(combat);
            Assert.That(mount.LastAttempt, Is.EqualTo(P3ShotStatus.SelfBlocked));
            Assert.That(weapons.Flights.Created, Is.Zero);
            Assert.That(motor.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(600));
            Assert.That(mount.Ready(combat.Movement.StepNumber), Is.True);
        }

        [TestCase("wasp", 0, 600, 0, 600, P3ShotStatus.Empty)]
        [TestCase("wasp", 1, 600, 1, 300, P3ShotStatus.Fired)]
        [TestCase("kurdyches", 2, 601, 2, 1, P3ShotStatus.Fired)]
        [TestCase("gautam", 3, 900, 3, 0, P3ShotStatus.Fired)]
        [TestCase("gautam", 1, 600, 1, 300, P3ShotStatus.Fired)]
        [TestCase("kurdyches", 2, 300, 0, 300, P3ShotStatus.NoEnergy)]
        [TestCase("kurdyches", 2, 599, 0, 599, P3ShotStatus.NoEnergy)]
        [TestCase("kurdyches", 2, 600, 2, 0, P3ShotStatus.Fired)]
        public void B4_T21_To_T30_T35_T36_EnergyAndSynchronousFlights(string id, int slots, float energy,
            int spawned, double remaining, object expected)
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat, 1);
            var hull = Hull(id);
            var motor = hull.Spawn(combat, Pose(Quaternion.identity));
            ConfigureEnergy(combat, motor, energy);
            var definition = hull.Installations.Last();
            var battery = weapons.Attach(motor, hull.Class, new[] { definition });
            var mount = battery.Mounts[0];
            for (int i = definition.Barrels - slots; i < definition.Barrels; i++)
                Assert.That(weapons.Equip(mount, i, Model(definition.Calibre)), Is.True);
            Aim(mount, motor);
            var volleys = new List<P3Volley>();
            battery.VolleyFired += volleys.Add;
            long nextId = combat.Movement.RunIds.LastReserved + 1;
            Assert.That(battery.Request(0, ShotOrigin.Automatic), Is.True);
            Step(combat);
            Assert.That(mount.LastAttempt, Is.EqualTo(expected));
            Assert.That(motor.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(remaining));
            Assert.That(weapons.Flights.Count, Is.EqualTo(spawned));
            Assert.That(volleys.Count, Is.EqualTo(spawned == 0 ? 0 : 1));
            if (spawned == 0)
            {
                Assert.That(combat.Movement.RunIds.LastReserved, Is.EqualTo(nextId - 1));
                Assert.That(mount.Ready(combat.Movement.StepNumber), Is.EqualTo(slots > 0));
                return;
            }
            var volley = volleys.Single();
            Assert.That(volley.Step, Is.EqualTo(5));
            Assert.That(volley.CostMJ, Is.EqualTo(slots * 300));
            Assert.That(volley.WeaponStats.ShieldDamageF, Is.EqualTo(1));
            Assert.That(volley.WeaponStats.HullDamageHP, Is.EqualTo(1));
            for (int i = 0; i < spawned; i++)
            {
                ref readonly var projectile = ref weapons.Flights.At(i);
                var (_, muzzle, direction) = mount.Barrel(motor.Snapshot.Kinematics, definition.Barrels - slots + i);
                Assert.That(math.distance(projectile.Position, (double3)(float3)muzzle), Is.LessThan(0.001));
                Assert.That(math.distance(projectile.Velocity, (double3)(float3)(direction * 900)), Is.LessThan(0.001));
                Assert.That(projectile.Id, Is.EqualTo(volley.Projectiles[i]));
                Assert.That(projectile.Id.Value, Is.EqualTo(nextId + i));
            }
            Step(combat, 1);
            var firstFlight = weapons.Flights.At(0);
            var firstBarrel = mount.Barrel(motor.Snapshot.Kinematics, definition.Barrels - slots);
            Assert.That(math.distance(firstFlight.Position, (double3)(float3)firstBarrel.Muzzle), Is.EqualTo(18).Within(0.01));
            Assert.That(battery.Request(0, ShotOrigin.Automatic), Is.True);
            Step(combat, 4);
            Assert.That(mount.LastAttempt, Is.EqualTo(P3ShotStatus.Cooldown));
            Step(combat, 44);
            Assert.That(mount.Ready(54), Is.False);
            Step(combat, 1);
            Assert.That(mount.Ready(55), Is.True);
        }

        [Test]
        public void B4_T31_To_T33_StableOrderWithoutEnergyReservation()
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat);
            var hull = Hull("kurdyches");
            var motor = hull.Spawn(combat, Pose(Quaternion.identity));
            ConfigureEnergy(combat, motor, 600);
            var definitions = hull.Installations.Where(m => m.Kind == InstallationKind.Turret).ToArray();
            var battery = weapons.Attach(motor, hull.Class, definitions);
            var order = new List<DefinitionId>();
            battery.VolleyFired += volley => order.Add(volley.Installation);
            for (int i = 0; i < 3; i++)
            {
                Aim(battery.Mounts[i], motor);
                Assert.That(weapons.Equip(battery.Mounts[i], 0, Model()), Is.True);
            }
            Assert.That(weapons.Equip(battery.Mounts[1], 1, Model()), Is.True);
            for (int i = 2; i >= 0; i--)
                Assert.That(battery.Request(i, ShotOrigin.Automatic), Is.True);
            Step(combat);
            Assert.That(order, Is.EqualTo(new[] { definitions[0].Id, definitions[2].Id }));
            Assert.That(weapons.Flights.Count, Is.EqualTo(2));
            Assert.That(motor.Snapshot.P3WeaponEnergyMJ, Is.Zero);
            Assert.That(battery.Mounts[1].LastAttempt, Is.EqualTo(P3ShotStatus.NoEnergy));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void B4_T34_InvalidLaunchIsAtomic(bool insufficientCapacity)
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat, 1, elasticCapacity: false);
            var hull = Hull("kurdyches");
            var motor = hull.Spawn(combat, Pose(Quaternion.identity));
            ConfigureEnergy(combat, motor, 600);
            var def = hull.Installations.Last();
            if (!insufficientCapacity)
                def = new HullInstallation(def.Id, def.Kind, def.Calibre, Vector3.right * 200000, def.Orientation,
                    def.Barrels, def.DegreesPerSecond, 0, 180, -20, 70);
            var battery = weapons.Attach(motor, hull.Class, new[] { def });
            var mount = battery.Mounts[0];
            Aim(mount, motor);
            Assert.That(weapons.Equip(mount, 0, Model()), Is.True);
            if (insufficientCapacity)
                Assert.That(weapons.Equip(mount, 1, Model()), Is.True);
            long before = combat.Movement.RunIds.LastReserved;
            Assert.That(battery.Request(0, ShotOrigin.Automatic), Is.True);
            Step(combat);
            Assert.That(mount.LastAttempt, Is.EqualTo(P3ShotStatus.InvalidLaunch));
            Assert.That(motor.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(600));
            Assert.That(weapons.Flights.Created, Is.Zero);
            Assert.That(combat.Movement.RunIds.LastReserved, Is.EqualTo(before));
            Assert.That(mount.LastVolley, Is.Null);
            Assert.That(mount.Ready(5), Is.True);
        }

        [TestCase("wasp", "nose.1", true)]
        [TestCase("ural", "nose.1", true)]
        [TestCase("mercury", "nose.1", true)]
        [TestCase("broiler", "nose.1", true)]
        [TestCase("broiler", "ventral", false)]
        [TestCase("kurdyches", "port.1", false)]
        [TestCase("kurdyches", "aft", false)]
        [TestCase("viser", "aft", false)]
        [TestCase("gautam", "port.1", false)]
        public void B4_T37_T38_CommandSourcesAndManualCancellation(string id, string mountId, bool manual)
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat);
            var hull = Hull(id);
            var motor = hull.Spawn(combat, Pose(Quaternion.identity));
            var spec = hull.Installations.First(m => m.Id.Value == mountId);
            var battery = weapons.Attach(motor, hull.Class, new[] { spec });
            var mount = battery.Mounts[0];
            Assert.That(weapons.Equip(mount, 0, Model()), Is.True);
            Aim(mount, motor);
            Assert.That(battery.AllowedOrigin(mount), Is.EqualTo(ShotOrigin.Automatic));
            battery.Piloted = true;
            Assert.That(battery.AllowedOrigin(mount), Is.EqualTo(manual ? ShotOrigin.Manual : ShotOrigin.Automatic));
            Assert.That(battery.Request(0, manual ? ShotOrigin.Automatic : ShotOrigin.Manual), Is.False);
            if (!manual)
                return;
            Assert.That(battery.Request(0, ShotOrigin.Manual), Is.True);
            weapons.CancelManual();
            combat.Movement.Paused = true;
            Step(combat);
            Assert.That(combat.Movement.StepNumber, Is.Zero);
            combat.Movement.Paused = false;
            Step(combat);
            Assert.That(weapons.Flights.Count, Is.Zero);
            Assert.That(battery.Request(0, ShotOrigin.Manual), Is.True);
            battery.Piloted = false;
            battery.Piloted = true;
            Step(combat);
            Assert.That(weapons.Flights.Count, Is.Zero);
            Assert.That(battery.Request(0, ShotOrigin.Manual), Is.True);
            Step(combat);
            Assert.That(mount.LastVolley.Origin, Is.EqualTo(ShotOrigin.Manual));
        }

        [Test]
        public void B4_T39_T40_WeaponTickBeforeRegenerationAndIndependentOfFrameSize()
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat);
            var hull = Hull("wasp");
            var motor = hull.Spawn(combat, Pose(Quaternion.identity));
            var battery = weapons.Attach(motor, hull.Class, hull.Installations);
            var mount = battery.Mounts[0];
            Assert.That(weapons.Equip(mount, 0, Model()), Is.True);
            Aim(mount, motor);
            Assert.That(combat.TrySpendP3Energy(motor.Snapshot.Id, 2713), Is.True);
            Assert.That(battery.Request(0, ShotOrigin.Automatic), Is.True);
            combat.AdvanceFrame(0.06);
            combat.AdvanceFrame(0.04);
            Assert.That(combat.Movement.StepNumber, Is.EqualTo(5));
            Assert.That(combat.Movement.TimeSeconds, Is.EqualTo(0.1));
            Assert.That(mount.LastAttempt, Is.EqualTo(P3ShotStatus.NoEnergy));
            Assert.That(motor.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(302));
            Assert.That(battery.Request(0, ShotOrigin.Automatic), Is.True);
            for (int i = 0; i < 20; i++)
                combat.AdvanceFrame(0.005);
            Assert.That(mount.LastVolley.Step, Is.EqualTo(10));
        }
    }
}
