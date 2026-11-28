using System.Collections;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Combat;
using FleetSurvival.Movement;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace FleetSurvival.Tests
{
    public sealed class SimulationTimeTests
    {
        private const double Step = MovementSimulation.StepSeconds;

        [Test]
        public void SixSpeedsAndPausePreserveTheFixedStepAndRequestedSpeed()
        {
            using var run = new CombatRun();
            var time = new SimulationTime();
            Assert.That(time.Requested, Is.EqualTo(1));
            for (int i = 0; i < 3; i++)
                time.ChangeSpeed(-1);
            foreach (double speed in new[] { 0.25, 0.5, 1, 2, 4, 8 })
            {
                Assert.That(time.Requested, Is.EqualTo(speed));
                time.ChangeSpeed(1);
            }
            Assert.That(time.Requested, Is.EqualTo(8));
            time.RecordCost(10);
            Assert.That(time.Effective, Is.EqualTo(1.6));
            Assert.That(time.Advance(0.099, run.AdvanceStep), Is.EqualTo(7));
            time.TogglePause(true);
            time.ChangeSpeed(-1);
            Assert.That(time.Requested, Is.EqualTo(4));
            Assert.That(time.Effective, Is.Zero);
            time.Advance(60, run.AdvanceStep);
            Assert.That(run.Movement.TimeSeconds, Is.EqualTo(0.14).Within(1e-12));
            Assert.That(time.Limit, Is.EqualTo(1.6));
            time.TogglePause(true);
            Assert.That(time.Advance(12, run.AdvanceStep), Is.Zero);
            Assert.That(time.Advance(0.025, run.AdvanceStep), Is.EqualTo(2));
            Assert.That(run.Movement.TimeSeconds, Is.EqualTo(0.18).Within(1e-12));
            Assert.That(MovementSimulation.FixedStep, Is.EqualTo(0.02f));
        }

        [Test]
        public void OverloadCanGoBelowOnePercentAndRecoversAtTheSpecifiedRate()
        {
            using var run = new CombatRun();
            var time = new SimulationTime();
            var ticks = new List<int>();
            run.StepStarting += ticks.Add;
            time.RecordCost(2000);
            Assert.That(time.Effective, Is.EqualTo(0.008));
            for (int i = 0; i < 9; i++)
                time.Advance(0.25, run.AdvanceStep);
            Assert.That(ticks, Is.Empty);
            Assert.That(time.Limit, Is.EqualTo(0.008));

            run.Movement.MeasureStep = _ => time.RecordCost(2);
            for (int i = 0; i < 3 && ticks.Count == 0; i++)
                time.Advance(0.25, run.AdvanceStep);
            Assert.That(ticks.Count, Is.EqualTo(1));
            time.Advance(2.999, run.AdvanceStep);
            Assert.That(time.Limit, Is.EqualTo(0.008));
            time.Advance(0.101, run.AdvanceStep);
            Assert.That(time.Limit, Is.EqualTo(0.018).Within(1e-12));
            for (int i = 0; i < 10; i++)
                time.Advance(0.1, run.AdvanceStep);
            Assert.That(time.Limit, Is.EqualTo(0.118).Within(1e-12));
            Assert.That(ticks, Is.EqualTo(Enumerable.Range(0, ticks.Count)));

            var extreme = new SimulationTime();
            extreme.RecordCost(double.MaxValue);
            Assert.That(extreme.Effective, Is.GreaterThan(0).And.LessThan(0.001));
            extreme.Advance(60, run.AdvanceStep);
            Assert.That(extreme.PendingGameSeconds, Is.InRange(0d, Step));

            var slowFrames = new SimulationTime();
            int advanced = 0;
            for (int i = 0; i < 10; i++)
                slowFrames.Advance(0.101, () => { advanced++; slowFrames.RecordCost(2); });
            Assert.That(advanced, Is.EqualTo(50));
            Assert.That(slowFrames.Effective, Is.EqualTo(1));
            Assert.That(slowFrames.Measured, Is.EqualTo(1 / 1.01).Within(1e-12));
            Assert.That(slowFrames.Advance(60, () => { }), Is.LessThanOrEqualTo(13));
            Assert.That(slowFrames.PendingGameSeconds, Is.LessThan(Step));
        }

        [Test]
        public void MeasuredCpuWorkConstrainsLivePhysicsTicksAndBoundsTheFrame()
        {
            using var run = new MixedRun(MixedLane.SmallAlly);
            var time = new SimulationTime();
            double cost = 0;
            run.Combat.StepStarting += _ => SimulationTime.BurnCpu(40);
            run.Combat.Movement.MeasureStep = elapsed =>
            {
                cost = elapsed * (1000d / System.Diagnostics.Stopwatch.Frequency);
                time.RecordCost(cost);
            };
            Assert.That(time.Advance(0.25, run.Combat.AdvanceStep), Is.EqualTo(1));
            Assert.That(cost, Is.GreaterThanOrEqualTo(39.9));
            Assert.That(time.Limit, Is.EqualTo(16 / cost).Within(1e-12));
            Assert.That(time.Limit, Is.LessThan(0.41));
            Assert.That(time.PendingGameSeconds, Is.LessThan(Step));
            Assert.That(time.Advance(0.25, run.Combat.AdvanceStep), Is.EqualTo(1));
            Assert.That(run.Combat.Movement.TimeSeconds, Is.EqualTo(2 * Step));
            TestContext.WriteLine($"Measured overload tick {cost:F2} ms, limit {time.Limit:F4}x");
        }

        [Test]
        public void EqualTickCountsPreserveMotionShotsHitsAndResourceRecovery()
        {
            var normal = FlyAt(0);
            foreach (int speed in new[] { -2, 2 })
            {
                var result = FlyAt(speed);
                Assert.That(result.shots, Is.EqualTo(normal.shots));
                Assert.That(result.events, Is.EqualTo(normal.events));
                Assert.That(Vector3.Distance(result.position, normal.position), Is.LessThanOrEqualTo(0.001f));
                Assert.That(result.shield, Is.EqualTo(normal.shield).Within(1e-4f));
                Assert.That(result.energy, Is.EqualTo(normal.energy).Within(1e-4f));
            }
        }

        private static (Vector3 position, long shots, (int step, long shot)[] events, float shield, float energy)
            FlyAt(int speed)
        {
            using var run = new MixedRun(MixedLane.SmallAlly);
            var time = new SimulationTime();
            for (int i = 0; i < Mathf.Abs(speed); i++)
                time.ChangeSpeed(System.Math.Sign(speed));
            var lead = run.Lead;
            Assert.That(run.SetControl(lead.Id, ShotOrigin.Manual), Is.True);
            Assert.That(run.RequestShot(lead.Id), Is.True);
            var initial = lead.Motor.Snapshot;
            run.SamplePilot(PilotButtons.Left, 0, Vector2.zero, 1000);
            var wing = run.Wing;
            var events = new List<(int, long)>();
            run.Combat.Damaged += hit =>
            {
                if (hit.Projectile.HasValue)
                    events.Add((hit.Step, hit.Projectile.Value.Id.Value));
            };
            for (int i = 0; i < 5 && run.Combat.Movement.StepNumber == 0; i++)
                time.Advance(0.02, run.Combat.AdvanceStep, 1);
            Assert.That(run.Combat.Movement.StepNumber, Is.EqualTo(1));
            Assert.That(lead.Motor.Snapshot.Resources.WeaponEnergyJoules, Is.LessThan(initial.Resources.WeaponEnergyJoules));
            for (int i = 0; i < 1000 && run.Combat.Movement.StepNumber < 220; i++)
                time.Advance(0.02, run.Combat.AdvanceStep, 220 - run.Combat.Movement.StepNumber);
            var position = lead.Motor.Snapshot.Kinematics.Position;
            var shield = wing.Motor.Snapshot.Resources.Shield;
            var energy = lead.Motor.Snapshot.Resources.WeaponEnergyJoules;
            Assert.That(run.Combat.Movement.StepNumber, Is.EqualTo(220));
            Assert.That(Vector3.Distance(position, initial.Kinematics.Position), Is.GreaterThan(0.1f));
            Assert.That(run.Flights.Created, Is.EqualTo(1));
            Assert.That(events.Count, Is.EqualTo(1));
            Assert.That(shield, Is.GreaterThan(wing.Motor.Snapshot.Stats.MaxShield - 2.5f));
            Assert.That(energy, Is.EqualTo(initial.Resources.WeaponEnergyJoules).Within(1e-4f));
            return (position, run.Flights.Created, events.ToArray(), shield, energy);
        }

        [UnityTest]
        public IEnumerator CriticalMemoryWarningRequiresAConfirmedManualResume()
        {
            const ulong MiB = 1024 * 1024;
            var fixture = new InputTestFixture();
            fixture.Setup();
            float oldScale = Time.timeScale;
            Scene scene = default;
            try
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                Time.timeScale = 0;
                scene = EditorSceneManager.LoadSceneInPlayMode("Assets/Scenes/MixedFleetArena.unity",
                    new LoadSceneParameters(LoadSceneMode.Additive));
                yield return new WaitUntil(() => scene.isLoaded);
                var arena = scene.GetRootGameObjects().Single().GetComponent<MixedArena>();
                ulong? available = 512 * MiB;
                arena.ResourcePressure = new MemoryPressure(() => available);
                var run = arena.Run;
                var before = run.Participants.Select(ship => ship.Motor.Snapshot).ToArray();
                arena.Advance(Step);
                Assert.That(arena.TimeLabel(), Does.Contain("CRITICAL MEMORY"));
                Assert.That(run.Combat.Movement.Paused, Is.True);
                PressSpace();
                Assert.That(run.Combat.Movement.Paused, Is.True);
                available = null;
                PressSpace();
                Assert.That(run.Combat.Movement.Paused, Is.True);
                available = 769 * MiB;
                arena.Advance(1);
                Assert.That(run.Combat.Movement.StepNumber, Is.Zero);
                Assert.That(run.Participants.Select(ship => ship.Motor.Snapshot), Is.EqualTo(before));
                PressSpace();
                Assert.That(arena.TimeLabel(), Does.Not.Contain("CRITICAL MEMORY"));
                Assert.That(run.Combat.Movement.StepNumber, Is.Zero);
                arena.Advance(Step);
                Assert.That(run.Combat.Movement.StepNumber, Is.EqualTo(1));

                void PressSpace()
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Space));
                    InputSystem.Update();
                    arena.Advance(Step);
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    InputSystem.Update();
                }
            }
            finally
            {
                Time.timeScale = oldScale;
                if (scene.isLoaded)
                    SceneManager.UnloadSceneAsync(scene);
                fixture.TearDown();
            }
        }
    }
}
