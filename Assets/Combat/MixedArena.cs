using System;
using System.Globalization;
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
        [SerializeField] private bool survivalGame;
        [SerializeField] private Shader skyboxShader;
        private MixedRun run;
        private GunTrails trails;
        private LaserTracers laserTracers;
        private FleetHud fleetHud;
        private FleetRightsHud fleetRightsHud;
        private EquipmentStockHud equipmentHud;
        private EquipmentLoadoutHud loadoutHud;
        private int survivalPanel;
        private ArenaSkybox skybox;
        private ArenaBoundaryView boundaryView;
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
        private SimulationTime simulationTime;
        internal MemoryPressure ResourcePressure { private get; set; } = new();
        private Action advanceStep;
        private bool showTimeTests, simulatedMemory;
        private float workMilliseconds, simulatedMilliseconds;
        private float repairFraction = 1f;
        private bool AdaptiveTime => benchmark == null || load.Scenario == "P1-06";
        internal SimulationTime TimeControl => simulationTime;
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
#if FS_P1_05_PLAYER || FS_P1_06_PLAYER
                const bool defaultLoad = true;
#else
                const bool defaultLoad = false;
#endif
#if FS_QOL_02_PLAYER
                const bool continuousByDefault = true;
#else
                const bool continuousByDefault = false;
