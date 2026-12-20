#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using FleetSurvival.MovementTestArena;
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
    public sealed class MovementArenaTests
    {
        private const string ArenaPath = "Assets/Scenes/MovementTestArena.unity";
        private readonly InputTestFixture input = new();
        private Scene arenaScene;
        private MovementArena arena;
        private float previousTimeScale;

        [SetUp]
        public void SetUp() => previousTimeScale = Time.timeScale;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = previousTimeScale;
            if (arenaScene.IsValid() && arenaScene.isLoaded)
                yield return SceneManager.UnloadSceneAsync(arenaScene);
        }

        [UnityTest]
        public IEnumerator T15_DisablingCameraAndRenderingDoesNotChangeThePhysics()
        {
            Time.timeScale = 0f;
            yield return LoadArena();
            arena.enabled = false;
            var first = Replay();
            // Reload the complete scene for an identical initial ship and obstacle.
            yield return SceneManager.UnloadSceneAsync(arenaScene);

            yield return LoadArena();
            arena.enabled = false;
            arena.Observer.gameObject.SetActive(false);
            arena.Visuals.SetActive(false);
            var second = Replay();

            Assert.That(arena.Visuals.GetComponentsInChildren<Collider>(true), Is.Empty);
            Assert.That(arena.Visuals.GetComponentsInChildren<Rigidbody>(true), Is.Empty);
            MovementPhysicsTests.AssertKinematics(second, first);
            TestContext.WriteLine($"Both runs ended after 150 ticks at {second.Position:R}; no Collider or Rigidbody in visual root.");
        }

        [UnityTest]
        public IEnumerator T16_PauseAllowsFreeAndOrbitalCameraAndRestartClearsRun()
        {
            input.Setup();
            try
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                var mouse = InputSystem.AddDevice<Mouse>();
                int targetCount = CameraTarget.Count;
                yield return LoadArena();
                yield return null;
                Assert.That(CameraTarget.Count, Is.EqualTo(targetCount + 1));
                Assert.That(arena.Observer.isActiveAndEnabled, Is.True);

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.I));
                for (int frame = 0; frame < 120 && arena.Snapshot.Kinematics.LinearVelocity.z <= 0f; frame++)
                    yield return null;
                Assert.That(arena.Snapshot.Kinematics.LinearVelocity.z, Is.GreaterThan(0f));

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Space, Key.W));
                yield return null;
                yield return null;
                Assert.That(arena.Simulation.Paused, Is.True);
                int pausedStep = arena.Simulation.StepNumber;
                var paused = arena.Snapshot.Kinematics;
                var cameraBefore = arena.Observer.transform.position;
                for (int frame = 0; frame < 120 &&
                    Vector3.Distance(cameraBefore, arena.Observer.transform.position) <= 0.01f; frame++)
                    yield return null;
                Assert.That(Vector3.Distance(cameraBefore, arena.Observer.transform.position), Is.GreaterThan(0.01f));
                Assert.That(arena.Simulation.StepNumber, Is.EqualTo(pausedStep));
                MovementPhysicsTests.AssertKinematics(arena.Snapshot.Kinematics, paused);

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Tab, Key.F));
                yield return null;
                yield return null;
                Assert.That(arena.Observer.IsFollowing, Is.True);
                var target = arena.Observer.Selected;
                var orbitBefore = arena.Observer.transform.rotation;
                InputSystem.QueueStateEvent(mouse, new MouseState { delta = new Vector2(35f, 12f) }.WithButton(MouseButton.Right));
                yield return null;
                yield return null;
                Assert.That(Quaternion.Angle(orbitBefore, arena.Observer.transform.rotation), Is.GreaterThan(1f));
                Assert.That(arena.Simulation.StepNumber, Is.EqualTo(pausedStep));
                MovementPhysicsTests.AssertKinematics(arena.Snapshot.Kinematics, paused);

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.R));
                yield return null;
                yield return null;
                Assert.That(arena.Simulation.RunNumber, Is.EqualTo(2));
                Assert.That(arena.Simulation.Paused, Is.False);
                Assert.That(arena.Snapshot.Id.Value, Is.EqualTo(1));
                Assert.That(arena.Snapshot.Kinematics.Position, Is.EqualTo(Vector3.zero));
                Assert.That(arena.Snapshot.Kinematics.LinearVelocity, Is.EqualTo(Vector3.zero));
                Assert.That(CameraTarget.Count, Is.EqualTo(targetCount + 1));
                Assert.That(arena.Observer.Selected, Is.SameAs(target));
                Assert.That(Object.FindObjectsByType<ContactRelay>(FindObjectsSortMode.None).Length, Is.EqualTo(1));
                TestContext.WriteLine($"Pause held physics at tick {pausedStep} while both camera modes responded; R began run 2 with one target.");
            }
            finally
            {
                input.TearDown();
            }
        }

        private IEnumerator LoadArena()
        {
            arenaScene = EditorSceneManager.LoadSceneInPlayMode(ArenaPath, new LoadSceneParameters(LoadSceneMode.Additive));
            yield return new WaitUntil(() => arenaScene.isLoaded);
            arena = arenaScene.GetRootGameObjects().Single().GetComponent<MovementArena>();
        }

        private ShipKinematics Replay()
        {
            for (int i = 0; i < 150; i++)
                arena.AdvanceFrame(0.02, i < 90 ? new MovementCommand(Vector3.forward, Vector3.zero) :
                    new MovementCommand(Vector3.zero, Vector3.up));

            Assert.That(arena.Simulation.StepNumber, Is.EqualTo(150));
            return arena.Snapshot.Kinematics;
        }
    }
}
#endif
