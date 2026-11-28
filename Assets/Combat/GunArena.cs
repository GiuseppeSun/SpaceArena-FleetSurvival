using FleetSurvival.Presentation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FleetSurvival.Combat
{
    [DisallowMultipleComponent]
    public sealed class GunArena : MonoBehaviour
    {
        [SerializeField] private Material unlitMaterial;
        private GunRun run;
        private GunTrails trails;
        private CombatShipView[] views;
        private GameObject barrier;
        private int deaths;
        private bool showPanel = true;

        private void Awake()
        {
            var eye = new GameObject("Observer camera");
            eye.transform.SetParent(transform, false);
            eye.transform.position = new Vector3(-118, 65, 14);
            eye.transform.LookAt(new Vector3(0, 0, 69));
            var camera = eye.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.023f, 0.037f, 0.064f);
            camera.farClipPlane = 100000f;
            eye.AddComponent<ObserverCamera>();
            ResetLane(GunLane.Targets);
        }

        private void Start() => Debug.Log("FS-P0-05 GunTestArena ready, 50 Hz, manual gun.");

        private void ResetLane(GunLane lane)
        {
            bool visible = trails?.Visible ?? true;
            ClearLane();
            run = new GunRun(lane);
            run.Combat.Damaged += OnDamage;
            deaths = 0;
            var blue = new Color(0.24f, 0.66f, 1f);
            var orange = new Color(1f, 0.58f, 0.23f);
            views = new[] { new CombatShipView(transform, unlitMaterial, run.Shooter, blue),
                new CombatShipView(transform, unlitMaterial, run.Near, orange),
                new CombatShipView(transform, unlitMaterial, run.Far, orange) };
            foreach (var view in views)
                view.Render();
            trails = new GunTrails(transform, unlitMaterial, run);
            trails.SetVisible(visible);
            if (lane == GunLane.Barrier)
            {
                barrier = GameObject.CreatePrimitive(PrimitiveType.Cube);
                barrier.name = "Barrier visual";
                barrier.GetComponent<Collider>().enabled = false;
                barrier.transform.SetParent(transform, false);
                barrier.transform.position = GunRun.BarrierCenter;
                barrier.transform.localScale = GunRun.BarrierSize;
                barrier.GetComponent<MeshRenderer>().sharedMaterial = unlitMaterial;
            }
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
                    trails.SetVisible(!trails.Visible);
            }
            run.SetTrigger(keys?.gKey.isPressed == true, keys?.gKey.wasPressedThisFrame == true);
            run.Combat.AdvanceFrame(Time.deltaTime);
            foreach (var view in views)
                view.Render();
            trails.Render();
        }

        private void OnDamage(CombatDamage damage)
        {
            if (damage.Destroyed)
                deaths++;
            foreach (var view in views)
                if (view.Motor.Snapshot.Id == damage.After.Id)
                    view.Flash(damage.HullLost > 0);
        }

        private void OnGUI()
        {
            if (!showPanel || run == null)
                return;
            GUILayout.BeginArea(new Rect(12, 12, 348, 225), GUI.skin.box);
            var movement = run.Combat.Movement;
            GUILayout.Label($"Gun test   |   {run.Lane}   |   {(movement.Paused ? "Paused" : "Running")}   {movement.TimeSeconds:F1} s");
            GUILayout.Label($"Weapon energy   {run.Shooter.Snapshot.Resources.WeaponEnergyJoules:F1} / 50 J");
            GUILayout.Label($"Shots {run.Flights.Created}   Hits {run.Hits}   Blocked {run.Blocks}   Expired {run.Expired}");
            GUILayout.Label($"Destroyed {deaths}       Tracers {(trails.Visible ? "on" : "off")}");
            for (int i = 1; i < views.Length; i++)
            {
                var res = views[i].Motor.Snapshot.Resources;
                GUILayout.Label($"Target {i}    Shield {res.Shield:F0}    Hull {res.Hull:F0}    {res.LifeStatus}");
            }
            GUILayout.Label("G fire / hold    T tracers    Space pause    R restart");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Targets")) ResetLane(GunLane.Targets);
            if (GUILayout.Button("Barrier")) ResetLane(GunLane.Barrier);
            if (GUILayout.Button("Miss")) ResetLane(GunLane.Miss);
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private void ClearLane()
        {
            if (run == null)
                return;
            run.Combat.Damaged -= OnDamage;
            trails.Dispose();
            foreach (var view in views)
                view.Dispose();
            if (barrier)
            {
                barrier.SetActive(false);
                Destroy(barrier);
            }
            run.Dispose();
        }

        private void OnDestroy() => ClearLane();
    }
}
