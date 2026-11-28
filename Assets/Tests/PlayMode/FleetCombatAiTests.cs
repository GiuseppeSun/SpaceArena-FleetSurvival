using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using NUnit.Framework;
using UnityEngine;

namespace FleetSurvival.Tests
{
    public sealed class FleetCombatAiTests
    {
        private const double Step = MovementSimulation.StepSeconds;
        private static readonly Bounds RemoteObstacle = new(Vector3.up * 10000f, Vector3.one);
        private static readonly FixedGun[] Guns = { Laser.Mount };

        [Test]
        public void TargetingIsStableUsesTheTaskAndKeepsAnAvailableTarget()
        {
            var own = Contact(1, ShipSide.Player, Vector3.zero);
            var left = Contact(3, ShipSide.Enemy, Vector3.left * 100f);
            var right = Contact(2, ShipSide.Enemy, Vector3.right * 100f);
            var ally = Contact(4, ShipSide.Player, Vector3.right);
            var missing = Contact(5, ShipSide.Enemy, Vector3.forward, available: false);
            var big = Contact(6, ShipSide.Enemy, Vector3.forward * 50f, hullClass: ShipContactClass.Large);
            var contacts = new[] { left, right, ally, missing, big };
            Assert.That(Select(own, default, contacts), Is.EqualTo(right.Id));
            Assert.That(Select(own, default, contacts.Reverse().ToArray()), Is.EqualTo(right.Id));
            Assert.That(Select(own, left.Id, contacts), Is.EqualTo(left.Id));
            Assert.That(Select(own, missing.Id, contacts), Is.EqualTo(right.Id));
            Assert.That(CombatTargeting.Select(own, default, contacts, CombatTask.DefendArea, left.Position).Id,
                Is.EqualTo(left.Id));
        }

        [Test]
        public void DestroyedTargetIsReplacedAtTheNextSimulationStep()
        {
            using var run = new MixedRun(MixedLane.Autonomous);
            run.Combat.AdvanceFrame(Step);
            var ai = run.Lead.Ai;
            var target = ai.Target;
            Assert.That(target.IsValid, Is.True);
            Assert.That(run.Combat.QueueDiagnosticHit(target, 1000f, 1000f), Is.True);
            run.Combat.AdvanceFrame(2 * Step);
            Assert.That(run.TryGetLiving(target, out _), Is.False);
            Assert.That(ai.Target.IsValid, Is.True);
            Assert.That(ai.Target, Is.Not.EqualTo(target));
            Assert.That(run.TryGetLiving(ai.Target, out _), Is.True);
        }

        [Test]
        public void FightersOutsideTheArenaReturnAndAcquireEachOther()
        {
            using var movement = new MovementSimulation();
            var configuration = MixedShipProfile.LaserFighter.Configuration;
            var outside = Vector3.right * ((float)ContinuousContact.Arena + 50f);
            var blue = movement.AddShip(configuration, Pose(outside + Vector3.back * 300f));
            var orange = movement.AddShip(configuration,
                new ShipKinematics(outside + Vector3.forward * 300f, Quaternion.LookRotation(Vector3.back),
                    Vector3.zero, Vector3.zero), ShipSide.Enemy);
            var blueAi = new FleetCombatAi(CombatTask.DefendArea, Guns);
            var orangeAi = new FleetCombatAi(CombatTask.Engage, Guns);
            var contacts = new CombatContact[2];

            void Tick(int step)
            {
                contacts[0] = CombatContact.Observe(blue.Snapshot, ShipContactClass.Small);
                contacts[1] = CombatContact.Observe(orange.Snapshot, ShipContactClass.Small);
                Drive(blue, blueAi, 0, 1, step);
                Drive(orange, orangeAi, 1, 0, step);
            }

            void Drive(ShipMotor motor, FleetCombatAi ai, int own, int opponent, int step)
            {
                var ship = motor.Snapshot;
                var tracked = ai.Target.IsValid ? contacts[opponent] : default;
                motor.Command = ai.Update(step, contacts[own], ship.Kinematics, ship.Stats.Motion,
                    contacts, tracked, RemoteObstacle).Movement;
            }

            movement.AdvanceFrame(Step, Tick);
            Assert.That(contacts[0].Available || contacts[1].Available, Is.False);
            Assert.That(blueAi.Target.IsValid || orangeAi.Target.IsValid, Is.False);
            for (int i = 0; i < 700 && !(blueAi.Target.IsValid && orangeAi.Target.IsValid); i++)
                movement.AdvanceFrame(Step, Tick);

            Assert.That(blueAi.Target, Is.EqualTo(orange.Snapshot.Id));
            Assert.That(orangeAi.Target, Is.EqualTo(blue.Snapshot.Id));
        }

