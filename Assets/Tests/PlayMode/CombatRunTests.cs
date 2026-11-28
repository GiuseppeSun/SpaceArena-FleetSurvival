using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using NUnit.Framework;
using UnityEngine;

namespace FleetSurvival.Tests
{
    internal sealed class CombatContactProbe : MonoBehaviour
    {
        public float HeaderNormal { get; private set; }
        public float NormalImpulse { get; private set; }

        private void OnCollisionEnter(Collision collision)
        {
            if (collision.contactCount == 0)
                return;
            var normal = collision.GetContact(0).normal;
            HeaderNormal = Vector3.Dot(collision.relativeVelocity, normal);
            NormalImpulse = Mathf.Abs(Vector3.Dot(collision.impulse, normal));
        }
    }

    public sealed class CombatRunTests
    {
        private const double Dt = 0.02;
        private const float ResourceTolerance = 0.0001f;
        private const float ContactSpeedTolerance = 0.05f;
        private CombatRun run;
        private readonly List<CombatDamage> damage = new();
        private readonly List<CombatDamage> deaths = new();

        [SetUp]
        public void SetUp()
        {
            run = new CombatRun();
            damage.Clear();
            deaths.Clear();
            run.Damaged += damage.Add;
            run.Destroyed += deaths.Add;
        }

        [TearDown]
        public void TearDown() => run.Dispose();

        [Test]
        public void T01_ProfileFeedsOneResourceOwnerAndKeepsLegacyConstructor()
        {
            var ship = Spawn();
            var snap = ship.Snapshot;
            Assert.That(snap.Id.Value, Is.EqualTo(1));
            Assert.That(snap.Stats.ShieldRecoveryPerSecond, Is.EqualTo(0.75f));
            Assert.That(snap.Stats.ShieldRecoveryDelaySeconds, Is.EqualTo(3f));
            Assert.That(snap.Stats.WeaponEnergyRecoveryPerSecond, Is.EqualTo(10f));
            AssertStats(ship, 25f, 100f, 50f);
            var legacy = new EquipmentDefinition(new DefinitionId("equipment.test.legacy"), "Legacy", 2f, 3f);
            Assert.That(legacy.ShieldRecoveryPerSecond, Is.Zero);
            Assert.That(legacy.WeaponEnergyRecoveryPerSecond, Is.Zero);
            Assert.That(MovementSimulation.FixedStep, Is.EqualTo((float)Dt));
        }

        [TestCase(10f, 5f, false, 15f, 100f, "T02-Weak")]
        [TestCase(40f, 20f, false, 0f, 92.5f, "T03-Overflow")]
        [TestCase(25f, 20f, false, 0f, 100f, "T04-Exact")]
        [TestCase(40f, 20f, true, 0f, 80f, "T05-Shieldless")]
        public void DirectDamage(float ds, float dh, bool shieldless, float shield, float hull, string scenario)
        {
            var ship = Spawn(shieldless: shieldless);
            if (shieldless)
            {
                Assert.That(ship.Snapshot.Stats.MaxShield, Is.Zero);
                Assert.That(ship.Snapshot.Stats.MaxWeaponEnergyJoules, Is.EqualTo(50f));
            }
            Hit(ship, ds, dh);
            Tick();
            AssertStats(ship, shield, hull, 50f);
            Assert.That(damage.Count, Is.EqualTo(1));
            Assert.That(damage[0].Source, Is.Null);
            Assert.That(damage[0].After.Resources, Is.EqualTo(ship.Snapshot.Resources));
            Save(scenario);
        }

