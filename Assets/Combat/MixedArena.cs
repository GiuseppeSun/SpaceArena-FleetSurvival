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
        [SerializeField] private bool autonomousBattle;
        private MixedRun run;
        private GunTrails trails;
        private CombatShipView[] views;
        private GameObject baseView;
        private Material baseMaterial;
        private Camera observerView;
        private ObserverCamera observer;
        private MixedPilotCamera pilotCamera;
        private MixedPilotInput pilotInput;
        private bool focused;
        private bool showPanel = true;
        private bool showTrails = true;

        internal MixedRun Run => run;
        internal ObserverCamera Observer => observer;
        internal MixedView ViewMode { get; private set; }

        private void Awake()
        {
            observerView = CreateCamera("Observer camera");
            observerView.transform.position = autonomousBattle
                ? new Vector3(540, 440, -570) : new Vector3(133, 123, 20);
            observerView.transform.LookAt(autonomousBattle ? Vector3.zero : new Vector3(0, 0, 56));
            observer = observerView.gameObject.AddComponent<ObserverCamera>();
            pilotCamera = new MixedPilotCamera(CreateCamera("Pilot camera"));
            pilotCamera.View.enabled = false;
            pilotInput = new MixedPilotInput();
            focused = Application.isFocused || Application.isBatchMode;
            ResetLane(autonomousBattle ? MixedLane.Autonomous : MixedLane.Battle);
        }

        private Camera CreateCamera(string label)
        {
            var eye = new GameObject(label);
            eye.transform.SetParent(transform, false);
            var view = eye.AddComponent<Camera>();
            view.clearFlags = CameraClearFlags.SolidColor;
            view.backgroundColor = new Color(0.023f, 0.037f, 0.064f);
            view.farClipPlane = 100000f;
            return view;
        }

        private void Start() => Debug.Log($"{gameObject.scene.name} ready, 50 Hz, 128 m grid, " +
            $"{run.Participants.Count} ships.");

        internal void ResetLane(MixedLane lane)
        {
            SetView(MixedView.Observer);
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
            baseView.name = $"Allied base #{run.BaseId.Value}";
            baseView.GetComponent<Collider>().enabled = false;
            baseView.transform.SetParent(transform, false);
            baseView.transform.position = run.BaseCenter;
            baseView.transform.localScale = MixedRun.BaseSize;
            baseMaterial = new Material(unlitMaterial);
            baseMaterial.SetColor("_BaseColor", new Color(0.34f, 0.60f, 0.58f));
            baseView.GetComponent<MeshRenderer>().sharedMaterial = baseMaterial;
            baseView.AddComponent<CameraTarget>();
        }

        private void Update() => Advance(Time.deltaTime);

        internal void Advance(double seconds)
        {
            if (focused)
                ReadControls();
            run.Combat.AdvanceFrame(seconds);
            if (ViewMode != MixedView.Observer && run.Piloted == null)
                SetView(MixedView.Observer);

            var firstPersonShip = ViewMode == MixedView.FirstPerson ? run.Piloted?.Motor : null;
            foreach (var view in views)
                view.Render(view.Motor == firstPersonShip);
            trails.Render();
        }

        private void LateUpdate()
        {
            if (ViewMode != MixedView.Observer && run.Piloted != null)
                pilotCamera.Render(ViewMode, run.Piloted, Time.unscaledDeltaTime);
        }

        private void ReadControls()
        {
            var keys = Keyboard.current;
            var previousMode = ViewMode;
            bool wasCaptured = pilotInput.Enabled;
            if (keys?.rKey.wasPressedThisFrame == true && previousMode == MixedView.Observer)
            {
                ResetLane(run.Lane);
                return;
            }
            if (keys?.f3Key.wasPressedThisFrame == true)
                showPanel = !showPanel;
            if (keys?.tKey.wasPressedThisFrame == true)
            {
                showTrails = !showTrails;
                trails.SetVisible(showTrails);
            }
            if (keys?.spaceKey.wasPressedThisFrame == true)
            {
                run.Combat.Movement.Paused = !run.Combat.Movement.Paused;
                SetCapture(CanCapture);
            }

            if (pilotInput.Enabled && !Application.isBatchMode && Cursor.lockState != CursorLockMode.Locked)
                SetCapture(false);
            else if (!pilotInput.Enabled && CanCapture && Mouse.current?.leftButton.wasPressedThisFrame == true)
                SetCapture(true);

            if (wasCaptured && pilotInput.Enabled)
            {
                var (held, pressed, look) = pilotInput.Read();
                run.SamplePilot(held, pressed, look, Screen.height);
            }

            if (keys?.jKey.wasPressedThisFrame == true)
                ToggleSelectedPilot();
            else if (keys?.pageUpKey.wasPressedThisFrame == true)
                CyclePilot(1);
            else if (keys?.pageDownKey.wasPressedThisFrame == true)
                CyclePilot(-1);
            else if (keys?.f4Key.wasPressedThisFrame == true && run.Piloted != null)
                SetView(ViewMode switch
                {
                    MixedView.FirstPerson => MixedView.ThirdPerson,
                    MixedView.ThirdPerson => MixedView.Observer,
                    _ => MixedView.FirstPerson
                });
            else if (keys?.escapeKey.wasPressedThisFrame == true && ViewMode != MixedView.Observer)
                SetView(MixedView.Observer);

            bool diagnosticFire = previousMode == MixedView.Observer && ViewMode == MixedView.Observer &&
                run.Piloted == null && !run.Combat.Movement.Paused && run.Lane != MixedLane.Autonomous;
            bool requested = diagnosticFire && keys?.gKey.wasPressedThisFrame == true;
            if (requested)
                run.RequestShot(run.Lead.Id);
            run.LeadTriggerHeld = diagnosticFire && (run.LeadTriggerHeld || requested) && keys?.gKey.isPressed == true;
        }

        private void ToggleSelectedPilot()
        {
            if (ViewMode != MixedView.Observer || (run.Piloted != null && !observer.Selected))
            {
                run.ReleasePilot();
                SetView(MixedView.Observer);
                return;
            }

            for (int i = 0; i < views.Length; i++)
            {
                if (views[i].Target != observer.Selected)
                    continue;
                var participant = run.Participants[i];
                if (participant == run.Piloted)
                    run.ReleasePilot();
                else if (run.SetControl(participant.Id, ShotOrigin.Manual))
                    EnterPilotView();
                return;
            }
        }

        private void CyclePilot(int direction)
        {
            if (run.CyclePilot(direction))
                EnterPilotView();
        }

        private void EnterPilotView()
        {
            SetCapture(false);
            SetView(ViewMode == MixedView.ThirdPerson ? MixedView.ThirdPerson : MixedView.FirstPerson);
        }

        private void SetView(MixedView mode)
        {
            ViewMode = mode;
            bool observing = mode == MixedView.Observer;
            observer.enabled = observerView.enabled = observing;
            pilotCamera.View.enabled = !observing;
            if (observing)
                pilotCamera.Detach();
            SetCapture(CanCapture);
        }

        private bool CanCapture => focused && ViewMode != MixedView.Observer &&
            run?.Piloted != null && !run.Combat.Movement.Paused;

        private void SetCapture(bool capture)
        {
            if (capture == pilotInput.Enabled)
                return;

            if (capture)
                pilotInput.Enable();
            else
            {
                pilotInput.Disable();
                run.ClearPilotInput();
            }

            if (!Application.isBatchMode)
            {
                Cursor.lockState = capture ? CursorLockMode.Locked : CursorLockMode.None;
                Cursor.visible = !capture;
            }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            focused = hasFocus || Application.isBatchMode;
            if (!focused && pilotInput != null)
            {
                SetCapture(false);
                run.LeadTriggerHeld = false;
            }
        }

        private void OnDamage(CombatDamage damage)
        {
            foreach (var view in views)
                if (view.Motor.Snapshot.Id == damage.After.Id)
                    view.Flash(damage.HullLost > 0);
        }

        private void OnGUI()
        {
            if (run == null)
                return;

            if (ViewMode != MixedView.Observer)
                DrawStick();
            if (!showPanel)
                return;

            bool battleAi = run.Lane == MixedLane.Autonomous;
            GUILayout.BeginArea(new Rect(12, 12, battleAi ? 630 : 495, 390), GUI.skin.box);
            var movement = run.Combat.Movement;
            GUILayout.Label($"Mixed fleet   |   {LaneName(run.Lane)}   |   {(movement.Paused ? "Paused" : "Running")}   {movement.TimeSeconds:F1} s");
            GUILayout.Label($"View: {ViewName()}   |   Selected: {observer.Selected?.Identifier ?? "—"}   |   Pilot: {PilotName()}");
            GUILayout.BeginHorizontal();
            var next = run.Lane;
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && !pilotInput.Enabled;
            if (GUILayout.Button(autonomousBattle ? "AI battle" : "Battle"))
                next = autonomousBattle ? MixedLane.Autonomous : MixedLane.Battle;
            if (GUILayout.Button("Small ally")) next = MixedLane.SmallAlly;
            if (GUILayout.Button("Large ally")) next = MixedLane.LargeAlly;
            if (GUILayout.Button("Allied base")) next = MixedLane.AlliedBase;
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();

            GUILayout.Label($"Shots {run.Flights.Created}    In flight {run.Flights.Count}    Hits {run.Hits}    Blocked {run.Blocks}    Lost {run.Destroyed}");
            GUILayout.Label(run.LastContact is FlightEnd end
                ? $"Last: {end.Shot.Origin} #{end.Shot.Source.Value} → #{end.Target.Value} ({end.Reason})"
                : "Last: no contact");
            for (int i = 0; i < views.Length; i++)
            {
                var view = views[i];
                var participant = run.Participants[i];
                var ship = view.Motor.Snapshot;
                var res = ship.Resources;
                string side = ship.Side == ShipSide.Player ? "Blue" : "Orange";
                string status = res.LifeStatus == ShipLifeStatus.Destroyed ? "   Lost" : "";
                if (battleAi && participant.Alive)
                    status = participant == run.Piloted ? "   Manual"
                        : $"   {participant.Ai.Maneuver}  →  " +
                            (participant.Ai.Target.IsValid ? $"#{participant.Ai.Target.Value}" : "—");
                GUILayout.Label($"{side} #{ship.Id.Value} {ship.Configuration.Hull.DisplayName}   " +
                    $"Shield {res.Shield:F1}   Hull {res.Hull:F1}   Energy {res.WeaponEnergyJoules:F1}" + status);
            }
            GUILayout.Label($"Teal block: allied base #{run.BaseId.Value}");
            GUILayout.Label("J pilot/release    PgUp/PgDn change ship    F4 change view");
            GUILayout.Label("Space pause    T tracers    F3 panel");
            GUILayout.Label(ViewMode == MixedView.Observer
                ? "Tab / LMB select    F follow    RMB look    R reset" + (battleAi ? "" : "    G diagnostic gun")
                : "WASD / RF / QE fly    X brake    LMB fire    Esc observe");
            GUILayout.EndArea();
            if (next != run.Lane)
                ResetLane(next);
        }

        private void DrawStick()
        {
            var center = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            GUI.DrawTexture(new Rect(center.x - 5, center.y, 11, 1), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(center.x, center.y - 5, 1, 11), Texture2D.whiteTexture);
            var stick = run.VirtualStick;
            if (stick == Vector2.zero)
                return;
            var pointer = center + new Vector2(stick.x, -stick.y) * (Screen.height * 0.25f);
            GUI.DrawTexture(new Rect(pointer.x - 2, pointer.y - 2, 5, 5), Texture2D.whiteTexture);
        }

        private string ViewName() => ViewMode switch
        {
            MixedView.FirstPerson => "FP",
            MixedView.ThirdPerson => "TP",
            _ => observer.IsFollowing ? "Observer orbit" : "Observer free"
        };

        private string PilotName() => run.Piloted == null ? "Automatic" : $"Blue #{run.Piloted.Id.Value}";

        private static string LaneName(MixedLane lane) => lane switch
        {
            MixedLane.SmallAlly => "Small ally",
            MixedLane.LargeAlly => "Large ally",
            MixedLane.AlliedBase => "Allied base",
            MixedLane.Autonomous => "AI battle",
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

        private void OnDisable()
        {
            if (pilotInput != null)
                SetCapture(false);
        }

        private void OnDestroy()
        {
            pilotInput?.Dispose();
            ClearLane();
        }
    }
}
