using System;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using FleetSurvival.Presentation;
using UnityEngine;
using UnityEngine.InputSystem;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.Combat
{
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(10)]
    public sealed class MixedArena : MonoBehaviour
    {
        [SerializeField] private Material unlitMaterial;
        [SerializeField] private bool autonomousBattle;
        [SerializeField] private Shader skyboxShader;
        private MixedRun run;
        private GunTrails trails;
        private LaserTracers laserTracers;
        private FleetHud fleetHud;
        private ArenaSkybox skybox;
        private CombatShipView[] views;
        private Mesh weaponMesh;
        private GameObject baseView;
        private Material baseMaterial;
        private Camera observerView;
        private ObserverCamera observer;
        private MixedPilotCamera pilotCamera;
        private MixedPilotInput pilotInput;
        private bool focused;
        private bool showPanel = true;
        private bool showTrails = true;
        private FleetLoadOptions load;
        private FleetBenchmark benchmark;
        private string loadReadout;
        private double lastReadout, lastGameTime, lastTickMs;
        private int lastReadoutFrame;
        private bool Visible => load?.Visible != false;

        internal MixedRun Run => run;
        internal ObserverCamera Observer => observer;
        internal MixedView ViewMode { get; private set; }
        internal Camera ActiveCamera => ViewMode == MixedView.Observer ? observerView : pilotCamera.View;

        private void Awake()
        {
            if (autonomousBattle)
            {
#if FS_P1_05_PLAYER
                const bool defaultLoad = true;
#else
                const bool defaultLoad = false;
#endif
                load = FleetLoadOptions.FromArguments(Environment.GetCommandLineArgs(), defaultLoad);
            }
            observerView = CreateCamera("Observer camera");
            PlaceObserver(autonomousBattle);
            observer = observerView.gameObject.AddComponent<ObserverCamera>();
            pilotCamera = new MixedPilotCamera(CreateCamera("Pilot camera"));
            pilotCamera.View.enabled = false;
            if (Visible && skyboxShader != null)
            {
                skybox = new ArenaSkybox(skyboxShader);
                skybox.Attach(observerView);
                skybox.Attach(pilotCamera.View);
            }
            pilotInput = new MixedPilotInput();
            focused = Application.isFocused || Application.isBatchMode;
            ResetLane(autonomousBattle ? MixedLane.Autonomous : MixedLane.Battle);
        }

        private void PlaceObserver(bool autonomous)
        {
            observerView.transform.position = autonomous
                ? load?.Profile.Dense == true ? new Vector3(1450f, 2100f, 0f) : new Vector3(2600f, 6600f, 0f)
                : new Vector3(133f, 123f, 20f);
            observerView.transform.LookAt(autonomous ? Vector3.zero : new Vector3(0f, 0f, 56f));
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
            $"{run.Participants.Count} ships, {run.MountCount} mounts.");

        internal void ResetLane(MixedLane lane)
        {
            bool battleAi = lane == MixedLane.Autonomous;
            if (run != null && battleAi != (run.Lane == MixedLane.Autonomous))
            {
                observer.enabled = false;
                PlaceObserver(battleAi);
            }
            SetView(MixedView.Observer);
            ClearLane();
            run = new MixedRun(lane, lane == MixedLane.Autonomous ? load?.Profile : null);
            if (load?.IsBenchmark == true)
                benchmark = new FleetBenchmark(run, load);
            else if (load != null && lane == MixedLane.Autonomous)
                run.Combat.Movement.MeasureStep = elapsed => lastTickMs = elapsed * (1000d / Clock.Frequency);
            loadReadout = null;
            lastReadout = Time.unscaledTimeAsDouble;
            lastReadoutFrame = Time.frameCount;
            lastGameTime = 0d;
            lastTickMs = 0d;
            if (!Visible)
                return;

            run.Combat.Damaged += OnDamage;
            views = new CombatShipView[run.Participants.Count];
            if (battleAi)
                weaponMesh = CombatShipView.CreateWeaponMesh();
            for (int i = 0; i < views.Length; i++)
            {
                views[i] = CreateShipView(run.Participants[i]);
                views[i].Render();
            }

            if (battleAi)
            {
                fleetHud = new FleetHud(views);
                laserTracers = new LaserTracers(transform, unlitMaterial, run.Flights, run.Capacity.ProjectileSlots);
            }
            else
            {
                trails = new GunTrails(transform, unlitMaterial, run.Flights);
                run.FlightAdvanced += trails.Capture;
            }
            SetTrailsVisible(showTrails);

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

        private CombatShipView CreateShipView(MixedRun.Participant participant)
        {
            var tint = participant.Motor.Snapshot.Side == ShipSide.Player
                ? new Color(0.24f, 0.66f, 1f) : new Color(1f, 0.58f, 0.23f);
            return new CombatShipView(transform, unlitMaterial, participant.Motor, tint,
                bluntHull: participant.Class == ShipContactClass.Large,
                mounts: participant.Battery?.Mounts, weaponMesh: weaponMesh);
        }

        private void Update()
        {
            if (benchmark == null)
            {
                Advance(Time.deltaTime);
                return;
            }

            if (!benchmark.BeginFrame())
                return;
            try
            {
                Advance(benchmark.LimitDelta(Time.deltaTime));
            }
            catch (Exception exception)
            {
                benchmark.Fail(exception);
            }
        }

        internal void Advance(double seconds)
        {
            if (focused && benchmark == null)
            {
                if (Visible)
                    ReadControls();
                else if (Keyboard.current?.rKey.wasPressedThisFrame == true)
                    ResetLane(run.Lane);
            }
            run.Combat.AdvanceFrame(seconds);
            if (!Visible)
                return;

            long started = benchmark == null ? 0 : Clock.GetTimestamp();
            if (ViewMode != MixedView.Observer && run.Piloted == null)
                SetView(MixedView.Observer);

            var firstPersonShip = ViewMode == MixedView.FirstPerson ? run.Piloted?.Motor : null;
            for (int i = 0; i < views.Length; i++)
            {
                var participant = run.Participants[i];
                if (views[i].Motor != participant.Motor)
                {
                    views[i].Dispose();
                    views[i] = CreateShipView(participant);
                }
                views[i].Render(views[i].Motor == firstPersonShip);
            }
            trails?.Render();
            benchmark?.EndPresentation(Clock.GetTimestamp() - started);
        }

        private void LateUpdate()
        {
            if (!Visible)
                return;
            long started = benchmark == null ? 0 : Clock.GetTimestamp();
            if (ViewMode != MixedView.Observer && run.Piloted != null)
                pilotCamera.Render(ViewMode, run.Piloted, Time.unscaledDeltaTime);
            laserTracers?.Render(ActiveCamera);
            if (benchmark != null)
            {
                benchmark.EndPresentation(Clock.GetTimestamp() - started);
                FrameTimingManager.CaptureFrameTimings();
            }
        }

        internal void SetTrailsVisible(bool visible)
        {
            showTrails = visible;
            trails?.SetVisible(visible);
            laserTracers?.SetVisible(visible);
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
                SetTrailsVisible(!showTrails);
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
            observer.enabled = observerView.enabled = observing && Visible;
            pilotCamera.View.enabled = !observing && Visible;
            if (observing)
            {
                if (run?.Lane == MixedLane.Autonomous)
                    run.ReleasePilot();
                pilotCamera.Detach();
            }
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
            if (run == null || !Visible)
                return;
            long started = benchmark == null ? 0 : Clock.GetTimestamp();
            DrawGui();
            benchmark?.EndPresentation(Clock.GetTimestamp() - started);
        }

        private void DrawGui()
        {
            var firstPersonShip = ViewMode == MixedView.FirstPerson ? run.Piloted?.Motor : null;
            var selected = ViewMode == MixedView.Observer ? observer.Selected
                : run.Piloted != null ? views[run.Piloted.Index].Target : null;
            fleetHud?.Draw(ActiveCamera, selected, firstPersonShip);
            if (ViewMode != MixedView.Observer)
                DrawStick();
            if (!showPanel)
                return;

            bool battleAi = run.Lane == MixedLane.Autonomous;
            bool loadLane = battleAi && load != null;
            GUILayout.BeginArea(new Rect(12, 12, 535, loadLane ? 165 : battleAi ? 135 : 390), GUI.skin.box);
            var movement = run.Combat.Movement;
            GUILayout.Label($"Mixed fleet   |   {LaneName(run.Lane)}   |   {(movement.Paused ? "Paused" : "Running")}   {movement.TimeSeconds:F1} s");
            GUILayout.Label($"View: {ViewName()}   |   Selected: {observer.Selected?.Identifier ?? "—"}   |   Pilot: {PilotName()}");
            GUILayout.BeginHorizontal();
            var next = run.Lane;
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && !pilotInput.Enabled && benchmark == null;
            if (GUILayout.Button(autonomousBattle ? "AI battle" : "Battle"))
                next = autonomousBattle ? MixedLane.Autonomous : MixedLane.Battle;
            if (!loadLane)
            {
                if (GUILayout.Button("Small ally")) next = MixedLane.SmallAlly;
                if (GUILayout.Button("Large ally")) next = MixedLane.LargeAlly;
                if (GUILayout.Button("Allied base")) next = MixedLane.AlliedBase;
            }
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();

            if (battleAi)
            {
                var allies = run.LiveStrength(ShipSide.Player).Composition;
                var enemies = run.LiveStrength(ShipSide.Enemy).Composition;
                GUILayout.Label($"Allies  {allies.Fighters} light / {allies.Frigates} heavy    " +
                    $"Enemies  {enemies.Fighters} light / {enemies.Frigates} heavy");
                if (loadLane)
                {
                    GUILayout.Label($"Mounts {run.LiveMounts}   Shots {run.Flights.Created}   Hits {run.Hits}   " +
                        $"In flight {run.Flights.Count}   Lost {run.Destroyed}   Replaced {run.Replacements}");
                    if (benchmark == null)
                        GUILayout.Label(LoadReadout(movement.TimeSeconds));
                }
                GUILayout.Label(ViewMode == MixedView.Observer
                    ? "Tab / LMB select    F follow    RMB look    J pilot    R reset"
                    : run.Piloted.Class == ShipContactClass.Small
                        ? "WASD / RF / QE fly    X brake    LMB fire    J release"
                        : "WASD / RF / QE fly    X brake    J release");
                GUILayout.Label("F4 view    PgUp / PgDn change ship    Space pause    T tracers    F3 controls");
                GUILayout.EndArea();
                if (next != run.Lane)
                    ResetLane(next);
                return;
            }

            GUILayout.Label($"Shots {run.Flights.Created}    In flight {run.Flights.Count}    Hits {run.Hits}    Blocked {run.Blocks}    Lost {run.Destroyed}");
            GUILayout.Label(run.LastContact is FlightEnd end
                ? $"Last: {end.Shot.Origin} #{end.Shot.Source.Value} → #{end.Target.Value} ({end.Reason})"
                : "Last: no contact");
            for (int i = 0; i < views.Length; i++)
            {
                var view = views[i];
                var ship = view.Motor.Snapshot;
                var res = ship.Resources;
                string side = ship.Side == ShipSide.Player ? "Blue" : "Orange";
                string status = res.LifeStatus == ShipLifeStatus.Destroyed ? "   Lost" : "";
                GUILayout.Label($"{side} #{ship.Id.Value} {ship.Configuration.Hull.DisplayName}   " +
                    $"Shield {res.Shield:F1}   Hull {res.Hull:F1}   Energy {res.WeaponEnergyJoules:F1}" + status);
            }
            GUILayout.Label($"Teal block: allied base #{run.BaseId.Value}");
            GUILayout.Label("J pilot/release    PgUp/PgDn change ship    F4 change view");
            GUILayout.Label("Space pause    T tracers    F3 panel");
            GUILayout.Label(ViewMode == MixedView.Observer
                ? "Tab / LMB select    F follow    RMB look    R reset    G diagnostic gun"
                : "WASD / RF / QE fly    X brake    LMB fire    Esc observe");
            GUILayout.EndArea();
            if (next != run.Lane)
                ResetLane(next);
        }

        private string LoadReadout(double gameTime)
        {
            double now = Time.unscaledTimeAsDouble;
            double elapsed = now - lastReadout;
            if (elapsed >= 0.5d)
            {
                double fps = (Time.frameCount - lastReadoutFrame) / elapsed;
                double tempo = (gameTime - lastGameTime) / elapsed;
                loadReadout = $"{fps:F0} FPS   Tick {lastTickMs:F2} ms   Tempo {tempo:P0}";
                lastReadout = now;
                lastReadoutFrame = Time.frameCount;
                lastGameTime = gameTime;
            }
            return loadReadout ?? "Measuring frame rate and simulation tempo";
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
            benchmark?.Dispose();
            benchmark = null;
            run.Combat.Damaged -= OnDamage;
            if (trails != null)
            {
                run.FlightAdvanced -= trails.Capture;
                trails.Dispose();
                trails = null;
            }
            laserTracers?.Dispose();
            laserTracers = null;
            fleetHud = null;
            if (views != null)
                foreach (var view in views)
                    view.Dispose();
            if (baseView != null)
                baseView.SetActive(false);
            views = null;
            Destroy(baseView);
            Destroy(baseMaterial);
            Destroy(weaponMesh);
            weaponMesh = null;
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
            skybox?.Dispose();
        }
    }
}