        [Test]
        public void T06_ActiveShieldBlocksZeroDsAndZeroHitDoesNotResetDelay()
        {
            var ship = Spawn();
            Hit(ship, 10f, 5f);
            Tick();
            Tick(75);
            Hit(ship, 0f, 90f);
            Hit(ship, 0f, 0f);
            Tick();
            AssertStats(ship, 15f, 100f, 50f);
            Assert.That(damage.Count, Is.EqualTo(1));
            Assert.That(run.ShieldDelayRemaining(ship.Snapshot.Id), Is.EqualTo(1.48d).Within(1e-9));
            Tick(74);
            Assert.That(run.ShieldDelayRemaining(ship.Snapshot.Id), Is.Zero);
            Assert.That(ship.Snapshot.Resources.Shield, Is.EqualTo(15f));
            Tick();
            Assert.That(ship.Snapshot.Resources.Shield, Is.EqualTo(15.015f).Within(ResourceTolerance));
        }

        [Test]
        public void T07_InvalidInputsDoNotPartiallyMutateAndOverkillClamps()
        {
            var ship = Spawn();
            var id = ship.Snapshot.Id;
            var before = ship.Snapshot.Resources;
            foreach (float invalid in new[] { -1f, float.NaN, float.NegativeInfinity, float.PositiveInfinity })
            {
                Assert.That(run.QueueDiagnosticHit(id, 10f, invalid), Is.False);
                Assert.That(run.QueueDiagnosticHit(id, invalid, 10f), Is.False);
                Assert.That(run.QueueEnergySpend(id, invalid), Is.False);
            }
            Assert.That(run.QueueDiagnosticHit(default, 1f, 1f), Is.False);
            Assert.That(run.QueueDiagnosticHit(id, 1f, 1f, new InstanceId(75)), Is.False);
            Tick();
            Assert.That(ship.Snapshot.Resources, Is.EqualTo(before));
            Assert.That(damage, Is.Empty);
            Hit(ship, float.MaxValue, float.MaxValue);
            Tick();
            AssertStats(ship, 0f, 0f, 50f);
            Assert.That(damage.Single().ShieldLost, Is.EqualTo(25f));
            Assert.That(damage.Single().HullLost, Is.EqualTo(100f));
            Save("T07-Clamp");
        }

        [Test]
        public void T08_T10_ShieldRestoresThreePercentPerSecondAfterThreeSecondDelay()
        {
            var ship = Spawn();
            Tick(10);
            Hit(ship, 25f, 0f);
            Tick();
            int damaged = run.Movement.StepNumber;
            using var timeline = OpenTimeline("ShieldTimeline");
            RecordTimeline(timeline, ship);
            Assert.That(run.ShieldDelayRemaining(ship.Snapshot.Id), Is.EqualTo(3d));
            Tick(149);
            RecordTimeline(timeline, ship);
            Assert.That(ship.Snapshot.Resources.Shield, Is.Zero);
            Tick();
            RecordTimeline(timeline, ship);
            Assert.That(run.Movement.StepNumber - damaged, Is.EqualTo(150));
            Assert.That(ship.Snapshot.Resources.Shield, Is.Zero);
            Tick();
            Assert.That(ship.Snapshot.Resources.Shield, Is.EqualTo(0.015f).Within(ResourceTolerance));
            RecordTimeline(timeline, ship);
            Tick(49);
            RecordTimeline(timeline, ship);
            Assert.That(ship.Snapshot.Resources.Shield, Is.EqualTo(0.75f).Within(ResourceTolerance));
            Tick(1616);
            RecordTimeline(timeline, ship);
            Assert.That(ship.Snapshot.Resources.Shield, Is.EqualTo(24.99f).Within(ResourceTolerance));
            Tick();
            RecordTimeline(timeline, ship);
            Assert.That(run.Movement.StepNumber - damaged, Is.EqualTo(1817));
            Assert.That(ship.Snapshot.Resources.Shield, Is.EqualTo(25f));
            Tick(12);
            AssertStats(ship, 25f, 100f, 50f);
            TestContext.WriteLine("Shield at damage+3.00/3.02/4.00/36.32/36.34 s: 0/0.015/0.75/24.99/25.");
            Save("T08-Recovery");
        }

