using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using FleetSurvival.Presentation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FleetSurvival.Combat
{
    [DisallowMultipleComponent]
    public sealed class MixedArena : MonoBehaviour
    {
        [SerializeField] private Material unlitMaterial;
        private MixedRun run;
        private GunTrails trails;
        private CombatShipView[] views;
        private GameObject baseView;
        private Material baseMaterial;
        private bool showPanel = true;
        private bool showTrails = true;

        private void Awake()
        {
            var eye = new GameObject("Observer camera");
            eye.transform.SetParent(transform, false);
            eye.transform.position = new Vector3(133, 123, 20);
            eye.transform.LookAt(new Vector3(0, 0, 56));
            var camera = eye.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.023f, 0.037f, 0.064f);
            camera.farClipPlane = 100000f;
            eye.AddComponent<ObserverCamera>();
            ResetLane(MixedLane.Battle);
        }

        private void Start() => Debug.Log("MixedFleetArena ready, 50 Hz, 128 m grid, 5 ships.");

        private void ResetLane(MixedLane lane)
        {
            ClearLane();
            run = new MixedRun(lane);
            run.Combat.Damaged += OnDamage;
            views = new CombatShipView[run.Participants.Count];
            for (int i = 0; i < views.Length; i++)
            {
                var participant = run.Participants[i];
                var tint = participant.Motor.Snapshot.Side == ShipSide.Player
                    ? new Color(0.24f, 0.66f, 1f) : new Color(1f, 0.58f, 0.23f);
                views[i] = new CombatShipView(transform, unlitMaterial, participant.Motor, tint,
                    bluntHull: participant.Class == ShipContactClass.Large);
                views[i].Render();
            }

            trails = new GunTrails(transform, unlitMaterial, run.Flights);
            trails.SetVisible(showTrails);
            run.FlightAdvanced += trails.Capture;

            baseView = GameObject.CreatePrimitive(PrimitiveType.Cube);
            baseView.name = "Diagnostic allied base";
            baseView.GetComponent<Collider>().enabled = false;
            baseView.transform.SetParent(transform, false);
            baseView.transform.position = run.BaseCenter;
            baseView.transform.localScale = MixedRun.BaseSize;
            baseMaterial = new Material(unlitMaterial);
            baseMaterial.SetColor("_BaseColor", new Color(0.34f, 0.60f, 0.58f));
            baseView.GetComponent<MeshRenderer>().sharedMaterial = baseMaterial;
        }

        private void Update()
        {
            var keys = Keyboard.current;
            if (keys != null)
            {
                if (keys.rKey.wasPressedThisFrame)
                    ResetLane(run.Lane);
                if (keys.f3Key.wasPressedThisFrame)
                    showPanel = !showPanel;
                if (keys.spaceKey.wasPressedThisFrame)
                    run.Combat.Movement.Paused = !run.Combat.Movement.Paused;
                if (keys.tKey.wasPressedThisFrame)
                {
                    showTrails = !showTrails;
                    trails.SetVisible(showTrails);
                }
                if (keys.gKey.wasPressedThisFrame)
                    run.RequestShot(run.Lead.Id);
            }
            run.LeadTriggerHeld = keys?.gKey.isPressed == true;
            run.Combat.AdvanceFrame(Time.deltaTime);
            foreach (var view in views)
                view.Render();
            trails.Render();
        }

        private void OnDamage(CombatDamage damage)
        {
            foreach (var view in views)
                if (view.Motor.Snapshot.Id == damage.After.Id)
                    view.Flash(damage.HullLost > 0);
        }

        private void OnGUI()
        {
            if (!showPanel || run == null)
                return;

            GUILayout.BeginArea(new Rect(12, 12, 407, 378), GUI.skin.box);
            var movement = run.Combat.Movement;
            GUILayout.Label($"Mixed fleet   |   {LaneName(run.Lane)}   |   {(movement.Paused ? "Paused" : "Running")}   {movement.TimeSeconds:F1} s");
            GUILayout.BeginHorizontal();
            var next = run.Lane;
            if (GUILayout.Button("Battle")) next = MixedLane.Battle;
            if (GUILayout.Button("Small ally")) next = MixedLane.SmallAlly;
            if (GUILayout.Button("Large ally")) next = MixedLane.LargeAlly;
            if (GUILayout.Button("Allied base")) next = MixedLane.AlliedBase;
            GUILayout.EndHorizontal();

            GUILayout.Label($"Shots {run.Flights.Created}    In flight {run.Flights.Count}    Hits {run.Hits}    Blocked {run.Blocks}    Lost {run.Destroyed}");
            GUILayout.Label(run.LastContact is FlightEnd end
                ? $"Last: {end.Shot.Origin} #{end.Shot.Source.Value} → #{end.Target.Value} ({end.Reason})"
                : "Last: no contact");
            foreach (var view in views)
            {
                var ship = view.Motor.Snapshot;
                var res = ship.Resources;
                string side = ship.Side == ShipSide.Player ? "Blue" : "Orange";
                GUILayout.Label($"{side} #{ship.Id.Value} {ship.Configuration.Hull.DisplayName}   " +
                    $"Shield {res.Shield:F1}   Hull {res.Hull:F1}   Energy {res.WeaponEnergyJoules:F1}" +
                    (res.LifeStatus == ShipLifeStatus.Destroyed ? "   Lost" : ""));
            }
            GUILayout.Label($"Teal block: allied base #{run.BaseId.Value}");

            var control = run.Lead.Control;
            GUILayout.BeginHorizontal();
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && run.Lead.Alive;
            if (GUILayout.Button($"Blue #{run.Lead.Id.Value}: {control}"))
                run.SetControl(run.Lead.Id, control == ShotOrigin.Automatic ? ShotOrigin.Manual : ShotOrigin.Automatic);
            GUI.enabled &= !movement.Paused;
            if (GUILayout.Button("Request shot"))
                run.RequestShot(run.Lead.Id);
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();
            GUILayout.Label("G hold    T tracers    Space pause    R reset    F3 panel");
            GUILayout.Label("Tab select    F follow    RMB look    WASD fly");
            GUILayout.EndArea();
            if (next != run.Lane)
                ResetLane(next);
        }

        private static string LaneName(MixedLane lane) => lane switch
        {
            MixedLane.SmallAlly => "Small ally",
            MixedLane.LargeAlly => "Large ally",
            MixedLane.AlliedBase => "Allied base",
            _ => "Battle"
        };

        private void ClearLane()
        {
            if (run == null)
                return;
            run.Combat.Damaged -= OnDamage;
            run.FlightAdvanced -= trails.Capture;
            trails.Dispose();
            foreach (var view in views)
                view.Dispose();
            baseView.SetActive(false);
            Destroy(baseView);
            Destroy(baseMaterial);
            run.Dispose();
        }

        private void OnDestroy() => ClearLane();
    }
}
