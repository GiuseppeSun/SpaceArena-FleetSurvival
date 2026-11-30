using System;
using System.Globalization;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using FleetSurvival.Presentation;
using UnityEngine;

namespace FleetSurvival.Combat
{
    public sealed partial class MixedArena
    {
        private enum SurvivalSection { None, Fleet, Shipyard, Equipment, Catalog, Base, Wave }
        private enum MenuAction { None, End, Restart, Exit, Inspect, EnterB04, LeaveB04 }

        private static readonly string[] SectionNames = { "", "Флот", "Верфь", "Оснащение", "Каталог", "База", "Волна" };
        private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");
        private static readonly Color PanelColor = new(0.035f, 0.061f, 0.092f, 0.96f);
        private static readonly Color BorderColor = new(0.14f, 0.25f, 0.32f, 0.95f);
        private static readonly Color ShieldColor = new(0.22f, 0.66f, 0.94f);
        private static readonly Color HullColor = new(0.29f, 0.73f, 0.49f);
        private static readonly Color WorkColor = new(0.35f, 0.81f, 0.82f);
        private static readonly Color CautionColor = new(1f, 0.78f, 0.42f);

        private static readonly (RunExpense Category, string Label, Color Color)[] ExpenseRows =
        {
            (RunExpense.FleetRights, "Права и открытие классов", ShieldColor),
            (RunExpense.Weapons, "Изготовление вооружения", CautionColor),
            (RunExpense.Modules, "Изготовление модулей", new Color(0.72f, 0.59f, 0.97f)),
            (RunExpense.BaseRepair, "Ремонт базы", HullColor),
            (RunExpense.Shipyard, "Улучшение верфи", WorkColor)
        };

        private SurvivalSection section;
        private MenuAction menuAction;
        private bool survivalMenu, survivalHelp, survivalDiagnostics, hudHidden, quitConfirmed;
        private bool resultsOpen, resultsShown;
        private WaveManifest notifiedWave;
        private double notificationUntil;
        private Vector2 yardScroll, baseScroll;
        private GUIStyle hudTitle, hudSmall, hudRight;
        private string survivalFps;
        private double fpsSampleAt;

        private bool SurvivalOverlayOpen => run?.Survival != null && (survivalMenu || !hudHidden && (section != SurvivalSection.None || resultsOpen || economyOpen));
        private static float HudScale => Mathf.Clamp(Screen.height / 900f, 0.85f, 1.6f);

        private readonly struct HudLayout
        {
            internal readonly Rect Top, Navigation, Station, Selection, Bottom, Main, Menu, Diagnostics, Help, Alert;

            internal HudLayout(float width, float height)
            {
                Top = new Rect(12, 12, width - 24, 62);
                Navigation = new Rect(12, 84, 190, 250);
                Station = new Rect(width - 260, 84, 248, 147);
                Selection = new Rect(12, height - 406, 230, 340);
                Bottom = new Rect(12, height - 54, width - 24, 42);
                Main = new Rect(212, 84, width - 482, height - 150);
                Menu = new Rect((width - 360) * 0.5f, (height - 253) * 0.5f, 360, 253);
                Diagnostics = new Rect(width - 260, 240, 248, 235);
                Help = new Rect(width - 460, height - 143, 448, 77);
                Alert = new Rect((width - 355) * 0.5f, 82, 355, 27);
            }
        }

        private static HudLayout CurrentHudLayout => new(Screen.width / HudScale, Screen.height / HudScale);

        private void ResetSurvivalHud()
        {
            section = SurvivalSection.None;
            menuAction = MenuAction.None;
            b04Page = B04MenuPage.Menu;
            survivalMenu = survivalHelp = survivalDiagnostics = hudHidden = quitConfirmed = false;
            economyOpen = false;
            ResetRosterHud();
            resultsOpen = resultsShown = false;
            notifiedWave = null;
            notificationUntil = 0;
            yardScroll = baseScroll = Vector2.zero;
            ResetWaveHud();
            survivalFps = "—";
            fpsSampleAt = 0;
        }

        private void ToggleSurvivalDiagnostics() => survivalDiagnostics = !survivalDiagnostics;

