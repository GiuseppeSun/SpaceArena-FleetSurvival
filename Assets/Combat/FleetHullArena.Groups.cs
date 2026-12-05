using System;
using System.Globalization;
using System.Linq;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private static readonly string[] GroupDemos =
            { "formation", "orders", "flagship", "individual", "retreat", "replenishment", "mixed" };
        private static readonly string[] GroupDemoLabels =
            { "Строй", "Очереди", "Флагман", "Отдельный приказ", "Отход", "Пополнение", "Смешанный" };
        private P3GroupId activeGroup;
        private string currentGroupDemo, groupName = "Рубеж", groupPreset = "hull.p3.wasp",
            groupQuantity = "1", groupFeedback = "", groupColor = "65DCC9";
        private Vector2 groupScroll;
        private bool showGroups, fleetScope;
        private int groupIndex, groupReadyClass;

        private void ResetDiagnosticScenario()
        {
            if (currentPilotDemo != null)
                StartPilotDemo(currentPilotDemo);
            else if (currentGroupDemo != null)
                StartGroupDemo(currentGroupDemo);
            else
                ResetOrderDemo();
        }

        private P3FleetGroups OpenGroups()
        {
            var ai = weaponRun.Ai;
            if (ai == null)
            {
                aiRating = new P3AiDiagnosticRating();
                ai = weaponRun.EnableAi(aiRating);
            }
            foreach (var entry in ships)
                ConfigureGroupPilot(ai, entry);
            weaponRun.EnableManeuvers((int)diagnosticSeed);
            var groups = ai.EnableFleetGroups();
            showGroups = true;
            showOrders = showAi = showManeuvers = showEquipment = showModules = showFire =
                showWeapons = showBallistics = showGuided = false;
            PauseDiagnostics();
            if (pilot == null)
                Overview();
            return groups;
        }

        private void ConfigureGroupPilot(P3AiRun ai, Entry entry)
        {
            var ship = entry.Motor.Snapshot;
            if (ship.Resources.LifeStatus != ShipLifeStatus.Alive || ai.HasFleetPilot(ship.Id))
                return;
            aiRating.Set(ship.Id, ship.Side == ShipSide.Enemy ? 1000 : 400);
            if (!ai.Configure(entry.Battery, SurvivalCatalog.Stock.AiProfiles.DefaultFor(entry.Hull.Class)))
                throw new InvalidOperationException("Could not configure the C4 diagnostic carrier.");
        }

        private void StartGroupDemo(string scenario)
        {
            if (Array.IndexOf(GroupDemos, scenario) < 0)
                scenario = "formation";
            diagnosticSeed = 41;
            bool mixed = scenario == "mixed";
            if (mixed)
                StartAiDemo("mixed");
            else
            {
                var hulls = SurvivalCatalog.Stock.FleetHulls.Ships;
                float origin = -800;
                float half = hulls[(int)FleetHullClass.U].Flight.Size.x * 0.5f;
                float left = half + hulls[(int)FleetHullClass.F].Flight.Size.x * 0.5f + P3FleetGroups.HullGap;
                float right = half + hulls[(int)FleetHullClass.D].Flight.Size.x * 0.5f + P3FleetGroups.HullGap;
                ResetFleet(maneuvers: new[]
                {
                    new P3ManeuverFixture(FleetHullClass.U, new Vector3(0, 0, origin)),
                    new P3ManeuverFixture(FleetHullClass.F, new Vector3(-left, 0, origin)),
                    new P3ManeuverFixture(FleetHullClass.D, new Vector3(right, 0, origin)),
                    new P3ManeuverFixture(FleetHullClass.C, new Vector3(2200, 0, -1800)),
                    new P3ManeuverFixture(FleetHullClass.F, new Vector3(2250, 0, -1200)),
                    new P3ManeuverFixture(FleetHullClass.C, new Vector3(0, 0, 4300), side: ShipSide.Enemy, yaw: 180)
                });
            }

            var groups = OpenGroups();
            var ai = weaponRun.Ai;
            currentGroupDemo = scenario;
            fleetScope = false;
            groupFeedback = "";
            groupIndex = 0;
            groupPreset = "hull.p3.wasp";
            groupName = "Авангард";
            groupColor = "65DCC9";
            var allies = ships.Where(s => s.Motor.Snapshot.Side == ShipSide.Player).ToArray();
            var enemies = ships.Where(s => s.Motor.Snapshot.Side == ShipSide.Enemy).ToArray();
            activeGroup = groups.Create(ShipSide.Player, groupName, new Color32(101, 220, 201, 255));
            var second = groups.Create(ShipSide.Player, "Эскорт", new Color32(245, 180, 95, 255));
            for (int i = 0; i < allies.Length; i++)
            {
                var id = allies[i].Motor.Snapshot.Id;
                if (mixed)
                    ai.CancelOrders(id);
                if (i < 3)
                    groups.Add(activeGroup, id);
                else if (i == 3 || mixed && i == 4)
                    groups.Add(second, id);
            }

            var leader = allies[0].Motor.Snapshot;
            var target = enemies[0].Motor.Snapshot.Id;
            var guard = allies[3].Motor.Snapshot.Id;
            var destination = new Vector3(0, 0, scenario == "orders" ? 600 : 6500);
            var advance = new P3OrderRequest(P3OrderKind.MoveTo, point: destination);
            var attack = new P3OrderRequest(P3OrderKind.AttackTarget, target);
            var protect = new P3OrderRequest(P3OrderKind.Protect, guard);
            groups.IssueGroup(activeGroup, mixed ? protect : advance, P3OrderMode.Replace);
            if (scenario == "orders")
            {
                groups.IssueGroup(activeGroup, attack, P3OrderMode.Append);
                groups.IssueGroup(activeGroup, protect, P3OrderMode.Append);
            }
            if (mixed)
            {
                groups.IssueGroup(second, attack, P3OrderMode.Replace);
                groups.IssueFleet(ShipSide.Player, new P3OrderRequest(P3OrderKind.AttackEnemies), P3OrderMode.Replace);
                ai.IssueOrder(allies[5].Motor.Snapshot.Id, new P3OrderRequest(P3OrderKind.MoveTo,
                    point: new Vector3(300, 0, -700)), P3OrderMode.Replace);
                ai.IssueOrder(allies[4].Motor.Snapshot.Id, new P3OrderRequest(P3OrderKind.Follow,
                    allies[5].Motor.Snapshot.Id), P3OrderMode.Replace);
                ai.IssueOrder(enemies[0].Motor.Snapshot.Id, new P3OrderRequest(P3OrderKind.AttackEnemies), P3OrderMode.Replace);
            }
            else if (scenario is "formation" or "flagship" or "individual" or "replenishment")
                foreach (var enemy in enemies)
                    ai.SetManualOverride(enemy.Motor.Snapshot.Id, true);

            if (scenario == "flagship")
                DiagnosticLoss(leader);
            if (scenario == "individual")
                ai.IssueOrder(leader.Id, new P3OrderRequest(P3OrderKind.MoveTo, point: new Vector3(-2500, 0, -650)),
                    P3OrderMode.Replace);
            if (scenario == "retreat")
                run.TrySetDiagnosticP3Shield(leader.Id, leader.Stats.MaxShield * 0.12f);
            if (scenario == "replenishment")
            {
                groups.SetDesired(activeGroup, new DefinitionId(groupPreset), 1);
                DiagnosticLoss(allies[1].Motor.Snapshot);
            }

            orderKind = (int)P3OrderKind.MoveTo;
            orderX = "0";
            orderY = "0";
            orderZ = destination.z.ToString(CultureInfo.InvariantCulture);
            Select(Array.IndexOf(ships.ToArray(), allies[scenario == "flagship" ? 2 : 0]));
            StepGuided(scenario == "formation" ? 100 : 15);
            Overview();
            var group = groups.Capture(activeGroup);
            Debug.Log(FormattableString.Invariant(
                $"FS-P3-C4 {scenario} ready: tick={run.Movement.StepNumber}, groups={groups.Count}, members={groups.MemberCount}, leader={group.Leader.Value}, flagship={group.Flagship.Value}, speed={group.SpeedLimit:F1}, queue={group.Orders.Length}, retreat={group.Retreat}, reserve={group.Slots.Count(slot => slot.Reserved)}."));
        }

        private void DiagnosticLoss(in ShipSnapshot ship) =>
            run.QueueP3DiagnosticHit(ship.Id, float.MaxValue, float.MaxValue);

        private void FrameGroups()
        {
            float radius = currentGroupDemo == "formation" ? 1750 : 3900;
            var position = ships[selected].Motor.Snapshot.Kinematics.Position;
            view.orthographicSize = radius;
            position.x -= radius * view.aspect * 0.42f;
            view.transform.SetPositionAndRotation(position + Vector3.up * 10000,
                Quaternion.LookRotation(Vector3.down, Vector3.forward));
        }

        private void DrawGroups()
        {
            var groups = weaponRun.Ai.FleetGroups;
            var entry = previewBattle == null ? ships[selected] : PreviewSelection;
            var carrier = entry?.Motor.Snapshot ?? default;
            var ids = groups.GroupIds();
            var group = groups.Capture(activeGroup);
            if (Event.current.type == EventType.Repaint && group != null)
                DrawGroupVectors(group);
            string start = null;
            GUILayout.BeginArea(new Rect(16, 79, Mathf.Min(630, Screen.width - 32), Screen.height - 98), GUI.skin.box);
            groupScroll = GUILayout.BeginScrollView(groupScroll);
            GUILayout.Label($"Боевые группы · seed {diagnosticSeed} · тик {run.Movement.StepNumber}");
            GUILayout.BeginHorizontal();
            for (int i = 0; previewDraft == null && i < GroupDemos.Length; i++)
                if (GUILayout.Button(GroupDemoLabels[i]))
                    start = GroupDemos[i];
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("1 тик")) StepFromPanel(1);
            if (GUILayout.Button("50 тиков")) StepFromPanel(50);
            if (GUILayout.Button("5 секунд")) StepFromPanel(250);
            bool manual = entry?.Battery.Piloted == true;
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && entry != null && (previewBattle == null || carrier.Side == ShipSide.Player);
            if (GUILayout.Button(manual ? "Вернуть автоматику" : "Ручное управление"))
            {
                if (pilot != null)
                    TogglePilot(entry);
                else
                    weaponRun.Ai.SetManualOverride(carrier.Id, !manual);
            }
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();
            if (ids.Length > 0)
            {
                groupIndex = Mathf.Clamp(Array.IndexOf(ids, activeGroup), 0, ids.Length - 1);
                int next = Cycle("Группа", groupIndex, ids.Length, group == null ? "Выбрать" : $"#{group.Id.Value} {group.Name}");
                if (group == null || next != groupIndex)
                {
                    activeGroup = ids[next];
                    group = groups.Capture(activeGroup);
                    groupName = group.Name;
                    groupColor = ColorUtility.ToHtmlStringRGB(group.Color);
                }
            }
            GUILayout.BeginHorizontal();
            groupName = GUILayout.TextField(groupName, 36);
            groupColor = GUILayout.TextField(groupColor, 6, GUILayout.Width(75));
            var colorValid = ColorUtility.TryParseHtmlString("#" + groupColor, out var color);
            GUI.enabled = enabled && entry != null;
            if (GUILayout.Button("Создать") && colorValid && SelectedOrderCarrierIsValid(carrier.Id))
                activeGroup = groups.Create(carrier.Side, groupName, color);
            GUI.enabled = enabled;
            if (group != null && GUILayout.Button("Название и цвет") && colorValid)
                groups.SetMetadata(activeGroup, groupName, color);
            GUILayout.EndHorizontal();

            if (group != null)
                DrawGroupRoster(groups, group, carrier);
            ShipSide side = group?.Side ?? entry?.Motor.Snapshot.Side ?? ShipSide.Player;
            fleetScope = GUILayout.Toggle(fleetScope, $"Флотовый приказ стороны {side}");
            if (fleetScope || group != null)
                DrawGroupOrders(groups, group, side);
            if (!string.IsNullOrEmpty(groupFeedback))
                GUILayout.Label(groupFeedback);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            if (start != null)
                StartGroupDemo(start);
        }

        private void DrawGroupRoster(P3FleetGroups groups, P3GroupSnapshot group, in ShipSnapshot carrier)
        {
            var previous = groups.GroupOf(carrier.Id);
            GUILayout.BeginHorizontal();
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && (previewBattle == null || (carrier.Id.IsValid && carrier.Side == group.Side));
            if (previous != group.Id && GUILayout.Button(previous.IsValid ? "Перевести выбранного" : "Добавить выбранного") &&
                SelectedOrderCarrierIsValid(carrier.Id))
                GroupFeedback(previous.IsValid ? groups.Transfer(group.Id, carrier.Id) : groups.Add(group.Id, carrier.Id));
            if (previous == group.Id)
            {
                if (GUILayout.Button("Исключить") && SelectedOrderCarrierIsValid(carrier.Id))
                    GroupFeedback(groups.Remove(group.Id, carrier.Id));
                if (GUILayout.Button("Назначить флагманом") && SelectedOrderCarrierIsValid(carrier.Id))
                    GroupFeedback(groups.AssignFlagship(group.Id, carrier.Id));
            }
            GUI.enabled = enabled;
            if (GUILayout.Button("Расформировать")) GroupFeedback(groups.Disband(group.Id));
            GUILayout.EndHorizontal();
            float speed = run.TryGetLivingP3Target(group.Leader, out var leader) ? leader.Kinematics.LinearVelocity.magnitude : 0;
            GUILayout.Label($"Флагман {AiName(group.Flagship)} · руководитель {AiName(group.Leader)} · {group.Source}" +
                (group.Retreat ? " · групповой отход" : ""));
            GUILayout.Label($"Общий предел {group.SpeedLimit:F1} · по направлению {group.DirectionalLimit:F1} · фактически {speed:F1} м/с");
            if (group.Constrained)
                GUILayout.Label("Часть слотов вне зоны защиты или у границы арены");
            foreach (var slot in group.Slots)
            {
                var name = slot.Reserved ? "Резерв " + slot.Preset : AiName(slot.Carrier) + " · " + slot.Status;
                var gap = slot.DirectedGap is float d ? $" · зазор {d:F1} / {slot.GeometricGap:F1} м" : "";
                GUILayout.Label($"#{slot.Id} [{slot.PositionInLine:+0;-0;0}] {name}{gap}");
            }
            GUILayout.BeginHorizontal();
            GUILayout.Label("Пресет", GUILayout.Width(48));
            groupPreset = GUILayout.TextField(groupPreset, 40);
            groupQuantity = GUILayout.TextField(groupQuantity, 10, GUILayout.Width(48));
            if (GUILayout.Button("Желаемое") && TryGroupPreset(out var preset) && int.TryParse(groupQuantity, out int wanted))
                GroupFeedback(groups.SetDesired(group.Id, preset, wanted));
            GUILayout.EndHorizontal();
            foreach (var demand in group.Demand)
                GUILayout.Label($"{demand.Preset} · живых {demand.Alive} / желаемых {demand.Desired} · резерв {demand.Reserved} · нужно {demand.Deficit}");
            if (previewDraft != null)
                return;
            groupReadyClass = Cycle("Диагностический корпус", groupReadyClass, Colours.Length,
                SurvivalCatalog.Stock.FleetHulls.Ships[groupReadyClass].Configuration.Hull.DisplayName);
            if (GUILayout.Button("Диагностика · поступление готового корабля") && TryGroupPreset(out var readyPreset))
                SpawnGroupReinforcement(groups, group, readyPreset);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Щит выбранного 12%"))
                GroupFeedback(run.TrySetDiagnosticP3Shield(carrier.Id, carrier.Stats.MaxShield * 0.12f));
            if (GUILayout.Button("Восстановить щит"))
                GroupFeedback(run.TrySetDiagnosticP3Shield(carrier.Id, carrier.Stats.MaxShield));
            if (GUILayout.Button("Диагностическая потеря"))
                DiagnosticLoss(carrier);
            GUILayout.EndHorizontal();
        }

        private void DrawGroupOrders(P3FleetGroups groups, P3GroupSnapshot group, ShipSide side)
        {
            orderKind = GUILayout.SelectionGrid(orderKind, OrderLabels, OrderLabels.Length);
            var kind = (P3OrderKind)orderKind;
            var target = default(InstanceId);
            var point = Vector3.zero;
            if (kind == P3OrderKind.MoveTo)
            {
                GUILayout.BeginHorizontal();
                orderX = OrderCoordinate("X", orderX);
                orderY = OrderCoordinate("Y", orderY);
                orderZ = OrderCoordinate("Z", orderZ);
                GUILayout.EndHorizontal();
                if (!TryOrderPoint(out point))
                    point = Vector3.one * float.NaN;
            }
            else if (kind != P3OrderKind.AttackEnemies)
            {
                var choices = ships.Select(entry => entry.Motor.Snapshot).Where(ship => ship.Resources.LifeStatus == ShipLifeStatus.Alive &&
                    (kind == P3OrderKind.Follow || (ship.Side == side) == (kind == P3OrderKind.Protect))).ToArray();
                if (choices.Length != 0)
                {
                    orderTarget %= choices.Length;
                    orderTarget = Cycle("Цель", orderTarget, choices.Length, AiName(choices[orderTarget].Id));
                    target = choices[orderTarget].Id;
                }
            }
            var request = new P3OrderRequest(kind, target, point);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Заменить"))
                GroupFeedback(fleetScope ? groups.IssueFleet(side, request, P3OrderMode.Replace)
                    : groups.IssueGroup(group.Id, request, P3OrderMode.Replace));
            if (GUILayout.Button("Добавить в очередь"))
                GroupFeedback(fleetScope ? groups.IssueFleet(side, request, P3OrderMode.Append)
                    : groups.IssueGroup(group.Id, request, P3OrderMode.Append));
            if (GUILayout.Button("Очистить очередь"))
                GroupFeedback(fleetScope ? groups.CancelFleet(side) : groups.CancelGroup(group.Id));
            GUILayout.EndHorizontal();
            foreach (var order in fleetScope ? groups.CaptureFleetQueue(side) : group.Orders)
                GUILayout.Label($"#{order.Id} {order.Kind} {(order.Kind == P3OrderKind.MoveTo ? order.Point.ToString("F0") : AiName(order.Target))}");
        }

        private bool TryGroupPreset(out DefinitionId preset)
        {
            try
            {
                preset = new DefinitionId(groupPreset);
                return true;
            }
            catch (ArgumentException)
            {
                preset = default;
                groupFeedback = "Укажите точный ID пресета строчными латинскими буквами";
                return false;
            }
        }

        private void GroupFeedback(bool success) => groupFeedback = success ? "" : "Операция отклонена";

        private void SpawnGroupReinforcement(P3FleetGroups groups, P3GroupSnapshot group, DefinitionId preset)
        {
            PauseDiagnostics();
            var hull = SurvivalCatalog.Stock.FleetHulls.Ships[groupReadyClass];
            float z = ships.Min(entry => entry.Motor.Snapshot.Kinematics.Position.z - entry.Hull.Flight.Size.z * 0.5f);
            if (z - hull.Flight.Size.z < -20000)
            {
                groupFeedback = "На диагностической стороне арены нет места для поступления";
                return;
            }
            var position = new Vector3(group.Anchor.x, group.Anchor.y, z - hull.Flight.Size.z * 0.5f - 600);
            var ready = SpawnDiagnosticHull(hull, new ShipKinematics(position, Quaternion.identity, Vector3.zero,
                Vector3.zero), group.Side);
            ConfigureGroupPilot(weaponRun.Ai, ready);
            if (groups.AcceptReady(ready.Motor.Snapshot.Id, group.Side, preset, out var assigned))
                groupFeedback = assigned.IsValid ? $"Поступил в группу #{assigned.Value}" : "Поступил самостоятельным кораблём";
            else
                GroupFeedback(false);
        }

        private void DrawGroupVectors(P3GroupSnapshot group)
        {
            if (!group.Leader.IsValid)
                return;
            DrawBarrelSegment(group.Anchor - group.Axis * 110, group.Anchor + group.Axis * 110, group.Color, 3);
            DrawBarrelSegment(group.Anchor, group.Anchor + group.Course * 340, group.Color, 3);
            foreach (var slot in group.Slots)
            {
                if (!slot.HasPosition || slot.Carrier == group.Leader)
                    continue;
                var color = slot.Reserved ? new Color(group.Color.r, group.Color.g, group.Color.b, 0.45f) : group.Color;
                DrawBarrelSegment(group.Anchor, slot.Position, color, 1);
                DrawBarrelSegment(slot.Position - group.Course * 70, slot.Position + group.Course * 70, color, 3);
                DrawBarrelSegment(slot.Position - group.Axis * 45, slot.Position + group.Axis * 45, color, 3);
                if (run.TryGetLivingP3Target(slot.Carrier, out var ship))
                    DrawBarrelSegment(ship.Kinematics.Position, slot.Position, Color.white, 1);
            }
            if (group.Active.Kind == P3OrderKind.MoveTo)
                DrawOrderPoint(group.Anchor, group.Active.Point, group.Color);
        }
    }
}
