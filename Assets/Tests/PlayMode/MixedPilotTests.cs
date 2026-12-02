using System.Collections;
using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using FleetSurvival.Presentation;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace FleetSurvival.Tests
{
    public sealed class MixedPilotTests
    {
        private const double Step = MovementSimulation.StepSeconds;
        private const string ArenaPath = "Assets/Scenes/MixedFleetArena.unity";

        [Test]
        public void ShortKeyboardAndMouseInputReachTheNextTickOnce()
        {
            var fixture = new InputTestFixture();
            fixture.Setup();
            try
            {
                var keys = InputSystem.AddDevice<Keyboard>();
                var mouse = InputSystem.AddDevice<Mouse>();
                using var run = new MixedRun(MixedLane.SmallAlly);
                using var input = new MixedPilotInput();
                Assert.That(run.SetControl(run.Lead.Id, ShotOrigin.Manual), Is.True);
                input.Enable();

                InputSystem.QueueStateEvent(keys, new KeyboardState(Key.W, Key.D, Key.R, Key.Q));
                InputSystem.QueueStateEvent(keys, new KeyboardState());
                InputSystem.QueueStateEvent(mouse, new MouseState { delta = new Vector2(100, 30) }.WithButton(MouseButton.Left));
                InputSystem.QueueStateEvent(mouse, new MouseState());
                InputSystem.Update();
                Sample(run, input, 0.005);
                Assert.That(run.Combat.Movement.StepNumber, Is.Zero);
                Assert.That(run.Flights.Created, Is.Zero);

                InputSystem.Update();
                Sample(run, input, Step - 0.005);
                var motor = run.Lead.Motor;
                Assert.That(motor.Command.Translation.x, Is.Positive);
                Assert.That(motor.Command.Translation.y, Is.Positive);
                Assert.That(motor.Command.Translation.z, Is.Positive);
                Assert.That(motor.Command.Rotation.x, Is.Negative);
                Assert.That(motor.Command.Rotation.y, Is.Positive);
                Assert.That(motor.Command.Rotation.z, Is.Positive);
                Assert.That(Vector2.Distance(run.VirtualStick, new Vector2(0.4f, 0.12f)), Is.LessThan(1e-6));
                Assert.That(run.Flights.Created, Is.EqualTo(1));
                Assert.That(run.Flights.At(0).Origin, Is.EqualTo(ShotOrigin.Manual));

                run.Combat.AdvanceFrame(Step);
                Assert.That(motor.Command.Translation.x, Is.Zero);
                Assert.That(motor.Command.Translation.y, Is.Zero);
                Assert.That(motor.Command.Translation.z, Is.EqualTo(3.5f / 350f).Within(1e-6));
                Assert.That(motor.Command.Rotation.z, Is.Zero);

                InputSystem.QueueStateEvent(keys, new KeyboardState(Key.X));
                InputSystem.QueueStateEvent(keys, new KeyboardState());
                InputSystem.Update();
                Sample(run, input, Step);
                Assert.That(motor.Command.Brake, Is.True);
                run.Combat.AdvanceFrame(20 * Step);
                Assert.That(motor.Command.Brake, Is.False);
                Assert.That(motor.Command.Translation.z, Is.Zero);
                Assert.That(run.Flights.Created, Is.EqualTo(1));
                Assert.That(run.LastContact.Value.Target, Is.EqualTo(run.Wing.Id));
            }
            finally
            {
                fixture.TearDown();
            }
        }

        [Test]
        public void HandoffPreservesStateAndShotAttributionAndRestoresAutomaticCommands()
        {
            using var run = new MixedRun(MixedLane.Battle);
            Assert.That(run.SetControl(run.Lead.Id, ShotOrigin.Manual), Is.True);
            run.SamplePilot(PilotButtons.Left, PilotButtons.Fire, new Vector2(80, 0), 1000);
            run.Combat.AdvanceFrame(Step);
            var fired = run.Flights.At(0);
            Assert.That(fired.Origin, Is.EqualTo(ShotOrigin.Manual));

            run.Combat.AdvanceFrame(2 * Step);
            run.SamplePilot(0, PilotButtons.Fire, Vector2.zero, 1000);
            var before = run.Participants.Select(participant => participant.Motor.Snapshot).ToArray();
            Assert.That(run.SetControl(run.Wing.Id, ShotOrigin.Manual), Is.True);
            Assert.That(run.Piloted, Is.SameAs(run.Wing));
            Assert.That(run.VirtualStick, Is.EqualTo(Vector2.zero));
            Assert.That(run.Participants.Select(participant => participant.Motor.Snapshot), Is.EqualTo(before));

            run.Combat.AdvanceFrame(7 * Step);
            var flights = Enumerable.Range(0, run.Flights.Count).Select(i => run.Flights.At(i)).ToArray();
            Assert.That(flights.Any(shot => shot.Source == run.Lead.Id && shot.Origin == ShotOrigin.Automatic), Is.True);
            Assert.That(flights.Any(shot => shot.Source == run.Wing.Id && shot.Origin == ShotOrigin.Manual), Is.False);
            Assert.That(flights.Count(shot => shot.Source == run.Lead.Id && shot.Origin == ShotOrigin.Manual), Is.EqualTo(2));
            Assert.That(flights.Single(shot => shot.Id == fired.Id).Origin, Is.EqualTo(ShotOrigin.Manual));
            Assert.That(run.Lead.Motor.Command.Rotation, Is.EqualTo(Vector3.zero));
        }

        [UnityTest]
        public IEnumerator ObserverSelectionViewsAndPilotRightsRemainIndependentDuringPause()
        {
            var fixture = new InputTestFixture();
            fixture.Setup();
            float timeScale = Time.timeScale;
            Scene scene = default;
            try
            {
                var keys = InputSystem.AddDevice<Keyboard>();
                var mouse = InputSystem.AddDevice<Mouse>();
                Time.timeScale = 0f;
                scene = EditorSceneManager.LoadSceneInPlayMode(ArenaPath, new LoadSceneParameters(LoadSceneMode.Additive));
                yield return new WaitUntil(() => scene.isLoaded);
                var arena = scene.GetRootGameObjects().Single().GetComponent<MixedArena>();
                arena.ResetLane(MixedLane.SmallAlly);
                var run = arena.Run;

                Tap(arena, keys, Key.Space);
                Assert.That(run.Combat.Movement.Paused, Is.True);
                Tap(arena, keys, Key.UpArrow);
                Assert.That(arena.TimeControl.Requested, Is.EqualTo(2));
                Tap(arena, keys, Key.DownArrow);
                Assert.That(arena.TimeControl.Requested, Is.EqualTo(1));
                var before = run.Participants.Select(participant => participant.Motor.Snapshot).ToArray();

                Select(arena.Observer, $"Enemy #{run.EnemyFrigate.Id.Value}");
                Assert.That(arena.Observer.IsFollowing, Is.True);
                Tap(arena, keys, Key.J);
                Assert.That(run.Piloted, Is.Null);

                Select(arena.Observer, $"Allied base #{run.BaseId.Value}");
                Tap(arena, keys, Key.J);
                Assert.That(run.Piloted, Is.Null);

                Select(arena.Observer, $"Player #{run.Lead.Id.Value}");
                var selected = arena.Observer.Selected;
                Assert.That(run.Piloted, Is.Null);
                Tap(arena, keys, Key.J);
                Assert.That(run.Piloted, Is.SameAs(run.Lead));
                AssertView(arena, MixedView.FirstPerson, "Pilot camera");
                Tap(arena, keys, Key.F4);
                AssertView(arena, MixedView.ThirdPerson, "Pilot camera");
                Tap(arena, keys, Key.PageUp);
                Assert.That(run.Piloted, Is.SameAs(run.Wing));
                Assert.That(arena.Observer.Selected, Is.SameAs(selected));
                Tap(arena, keys, Key.F4);
                AssertView(arena, MixedView.Observer, "Observer camera");
                Assert.That(arena.Observer.IsFollowing, Is.True);
                Tap(arena, keys, Key.Escape);
                arena.Observer.Step(0, new ObserverCommand { Exit = true });
                Assert.That(arena.Observer.IsFollowing, Is.False);
                var position = arena.Observer.transform.position;
                arena.Observer.Step(0.1f, new ObserverCommand { Movement = Vector3.forward });
                Assert.That(arena.Observer.transform.position, Is.Not.EqualTo(position));
                Assert.That(run.Piloted, Is.SameAs(run.Wing));

                Select(arena.Observer, $"Player #{run.Frigate.Id.Value}");
                Tap(arena, keys, Key.J);
                Assert.That(run.Piloted, Is.SameAs(run.Frigate));
                AssertView(arena, MixedView.FirstPerson, "Pilot camera");
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left));
                Tap(arena, keys, Key.Space);
                Assert.That(run.Combat.Movement.Paused, Is.False);
                Assert.That(run.Participants.Select(participant => participant.Motor.Snapshot), Is.EqualTo(before));
                Assert.That(run.Combat.Movement.StepNumber, Is.Zero);
                arena.Advance(5 * Step);
                Assert.That(run.Combat.Movement.StepNumber, Is.EqualTo(5));
                Assert.That(run.Flights.Created, Is.Zero);
                Tap(arena, keys, Key.J);
                Assert.That(run.Piloted, Is.Null);
                AssertView(arena, MixedView.Observer, "Observer camera");
            }
            finally
            {
                Time.timeScale = timeScale;
                if (scene.isLoaded)
                    SceneManager.UnloadSceneAsync(scene);
                fixture.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator DestroyedPilotReturnsToObserverAndCannotBeSelectedByPilotCycle()
        {
            var fixture = new InputTestFixture();
            fixture.Setup();
            float timeScale = Time.timeScale;
            Scene scene = default;
            try
            {
                var keys = InputSystem.AddDevice<Keyboard>();
                Time.timeScale = 0f;
                scene = EditorSceneManager.LoadSceneInPlayMode(ArenaPath, new LoadSceneParameters(LoadSceneMode.Additive));
                yield return new WaitUntil(() => scene.isLoaded);
                var arena = scene.GetRootGameObjects().Single().GetComponent<MixedArena>();
                arena.ResetLane(MixedLane.SmallAlly);
                var run = arena.Run;

                Select(arena.Observer, $"Enemy #{run.EnemyFighter.Id.Value}");
                var selected = arena.Observer.Selected;
                Tap(arena, keys, Key.PageUp);
                Assert.That(run.Piloted, Is.SameAs(run.Lead));
                Assert.That(run.Combat.QueueDiagnosticHit(run.Lead.Id, 1000, 1000), Is.True);
                arena.Advance(Step);
                Assert.That(run.Lead.Alive, Is.False);
                Assert.That(run.Piloted, Is.Null);
                AssertView(arena, MixedView.Observer, "Observer camera");
                Assert.That(arena.Observer.IsFollowing, Is.True);
                Assert.That(arena.Observer.Selected, Is.SameAs(selected));

                Tap(arena, keys, Key.PageUp);
                Assert.That(run.Piloted, Is.SameAs(run.Wing));
                Tap(arena, keys, Key.PageDown);
                Assert.That(run.Piloted, Is.SameAs(run.Frigate));
            }
            finally
            {
                Time.timeScale = timeScale;
                if (scene.isLoaded)
                    SceneManager.UnloadSceneAsync(scene);
                fixture.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator AutonomousObserverReleasesThePilotAndKeepsTheOrderAndMountState()
        {
            var fixture = new InputTestFixture();
            fixture.Setup();
            float timeScale = Time.timeScale;
            Scene scene = default;
            try
            {
                var keys = InputSystem.AddDevice<Keyboard>();
                Time.timeScale = 0f;
                scene = EditorSceneManager.LoadSceneInPlayMode("Assets/Scenes/AutonomousFleetArena.unity",
                    new LoadSceneParameters(LoadSceneMode.Additive));
                yield return new WaitUntil(() => scene.isLoaded);
                var arena = scene.GetRootGameObjects().Single().GetComponent<MixedArena>();
                var run = arena.Run;
                var lead = run.Lead;
                var position = lead.Motor.Snapshot.Kinematics.Position;
                Select(arena.Observer, $"Player #{lead.Id.Value}");
                Tap(arena, keys, Key.J);
                AssertView(arena, MixedView.FirstPerson, "Pilot camera");
                FleetMountTests.Place(run.EnemyFighter, position + Vector3.forward * 650f);
                Assert.That(run.SetMoveOrder(lead.Id, position + Vector3.right * 800f), Is.True);
                Assert.That(run.RequestShot(lead.Id), Is.True);
                arena.Advance(Step);
                var mount = lead.Battery.Mounts[0];
                Assert.That(mount.NextShotStep, Is.EqualTo(10));
                var before = (mount.Target, mount.LocalDirection, mount.NextShotStep, lead.Motor.Snapshot.Resources);
                Tap(arena, keys, Key.F4);
                AssertView(arena, MixedView.ThirdPerson, "Pilot camera");
                Tap(arena, keys, Key.F4);
                AssertView(arena, MixedView.Observer, "Observer camera");
                Assert.That(run.Piloted, Is.Null);
                Assert.That((mount.Target, mount.LocalDirection, mount.NextShotStep, lead.Motor.Snapshot.Resources),
                    Is.EqualTo(before));
                arena.Advance(Step);
                Assert.That(lead.Ai.Maneuver, Is.EqualTo(CombatManeuver.MoveOrder));
            }
            finally
            {
                Time.timeScale = timeScale;
                if (scene.isLoaded)
                    SceneManager.UnloadSceneAsync(scene);
                fixture.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator FleetManualInputIsCancelledOnFocusLossAndPause()
        {
            var fixture = new InputTestFixture();
            fixture.Setup();
            float timeScale = Time.timeScale;
            Scene scene = default;
            try
            {
                var keys = InputSystem.AddDevice<Keyboard>();
                Time.timeScale = 0f;
                scene = EditorSceneManager.LoadSceneInPlayMode(ArenaPath, new LoadSceneParameters(LoadSceneMode.Additive));
                yield return new WaitUntil(() => scene.isLoaded);
                var arena = scene.GetRootGameObjects().Single().GetComponent<MixedArena>();
                arena.ResetLane(MixedLane.Autonomous);
                arena.SendMessage("OnApplicationFocus", true);
                var run = arena.Run;
                var lead = run.Lead;
                Select(arena.Observer, $"Player #{lead.Id.Value}");
                Tap(arena, keys, Key.J);
                Assert.That(run.Piloted, Is.SameAs(lead));
                var position = lead.Motor.Snapshot.Kinematics.Position;
                FleetMountTests.Place(run.EnemyFighter, position + Vector3.forward * 600f);
                run.Combat.AdvanceFrame(Step);

                Assert.That(FleetMountTests.TicksBeforeWeaponUpdate(run, lead), Is.Positive);
                Assert.That(run.RequestShot(lead.Id), Is.True);
                arena.SendMessage("OnApplicationFocus", false);
                Assert.That(lead.PendingShot, Is.Null);
                arena.SendMessage("OnApplicationFocus", true);
                run.Combat.AdvanceFrame((FleetMountTests.TicksBeforeWeaponUpdate(run, lead) + 1) * Step);
                Assert.That(FleetMountTests.SourceShots(run, lead), Is.Empty);

                Tap(arena, keys, Key.Space);
                Assert.That(run.Combat.Movement.Paused, Is.True);
                Tap(arena, keys, Key.Space);
                Assert.That(run.Combat.Movement.Paused, Is.False);
                Assert.That(FleetMountTests.TicksBeforeWeaponUpdate(run, lead), Is.Positive);
                Assert.That(run.RequestShot(lead.Id), Is.True);
                Tap(arena, keys, Key.Space);
                Assert.That(run.Combat.Movement.Paused, Is.True);
                Assert.That(lead.PendingShot, Is.Null);
                Tap(arena, keys, Key.Space);
                Assert.That(run.Combat.Movement.Paused, Is.False);
                run.Combat.AdvanceFrame((FleetMountTests.TicksBeforeWeaponUpdate(run, lead) + 1) * Step);
                Assert.That(FleetMountTests.SourceShots(run, lead), Is.Empty);

                Assert.That(run.RequestShot(lead.Id), Is.True);
                run.Combat.AdvanceFrame((FleetMountTests.TicksBeforeWeaponUpdate(run, lead) + 1) * Step);
                var shots = FleetMountTests.SourceShots(run, lead).ToArray();
                Assert.That(shots, Has.Length.EqualTo(2));
                Assert.That(shots.All(shot => shot.Origin == ShotOrigin.Manual), Is.True);
            }
            finally
            {
                Time.timeScale = timeScale;
                if (scene.isLoaded)
                    SceneManager.UnloadSceneAsync(scene);
                fixture.TearDown();
            }
        }

        private static void Sample(MixedRun run, MixedPilotInput input, double seconds)
        {
            var (held, pressed, look) = input.Read();
            run.SamplePilot(held, pressed, look, 1000);
            run.Combat.AdvanceFrame(seconds);
        }

        private static void Tap(MixedArena arena, Keyboard keys, Key key)
        {
            InputSystem.QueueStateEvent(keys, new KeyboardState(key));
            InputSystem.Update();
            arena.Advance(0);
            InputSystem.QueueStateEvent(keys, new KeyboardState());
            InputSystem.Update();
            arena.Advance(0);
        }

        private static void Select(ObserverCamera observer, string identifier)
        {
            for (int i = 0; i < CameraTarget.Count; i++)
            {
                observer.Step(0, new ObserverCommand { Next = true });
                if (observer.Selected?.Identifier == identifier)
                {
                    observer.Step(0, new ObserverCommand { Focus = true });
                    return;
                }
            }

            Assert.Fail($"Observer target {identifier} is missing.");
        }

        private static void AssertView(MixedArena arena, MixedView mode, string cameraName)
        {
            Assert.That(arena.ViewMode, Is.EqualTo(mode));
            Assert.That(arena.Observer.isActiveAndEnabled, Is.EqualTo(mode == MixedView.Observer));
            Assert.That(arena.GetComponentsInChildren<Camera>().Where(view => view.isActiveAndEnabled)
                .Select(view => view.name), Is.EqualTo(new[] { cameraName }));
        }
    }
}