        private bool PointerOverSurvivalUi(Vector2 pointer)
        {
            if (BlockMenuInput())
                return true;
            if (run?.Survival == null)
                return manualB04 != null && OverB04Hud(pointer);
            if (resultsOpen && !hudHidden)
                return true;
            var layout = CurrentHudLayout;
            var gui = new Vector2(pointer.x, Screen.height - pointer.y) / HudScale;
            if (survivalDiagnostics && layout.Diagnostics.Contains(gui) || simulationTime.MemoryPause && MemoryAlertArea(layout).Contains(gui))
                return true;
            if (hudHidden)
                return false;
            return (economyOpen && EconomyArea(layout).Contains(gui)) || layout.Top.Contains(gui) || layout.Navigation.Contains(gui) || layout.Station.Contains(gui) ||
                layout.Bottom.Contains(gui) || PointerOverCommandUi(gui) || (section != SurvivalSection.None && SectionArea(layout).Contains(gui)) ||
                (survivalHelp && layout.Help.Contains(gui)) ||
                (SelectedParticipant(observer.Selected) != null && SelectionArea(layout).Contains(gui));
        }

        private MixedRun.Participant SelectedParticipant(CameraTarget target) =>
            target && viewTargets.TryGetValue(target, out var participant) && participant.Alive ? participant : null;

        internal static string TargetDistanceLabel(Vector3 origin, Vector3 center)
        {
            float metres = Vector3.Distance(origin, center);
            return metres < 1000f ? Math.Round(metres).ToString("0", Russian) + " м" :
                (metres / 1000f).ToString("F2", Russian) + " км";
        }

        private Rect SelectionArea(in HudLayout layout)
        {
            var area = layout.Selection;
            if (section != SurvivalSection.None)
                area.width = layout.Navigation.width;
            return area;
        }

        private Rect SectionArea(in HudLayout layout)
        {
            var area = layout.Main;
            switch (section)
            {
                case SurvivalSection.Fleet:
                    area.width = Mathf.Min(area.width, 770);
                    area.height = Mathf.Min(area.height, 610);
                    break;
                case SurvivalSection.Shipyard:
                case SurvivalSection.Base:
                    area.width = Mathf.Min(area.width, 690);
                    area.height = Mathf.Min(area.height, 485);
                    break;
                case SurvivalSection.Catalog:
                case SurvivalSection.Wave:
                    area.width = Mathf.Min(area.width, 850);
                    break;
            }
            return area;
        }

        private void DrawSurvival(MixedRun.Participant target, string distance)
        {
            hudTitle ??= new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, fontSize = 16 };
            hudSmall ??= new GUIStyle(GUI.skin.label) { wordWrap = true };
            hudRight ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleRight, wordWrap = false };
            if (survivalDiagnostics && Time.unscaledTimeAsDouble >= fpsSampleAt)
            {
                survivalFps = $"{1f / Mathf.Max(0.001f, Time.unscaledDeltaTime):F0}";
                fpsSampleAt = Time.unscaledTimeAsDouble + 0.35;
            }

            var matrix = GUI.matrix;
            GUI.matrix = matrix * Matrix4x4.Scale(new Vector3(HudScale, HudScale, 1));
            var layout = CurrentHudLayout;
            if (run.Survival.Summary.HasValue && !resultsShown)
            {
                resultsShown = resultsOpen = true;
            }
            bool enabled = GUI.enabled;
            if (hudHidden)
            {
                if (survivalDiagnostics)
                    DrawSurvivalDiagnostics(layout.Diagnostics);
                DrawMemoryAlert(layout);
                var hiddenAction = survivalMenu ? DrawSurvivalMenu(layout.Menu) : MenuAction.None;
                GUI.matrix = matrix;
                if (hiddenAction != MenuAction.None)
                    ApplyMenuAction(hiddenAction);
                return;
            }
            var station = run.DreadnoughtUnit.Motor.Snapshot;
            bool usable = enabled && !pilotInput.Enabled;
            GUI.enabled = usable && !survivalMenu && !resultsOpen && !contextShip.IsValid;
            bool openMenu = DrawSurvivalHeader(layout.Top);
            GUI.enabled &= !economyOpen;
            var next = DrawSurvivalNavigation(layout.Navigation);
            DrawStationSummary(layout.Station, station);
            if (target != null)
                DrawSelected(SelectionArea(layout), target, distance);
            bool start = DrawSurvivalFooter(layout.Bottom, out bool openResults);

