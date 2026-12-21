using System;
using System.Collections.Generic;
using System.Globalization;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using FleetSurvival.MovementTestArena;
using FleetSurvival.Presentation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena : MonoBehaviour
    {
        private sealed class Entry
        {
            public readonly FleetHull Hull;
            public readonly ShipMotor Motor;
            public readonly CameraTarget View;
            public P3Battery Battery;
            public Renderer[] Models;
            public bool Marker;
            public bool HitPending;
            public (float ShieldF, float HullHP)? LastHit;

            public Entry(FleetHull hull, ShipMotor motor, CameraTarget view)
            {
                Hull = hull;
                Motor = motor;
                View = view;
            }
        }

        private static readonly Color[] Colours =
        {
            new(0.98f, 0.78f, 0.37f), new(0.51f, 0.84f, 1f), new(0.59f, 0.96f, 0.76f),
            new(0.86f, 0.71f, 1f), new(1f, 0.57f, 0.44f), new(0.48f, 0.79f, 0.89f), new(0.61f, 0.69f, 0.93f)
        };

        private readonly List<Entry> ships = new();
        private readonly List<Mesh> meshes = new();
        private CombatRun run;
        private Camera view;
        private ObserverCamera observer;
        private Material material;
        private int selected;
        private Quaternion? heading;
        private bool overview;
        private GUIStyle nameStyle;
        private string shieldDamage = "", hullDamage = "", energyCost = "";
        private string maxHull, maxShield, maxEnergy, resourceMessage;

        internal int ShipCount => ships.Count;

        internal void Initialize(Material unlit)
        {
            material = unlit;
            run = new CombatRun();
            BindCombatView();
            var eye = new GameObject("Hull observer");
            eye.transform.SetParent(transform, false);
            view = eye.AddComponent<Camera>();
            view.clearFlags = CameraClearFlags.SolidColor;
            view.backgroundColor = new Color(0.04f, 0.055f, 0.085f);
            view.nearClipPlane = 0.1f;
            view.farClipPlane = 30000;
            observer = eye.AddComponent<ObserverCamera>();
            observer.ExternalViewCommands = true;
            var args = Environment.GetCommandLineArgs();
            int demo = Array.IndexOf(args, "-fleet-b7-demo");
            int fireDemo = Array.IndexOf(args, "-fleet-b8-demo");
            int equipmentDemo = Array.IndexOf(args, "-fleet-b9-demo");
            int aiDemo = Array.IndexOf(args, "-fleet-c1-demo");
            int maneuverDemo = Array.IndexOf(args, "-fleet-c2-demo");
            int orderDemo = Array.IndexOf(args, "-fleet-c3-demo");
            int groupDemo = Array.IndexOf(args, "-fleet-c4-demo");
            int pilotDemo = Array.IndexOf(args, "-fleet-c5-demo");
            if (P3ManeuverBenchmark.TryStart(this, args))
                return;
            int d1 = Array.IndexOf(args, "-fleet-d1-demo");
            alphaGame = Array.IndexOf(args, "-fleet-e-demo") >= 0;
#if FS_ALPHA
            alphaGame |= Array.IndexOf(args, "-fleet-hulls") < 0;
#endif
            if (launchMode == 1 || Array.IndexOf(args, "-fleet-range") >= 0)
                StartRange();
            else if (Array.IndexOf(args, "-fleet-d-demo") >= 0 || alphaGame)
            {
                ResetFleet(workshopDemo: true);
                StartWorkshop();
                if (alphaGame) StartWaveDemo();
                if (Array.IndexOf(args, "-fleet-d-verify") >= 0) VerifyWorkshop();
            }
            else if (d1 >= 0)
            {
                string scenario = d1 + 1 < args.Length ? args[d1 + 1] : "reference";
                if (scenario == "mixed") StartPilotDemo("mixed");
                else ResetFleet();
                StartRatingDemo(scenario, Array.IndexOf(args, "-fleet-d1-verify") >= 0);
            }
            else if (pilotDemo >= 0)
            {
                StartPilotDemo(pilotDemo + 1 < args.Length ? args[pilotDemo + 1] : "flight");
                int screenshot = Array.IndexOf(args, "-fleet-c5-screenshot");
                if (screenshot >= 0 && screenshot + 1 < args.Length)
                    StartCoroutine(CaptureAiScreenshot(args[screenshot + 1]));
                int profile = Array.IndexOf(args, "-fleet-c5-visual-profile");
                if (profile >= 0 && profile + 1 < args.Length)
                    StartCoroutine(RecordPilotVisuals(args[profile + 1]));
                else if (currentPilotDemo == "mixed" && Array.IndexOf(args, "-fleet-c5-verify") >= 0)
                {
                    pilot.SetPaused(true);
                    StartCoroutine(VerifyPilotMixed());
                }
            }
            else if (groupDemo >= 0)
            {
                StartGroupDemo(groupDemo + 1 < args.Length ? args[groupDemo + 1] : "formation");
                int screenshot = Array.IndexOf(args, "-fleet-c4-screenshot");
                if (screenshot >= 0 && screenshot + 1 < args.Length)
                    StartCoroutine(CaptureAiScreenshot(args[screenshot + 1]));
            }
            else if (orderDemo >= 0)
            {
                StartOrderDemo(orderDemo + 1 < args.Length ? args[orderDemo + 1] : "queue");
                int screenshot = Array.IndexOf(args, "-fleet-c3-screenshot");
                if (screenshot >= 0 && screenshot + 1 < args.Length)
                    StartCoroutine(CaptureAiScreenshot(args[screenshot + 1]));
            }
            else if (maneuverDemo >= 0)
            {
                StartManeuverDemo(maneuverDemo + 1 < args.Length ? args[maneuverDemo + 1] : "attack-run");
                int screenshot = Array.IndexOf(args, "-fleet-c2-screenshot");
                if (screenshot >= 0 && screenshot + 1 < args.Length)
                    StartCoroutine(CaptureAiScreenshot(args[screenshot + 1]));
            }
            else if (aiDemo >= 0)
            {
                StartAiDemo(aiDemo + 1 < args.Length ? args[aiDemo + 1] : "targeting");
                int screenshot = Array.IndexOf(args, "-fleet-c1-screenshot");
                if (screenshot >= 0 && screenshot + 1 < args.Length)
                    StartCoroutine(CaptureAiScreenshot(args[screenshot + 1]));
            }
            else if (equipmentDemo >= 0)
                StartEquipmentDemo(equipmentDemo + 1 < args.Length && args[equipmentDemo + 1] == "mixed");
            else if (fireDemo >= 0)
                StartFireDemo(fireDemo + 1 < args.Length ? args[fireDemo + 1] : "pulse");
            else if (demo < 0)
                ResetFleet();
            else
                StartModuleDemo(demo + 1 < args.Length && args[demo + 1] == "surface");
            Debug.Log($"FS-P3-B7 hull diagnostic ready: {ships.Count} ships, 50 Hz.");
        }

        private void ResetFleet(bool ballistics = false, bool guided = false, bool modules = false, string aiDemo = null,
            P3ManeuverFixture[] maneuvers = null, bool workshopDemo = false)
        {
            DisposePilot();
            DisposeWeapons();
            showOrders = false;
            currentOrderDemo = null;
            showGroups = false;
            currentGroupDemo = null;
            showAi = showManeuvers = false;
            ResetBallisticsMarkers();
            ResetGuidedMarkers();
            ResetModuleMarkers();
            ResetFireMarkers();
            foreach (var ship in ships)
            {
                ship.View.gameObject.SetActive(false);
                Destroy(ship.View.gameObject);
            }
            ships.Clear();
            foreach (var mesh in meshes)
                Destroy(mesh);
            meshes.Clear();
            run.BeginNewRun();
            weaponRun = new P3WeaponRun(run, seed: diagnosticSeed);
            BindWeaponView();
            shieldDamage = hullDamage = energyCost = "";

            var hulls = SurvivalCatalog.Stock.FleetHulls.Ships;
            if (workshopDemo) hulls = new[] { hulls[0] };
            if (aiDemo == "concentration")
                hulls = ConcentrationHulls(hulls[0]);
            if (maneuvers != null)
            {
                var selectedHulls = new FleetHull[maneuvers.Length];
                for (int i = 0; i < maneuvers.Length; i++)
                    selectedHulls[i] = hulls[(int)maneuvers[i].Class];
                hulls = selectedHulls;
            }
            float totalWidth = 0;
            const float gap = 125;
            foreach (var hull in hulls)
                totalWidth += hull.Flight.Size.x + gap;
            float x = -(totalWidth - gap) * 0.5f;
            for (int i = 0; i < hulls.Count; i++)
            {
                var hull = hulls[i];
                var size = hull.Flight.Size;
                var position = new Vector3(x + size.x * 0.5f, 0, 900 - size.z * 0.5f);
                x += size.x + gap;
                var pose = new ShipKinematics(position, Quaternion.identity, Vector3.zero, Vector3.zero);
                if (ballistics)
                    pose = DiagnosticPose(i, pose);
                if (guided)
                    pose = GuidedPose(i, pose);
                if (modules)
                    pose = ModulePose(i);
                if (aiDemo != null)
                    pose = AiDemoPose(i, aiDemo);
                if (maneuvers != null)
                    pose = maneuvers[i].Pose;
                SpawnDiagnosticHull(hull, pose, maneuvers != null ? maneuvers[i].Side : aiDemo != null ?
                    AiDemoSide(i, aiDemo) : guided ? GuidedSide(i) : ballistics ? DiagnosticSide(i) :
                    modules && i == ModuleEnemy ? ShipSide.Enemy : ShipSide.Player);
            }
            Select(guided ? guidedShooter : ballistics ? diagnosticShooter : 0);
            if (ballistics)
                ArmBallisticsScenario();
            if (guided)
                ArmGuidedScenario();
            if (modules)
                ArmModuleScenario();
            Overview();
        }

        private Entry SpawnDiagnosticHull(FleetHull hull, in ShipKinematics pose, ShipSide side, ShipStats? initialStats = null)
        {
            var entry = CreateHull(run, hull, pose, side, initialStats);
            InitializeWeapons(entry);
            ships.Add(entry);
            if (show != null) FinishHull(entry);
            return entry;
        }

        private Entry CreateHull(CombatRun combat, FleetHull hull, in ShipKinematics pose, ShipSide side,
            ShipStats? initialStats, InstanceId restoredId = default)
        {
            var size = hull.Flight.Size;
            var motor = combat.AddShip(hull.Configuration, pose, side, effective: initialStats,
                fleetClass: hull.Class, restoredId: restoredId);
            var model = new GameObject(hull.Configuration.Hull.DisplayName);
            model.transform.SetParent(transform, false);
            model.transform.SetPositionAndRotation(pose.Position, pose.Orientation);
            Render(model.transform, Silhouette(size, hull.Class), Colours[(int)hull.Class]);
            AddBowMark(model.transform, size);
            foreach (var mount in hull.Installations)
                AddMark(model.transform, mount.Position, mount.Orientation, size.y * 0.12f,
                    mount.Kind == InstallationKind.Gimbal ? new Color(1f, 0.63f, 0.13f) : new Color(0.2f, 1f, 1f));
            var target = model.AddComponent<CameraTarget>();
            target.SetLocalBounds(new Bounds(Vector3.zero, size));
            return new Entry(hull, motor, target);
        }

        private void BindCombatView()
        {
            run.Damaged += RecordDamage;
            run.StepStarting += RequestFireHold;
            run.StepCompleted += ResolveMissedDamage;
        }

        private void BindWeaponView()
        {
            weaponRun.FlightFinished += RecordFlight;
            weaponRun.BeamApplied += RecordBeam;
            weaponRun.ActionChanged += RecordFireAction;
            if (material == null) return;
            weaponTrails = new GunTrails(transform, material, weaponRun.Flights);
            weaponRun.FlightsAdvanced += weaponTrails.Capture;
        }

        private void Select(int index)
        {
            if (ships.Count == 0)
                return;
            if (pilot != null && !pilot.Select(ships[index].Motor.Snapshot.Id))
                return;
            if (pilot == null)
            {
                if (weaponRun.Ai == null && index != selected && selected < ships.Count)
                    ships[selected].Battery.Piloted = false;
                weaponRun.CancelManual();
                var previous = ships[selected % ships.Count];
                if (weaponRun.Maneuvers == null || previous.Battery.Piloted)
                    previous.Motor.Command = default;
            }
            ResetWeaponPanel();
            selected = index;
            heading = null;
            resourceMessage = "";
            var profile = ships[index].Motor.Snapshot.Stats.P3Resources;
            maxHull = profile.MaxHullHP.ToString("G9");
            maxShield = profile.MaxShieldF.ToString("G9");
            maxEnergy = profile.MaxWeaponEnergyMJ.ToString("G9");
            if (pilot != null)
                return;
            observer.SetTarget(ships[selected].View);
            view.orthographic = false;
            observer.enabled = true;
            observer.FocusSelected();
            overview = false;
        }

        private void Overview()
        {
            if (pilot != null)
            {
                pilot.Tactical();
                return;
            }
            observer.enabled = false;
            view.orthographic = true;
            if (showGroups)
                FrameGroups();
            else if (showOrders)
                FrameOrders();
            else if (showManeuvers)
                FrameManeuvers();
            else if (armedGuidedShooter >= 0)
                FrameGuidedScenario();
            else if (scenarioShooter >= 0)
                FrameBallisticsScenario();
            else if (moduleScenario)
                view.transform.SetPositionAndRotation(new Vector3(-1180, 4800, 0),
                    Quaternion.LookRotation(Vector3.down, Vector3.forward));
            else if (weaponRun.Ai != null)
                FrameAiScenario();
            else
                view.transform.SetPositionAndRotation(new Vector3(0, 4200, -900),
                    Quaternion.LookRotation(new Vector3(0, -4200, 900), Vector3.forward));
            overview = true;
        }

        private void Update()
        {
            if (range) { UpdateRange(); return; }
            if (snapshotWrite?.IsCompleted == true) CompleteSnapshot();
            if (pendingLoad != null) LoadRequestedBattle();
            if (outfitting != null)
            {
                UpdateWorkshop();
                return;
            }
            if (ships.Count == 0)
                return;
            var keyboard = Keyboard.current;
            if (pilot != null)
                UpdatePilotInput(keyboard);
            else if (keyboard != null)
            {
                if (keyboard.rKey.wasPressedThisFrame && (!(showOrders || showGroups) || GUIUtility.keyboardControl == 0))
                    ResetDiagnosticScenario();
                if (keyboard.spaceKey.wasPressedThisFrame)
                    TogglePause();
                if (keyboard.tabKey.wasPressedThisFrame)
                    Select((selected + 1) % ships.Count);
                if (keyboard.fKey.wasPressedThisFrame)
                    Select(selected);
                if (keyboard.escapeKey.wasPressedThisFrame)
                    Overview();

                var motor = ships[selected].Motor;
                if (keyboard.hKey.wasPressedThisFrame && motor.Snapshot.Resources.LifeStatus == ShipLifeStatus.Alive)
                    heading = motor.Body.rotation * new Quaternion(0, 1, 0, 0);
                var manual = MovementArena.ReadCommand(keyboard);
                if (manual.Rotation != Vector3.zero)
                    heading = null;
                if (weaponRun.Ai == null || ships[selected].Battery.Piloted)
                    motor.Command = new MovementCommand(manual.Translation, manual.Rotation, manual.Brake, heading);
                else if (weaponRun.Maneuvers == null)
                    motor.Command = default;
            }

            run.AdvanceFrame(Time.unscaledDeltaTime);
            weaponTrails?.Render();
            foreach (var ship in ships)
            {
                var pose = ship.Motor.Snapshot.Kinematics;
                ship.View.transform.SetPositionAndRotation(pose.Position, pose.Orientation);
                if (ship.Motor.Snapshot.Resources.LifeStatus == ShipLifeStatus.Destroyed && ship.View.gameObject.activeSelf)
                    ship.View.gameObject.SetActive(false);
            }
            if (pilot != null)
                RenderPilotCamera();
            if (overview && !showManeuvers && !showOrders && !showGroups)
                view.orthographicSize = armedGuidedShooter >= 0 ? guidedOverviewSize
                    : moduleScenario ? Mathf.Max(1550, 3600 / view.aspect)
                    : weaponRun.Ai != null ? AiOverviewSize : Mathf.Max(1290, 1130 / view.aspect);
        }

        private void OnGUI()
        {
            if (range) { DrawRange(); return; }
            if (exitBlocked) { DrawExitFailure(); return; }
            if (outfitting != null)
            {
                if (options != null) DrawBattle();
                else DrawWorkshop();
                return;
            }
            if (ships.Count == 0)
                return;
            if (pilot is { InputActive: true })
            {
                DrawPilotHud();
                return;
            }
            GUILayout.BeginArea(new Rect(16, 16, Screen.width - 32, 52), GUI.skin.box);
            GUILayout.BeginHorizontal();
            if (pilot != null || weaponRun.Ai?.FleetGroups != null && ships.Count > 10)
            {
                var name = $"#{ships[selected].Motor.Snapshot.Id.Value} {ships[selected].View.Identifier}";
                int next = Cycle("Корабль", selected, ships.Count, name);
                if (next != selected)
                {
                    if (pilot != null)
                        SelectNextPilotCarrier();
                    else
                        Select(next);
                }
            }
            else
            {
                for (int i = 0; i < ships.Count; i++)
                {
                    GUI.color = Colours[(int)ships[i].Hull.Class];
                    var name = currentAiDemo == "concentration" && weaponRun.Ai != null
                        ? $"#{ships[i].Motor.Snapshot.Id.Value}" : ships[i].View.Identifier;
                    if (GUILayout.Button(name))
                        Select(i);
                }
            }
            GUI.color = Color.white;
            if (GUILayout.Button("Масштаб"))
                Overview();
            if (GUILayout.Button("Пилотирование"))
                OpenPilotPanel();
            if (GUILayout.Button(run.Movement.Paused ? "Продолжить" : "Пауза"))
                TogglePause();
            if (GUILayout.Button(showWeapons ? "Ресурсы" : "Вооружение"))
            {
                showGroups = false;
                showOrders = false;
                showManeuvers = false;
                showAi = false;
                showWeapons = !showWeapons;
                showBallistics = false;
                showGuided = false;
                showModules = false;
                showFire = false;
                showEquipment = false;
            }
            if (GUILayout.Button("Баллистика"))
            {
                showGroups = false;
                showOrders = false;
                showManeuvers = false;
                showAi = false;
                showBallistics = !showBallistics;
                showGuided = false;
                showModules = false;
                showFire = false;
                showEquipment = false;
            }
            if (GUILayout.Button(pilot == null ? "Ракеты / торпеды" : "Ракеты"))
            {
                showGroups = false;
                showOrders = false;
                showManeuvers = false;
                showAi = false;
                showGuided = !showGuided;
                showBallistics = false;
                showModules = false;
                showFire = false;
                showEquipment = false;
            }
            if (GUILayout.Button("ПРО / ремонт"))
            {
                showGroups = false;
                showOrders = false;
                showManeuvers = false;
                showAi = false;
                showModules = !showModules;
                showGuided = showBallistics = false;
                showFire = false;
                showEquipment = false;
            }
            if (GUILayout.Button("Лучи / серии"))
            {
                showGroups = false;
                showOrders = false;
                showManeuvers = false;
                showAi = false;
                showFire = !showFire;
                showGuided = showBallistics = showModules = showWeapons = false;
                showEquipment = false;
            }
            if (GUILayout.Button(pilot == null ? "Модульное оснащение" : "Модули"))
            {
                showGroups = false;
                showOrders = false;
                showManeuvers = false;
                showAi = false;
                showEquipment = !showEquipment;
                showFire = showGuided = showBallistics = showModules = showWeapons = false;
                if (showEquipment)
                    PauseDiagnostics();
            }
            if (GUILayout.Button("ИИ / цели"))
            {
                showGroups = false;
                showOrders = false;
                showManeuvers = false;
                showAi = !showAi;
                showEquipment = showFire = showGuided = showBallistics = showModules = showWeapons = false;
                if (showAi)
                    PauseDiagnostics();
            }
            if (GUILayout.Button("Манёвры"))
            {
                showGroups = false;
                showOrders = false;
                if (weaponRun.Maneuvers == null)
                    StartManeuverDemo("attack-run");
                else
                {
                    showManeuvers = !showManeuvers;
                    showAi = showEquipment = showModules = showFire = showWeapons = showBallistics = showGuided = false;
                }
            }
            if (GUILayout.Button("Приказы"))
            {
                showGroups = false;
                if (weaponRun.Maneuvers == null)
                    StartOrderDemo("queue");
                else
                {
                    showOrders = !showOrders;
                    showAi = showManeuvers = showEquipment = showModules = showFire = showWeapons = showBallistics = showGuided = false;
                    if (showOrders && pilot == null)
                        Overview();
                }
            }
            if (GUILayout.Button("Группы"))
                OpenGroups();
            bool reset = GUILayout.Button("Сброс");
            GUILayout.EndHorizontal();
            var ship = ships[selected];
            var pose = ship.Motor.Snapshot.Kinematics;
            var speed = Quaternion.Inverse(pose.Orientation) * pose.LinearVelocity;
            var size = ship.Hull.Flight.Size;
            GUILayout.Label($"{ship.View.Identifier}   {size.z:g} × {size.x:g} × {size.y:g} м   |   " +
                $"Вперёд {speed.z:F1}   Боком {speed.x:F1}   Вверх {speed.y:F1} м/с   |   " +
                $"{pose.AngularVelocity.magnitude * Mathf.Rad2Deg:F1}°/с   |   {run.Movement.TimeSeconds:F2} с" +
                (run.Movement.Paused ? "   Пауза" : ""));
            GUILayout.EndArea();
            if (reset)
            {
                ResetDiagnosticScenario();
                return;
            }

            if (ratingReport != null)
            {
                OnRatingGUI();
                if (showRating) return;
            }
            if (showGroups)
                DrawGroups();
            else if (showOrders)
                DrawOrders();
            else if (showManeuvers)
                DrawManeuvers();
            else if (showAi)
                DrawAi();
            else if (showEquipment)
                DrawEquipment();
            else if (showFire)
                DrawFire();
            else if (showModules)
                DrawModules();
            else if (showGuided)
                DrawGuided();
            else if (showBallistics)
                DrawBallistics();
            else if (showWeapons)
                DrawWeapons(ship);
            else
            {
                const float panelHeight = 236f;
                GUILayout.BeginArea(new Rect(16, Mathf.Max(82, Screen.height - panelHeight - 76),
                    Mathf.Min(650, Screen.width - 32), panelHeight), GUI.skin.box);
                DrawResources(ship);
                if (pilot == null)
                {
                    GUILayout.Label("I/K вперёд/назад, J/L вбок, U/O вниз/вверх, B тормоз, стрелки и Z/C поворот, H разворот на 180°");
                    GUILayout.Label("Tab выбрать, F следить, ПКМ и колесо орбита/зум, Esc общий масштаб, Space пауза, R сброс");
                }
                GUILayout.EndArea();
            }

            if (pilot != null)
            {
                DrawPilotPanel();
                if (pilot.Mode == P3CameraMode.TacticalObserver)
                    DrawPilotSelectionMarkers();
            }

            if (!overview)
                return;
            nameStyle ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter };
            for (int i = 0; i < ships.Count; i++)
            {
                var entry = ships[i];
                if (!entry.View.gameObject.activeSelf)
                    continue;
                var label = entry.View.transform.position + Vector3.forward * (entry.Hull.Flight.Size.z * 0.5f + 48f);
                var point = view.WorldToScreenPoint(label);
                GUI.color = Colours[(int)ships[i].Hull.Class];
                GUI.Label(new Rect(point.x - 56, Screen.height - point.y - 20, 112, 22), entry.View.Identifier, nameStyle);
            }
            GUI.color = Color.white;
            float scale = 250f * Screen.height / (2f * view.orthographicSize);
            float y = Screen.height - 44f;
            GUI.Label(new Rect(24, y - 25, 100, 25), "250 м");
            GUI.DrawTexture(new Rect(24, y, scale, 2), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(24, y - 3, 2, 8), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(24 + scale - 2, y - 3, 2, 8), Texture2D.whiteTexture);
        }

        private void DrawResources(Entry ship)
        {
            var snapshot = ship.Motor.Snapshot;
            var current = snapshot.Resources;
            var profile = snapshot.Stats.P3Resources;
            var id = snapshot.Id;
            bool alive = current.LifeStatus == ShipLifeStatus.Alive;
            GUILayout.Label($"Корпус {current.Hull:0.##}/{profile.MaxHullHP:0.##} HP" +
                $"   |   Щит {current.Shield:0.##}/{profile.MaxShieldF:0.##} Ф" +
                $"   |   +{profile.ShieldRecoveryFPerSecond:0.##} Ф/с" +
                $"   |   Задержка {run.ShieldDelayRemaining(id):0.00} с" + (alive ? "" : "   |   Уничтожен"));
            GUILayout.Label($"Оружейная энергия {snapshot.P3WeaponEnergyMJ:0.##}/{profile.MaxWeaponEnergyMJ:0.##} МДж" +
                $"   |   Генератор {profile.GeneratorPowerMW:0.##} МВт");
            GUILayout.Label(ship.HitPending ? "Попадание ожидает физического тика" : ship.LastHit is { } hit
                ? $"Последнее попадание   Щит {hit.ShieldF:0.##} Ф   Корпус {hit.HullHP:0.##} HP"
                : "Последнее попадание   —");

            GUI.enabled = alive;
            GUILayout.BeginHorizontal();
            shieldDamage = ResourceField("Урон по щиту, Ф", shieldDamage);
            hullDamage = ResourceField("Урон по корпусу, HP", hullDamage);
            GUI.enabled = alive && !ship.HitPending;
            if (GUILayout.Button("Нанести урон", GUILayout.ExpandWidth(false)))
            {
                if (TryNumber(shieldDamage, out float ds) && TryNumber(hullDamage, out float dh))
                    QueueDamage(ship, ds, dh);
                else
                    resourceMessage = "Введите два конечных неотрицательных значения урона.";
            }
            if (GUILayout.Button("Обнулить щит", GUILayout.ExpandWidth(false)))
                QueueDamage(ship, profile.MaxShieldF, 0f);
            GUILayout.EndHorizontal();

            GUI.enabled = alive;
            GUILayout.BeginHorizontal();
            energyCost = ResourceField("Расход, МДж", energyCost);
            if (GUILayout.Button("Списать энергию", GUILayout.ExpandWidth(false)))
                resourceMessage = TryNumber(energyCost, out double cost) && run.TrySpendP3Energy(id, cost)
                    ? $"Списано {cost:G} МДж" : "Нужна положительная стоимость в пределах текущего заряда.";
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            maxHull = ResourceField("Макс. HP", maxHull);
            maxShield = ResourceField("Макс. Ф", maxShield);
            maxEnergy = ResourceField("Макс. МДж", maxEnergy);
            if (GUILayout.Button("Применить максимумы", GUILayout.ExpandWidth(false)))
                UpdateMaximums(id, profile);
            GUILayout.EndHorizontal();
            GUI.enabled = true;
            GUILayout.Label(resourceMessage);
        }

        private static string ResourceField(string label, string value)
        {
            GUILayout.Label(label, GUILayout.ExpandWidth(false));
            return GUILayout.TextField(value, 24, GUILayout.Width(84));
        }

        private static bool TryNumber(string input, out double value) =>
            double.TryParse(input, NumberStyles.Float, CultureInfo.CurrentCulture, out value) ||
            double.TryParse(input, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

        private static bool TryNumber(string input, out float value)
        {
            bool parsed = TryNumber(input, out double number);
            value = (float)number;
            return parsed && float.IsFinite(value) && number >= 0d && (number == 0d || value != 0f);
        }

        private void UpdateMaximums(InstanceId id, P3ResourceProfile profile)
        {
            resourceMessage = "Проверьте максимумы. Корпусу требуется положительное HP.";
            if (!TryNumber(maxHull, out float hp) || !TryNumber(maxShield, out float shield) ||
                !TryNumber(maxEnergy, out float energy))
                return;
            try
            {
                profile = weaponRun.Equipment.Read(id)?.Base.P3Resources ?? profile;
                if (run.TrySetP3Resources(id, profile.WithMaximums(hp, shield, energy)))
                    resourceMessage = "Максимумы применены.";
            }
            catch (ArgumentOutOfRangeException)
            {
                // Leave all three maxima and current resources intact on invalid input.
            }
        }

        private void QueueDamage(Entry ship, float shieldF, float hullHP)
        {
            ship.HitPending = run.QueueP3DiagnosticHit(ship.Motor.Snapshot.Id, shieldF, hullHP);
            resourceMessage = ship.HitPending ? "" : "Попадание отклонено.";
        }

        private void RecordDamage(CombatDamage damage)
        {
            var ship = ships.Find(entry => entry.Motor.Snapshot.Id == damage.After.Id);
            if (ship == null)
                return;
            ship.LastHit = (damage.ShieldLost, damage.HullLost);
            ship.HitPending = false;
        }

        private void ResolveMissedDamage()
        {
            foreach (var ship in ships)
            {
                if (!ship.HitPending)
                    continue;
                ship.HitPending = false;
                ship.LastHit = (0f, 0f);
            }
        }

        private static Vector2[] HullOutline(FleetHullClass hullClass)
        {
            // Different bow tapers retain the same X, Y and Z extents as the physical box.
            float bow = hullClass switch
            {
                FleetHullClass.F => 0.18f,
                FleetHullClass.D => 0.57f,
                FleetHullClass.C => 0.60f,
                FleetHullClass.U => 0.68f,
                FleetHullClass.O => 0.24f,
                FleetHullClass.E => 0.50f,
                _ => 0.46f
            };
            bool broadside = hullClass is FleetHullClass.O or FleetHullClass.A;
            float shoulder = hullClass switch
            {
                FleetHullClass.F => -.09f, FleetHullClass.D => .19f, FleetHullClass.C => .4f,
                FleetHullClass.U => .07f, FleetHullClass.O => .23f, FleetHullClass.E => .44f, _ => .34f
            };
            float aftShoulder = broadside ? -0.33f : -0.25f;
            return new Vector2[]
            {
                new(-0.4f, -0.5f), new(-0.5f, aftShoulder), new(-0.5f, shoulder), new(-bow * 0.5f, 0.5f),
                new(bow * 0.5f, 0.5f), new(0.5f, shoulder), new(0.5f, aftShoulder), new(0.4f, -0.5f)
            };
        }

        private Mesh Silhouette(Vector3 size, FleetHullClass hullClass)
        {
            var outline=HullOutline(hullClass);
            var vertices = new Vector3[16];
            var triangles = new List<int>();
            for (int i = 0; i < 8; i++)
            {
                var p = outline[i];
                vertices[i] = new Vector3(p.x * size.x, -size.y * 0.5f, p.y * size.z);
                vertices[i + 8] = new Vector3(p.x * size.x, size.y * 0.5f, p.y * size.z);
                int next = (i + 1) % 8;
                triangles.AddRange(new[] { i, next + 8, i + 8, i, next, next + 8 });
            }
            for (int i = 1; i < 7; i++)
                triangles.AddRange(new[] { 0, i + 1, i, 8, i + 8, i + 9 });
            var mesh = new Mesh { name = "Diagnostic hull", vertices = vertices, triangles = triangles.ToArray() };
            mesh.RecalculateNormals();
            meshes.Add(mesh);
            return mesh;
        }

        private void AddBowMark(Transform parent, Vector3 size)
        {
            var mark = new GameObject("Bow marker");
            mark.transform.SetParent(parent, false);
            mark.transform.localPosition = new Vector3(0, size.y * 0.502f, size.z * 0.17f);
            var mesh = new Mesh
            {
                name = "Bow direction",
                vertices = new[] { new Vector3(-size.x * 0.08f, 0, 0), new Vector3(0, 0, size.z * 0.10f),
                    new Vector3(size.x * 0.08f, 0, 0) },
                triangles = new[] { 0, 1, 2, 2, 1, 0 }
            };
            meshes.Add(mesh);
            Render(mark.transform, mesh, Color.white);
        }

        private void AddMark(Transform parent, Vector3 position, Quaternion rotation, float size, Color colour)
        {
            var mark = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var collider = mark.GetComponent<Collider>();
            collider.enabled = false;
            Destroy(collider);
            mark.transform.SetParent(parent, false);
            mark.transform.SetLocalPositionAndRotation(position, rotation);
            mark.transform.localScale = new Vector3(size, size, size * 2.5f);
            Paint(mark.GetComponent<MeshRenderer>(), colour);
        }

        private void Render(Transform parent, Mesh mesh, Color colour)
        {
            parent.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            Paint(parent.gameObject.AddComponent<MeshRenderer>(), colour);
        }

        private void Paint(MeshRenderer renderer, Color colour)
        {
            renderer.sharedMaterial = material;
            var properties = new MaterialPropertyBlock();
            properties.SetColor("_BaseColor", colour);
            renderer.SetPropertyBlock(properties);
        }

        private void OnDestroy()
        {
            Application.wantsToQuit -= SaveBeforeExit;
            ReleaseTheme();
            CompleteSnapshot();
            DisposePilot();
            DisposeWeapons();
            run?.Dispose();
            foreach (var mesh in meshes)
                Destroy(mesh);
        }
    }
}
