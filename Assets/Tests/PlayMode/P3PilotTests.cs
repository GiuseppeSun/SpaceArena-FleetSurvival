using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FleetSurvival.PlayMode.Tests
{
    public sealed class P3PilotTests
    {
        private sealed class Battle : IDisposable
        {
            internal readonly CombatRun Combat = new();
            internal readonly P3WeaponRun Weapons;
            internal readonly P3AiRun Ai;
            internal readonly P3FleetGroups Groups;
            internal readonly P3PilotRun Pilot;
            internal readonly P3ManeuverRun Maneuvers;
            internal readonly List<P3PilotEvent> Events = new();
            internal readonly List<P3Volley> Volleys = new();

            internal Battle()
            {
                Weapons = new P3WeaponRun(Combat, seed: 41);
                Ai = Weapons.EnableAi(new P3AiDiagnosticRating(), stagger: false);
                Maneuvers = Weapons.EnableManeuvers(41, stagger: false);
                Groups = Ai.EnableFleetGroups();
                Pilot = new P3PilotRun(Combat, Ai, Maneuvers);
                Pilot.Changed += Events.Add;
            }

            internal ShipMotor Add(Vector3 position, FleetHullClass type = FleetHullClass.F,
                ShipSide side = ShipSide.Player, Vector3 velocity = default, bool arm = false, bool configure = true,
                Vector3 angular = default, Quaternion? orientation = null, HullInstallation[] custom = null)
            {
                var stock = SurvivalCatalog.Stock;
                var hull = stock.FleetHulls.Ships[(int)type];
                var motor = hull.Spawn(Combat,
                    new ShipKinematics(position, orientation ?? Quaternion.identity, velocity, angular), side);
                if (!configure)
                    return motor;
                var battery = Weapons.Attach(motor, type,
                    custom ?? (arm ? hull.Installations : Array.Empty<HullInstallation>()));
                battery.VolleyFired += Volleys.Add;
                if (arm)
                    foreach (var mount in battery.Mounts)
                        Weapons.EquipVolley(mount, stock.DiagnosticWeapons.Models[(int)mount.Definition.Calibre],
                            stock.DiagnosticWeapons.Models[(int)mount.Definition.Calibre].BaseStats, mount.Definition.Barrels);
                Assert.That(Ai.Configure(battery, stock.AiProfiles.DefaultFor(type)), Is.True);
                return motor;
            }

            internal void Advance(int ticks = 1)
            {
                for (int i = 0; i < ticks; i++)
                    Combat.AdvanceStep();
            }

            internal void Take(ShipMotor motor)
            {
                Pilot.RequestPilot(Id(motor));
                Advance();
                Assert.That(Pilot.PilotedCarrier, Is.EqualTo(Id(motor)));
            }

            internal void Kill(ShipMotor motor)
            {
                Assert.That(Combat.QueueP3DiagnosticHit(Id(motor), float.MaxValue, float.MaxValue), Is.True);
                Advance();
                Assert.That(motor.Snapshot.Resources.LifeStatus, Is.EqualTo(ShipLifeStatus.Destroyed));
            }

            public void Dispose()
            {
                Pilot.Dispose();
                Weapons.Dispose();
                Combat.Dispose();
            }
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        public void G1RestorePilotWithoutInputThenLeaveByDestruction(int hull)
        {
            using var b = new Battle();
            var ship = b.Add(Vector3.zero, (FleetHullClass)hull, arm: true);
            b.Pilot.RestorePaused(Id(ship), P3CameraMode.ManualThirdPerson, 1);
            Assert.AreEqual(Id(ship), b.Pilot.PilotedCarrier);
            Assert.AreEqual(P3CameraMode.ManualThirdPerson, b.Pilot.Mode);
            Assert.IsTrue(b.Pilot.Paused);
            Assert.IsFalse(b.Pilot.InputActive);
            Assert.AreEqual(1, b.Pilot.Setpoint);
            b.Pilot.Sample(PilotButtons.Fire, PilotButtons.Fire, Vector2.one, 100);
            Assert.IsFalse(b.Pilot.Trigger);
            Assert.AreEqual(Vector2.zero, b.Pilot.VirtualStick);
            b.Pilot.SetPaused(false);
            b.Pilot.ToggleManualView();
            Assert.AreEqual(P3CameraMode.ManualFirstPerson, b.Pilot.Mode);
            b.Kill(ship);
            Assert.AreEqual(P3CameraMode.TacticalObserver, b.Pilot.Mode);
            Assert.IsFalse(b.Pilot.InputActive);
        }

        [Test]
        public void G2LayoutRestoresQueueAndActingLeaderThenReturnsCommand()
        {
            string snapshot;
            P3GroupId group;
            long slot;
            using (var b = new Battle())
            {
                var leader = b.Add(Vector3.zero);
                var wing = b.Add(Vector3.right * 750, FleetHullClass.D);
                group = b.Groups.Create(ShipSide.Player, "Alpha", Color.green);
                Assert.IsTrue(b.Groups.Add(group, Id(leader)));
                Assert.IsTrue(b.Groups.Add(group, Id(wing)));
                Assert.IsTrue(b.Groups.AssignFlagship(group, Id(leader)));
                Assert.IsTrue(b.Groups.IssueGroup(group, Move(Vector3.up * 600), P3OrderMode.Replace));
                Assert.IsTrue(b.Groups.IssueGroup(group, Move(Vector3.down * 600), P3OrderMode.Append));
                b.Take(leader);
                b.Advance(6);
                Assert.AreEqual(Id(wing), b.Groups.Capture(group).Leader);
                slot = b.Groups.Capture(group).Slots.Single(s => s.Carrier == Id(wing)).Id;
                snapshot = JsonUtility.ToJson(b.Groups.SaveLayout());
            }
            using var loaded = new Battle();
            var first = loaded.Add(Vector3.zero);
            var second = loaded.Add(Vector3.right * 750, FleetHullClass.D);
            loaded.Groups.RestoreLayout(JsonUtility.FromJson<P3FleetGroups.Layout>(snapshot));
            loaded.Pilot.RestorePaused(Id(first), P3CameraMode.ManualThirdPerson, 0);
            var row = loaded.Groups.Capture(group);
            Assert.AreEqual(Id(first), row.Flagship);
            Assert.AreEqual(Id(second), row.Leader);
            Assert.AreEqual(slot, row.Slots.Single(s => s.Carrier == Id(second)).Id);
            Assert.AreEqual(-600, row.Orders[1].Point.y);
            loaded.Pilot.SetPaused(false);
            loaded.Pilot.RequestRelease();
            loaded.Advance(10);
            Assert.AreEqual(Id(first), loaded.Groups.Capture(group).Leader);
        }

        [Test]
        public void G2RejectsDuplicateSlotsAndAcceptsMissingLegacyGroups()
        {
            using var b = new Battle();
            b.Groups.RestoreLayout(null);
            Assert.AreEqual(0, b.Groups.Count);
            var ship = b.Add(Vector3.zero);
            var group = b.Groups.Create(ShipSide.Player, "A", Color.cyan);
            b.Groups.Add(group, Id(ship));
            var layout = b.Groups.SaveLayout();
            layout.Groups[0].Slots = new[] { layout.Groups[0].Slots[0], layout.Groups[0].Slots[0] };
            using var staged = new Battle();
            staged.Add(Vector3.zero);
            Assert.Throws<ArgumentException>(() => staged.Groups.RestoreLayout(layout));
        }

        [Test]
        public void G4NotificationWindowAndHistorySurviveJson()
        {
            var book = new FleetHullArena.Ledger();
            book.Add("built", 0);
            book.Add("built", 90);
            book.Add("built", 400);
            var saved = JsonUtility.FromJson<FleetHullArena.Ledger>(JsonUtility.ToJson(book));
            Assert.AreEqual(2, saved.History.Count);
            Assert.AreEqual(2, saved.History[0].Count);
            Assert.AreEqual(1, saved.History[1].Count);
        }

        private static InstanceId Id(ShipMotor motor) => motor.Snapshot.Id;
        private static P3OrderRequest Move(Vector3 to) => new(P3OrderKind.MoveTo, point: to);
        [Test]
        public void C5_T01_T04_T06_T16_ObservationEligibilityAndAtomicTransfer()
        {
            using var b = new Battle();
            var rotation = Quaternion.Euler(0, 90, 0);
            var own = b.Add(Vector3.zero, velocity: rotation * new Vector3(3, 5, 65), orientation: rotation,
                angular: Vector3.up * 0.2f, arm: true);
            var second = b.Add(new Vector3(2000, 0, 0), FleetHullClass.D, velocity: Vector3.back * 13f);
            var opponent = b.Add(Vector3.forward * 6000, side: ShipSide.Enemy, configure: false);
            var hull = SurvivalCatalog.Stock.FleetHulls.Ships[0];
            var stationary = b.Combat.AddShip(hull.Configuration, new ShipKinematics(Vector3.left * 9000,
                Quaternion.identity, Vector3.zero, Vector3.zero), ShipSide.Player, Vector3.one * 90);

            Assert.That(b.Pilot.Mode, Is.EqualTo(P3CameraMode.TacticalObserver));
            Assert.That(b.Pilot.Select(Id(own)), Is.True);
            Assert.That(b.Pilot.Follow(Id(opponent)), Is.True);
            Assert.That(b.Pilot.ObservedCarrier, Is.EqualTo(Id(opponent)));
            Assert.That(b.Pilot.SelectedCarrier, Is.EqualTo(Id(own)));
            Assert.That(b.Ai.PilotBattery(Id(own)).Piloted, Is.False);
            Assert.That(b.Pilot.PilotedCarrier.IsValid, Is.False);
            var before = own.Snapshot;
            ShipSnapshot atHandoff = default;
            b.Pilot.Changed += change =>
            {
                if (change.Kind == P3PilotEventKind.ManualControlEntered)
                    atHandoff = own.Snapshot;
            };
            b.Pilot.RequestPilot(Id(own));
            Assert.That(b.Pilot.PilotedCarrier.IsValid, Is.False);
            b.Advance();
            Assert.That(atHandoff.Kinematics.Position, Is.EqualTo(before.Kinematics.Position));
            Assert.That(atHandoff.Kinematics.Orientation, Is.EqualTo(before.Kinematics.Orientation));
            Assert.That(atHandoff.Kinematics.LinearVelocity, Is.EqualTo(before.Kinematics.LinearVelocity));
            Assert.That(atHandoff.Kinematics.AngularVelocity, Is.EqualTo(before.Kinematics.AngularVelocity));
            Assert.That(atHandoff.Resources, Is.EqualTo(before.Resources));
            Assert.That(b.Pilot.Setpoint, Is.EqualTo(65f).Within(0.01));
            Assert.That(b.Pilot.ObservedCarrier.IsValid, Is.False);
            Assert.That(b.Pilot.Mode, Is.EqualTo(P3CameraMode.ManualFirstPerson));
            foreach (var invalid in new[] { Id(opponent), Id(stationary), default(InstanceId), new InstanceId(999) })
            {
                b.Pilot.RequestPilot(invalid);
                b.Advance();
                Assert.That(b.Pilot.PilotedCarrier, Is.EqualTo(Id(own)));
                Assert.That(b.Events[^1].Kind, Is.EqualTo(P3PilotEventKind.ManualControlRejected));
            }
            b.Kill(opponent);
            b.Pilot.RequestPilot(Id(opponent));
            Assert.That(b.Pilot.PilotedCarrier, Is.EqualTo(Id(own)));
            Assert.That(b.Ai.SetManualOverride(Id(second), true), Is.False);
            b.Pilot.Sample(PilotButtons.Right | PilotButtons.Fire, 0, new Vector2(70, 0), 1000);
            b.Pilot.ToggleManualView();
            b.Take(second);
            Assert.That(b.Ai.PilotBattery(Id(own)).Piloted, Is.False);
            Assert.That(b.Ai.PilotBattery(Id(second)).Piloted, Is.True);
            Assert.That(b.Pilot.Mode, Is.EqualTo(P3CameraMode.ManualThirdPerson));
            Assert.That(b.Pilot.VirtualStick, Is.EqualTo(Vector2.zero));
            Assert.That(b.Pilot.Trigger, Is.False);
            Assert.That(second.Command.Translation.x, Is.Zero);
            Assert.That(own.Command.Translation.x, Is.Zero);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        public void C5_T05_T17_T34_T126_PhysicalEnvelopeForEveryHull(int index)
        {
            using var b = new Battle();
            var ship = b.Add(Vector3.zero, (FleetHullClass)index);
            b.Take(ship);
            var f = ship.Snapshot.Stats.Motion.Flight;
            void Hold(PilotButtons button, int ticks)
            {
                b.Pilot.Sample(button, 0, Vector2.zero, 1000);
                b.Advance(ticks);
            }
            int HoldUntil(PilotButtons button, Func<bool> reached, int bound)
            {
                b.Pilot.Sample(button, 0, Vector2.zero, 1000);
                int ticks = 0;
                while (ticks < bound && !reached())
                {
                    b.Advance();
                    ticks++;
                }
                Assert.That(reached(), Is.True);
                return ticks;
            }
            const float dt = MovementSimulation.FixedStep;
            float ramp = Mathf.Min(175f, f.ForwardSpeed * 0.5f);
            Hold(PilotButtons.Forward, 1);
            Assert.That(b.Pilot.Setpoint, Is.EqualTo(ramp * dt).Within(0.001));
            Assert.That(ship.Snapshot.Kinematics.LinearVelocity.z, Is.LessThanOrEqualTo(f.ForwardAcceleration * dt + 0.01f));
            var setpoint = b.Pilot.Setpoint;
            Hold(0, 4);
            Assert.That(b.Pilot.Setpoint, Is.EqualTo(setpoint));
            int forwardTicks = Mathf.CeilToInt((f.ForwardSpeed / ramp + f.ForwardSpeed / f.ForwardAcceleration) / dt);
            int accelerationTicks = HoldUntil(PilotButtons.Forward,
                () => ship.Snapshot.Kinematics.LinearVelocity.z >= f.ForwardSpeed * 0.9f - 0.001f, forwardTicks);
            Hold(PilotButtons.Forward, forwardTicks);
            Assert.That(b.Pilot.Setpoint, Is.EqualTo(f.ForwardSpeed));
            Assert.That(ship.Snapshot.Kinematics.LinearVelocity.z, Is.EqualTo(f.ForwardSpeed).Within(0.03));
            var fullSpeed = ship.Snapshot.Kinematics.LinearVelocity.z;
            Hold(PilotButtons.Brake | PilotButtons.Right | PilotButtons.Up, 1);
            Assert.That(ship.Command.Brake, Is.True);
            Assert.That(ship.Command.Translation.z, Is.Zero);
            Assert.That(ship.Snapshot.Kinematics.LinearVelocity.z, Is.EqualTo(fullSpeed - f.ForwardAcceleration * f.BrakeRatio * dt).Within(0.03));
            int brakeTicks = 1 + HoldUntil(PilotButtons.Brake,
                () => ship.Snapshot.Kinematics.LinearVelocity.magnitude < 0.03f, forwardTicks);
            Hold(PilotButtons.Brake, forwardTicks);
            Assert.That(ship.Snapshot.Kinematics.LinearVelocity.magnitude, Is.LessThan(0.03));
            Hold(0, 1);
            Assert.That(b.Pilot.Setpoint, Is.Zero);
            Hold(PilotButtons.Reverse, forwardTicks);
            Assert.That(b.Pilot.Setpoint, Is.EqualTo(-f.ReverseSpeed));
            Assert.That(ship.Snapshot.Kinematics.LinearVelocity.z, Is.EqualTo(-f.ReverseSpeed).Within(0.03));
            Hold(PilotButtons.Right | PilotButtons.Up, forwardTicks);
            var combined = ship.Snapshot.Kinematics.LinearVelocity;
            Assert.That(combined.x, Is.EqualTo(f.LateralSpeed / Mathf.Sqrt(3)).Within(0.03));
            Assert.That(combined.y, Is.EqualTo(f.LateralSpeed / Mathf.Sqrt(3)).Within(0.03));
            Assert.That(combined.z, Is.EqualTo(-f.ReverseSpeed / Mathf.Sqrt(3)).Within(0.03));
            Hold(PilotButtons.Brake, forwardTicks);
            Hold(PilotButtons.Right, forwardTicks);
            Assert.That(ship.Snapshot.Kinematics.LinearVelocity.x, Is.EqualTo(f.LateralSpeed).Within(0.03));
            Hold(PilotButtons.Brake, forwardTicks);
            var startRotation = ship.Snapshot.Kinematics.Orientation;
            Hold(PilotButtons.RollLeft, 1);
            Assert.That(ship.Command.Rotation.z, Is.EqualTo(1f));
            Assert.That(ship.Snapshot.Kinematics.AngularVelocity.magnitude,
                Is.EqualTo(ship.Snapshot.Stats.Motion.AngularAcceleration * dt).Within(0.002));
            Hold(PilotButtons.RollLeft, Mathf.CeilToInt(f.AngularRiseTime / dt) + 1);
            Assert.That(ship.Snapshot.Kinematics.AngularVelocity.magnitude, Is.EqualTo(f.MaxAngularSpeed).Within(0.003));
            int turnTicks = Mathf.CeilToInt(f.AngularRiseTime / dt) + 2 + HoldUntil(PilotButtons.RollLeft,
                () => Quaternion.Angle(startRotation, ship.Snapshot.Kinematics.Orientation) >= 178f, Mathf.CeilToInt(f.TurnTime / dt));
            TestContext.WriteLine(FormattableString.Invariant(
                $"C5-FLIGHT {(FleetHullClass)index},forward={fullSpeed:F3},reverse={combined.z * Mathf.Sqrt(3):F3},lateral={f.LateralSpeed:F3},rate={ramp:F3},angular={ship.Snapshot.Kinematics.AngularVelocity.magnitude:F4},t90={accelerationTicks * dt:F3},brake={brakeTicks * dt:F3},roll178={turnTicks * dt:F3}"));
        }

        [Test]
        public void C5_T47_PhysicsCommandsMatchAcrossVisualFrameRates()
        {
            MovementCommand[] Replay(int ticksPerFrame)
            {
                using var b = new Battle();
                var ship = b.Add(Vector3.zero, FleetHullClass.U, velocity: Vector3.forward * 23);
                b.Take(ship);
                var commands = new List<MovementCommand>();
                b.Combat.StepStarting += _ => commands.Add(ship.Command);
                foreach (var (buttons, delta) in new[]
                {
                    (PilotButtons.Forward | PilotButtons.Right, Vector2.right * 75),
                    (PilotButtons.Up | PilotButtons.RollLeft, Vector2.up * 65),
                    (PilotButtons.Reverse, Vector2.left * 45),
                    (PilotButtons.Brake, Vector2.zero)
                })
                {
                    for (int tick = 0; tick < 25; tick += ticksPerFrame)
                    {
                        b.Pilot.Sample(buttons, tick == 0 ? buttons : 0, tick == 0 ? delta : Vector2.zero, 900);
                        b.Combat.AdvanceFrame(ticksPerFrame * MovementSimulation.StepSeconds);
                    }
                }
                return commands.ToArray();
            }

            var fine = Replay(1);
            var coarse = Replay(5);
            Assert.That(coarse, Has.Length.EqualTo(100));
            for (int i = 0; i < coarse.Length; i++)
            {
                Assert.That(Vector3.Distance(coarse[i].Translation, fine[i].Translation), Is.LessThan(1e-6));
                Assert.That(Vector3.Distance(coarse[i].Rotation, fine[i].Rotation), Is.LessThan(1e-6));
                Assert.That(coarse[i].Brake, Is.EqualTo(fine[i].Brake));
            }
        }

        [Test]
        public void C5_T30_T32_T44_T47_VisualBufferConsumesEdgesAndDeltaOnce()
        {
            var fixture = new InputTestFixture();
            fixture.Setup();
            try
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                var mouse = InputSystem.AddDevice<Mouse>();
                using var input = new MixedPilotInput();
                using var b = new Battle();
                var hull = b.Add(Vector3.zero);
                b.Take(hull);
                input.Enable();
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.F, Key.Q));
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.QueueStateEvent(mouse, new MouseState { delta = new Vector2(8, 0) });
                InputSystem.Update();
                var (held, edges, look) = input.Read();
                b.Pilot.Sample(held, edges, look, 1000);
                b.Combat.AdvanceFrame(0.009);
                Assert.That(b.Pilot.Setpoint, Is.Zero);
                var recorded = new List<MovementCommand>();
                b.Combat.StepStarting += _ => recorded.Add(hull.Command);
                b.Combat.AdvanceFrame(0.051);
                Assert.That(recorded, Has.Count.EqualTo(3));
                Assert.That(recorded[0].Translation.y, Is.Negative);
                Assert.That(recorded[0].Rotation.z, Is.Positive);
                Assert.That(recorded[1].Translation.y, Is.Zero);
                Assert.That(recorded[1].Rotation, Is.EqualTo(Vector3.zero));
                Assert.That(b.Pilot.VirtualStick.x, Is.EqualTo(0.032f).Within(1e-6));
                Assert.That(b.Pilot.Setpoint, Is.EqualTo(3.5f).Within(1e-6));
                b.Pilot.Sample(0, 0, new Vector2(1250, 0), 1000);
                b.Advance(3);
                Assert.That(b.Pilot.VirtualStick, Is.EqualTo(Vector2.right));
                Assert.That(hull.Command.Rotation.y, Is.EqualTo(1f));
            }
            finally { fixture.TearDown(); }
        }

        [Test]
        public void C5_T35_T38_B9LimitsUpdateWithoutChangingMomentumOrIncreasingSetpoint()
        {
            using var b = new Battle();
            var ship = b.Add(Vector3.zero, velocity: Vector3.forward * 440);
            b.Take(ship);
            var equipment = b.Weapons.Equipment;
            var model = SurvivalCatalog.Stock.EquipmentModules.Find(new DefinitionId("module.b9.test.drive"));
            var stock = ship.Snapshot.Stats.Motion.Flight;
            var before = ship.Snapshot.Kinematics;
            Assert.That(equipment.TryApplyDiagnostic(Id(ship), new[]
            {
                new P3EquipmentPlacement(default, model, Vector2Int.zero, 0)
            }, out var issue), Is.True, issue);
            Assert.That(ship.Snapshot.Kinematics.LinearVelocity, Is.EqualTo(before.LinearVelocity));
            var boosted = ship.Snapshot.Stats.Motion.Flight;
            Assert.That(boosted.ForwardSpeed, Is.EqualTo(stock.ForwardSpeed * 1.2f).Within(0.01));
            Assert.That(boosted.MaxAngularSpeed, Is.EqualTo(stock.MaxAngularSpeed * 1.15f).Within(0.01));
            b.Advance();
            Assert.That(b.Pilot.Setpoint, Is.EqualTo(440f));
            b.Pilot.Sample(PilotButtons.Forward, 0, Vector2.zero, 1000);
            b.Advance(260);
            Assert.That(ship.Snapshot.Kinematics.LinearVelocity.z, Is.EqualTo(boosted.ForwardSpeed).Within(0.03));
            var installed = equipment.Read(Id(ship)).Grid.Placements.Single();
            Assert.That(equipment.Remove(Id(ship), installed.Id), Is.True);
            Assert.That(ship.Snapshot.Kinematics.LinearVelocity.z, Is.EqualTo(boosted.ForwardSpeed).Within(0.03));
            b.Pilot.Sample(0, 0, Vector2.zero, 1000);
            b.Advance();
            Assert.That(b.Pilot.Setpoint, Is.EqualTo(stock.ForwardSpeed));
            Assert.That(ship.Snapshot.Kinematics.LinearVelocity.z, Is.GreaterThan(stock.ForwardSpeed));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        public void C5_T54_T66_WeaponOriginUsesCarriersAndMounts(int index)
        {
            using var b = new Battle();
            var ship = b.Add(Vector3.zero, (FleetHullClass)index, arm: true);
            b.Add(new Vector3(0, index == 6 ? 480 : 135, 2500), FleetHullClass.A, ShipSide.Enemy, configure: false);
            b.Take(ship);
            b.Advance(index == 6 ? 99 : 9);
            var battery = b.Ai.PilotBattery(Id(ship));
            bool handTrigger = index < 4;
            Assert.That(battery.Mounts.Count(mount => battery.AllowedOrigin(mount) == ShotOrigin.Manual),
                Is.EqualTo(new[] { 1, 2, 2, 3, 0, 0, 0 }[index]));
            Assert.That(b.Volleys.All(volley => volley.Origin == ShotOrigin.Automatic), Is.True);
            if (index >= 2)
                Assert.That(b.Volleys.Any(volley => volley.Origin == ShotOrigin.Automatic), Is.True);

            b.Pilot.Sample(0, PilotButtons.Fire, Vector2.zero, 1000);
            b.Advance(5);
            Assert.That(b.Volleys.Any(volley => volley.Origin == ShotOrigin.Manual), Is.EqualTo(handTrigger));
            int manual = b.Volleys.Count(volley => volley.Origin == ShotOrigin.Manual);
            b.Advance(15);
            Assert.That(b.Volleys.Count(volley => volley.Origin == ShotOrigin.Manual), Is.EqualTo(manual));
            if (handTrigger)
            {
                b.Combat.TrySpendP3Energy(Id(ship), ship.Snapshot.P3WeaponEnergyMJ);
                b.Pilot.Sample(PilotButtons.Fire, 0, Vector2.zero, 1000);
                b.Advance(5);
                Assert.That(b.Volleys.Count(volley => volley.Origin == ShotOrigin.Manual), Is.EqualTo(manual));
            }
        }

        [Test]
        public void C5_T75_T79_T105_T115_FocusCancelsManualChargeAndDiscardedTrigger()
        {
            using var b = new Battle();
            var ship = b.Add(Vector3.zero, arm: true);
            b.Add(Vector3.forward * 1500, FleetHullClass.O, ShipSide.Enemy, configure: false);
            var mount = b.Ai.PilotBattery(Id(ship)).Mounts[0];
            var charge = SurvivalCatalog.Stock.P3Weapons.Models.Single(item => item.Id.Value == "weapon.b8.test.beam.charged");
            Assert.That(b.Weapons.EquipVolley(mount, charge, charge.BaseStats, 1), Is.True);
            b.Take(ship);
            b.Pilot.Sample(PilotButtons.Forward, PilotButtons.Fire, Vector2.zero, 1000);
            b.Advance(4);
            Assert.That(mount.Phase(5), Is.EqualTo(P3MountPhase.Charging));
            float before = b.Pilot.Setpoint;
            b.Pilot.ToggleManualView();
            Assert.That(mount.Phase(5), Is.EqualTo(P3MountPhase.Charging));
            b.Pilot.Sample(PilotButtons.Fire | PilotButtons.Left, PilotButtons.Fire, new Vector2(20, 2), 1000);
            b.Pilot.SetFocus(false);
            Assert.That(b.Pilot.Paused, Is.True);
            Assert.That(b.Pilot.PilotedCarrier, Is.EqualTo(Id(ship)));
            Assert.That(b.Pilot.Mode, Is.EqualTo(P3CameraMode.ManualThirdPerson));
            Assert.That(b.Pilot.VirtualStick, Is.EqualTo(Vector2.zero));
            Assert.That(b.Pilot.Trigger, Is.False);
            b.Pilot.SetPaused(false);
            b.Advance(100);
            Assert.That(b.Combat.Movement.StepNumber, Is.EqualTo(5));
            b.Pilot.SetFocus(true);
            Assert.That(b.Pilot.Paused, Is.True);
            b.Pilot.Sample(PilotButtons.Fire, PilotButtons.Fire, Vector2.one, 1000);
            b.Pilot.SetPaused(false);
            b.Advance(125);
            Assert.That(b.Pilot.Setpoint, Is.EqualTo(before));
            Assert.That(b.Weapons.Flights.Created, Is.Zero);
            Assert.That(mount.Phase(130), Is.EqualTo(P3MountPhase.Ready));

            b.Pilot.Sample(0, PilotButtons.Fire | PilotButtons.Right, Vector2.one, 1000);
            b.Pilot.SetInterfaceCapture(true);
            b.Advance(5);
            b.Pilot.SetInterfaceCapture(false);
            b.Advance(5);
            Assert.That(mount.Phase(140), Is.EqualTo(P3MountPhase.Ready));
            Assert.That(ship.Command.Translation.x, Is.Zero);
        }

        [TestCase("beam.continuous", (int)P3MountPhase.ActiveBeam, 1)]
        [TestCase("burst", (int)P3MountPhase.Burst, 1)]
        [TestCase("sequential", (int)P3MountPhase.SequentialVolley, 2)]
        public void C5_T67_T80_TransferredActionsKeepCooldownAndPrepaidCost(string modelName, int phase, int barrels)
        {
            using var b = new Battle();
            var installation = new HullInstallation(new DefinitionId("diagnostic.c5.nose"), InstallationKind.Gimbal,
                InstallationCalibre.M, new Vector3(0, 40, 12), Quaternion.identity, barrels, 180, 30, 45, -20, 70);
            var ship = b.Add(Vector3.zero, FleetHullClass.D, custom: new[] { installation });
            var next = b.Add(Vector3.left * 1600);
            b.Add(new Vector3(0, 45, 600), FleetHullClass.O, ShipSide.Enemy, configure: false);
            var resources = ship.Snapshot.Stats.P3Resources;
            Assert.That(b.Combat.TrySetP3Resources(Id(ship), new P3ResourceProfile(resources.MaxHullHP,
                resources.MaxShieldF, 0, 3, resources.MaxWeaponEnergyMJ, 0)), Is.True);
            var mount = b.Ai.PilotBattery(Id(ship)).Mounts[0];
            var model = SurvivalCatalog.Stock.P3Weapons.Models.Single(item => item.Id.Value == "weapon.b8.test." + modelName);
            Assert.That(b.Weapons.EquipVolley(mount, model, model.BaseStats, barrels), Is.True);
            b.Take(ship);
            b.Pilot.Sample(PilotButtons.Fire, 0, Vector2.zero, 900);
            b.Advance(4);
            Assert.That(mount.Phase(5), Is.EqualTo((P3MountPhase)phase));
            var energy = ship.Snapshot.P3WeaponEnergyMJ;
            long launched = b.Weapons.Flights.Created;
            var spread = b.Weapons.SpreadState;
            b.Pilot.ToggleManualView();
            Assert.That(mount.Phase(5), Is.EqualTo((P3MountPhase)phase));
            b.Take(next);
            b.Advance(4);
            Assert.That(mount.Phase(10), Is.EqualTo(P3MountPhase.Cooldown));
            Assert.That(ship.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(energy));
            Assert.That(b.Weapons.Flights.Created, Is.EqualTo(launched));
            Assert.That(b.Weapons.SpreadState, Is.EqualTo(spread));
            Assert.That(b.Volleys.All(volley => volley.Origin == ShotOrigin.Manual), Is.True);
        }

        [Test]
        public void C5_T84_T102_T116_T138_OrdersSlotsAndFlagshipSurviveRepeatedTransfers()
        {
            using var b = new Battle();
            var flag = b.Add(Vector3.zero, FleetHullClass.U);
            var wing = b.Add(Vector3.left * 1000);
            var enemy = b.Add(Vector3.forward * 7000, side: ShipSide.Enemy, configure: false);
            var group = b.Groups.Create(ShipSide.Player, "C5", Color.cyan);
            Assert.That(b.Groups.Add(group, Id(flag)), Is.True);
            Assert.That(b.Groups.Add(group, Id(wing)), Is.True);
            Assert.That(b.Groups.AssignFlagship(group, Id(flag)), Is.True);
            Assert.That(b.Groups.IssueGroup(group, Move(Vector3.forward * 3500), P3OrderMode.Replace), Is.True);
            b.Advance(5);
            var initial = b.Groups.Capture(group);
            long wingSlot = initial.Slots.Single(slot => slot.Carrier == Id(wing)).Id;
            long groupOrder = initial.Orders[0].Id;

            b.Take(wing);
            Assert.That(b.Ai.IssueOrder(Id(wing), Move(wing.Snapshot.Kinematics.Position), P3OrderMode.Replace), Is.True);
            Assert.That(b.Ai.IssueOrder(Id(wing), new P3OrderRequest(P3OrderKind.AttackTarget, Id(enemy)), P3OrderMode.Append), Is.True);
            b.Advance(10);
            Assert.That(b.Ai.CaptureOrders(Id(wing)).Value.Queue, Has.Count.EqualTo(2));
            b.Kill(enemy);
            Assert.That(b.Ai.CaptureOrders(Id(wing)).Value.Active.Kind, Is.EqualTo(P3OrderKind.MoveTo));
            var destination = new Vector3(-200, 200, 6500);
            Assert.That(b.Ai.IssueOrder(Id(wing), Move(destination), P3OrderMode.Replace), Is.True);
            Assert.That(b.Combat.TrySetDiagnosticP3Shield(Id(wing), 0), Is.True);
            b.Advance(5);
            Assert.That(b.Ai.Capture(Id(wing)).Intent.Mode, Is.EqualTo(P3AiMode.ManualOverride));
            Assert.That(b.Maneuvers.TryCapture(Id(wing), out var applied) && applied.Priority == P3MotionPriority.Manual, Is.True);
            b.Take(flag);
            Assert.That(b.Ai.Capture(Id(wing)).Intent.Mode, Is.EqualTo(P3AiMode.Retreat));
            Assert.That(b.Ai.CaptureOrders(Id(wing)).Value.Active.Point, Is.EqualTo(destination));
            Assert.That(b.Groups.Capture(group).Flagship, Is.EqualTo(Id(flag)));
            Assert.That(b.Ai.CancelOrders(Id(wing)), Is.True);
            Assert.That(b.Combat.TrySetDiagnosticP3Shield(Id(wing), wing.Snapshot.Stats.MaxShield), Is.True);
            b.Advance(6);
            Assert.That(b.Groups.Capture(group).Leader, Is.EqualTo(Id(wing)));
            Assert.That(b.Groups.Capture(group).Orders[0].Id, Is.EqualTo(groupOrder));
            b.Pilot.ToggleManualView();
            Assert.That(b.Groups.Capture(group).Leader, Is.EqualTo(Id(wing)));

            for (int i = 0; i < 32; i++)
            {
                b.Take(wing);
                Assert.That(b.Groups.Capture(group).Slots.Single(slot => slot.Carrier == Id(wing)).Id, Is.EqualTo(wingSlot));
                b.Pilot.ToggleManualView();
                b.Take(flag);
                Assert.That(b.Ai.PilotBattery(Id(wing)).Piloted, Is.False);
                b.Pilot.RequestRelease();
                b.Advance();
                Assert.That(b.Groups.Capture(group).Leader, Is.EqualTo(Id(flag)));
                Assert.That(b.Groups.Capture(group).Orders[0].Id, Is.EqualTo(groupOrder));
            }
            Assert.That(b.Volleys, Is.Empty);
            b.Take(flag);
            b.Pilot.Select(Id(flag));
            b.Kill(flag);
            Assert.That(b.Pilot.Mode, Is.EqualTo(P3CameraMode.TacticalObserver));
            Assert.That(b.Pilot.PilotedCarrier.IsValid || b.Pilot.SelectedCarrier.IsValid || b.Pilot.ObservedCarrier.IsValid, Is.False);
            Assert.That(b.Pilot.InputActive || b.Pilot.Paused, Is.False);
            Assert.That(b.Groups.Capture(group).Flagship, Is.EqualTo(Id(wing)));
            Assert.That(b.Events.Any(item => item.Kind == P3PilotEventKind.ControlledCarrierDestroyed), Is.True);
        }

        [Test]
        public void C5_T124_DisposalAfterUnityDestroysTheColliderClearsOwnership()
        {
            using var b = new Battle();
            var ship = b.Add(Vector3.zero, arm: true);
            b.Take(ship);
            var battery = b.Ai.PilotBattery(Id(ship));
            UnityEngine.Object.DestroyImmediate(ship.HullCollider);
            Assert.DoesNotThrow(b.Pilot.Dispose);
            Assert.That(battery.Piloted || b.Pilot.InputActive || b.Pilot.PilotedCarrier.IsValid, Is.False);
            Assert.That(b.Pilot.Mode, Is.EqualTo(P3CameraMode.TacticalObserver));
        }

        [Test]
        public void C5_T48_T53_T135_CameraClearsHullAndSnapshotHasDurableState()
        {
            using var b = new Battle();
            var small = b.Add(Vector3.left * 900);
            var large = b.Add(Vector3.right * 2200, FleetHullClass.A, orientation: Quaternion.Euler(0, 95, 10));
            var eye = new GameObject("C5 camera test");
            try
            {
                var camera = eye.AddComponent<Camera>();
                camera.enabled = false;
                camera.aspect = 16f / 9;
                var controller = new P3PilotCamera(camera);
                foreach (var ship in new[] { small, large })
                {
                    b.Take(ship);
                    var box = (BoxCollider)ship.HullCollider;
                    var pose = ship.Snapshot.Kinematics;
                    foreach (var mode in new[] { P3CameraMode.ManualFirstPerson, P3CameraMode.ManualThirdPerson })
                    {
                        controller.Render(mode, ship.Snapshot, new Bounds(box.center, box.size), 0);
                        var local = Quaternion.Inverse(pose.Orientation) * (camera.transform.position - pose.Position);
                        Assert.That(local.y, Is.GreaterThan(box.size.y / 2));
                        if (mode == P3CameraMode.ManualThirdPerson)
                            Assert.That(-local.z, Is.GreaterThan(box.size.z / 2));
                        Assert.That(Quaternion.Angle(camera.transform.rotation, pose.Orientation), Is.LessThan(0.02));
                        Assert.That(Camera.VerticalToHorizontalFieldOfView(camera.fieldOfView, camera.aspect), Is.EqualTo(90).Within(0.02));
                    }
                }
                b.Pilot.Select(Id(small));
                b.Pilot.Sample(PilotButtons.Forward, PilotButtons.Fire, Vector2.one, 1000);
                var snapshot = new P3PilotSnapshot(b.Pilot, camera);
                Assert.That(snapshot.Selected, Is.EqualTo(Id(small)));
                Assert.That(snapshot.Piloted, Is.EqualTo(Id(large)));
                Assert.That(snapshot.Observed.IsValid, Is.False);
                Assert.That(snapshot.Mode, Is.EqualTo(P3CameraMode.ManualFirstPerson));
                Assert.That(snapshot.CameraPosition, Is.EqualTo(eye.transform.position));
                Assert.That(snapshot.Setpoint, Is.EqualTo(b.Pilot.Setpoint));
                Assert.That(snapshot.Paused, Is.False);
            }
            finally { UnityEngine.Object.DestroyImmediate(eye); }
        }
    }
}