        [Test]
        public void HiddenEquipmentAndResourcesProduceIdenticalContactsAndCommands()
        {
            var fitted = MixedShipProfile.Fighter.Configuration;
            var catalog = new DefinitionCatalog();
            catalog.Register(fitted.Hull);
            var empty = new ShipConfiguration(catalog, fitted.Hull.Id);
            var enemyPose = Pose(new Vector3(8f, 0f, 190f), Vector3.right * 18f);
            var first = ShipState.Create(new RunInstanceIds(1), fitted, ShipSide.Enemy, enemyPose).Read();
            var second = ShipState.Create(new RunInstanceIds(1), empty, ShipSide.Enemy, enemyPose).Read();
            Assert.That(first.Configuration.Equipment, Is.Not.SameAs(second.Configuration.Equipment));
            Assert.That(first.Resources.WeaponEnergyJoules, Is.Not.EqualTo(second.Resources.WeaponEnergyJoules));
            Assert.That(first.Resources.Shield, Is.Not.EqualTo(second.Resources.Shield));

            var left = CombatContact.Observe(first, ShipContactClass.Small);
            var right = CombatContact.Observe(second, ShipContactClass.Small);
            Assert.That(left, Is.EqualTo(right));
            var own = Contact(1, ShipSide.Player, Vector3.zero);
            var firstAi = new FleetCombatAi(CombatTask.Engage, Guns);
            var secondAi = new FleetCombatAi(CombatTask.Engage, Guns);
            var firstIntent = firstAi.Update(0, own, Pose(Vector3.zero), fitted.Hull.Motion,
                new[] { left }, default, RemoteObstacle);
            var secondIntent = secondAi.Update(0, own, Pose(Vector3.zero), fitted.Hull.Motion,
                new[] { right }, default, RemoteObstacle);
            Assert.That(firstAi.Target, Is.EqualTo(secondAi.Target));
            Assert.That(firstAi.Maneuver, Is.EqualTo(secondAi.Maneuver));
            Assert.That(firstIntent.Movement, Is.EqualTo(secondIntent.Movement));
            Assert.That(firstIntent.Fire, Is.EqualTo(secondIntent.Fire));
        }

        [Test]
        public void FighterFinishesAPassFiresDuringBreakWhenAlignedAndStartsAnotherPass()
        {
            using var movement = new MovementSimulation();
            var fighter = movement.AddShip(MixedShipProfile.Fighter.Configuration, Pose(Vector3.zero));
            var target = Contact(2, ShipSide.Enemy, Vector3.forward * 1730f);
            var contacts = new[] { target };
            var ai = new FleetCombatAi(CombatTask.Engage, Guns);
            var states = new List<CombatManeuver> { ai.Maneuver };
            float reattackDistance = 0f;
            bool firedOnPass = false, firedDuringBreak = false;
            movement.AdvanceFrame(42, step =>
            {
                var ship = fighter.Snapshot;
                var own = CombatContact.Observe(ship, ShipContactClass.Small);
                var intent = ai.Update(step, own, ship.Kinematics, ship.Stats.Motion, contacts, target, RemoteObstacle);
                fighter.Command = intent.Movement;
                Assert.That(intent.Movement.Translation.x, Is.Zero);
                Assert.That(intent.Movement.Translation.y, Is.Zero);
                if (ai.Maneuver != states[^1])
                {
                    states.Add(ai.Maneuver);
                    if (ai.Maneuver == CombatManeuver.Reattack)
                        reattackDistance = Vector3.Distance(own.Position, target.Position);
                }
                firedOnPass |= ai.Maneuver == CombatManeuver.AttackPass && intent.Fire;
                firedDuringBreak |= ai.Maneuver == CombatManeuver.BreakAway && intent.Fire;
            });

            TestContext.WriteLine($"Fighter states {string.Join(" → ", states)}, reattack at {reattackDistance:F1} m");
            Assert.That(states.Take(6), Is.EqualTo(new[] { CombatManeuver.Search, CombatManeuver.Approach,
                CombatManeuver.AttackPass, CombatManeuver.BreakAway, CombatManeuver.Reattack, CombatManeuver.AttackPass }));
            Assert.That(firedOnPass, Is.True);
            Assert.That(firedDuringBreak, Is.True);
            Assert.That(reattackDistance, Is.InRange(FleetCombatAi.ReattackDistance, 5000f));
        }

