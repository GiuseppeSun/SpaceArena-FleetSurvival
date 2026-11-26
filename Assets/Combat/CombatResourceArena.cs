using System;
using System.Collections.Generic;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using FleetSurvival.MovementTestArena;
using FleetSurvival.Presentation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FleetSurvival.Combat
{
    [DisallowMultipleComponent]
    public sealed class CombatResourceArena : MonoBehaviour
    {
        [SerializeField] private Material unlitMaterial;
        private readonly Queue<string> journal = new();
        private readonly List<CombatShipView> views = new();
        private CombatRun run;
        private ObserverCamera observer;
        private Transform presentation;
        private string scenario;
        private bool showPanel = true;

        internal CombatRun Run => run;
        internal ShipMotor Player { get; private set; }
        internal ShipMotor Enemy { get; private set; }
        internal GameObject Visuals => presentation.gameObject;
        internal ObserverCamera Observer => observer;
        internal int JournalCount => journal.Count;

        private void Awake()
        {
            run = new CombatRun();
            run.Damaged += ShowDamage;
            run.Destroyed += ShowDestruction;
            run.EnergySpendResolved += ShowSpend;

            presentation = new GameObject("Combat presentation").transform;
            presentation.SetParent(transform, false);
            var cameraObject = new GameObject("Observer camera");
            cameraObject.transform.SetParent(transform, false);
            cameraObject.transform.position = new Vector3(-24f, 13f, -41f);
            cameraObject.transform.LookAt(Vector3.zero);
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.023f, 0.037f, 0.064f);
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 100000f;
            observer = cameraObject.AddComponent<ObserverCamera>();
            Spawn("Resources", 0f, false);
        }

        private void Start() => Debug.Log("CombatResourceTestArena ready: two diagnostic ships, 50 Hz.");

        private void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null)
            {
                if (keyboard.f3Key.wasPressedThisFrame)
                    showPanel = !showPanel;
                if (keyboard.rKey.wasPressedThisFrame)
                {
                    Restart("Resources");
                    return;
                }
                if (keyboard.spaceKey.wasPressedThisFrame)
                    run.Movement.Paused = !run.Movement.Paused;
            }

            var controlled = SelectedView();
            Player.Command = controlled?.Motor == Player ? MovementArena.ReadCommand(keyboard) : default;
            Enemy.Command = controlled?.Motor == Enemy ? MovementArena.ReadCommand(keyboard) : default;
            AdvanceFrame(Time.deltaTime);
        }

        internal void AdvanceFrame(double seconds)
        {
            run.AdvanceFrame(seconds);
            if (presentation.gameObject.activeInHierarchy)
                foreach (var view in views)
                    view.Render();
        }

        internal void Restart(string name, float speed = 0f, bool shieldless = false)
        {
            run.BeginNewRun();
            journal.Clear();
            foreach (var view in views)
                view.Dispose();
            views.Clear();
            Spawn(name, speed, shieldless);
        }

        private void Spawn(string name, float speed, bool shieldless)
        {
            scenario = name;
            bool ram = speed > 0f;
            Vector3 first = ram ? Vector3.back * 17f : Vector3.left * 13f;
            Vector3 second = -first;
            var normal = DiagnosticShipProfile.Create();
            Player = run.AddShip(normal, new ShipKinematics(first, Quaternion.identity,
                Vector3.forward * speed, Vector3.zero), ShipSide.Player);
            Enemy = run.AddShip(shieldless ? DiagnosticShipProfile.CreateWithoutShield() : normal,
                new ShipKinematics(second, Quaternion.Euler(0f, 180f, 0f), Vector3.back * speed, Vector3.zero),
                ShipSide.Enemy);
            views.Add(new CombatShipView(presentation, unlitMaterial, Player, new Color(0.24f, 0.66f, 1f)));
            views.Add(new CombatShipView(presentation, unlitMaterial, Enemy, new Color(1f, 0.58f, 0.23f)));
            foreach (var view in views)
                view.Render();
        }

        private CombatShipView SelectedView()
        {
            var selected = observer.Selected;
            if (selected)
                foreach (var view in views)
                    if (view.Target == selected)
                        return view;
            return null;
        }

        private void ShowDamage(CombatDamage fact)
        {
            foreach (var view in views)
            {
                if (view.Motor.Snapshot.Id != fact.After.Id)
                    continue;

                if (fact.Destroyed)
                    view.Target.enabled = false;
                else
                    view.Flash(fact.HullLost > 0f);
            }

            string source = fact.Source is InstanceId id ? $" <- #{id.Value}" : "";
            string ram = fact.Cause == DamageCause.Ram ? $" ({fact.Ram.NormalClosingSpeed:F1} m/s)" : "";
            Record($"{fact.Step:D5}  #{fact.After.Id.Value}{source}  {fact.Cause}{ram}  Shield -{fact.ShieldLost:F1}  Hull -{fact.HullLost:F1}");
        }

        private void ShowDestruction(CombatDamage fact) =>
            Record($"{fact.Step:D5}  #{fact.After.Id.Value} {fact.After.Side} destroyed");

        private void ShowSpend(InstanceId id, float cost, bool accepted) =>
            Record($"{run.Movement.StepNumber:D5}  #{id.Value}  {cost:F0} J  {(accepted ? "spent" : "refused")}");

        private void Record(string line)
        {
            if (journal.Count == 6)
                journal.Dequeue();
            journal.Enqueue(line);
        }

        private void OnDestroy()
        {
            if (run == null)
                return;
            run.Damaged -= ShowDamage;
            run.Destroyed -= ShowDestruction;
            run.EnergySpendResolved -= ShowSpend;
            run.Dispose();
            foreach (var view in views)
                view.Dispose();
        }

        private void OnGUI()
        {
            if (!showPanel || run == null || !presentation.gameObject.activeInHierarchy)
                return;

            var selected = SelectedView();
            GUILayout.BeginArea(new Rect(16f, 16f, 338f, 390f), GUI.skin.box);
            string status = run.Movement.Paused ? "PAUSED" : "RUNNING";
            GUILayout.Label($"Combat resource test  |  Run {run.Movement.RunNumber}  |  {status}");
            GUILayout.Label($"{scenario}   ·   Tick {run.Movement.StepNumber}   ·   {run.Movement.TimeSeconds:F2} s");
            foreach (var view in views)
                DrawResources(view, view == selected);

            GUILayout.Space(8f);
            GUILayout.Label(selected == null ? "Target: select a living ship (Tab or LMB)" :
                $"Target: {selected.Target.Identifier}");
            GUILayout.BeginHorizontal();
            using (new ButtonScope(selected != null))
            {
                if (GUILayout.Button("Weak hit"))
                    Hit(selected, 10f, 5f);
                if (GUILayout.Button("Strong hit"))
                    Hit(selected, 40f, 20f);
                if (GUILayout.Button("Lethal hit"))
                    Hit(selected, 1000f, 1000f);
            }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            using (new ButtonScope(selected != null))
                if (GUILayout.Button("Spend 30 J"))
                    run.QueueEnergySpend(selected.Motor.Snapshot.Id, 30f);
            if (GUILayout.Button("Shieldless enemy"))
                Restart("Shieldless enemy", shieldless: true);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Head-on ram"))
                Restart("Head-on ram", 100f);
            if (GUILayout.Button("Lethal ram"))
                Restart("Lethal ram", 145f);
            GUILayout.EndHorizontal();
            GUILayout.EndArea();

            GUILayout.BeginArea(new Rect(16f, Screen.height - 202f, Mathf.Min(630f, Screen.width - 32f), 186f), GUI.skin.box);
            GUILayout.Label("Tick log · shield hit cyan · hull hit red");
            foreach (string line in journal)
                GUILayout.Label(line);
            GUILayout.FlexibleSpace();
            GUILayout.Label("Space pause · R restart · Tab/F follow · RMB orbit · F3 panel");
            GUILayout.EndArea();
        }

        private void Hit(CombatShipView view, float shield, float hull) =>
            run.QueueDiagnosticHit(view.Motor.Snapshot.Id, shield, hull);

        private void DrawResources(CombatShipView view, bool selected)
        {
            var snapshot = view.Motor.Snapshot;
            var resources = snapshot.Resources;
            var stats = snapshot.Stats;
            GUILayout.Space(6f);
            Color previous = GUI.color;
            GUI.color = view.SideColor;
            GUILayout.Label($"{(selected ? "▶ " : "")}{snapshot.Side} #{snapshot.Id.Value}" +
                (resources.LifeStatus == ShipLifeStatus.Destroyed ? "  —  DESTROYED" : ""));
            GUI.color = previous;

            string shield = $"Shield  {resources.Shield:F1} / {stats.MaxShield:F0}";
            double delay = run.ShieldDelayRemaining(snapshot.Id);
            if (delay > 0d)
                shield += $"  ·  recharge in {delay:F2} s";
            GUILayout.Label(shield);
            GUILayout.Label($"Hull     {resources.Hull:F1} / {stats.MaxHull:F0}");
            GUILayout.Label($"Energy  {resources.WeaponEnergyJoules:F1} / {stats.MaxWeaponEnergyJoules:F0} J");
        }

        private readonly struct ButtonScope : IDisposable
        {
            private readonly bool previous;
            public ButtonScope(bool enabled)
            {
                previous = GUI.enabled;
                GUI.enabled = previous && enabled;
            }

            public void Dispose() => GUI.enabled = previous;
        }
    }
}