        [Test]
        public void T09_HullDamageAtZeroShieldRestartsDelay()
        {
            var ship = Spawn();
            Hit(ship, 25f, 0f);
            Tick();
            Tick(149);
            Hit(ship, 0f, 10f);
            Tick();
            AssertStats(ship, 0f, 90f, 50f);
            Assert.That(run.ShieldDelayRemaining(ship.Snapshot.Id), Is.EqualTo(3d));
            Tick(150);
            Assert.That(ship.Snapshot.Resources.Shield, Is.Zero);
            Tick();
            Assert.That(ship.Snapshot.Resources.Shield, Is.EqualTo(0.015f).Within(ResourceTolerance));
            Save("T09-DelayReset");
        }

        [Test]
        public void T11_HullDoesNotRegenerateAndShieldlessStaysShieldless()
        {
            var ship = Spawn(shieldless: true);
            Hit(ship, 40f, 20f);
            Tick(1001);
            AssertStats(ship, 0f, 80f, 50f);
        }

        [Test]
        public void T12_T13_T14_SequentialSpendsAreAtomicAndRegenerateIndependently()
        {
            var ship = Spawn();
            var id = ship.Snapshot.Id;
            using var timeline = OpenTimeline("EnergyTimeline");
            RecordTimeline(timeline, ship);
            var outcomes = new List<bool>();
            run.EnergySpendResolved += (_, _, accepted) => outcomes.Add(accepted);
            Hit(ship, 25f, 0f);
            Assert.That(run.QueueEnergySpend(id, 30f), Is.True);
            Assert.That(run.QueueEnergySpend(id, 30f), Is.True);
            Assert.That(run.QueueEnergySpend(id, 0f), Is.True);
            Tick();
            CollectionAssert.AreEqual(new[] { true, false, true }, outcomes);
            AssertStats(ship, 0f, 100f, 20.2f);
            Assert.That(damage.Single().Before.Resources.WeaponEnergyJoules, Is.EqualTo(20f));
            RecordTimeline(timeline, ship);
            Tick(49);
            RecordTimeline(timeline, ship);
            AssertStats(ship, 0f, 100f, 30f);
            Tick(100);
            RecordTimeline(timeline, ship);
            AssertStats(ship, 0f, 100f, 50f);
            TestContext.WriteLine("Same tick: 30 J accepted, 30 J refused, 0 J accepted; before regen 20 J, after 1 s 30 J.");
            Save("T12-Energy");
        }

        [Test]
        public void T15_MotionConsumesNoResources()
        {
            var ship = Spawn();
            var before = ship.Snapshot.Resources;
            ship.Command = new MovementCommand(Vector3.one, Vector3.one);
            Tick(50);
            Assert.That(ship.Snapshot.Kinematics.LinearVelocity.magnitude, Is.GreaterThan(30f));
            Assert.That(ship.Snapshot.Resources, Is.EqualTo(before));
        }

        [Test]
        public void T16_PauseFreezesResourceTimersAndQueuedEffects()
        {
            var ship = Spawn();
            Hit(ship, 25f, 0f);
            run.QueueEnergySpend(ship.Snapshot.Id, 30f);
            Tick(40);
            var before = ship.Snapshot.Resources;
            var delay = run.ShieldDelayRemaining(ship.Snapshot.Id);
            var step = run.Movement.StepNumber;
            run.Movement.Paused = true;
            Hit(ship, 0f, 6f);
            run.QueueEnergySpend(ship.Snapshot.Id, 2f);
            run.AdvanceFrame(5d);
            Assert.That(run.Movement.StepNumber, Is.EqualTo(step));
            Assert.That(run.ShieldDelayRemaining(ship.Snapshot.Id), Is.EqualTo(delay));
            Assert.That(ship.Snapshot.Resources, Is.EqualTo(before));
            run.Movement.Paused = false;
            Tick();
            AssertStats(ship, 0f, 94f, 26.2f);
        }