        [Test]
        public void FrigateUsesHighestTierTracksMovingTargetAndHonorsMoveOrder()
        {
            var guns = new[] { new FixedGun(1, 800f, 1f), new FixedGun(2, 450f, 1f), Laser.Mount };
            Assert.That(FixedGun.MainBattery(guns).Range, Is.EqualTo(450f));
            using var movement = new MovementSimulation();
            var frigate = movement.AddShip(MixedShipProfile.LaserFrigate.Configuration, Pose(Vector3.zero));
            var ai = new FleetCombatAi(CombatTask.Engage, Guns);
            var velocity = new Vector3(16f, 3f, 18f);
            var contacts = new CombatContact[1];
            void Tick(int step)
            {
                var target = Contact(2, ShipSide.Enemy, Vector3.forward * 2070f + velocity * (float)(step * Step), velocity);
                contacts[0] = target;
                var ship = frigate.Snapshot;
                var own = CombatContact.Observe(ship, ShipContactClass.Large);
                frigate.Command = ai.Update(step, own, ship.Kinematics, ship.Stats.Motion, contacts,
                    target, RemoteObstacle).Movement;
            }
            movement.AdvanceFrame(22d, Tick);
            var pose = frigate.Snapshot.Kinematics;
            float distance = Vector3.Distance(pose.Position, contacts[0].Position);
            TestContext.WriteLine($"Frigate range {distance:F1} m, speed {pose.LinearVelocity.magnitude:F1} m/s");
            Assert.That(ai.Maneuver, Is.EqualTo(CombatManeuver.Position));
            Assert.That(distance, Is.InRange(1863f, 2277f));
            Assert.That(Vector3.Distance(pose.LinearVelocity, velocity), Is.LessThan(9f));
            Assert.That(Vector3.Angle(pose.Orientation * Vector3.forward, contacts[0].Position - pose.Position),
                Is.LessThan(5f));

            ai.OrderMove(pose.Position + Vector3.right * 200f);
            movement.AdvanceFrame(6d, Tick);
            Assert.That(ai.Maneuver, Is.EqualTo(CombatManeuver.MoveOrder));
            Assert.That(frigate.Snapshot.Kinematics.Position.x - pose.Position.x, Is.GreaterThan(40f));
            ai.OrderMove(null);
            movement.AdvanceFrame(Step, Tick);
            Assert.That(ai.Maneuver, Is.EqualTo(CombatManeuver.Position));
        }

        [Test]
        public void GunLeadsCrossingTargetAndRejectsBlockedOrOutOfRangeShots()
        {
            var hull = MixedShipProfile.Fighter.Configuration.Hull.Motion;
            var moving = Contact(2, ShipSide.Enemy, Vector3.forward * 180f, Vector3.right * 40f);
            var pose = Pose(Vector3.zero, Vector3.left * 15f);
            var own = Contact(1, ShipSide.Player, Vector3.zero);
            var gun = Laser.Mount;
            Assert.That(gun.TryAim(pose, hull, moving, out var aim), Is.True);
            Assert.That(aim.x, Is.EqualTo((moving.Velocity.x - pose.LinearVelocity.x) / gun.Speed).Within(1e-5f));
            Assert.That(gun.CanFire(pose, hull, own, moving, new[] { moving }, RemoteObstacle), Is.False);

            for (int i = 0; i < 4; i++)
            {
                gun.TryAim(pose, hull, moving, out aim);
                pose = new ShipKinematics(pose.Position, Quaternion.LookRotation(aim), pose.LinearVelocity,
                    Vector3.zero);
            }
            var smallAlly = Contact(3, ShipSide.Player, new Vector3(9f, 0f, 90f));
            var bigAlly = Contact(3, ShipSide.Player, smallAlly.Position, hullClass: ShipContactClass.Large);
            Assert.That(gun.CanFire(pose, hull, own, moving, new[] { moving, smallAlly }, RemoteObstacle),
                Is.True);
            Assert.That(gun.CanFire(pose, hull, own, moving, new[] { moving, bigAlly }, RemoteObstacle),
                Is.False);
            Assert.That(gun.CanFire(pose, hull, own, moving, new[] { moving },
                new Bounds(smallAlly.Position, Vector3.one * 20f)), Is.False);
            var still = Pose(Vector3.zero);
            var muzzle = FixedGun.Muzzle(still, hull);
            var inRange = Contact(2, ShipSide.Enemy, muzzle + Vector3.forward * 2300f);
            Assert.That(gun.CanFire(still, hull, own, inRange, new[] { inRange }, RemoteObstacle), Is.True);
            var far = Contact(2, ShipSide.Enemy, muzzle + Vector3.forward * 2301f, Vector3.back * 200f);
            Assert.That(gun.CanFire(still, hull, own, far, new[] { far }, RemoteObstacle), Is.False);
        }

