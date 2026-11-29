using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    public sealed partial class MixedArena
    {
        private enum EnemySort { Class, Distance, Hull }

        private sealed class ShipRow
        {
            internal readonly MixedRun.Participant Ship;
            internal readonly string Title, Weapons;
            internal string Task, Range;
            internal float DistanceSquared, Shield, Hull;
            internal bool Approaching;

            internal ShipRow(MixedRun.Participant ship)
            {
                Ship = ship;
                Title = $"{ship.WaveEntry?.Group?.Class.Name ?? ShipName(ship)}  #{ship.Id.Value}";
                if (ship.WaveEntry?.Group is { } group)
                    Weapons = string.Join(" · ", group.Preset.Weapons.GroupBy(item => item)
                        .Select(guns => $"{guns.Count()} × {guns.Key.Name}"));
            }
        }

        private readonly List<ShipRow> alliedRows = new(), enemyRows = new();
        private int displayedRosterVersion, fighterRows;
        private double nextRosterSample;
        private bool enemiesExpanded;
        private EnemySort enemySort;
        private Vector2 alliedScroll, enemyScroll, rowRightStart;
        private InstanceId rowRightShip;
        private double rowRightPressedAt;

        private void ResetRosterHud()
        {
            alliedRows.Clear();
            enemyRows.Clear();
            displayedRosterVersion = -1;
            nextRosterSample = 0;
            alliedScroll = enemyScroll = Vector2.zero;
            enemiesExpanded = false;
            enemySort = EnemySort.Class;
            rowRightShip = default;
        }

        private void RefreshRoster(bool enemies)
        {
            bool changed = displayedRosterVersion != run.RosterVersion;
            if (changed)
            {
                alliedRows.Clear();
                enemyRows.Clear();
                foreach (var ship in run.Participants)
                {
                    if (ship is not { Alive: true, Stationary: false })
                        continue;
                    (FleetCommand.IsAlly(ship) ? alliedRows : enemyRows).Add(new ShipRow(ship));
                }
                alliedRows.Sort((left, right) =>
                {
                    int order = left.Ship.Class.CompareTo(right.Ship.Class);
                    return order != 0 ? order : left.Ship.Id.Value.CompareTo(right.Ship.Id.Value);
                });
                fighterRows = alliedRows.FindIndex(row => row.Ship.Class != ShipContactClass.Small);
                if (fighterRows < 0)
                    fighterRows = alliedRows.Count;
                displayedRosterVersion = run.RosterVersion;
            }

            double now = Time.unscaledTimeAsDouble;
            if (!changed && now < nextRosterSample)
                return;
            nextRosterSample = now + 0.2;
            Vector3 origin = run.Piloted != null && ViewMode != MixedView.Observer
                ? run.Piloted.Motor.Snapshot.Kinematics.Position : ActiveCamera.transform.position;
            foreach (var row in enemies ? enemyRows : alliedRows)
            {
                var snapshot = row.Ship.Motor.Snapshot;
                var fractions = FleetHud.ResourceFractions(snapshot);
                row.Shield = fractions.x;
                row.Hull = fractions.y;
                if (enemies)
                {
                    row.DistanceSquared = (snapshot.Kinematics.Position - origin).sqrMagnitude;
                    row.Range = TargetDistanceLabel(origin, snapshot.Kinematics.Position);
                    row.Approaching = row.Ship.WaveEntry?.State == WaveParticipantState.Approaching;
                }
                else
                    row.Task = ExecutingTask(row.Ship);
            }
            if (enemies)
                enemyRows.Sort(CompareEnemies);
        }

        private int CompareEnemies(ShipRow left, ShipRow right)
        {
            int order = enemySort switch
            {
                EnemySort.Distance => left.DistanceSquared.CompareTo(right.DistanceSquared),
                EnemySort.Hull => left.Hull.CompareTo(right.Hull),
                _ => StringComparer.Ordinal.Compare(left.Ship.WaveEntry?.Group?.Class.Name, right.Ship.WaveEntry?.Group?.Class.Name)
            };
            return order != 0 ? order : left.Ship.Id.Value.CompareTo(right.Ship.Id.Value);
        }

        private void DrawAlliedRoster(Rect area, bool interact)
        {
            RefreshRoster(false);
            GUI.Label(new Rect(area.x, area.y, area.width, 24), $"Живые корабли · {alliedRows.Count}", hudTitle);
            area.yMin += 25;
            DrawRosterRows(area, alliedRows, ref alliedScroll, false, interact);
        }

        private void DrawEnemyRoster(Rect area)
        {
            RefreshRoster(true);
            var buttons = new[] { "Класс", "Дистанция", "Корпус ↑" };
            for (int i = 0; i < buttons.Length; i++)
            {
                var button = new Rect(area.x + i * 101, area.y, 96, 23);
                bool enabled = GUI.enabled;
                GUI.enabled &= i != (int)enemySort;
                if (GUI.Button(button, buttons[i]))
                {
                    enemySort = (EnemySort)i;
                    enemyRows.Sort(CompareEnemies);
                    enemyScroll = Vector2.zero;
                }
                GUI.enabled = enabled;
            }
            area.yMin += 28;
            DrawRosterRows(area, enemyRows, ref enemyScroll, true, GUI.enabled);
        }

        private void DrawRosterRows(Rect area, List<ShipRow> rows, ref Vector2 scroll, bool enemies, bool interact)
        {
            if (rows.Count == 0)
            {
                GUI.Label(area, enemies ? "Живых противников пока нет" : "Живых кораблей нет", hudSmall);
                return;
            }

            const float rowHeight = 46, headingHeight = 22;
            float fightersHeight = fighterRows == 0 || enemies ? 0 : headingHeight;
            float frigatesHeight = fighterRows == rows.Count || enemies ? 0 : headingHeight;
            float height = fightersHeight + frigatesHeight + rows.Count * rowHeight;
            float width = area.width - 17;
            var input = Event.current;
            var pointer = input.mousePosition;
            bool rightClickEvent = interact && area.Contains(pointer) && input.button == 1;
            bool enabled = GUI.enabled;
            scroll = GUI.BeginScrollView(area, scroll, new Rect(0, 0, width, height), false, height > area.height);
            if (fightersHeight > 0)
                GUI.Label(new Rect(4, 0, width - 8, headingHeight), "Истребители", hudTitle);
            if (frigatesHeight > 0)
                GUI.Label(new Rect(4, fightersHeight + fighterRows * rowHeight, width - 8, headingHeight), "Фрегаты", hudTitle);

            int first = Mathf.Max(0, Mathf.FloorToInt((scroll.y - fightersHeight - frigatesHeight) / rowHeight));
            for (int i = first; i < rows.Count; i++)
            {
                float y = fightersHeight + i * rowHeight + (i >= fighterRows ? frigatesHeight : 0);
                if (y >= scroll.y + area.height)
                    break;
                var row = rows[i];
                var ship = row.Ship;
                var rect = new Rect(0, y, width, rowHeight - 3);
                bool selected = enemies ? FocusTarget == ship.Id : Commands.IsSelected(ship.Id);
                if (rightClickEvent && rect.Contains(input.mousePosition))
                {
                    if (input.type == EventType.MouseDown)
                    {
                        rowRightShip = ship.Id;
                        rowRightStart = pointer * HudScale;
                        rowRightPressedAt = Time.unscaledTimeAsDouble;
                        input.Use();
                    }
                    else if (input.type == EventType.MouseUp && ship.Alive && rowRightShip == ship.Id &&
                        (pointer * HudScale - rowRightStart).sqrMagnitude < commandDragPixels * commandDragPixels &&
                        Time.unscaledTimeAsDouble - rowRightPressedAt <= commandContextSeconds)
                    {
                        contextShip = ship.Id;
                        contextPointer = pointer;
                        choosingGeneralTarget = false;
                        rowRightShip = default;
                        input.Use();
                    }
                }

                bool leftAllowed = enemies || CanCommand;
                GUI.enabled = enabled && interact && leftAllowed;
                if (GUI.Button(rect, GUIContent.none) && ship.Alive)
                {
                    if (enemies && choosingGeneralTarget && CanCommand)
                        ApplyCommandClick(ship, input.shift);
                    else if (enemies)
                        observer.SetTarget(views[ship.Index]?.Target);
                    else
                        ApplyCommandClick(ship, input.shift);
                }
                GUI.enabled = enabled;

                GUI.Label(new Rect(9, y, width - 17, 20), row.Title, hudSmall);
                GUI.Label(new Rect(9, y + 20, width * 0.64f, 22),
                    enemies ? row.Weapons : row.Task, hudSmall);
                string status = enemies ? (row.Approaching ? "Прибытие · " : "") + row.Range :
                    ship == run.Piloted ? "Ручное управление" : "Автопилот";
                if (selected)
                    status = "✓  " + status;
                GUI.Label(new Rect(width - 267, y, 258, 20), status, hudRight);
                DrawRosterMeter(new Rect(width - 215, y + 24, 100, 15), row.Shield, ShieldColor, "Щ");
                DrawRosterMeter(new Rect(width - 109, y + 24, 100, 15), row.Hull, HullColor, "К");
            }
            GUI.EndScrollView();
        }

        private void DrawRosterMeter(Rect rect, float fraction, Color color, string label)
        {
            FillRect(rect, BorderColor);
            FillRect(new Rect(rect.x, rect.y, rect.width * fraction, rect.height), color);
            GUI.Label(new Rect(rect.x + 5, rect.y - 3, rect.width - 10, 20),
                $"{label} {fraction.ToString("P0", Russian)}", hudSmall);
        }

        private string ExecutingTask(MixedRun.Participant ship)
        {
            if (run.Survival.Phase == RunPhase.Terminal)
                return "Забег завершён";
            if (ship.Returning)
                return "Возвращение в арену";
            if (ship.Launch.HasValue)
                return "Выход с верфи";
            if (ship == run.Piloted)
                return "Пилотирование";
            if (ship.Ai.Protecting)
                return "Восстановление ресурсов";

            bool frigateInBattle = ship.Class == ShipContactClass.Large && run.Survival.Phase == RunPhase.Active;
            bool hasTarget = ship.Ai.Target.IsValid;
            return ship.Ai.Order?.Kind switch
            {
                FleetOrderKind.AttackTarget when !hasTarget => "Ожидание доступности цели",
                FleetOrderKind.AttackEnemies when frigateInBattle && ship.Battery.Mounts.Length == 0 => "Укрытие у базы",
                FleetOrderKind.AttackEnemies when !hasTarget => "Ожидание противников у базы",
                FleetOrderKind.RetreatToBase when Vector3.Distance(ship.Motor.Snapshot.Kinematics.Position, run.BaseCenter)
                    <= FleetCombatAi.RallyRadius => "Удержание района сбора",
                _ => OrderLabel(ship.Ai.Order, ship.Ai.Task == CombatTask.Engage ? "Атака" :
                    frigateInBattle && ship.Battery.Mounts.Length == 0 ? "Укрытие у базы" :
                    frigateInBattle && !hasTarget ? "Ожидание цели" : "Защита базы")
            };
        }
    }
}
