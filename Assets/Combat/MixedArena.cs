using System;
using System.Globalization;
using System.Collections.Generic;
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
    public sealed partial class MixedArena : MonoBehaviour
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
        private readonly Dictionary<CameraTarget, MixedRun.Participant> viewTargets = new();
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
        private SurvivalTrial trial;
        private SurvivalTrialOptions trialOptions;
        private SimulationTime simulationTime;
        internal MemoryPressure ResourcePressure { private get; set; } = new();
        private Action advanceStep;
        private bool showTimeTests, simulatedMemory;
        private float workMilliseconds, simulatedMilliseconds;
        private float repairFraction = 1f;
        private bool AdaptiveTime => benchmark == null || load.Scenario == "P1-06" || load.IsAcceptanceLoad;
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
                if (survivalGame && load == null)
                    trialOptions = SurvivalTrialOptions.FromArguments(arguments);
            }
            observerView = CreateCamera("Observer camera");
            PlaceObserver(autonomousBattle);
            observer = observerView.gameObject.AddComponent<ObserverCamera>();
            observer.BlockPointer = PointerOverSurvivalUi;
            observer.BlockInput = BlockMenuInput;
            observer.AllowRotation = AllowObserverRotation;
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
            run = new MixedRun(lane, lane == MixedLane.Autonomous ? load?.Profile : null, trialOptions?.Seed,
                manualB04: lane == MixedLane.Autonomous ? manualB04 : null);
            fleetRightsHud = run.FleetRights == null ? null : new FleetRightsHud();
            equipmentHud = run.Equipment == null ? null : new EquipmentStockHud();
            loadoutHud = run.Loadouts == null ? null : new EquipmentLoadoutHud();
            ResetSurvivalHud();
            ResetCommandInput();
            observer.ExternalViewCommands = run.Command != null || manualB04 != null;
            if (observer.ExternalViewCommands)
                observer.SetTarget(null);
            simulationTime = run.Survival?.Time ?? new SimulationTime();
            repairFraction = 1f;
            advanceStep = run.Combat.AdvanceStep;
            if (load?.IsBenchmark == true)
                benchmark = new FleetBenchmark(run, load, observerView.transform);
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
            if (trialOptions != null && run.Survival != null)
                trial = new SurvivalTrial(run, trialOptions);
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
                fleetHud = new FleetHud();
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
            var view = new CombatShipView(transform, unlitMaterial, participant.Motor, tint,
                bluntHull: participant.Class == ShipContactClass.Large,
                mounts: participant.Battery?.Mounts, weaponMesh: weaponMesh,
                box: participant.Stationary ? Dreadnought.Size : null);
            if (run.Survival != null)
                viewTargets.Add(view.Target, participant);
            return view;
        }

        private void Update()
        {
            if (trial != null)
            {
                try
                {
                    if (trial.BeforeFrame())
                        Advance(Time.timeScale == 0 ? 0 : Time.unscaledDeltaTime);
                }
                catch (Exception exception)
                {
                    trial.Fail(exception);
                }
                return;
            }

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
                benchmark.RecordFrameLimit(simulationTime.CpuLimited);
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
                if (load?.IsAcceptanceLoad == true)
                {
                    benchmark.MemoryPause();
                    return;
                }
                benchmark?.Fail(new InvalidOperationException("Critical system commit availability."));
            }
            if (focused && benchmark == null && trial == null && !BlockMenuInput())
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
            {
                if (run.Command != null)
                    observer.StopFollowing();
                SetView(MixedView.Observer);
            }

            var firstPersonShip = ViewMode == MixedView.FirstPerson ? run.Piloted?.Motor : null;
            if (views.Length < run.Participants.Count)
                Array.Resize(ref views, run.Participants.Count);
            for (int i = 0; i < views.Length; i++)
            {
                var participant = run.Participants[i];
                if (participant == null || views[i]?.Motor != participant.Motor)
                {
                    if (views[i] != null)
                    {
                        viewTargets.Remove(views[i].Target);
                        views[i].Dispose();
                    }
                    views[i] = participant == null ? null : CreateShipView(participant);
                }
                if (participant == null)
                    continue;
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
            var keys = Keyboard.current;
            if (run.Survival != null || manualB04 != null || !run.Allows(RunAction.ChangeTime))
                return;
            if (keys?.f6Key.wasPressedThisFrame == true)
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
            if (manualB04 == null && !simulationTime.MemoryPause && run.Allows(RunAction.NewRun) &&
                keys?.rKey.wasPressedThisFrame == true && previousMode == MixedView.Observer)
            {
                ResetLane(run.Lane);
                return;
            }
            if (keys?.f3Key.wasPressedThisFrame == true)
            {
                if (run.Survival != null)
                    survivalHelp = !survivalHelp;
                else
                    showPanel = !showPanel;
            }
            if (keys?.tKey.wasPressedThisFrame == true)
                SetTrailsVisible(!showTrails);
            if (pilotInput.Enabled && !Application.isBatchMode && Cursor.lockState != CursorLockMode.Locked)
                SetCapture(false);
            else if (!pilotInput.Enabled && CanCapture && Mouse.current is { } mouse &&
                mouse.leftButton.wasPressedThisFrame && !PointerOverSurvivalUi(mouse.position.ReadValue()))
                SetCapture(true);

            if (wasCaptured && pilotInput.Enabled)
            {
                var (held, pressed, look) = pilotInput.Read();
                run.SamplePilot(held, pressed, look, Screen.height);
            }

            if (run.Command == null && manualB04 == null)
            {
                if (keys?.jKey.wasPressedThisFrame == true)
                    ToggleSelectedPilot();
                else if (keys?.pageUpKey.wasPressedThisFrame == true)
                    CyclePilot(1);
                else if (keys?.pageDownKey.wasPressedThisFrame == true)
                    CyclePilot(-1);
                else if (keys?.f4Key.wasPressedThisFrame == true)
                    CycleView();
                else if (keys?.escapeKey.wasPressedThisFrame == true && ViewMode != MixedView.Observer)
                    SetView(MixedView.Observer);
            }

            bool diagnosticFire = previousMode == MixedView.Observer && ViewMode == MixedView.Observer &&
                run.Piloted == null && !run.Combat.Movement.Paused && run.Lane is not (MixedLane.Autonomous or MixedLane.Survival);
            bool requested = diagnosticFire && keys?.gKey.wasPressedThisFrame == true;
            if (requested)
                run.RequestShot(run.Lead.Id);
            run.LeadTriggerHeld = diagnosticFire && (run.LeadTriggerHeld || requested) && keys?.gKey.isPressed == true;
        }

        private void CycleView()
        {
            if (run.Piloted == null)
                return;
            SetView(ViewMode switch
            {
                MixedView.FirstPerson => MixedView.ThirdPerson,
                MixedView.ThirdPerson => MixedView.Observer,
                _ => MixedView.FirstPerson
            });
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
            run?.Piloted != null && !run.Combat.Movement.Paused && !SurvivalOverlayOpen && !BlockMenuInput();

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
                ResetCommandInput();
                survivalKeys.Clear();
                if (run != null)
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
            if (benchmark == null && !ReadB04MenuInput(Event.current))
            {
                if (manualB04 != null)
                    ReadB04Controls(Event.current);
                else if (run.Command != null)
                    ReadCommandInput(Event.current);
            }
            DrawGui();
            if (AdaptiveTime && run.Survival == null && (manualB04 == null || !hudHidden))
                DrawTime();
            if (benchmark == null && showTimeTests && run.Survival == null && !survivalMenu)
                DrawTimeTests();
            if (manualB04 != null && survivalMenu)
                DrawB04Menu();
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
            GUILayout.BeginArea(new Rect(Mathf.Max(12, Screen.width - width - 12), 42, width,
                manualB04 != null ? 230 : 172), GUI.skin.box);
            if (manualB04 != null)
            {
                GUILayout.Label(LoadReadout(run.Combat.Movement.TimeSeconds));
                GUILayout.Label($"Корабли {run.LiveShips}   ·   Снаряды {run.Flights.Count}");
                GUILayout.Label(TimeLabel());
            }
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
            if (run.Survival != null && hudHidden)
            {
                DrawSurvival(null, null);
                return;
            }
            if (manualB04 != null && hudHidden)
                return;
            var firstPersonShip = ViewMode == MixedView.FirstPerson ? run.Piloted?.Motor : null;
            var selected = ViewMode == MixedView.Observer || run.Survival != null
                ? observer.Selected : run.Piloted != null ? views[run.Piloted.Index]?.Target : null;
            var target = SelectedParticipant(selected);
            string distance = target != null ? TargetDistanceLabel(
                ViewMode != MixedView.Observer && run.Piloted != null
                    ? run.Piloted.Motor.Snapshot.Kinematics.Position : ActiveCamera.transform.position,
                target.Motor.Snapshot.Kinematics.Position) : null;
            fleetHud?.Draw(views, ActiveCamera, selected, firstPersonShip, distance, Commands, ControlledShip);
            if (ViewMode != MixedView.Observer)
                DrawStick();
            if (run.Survival != null)
            {
                DrawCommandBox();
                DrawSurvival(target, distance);
                return;
            }
            if (!showPanel)
                return;

            if (manualB04 != null)
            {
                bool guiEnabled = GUI.enabled;
                GUI.enabled = guiEnabled && !survivalMenu && !pilotInput.Enabled;
                DrawB04Hud();
                GUI.enabled = guiEnabled;
                return;
            }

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
            GUILayout.Label($"Восстановится {quote.RestoredHull:N0} HP   ·   Стоимость {quote.Cost:N0}");
            GUI.enabled = canSelect && quote.Availability == RepairAvailability.Available;
            if (GUILayout.Button("Оплатить ремонт", GUILayout.ExpandWidth(false)))
                run.TryRepairBase(Guid.NewGuid(), requested);
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();

            GUILayout.Label($"Корпус после ремонта · {quote.TargetHull:N0} / {station.Stats.MaxHull:N0} HP");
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
            trial?.Dispose();
            trial = null;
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
            viewTargets.Clear();
            Destroy(baseView);
            Destroy(baseMaterial);
            baseView = null;
            baseMaterial = null;
            Destroy(weaponMesh);
            weaponMesh = null;
            run.Dispose();
        }

        private void OnEnable() => Application.wantsToQuit += ConfirmApplicationQuit;

        private void OnDisable()
        {
            Application.wantsToQuit -= ConfirmApplicationQuit;
            if (pilotInput != null)
                SetCapture(false);
        }

        private void OnDestroy()
        {
            pilotInput?.Dispose();
            ClearLane();
            Destroy(waveApproachMap);
            skybox?.Dispose();
        }
    }
}
