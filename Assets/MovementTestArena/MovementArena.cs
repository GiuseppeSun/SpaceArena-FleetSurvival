using FleetSurvival.Core;
using FleetSurvival.Movement;
using FleetSurvival.Presentation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FleetSurvival.MovementTestArena
{
    [DisallowMultipleComponent]
    public sealed class MovementArena : MonoBehaviour
    {
        internal static readonly Vector3 ObstacleCenter = new(56f, 0f, 140f);
        internal static readonly Vector3 ObstacleSize = new(18f, 22f, 12f);
        internal const float BoundaryHalfExtent = 20000f;

        [SerializeField] private Material unlitMaterial;
        private MovementSimulation simulation;
        private ShipMotor ship;
        private MovementArenaView view;
        private int contacts;
        private bool showPanel = true;

        internal MovementSimulation Simulation => simulation;
        internal ShipSnapshot Snapshot => ship.Snapshot;
        internal ObserverCamera Observer { get; private set; }
        internal GameObject Visuals => view.Root;

        private void Awake()
        {
            simulation = new MovementSimulation();
            simulation.AddObstacle(ObstacleCenter, ObstacleSize);
            simulation.ContactStarted += CountContact;
            Spawn();
            view = new MovementArenaView(transform, unlitMaterial, Snapshot.Stats.Motion);
            view.Read(Snapshot);

            var cameraObject = new GameObject("Observer camera");
            cameraObject.transform.SetParent(transform, false);
            cameraObject.transform.position = new Vector3(-20f, 10f, -26f);
            cameraObject.transform.LookAt(Vector3.forward * 2f);
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.019f, 0.029f, 0.048f);
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 100000f;
            Observer = cameraObject.AddComponent<ObserverCamera>();
        }

        private void Start() => Debug.Log("MovementTestArena ready: Diagnostic Light Hull, 50 Hz local physics.");

        private void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null)
            {
                if (keyboard.f3Key.wasPressedThisFrame)
                    showPanel = !showPanel;
                if (keyboard.rKey.wasPressedThisFrame)
                {
                    simulation.BeginNewRun();
                    contacts = 0;
                    Spawn();
                    view.Read(Snapshot);
                    return;
                }
                if (keyboard.spaceKey.wasPressedThisFrame)
                    simulation.Paused = !simulation.Paused;
            }

            AdvanceFrame(Time.deltaTime, ReadCommand(keyboard));
        }

        internal void AdvanceFrame(double seconds, MovementCommand command)
        {
            ship.Command = command;
            simulation.AdvanceFrame(seconds);
            if (Visuals.activeInHierarchy)
                view.Read(Snapshot);
        }

        private void Spawn() => ship = simulation.AddShip(DiagnosticShipProfile.Create(),
            new ShipKinematics(Vector3.zero, Quaternion.identity, Vector3.zero, Vector3.zero));

        private void CountContact((int, int) pair) => contacts++;

        private void OnDestroy()
        {
            if (simulation != null)
            {
                simulation.ContactStarted -= CountContact;
                simulation.Dispose();
            }
            view?.Dispose();
        }

        internal static MovementCommand ReadCommand(Keyboard keyboard)
        {
            if (keyboard == null)
                return default;

            var translation = new Vector3(Axis(keyboard.jKey.isPressed, keyboard.lKey.isPressed),
                Axis(keyboard.uKey.isPressed, keyboard.oKey.isPressed), Axis(keyboard.kKey.isPressed, keyboard.iKey.isPressed));
            var rotation = new Vector3(Axis(keyboard.upArrowKey.isPressed, keyboard.downArrowKey.isPressed),
                Axis(keyboard.leftArrowKey.isPressed, keyboard.rightArrowKey.isPressed),
                Axis(keyboard.cKey.isPressed, keyboard.zKey.isPressed));
            return new MovementCommand(translation, rotation, keyboard.bKey.isPressed);
        }

        private static float Axis(bool negative, bool positive) => (positive ? 1f : 0f) - (negative ? 1f : 0f);

        private void OnGUI()
        {
            if (!showPanel || view == null || !Visuals.activeInHierarchy)
                return;

            var snapshot = Snapshot;
            var position = snapshot.Kinematics.Position;
            var outside = Mathf.Max(Mathf.Abs(position.x), Mathf.Abs(position.y), Mathf.Abs(position.z)) > BoundaryHalfExtent;
            var status = simulation.Paused ? "PAUSED" : "RUNNING";
            GUILayout.BeginArea(new Rect(16f, 16f, 310f, 244f), GUI.skin.box);
            GUILayout.Label($"Movement test arena  |  Run {simulation.RunNumber}  |  {status}");
            GUILayout.Label($"Speed         {snapshot.Kinematics.LinearVelocity.magnitude,8:F2} m/s");
            GUILayout.Label($"Acceleration  {ship.Acceleration.magnitude,8:F2} m/s²");
            GUILayout.Label($"Position      {position.x:F1} / {position.y:F1} / {position.z:F1} m");
            GUILayout.Label($"Time          {simulation.TimeSeconds:F2} s  ·  step {simulation.StepNumber}");
            GUILayout.Label($"Contacts      {contacts}  ·  {(outside ? "outside" : "inside")} ±20 km");
            GUILayout.Label("Cyan: world velocity  ·  Gold: hull forward");
            GUILayout.Label("Course ticks: 250 m  ·  Bright ticks: 1 km");
            GUILayout.Label($"Camera        {(Observer.IsFollowing ? "orbit" : "free")}  ·  {Observer.Selected?.Identifier ?? "no target"}");
            GUILayout.EndArea();

            GUILayout.BeginArea(new Rect(16f, Screen.height - 86f, Mathf.Min(695f, Screen.width - 32f), 70f), GUI.skin.box);
            GUILayout.Label("I/K forward/reverse  ·  J/L lateral  ·  U/O down/up  ·  Arrows pitch/yaw  ·  Z/C roll  ·  B brake");
            GUILayout.Label("Space pause  ·  R restart  ·  Tab/F follow  ·  RMB orbit  ·  Esc free  ·  F3 panel");
            GUILayout.EndArea();
        }
    }
}