            if (survivalHelp)
                DrawSurvivalHelp(layout.Help);
            if (survivalDiagnostics)
                DrawSurvivalDiagnostics(layout.Diagnostics);
            if (run.PilotBoundaryWarning || run.PilotAutopilot)
            {
                var color = GUI.contentColor;
                GUI.contentColor = CautionColor;
                GUI.Box(layout.Alert, run.PilotAutopilot ? "Автопилот возвращает корабль в арену" : "Граница арены ближе 2 000 м");
                GUI.contentColor = color;
            }

            if (section != SurvivalSection.None)
            {
                if (DrawSection(SectionArea(layout), station, usable && !survivalMenu && !resultsOpen, out bool startFromSection))
                    next = SurvivalSection.None;
                start |= startFromSection;
            }

            DrawWaveNotification(layout);
            if (economyOpen)
            {
                GUI.enabled = usable && !survivalMenu && !resultsOpen;
                DrawEconomy(EconomyArea(layout));
            }
            DrawCommandOverlay(usable && !survivalMenu && !resultsOpen && !economyOpen);
            DrawMemoryAlert(layout);
            GUI.enabled = usable;
            MenuAction apply = survivalMenu ? DrawSurvivalMenu(layout.Menu) :
                resultsOpen ? DrawRunResults(layout) : MenuAction.None;
            GUI.enabled = enabled;
            GUI.matrix = matrix;

