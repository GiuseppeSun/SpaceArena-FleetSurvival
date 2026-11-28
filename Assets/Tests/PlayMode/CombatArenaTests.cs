#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using FleetSurvival.Combat;
using FleetSurvival.Core;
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
    public sealed class CombatArenaTests
    {
        private Scene scene;
        private CombatResourceArena arena;
        private float timeScale;

        [SetUp]
        public void SetUp()
        {
            timeScale = Time.timeScale;
            Time.timeScale = 0f;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (scene.IsValid() && scene.isLoaded)
                yield return SceneManager.UnloadSceneAsync(scene);
            Time.timeScale = timeScale;
        }

        [UnityTest]
        public IEnumerator T25_RealArenaHasSamePhysicsAndCombatWithPresentationDisabled()
        {
            scene = EditorSceneManager.LoadSceneInPlayMode("Assets/Scenes/CombatResourceTestArena.unity",
                new LoadSceneParameters(LoadSceneMode.Additive));
            yield return new WaitUntil(() => scene.isLoaded);
            arena = scene.GetRootGameObjects().Single().GetComponent<CombatResourceArena>();
            arena.enabled = false;
            int initialTargets = CameraTarget.Count;
            Assert.That(arena.Visuals.GetComponentsInChildren<CameraTarget>().Length, Is.EqualTo(2));

            arena.Restart("Head-on", 100f);
            var first = RunRam();
            Assert.That(arena.JournalCount, Is.EqualTo(2));
            Assert.That(CameraTarget.Count, Is.EqualTo(initialTargets));
            arena.Restart("Head-on", 100f);
            Assert.That(arena.JournalCount, Is.Zero);
            arena.Observer.gameObject.SetActive(false);
            arena.Visuals.SetActive(false);
            var second = RunRam();
            TestContext.WriteLine($"Visible hull: {first.Item1.Resources.Hull:R}, {first.Item2.Resources.Hull:R}, " +
                $"hidden: {second.Item1.Resources.Hull:R}, {second.Item2.Resources.Hull:R}.");
            AssertResources(second.Item1.Resources, first.Item1.Resources);
            AssertResources(second.Item2.Resources, first.Item2.Resources);
            MovementPhysicsTests.AssertKinematics(second.Item1.Kinematics, first.Item1.Kinematics);
            MovementPhysicsTests.AssertKinematics(second.Item2.Kinematics, first.Item2.Kinematics);
            Assert.That(arena.Visuals.GetComponentsInChildren<Collider>(true), Is.Empty);

            arena.Restart("Lethal", 145f);
            arena.Visuals.SetActive(true);
            var last = RunRam();
            Assert.That(last.Item1.Resources.LifeStatus, Is.EqualTo(ShipLifeStatus.Destroyed));
            Assert.That(last.Item2.Resources.LifeStatus, Is.EqualTo(ShipLifeStatus.Destroyed));
            Assert.That(CameraTarget.Count, Is.EqualTo(initialTargets - 2));
            Assert.That(arena.JournalCount, Is.EqualTo(4));
        }

        [UnityTest]
        public IEnumerator GunArenaCameraFollowsMovingTargetAndReleasesItOnDestruction()
        {
            var input = new InputTestFixture();
            input.Setup();
            float captureDeltaTime = Time.captureDeltaTime;
            try
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                Time.timeScale = 1f;
                Time.captureDeltaTime = 0.02f;
                scene = EditorSceneManager.LoadSceneInPlayMode("Assets/Scenes/GunTestArena.unity",
                    new LoadSceneParameters(LoadSceneMode.Additive));
                yield return new WaitUntil(() => scene.isLoaded);

                var root = scene.GetRootGameObjects().Single();
                var observer = root.GetComponentsInChildren<ObserverCamera>().Single();
                var targets = root.GetComponentsInChildren<CameraTarget>();
                var near = targets.Single(target => target.Identifier == "Enemy #2");
                var far = targets.Single(target => target.Identifier == "Enemy #3");

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Tab));
                yield return null;
                yield return null;
                Assert.That(observer.Selected?.Identifier, Is.EqualTo("Player #1"));
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Tab, Key.F));
                yield return null;
                yield return null;
                Assert.That(observer.Selected, Is.SameAs(near));
                Assert.That(observer.IsFollowing, Is.True);
                var start = near.Center;
                var cameraStart = observer.transform.position;

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.G));
                for (int frame = 0; frame < 12; frame++)
                    yield return null;
                Assert.That(Vector3.Distance(near.Center, start), Is.GreaterThan(0.5f));
                Assert.That(Vector3.Distance(observer.transform.position, cameraStart), Is.GreaterThan(0.5f));
                for (int frame = 0; frame < 130 && near.isActiveAndEnabled; frame++)
                    yield return null;
                yield return null;

                Assert.That(near.isActiveAndEnabled, Is.False);
                Assert.That(far.isActiveAndEnabled, Is.True);
                Assert.That(observer.Selected, Is.Null);
                Assert.That(observer.IsFollowing, Is.False);
                TestContext.WriteLine("GunTestArena: camera followed the moving near target and released it after destruction by keyboard fire.");
            }
            finally
            {
                Time.captureDeltaTime = captureDeltaTime;
                input.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator ArenaRoutesKeyboardOnlyToSelectedShipAndResumesAfterRestart()
        {
            var input = new InputTestFixture();
            input.Setup();
            try
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                Time.timeScale = 1f;
                scene = EditorSceneManager.LoadSceneInPlayMode("Assets/Scenes/CombatResourceTestArena.unity",
                    new LoadSceneParameters(LoadSceneMode.Additive));
                yield return new WaitUntil(() => scene.isLoaded);
                arena = scene.GetRootGameObjects().Single().GetComponent<CombatResourceArena>();

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Tab, Key.F));
                yield return null;
                yield return null;
                Assert.That(arena.Observer.Selected?.Identifier, Is.EqualTo("Player #1"));
                Assert.That(arena.Observer.IsFollowing, Is.True);

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.I));
                for (int frame = 0; frame < 120 && arena.Player.Snapshot.Kinematics.LinearVelocity.z <= 0f; frame++)
                    yield return null;
                Assert.That(arena.Player.Snapshot.Kinematics.LinearVelocity.z, Is.GreaterThan(0f));
                Assert.That(arena.Enemy.Snapshot.Kinematics.LinearVelocity, Is.EqualTo(Vector3.zero));

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Space));
                yield return null;
                yield return null;
                int paused = arena.Run.Movement.StepNumber;
                Assert.That(arena.Run.Movement.Paused, Is.True);
                for (int i = 0; i < 5; i++)
                    yield return null;
                Assert.That(arena.Run.Movement.StepNumber, Is.EqualTo(paused));

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.R));
                yield return null;
                yield return null;
                Assert.That(arena.Run.Movement.RunNumber, Is.EqualTo(2));
                Assert.That(arena.Run.Movement.Paused, Is.False);
                Assert.That(arena.Player.Snapshot.Kinematics.LinearVelocity, Is.EqualTo(Vector3.zero));
                Assert.That(arena.JournalCount, Is.Zero);
                TestContext.WriteLine($"Tab/F selected and followed Player #1; only Player accelerated; Space paused at tick {paused}; R ran a fresh scene.");
            }
            finally
            {
                input.TearDown();
            }
        }

        private static void AssertResources(ShipResources actual, ShipResources expected)
        {
            const float tolerance = 0.0001f;
            Assert.That(actual.Shield, Is.EqualTo(expected.Shield).Within(tolerance));
            Assert.That(actual.Hull, Is.EqualTo(expected.Hull).Within(tolerance));
            Assert.That(actual.WeaponEnergyJoules, Is.EqualTo(expected.WeaponEnergyJoules).Within(tolerance));
            Assert.That(actual.LifeStatus, Is.EqualTo(expected.LifeStatus));
        }

        private (ShipSnapshot, ShipSnapshot) RunRam()
        {
            for (int tick = 0; tick < 25; tick++)
                arena.AdvanceFrame(0.02);
            Assert.That(arena.Run.Movement.StepNumber, Is.EqualTo(25));
            return (arena.Player.Snapshot, arena.Enemy.Snapshot);
        }
    }
}
#endif