#endif
                var arguments = Environment.GetCommandLineArgs();
                bool b04 = Array.IndexOf(arguments, "-fleet-b04") >= 0;
                load = FleetLoadOptions.FromArguments(arguments, defaultLoad, continuousByDefault || b04);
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
            ResetLane(survivalGame && load == null ? MixedLane.Survival :
                autonomousBattle ? MixedLane.Autonomous : MixedLane.Battle);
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
            view.farClipPlane = survivalGame && load == null ? 110000f : 100000f;
            return view;
        }

        private void Start() => Debug.Log($"{gameObject.scene.name} ready, 50 Hz, 128 m grid, " +
            $"{run.LiveShips} ships, {run.MountCount} mounts, {run.GunCount} guns.");

        internal void ResetLane(MixedLane lane)
        {
            bool battleAi = lane is MixedLane.Autonomous or MixedLane.Survival;
            if (run != null && (lane == MixedLane.Survival ||
                battleAi != (run.Lane is MixedLane.Autonomous or MixedLane.Survival)))
            {
                observer.enabled = false;
                PlaceObserver(battleAi);
            }
            SetView(MixedView.Observer);
            ClearLane();
            run = new MixedRun(lane, lane == MixedLane.Autonomous ? load?.Profile : null);
            fleetRightsHud = run.FleetRights == null ? null : new FleetRightsHud();
            equipmentHud = run.Equipment == null ? null : new EquipmentStockHud();
            loadoutHud = run.Loadouts == null ? null : new EquipmentLoadoutHud();
            survivalPanel = 0;
            simulationTime = run.Survival?.Time ?? new SimulationTime();
            repairFraction = 1f;
            advanceStep = run.Combat.AdvanceStep;
            if (load?.IsBenchmark == true)
                benchmark = new FleetBenchmark(run, load);
            if (AdaptiveTime)
            {
                run.Combat.Movement.MeasureStep += MeasureAdaptiveStep;
                if (benchmark == null && run.Survival == null)
                    run.Combat.StepStarting += AddDiagnosticWork;
                if (simulatedMemory || ResourcePressure.Poll())
                {
                    simulationTime.EnterMemoryPause();
                    ApplyPause();
                }
            }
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
                var participant = run.Participants[i];
                if (participant != null)
                {
                    views[i] = CreateShipView(participant);
                    views[i].Render();
                }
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

            if (run.Survival != null)
            {
                boundaryView = new ArenaBoundaryView(transform, unlitMaterial, run.ArenaRadius);
                return;
            }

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
                mounts: participant.Battery?.Mounts, weaponMesh: weaponMesh,
                box: participant.Stationary ? Dreadnought.Size : null);
        }

        private void Update()
        {
            if (benchmark == null)
            {
                Advance(Time.timeScale == 0 ? 0 : Time.unscaledDeltaTime);
                return;
            }

            if (!benchmark.BeginFrame())
                return;
            try
            {
                Advance(AdaptiveTime ? Time.unscaledDeltaTime : benchmark.LimitDelta(Time.deltaTime));
            }
            catch (Exception exception)
            {
                benchmark.Fail(exception);
            }
        }

        internal void Advance(double seconds)
        {
            bool canAdvance = run.Allows(RunAction.ChangeTime);
            if (canAdvance && AdaptiveTime && (simulatedMemory || ResourcePressure.Poll()))
            {
                simulationTime.EnterMemoryPause();
                ApplyPause();
                benchmark?.Fail(new InvalidOperationException("Critical system commit availability."));
            }
            if (focused && benchmark == null)
            {
                ReadTimeControls();
                if (Visible)
                    ReadControls();
                else if (!simulationTime.MemoryPause && Keyboard.current?.rKey.wasPressedThisFrame == true)
                    ResetLane(run.Lane);
            }
            if (canAdvance)
            {
                if (AdaptiveTime)
                    simulationTime.Advance(seconds, advanceStep, benchmark?.StepsRemaining ?? int.MaxValue);
                else
                    run.Combat.AdvanceFrame(seconds);
            }
            if (!Visible)
                return;

            long started = benchmark == null ? 0 : Clock.GetTimestamp();
            if (ViewMode != MixedView.Observer && run.Piloted == null)
                SetView(MixedView.Observer);

            var firstPersonShip = ViewMode == MixedView.FirstPerson ? run.Piloted?.Motor : null;
            for (int i = 0; i < views.Length; i++)
            {
                var participant = run.Participants[i];
                if (participant == null)
                    continue;
                if (views[i]?.Motor != participant.Motor)
                {
                    views[i]?.Dispose();
                    views[i] = CreateShipView(participant);
                }
                if (run.Survival != null)
                    views[i].SetWeapons(participant.Battery.Mounts);
                views[i].Render(views[i].Motor == firstPersonShip);
            }
            trails?.Render();
            benchmark?.EndPresentation(Clock.GetTimestamp() - started);
        }

        private void MeasureAdaptiveStep(long elapsed)
        {
            lastTickMs = elapsed * (1000d / Clock.Frequency);
            simulationTime.RecordCost(Math.Max(lastTickMs, simulatedMilliseconds));
            benchmark?.RecordEffectiveSpeed(simulationTime.Effective);
        }

        private void ReadTimeControls()
        {
            if (!run.Allows(RunAction.ChangeTime))
                return;
            var keys = Keyboard.current;
            if (run.Survival == null && keys?.f6Key.wasPressedThisFrame == true)
                SetTimeTestsVisible(!showTimeTests);
            if (keys?.upArrowKey.wasPressedThisFrame == true)
                simulationTime.ChangeSpeed(1);
            if (keys?.downArrowKey.wasPressedThisFrame == true)
                simulationTime.ChangeSpeed(-1);
            if (keys?.spaceKey.wasPressedThisFrame == true)
                ToggleTimePause();
        }

        private void ToggleTimePause()
        {
            simulationTime.TogglePause(!simulationTime.MemoryPause ||
                (!simulatedMemory && ResourcePressure.CanResume()));
            ApplyPause();
        }

        private void AddDiagnosticWork(int step)
        {
            if (workMilliseconds > 0)
                SimulationTime.BurnCpu(workMilliseconds);
        }

        private void ApplyPause()
        {
            run.Combat.Movement.Paused = simulationTime.Paused;
            SetCapture(CanCapture);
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
            if (!simulationTime.MemoryPause && run.Allows(RunAction.NewRun) &&
                keys?.rKey.wasPressedThisFrame == true && previousMode == MixedView.Observer)
            {
                ResetLane(run.Lane);
                return;
            }
            if (keys?.f3Key.wasPressedThisFrame == true)
                showPanel = !showPanel;
            if (keys?.tKey.wasPressedThisFrame == true)
                SetTrailsVisible(!showTrails);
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
                run.Piloted == null && !run.Combat.Movement.Paused && run.Lane is not (MixedLane.Autonomous or MixedLane.Survival);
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
                if (views[i] == null || views[i].Target != observer.Selected)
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
                if (run?.Lane is MixedLane.Autonomous or MixedLane.Survival)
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
                if (view != null && view.Motor.Snapshot.Id == damage.After.Id)
                    view.Flash(damage.HullLost > 0);
        }

        private void OnGUI()
        {
            if (run == null || !Visible)
                return;
            long started = benchmark == null ? 0 : Clock.GetTimestamp();
            DrawGui();
            if (AdaptiveTime)
                DrawTime();
            if (benchmark == null && showTimeTests && run.Survival == null)
                DrawTimeTests();
            benchmark?.EndPresentation(Clock.GetTimestamp() - started);
        }

        private void DrawTime()
        {
            if (Event.current.type != EventType.Repaint)
                return;
            var color = GUI.color;
            if (simulationTime.MemoryPause)
                GUI.color = new Color(1f, 0.35f, 0.35f);
            else if (simulationTime.TacticalPause)
                GUI.color = new Color(0.6f, 0.82f, 1f);
            else if (simulationTime.CpuLimited)
                GUI.color = new Color(1f, 0.65f, 0.25f);
            var content = new GUIContent(TimeLabel());
            var width = GUI.skin.box.CalcSize(content).x + 16;
            GUI.Box(new Rect(Mathf.Max(12, Screen.width - width - 12), 12, width, 25), content);
            GUI.color = color;
        }

        internal string TimeLabel()
        {
            if (!run.Allows(RunAction.ChangeTime))
                return "TIME  0×";
            double effective = simulationTime.Effective;
            string label = $"TIME  {FormatSpeed(simulationTime.Requested)} → {FormatSpeed(effective)}";
            if (simulationTime.MemoryPause)
                label += "  |  CRITICAL MEMORY · SPACE TO RETRY";
            else if (simulationTime.TacticalPause)
                label += "  |  TACTICAL PAUSE";
            else if (simulationTime.CpuLimited)
                label += "  |  CPU LIMITED";
            if (simulationTime.Measured is double measured &&
                Math.Abs(measured - effective) >= Math.Min(0.02, effective * 0.05))
                label += $"  |  ACTUAL {FormatSpeed(measured)}";
            return label;
        }

        private void DrawTimeTests()
        {
            const int width = 288;
            GUILayout.BeginArea(new Rect(Mathf.Max(12, Screen.width - width - 12), 42, width, 172), GUI.skin.box);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("−"))
                simulationTime.ChangeSpeed(-1);
            if (GUILayout.Button("+"))
                simulationTime.ChangeSpeed(1);
            if (GUILayout.Button(simulationTime.Paused ? "Resume" : "Pause"))
                ToggleTimePause();
            if (GUILayout.Button("Close"))
                SetTimeTestsVisible(false);
            GUILayout.EndHorizontal();
            GUILayout.Label($"Extra CPU work: {workMilliseconds:F0} ms/tick");
            workMilliseconds = Mathf.Round(GUILayout.HorizontalSlider(workMilliseconds, 0, 64));
            GUILayout.Label($"Simulated tick cost: {simulatedMilliseconds:F0} ms/tick");
            simulatedMilliseconds = Mathf.Round(GUILayout.HorizontalSlider(simulatedMilliseconds, 0, 20000));
            simulatedMemory = GUILayout.Toggle(simulatedMemory, "Simulate critical memory");
            GUILayout.EndArea();
        }

        private void SetTimeTestsVisible(bool visible)
        {
            showTimeTests = visible;
            if (visible)
                return;
            workMilliseconds = simulatedMilliseconds = 0;
            simulatedMemory = false;
        }

        private static string FormatSpeed(double speed) =>
            speed.ToString(speed is > 0 and < 0.01 ? "0.##e+0" : "0.00", CultureInfo.InvariantCulture) + "×";

        private void DrawGui()
        {
            var firstPersonShip = ViewMode == MixedView.FirstPerson ? run.Piloted?.Motor : null;
            var selected = ViewMode == MixedView.Observer ? observer.Selected
                : run.Piloted != null ? views[run.Piloted.Index].Target : null;
            fleetHud?.Draw(ActiveCamera, selected, firstPersonShip);
            if (ViewMode != MixedView.Observer)
                DrawStick();
            if (run.Survival != null)
            {
                DrawSurvival();
                return;
            }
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
            GUI.enabled = enabled && !pilotInput.Enabled && benchmark == null && !simulationTime.MemoryPause;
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

        private void DrawSurvival()
        {
            var state = run.Survival;
            if (run.PilotBoundaryWarning || run.PilotAutopilot)
            {
                var color = GUI.color;
                GUI.color = new Color(1f, 0.70f, 0.30f);
                GUI.Box(new Rect((Screen.width - 340) / 2f, 46, 340, 28), run.PilotAutopilot
                    ? "Автопилот возвращает корабль в арену"
                    : "Граница арены ближе 2 000 м");
                GUI.color = color;
            }

            var station = run.DreadnoughtUnit.Motor.Snapshot;
            var resources = station.Resources;
            var economy = state.Economy;
            string phase = state.Phase switch
            {
                RunPhase.Active => "Активный бой",
                RunPhase.Terminal => "Завершение",
                _ => "Подготовка"
            };
            const int inset = 12;
            int width = Mathf.Min(465, Screen.width - 2 * inset);
            int height = showPanel ? 305 : 237;
            GUILayout.BeginArea(new Rect(inset, inset, width, height), GUI.skin.box);
            GUILayout.Label($"{phase}   |   {run.Combat.Movement.TimeSeconds:F1} с   |   Металлолом {economy.Balance:N0}");
            GUILayout.Label($"База   |   Щит {resources.Shield:N0} / {station.Stats.MaxShield:N0} МДж   " +
                $"Корпус {resources.Hull:N0} / {station.Stats.MaxHull:N0} HP");
            GUILayout.Label($"За последнего врага: {economy.LastKillReward?.ToString("N0") ?? "—"}   |   " +
                $"Бонус последнего боя: {economy.LastCompletionReward?.ToString("N0") ?? "—"}");
            var allies = run.LiveStrength(ShipSide.Player).Composition;
            GUILayout.Label($"Союзники {allies.Fighters + allies.Frigates}   |   Противники {run.EnemiesRemaining}");
            bool enabled = GUI.enabled;
            bool start = false, end = false, restart = false;
            GUILayout.BeginHorizontal();
            GUI.enabled = enabled && !pilotInput.Enabled;
            if (run.Allows(RunAction.NewRun))
            {
                GUILayout.Label(state.End == RunEnd.BaseDestroyed ? "База уничтожена" : "Добровольное завершение");
                restart = GUILayout.Button("Новый забег");
            }
            else
            {
                GUI.enabled = GUI.enabled && run.Allows(RunAction.StartBattle);
                start = GUILayout.Button("Начать бой");
                GUI.enabled = enabled && !pilotInput.Enabled && run.Allows(RunAction.EndRun);
                end = GUILayout.Button("Завершить забег");
            }
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();
            DrawBaseRepair(station);
            if (showPanel)
            {
                var rating = BattleRatingCalculator.Stock;
                var frigate = run.Loadouts.ReadConfirmed(MixedShipProfile.LaserFrigate.Configuration.Hull.Id);
                var fighter = run.Loadouts.ReadConfirmed(MixedShipProfile.LaserFighter.Configuration.Hull.Id);
                string frigateBr = frigate?.Rating.Actual.ToString("N2") ?? "—";
                GUILayout.Label($"BR (факт / ном.)  |  Истребитель {fighter.Rating.Actual:N2} / {rating.NominalLight:N2}   " +
                    $"Фрегат {frigateBr} / {rating.NominalHeavy:N2}");
                GUILayout.Label(ViewMode == MixedView.Observer
                    ? "Tab / ЛКМ выбрать    F следить    ПКМ обзор    J пилот"
                    : "WASD / RF / QE полёт    X тормоз    ЛКМ огонь    Esc обзор");
                GUILayout.Label("F4 камера    Space пауза    ↑ / ↓ скорость    F3 подсказки");
            }
            GUILayout.EndArea();

            int panelTop = height + inset + 4;
            int panelHeight = Screen.height - panelTop - inset;
            if (panelHeight > 55)
            {
                GUI.enabled = enabled && !pilotInput.Enabled;
                int panel = GUI.Toolbar(new Rect(inset, panelTop, width, 24), survivalPanel, SurvivalPanels);
                GUI.enabled = enabled;
                var area = new Rect(inset, panelTop + 28, width, Mathf.Min(survivalPanel == 2 ? 640 : 340, panelHeight - 28));
                if (survivalPanel == 2)
                    loadoutHud.Draw(run, area, !pilotInput.Enabled);
                else if (survivalPanel == 1)
                    equipmentHud.Draw(run.Equipment, area, !pilotInput.Enabled);
                else
                    fleetRightsHud.Draw(run.FleetRights, area, !pilotInput.Enabled);
                survivalPanel = panel;
            }

            if (start && run.StartBattle())
                RefreshSpawnViews();
            if (end && run.EndRun())
                SetView(MixedView.Observer);
            if (restart && run.Allows(RunAction.NewRun))
                ResetLane(MixedLane.Survival);
        }

        private static readonly string[] SurvivalPanels = { "Права флота", "Каталог и склад", "Оснащение" };

        private void DrawBaseRepair(in ShipSnapshot station)
        {
            double missing = (double)station.Stats.MaxHull - station.Resources.Hull;
            bool enabled = GUI.enabled;
            bool canSelect = enabled && !pilotInput.Enabled && run.Survival.Phase == RunPhase.Preparation &&
                station.Resources.LifeStatus == ShipLifeStatus.Alive && missing > 0d;

            GUILayout.BeginHorizontal();
            GUILayout.Label("Доля повреждений");
            GUI.enabled = canSelect;
            repairFraction = GUILayout.HorizontalSlider(repairFraction, 0f, 1f, GUILayout.MinWidth(95f));
            if (GUILayout.Button("Весь объём", GUILayout.ExpandWidth(false)))
                repairFraction = 1f;
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();

            double requested = Math.Ceiling(missing * repairFraction);
            var quote = run.Survival.Economy.QuoteRepair(station, requested);
            GUILayout.BeginHorizontal();
            GUILayout.Label($"Ремонт {quote.RestoredHull:N0} HP   |   Цена {quote.Cost:N0}");
            GUI.enabled = canSelect && quote.Availability == RepairAvailability.Available;
            if (GUILayout.Button("Оплатить ремонт", GUILayout.ExpandWidth(false)))
                run.TryRepairBase(Guid.NewGuid(), requested);
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();

            var reason = quote.Availability switch
            {
                RepairAvailability.ActiveBattle => "Ремонт доступен после боя",
                RepairAvailability.RunEnded => "Забег завершён",
                RepairAvailability.BaseDestroyed => "База уничтожена",
                RepairAvailability.FullHull => "Корпус полностью исправен",
                RepairAvailability.NoAmount => "Выберите объём ремонта",
                RepairAvailability.InsufficientScrap => "Недостаточно металлолома",
                _ when pilotInput.Enabled => "Esc освобождает курсор",
                _ => string.Empty
            };
            GUILayout.Label(reason);
        }

        private void RefreshSpawnViews()
        {
            for (int i = SurvivalRun.FirstEnemy; i < views.Length; i++)
            {
                var participant = run.Participants[i];
                if (participant.Motor.Snapshot.Side != ShipSide.Enemy)
                    continue;
                views[i]?.Dispose();
                views[i] = CreateShipView(participant);
                views[i].Render();
            }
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
            boundaryView?.Dispose();
            boundaryView = null;
            if (views != null)
                foreach (var view in views)
                    view?.Dispose();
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
