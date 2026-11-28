using System.Collections.Generic;
using FleetSurvival.Ballistics;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.Tests
{
    public sealed class GunIntegrationTests
    {
        private const double Step = 0.02;

        [Test]
        public void CurrentMuzzleAndCarrierVelocityOnMovingTurningShip()
        {
            var initial = new ShipKinematics(new Vector3(-7, 3, 4), Quaternion.Euler(0, 25, 0),
                new Vector3(9, -2, 4), Vector3.up);
            using var run = new GunRun(GunLane.Miss, initial);
            run.Combat.AdvanceFrame(5 * Step);
            var pose = run.Shooter.Snapshot.Kinematics;
            Assert.That(Vector3.Distance(pose.Position, initial.Position), Is.GreaterThan(0.1f));
            Assert.That(Quaternion.Angle(pose.Orientation, initial.Orientation), Is.GreaterThan(0.1f));
            run.SetTrigger(false, true);
            run.Combat.AdvanceFrame(Step);
            var shot = run.LastLaunch;
            Assert.That(shot.Source, Is.EqualTo(run.Shooter.Snapshot.Id));
            Assert.That(shot.Origin, Is.EqualTo(ShotOrigin.Manual));
            var forward = pose.Orientation * Vector3.forward;
            Assert.That(Vector3.Distance((float3)shot.Position, pose.Position + forward * 8f), Is.LessThan(1e-4));
            Assert.That(Vector3.Distance((float3)shot.Velocity, pose.LinearVelocity + forward * 500f), Is.LessThan(1e-4));
        }

        [Test]
        public void HoldingTriggerHonoursCooldownEnergyExhaustionAndRecovery()
        {
            using var run = new GunRun(GunLane.Miss);
            var shots = new List<int>();
            var energy = new List<float>();
            run.SetTrigger(true, true);
            for (int tick = 0; tick <= 150; tick++)
            {
                var count = run.Flights.Created;
                run.Combat.AdvanceFrame(Step);
                if (run.Flights.Created != count)
                {
                    shots.Add(tick);
                    energy.Add(run.Shooter.Snapshot.Resources.WeaponEnergyJoules);
                }
                if (tick == 149)
                    Assert.That(run.Shooter.Snapshot.Resources.WeaponEnergyJoules, Is.EqualTo(20f).Within(1e-4));
            }
            CollectionAssert.AreEqual(new[] { 0, 25, 50, 150 }, shots);
            var expected = new[] { 30.2f, 15.2f, 0.2f, 0.2f };
            for (int i = 0; i < expected.Length; i++)
                Assert.That(energy[i], Is.EqualTo(expected[i]).Within(1e-4));
        }

        [Test]
        public void MovingTargetsReceiveFirstHitAndExactlyOneDestruction()
        {
            using var run = new GunRun(GunLane.Targets);
            Assert.That(MovementSimulation.StepSeconds, Is.EqualTo(Step));
            Assert.That(ContinuousContact.Step, Is.EqualTo(Step));
            var hits = new List<CombatDamage>();
            var deaths = new List<CombatDamage>();
            run.Combat.Damaged += hits.Add;
            run.Combat.Destroyed += deaths.Add;
            run.SetTrigger(true, true);
            run.Combat.AdvanceFrame(151 * Step);
            run.SetTrigger(false, false);
            run.Combat.AdvanceFrame(20 * Step);
            Assert.That(hits.Count, Is.EqualTo(4));
            Assert.That(hits[0].Before.Kinematics.Position.x, Is.GreaterThan(0.5f));
            for (int i = 0; i < hits.Count; i++)
            {
                Assert.That(hits[i].Cause, Is.EqualTo(DamageCause.Projectile));
                Assert.That(hits[i].Source, Is.EqualTo(run.Shooter.Snapshot.Id));
                Assert.That(hits[i].After.Id, Is.EqualTo((i < 3 ? run.Near : run.Far).Snapshot.Id));
            }
            Assert.That(hits[0].ShieldLost, Is.EqualTo(25));
            Assert.That(hits[0].HullLost, Is.Zero);
            Assert.That(hits[1].After.Resources.Hull, Is.EqualTo(50));
            Assert.That(hits[2].After.Resources.Hull, Is.Zero);
            Assert.That(deaths.Count, Is.EqualTo(1));
            Assert.That(deaths[0].After.Id, Is.EqualTo(run.Near.Snapshot.Id));
            Assert.That(run.Flights.Count, Is.Zero);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void BarrierOrClearMissEndsOnlyOnce(bool blocked)
        {
            using var run = new GunRun(blocked ? GunLane.Barrier : GunLane.Miss);
            var ends = new List<FlightEnd>();
            run.FlightAdvanced += () =>
            {
                for (int i = 0; i < run.Flights.EventCount; i++)
                    ends.Add(run.Flights.Events[i]);
            };
            run.SetTrigger(false, true);
            run.Combat.AdvanceFrame(40 * Step);
            Assert.That(ends.Count, Is.EqualTo(1));
            var end = ends[0];
            Assert.That(end.Reason, Is.EqualTo(blocked ? EndReason.Obstacle : EndReason.Lifetime));
            Assert.That(end.Shot.Position.z, Is.EqualTo(blocked ? 42 : 308).Within(1e-5));
            Assert.That((end.Tick - 1) * Step + end.Time, Is.EqualTo(blocked ? 0.068 : 0.6).Within(1e-7));
            Assert.That(end.Target, Is.EqualTo(blocked ? run.Barrier.Id : default(InstanceId)));
            Assert.That(run.Near.Snapshot.Resources.Shield, Is.EqualTo(25));
            Assert.That(run.Far.Snapshot.Resources.Shield, Is.EqualTo(25));
            Assert.That(run.Hits, Is.Zero);
            Assert.That(run.Flights.Count, Is.Zero);
        }

        [Test]
        public void PresentationRendersActualSegmentsAndLeavesControlRunRepeatable()
        {
            var enabled = Record(true);
            CollectionAssert.AreEqual(enabled, Record(false));
            CollectionAssert.AreEqual(enabled, Record(true));
        }

        private static List<object> Record(bool visible)
        {
            using var run = new GunRun(GunLane.Targets);
            var parent = new GameObject("Tracer test");
            var material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            using var view = new GunTrails(parent.transform, material, run);
            var shipViews = visible
                ? new[]
                {
                    new CombatShipView(parent.transform, material, run.Shooter, Color.blue),
                    new CombatShipView(parent.transform, material, run.Near, Color.red),
                    new CombatShipView(parent.transform, material, run.Far, Color.red)
                }
                : System.Array.Empty<CombatShipView>();
            var record = new List<object>();
            try
            {
                view.SetVisible(visible);
                run.Combat.Damaged += d => record.Add((d.Step, d.After.Id.Value, d.ShieldLost, d.HullLost, d.Destroyed));
                foreach (var shipView in shipViews)
                    run.Combat.Damaged += damage =>
                    {
                        if (shipView.Motor.Snapshot.Id == damage.After.Id)
                            shipView.Flash(damage.HullLost > 0);
                    };
                run.SetTrigger(true, true);
                int terminalChecks = 0;
                for (int tick = 0; tick < 175; tick++)
                {
                    run.Combat.AdvanceFrame(Step);
                    foreach (var shipView in shipViews)
                        shipView.Render();
                    view.Render();
                    record.Add((run.Flights.Created, run.Flights.Count, run.Shooter.Snapshot.Resources.WeaponEnergyJoules,
                        run.Near.Snapshot.Resources.Hull, run.Far.Snapshot.Resources.Hull));
                    for (int j = 0; j < run.Flights.Count; j++)
                    {
                        var flying = run.Flights.At(j);
                        record.Add((flying.Id.Value, flying.Position, flying.Velocity, flying.Lifetime));
                    }
                    for (int j = 0; j < run.Flights.EventCount; j++)
                    {
                        var end = run.Flights.Events[j];
                        record.Add((end.Tick, end.Time, end.Shot.Id.Value, end.Target.Value, end.Reason, end.Shot.Position));
                        if (visible)
                        {
                            var vertices = view.Mesh.vertices;
                            Vector3 start = (float3)(end.Shot.Position - end.Shot.Velocity * end.Time);
                            Assert.That(vertices[vertices.Length - 2], Is.EqualTo(start));
                            Assert.That(vertices[vertices.Length - 1], Is.EqualTo((Vector3)(float3)end.Shot.Position));
                        }
                        terminalChecks++;
                    }
                    if (!visible)
                        Assert.That(view.Mesh.vertexCount, Is.Zero);
                }
                Assert.That(terminalChecks, Is.EqualTo(4));
                return record;
            }
            finally
            {
                foreach (var shipView in shipViews)
                    shipView.Dispose();
                Object.Destroy(parent);
                Object.Destroy(material);
            }
        }
    }
}