        [Test]
        public void T17_ExactRamFormulaAndSymmetricResources()
        {
            var ram = new RamMeasurement(10000f, 10000f, 200f);
            Assert.That(ram.Damage, Is.EqualTo(99f));
            Assert.That(new RamMeasurement(10000f, 20000f, 200f).Damage, Is.EqualTo(132f));
            var a = Spawn();
            var b = Spawn(position: 50f * Vector3.right, side: ShipSide.Enemy);
            Hit(a, ram.Damage, ram.Damage, b.Snapshot.Id);
            Hit(b, ram.Damage, ram.Damage, a.Snapshot.Id);
            Tick();
            AssertStats(a, 0f, 26f, 50f);
            AssertStats(b, 0f, 26f, 50f);
            Save("T17-Exact");
        }

        [TestCase(20f)]
        [TestCase(0f)]
        [TestCase(-200f)]
        public void T18_ThresholdAndSeparatingRelativeSpeedsDoNotDamage(float normalSpeed) =>
            Assert.That(new RamMeasurement(10000f, 10000f, normalSpeed).Damage, Is.Zero);

        [Test]
        public void T18_TangentialVelocityIsNotUsedAsClosingSpeed()
        {
            Vector3 speed = new(5f, 0f, 100f);
            var a = Spawn(position: new Vector3(-2.55f, 0f, -1f), velocity: speed);
            var b = Spawn(position: new Vector3(2.55f, 0f, 1f), velocity: -speed, side: ShipSide.Enemy);
            float measured = -1f;
            run.Movement.ShipContactStarted += (_, _, closing) => measured = closing;
            Tick(4);
            Assert.That(speed.magnitude * 2f, Is.GreaterThan(200f));
            Assert.That(measured, Is.InRange(0f, 20f));
            Assert.That(damage, Is.Empty);
            AssertStats(a, 25f, 100f, 50f);
            AssertStats(b, 25f, 100f, 50f);
            TestContext.WriteLine($"Tangential fixture: relative speed {speed.magnitude * 2f:F5}, normal {measured:F5} m/s.");
        }

        [Test]
        public void T18_PhysicalSeparatingContactDoesNotTurnSpeedIntoDamage()
        {
            var a = Spawn(Vector3.left * 2.4f, Vector3.left * 1.2f);
            Spawn(Vector3.right * 2.4f, Vector3.right * 1.2f, ShipSide.Enemy);
            var probe = a.Body.gameObject.AddComponent<CombatContactProbe>();
            float measured = -1f;
            run.Movement.ShipContactStarted += (_, _, closing) => measured = closing;
            Tick();
            Assert.That(probe.HeaderNormal, Is.LessThan(0f));
            Assert.That(measured, Is.Zero);
            Assert.That(damage, Is.Empty);
            TestContext.WriteLine($"Separating fixture: header {probe.HeaderNormal:F5} m/s, damaging normal {measured:F5}.");
        }