        [Test]
        public void FleetsOfThirteenCloseFightWithRealHitsOnBothSidesAndContinueAfterALoss()
        {
            using var run = new MixedRun(MixedLane.Autonomous);
            Assert.That(run.Participants.Count, Is.EqualTo(26));
            Assert.That(run.LiveStrength(ShipSide.Player).Composition, Is.EqualTo(new FleetComposition(10, 3)));
            Assert.That(run.LiveStrength(ShipSide.Enemy).Composition, Is.EqualTo(new FleetComposition(10, 3)));
            var blue = run.Participants.Where(ship => ship.Motor.Snapshot.Side == ShipSide.Player).ToArray();
            var orange = run.Participants.Where(ship => ship.Motor.Snapshot.Side == ShipSide.Enemy).ToArray();
            Assert.That(Vector3.Distance(Centroid(blue), Centroid(orange)), Is.EqualTo(10000f));
            Assert.That(run.Piloted, Is.Null);
            foreach (var ship in run.Participants)
            {
                var state = ship.Motor.Snapshot;
                Assert.That(ship.Ai, Is.Not.Null);
                Assert.That(Vector3.Distance(state.Kinematics.Orientation * Vector3.forward,
                    state.Side == ShipSide.Player ? Vector3.forward : Vector3.back), Is.LessThan(1e-5f));
                Assert.That(state.Configuration, Is.SameAs(ship.Class == ShipContactClass.Small
                    ? MixedShipProfile.LaserFighter.Configuration : MixedShipProfile.LaserFrigate.Configuration));
                foreach (var other in run.Participants.Take(ship.Index))
                {
                    var otherState = other.Motor.Snapshot;
                    Assert.That(Vector3.Distance(state.Kinematics.Position, otherState.Kinematics.Position),
                        Is.GreaterThan((state.Stats.Motion.LengthMetres + otherState.Stats.Motion.LengthMetres) * 0.5f));
                }
            }
            run.Combat.AdvanceFrame(8d);
            Assert.That(Centroid(blue).z, Is.GreaterThan(-4900f));
            Assert.That(Centroid(orange).z, Is.LessThan(4900f));
            int firstLoss = 0, continuedHit = 0;
            var sides = new HashSet<ShipSide>();
            var firingClasses = new HashSet<ShipContactClass>();
            run.Combat.Destroyed += damage => { if (firstLoss == 0) firstLoss = damage.Step; };
            run.Combat.Damaged += damage =>
            {
                if (damage.Cause != DamageCause.Projectile)
                    return;
                sides.Add(damage.Projectile.Value.Side);
                firingClasses.Add(run.Participants.Single(ship => ship.Id == damage.Source).Class);
                Assert.That(damage.Projectile.Value.Origin, Is.EqualTo(ShotOrigin.Automatic));
                Assert.That(damage.PotentialShield, Is.EqualTo(8f));
                Assert.That(damage.PotentialHull, Is.EqualTo(1200f));
                Assert.That(damage.ShieldLost > 0 || damage.HullLost > 0, Is.True);
                if (firstLoss != 0 && damage.Step > firstLoss &&
                    run.LiveStrength(ShipSide.Player).Hull > 0 && run.LiveStrength(ShipSide.Enemy).Hull > 0)
                    continuedHit = damage.Step;
            };

            for (int i = 0; i < 82 && (sides.Count != 2 || firingClasses.Count != 2 || continuedHit == 0); i++)
                run.Combat.AdvanceFrame(1d);
            TestContext.WriteLine($"Shots {run.Flights.Created}; hits {run.Hits}; losses {run.Destroyed}; " +
                $"first loss step {firstLoss}; continued hit step {continuedHit}; classes {string.Join(", ", firingClasses)}");
            Assert.That(sides, Is.EquivalentTo(new[] { ShipSide.Player, ShipSide.Enemy }));
            Assert.That(firingClasses, Is.EquivalentTo(new[] { ShipContactClass.Small, ShipContactClass.Large }));
            Assert.That(firstLoss, Is.Positive);
            Assert.That(continuedHit, Is.GreaterThan(firstLoss));
        }