            section = next;
            if (openMenu)
                OpenSurvivalMenu();
            if (openResults)
                resultsOpen = true;
            if (SurvivalOverlayOpen)
                SetCapture(false);
            if (start)
                run.StartBattle();
            if (apply != MenuAction.None)
                ApplyMenuAction(apply);
        }

        private bool DrawSurvivalHeader(Rect area)
        {
            BeginPanel(area);
            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical(GUILayout.Width(166));
            if (GUILayout.Button("Металлолом\n" + Scrap(run.Survival.Economy.Balance), GUILayout.Height(39)))
                economyOpen = !economyOpen;
            GUILayout.EndVertical();
            GUILayout.BeginVertical(GUILayout.Width(142));
            GUILayout.Label("Фаза");
            GUILayout.Label(run.Survival.Phase switch
            {
                RunPhase.Active => "Активный бой",
                RunPhase.Terminal => "Забег завершён",
                _ => "Подготовка"
            }, hudTitle);
            GUILayout.EndVertical();
            GUILayout.BeginVertical(GUILayout.Width(100));
            GUILayout.Label("Союзники");
            GUILayout.Label($"{run.AlliedShipCount}", hudTitle);
            GUILayout.EndVertical();
            GUILayout.FlexibleSpace();
            DrawTimeControls();
            GUILayout.Space(8);
            bool menu = GUILayout.Button("Меню", GUILayout.Width(80), GUILayout.Height(38));
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
            return menu;
        }

        private void DrawTimeControls()
        {
            GUILayout.BeginVertical(GUILayout.Width(365));
            var color = GUI.contentColor;
            if (simulationTime.MemoryPause || simulationTime.CpuLimited)
                GUI.contentColor = CautionColor;
            bool limited = !simulationTime.Paused && simulationTime.CpuLimited;
            GUILayout.Label(limited ? "Скорость симуляции ограничена производительностью" : string.Empty);
            GUI.contentColor = color;
            GUILayout.BeginHorizontal();
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && run.Allows(RunAction.ChangeTime);
            if (GUILayout.Button("−", GUILayout.Width(28)))
                simulationTime.ChangeSpeed(-1);
            if (GUILayout.Button("+", GUILayout.Width(28)))
                simulationTime.ChangeSpeed(1);
            if (GUILayout.Button(simulationTime.Paused ? "Возобновить" : "Пауза", GUILayout.Width(95)))
                ToggleTimePause();
            GUI.enabled = enabled;
            string requested = "×" + simulationTime.Requested.ToString("0.##", Russian);
            string status = simulationTime.Stopped ? "Забег завершён" :
                simulationTime.MemoryPause ? "Аварийная остановка" : simulationTime.TacticalPause ? "ПАУЗА" :
                limited ? $"Время: ×{(simulationTime.Measured ?? simulationTime.Effective).ToString("0.##", Russian)} / {requested}" :
                $"Время: {requested}";
            GUILayout.Label(status, GUILayout.Width(194));
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
        }

        private SurvivalSection DrawSurvivalNavigation(Rect area)
        {
            var next = section;
            BeginPanel(area);
            for (int i = 1; i < SectionNames.Length; i++)
            {
                var item = (SurvivalSection)i;
                if (GUILayout.Button((item == section ? "▸  " : "") + SectionNames[i], GUILayout.Height(32)))
                    next = item == section ? SurvivalSection.None : item;
                GUILayout.Space(3);
            }
            GUILayout.EndArea();
            return next;
        }

        private void DrawStationSummary(Rect area, in ShipSnapshot station)
        {
            BeginPanel(area);
            GUILayout.Label("Дредноут", hudTitle);
            var fractions = FleetHud.ResourceFractions(station);
            GUILayout.Label($"Щиты · {fractions.x:P0}");
            Bar(fractions.x, ShieldColor);
            GUILayout.Label($"Корпус · {fractions.y:P0}");
            Bar(fractions.y, HullColor);
            GUILayout.Label(station.Resources.LifeStatus == ShipLifeStatus.Alive ? "База действует" : "База уничтожена");
            GUILayout.EndArea();
        }

        private void DrawSelected(Rect area, MixedRun.Participant target, string distance)
        {
            var ship = target.Motor.Snapshot;
            var state = ship.Resources;
            string name = target.Stationary ? "Дредноут" : target.Class == ShipContactClass.Small ? "Истребитель" : "Фрегат";
            bool unarmed = target.Battery.Mounts.Length == 0;
            bool allied = ship.Side == ShipSide.Player;
            string task = target.WaveEntry?.State == WaveParticipantState.Approaching ? "Прибытие" :
                target.Ai?.Task == CombatTask.Engage ? "Атака" : "Защита базы";
            BeginPanel(area);
            GUILayout.Label($"{name}  #{ship.Id.Value}", hudTitle);
            string side = allied ? "Союзник" : "Противник";
            GUILayout.Label(unarmed ? $"{side} · без оружия" : side);
            GUILayout.Label($"Щиты · {state.Shield:N0} / {ship.Stats.MaxShield:N0} МДж", hudSmall);
            GUILayout.Label($"Корпус · {state.Hull:N0} / {ship.Stats.MaxHull:N0} HP", hudSmall);
            GUILayout.Label($"Энергия · {state.WeaponEnergyJoules / Laser.JoulesPerMegajoule:N0} / " +
                $"{ship.Stats.MaxWeaponEnergyJoules / Laser.JoulesPerMegajoule:N0} МДж", hudSmall);
            GUILayout.Label($"Скорость · {ship.Kinematics.LinearVelocity.magnitude:N1} м/с");
            if (FleetCommand.IsAlly(target))
            {
                var individual = Commands.Individual(target.Id);
                var general = Commands.General;
                bool manual = target == run.Piloted;
                bool protecting = !manual && target.Ai.Protecting;
                task = ExecutingTask(target);
                GUILayout.Label("Личный · " + OrderLabel(individual, general.HasValue ? "Общий приказ" : "Автономия"), hudSmall);
                GUILayout.Label("Общий · " + OrderLabel(general, "Автономная защита"), hudSmall);
                GUILayout.Label("Задача · " + task, hudSmall);
                GUILayout.Label("Защита · " + (protecting ? "Отступление" : "—"), hudSmall);
                GUILayout.Label(manual ? "Ручное управление" : "Автопилот");
            }
            else
                GUILayout.Label(task);
            GUILayout.Label($"Дистанция · {distance}");
            GUILayout.EndArea();
        }

        private bool DrawSurvivalFooter(Rect area, out bool openResults)
        {
            openResults = false;
            BeginPanel(area);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Камера · " + (ViewMode switch
            {
                MixedView.FirstPerson => "от первого лица",
                MixedView.ThirdPerson => "от третьего лица",
                _ => "наблюдатель"
            }), GUILayout.Width(182));
            if (run.Piloted != null)
                GUILayout.Label($"Пилот · #{ControlledShip.Value}", GUILayout.Width(95));
            GUILayout.Label($"{run.Combat.Movement.TimeSeconds:F1} игр. с", GUILayout.Width(118));
            GUILayout.FlexibleSpace();
            bool start = false;
            if (diagnosticWave != null)
                GUILayout.Label("Диагностический предпросмотр");
            else if (run.Survival.Phase == RunPhase.Preparation)
            {
                var wave = run.Survival.Wave;
                GUILayout.Label($"Волна {wave.Number}/{wave.WaveCount}", GUILayout.Width(112));
                bool enabled = GUI.enabled;
                GUI.enabled = enabled && run.Allows(RunAction.StartBattle);
                start = GUILayout.Button("Начать волну", GUILayout.Width(139));
                GUI.enabled = enabled;
            }
            else if (run.Survival.Phase == RunPhase.Active)
            {
                var battle = run.Survival.Battle;
                GUILayout.BeginVertical(GUILayout.Width(222));
                GUILayout.Label(battle.Manifest == null ? $"Диагностический бой · {battle.Remaining}/{battle.Total}" :
                    $"Волна {battle.Manifest.Number}/{battle.Manifest.WaveCount}  ·  Противники {battle.Remaining}/{battle.Total}");
                Bar(battle.Progress, WorkColor);
                GUILayout.EndVertical();
            }
            else
            {
                GUILayout.Label(EndTitle(run.Survival.End));
                openResults = GUILayout.Button("Итоги забега", GUILayout.Width(123));
            }
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("F6 · Диагностика", GUILayout.Width(132)))
                ToggleSurvivalDiagnostics();
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
            return start;
        }

        private bool DrawSection(Rect area, in ShipSnapshot station, bool canInteract, out bool start)
        {
            start = false;
            BeginPanel(area, 14);
            GUILayout.BeginHorizontal();
            GUILayout.Label(SectionNames[(int)section], hudTitle);
            GUILayout.FlexibleSpace();
            bool close = GUILayout.Button("Закрыть", GUILayout.Width(84));
            GUILayout.EndHorizontal();
            GUILayout.EndArea();

            var content = new Rect(area.x + 14, area.y + 47, area.width - 28, area.height - 61);
            switch (section)
            {
                case SurvivalSection.Fleet:
                    DrawFleetCommand(new Rect(content.x, content.y, content.width, 58));
                    content.yMin += 67;
                    var rights = new Rect(content.x, content.y, content.width, 244);
                    fleetRightsHud.Draw(run, rights, canInteract && !contextShip.IsValid);
                    content.yMin = rights.yMax + 6;
                    DrawAlliedRoster(content, canInteract && !contextShip.IsValid);
                    close |= choosingGeneralTarget;
                    break;
                case SurvivalSection.Shipyard: DrawShipyard(content); break;
                case SurvivalSection.Equipment: loadoutHud.Draw(run, content, canInteract); break;
                case SurvivalSection.Catalog: equipmentHud.Draw(run.Equipment, content, canInteract); break;
                case SurvivalSection.Base: DrawStationDetail(content, station); break;
                case SurvivalSection.Wave: start = DrawWavePreview(content); break;
            }
            return close;
        }

        private void DrawShipyard(Rect area)
        {
            var yard = run.Shipyard;
            GUILayout.BeginArea(area);
            yardScroll = GUILayout.BeginScrollView(yardScroll);
            bool enabled = GUI.enabled;
            foreach (var (id, name) in run.FleetRights.Hulls)
            {
                var line = yard.Read(id);
                GUILayout.BeginVertical(GUI.skin.box);
                GUILayout.BeginHorizontal();
                GUILayout.Label(name, hudTitle);
                GUILayout.FlexibleSpace();
                GUILayout.Label(line.State switch
                {
                    LineState.Locked => "Корпус не разблокирован",
                    LineState.Waiting => "Ожидание потребности",
                    LineState.Building => "Строительство",
                    LineState.Ready => "Готов к выпуску",
                    LineState.Blocked => "Корабль готов. Выход занят",
                    LineState.Stopped => "Линия остановлена",
                    _ => "Забег завершён"
                }, hudRight, GUILayout.Width(251));
                GUILayout.EndHorizontal();
                Bar((float)line.Progress, WorkColor);
                GUILayout.Label($"Прогресс {line.Progress:P0}   ·   До готовности {line.Remaining:F1} с   ·   Полный цикл {line.Cycle:G} с");
                GUILayout.Label($"Ожидают строительства · {line.Fleet.Deficit:N0}");
                GUI.enabled = enabled && yard.CanOperate && line.Fleet.Unlocked;
                if (GUILayout.Button(line.Enabled ? "Остановить линию" : "Возобновить линию", GUILayout.Width(170)))
                    yard.SetEnabled(id, !line.Enabled);
                GUI.enabled = enabled;
                GUILayout.EndVertical();
                GUILayout.Space(7);
            }

            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label("Производительность верфи", hudTitle);
            GUILayout.Label($"{yard.Multiplier:P0}   ·   Стоимость улучшения {yard.UpgradeCost:N0}");
            if (yard.Upgraded)
                GUILayout.Label("Улучшение приобретено");
            else
            {
                bool affordable = run.Survival.Economy.Balance >= yard.UpgradeCost;
                GUI.enabled = enabled && yard.CanOperate && affordable;
                if (GUILayout.Button("Улучшить верфь", GUILayout.Width(170)))
                    yard.TryUpgrade(Guid.NewGuid());
                GUI.enabled = enabled;
                if (!yard.CanOperate)
                    GUILayout.Label("Забег завершён");
                else if (!affordable)
                    GUILayout.Label("Недостаточно металлолома");
            }
            GUILayout.EndVertical();
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawStationDetail(Rect area, in ShipSnapshot station)
        {
            var stats = station.Stats;
            var current = station.Resources;
            var mounts = run.DreadnoughtUnit.Battery;
            GUILayout.BeginArea(area);
            baseScroll = GUILayout.BeginScrollView(baseScroll);
            GUILayout.Label(current.LifeStatus == ShipLifeStatus.Alive ? "Дредноут действует" : "Дредноут уничтожен", hudTitle);
            var fractions = FleetHud.ResourceFractions(station);
            GUILayout.Label($"Щиты · {current.Shield:N0} / {stats.MaxShield:N0} МДж");
            Bar(fractions.x, ShieldColor);
            GUILayout.Label($"Корпус · {current.Hull:N0} / {stats.MaxHull:N0} HP");
            Bar(fractions.y, HullColor);
            GUILayout.Label($"Оружейная энергия · {current.WeaponEnergyJoules / Laser.JoulesPerMegajoule:N0} / " +
                $"{stats.MaxWeaponEnergyJoules / Laser.JoulesPerMegajoule:N0} МДж");
            GUILayout.Label($"Восстановление щитов · {stats.ShieldRecoveryPerSecond:N0} МДж/с   ·   Задержка {stats.ShieldRecoveryDelaySeconds:G} с");
            GUILayout.Label($"Генерация оружейной энергии · {stats.WeaponEnergyRecoveryPerSecond / Laser.JoulesPerMegajoule:N0} МВт");
            var size = Dreadnought.Size;
            GUILayout.Label($"Габариты · {size.z:G}×{size.x:G}×{size.y:G} м");
            GUILayout.Label($"Турели · {mounts.InstallationCount}   ·   Орудия · {mounts.Mounts.Length}");
            GUILayout.Space(12);
            GUILayout.Label("Ремонт корпуса", hudTitle);
            DrawBaseRepair(station);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawSurvivalHelp(Rect area)
        {
            BeginPanel(area);
            GUILayout.Label(ViewMode == MixedView.Observer
                ? "ЛКМ / рамка — выделение · ПКМ — меню / вращение · Tab / F — наблюдение · J — пилот"
                : "WASD / RF / QE — полёт · X — тормоз · ЛКМ — огонь · Esc — обзор");
            GUILayout.Label("F4 — камера · Space — пауза · ↑ / ↓ — скорость");
            GUILayout.Label("PgUp / PgDn — смена пилота · F6 — диагностика · F10 — HUD");
            GUILayout.EndArea();
        }

        private void DrawSurvivalDiagnostics(Rect area)
        {
            BeginPanel(area);
            GUILayout.Label("Диагностика", hudTitle);
            GUILayout.Label($"{survivalFps} FPS   ·   шаг {lastTickMs:F2} мс");
            GUILayout.Label($"Орудия {run.GunCount} · выстрелы {run.Flights.Created}");
            GUILayout.Label($"Снаряды в полёте {run.Flights.Count} · попадания {run.Hits}");
            GUILayout.Label($"Перехваты {run.Blocks} · потери {run.Destroyed}");
            var economy = run.Survival.Economy;
            GUILayout.Label($"Награда за цель · {economy.LastKillReward?.ToString("N0") ?? "—"}");
            GUILayout.Label($"Бонус боя · {economy.LastCompletionReward?.ToString("N0") ?? "—"}");
            var rules = BattleRatingCalculator.Stock;
            foreach (var (id, name) in run.FleetRights.Hulls)
            {
                var preset = run.Loadouts.ReadConfirmed(id);
                double nominal = id == MixedShipProfile.LaserFighter.Configuration.Hull.Id
                    ? rules.NominalLight : rules.NominalHeavy;
                GUILayout.Label($"{name} BR · {preset?.Rating.Actual.ToString("N2") ?? "—"} / {nominal:N2}");
            }
            GUILayout.EndArea();
        }

        private static string Scrap(System.Numerics.BigInteger value) => value.ToString("N0", Russian) + " МЛ";

        private static string GameClock(double seconds)
        {
            var elapsed = TimeSpan.FromSeconds(Math.Floor(seconds));
            return elapsed.TotalHours >= 1
                ? $"{(int)elapsed.TotalHours:D2}:{elapsed.Minutes:D2}:{elapsed.Seconds:D2}"
                : $"{elapsed.Minutes:D2}:{elapsed.Seconds:D2}";
        }

        private static string EndTitle(RunEnd end) => end switch
        {
            RunEnd.Victory => "ПОБЕДА",
            RunEnd.Defeat => "ПОРАЖЕНИЕ",
            _ => "ЗАБЕГ ЗАВЕРШЁН"
        };

        private void StatRow(string label, string value)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label);
            GUILayout.Label(value, hudRight);
            GUILayout.EndHorizontal();
        }

        private void DrawWaveNotification(in HudLayout layout)
        {
            var survival = run.Survival;
            if (survival.Phase == RunPhase.Terminal || survival.LastCompletion is not { } completion)
                return;

            double now = Time.unscaledTimeAsDouble;
            if (notifiedWave != completion.Manifest)
            {
                notifiedWave = completion.Manifest;
                notificationUntil = now + 12;
            }
            if (now >= notificationUntil)
                return;

            var area = new Rect(layout.Station.x, layout.Diagnostics.yMax + 8, layout.Station.width, 180);
            BeginPanel(area);
            GUILayout.Label($"Волна {completion.Manifest.Number} завершена", hudTitle);
            StatRow("Уничтожено", completion.Manifest.Count.ToString("N0", Russian));
            StatRow("За уничтожение", Scrap(completion.KillReward));
            StatRow("Бонус", Scrap(completion.Bonus));
            StatRow("Всего", Scrap(completion.KillReward + completion.Bonus));
            var next = survival.Wave;
            GUILayout.Label($"Далее · волна {next.Number}, {Br(next.TargetBr)}", hudSmall);
            GUILayout.EndArea();
        }

        private MenuAction DrawRunResults(in HudLayout layout)
        {
            var survival = run.Survival;
            var result = survival.Summary.Value;
            FillRect(new Rect(0, 0, Screen.width / HudScale, Screen.height / HudScale), new Color(0, 0, 0, 0.48f));
            var area = new Rect(layout.Menu.center.x - 205, layout.Menu.center.y - 161, 410, 322);
            BeginPanel(area, 14);
            GUILayout.Label(EndTitle(survival.End), hudTitle);
            GUILayout.Space(8);
            StatRow("Пройдено волн", $"{result.CompletedWaves} / {survival.WaveCount}");
            StatRow("Игровое время", GameClock(result.Seconds));
            StatRow("Уничтожено противников", result.EnemiesDestroyed.ToString("N0", Russian));
            StatRow("Потеряно союзных кораблей", result.AlliedLosses.ToString("N0", Russian));
            StatRow("Заработано металлолома", Scrap(result.EarnedScrap));
            StatRow("Корпус дредноута", $"{result.BaseHull.ToString("N0", Russian)} HP");
            GUILayout.Space(10);
            var apply = GUILayout.Button("Осмотреть поле боя", GUILayout.Height(31))
                ? MenuAction.Inspect : MenuAction.None;
            if (GUILayout.Button("Начать новый забег", GUILayout.Height(31)))
                apply = MenuAction.Restart;
            if (GUILayout.Button("Выйти из игры", GUILayout.Height(31)))
                apply = MenuAction.Exit;
            GUILayout.EndArea();
            return apply;
        }

        private MenuAction DrawSurvivalMenu(Rect area)
        {
            if (b04Page == B04MenuPage.Setup)
                return DrawB04Setup();
            if (b04Page == B04MenuPage.Confirm)
                return DrawB04Confirmation();
            DrawMenuShade();
            BeginPanel(area, 14);
            GUILayout.Label("Меню забега", hudTitle);
            var apply = MenuAction.None;
            if (menuAction == MenuAction.None)
            {
                if (GUILayout.Button("Продолжить", GUILayout.Height(31)))
                    CloseArenaMenu();
                if (GUILayout.Button("Тестовая арена B04", GUILayout.Height(31)))
                    ShowB04Page(B04MenuPage.Setup);
                bool enabled = GUI.enabled;
                GUI.enabled = enabled && run.Allows(RunAction.EndRun);
                if (GUILayout.Button("Завершить забег", GUILayout.Height(31)))
                    menuAction = MenuAction.End;
                GUI.enabled = enabled;
                if (!run.Allows(RunAction.EndRun))
                    GUILayout.Label("Забег уже завершён", hudSmall);
                if (GUILayout.Button("Новый забег", GUILayout.Height(31)))
                    apply = run.Allows(RunAction.NewRun) ? MenuAction.Restart : RequestMenuAction(MenuAction.Restart);
                if (GUILayout.Button("Выход из игры", GUILayout.Height(31)))
                    apply = run.Allows(RunAction.NewRun) ? MenuAction.Exit : RequestMenuAction(MenuAction.Exit);
            }
            else
            {
                GUILayout.Label(menuAction switch
                {
                    MenuAction.End => "Завершить текущий забег?",
                    MenuAction.Restart => "Начать новый забег? Текущий прогресс будет потерян.",
                    _ => "Выйти из игры? Текущий забег не будет сохранён. Весь достигнутый прогресс будет потерян"
                }, hudSmall);
                if (GUILayout.Button("Подтвердить", GUILayout.Height(32)))
                    apply = menuAction;
                if (GUILayout.Button("Отмена", GUILayout.Height(32)))
                    menuAction = MenuAction.None;
            }
            GUILayout.EndArea();
            return apply;
        }

        private void ApplyMenuAction(MenuAction action)
        {
            CloseArenaMenu();
            switch (action)
            {
                case MenuAction.Inspect:
                    resultsOpen = false;
                    section = SurvivalSection.None;
                    break;
                case MenuAction.End:
                    if (run.EndRun())
                        SetView(MixedView.Observer);
                    break;
                case MenuAction.Restart:
                    if (run.Allows(RunAction.EndRun))
                        run.EndRun();
                    if (run.Allows(RunAction.NewRun))
                        ResetLane(MixedLane.Survival);
                    break;
                case MenuAction.EnterB04:
                    if (b04Settings.TryBuild(out var configuration))
                        EnterB04(configuration);
                    break;
                case MenuAction.LeaveB04:
                    LeaveB04();
                    break;
                case MenuAction.Exit:
                    quitConfirmed = true;
                    Application.Quit();
                    break;
            }
        }

        private static void BeginPanel(Rect area, float padding = 9)
        {
            FillRect(area, BorderColor);
            FillRect(new Rect(area.x + 1, area.y + 1, area.width - 2, area.height - 2), PanelColor);
            GUILayout.BeginArea(new Rect(area.x + padding, area.y + padding,
                area.width - padding * 2, area.height - padding * 2));
        }

        private static void Bar(float progress, Color color)
        {
            var area = GUILayoutUtility.GetRect(0, 7, GUILayout.ExpandWidth(true));
            FillRect(area, new Color(0.10f, 0.16f, 0.20f));
            if (progress > 0)
            {
                area.width *= Mathf.Clamp01(progress);
                FillRect(area, color);
            }
        }

        private static void FillRect(Rect area, Color color)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            var saved = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(area, Texture2D.whiteTexture);
            GUI.color = saved;
        }
    }
}
