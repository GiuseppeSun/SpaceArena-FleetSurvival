using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private P3PreviewDraft previewDraft;
        private P3PreviewBattle previewBattle;
        private P3PreviewTemplate previewTemplate, readyTemplate;
        private P3PreviewGroup previewGroup;
        private int previewScenario = 1, previewLoad = 100, previewPage, previewMount, previewSlot, previewModule, previewRotation;
        private bool previewDiagnostics;
        private ShipSide previewSide = ShipSide.Player;
        private string previewMessage, previewGroupColor = "65DCC9";
        private Vector2 previewScroll, previewToolsScroll;
        private Vector2Int previewAnchor;
        private double previewTickMilliseconds, previewTempo, previewFps;
        private double previewUnadmittedSeconds;
        private const int PreviewMaximumQueuedSteps = 12;
        private const int PreviewMaximumStepsPerFrame = 4;
        private static readonly long PreviewFrameBudget = System.Diagnostics.Stopwatch.Frequency * 24 / 1000;
        private long previewPerformanceTime;
        private int previewPerformanceSamples;
        private int previewPerformanceTick;
        private double previewPerformanceWall;
        private string previewGroupNames;
        private readonly Dictionary<P3GroupId, string> previewGroupLabels = new();
        private readonly Dictionary<string, string> previewFields = new();
        private readonly Dictionary<InstanceId, int> previewEntryIndices = new();
        private (P3PreviewBattle Battle, P3PreviewResult Result, InstanceId Selection, int Living, bool InputActive) previewGuiState;
        private int previewPanelSteps;
        private readonly string[] previewStatusLines = new string[6];
        private int previewStatusFrame = -1;
        private InstanceId previewStatusCarrier;
        private static readonly string[] PreviewLoadLabels = { "12", "50", "100", "200" };
        private static readonly int[] PreviewLoads = { 12, 50, 100, 200 };
        private static readonly string[] PreviewTabs = { "Комплектация", "Группы и приказы", "Размещение" };
        private Rect PreviewDiagnosticRect => new(Screen.width - 450, 82, 432, Screen.height - 98);
        private Rect PreviewStatusRect => new(Screen.width - 450, Screen.height - 183, 432, 167);

        private void InitializePreview(string[] args)
        {
            observer.enabled = false;
            LoadPreviewRecipe();
            StartPreviewVerification(args);
        }

        private void LoadPreviewRecipe()
        {
            previewDraft = P3PreviewDraft.Scenario(previewScenario, previewLoad);
            previewTemplate = previewDraft.Templates.FirstOrDefault(item => item.Side == previewSide);
            previewGroup = previewDraft.Groups.FirstOrDefault(group => group.Side == previewSide);
            previewGroupColor = previewGroup == null ? "65DCC9" : ColorUtility.ToHtmlStringRGB(previewGroup.Color);
            previewMount = previewSlot = 0;
            previewMessage = null;
            previewFields.Clear();
        }

        private bool LaunchPreview()
        {
            if (!P3PreviewBattle.TryCreate(previewDraft, out var candidate, out previewMessage))
                return false;
            ClearPreviewBattle();
            previewBattle = candidate;
            run = candidate.Combat;
            run.Movement.MeasureStep = elapsed => { previewPerformanceTime += elapsed; previewPerformanceSamples++; };
            previewPerformanceTime = 0;
            previewPerformanceSamples = previewPerformanceTick = 0;
            previewPerformanceWall = Time.realtimeSinceStartupAsDouble;
            previewTickMilliseconds = previewTempo = previewFps = 0;
            previewUnadmittedSeconds = 0;
            weaponRun = candidate.Weapons;
            aiRating = candidate.Rating;
            diagnosticSeed = (ulong)candidate.Seed;
            weaponTrails = new GunTrails(transform, material, weaponRun.Flights);
            weaponRun.FlightsAdvanced += weaponTrails.Capture;
            foreach (var ship in candidate.Ships)
                DisplayPreviewShip(ship);
            RefreshPreviewGroupLabels();
            EnablePilot(candidate.Pilot);
            FramePreview();
            return true;
        }

        private void DisplayPreviewShip(P3PreviewShip ship)
        {
            Color side = ship.Template.Side == ShipSide.Player ? new Color(0.35f, 0.84f, 1f) : new Color(1f, 0.38f, 0.22f);
            var group = previewDraft.Groups.Find(item => item.Id == ship.Template.Group);
            var entry = DisplayHull(ship.Template.Hull, ship.Motor, ship.Template.Name,
                Color.Lerp(side, group?.Color ?? Colours[(int)ship.Template.Hull.Class], 0.30f));
            entry.Battery = ship.Battery;
            previewEntryIndices.Add(ship.Id, ships.Count - 1);
        }

        private void FramePreview()
        {
            pilot.Tactical();
            float radius = Mathf.Max(1800, ships.Max(item => item.Motor.Snapshot.Kinematics.Position.magnitude +
                item.Hull.Flight.Size.magnitude * 0.5f));
            var offset = new Vector3(0, 0.75f, -0.5f) * radius * 2.45f;
            view.farClipPlane = Mathf.Max(30000, radius * 5);
            view.transform.SetPositionAndRotation(offset, Quaternion.LookRotation(-offset));
        }

        private void ClearPreviewBattle()
        {
            if (previewBattle == null)
                return;
            DisposePilot();
            if (weaponTrails != null)
            {
                weaponRun.FlightsAdvanced -= weaponTrails.Capture;
                weaponTrails.Dispose();
                weaponTrails = null;
            }
            previewBattle.Dispose();
            previewBattle = null;
            foreach (var entry in ships)
            {
                entry.View.gameObject.SetActive(false);
                Destroy(entry.View.gameObject);
            }
            foreach (var mesh in meshes)
                Destroy(mesh);
            ships.Clear();
            previewEntryIndices.Clear();
            meshes.Clear();
            observer.SetTarget(null);
            observer.enabled = false;
            run = null;
            weaponRun = null;
            readyTemplate = null;
            selected = 0;
            showOrders = showGroups = previewDiagnostics = false;
            activeGroup = default;
            previewToolsScroll = Vector2.zero;
            previewPanelSteps = 0;
            previewGuiState = default;
            previewStatusFrame = -1;
        }

        private Entry PreviewSelection
        {
            get
            {
                var id = pilot?.SelectedCarrier ?? default;
                return previewBattle is { Result: P3PreviewResult.Running } &&
                    previewEntryIndices.TryGetValue(id, out int index) && run.TryGetLivingP3Target(id, out _)
                    ? ships[index] : null;
            }
        }

        private void StepFromPanel(int ticks)
        {
            if (previewBattle != null)
            {
                previewPanelSteps = ticks;
                PauseDiagnostics();
            }
            else
                StepGuided(ticks);
        }

        private void AdvancePreviewPanelSteps()
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int step = 0; step < PreviewMaximumStepsPerFrame && previewPanelSteps > 0 &&
                previewBattle.Result == P3PreviewResult.Running; step++)
            {
                StepGuided(1);
                previewPanelSteps--;
                if (System.Diagnostics.Stopwatch.GetTimestamp() - start >= PreviewFrameBudget)
                    break;
            }
        }

        private void AdvancePreviewFrame() =>
            previewUnadmittedSeconds += run.AdvanceBudgetedFrame(Time.unscaledDeltaTime, PreviewMaximumQueuedSteps,
                PreviewMaximumStepsPerFrame, PreviewFrameBudget);

        private void DrawPreview()
        {
            var state = (previewBattle, previewBattle?.Result ?? default, pilot?.SelectedCarrier ?? default,
                previewBattle == null ? 0 : previewBattle.Live[0] + previewBattle.Live[1], pilot?.InputActive ?? false);
            if (state != previewGuiState)
            {
                // A pointer press on the previous selection must not act on its replacement.
                GUIUtility.hotControl = 0;
                if (Event.current.type != EventType.Layout)
                    return;
                previewGuiState = state;
            }
            if (previewBattle == null)
                DrawPreviewSetup();
            else if (previewBattle.Result == P3PreviewResult.Running)
                DrawPreviewLive();
            else
                DrawPreviewResult();
        }

        private void DrawPreviewSetup()
        {
            GUILayout.BeginArea(new Rect(18, 14, Screen.width - 36, Screen.height - 28), GUI.skin.box);
            GUILayout.Label("FLEET SURVIVAL   /   COMBAT PREVIEW 0.1.1");
            GUILayout.BeginHorizontal();
            GUILayout.Label("Сценарий", GUILayout.Width(75));
            previewScenario = GUILayout.SelectionGrid(previewScenario, P3PreviewDraft.ScenarioNames, 3);
            if (previewScenario == 5)
                previewLoad = PreviewLoads[GUILayout.SelectionGrid(Array.IndexOf(PreviewLoads, previewLoad), PreviewLoadLabels, 2)];
            if (GUILayout.Button("Загрузить", GUILayout.Width(100)))
                LoadPreviewRecipe();
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label(PreviewComposition(), GUILayout.ExpandWidth(true));
            if (GUILayout.Button("Проверить расстановку", GUILayout.Width(174)))
                previewMessage = P3PreviewPlacement.TryPlan(previewDraft, (float)FleetSurvival.Ballistics.ContinuousContact.Arena,
                    out var plan, out var error) ? $"Готово к запуску · позиций {plan.Count} · seed {previewDraft.Seed}" : error;
            bool launch = GUILayout.Button("Начать бой", GUILayout.Width(132));
            if (GUILayout.Button("Выход", GUILayout.Width(70)))
                Application.Quit();
            GUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(previewMessage))
                GUILayout.Label(previewMessage, GUI.skin.box);
            int side = GUILayout.Toolbar(P3PreviewBattle.Side(previewSide), new[] { "Свой флот", "Противник" });
            if (side != P3PreviewBattle.Side(previewSide))
            {
                previewSide = side == 0 ? ShipSide.Player : ShipSide.Enemy;
                ChoosePreviewTemplate(previewDraft.Templates.FirstOrDefault(item => item.Side == previewSide));
                ChoosePreviewGroup(previewDraft.Groups.FirstOrDefault(item => item.Side == previewSide));
            }
            previewPage = GUILayout.Toolbar(previewPage, PreviewTabs);
            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical(GUI.skin.box, GUILayout.Width(Mathf.Min(285, Screen.width * 0.30f)));
            GUILayout.Label("Шаблоны флота");
            foreach (var item in previewDraft.Templates.Where(item => item.Side == previewSide).ToArray())
                if (GUILayout.Button($"{(item == previewTemplate ? "› " : "")}{item.Hull.Class} · {item.Name} ×{item.Count}"))
                    ChoosePreviewTemplate(item);
            int added = GUILayout.SelectionGrid(-1, Enum.GetNames(typeof(FleetHullClass)), 4);
            if (added >= 0)
                ChoosePreviewTemplate(previewDraft.Add(previewSide, (FleetHullClass)added));
            if (previewTemplate != null)
            {
                if (GUILayout.Button("Дублировать шаблон"))
                {
                    var copy = previewDraft.Add(previewSide, previewTemplate.Hull.Class);
                    copy.CopyKit(previewTemplate);
                    ChoosePreviewTemplate(copy);
                }
                if (GUILayout.Button("Удалить шаблон"))
                {
                    previewDraft.Remove(previewTemplate);
                    ChoosePreviewTemplate(previewDraft.Templates.FirstOrDefault(item => item.Side == previewSide));
                }
            }
            GUILayout.EndVertical();
            previewScroll = GUILayout.BeginScrollView(previewScroll);
            if (previewPage == 0 && previewTemplate != null)
                DrawPreviewKit(previewTemplate);
            else if (previewPage == 1)
                DrawPreviewGroups();
            else if (previewPage == 2)
                DrawPreviewPlacement();
            GUILayout.EndScrollView();
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
            if (launch)
                LaunchPreview();
        }

        private string PreviewComposition() =>
            $"Свой флот {previewDraft.Templates.Where(item => item.Side == ShipSide.Player).Sum(item => (long)item.Count)}  ·  " +
            $"противник {previewDraft.Templates.Where(item => item.Side == ShipSide.Enemy).Sum(item => (long)item.Count)}";

        private void ChoosePreviewTemplate(P3PreviewTemplate template)
        {
            if (previewTemplate == template) return;
            previewTemplate = template;
            previewMount = previewSlot = 0;
        }

        private void ChoosePreviewGroup(P3PreviewGroup group)
        {
            previewGroup = group;
            previewGroupColor = group == null ? "65DCC9" : ColorUtility.ToHtmlStringRGB(group.Color);
        }

        private void DrawPreviewKit(P3PreviewTemplate template)
        {
            string key = template.Id.Value;
            GUILayout.BeginHorizontal();
            GUILayout.Label("Название", GUILayout.Width(90));
            template.Name = GUILayout.TextField(template.Name, 45);
            template.Count = PreviewInteger(key + "/n", "Количество", template.Count, 0, 200);
            GUILayout.EndHorizontal();
            var profiles = SurvivalCatalog.Stock.AiProfiles.Profiles.Where(profile => profile.Allows(template.Hull.Class)).ToArray();
            int next = Cycle("Профиль ИИ", Mathf.Max(0, Array.FindIndex(profiles, profile => profile.Id == template.Profile.Id)),
                profiles.Length, template.Profile.Behavior == P3AiBehavior.AttackRun ? "Заходы на цель" : "Позиционный");
            if (profiles[next].Id != template.Profile.Id)
                template.Profile = profiles[next];
            bool overrideRange = GUILayout.Toggle(template.Profile.RangeOverride.HasValue, "Задать рабочую дистанцию ИИ");
            double? range = overrideRange ? PreviewNumber(key + "/range", "Дальность, м",
                (float)(template.Profile.RangeOverride ?? 1500), 1, 24000) : null;
            var calibres = template.Hull.Installations.Select(mount => mount.Calibre).Distinct().OrderBy(item => item).ToArray();
            int calibre = template.Profile.CalibreOverride.HasValue ? Array.IndexOf(calibres, template.Profile.CalibreOverride.Value) + 1 : 0;
            int nextCalibre = Cycle("Основной калибр", calibre, calibres.Length + 1, calibre == 0 ? "Крупнейший установленный" : calibres[calibre - 1].ToString());
            if (range != template.Profile.RangeOverride || nextCalibre != calibre)
                template.Profile = template.Profile.WithDiagnostics(template.Profile.Priorities.ToArray(),
                    nextCalibre == 0 ? null : calibres[nextCalibre - 1], range, template.Profile.Concentration);
            GUILayout.Label("Порог отхода и возврата · " +
                $"щит {template.Profile.Thresholds.ShieldExit:P0}/{template.Profile.Thresholds.ShieldReturn:P0} · " +
                $"энергия {template.Profile.Thresholds.EnergyExit:P0}/{template.Profile.Thresholds.EnergyReturn:P0}");
            GUILayout.Label($"Предварительный BR C1 · {template.PreliminaryRating:F0} · используется для концентрации огня");
            bool valid = template.TryStats(out var stats, out var grid, out var error);
            if (valid)
            {
                var res = stats.P3Resources;
                var speed = stats.Motion.Flight;
                GUILayout.Label($"Корпус {res.MaxHullHP:G5} HP · щит {res.MaxShieldF:G5} Ф · энергия {res.MaxWeaponEnergyMJ:G5} МДж");
                GUILayout.Label($"Щит +{stats.ShieldRecoveryPerSecond:G4} Ф/с · задержка {stats.ShieldRecoveryDelaySeconds:G4} с · " +
                    $"скорость +{speed.ForwardSpeed:G4}/↔{speed.LateralSpeed:G4}/−{speed.ReverseSpeed:G4} м/с · " +
                    $"генератор {res.GeneratorPowerWatts / 1e6:G4} МВт");
                GUILayout.Label($"Ускорение {speed.ForwardAcceleration:G4} м/с² · разгон до 90% {speed.TimeToNinetyPercent:G4} с · " +
                    $"угловая скорость {speed.MaxAngularSpeed:G4} рад/с · набор {speed.AngularRiseTime:G4} с");
                foreach (var effect in grid.Permanent)
                    GUILayout.Label($"Постоянный эффект · {effect.Original.Id} · {effect.Value:G5}");
            }
            else
                GUILayout.Label(error);
            DrawPreviewArmament(template, grid);
            DrawPreviewEquipment(template, grid);
        }

        private void DrawPreviewArmament(P3PreviewTemplate template, P3EquipmentGrid grid)
        {
            GUILayout.Label("Вооружение");
            if (template.Weapons.Length == 0) return;
            var mount = template.Hull.Installations[previewMount];
            int previous = previewMount;
            previewMount = Cycle("Установка", previewMount, template.Weapons.Length, $"{mount.Id} · {mount.Kind} · {mount.Calibre}");
            if (previewMount != previous) previewSlot = 0;
            mount = template.Hull.Installations[previewMount];
            var slots = template.Weapons[previewMount];
            previewSlot = Cycle("Место", previewSlot, slots.Length, $"{previewSlot + 1}/{slots.Length}");
            var installed = slots[previewSlot];
            GUILayout.Label(installed == null ? "Место свободно" : $"{installed.Name} · {installed.Family}" +
                (installed.Diagnostic ? " · предварительные параметры" : ""));
            if (installed != null && grid != null)
            {
                var stats = P3EquipmentStats.Weapon(installed, mount.Kind, installed.BaseStats, grid.Permanent);
                var pattern = stats.Pattern;
                bool continuous = pattern?.Mode == P3FireMode.Continuous;
                GUILayout.Label($"Дальность {stats.RangeMetres:G4} м · " +
                    $"{stats.ShotCostMJ:G4} {(continuous ? "МВт" : "МДж")} · " +
                    $"урон {stats.ShieldDamageF:G4} Ф / {stats.HullDamageHP:G4} HP{(continuous ? " в секунду" : "")}");
                GUILayout.Label(pattern is { } cycle
                    ? $"{cycle.Mode} · {cycle.Sequence} · интервал восстановления {cycle.CooldownSeconds:G4} с" +
                        (cycle.DurationSeconds > 0 ? $" · длительность {cycle.DurationSeconds:G4} с" : "") +
                        (cycle.Shots > 0 ? $" · {cycle.Shots} выстр. с интервалом {cycle.ShotIntervalSeconds:G4} с" : "") +
                        (cycle.BarrelIntervalSeconds > 0 ? $" · интервал стволов {cycle.BarrelIntervalSeconds:G4} с" : "")
                    : $"{stats.RoundsPerMinute:G4} выстр./мин · начальная скорость {stats.SpeedMetresPerSecond:G4} м/с");
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Снять с места")) slots[previewSlot] = null;
            if (GUILayout.Button("Освободить установку")) Array.Clear(slots, 0, slots.Length);
            if (installed != null && GUILayout.Button("Заполнить свободные места"))
                for (int i = 0; i < slots.Length; i++)
                    if (slots[i] == null) slots[i] = installed;
            GUILayout.EndHorizontal();
            var models = SurvivalCatalog.Stock.P3Weapons.Models.Where(model => P3WeaponModel.Fits(model.Calibre, mount.Calibre)).ToArray();
            for (int i = 0; i < models.Length; i += 3)
            {
                GUILayout.BeginHorizontal();
                foreach (var model in models.Skip(i).Take(3))
                {
                    GUI.enabled = template.CanEquip(previewMount, previewSlot, model);
                    if (GUILayout.Button($"{model.Name} · {model.Family}"))
                        slots[previewSlot] = model;
                    GUI.enabled = true;
                }
                GUILayout.EndHorizontal();
            }
        }

        private void DrawPreviewEquipment(P3PreviewTemplate template, P3EquipmentGrid grid)
        {
            GUILayout.Label("Оборудование B7 / B9");
            if (grid != null)
            {
                for (int y = grid.Size.y - 1; y >= 0; y--)
                {
                    GUILayout.BeginHorizontal();
                    for (int x = 0; x < grid.Size.x; x++)
                    {
                        var cell = new Vector2Int(x, y);
                        var occupant = grid.At(cell);
                        if (GUILayout.Button(occupant.IsValid ? occupant.Value.ToString() : cell == previewAnchor ? "+" : "·",
                            GUILayout.Width(26), GUILayout.Height(24)))
                            previewAnchor = cell;
                    }
                    GUILayout.EndHorizontal();
                }
                GUILayout.Label($"Занято клеток {grid.OccupiedCount}/{grid.Size.x * grid.Size.y} · соседей {grid.Neighbors.Count} · поправок {grid.Adjustments.Count}");
            }
            var modules = SurvivalCatalog.Stock.EquipmentModules.Models;
            previewModule = Cycle("Модуль", previewModule, modules.Count, modules[previewModule].Name);
            previewRotation = Cycle("Поворот", previewRotation, 4, $"{previewRotation * 90}°");
            GUILayout.BeginHorizontal();
            GUILayout.Label($"Якорь {previewAnchor.x}, {previewAnchor.y}");
            if (GUILayout.Button("Установить"))
            {
                template.Equipment.Add(new P3EquipmentPlacement(default, modules[previewModule], previewAnchor, previewRotation));
                if (!template.TryStats(out _, out _, out previewMessage))
                    template.Equipment.RemoveAt(template.Equipment.Count - 1);
            }
            GUILayout.EndHorizontal();
            int remove = -1;
            for (int i = 0; i < template.Equipment.Count; i++)
            {
                var placement = template.Equipment[i];
                GUILayout.BeginHorizontal();
                GUILayout.Label($"{i + 1} · {placement.Model.Name} · {placement.Anchor} · {placement.Rotation * 90}°");
                if (GUILayout.Button("Снять", GUILayout.Width(75)))
                    remove = i;
                GUILayout.EndHorizontal();
            }
            if (remove >= 0) template.Equipment.RemoveAt(remove);
        }

        private void DrawPreviewGroups()
        {
            var available = previewDraft.Groups.Where(item => item.Side == previewSide).ToArray();
            GUILayout.BeginHorizontal();
            foreach (var item in available)
                if (GUILayout.Button(item.Name)) ChoosePreviewGroup(item);
            if (GUILayout.Button("Создать группу"))
                ChoosePreviewGroup(previewDraft.AddGroup(previewSide, $"Группа {previewDraft.Groups.Count + 1}", new Color32(101, 220, 201, 255)));
            GUILayout.EndHorizontal();
            if (previewGroup != null)
            {
                var group = previewGroup;
                GUILayout.BeginHorizontal();
                group.Name = GUILayout.TextField(group.Name, 36);
                previewGroupColor = GUILayout.TextField(previewGroupColor, 6, GUILayout.Width(75));
                if (ColorUtility.TryParseHtmlString("#" + previewGroupColor, out var color))
                    group.Color = color;
                if (GUILayout.Button("Расформировать"))
                {
                    foreach (var template in previewDraft.Templates.Where(item => item.Group == group.Id)) template.Group = 0;
                    previewDraft.Groups.Remove(group);
                    ChoosePreviewGroup(null);
                }
                GUILayout.EndHorizontal();
                if (previewGroup != null)
                {
                    foreach (var template in previewDraft.Templates.Where(item => item.Side == previewSide))
                    {
                        GUILayout.BeginHorizontal();
                        bool belongs = GUILayout.Toggle(template.Group == group.Id, template.Name, GUILayout.Width(200));
                        if (belongs && template.Group != group.Id)
                        {
                            var former = previewDraft.Groups.Find(item => item.Id == template.Group);
                            if (former?.Flagship == template.Id) former.Flagship = default;
                            template.Group = group.Id;
                        }
                        else if (template.Group == group.Id)
                        {
                            template.Group = 0;
                            if (group.Flagship == template.Id) group.Flagship = default;
                        }
                        if (belongs && GUILayout.Button(group.Flagship == template.Id ? "Флагман ✓" : "Назначить флагманом", GUILayout.Width(164)))
                            group.Flagship = group.Flagship == template.Id ? default : template.Id;
                        int wanted = PreviewInteger($"g{group.Id}/{template.Id}", "Потребность", group.Demand.GetValueOrDefault(template.Id), 0, 200);
                        if (wanted > 0) group.Demand[template.Id] = wanted;
                        else group.Demand.Remove(template.Id);
                        GUILayout.EndHorizontal();
                    }
                    group.Order = DrawPreviewOrder("Начальный приказ группы", $"g{group.Id}", group.Order, group.Side);
                }
            }
            if (previewTemplate != null)
                previewTemplate.Order = DrawPreviewOrder($"Приказ шаблона {previewTemplate.Name}", previewTemplate.Id.Value,
                    previewTemplate.Order, previewTemplate.Side, previewTemplate.Id);
            if (previewSide == ShipSide.Player)
                previewDraft.PlayerOrder = DrawPreviewOrder("Начальный приказ своего флота", "player", previewDraft.PlayerOrder, previewSide);
            else
                previewDraft.EnemyOrder = DrawPreviewOrder("Начальный приказ противника", "enemy", previewDraft.EnemyOrder, previewSide);
        }

        private P3PreviewOrder DrawPreviewOrder(string label, string key, P3PreviewOrder order, ShipSide side, DefinitionId issuer = default)
        {
            GUILayout.Label(label);
            if (!GUILayout.Toggle(order.IsSpecified, "Задать приказ"))
                return default;
            var kind = (P3OrderKind)GUILayout.Toolbar((int)order.Kind, OrderLabels);
            if (kind == P3OrderKind.MoveTo)
            {
                GUILayout.BeginHorizontal();
                float x = PreviewNumber(key + "/x", "X", order.Point.x, -25000, 25000);
                float y = PreviewNumber(key + "/y", "Y", order.Point.y, -25000, 25000);
                float z = PreviewNumber(key + "/z", "Z", order.Point.z, -25000, 25000);
                GUILayout.EndHorizontal();
                return new P3PreviewOrder(kind, point: new Vector3(x, y, z));
            }
            if (kind == P3OrderKind.AttackEnemies) return new P3PreviewOrder(kind);
            var targets = previewDraft.Templates.Where(item => item.Id != issuer &&
                (kind == P3OrderKind.Follow || (item.Side == side) == (kind == P3OrderKind.Protect))).ToArray();
            if (targets.Length == 0)
            {
                GUILayout.Label("Добавьте подходящую цель.");
                return new P3PreviewOrder(kind);
            }
            int index = Mathf.Max(0, Array.FindIndex(targets, item => item.Id == order.Target));
            index = Cycle("Цель", index, targets.Length, targets[index].Name);
            return new P3PreviewOrder(kind, targets[index].Id);
        }

        private void DrawPreviewPlacement()
        {
            previewDraft.Seed = PreviewInteger("seed", "Seed", previewDraft.Seed, 0, int.MaxValue);
            previewDraft.Separation = PreviewNumber("gap", "Дистанция между построениями, м", previewDraft.Separation, 0, 50000);
            previewDraft.PlayerYaw = PreviewNumber("pyaw", "Курс своего флота, °", previewDraft.PlayerYaw, -360, 360);
            previewDraft.EnemyYaw = PreviewNumber("eyaw", "Курс противника, °", previewDraft.EnemyYaw, -360, 360);
            previewDraft.SpeedFraction = PreviewNumber("speed", "Доля продольной скорости 0–1", previewDraft.SpeedFraction, 0, 1);
            GUILayout.Label("Стартовые позиции рассчитываются по размерам корпусов, курсу и seed. Бой открывается на паузе.");
        }

        private void DrawPreviewLive()
        {
            if (pilot.InputActive)
            {
                DrawPilotHud();
                return;
            }
            GUILayout.BeginArea(new Rect(16, 16, Screen.width - 32, 54), GUI.skin.box);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(run.Movement.Paused ? "Продолжить · Space" : "Пауза · Space")) TogglePause();
            if (GUILayout.Button("Весь бой")) FramePreview();
            if (GUILayout.Button("Следующий · Tab")) SelectNextPilotCarrier();
            var entry = PreviewSelection;
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && entry != null && !pilot.PilotedCarrier.IsValid;
            if (GUILayout.Button("Наблюдать · F")) FollowPilotSelection();
            GUI.enabled = enabled && (pilot.PilotedCarrier.IsValid || entry?.Motor.Snapshot.Side == ShipSide.Player);
            if (GUILayout.Button(pilot.PilotedCarrier.IsValid ? "Вернуть ИИ · H" : "Пилотировать · H"))
                TogglePilotSelection();
            GUI.enabled = enabled;
            if (pilot.PilotedCarrier.IsValid && GUILayout.Button("Камера · V")) pilot.ToggleManualView();
            if (GUILayout.Button("Приказы")) { showOrders = !showOrders; showGroups = false; }
            if (GUILayout.Button("Группы")) { showGroups = !showGroups; showOrders = false; }
            if (GUILayout.Button("Диагностика")) previewDiagnostics = !previewDiagnostics;
            if (GUILayout.Button("Завершить")) { pilot.Tactical(); previewBattle.Stop(); }
            GUILayout.EndHorizontal();
            GUILayout.Label($"{(run.Movement.Paused ? "Пауза" : "Бой")}   ·   {pilot.Mode}   ·   {run.Movement.StepNumber * 0.02:F2} с   ·   " +
                $"свой флот {previewBattle.Live[0]}   /   противник {previewBattle.Live[1]}   ·   seed {previewBattle.Seed}");
            GUILayout.EndArea();
            if (pilot.Mode == P3CameraMode.TacticalObserver && !showOrders && !showGroups)
                DrawPreviewMarkers();
            if (showOrders) DrawOrders();
            if (showGroups) DrawGroups();
            if (previewDiagnostics) DrawPreviewDiagnostics();
            else if (!pilot.PilotedCarrier.IsValid) DrawPreviewStatus();
            if (pilot.PilotedCarrier.IsValid) DrawPilotHud();
        }

        private void DrawPreviewMarkers()
        {
            if (Event.current.type != EventType.Repaint) return;
            for (int i = 0; i < ships.Count; i++)
            {
                var entry = ships[i];
                if (!entry.View.isActiveAndEnabled || entry.Motor.Snapshot.Resources.LifeStatus != ShipLifeStatus.Alive) continue;
                var screen = view.WorldToScreenPoint(entry.View.Center);
                if (screen.z <= 0 || PointerOverPilotPanel(screen)) continue;
                GUI.color = entry.Motor.Snapshot.Side == ShipSide.Player
                    ? new Color(0.35f, 0.84f, 1f) : new Color(1f, 0.52f, 0.36f);
                bool selectedMarker = entry.Motor.Snapshot.Id == pilot.SelectedCarrier;
                float dot = selectedMarker ? 9 : 4;
                float y = Screen.height - screen.y;
                GUI.DrawTexture(new Rect(screen.x - dot / 2, y - dot / 2, dot, dot), Texture2D.whiteTexture);
                if (selectedMarker)
                    GUI.Label(new Rect(screen.x + 8, y - 10, 280, 23), AiName(entry.Motor.Snapshot.Id));
            }
            GUI.color = Color.white;
        }

        private void DrawPreviewStatus()
        {
            GUILayout.BeginArea(PreviewStatusRect, GUI.skin.box);
            var entry = PreviewSelection;
            if (entry == null)
            {
                GUILayout.Label("Нет выбранного живого корабля");
                GUILayout.EndArea();
                return;
            }
            var ship = entry.Motor.Snapshot;
            if (previewStatusFrame != Time.frameCount || previewStatusCarrier != ship.Id)
            {
                previewBattle.Ai.TryGetIntent(ship.Id, out var intent);
                var groupId = previewBattle.Groups.GroupOf(ship.Id);
                previewStatusLines[0] = $"{AiName(ship.Id)} · {entry.Hull.Class}";
                previewStatusLines[1] = $"Щит {ship.Resources.Shield:F0}/{ship.Stats.MaxShield:F0} Ф · корпус {ship.Resources.Hull:F0}/{ship.Stats.MaxHull:F0} HP";
                previewStatusLines[2] = $"Энергия {ship.P3WeaponEnergyMJ:F0}/{ship.Stats.P3Resources.MaxWeaponEnergyMJ:F0} МДж · {ship.Kinematics.LinearVelocity.magnitude:F1} м/с";
                previewStatusLines[3] = $"Группа {previewGroupLabels.GetValueOrDefault(groupId, "—")} · {intent.Mode} · {intent.Order.Kind}";
                previewStatusLines[4] = $"Цель {AiName(intent.Target)} · дальность {intent.WorkingRange:F0} м";
                previewStatusLines[5] = "Свои группы · " + previewGroupNames;
                previewStatusFrame = Time.frameCount;
                previewStatusCarrier = ship.Id;
            }
            foreach (string line in previewStatusLines)
                GUILayout.Label(line);
            GUILayout.Label("ЛКМ выбор · Esc тактика · F3 панели при захвате");
            GUILayout.EndArea();
        }

        private void DrawPreviewDiagnostics()
        {
            GUILayout.BeginArea(PreviewDiagnosticRect, GUI.skin.box);
            previewToolsScroll = GUILayout.BeginScrollView(previewToolsScroll);
            GUILayout.Label("Диагностика · воздействия учитываются в итогах");
            GUILayout.Label($"FPS {previewFps:F0} · тик {previewTickMilliseconds:F2} мс · темп {previewTempo:F2}× · живые {previewBattle.Live[0] + previewBattle.Live[1]}");
            GUILayout.Label($"Долг тиков {Math.Max(0, run.Movement.QueuedSeconds) * 1000:F0} мс · время сверх лимита очереди {previewUnadmittedSeconds:F3} с");
            GUILayout.Label($"Полёты {weaponRun.Flights.Count} · управляемые {weaponRun.Flights.GuidedCount} · перехваты {previewBattle.Intercepted}");
            var entry = PreviewSelection;
            if (entry != null)
                DrawPreviewCarrierDiagnostics(entry);
            else
                GUILayout.Label("Нет выбранного живого корабля");
            if (GUILayout.Button("1 тик")) StepFromPanel(1);
            var templates = previewDraft.Templates;
            int current = Mathf.Max(0, templates.IndexOf(readyTemplate));
            readyTemplate = templates[Cycle("Точное пополнение", current, templates.Count,
                $"{templates[current].Side} · {templates[current].Name} · {templates[current].Id}")];
            if (GUILayout.Button("Поступление готового корабля") &&
                previewBattle.TryReinforce(readyTemplate, out var ready, out _, out previewMessage))
                DisplayPreviewShip(ready);
            if (!string.IsNullOrEmpty(previewMessage)) GUILayout.Label(previewMessage);
            foreach (string entryLog in previewBattle.Interventions) GUILayout.Label(entryLog);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawPreviewCarrierDiagnostics(Entry entry)
        {
            var ship = entry.Motor.Snapshot;
            GUILayout.Label($"Выбран {AiName(ship.Id)} · тик {run.Movement.StepNumber}");
            previewBattle.Ai.TryGetIntent(ship.Id, out var intent);
            var snapshot = previewBattle.Ai.Capture(ship.Id);
            GUILayout.Label($"ИИ {intent.Profile} · {intent.Mode} · {snapshot?.RetreatReason} · цель {AiName(intent.Target)}");
            GUILayout.Label($"Дальность {intent.WorkingRange:F0} м · щит {ship.Resources.Shield:F1} · корпус {ship.Resources.Hull:F1} · энергия {ship.P3WeaponEnergyMJ:F1} МДж");
            if (weaponRun.Maneuvers.TryCapture(ship.Id, out var motion))
            {
                GUILayout.Label($"Мотор {(entry.Battery.Piloted ? "C5" : "C2")} · {motion.Mode} · {motion.Priority} · {motion.Reason}");
                GUILayout.Label($"Заход {motion.Phase} · орбита {motion.OrbitActive} · граница {motion.BoundaryActive} · угроза #{motion.Threat.Value}");
            }
            var group = previewBattle.Groups.Capture(previewBattle.Groups.GroupOf(ship.Id));
            if (group != null)
            {
                var slot = group.Slots.FirstOrDefault(item => item.Carrier == ship.Id);
                GUILayout.Label($"Слот {slot.Id} · флагман {AiName(group.Flagship)} · руководитель {AiName(group.Leader)} · лимит {group.SpeedLimit:F1} м/с");
            }
            foreach (var module in weaponRun.Equipment.Capture(ship.Id)?.Functional ?? Array.Empty<P3ModuleSnapshot>())
                GUILayout.Label($"{module.Model.Name} · заряды {module.Charges} · работа {module.Active} · ремонт {AiName(module.RepairTarget)}");
            if (snapshot != null)
                foreach (var target in snapshot.LocalTargets)
                    GUILayout.Label($"{target.Mount} · локальная цель {AiName(target.Target)}");
            foreach (var mount in entry.Battery.Mounts)
                GUILayout.Label($"{mount.Definition.Id} · {mount.EquippedCount}/{mount.Definition.Barrels} · {mount.AimStatus} · {(mount.Ready(run.Movement.StepNumber) ? "готова" : "ожидает")}");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Щит 12%") && run.TrySetDiagnosticP3Shield(ship.Id, ship.Stats.MaxShield * 0.12f))
                previewBattle.RecordIntervention($"Щит 12% · #{ship.Id.Value}");
            if (GUILayout.Button("Полный щит") && run.TrySetDiagnosticP3Shield(ship.Id, ship.Stats.MaxShield))
                previewBattle.RecordIntervention($"Полный щит · #{ship.Id.Value}");
            if (GUILayout.Button("Энергия 10%") && run.TrySetDiagnosticP3Energy(ship.Id, ship.Stats.P3Resources.MaxWeaponEnergyMJ * 0.1))
                previewBattle.RecordIntervention($"Энергия 10% · #{ship.Id.Value}");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Повредить корпус") && run.QueueP3DiagnosticHit(ship.Id, ship.Stats.MaxShield * 2, ship.Stats.MaxHull * 0.7f))
                previewBattle.RecordIntervention($"Запрошено повреждение · #{ship.Id.Value}");
            if (GUILayout.Button("Потеря корабля") && run.QueueP3DiagnosticHit(ship.Id, ship.Stats.MaxShield * 2, ship.Stats.MaxHull * 2))
                previewBattle.RecordIntervention($"Запрошена потеря · #{ship.Id.Value}");
            GUILayout.EndHorizontal();
        }

        private void DrawPreviewResult()
        {
            GUILayout.BeginArea(new Rect(18, 14, Mathf.Min(Screen.width - 36, 840), Screen.height - 28), GUI.skin.box);
            var battle = previewBattle;
            string title = battle.Result switch
            {
                P3PreviewResult.Victory => "Победа",
                P3PreviewResult.Defeat => "Поражение",
                P3PreviewResult.Draw => "Ничья",
                _ => "Ручное завершение"
            };
            GUILayout.Label($"COMBAT PREVIEW 0.1.1   /   {title}");
            GUILayout.Label($"Время {battle.EndTick * 0.02:F2} с · {battle.EndTick} тиков · seed {battle.Seed}");
            GUILayout.BeginHorizontal();
            bool repeat = GUILayout.Button("Повторить сражение");
            bool edit = GUILayout.Button("Изменить конфигурацию");
            if (GUILayout.Button("Выход")) Application.Quit();
            GUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(previewMessage)) GUILayout.Label(previewMessage);
            previewToolsScroll = GUILayout.BeginScrollView(previewToolsScroll);
            for (int side = 0; side < 2; side++)
            {
                GUILayout.Label(side == 0 ? "Свой флот" : "Противник", GUI.skin.box);
                var classes = Enumerable.Range(0, 7).Select(i => $"{(FleetHullClass)i}: {battle.Losses[side, i]}");
                int lost = Enumerable.Range(0, 7).Sum(i => battle.Losses[side, i]);
                GUILayout.Label($"Старт {battle.Initial[side]} · пополнение {battle.Reinforcements[side]} · выжили {battle.Live[side]} · потери {lost} (диагностических {battle.DiagnosticLosses[side]})");
                GUILayout.Label($"Потери по классам · {string.Join("   ", classes)}");
                GUILayout.Label($"Естественные попадания по стороне {battle.Hits[side]} · потери щита {battle.ShieldLost[side]:F1} Ф · корпуса {battle.HullLost[side]:F1} HP");
                GUILayout.Label($"Залпы {battle.Volleys[side]} · отходы {battle.Retreats[side]}");
                GUILayout.Label($"Нанесено противнику {battle.ShieldDealt[side]:F1} Ф / {battle.HullDealt[side]:F1} HP");
                foreach (var group in battle.GroupLosses[side])
                    GUILayout.Label($"{group.Key} · потеряно {group.Value}");
            }
            GUILayout.Label($"Перехватов {battle.Intercepted} · отремонтировано {battle.Repaired:F1} HP");
            GUILayout.Label(battle.Interventions.Count == 0 ? "Бой без диагностических воздействий" : "Испытание с диагностическими воздействиями", GUI.skin.box);
            foreach (string entryLog in battle.Interventions) GUILayout.Label(entryLog);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            if (repeat) LaunchPreview();
            if (edit) { ClearPreviewBattle(); previewMessage = null; }
        }

        private void UpdatePreviewPerformance()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            double elapsed = now - previewPerformanceWall;
            if (elapsed < 0.5) return;
            previewFps = 1.0 / Mathf.Max(0.00001f, Time.smoothDeltaTime);
            previewTempo = (run.Movement.StepNumber - previewPerformanceTick) * 0.02 / elapsed;
            previewTickMilliseconds = previewPerformanceSamples == 0 ? 0 :
                previewPerformanceTime * 1000.0 / (System.Diagnostics.Stopwatch.Frequency * (double)previewPerformanceSamples);
            previewPerformanceTick = run.Movement.StepNumber;
            previewPerformanceWall = now;
            previewPerformanceTime = 0;
            previewPerformanceSamples = 0;
            RefreshPreviewGroupLabels();
        }

        private void RefreshPreviewGroupLabels()
        {
            previewGroupLabels.Clear();
            var own = new List<string>();
            foreach (var id in previewBattle.Groups.GroupIds())
                if (previewBattle.Groups.Capture(id) is { } group)
                {
                    previewGroupLabels.Add(id, group.Name);
                    if (group.Side == ShipSide.Player) own.Add(group.Name);
                }
            previewGroupNames = own.Count == 0 ? "—" : string.Join(", ", own);
        }

        private string PreviewField(string key, string label, string current)
        {
            GUILayout.Label(label, GUILayout.ExpandWidth(false));
            return previewFields[key] = GUILayout.TextField(previewFields.GetValueOrDefault(key, current), 14, GUILayout.Width(90));
        }

        private int PreviewInteger(string key, string label, int current, int min, int max)
        {
            string value = PreviewField(key, label, current.ToString(CultureInfo.InvariantCulture));
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) && number >= min && number <= max ? number : current;
        }

        private float PreviewNumber(string key, string label, float current, float min, float max)
        {
            string value = PreviewField(key, label, current.ToString("G9", CultureInfo.InvariantCulture));
            return float.TryParse(value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float number) &&
                number >= min && number <= max ? number : current;
        }
    }
}
