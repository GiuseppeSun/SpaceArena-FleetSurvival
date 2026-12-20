using FleetSurvival.Ballistics;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using NUnit.Framework;
using UnityEngine;

namespace FleetSurvival.PlayMode.Tests
{
    public sealed class P3RatingPlayTests
    {
        [Test]
        public void WaveBossSpawnsAtFullRatedStrengthForEveryHull()
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat);
            var service = new P3Rating(RatingProfile.Default);
            foreach (var hull in SurvivalCatalog.Stock.FleetHulls.Ships)
            {
                var input = FleetHullArena.EnemyInput(hull, true, 2);
                var pose = new ShipKinematics(Vector3.right * (int)hull.Class * 1500,
                    Quaternion.identity, Vector3.zero, Vector3.zero);
                var motor = combat.AddShip(hull.Configuration, pose, ShipSide.Enemy,
                    effective: input.Ship, fleetClass: hull.Class);
                var battery = weapons.Attach(motor, hull.Class, hull.Installations);
                for (int i = 0; i < input.Guns.Count; i++)
                    Assert.True(weapons.Equip(battery.Mounts[i], 0, input.Guns[i].Model));
                var snapshot = motor.Snapshot;
                Assert.AreEqual(input.Ship.MaxHull, snapshot.Resources.Hull);
                Assert.AreEqual(input.Ship.MaxShield, snapshot.Resources.Shield);
                Assert.AreEqual(hull.Flight, snapshot.Stats.Motion.Flight);
                Assert.AreEqual(service.Calculate(input).Total, weapons.Ratings.Read(snapshot.Id).Total, .001);
            }
        }

        [Test]
        public void D1_SharedProjectileScansOncePerSnapshotThenRefreshes()
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat);
            var ai = weapons.EnableAi(weapons.Ratings, stagger: false);
            var maneuvers = weapons.EnableManeuvers(41, stagger: false);
            var hull = SurvivalCatalog.Stock.FleetHulls.Ships[3];
            InstanceId Add(Vector3 position, ShipSide side)
            {
                var motor = hull.Spawn(combat, new ShipKinematics(position, Quaternion.identity,
                    Vector3.zero, Vector3.zero), side);
                if (side == ShipSide.Player)
                {
                    var pack = weapons.Attach(motor, hull.Class, hull.Installations);
                    Assert.True(ai.Configure(pack, SurvivalCatalog.Stock.AiProfiles.DefaultFor(hull.Class)));
                }
                return motor.Snapshot.Id;
            }
            var own = Add(Vector3.zero, ShipSide.Player);
            Add(Vector3.right * 200, ShipSide.Player);
            var source = Add(Vector3.back * 3000, ShipSide.Enemy);
            P3ManeuverFixture.LaunchGuided(weapons.Flights, source, own, ShipSide.Enemy,
                new Vector3(0, 0, -960), GuidedFamily.Torpedo);
            for (int tick = 0; tick < 25; tick++) combat.AdvanceStep();
            Assert.Greater(maneuvers.Metrics.FuseScans, 1);
            Assert.Greater(maneuvers.Metrics.FuseReuses, 0);
            Assert.LessOrEqual(maneuvers.Metrics.FuseScans, 25);
        }

        [Test]
        public void D1_PreparedMotionMatchesOriginalSegmentEquation()
        {
            using var combat = new CombatRun();
            var pose = new ShipKinematics(Vector3.zero, Quaternion.Euler(12, 73, 5),
                new Vector3(15, -12, 40), Vector3.zero);
            var ship = SurvivalCatalog.Stock.FleetHulls.Ships[0].Spawn(combat, pose).Snapshot;
            var flight = ship.Stats.Motion.Flight;
            foreach (var intent in new[] { P3MotionIntent.Stop(), new P3MotionIntent(pose.LinearVelocity),
                new P3MotionIntent(new Vector3(230, 0, -970)), new P3MotionIntent(Vector3.left * 45) })
            {
                var plan = new P3ManeuverFlight.TravelPlan(ship, intent);
                var goal = intent.Brake ? Vector3.zero : P3ManeuverFlight.Limit(intent.Velocity, pose.Orientation, flight);
                var delta = goal - pose.LinearVelocity;
                float speed = delta.magnitude;
                for (int i = 0; i <= 160; i++)
                {
                    float t = i * .02f;
                    var expected = pose.LinearVelocity * t;
                    if (speed >= .0001f)
                    {
                        var axis = delta / speed;
                        float accel = intent.Brake ? P3ManeuverFlight.BrakeAcceleration(flight) :
                            P3ManeuverFlight.Acceleration(axis, pose.Orientation, flight);
                        float dt = Mathf.Min(t, speed / accel);
                        expected = pose.LinearVelocity * dt + axis * (.5f * accel * dt * dt) + goal * (t - dt);
                    }
                    Assert.AreEqual(expected, plan.At(t));
                }
            }
        }

        [TestCase(0,"stock"), TestCase(1,"stock"), TestCase(2,"stock"), TestCase(3,"stock")]
        [TestCase(4,"stock"), TestCase(5,"stock"), TestCase(6,"stock")]
        [TestCase(0,"beam.continuous"), TestCase(0,"beam.charged"), TestCase(0,"beam.pulse"), TestCase(0,"burst")]
        [TestCase(3,"support"), TestCase(3,"reserve"), TestCase(1,"limited"), TestCase(0,"boost")]
        [TestCase(0,"drive"), TestCase(0,"shield"), TestCase(0,"regenerator"), TestCase(0,"empty")]
        public void T09_T11_T13_T16_T17_Battle(int index, string variant)
        {
            foreach (int seed in new[] { 41, 97 })
                Debug.Log(P3RatingTrial.Battle(index, seed, variant));
        }

        [Test] public void T16_T18_AiReadsCanonicalRevision()
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat);
            var hull = SurvivalCatalog.Stock.FleetHulls.Ships[0];
            var ship = hull.Spawn(combat, new ShipKinematics(Vector3.zero, Quaternion.identity, Vector3.zero, Vector3.zero));
            var id = ship.Snapshot.Id;
            var cache = weapons.Ratings;
            var ai = weapons.EnableAi(cache);
            var battery = weapons.Attach(ship,hull.Class,hull.Installations);
            Assert.True(ai.Configure(battery, SurvivalCatalog.Stock.AiProfiles.DefaultFor(hull.Class)));
            Assert.True(cache.TryGet(id,out var first));
            for (int i = 0; i < 10; i++) combat.AdvanceStep();
            Assert.AreEqual(first,cache.Read(id).Total);
            Assert.AreEqual(1,cache.Calculations);
            cache.ChangeProfile(RatingProfile.Default with { Version = "test", Motion = 30 });
            Assert.Greater(cache.Read(id).Total, first);
            Assert.AreEqual(2,cache.Calculations);
        }
    }
}
