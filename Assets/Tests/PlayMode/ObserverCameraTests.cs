using System.Collections;
using System.Collections.Generic;
using FleetSurvival.CameraTesting;
using FleetSurvival.Presentation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace FleetSurvival.Tests
{
    public sealed class ObserverCameraTests
    {
        private const string ArenaPath = "Assets/Scenes/CameraTestArena.unity";
        private readonly List<GameObject> objects = new();
        private readonly InputTestFixture input = new();
        private float initialTimeScale;

        [SetUp]
        public void SetUp()
        {
            input.Setup();
            initialTimeScale = Time.timeScale;
            Time.timeScale = 1f;
        }

        [UnityTearDown]
        public IEnumerator CleanUp()
        {
            var scene = SceneManager.GetSceneByPath(ArenaPath);
            if (scene.isLoaded)
                yield return SceneManager.UnloadSceneAsync(scene);

            foreach (var obj in objects)
                if (obj)
                    Object.DestroyImmediate(obj);
            objects.Clear();
            input.TearDown();
            Time.timeScale = initialTimeScale;
        }

        [Test]
        public void T01_MovesAlongAllThreeLocalAxesInBothDirections()
        {
            var direction = Quaternion.Euler(21f, 33f, 0f);
            foreach (var axis in new[] { Vector3.right, Vector3.up, Vector3.forward })
            foreach (var sign in new[] { -1f, 1f })
            {
                var rig = CreateObserver();
                rig.transform.rotation = direction;
                rig.Step(1f, new ObserverCommand { Movement = axis * sign });
                var displacement = rig.transform.position;
                Assert.That(displacement.magnitude, Is.GreaterThan(200f));
                Assert.That(Vector3.Angle(displacement, direction * axis * sign), Is.LessThan(0.02f));
                Object.DestroyImmediate(rig.gameObject);
            }
        }

        [Test]
        public void T02_FlightAndBrakingAreFrameRateIndependent()
        {
            var baseline = FlyAndBrake(24);
            Assert.That(baseline, Is.EqualTo(500f).Within(0.02f));
            Assert.That(FlyAndBrake(60), Is.EqualTo(baseline).Within(0.02f));
            Assert.That(FlyAndBrake(144), Is.EqualTo(baseline).Within(0.02f));
        }

        [Test]
        public void T03_DiagonalInputDoesNotIncreaseSpeedOrDistance()
        {
            var straight = CreateObserver();
            straight.Step(1f, new ObserverCommand { Movement = Vector3.forward });
            var diagonal = CreateObserver();
            diagonal.Step(1f, new ObserverCommand { Movement = Vector3.one });

            Assert.That(diagonal.CurrentSpeed, Is.EqualTo(straight.CurrentSpeed).Within(0.001f));
            Assert.That(diagonal.transform.position.magnitude, Is.EqualTo(straight.transform.position.magnitude).Within(0.001f));
        }

        [Test]
        public void T04_MouseDeltaRotatesAndClampsPitchWithoutScalingByDeltaTime()
        {
            var shortFrame = CreateObserver();
            var longFrame = CreateObserver();
            var delta = new ObserverCommand { Look = new Vector2(200f, 100f) };
            shortFrame.Step(0.001f, delta);
            longFrame.Step(0.2f, delta);

            AssertRotation(shortFrame.transform.rotation, Quaternion.Euler(-15f, 30f, 0f));
            AssertRotation(shortFrame.transform.rotation, longFrame.transform.rotation);
            shortFrame.Step(0f, new ObserverCommand { Look = new Vector2(0f, 10000f) });
            AssertRotation(shortFrame.transform.rotation, Quaternion.Euler(-89f, 30f, 0f));
        }

        [Test]
        public void T05_BaseSpeedAndMovementModifiersRespectConfiguredLimits()
        {
            var rig = CreateObserver();
            Assert.That(rig.BaseSpeed, Is.EqualTo(250f));
            rig.Step(3f, new ObserverCommand { Boost = true, Movement = Vector3.forward });
            Assert.That(rig.CurrentSpeed, Is.EqualTo(1250f).Within(0.001f));
            rig.Step(3f, new ObserverCommand { Slow = true, Movement = Vector3.forward });
            Assert.That(rig.CurrentSpeed, Is.EqualTo(25f).Within(0.001f));
            rig.Step(3f, new ObserverCommand { Wheel = 100, Boost = true, Movement = Vector3.forward });
            Assert.That(rig.BaseSpeed, Is.EqualTo(20000f));
            Assert.That(rig.CurrentSpeed, Is.EqualTo(20000f).Within(0.01f));
            rig.Step(3f, new ObserverCommand { Wheel = -100, Slow = true, Movement = Vector3.forward });
            Assert.That(rig.BaseSpeed, Is.EqualTo(1f));
            Assert.That(rig.CurrentSpeed, Is.EqualTo(1f).Within(0.001f));
        }

        [Test]
        public void T06_SelectsNearestRegisteredTargetUnderPointer()
        {
            var rig = CreateObserver();
            CreateTarget("far", new Vector3(0, 0, 60), Vector3.one * 20);
            var near = CreateTarget("near", new Vector3(0, 0, 15), Vector3.one * 2);
            var offset = CreateTarget("offset", new Vector3(8, 11, 20), new Vector3(2, 5, 8));
            var view = rig.GetComponent<Camera>();

            rig.Step(0f, new ObserverCommand { Select = true, Pointer = view.WorldToScreenPoint(near.Center) });
            Assert.That(rig.Selected, Is.SameAs(near));
            Assert.That(rig.IsFollowing, Is.False);
            rig.Step(0f, new ObserverCommand { Select = true, Pointer = view.WorldToScreenPoint(offset.Center) });
            Assert.That(rig.Selected, Is.SameAs(offset));
        }

        [Test]
        public void T07_FollowsTargetTranslationAndOrbitsAroundItsCenter()
        {
            var rig = CreateObserver();
            var target = CreateTarget("translating", new Vector3(0f, 0f, 150f), Vector3.one * 12);
            SelectAndFocus(rig);
            var start = rig.transform.position;
            var delta = new Vector3(43f, -18f, 24f);
            target.transform.position += delta;
            rig.Step(0.033f, default);
            AssertPosition(rig.transform.position, start + delta);

            var distance = rig.Distance;
            rig.Step(0f, new ObserverCommand { Look = new Vector2(600f, 0f) });
            Assert.That(rig.Distance, Is.EqualTo(distance).Within(0.001f));
            Assert.That(rig.transform.forward.x, Is.GreaterThan(0.99f));
            Assert.That(Vector3.Angle(rig.transform.forward, target.Center - rig.transform.position), Is.LessThan(0.02f));
        }

        [Test]
        public void T08_TargetRotationDoesNotRotateTheCamera()
        {
            var rig = CreateObserver();
            var target = CreateTarget("spinning", new Vector3(10f, 12f, 150f), new Vector3(5f, 12f, 20f));
            SelectAndFocus(rig);
            var start = rig.transform.position;
            var rotation = rig.transform.rotation;
            target.transform.rotation = Quaternion.Euler(59f, 142f, 35f);
            rig.Step(0.033f, default);

            AssertPosition(rig.transform.position, start);
            AssertRotation(rig.transform.rotation, rotation);
        }

        [Test]
        public void T09_WheelZoomsBothWaysAndKeepsNearPlaneOutsideTarget()
        {
            var rig = CreateObserver();
            var view = rig.GetComponent<Camera>();
            var target = CreateTarget("zoom", new Vector3(0, 0, 180), Vector3.one * 25);
            SelectAndFocus(rig);
            var initial = rig.Distance;
            rig.Step(0f, new ObserverCommand { Wheel = -2f });
            Assert.That(rig.Distance, Is.GreaterThan(initial));
            rig.Step(0f, new ObserverCommand { Wheel = 2f });
            Assert.That(rig.Distance, Is.EqualTo(initial).Within(0.001f));
            rig.Step(0f, new ObserverCommand { Wheel = 100f });

            Assert.That(rig.Distance, Is.GreaterThan(target.Radius + view.nearClipPlane));
            foreach (var x in new[] { 0f, 1f })
            foreach (var y in new[] { 0f, 1f })
                Assert.That(Vector3.Distance(view.ViewportToWorldPoint(new Vector3(x, y, view.nearClipPlane)),
                    target.Center), Is.GreaterThan(target.Radius));
        }

        [Test]
        public void T10_FocusFitsSmallAndLargeTargetsAtWideAndTallAspectRatios()
        {
            var rig = CreateObserver();
            var view = rig.GetComponent<Camera>();
            var small = CreateTarget("small", new Vector3(-20f, 0f, 70f), Vector3.one * 4f);
            var large = CreateTarget("large", new Vector3(80f, 25f, 400f), new Vector3(160f, 40f, 85f));
            large.transform.rotation = Quaternion.Euler(12f, 45f, 22f);

            view.aspect = 16f / 9f;
            SelectAndFocus(rig);
            AssertFits(view, small);
            var smallDistance = rig.Distance;
            rig.Step(0f, new ObserverCommand { Next = true });
            Assert.That(rig.Distance, Is.GreaterThan(smallDistance * 10f));
            AssertFits(view, large);
            view.aspect = 0.65f;
            rig.Step(0f, new ObserverCommand { Focus = true });
            AssertFits(view, large);
        }

        [Test]
        public void T11_TabCyclesAcrossSidesAndIncludesNewlyEnabledTargets()
        {
            var rig = CreateObserver();
            var blue = CreateTarget("BLUE-01", new Vector3(0, 0, 80), Vector3.one);
            var amber = CreateTarget("AMBER-01", new Vector3(25, 0, 80), Vector3.one);
            var count = CameraTarget.Count;
            SelectAndFocus(rig);
            Assert.That(rig.Selected, Is.SameAs(blue));
            rig.Step(0f, new ObserverCommand { Next = true });
            Assert.That(rig.Selected, Is.SameAs(amber));
            Assert.That(rig.IsFollowing, Is.True);
            rig.Step(0f, new ObserverCommand { Next = true });
            Assert.That(rig.Selected, Is.SameAs(blue));

            amber.gameObject.SetActive(false);
            var added = CreateTarget("AMBER-02", new Vector3(30, 0, 95), Vector3.one);
            Assert.That(CameraTarget.Count, Is.EqualTo(count));
            rig.Step(0f, new ObserverCommand { Next = true });
            Assert.That(rig.Selected, Is.SameAs(added));
            amber.gameObject.SetActive(true);
            Assert.That(CameraTarget.Count, Is.EqualTo(count + 1));
            rig.Step(0f, new ObserverCommand { Next = true });
            Assert.That(rig.Selected, Is.SameAs(amber));
        }

        [Test]
        public void T12_EscapePreservesWorldPoseAndResetsFlightVelocity()
        {
            var rig = CreateObserver();
            CreateTarget("return", new Vector3(15, 13, 120), Vector3.one * 5);
            rig.Step(0.06f, new ObserverCommand { Movement = Vector3.up });
            SelectAndFocus(rig);
            rig.Step(0f, new ObserverCommand { Look = new Vector2(65, -95) });
            var position = rig.transform.position;
            var rotation = rig.transform.rotation;

            rig.Step(0.1f, new ObserverCommand { Exit = true });
            rig.Step(0.1f, default);
            Assert.That(rig.IsFollowing, Is.False);
            Assert.That(rig.Selected, Is.Not.Null);
            AssertPosition(rig.transform.position, position);
            AssertRotation(rig.transform.rotation, rotation);
            Assert.That(rig.CurrentSpeed, Is.Zero);
        }

        [UnityTest]
        public IEnumerator T13_DisablingOrDestroyingTheFollowTargetPreservesPose()
        {
            var rig = CreateObserver();
            var target = CreateTarget("removed", new Vector3(25, 12, 180), Vector3.one * 20);
            var count = CameraTarget.Count;
            SelectAndFocus(rig);
            var position = rig.transform.position;
            var rotation = rig.transform.rotation;

            target.enabled = false;
            yield return null;
            Assert.That(CameraTarget.Count, Is.EqualTo(count - 1));
            AssertLoss(rig, position, rotation);

            target.enabled = true;
            SelectAndFocus(rig);
            position = rig.transform.position;
            rotation = rig.transform.rotation;
            Object.Destroy(target.gameObject);
            yield return null;
            yield return null;
            Assert.That(CameraTarget.Count, Is.EqualTo(count - 1));
            AssertLoss(rig, position, rotation);
            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator T14_RealKeyboardInputMovesCameraWithTimeScaleZero()
        {
            var rig = CreateObserver();
            var keyboard = InputSystem.AddDevice<Keyboard>();
            Time.timeScale = 0f;
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.E, Key.D));
            yield return new WaitForSecondsRealtime(0.1f);
            var position = rig.transform.position;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());

            Assert.That(Time.timeScale, Is.Zero);
            Assert.That(position.x, Is.GreaterThan(0.01f));
            Assert.That(position.y, Is.EqualTo(position.x).Within(0.001f));
            Assert.That(position.z, Is.EqualTo(position.x).Within(0.001f));
        }

        [UnityTest]
        public IEnumerator T15_ArenaMotionContinuesWithoutDiagnosticsOrAnyArenaCamera()
        {
            yield return SceneManager.LoadSceneAsync(ArenaPath, LoadSceneMode.Additive);
            var scene = SceneManager.GetSceneByPath(ArenaPath);
            ArenaObject moving = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.TryGetComponent<Camera>(out _) || root.TryGetComponent<ArenaDiagnostics>(out _))
                    Object.Destroy(root);
                foreach (var target in root.GetComponentsInChildren<ArenaObject>())
                    if (target.name == "AMBER-01")
                        moving = target;
            }
            yield return null;
            Assert.That(moving, Is.Not.Null);
            foreach (var root in scene.GetRootGameObjects())
                Assert.That(root.GetComponentInChildren<Camera>(true), Is.Null);
            var position = moving.transform.position;
            yield return new WaitForSecondsRealtime(0.1f);
            Assert.That(Vector3.Distance(position, moving.transform.position), Is.GreaterThan(0.05f));
        }

        [Test]
        public void T16_CanRepeatedlySelectFocusCycleAndExit()
        {
            var rig = CreateObserver();
            CreateTarget("blue", new Vector3(-20, 0, 60), Vector3.one * 5);
            CreateTarget("amber", new Vector3(20, 0, 60), Vector3.one * 6);

            for (var trial = 0; trial < 40; trial++)
            {
                SelectAndFocus(rig);
                Assert.That(rig.IsFollowing, Is.True);
                var first = rig.Selected;
                rig.Step(0.01f, new ObserverCommand { Next = true, Look = new Vector2(10f, 5f), Wheel = 1 });
                Assert.That(rig.Selected, Is.Not.SameAs(first));
                rig.Step(0.01f, new ObserverCommand { Exit = true });
                Assert.That(rig.IsFollowing, Is.False);
            }
            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator ArenaWiresMouseSelectionFollowPauseAndDeleteWithOneActiveCamera()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var mouse = InputSystem.AddDevice<Mouse>();
            var count = CameraTarget.Count;
            LogAssert.Expect(LogType.Log, $"CameraTestArena ready. {count + 8} targets, 1 active cameras.");
            yield return SceneManager.LoadSceneAsync(ArenaPath, LoadSceneMode.Additive);
            var scene = SceneManager.GetSceneByPath(ArenaPath);
            ObserverCamera rig = null;
            CameraTarget blue = null;
            ArenaObject moving = null;
            var activeCameras = 0;
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var camera in root.GetComponentsInChildren<Camera>())
                    if (camera.isActiveAndEnabled)
                        activeCameras++;
                if (root.TryGetComponent<ObserverCamera>(out var observer))
                    rig = observer;
                foreach (var target in root.GetComponentsInChildren<CameraTarget>())
                {
                    if (target.Identifier == "BLUE-01")
                        blue = target;
                    if (target.Identifier == "AMBER-01")
                        moving = target.GetComponent<ArenaObject>();
                }
            }

            Assert.That(activeCameras, Is.EqualTo(1));
            Assert.That(CameraTarget.Count, Is.EqualTo(count + 8));
            Assert.That(rig, Is.Not.Null);
            Assert.That(blue, Is.Not.Null);
            Assert.That(moving, Is.Not.Null);

            var position = (Vector2)rig.GetComponent<Camera>().WorldToScreenPoint(blue.Center);
            InputSystem.QueueStateEvent(mouse, new MouseState { position = position }.WithButton(MouseButton.Left));
            yield return null;
            yield return null;
            Assert.That(rig.Selected, Is.SameAs(blue));
            InputSystem.QueueStateEvent(mouse, new MouseState { position = position });
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F, Key.Space));
            yield return null;
            yield return null;
            Assert.That(rig.IsFollowing, Is.True);
            Assert.That(Time.timeScale, Is.Zero);
            var pausedPosition = moving.transform.position;
            var cameraRotation = rig.transform.rotation;
            var distance = rig.Distance;
            InputSystem.QueueStateEvent(mouse, new MouseState
            {
                position = position + new Vector2(30f, 10f),
                delta = new Vector2(30f, 10f),
                scroll = new Vector2(0f, 1f)
            }.WithButton(MouseButton.Right));
            yield return null;
            yield return null;
            Assert.That(Quaternion.Angle(cameraRotation, rig.transform.rotation), Is.GreaterThan(1f));
            Assert.That(rig.Distance, Is.LessThan(distance));
            AssertPosition(moving.transform.position, pausedPosition);

            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Delete));
            yield return null;
            yield return null;
            yield return null;
            Assert.That(blue == null, Is.True);
            Assert.That(CameraTarget.Count, Is.EqualTo(count + 7));
            Assert.That(rig.IsFollowing, Is.False);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Space));
            yield return null;
            yield return null;
            Assert.That(Time.timeScale, Is.EqualTo(1f));
            LogAssert.NoUnexpectedReceived();
        }

        private ObserverCamera CreateObserver()
        {
            var obj = new GameObject("test observer");
            objects.Add(obj);
            var view = obj.AddComponent<Camera>();
            view.aspect = 16f / 9f;
            return obj.AddComponent<ObserverCamera>();
        }

        private CameraTarget CreateTarget(string name, Vector3 position, Vector3 scale)
        {
            var obj = new GameObject(name);
            objects.Add(obj);
            obj.transform.position = position;
            obj.transform.localScale = scale;
            return obj.AddComponent<CameraTarget>();
        }

        private float FlyAndBrake(int fps)
        {
            var rig = CreateObserver();
            var dt = 1f / fps;
            for (var frame = 0; frame < 2 * fps; frame++)
                rig.Step(dt, new ObserverCommand { Movement = Vector3.forward });
            for (var frame = 0; frame < 2 * fps; frame++)
                rig.Step(dt, default);
            return rig.transform.position.z;
        }

        private static void SelectAndFocus(ObserverCamera rig)
        {
            rig.Step(0f, new ObserverCommand { Next = true, Focus = true });
            Assert.That(rig.IsFollowing, Is.True);
        }

        private static void AssertFits(Camera view, CameraTarget target)
        {
            foreach (var x in new[] { -0.5f, 0.5f })
            foreach (var y in new[] { -0.5f, 0.5f })
            foreach (var z in new[] { -0.5f, 0.5f })
            {
                var point = target.transform.TransformPoint(new Vector3(x, y, z));
                var viewport = view.WorldToViewportPoint(point);
                Assert.That(viewport.x, Is.InRange(0.02f, 0.98f));
                Assert.That(viewport.y, Is.InRange(0.02f, 0.98f));
                Assert.That(viewport.z, Is.GreaterThan(view.nearClipPlane));
            }
        }

        private static void AssertLoss(ObserverCamera rig, Vector3 position, Quaternion rotation)
        {
            Assert.That(rig.IsFollowing, Is.False);
            Assert.That(rig.Selected, Is.Null);
            AssertPosition(rig.transform.position, position);
            AssertRotation(rig.transform.rotation, rotation);
        }

        private static void AssertPosition(Vector3 actual, Vector3 expected) =>
            Assert.That(Vector3.Distance(actual, expected), Is.LessThan(0.001f));

        private static void AssertRotation(Quaternion actual, Quaternion expected) =>
            Assert.That(Quaternion.Angle(actual, expected), Is.LessThan(0.05f));
    }
}