        [Test]
        public void T19_SustainedContactDamagesOnceAndReentryDamagesAgain()
        {
            var a = Spawn(position: Vector3.back * 8.1f, velocity: Vector3.forward * 100f);
            var b = Spawn(position: Vector3.forward * 8.1f, side: ShipSide.Enemy);
            b.Body.constraints = RigidbodyConstraints.FreezeAll;
            a.Command = new MovementCommand(Vector3.forward, Vector3.zero);
            Tick(100);
            Assert.That(damage.Count, Is.EqualTo(2));
            Assert.That(run.Movement.ActiveContactCount, Is.EqualTo(1));
            a.Command = new MovementCommand(Vector3.back, Vector3.zero);
            Tick(30);
            Assert.That(run.Movement.ActiveContactCount, Is.Zero);
            a.Body.linearVelocity = Vector3.forward * 100f;
            a.Command = new MovementCommand(Vector3.forward, Vector3.zero);
            Tick(35);
            Assert.That(damage.Count, Is.EqualTo(4));
            Assert.That(damage.All(f => f.Cause == DamageCause.Ram), Is.True);
            Save("T19-Reentry");
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void T20_RealHeadOnVelocityIsCapturedBeforeContactIsSolved(bool reverseRegistration, bool thrust)
        {
            var (a, b) = HeadOn(100f, reverseRegistration);
            var contact = a.Body.gameObject.AddComponent<CombatContactProbe>();
            if (thrust)
            {
                a.Command = new MovementCommand(Vector3.forward, Vector3.zero);
                b.Command = new MovementCommand(Vector3.back, Vector3.zero);
            }
            Tick();
            Assert.That(damage.Count, Is.EqualTo(2));

            var motion = a.Snapshot.Stats.Motion;
            float expected = 200f * (1f - motion.DragRate * (float)Dt);
            if (thrust)
                expected += (motion.ForwardThrust + motion.ReverseThrust) * (float)Dt / a.Body.mass;
            float resolved = a.Body.linearVelocity.z - b.Body.linearVelocity.z;
            float inferredFromImpulse = resolved + contact.NormalImpulse / (a.Body.mass / 2f);
            float closing = damage[0].Ram.NormalClosingSpeed;
            TestContext.WriteLine($"Header {contact.HeaderNormal:F6}, expected {expected:F6}, used {closing:F6}, " +
                $"from solver impulse {inferredFromImpulse:F6}, solved {resolved:F6} m/s.");
            Assert.That(closing, Is.EqualTo(expected).Within(ContactSpeedTolerance));
            Assert.That(closing, Is.EqualTo(inferredFromImpulse).Within(ContactSpeedTolerance));
            Assert.That(Mathf.Abs(resolved), Is.LessThan(1f));
            var measured = new RamMeasurement(10000f, 10000f, closing);
            foreach (var fact in damage)
            {
                Assert.That(fact.Ram.NormalClosingSpeed, Is.EqualTo(closing));
                Assert.That(fact.Ram.Damage, Is.EqualTo(measured.Damage).Within(ResourceTolerance));
                Assert.That(fact.After.Resources.Shield, Is.Zero);
                Assert.That(fact.After.Resources.Hull, Is.EqualTo(125f - measured.Damage).Within(ResourceTolerance));
            }
            Save(thrust ? "T20-Thrust" : reverseRegistration ? "T20-ReverseOrder" : "T20-HeadOn");
        }

        [Test]
        public void T21_T23_RepeatedLethalHitsPublishOnceAndRetireShipBeforeObservers()
        {
            var ship = Spawn();
            var other = Spawn(position: Vector3.right * 140f, side: ShipSide.Enemy);
            Assert.That(run.QueueEnergySpend(ship.Snapshot.Id, 30f), Is.True);
            Hit(ship, 1000f, 1000f, other.Snapshot.Id);
            Hit(ship, 1500f, 1500f);
            Assert.That(run.QueueDiagnosticHit(other.Snapshot.Id, 10f, 5f, ship.Snapshot.Id), Is.True);
            run.Destroyed += fact =>
            {
                Assert.That(ship.Body.gameObject.activeInHierarchy, Is.False);
                Assert.That(other.Snapshot.Resources.Shield, Is.EqualTo(15f));
                Assert.That(run.Movement.ActiveContactCount, Is.Zero);
            };
            Tick();
            var final = ship.Snapshot;
            AssertStats(ship, 0f, 0f, 20f);
            Assert.That(damage.Count, Is.EqualTo(2));
            Assert.That(deaths.Count, Is.EqualTo(1));
            Assert.That(deaths[0].Step, Is.EqualTo(1));
            Assert.That(deaths[0].Source, Is.EqualTo(other.Snapshot.Id));
            Assert.That(run.QueueDiagnosticHit(final.Id, 10f, 20f), Is.False);
            Assert.That(run.QueueEnergySpend(final.Id, 0f), Is.False);
            ship.Command = new MovementCommand(Vector3.forward, Vector3.zero);
            Assert.That(ship.Command.Translation, Is.EqualTo(Vector3.zero));
            Assert.Throws<InvalidOperationException>(() => ship.State.SetResources(0f, 10f, 20f, ShipLifeStatus.Alive));
            Assert.Throws<InvalidOperationException>(() => ship.State.SetKinematics(final.Kinematics));
            Tick(500);
            Assert.That(ship.Snapshot.Resources, Is.EqualTo(final.Resources));
            Assert.That(ship.Snapshot.Kinematics, Is.EqualTo(final.Kinematics));
            Assert.That(deaths.Count, Is.EqualTo(1));
            Assert.That(run.Movement.StepNumber, Is.EqualTo(501));
            Save("T21-Lifecycle");
        }

        [Test]
        public void T22_T24_MutualRamCommitsBothDeathsAndAttributionBeforeEvents()
        {
            var (a, b) = HeadOn(145f, false);
            int publications = 0;
            run.Destroyed += fact =>
            {
                publications++;
                Assert.That(a.Snapshot.Resources.LifeStatus, Is.EqualTo(ShipLifeStatus.Destroyed));
                Assert.That(b.Snapshot.Resources.LifeStatus, Is.EqualTo(ShipLifeStatus.Destroyed));
                Assert.That(a.Body.gameObject.activeInHierarchy || b.Body.gameObject.activeInHierarchy, Is.False);
                Assert.That(fact.Cause, Is.EqualTo(DamageCause.Ram));
                Assert.That(fact.Step, Is.EqualTo(1));
            };
            Tick();
            Assert.That(deaths.Count, Is.EqualTo(2));
            Assert.That(publications, Is.EqualTo(2));
            Assert.That(deaths[0].Source, Is.EqualTo(deaths[1].After.Id));
            Assert.That(deaths[1].Source, Is.EqualTo(deaths[0].After.Id));
            Assert.That(deaths[0].After.Side, Is.Not.EqualTo(deaths[1].After.Side));
            Assert.That(deaths[0].Ram.Damage, Is.GreaterThan(125f));
            Save("T22-Mutual");
        }

        [Test]
        public void StaticObstacleHasPhysicalResponseWithoutResourceDamage()
        {
            var ship = Spawn(velocity: Vector3.forward * 900f);
            run.Movement.AddObstacle(Vector3.forward * 16f, new Vector3(30f, 30f, 1f));
            Tick(20);
            Assert.That(ship.Snapshot.Kinematics.Position.z, Is.EqualTo(8f).Within(0.2f));
            Assert.That(damage, Is.Empty);
            AssertStats(ship, 25f, 100f, 50f);
        }

        [Test]
        public void NewRunClearsQueuedEffectsAndContactState()
        {
            var (a, _) = HeadOn(100f, false);
            Tick();
            Assert.That(damage.Count, Is.EqualTo(2));
            Assert.That(run.Movement.ActiveContactCount, Is.EqualTo(1));
            Hit(a, 1000f, 1000f);
            run.QueueEnergySpend(a.Snapshot.Id, 30f);
            run.Movement.Paused = true;
            run.BeginNewRun();
            Assert.That(run.Movement.RunNumber, Is.EqualTo(2));
            Assert.That(run.Movement.StepNumber, Is.Zero);
            Assert.That(run.Movement.ActiveContactCount, Is.Zero);
            Assert.That(run.Movement.Paused, Is.False);
            var fresh = Spawn();
            Assert.That(fresh.Snapshot.Id.Value, Is.EqualTo(1));
            Tick();
            AssertStats(fresh, 25f, 100f, 50f);
            Assert.That(deaths, Is.Empty);
            Assert.That(damage.Count, Is.EqualTo(2));
        }

        private ShipMotor Spawn(Vector3 position = default, Vector3 velocity = default, ShipSide side = ShipSide.Player,
            bool shieldless = false) =>
            run.AddShip(shieldless ? DiagnosticShipProfile.CreateWithoutShield() : DiagnosticShipProfile.Create(),
                new ShipKinematics(position, Quaternion.identity, velocity, Vector3.zero), side);

        private (ShipMotor, ShipMotor) HeadOn(float speed, bool reverse)
        {
            if (reverse)
            {
                var b = Spawn(Vector3.forward * 8.1f, Vector3.back * speed, ShipSide.Enemy);
                return (Spawn(Vector3.back * 8.1f, Vector3.forward * speed), b);
            }
            return (Spawn(Vector3.back * 8.1f, Vector3.forward * speed),
                Spawn(Vector3.forward * 8.1f, Vector3.back * speed, ShipSide.Enemy));
        }

        private void Hit(ShipMotor ship, float ds, float dh, InstanceId? source = null) =>
            Assert.That(run.QueueDiagnosticHit(ship.Snapshot.Id, ds, dh, source), Is.True);

        private void Tick(int steps = 1)
        {
            for (int step = 0; step < steps; step++)
                run.AdvanceFrame(Dt);
        }

        private static void AssertStats(ShipMotor ship, float shield, float hull, float energy)
        {
            var res = ship.Snapshot.Resources;
            Assert.That(res.Shield, Is.EqualTo(shield).Within(ResourceTolerance));
            Assert.That(res.Hull, Is.EqualTo(hull).Within(ResourceTolerance));
            Assert.That(res.WeaponEnergyJoules, Is.EqualTo(energy).Within(ResourceTolerance));
        }

        private static StreamWriter OpenTimeline(string name)
        {
            string folder = Path.GetFullPath("TestResults/FS-P0-03");
            Directory.CreateDirectory(folder);
            var writer = new StreamWriter(Path.Combine(folder, name + ".csv"));
            writer.WriteLine("tick,time_s,target,shield,hull,energy_j,shield_delay_s,life");
            return writer;
        }

        private void RecordTimeline(StreamWriter writer, ShipMotor ship)
        {
            var snap = ship.Snapshot;
            var res = snap.Resources;
            double delay = run.ShieldDelayRemaining(snap.Id);
            writer.WriteLine(FormattableString.Invariant(
                $"{run.Movement.StepNumber},{run.Movement.TimeSeconds:R},{snap.Id.Value},{res.Shield:R},{res.Hull:R},{res.WeaponEnergyJoules:R},{delay:R},{res.LifeStatus}"));
        }

        private void Save(string scenario)
        {
            string folder = Path.GetFullPath("TestResults/FS-P0-03");
            Directory.CreateDirectory(folder);
            using var writer = new StreamWriter(Path.Combine(folder, scenario + ".csv"));
            writer.WriteLine("tick,time_s,target,source,side,cause,potential_shield,potential_hull," +
                "before_shield,before_hull,before_energy_j,lost_shield,lost_hull,after_shield,after_hull,after_energy_j," +
                "shield_delay_s,life,destroyed,first_mass_kg,second_mass_kg,normal_mps,ram_damage");
            foreach (var fact in damage)
            {
                var before = fact.Before.Resources;
                var after = fact.After.Resources;
                var ram = fact.Ram;
                writer.Write(FormattableString.Invariant($"{fact.Step},{fact.Step * Dt:R},{fact.After.Id.Value},{fact.Source?.Value},{fact.After.Side},{fact.Cause},"));
                writer.Write(FormattableString.Invariant($"{fact.PotentialShield:R},{fact.PotentialHull:R},{before.Shield:R},{before.Hull:R},{before.WeaponEnergyJoules:R},"));
                writer.Write(FormattableString.Invariant($"{fact.ShieldLost:R},{fact.HullLost:R},{after.Shield:R},{after.Hull:R},{after.WeaponEnergyJoules:R},"));
                writer.WriteLine(FormattableString.Invariant($"{fact.RecoveryDelay:R},{after.LifeStatus},{fact.Destroyed},{ram.FirstMass:R},{ram.SecondMass:R},{ram.NormalClosingSpeed:R},{ram.Damage:R}"));
            }
        }
    }
}