        [Test]
        public void ManualControlSuppressesAiAndReleaseReacquiresIntentWithoutLosingAnAcceptedShot()
        {
            using var run = new MixedRun(MixedLane.Autonomous);
            run.Combat.AdvanceFrame(Step);
            var lead = run.Lead;
            var target = lead.Ai.Target;
            Assert.That(run.SetControl(lead.Id, ShotOrigin.Manual), Is.True);
            run.SamplePilot(PilotButtons.Left, PilotButtons.Fire, new Vector2(100f, 0f), 1000f);
            run.Combat.AdvanceFrame(Step);
            Assert.That(lead.Motor.Command.Translation.x, Is.Negative);
            var shot = Enumerable.Range(0, run.Flights.Count).Select(i => run.Flights.At(i))
                .Single(flight => flight.Source == lead.Id);
            Assert.That(shot.Origin, Is.EqualTo(ShotOrigin.Manual));
            Assert.That(shot.Lifetime + Step, Is.EqualTo(2300d / 550d).Within(1e-10));
            Assert.That(lead.Ai.Target, Is.EqualTo(target));

            var frigate = run.Frigate;
            Assert.That(run.SetMoveOrder(frigate.Id, frigate.Motor.Snapshot.Kinematics.Position + Vector3.right * 500f),
                Is.True);
            run.ReleasePilot();
            run.Combat.AdvanceFrame(Step);
            Assert.That(run.Piloted, Is.Null);
            Assert.That(lead.Motor.Command.Translation.x, Is.Zero);
            Assert.That(lead.Motor.Command.Translation.y, Is.Zero);
            Assert.That(lead.Ai.Target, Is.EqualTo(target));
            var inFlight = Enumerable.Range(0, run.Flights.Count).Select(i => run.Flights.At(i))
                .Single(flight => flight.Id == shot.Id);
            Assert.That(inFlight.Origin, Is.EqualTo(ShotOrigin.Manual));
            Assert.That(frigate.Ai.Maneuver, Is.EqualTo(CombatManeuver.MoveOrder));
            Assert.That(run.SetMoveOrder(frigate.Id, null), Is.True);
            run.Combat.AdvanceFrame(Step);
            Assert.That(frigate.Ai.Maneuver, Is.EqualTo(CombatManeuver.Position));
        }

        [Test]
        public void FighterBypassesAnObstacleAndNavigationLeavesLowProgress()
        {
            using var movement = new MovementSimulation();
            var fighter = movement.AddShip(MixedShipProfile.Fighter.Configuration, Pose(Vector3.zero));
            var wall = new Bounds(Vector3.forward * 190f, new Vector3(28f, 16f, 12f));
            movement.AddObstacle(wall.center, wall.size);
            var ai = new FleetCombatAi(CombatTask.Engage, Guns);
            ai.OrderMove(Vector3.forward * 490f);
            int impacts = 0;
            movement.ContactStarted += _ => impacts++;
            movement.AdvanceFrame(14d, step =>
            {
                var ship = fighter.Snapshot;
                var own = CombatContact.Observe(ship, ShipContactClass.Small);
                fighter.Command = ai.Update(step, own, ship.Kinematics, ship.Stats.Motion,
                    System.ReadOnlySpan<CombatContact>.Empty, default, wall).Movement;
            });
            var position = fighter.Snapshot.Kinematics.Position;
            TestContext.WriteLine($"Obstacle bypass reached {position}, impacts {impacts}");
            Assert.That(position.z, Is.GreaterThan(450f));
            Assert.That(impacts, Is.Zero);

            var navigation = new CombatNavigation();
            var stuck = Contact(1, ShipSide.Player, Vector3.zero);
            var straight = Vector3.forward * 60f;
            Assert.That(navigation.Route(0, stuck, straight, RemoteObstacle, new[] { stuck }), Is.EqualTo(straight));
            Assert.That(navigation.Route(100, stuck, straight, RemoteObstacle, new[] { stuck }).x, Is.GreaterThan(0f));
        }

        private static InstanceId Select(CombatContact own, InstanceId current, CombatContact[] contacts) =>
            CombatTargeting.Select(own, current, contacts, CombatTask.Engage, Vector3.zero).Id;

        private static Vector3 Centroid(MixedRun.Participant[] fleet) =>
            fleet.Aggregate(Vector3.zero, (sum, ship) => sum + ship.Motor.Snapshot.Kinematics.Position) / fleet.Length;

        private static ShipKinematics Pose(Vector3 position, Vector3 velocity = default) =>
            new(position, Quaternion.identity, velocity, Vector3.zero);

        private static CombatContact Contact(long id, ShipSide side, Vector3 position, Vector3 velocity = default,
            bool available = true, ShipContactClass hullClass = ShipContactClass.Small) =>
            new(new InstanceId(id), side, hullClass, position, velocity,
                hullClass == ShipContactClass.Small ? 2.5f : 8f,
                hullClass == ShipContactClass.Small ? 7.5f : 21f, available);
    }
}
