using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    public sealed partial class MixedArena
    {
        [SerializeField, Min(1f)] private float commandDragPixels = 6f;
        [SerializeField, Min(0.1f)] private float commandDoubleClickSeconds = 0.32f;
        [SerializeField, Min(0.1f)] private float commandContextSeconds = 0.45f;

        private InstanceId contextShip, lastClickedShip;
        private Vector2 contextPointer, leftStart, rightStart, commandPointer;
        private Rect releasedBox;
        private double showBoxUntil;
        private double lastClickTime, rightPressedAt;
        private bool leftPending, boxSelecting, rightPending, rightRotating, choosingGeneralTarget;
        private FleetCommand Commands => run?.Command;
        private bool CommandView => Commands != null && ViewMode == MixedView.Observer;
        private bool CanCommand => CommandView && !hudHidden && Commands.CanIssue;

        internal InstanceId FocusTarget => SelectedParticipant(observer.Selected)?.Id ?? default;
        internal InstanceId ControlledShip => run?.Piloted?.Id ?? default;

        private void ResetCommandInput()
        {
            contextShip = lastClickedShip = rowRightShip = default;
            choosingGeneralTarget = false;
            leftPending = boxSelecting = rightPending = rightRotating = false;
            showBoxUntil = 0;
        }

        private bool AllowObserverRotation() => !CommandView || hudHidden || rightRotating;

        private void ReadCommandHotkey(Event input)
        {
            switch (input.keyCode)
            {
                case KeyCode.Escape:
                    if (economyOpen && !hudHidden)
                        economyOpen = false;
                    else if (hudHidden && CommandView)
                        OpenSurvivalMenu();
                    else if (contextShip.IsValid || choosingGeneralTarget)
                    {
                        contextShip = default;
                        choosingGeneralTarget = false;
                    }
                    else if (CommandView)
                        observer.StopFollowing();
                    else
                        SetView(MixedView.Observer);
                    break;
                case KeyCode.A when input.control && CommandView && !hudHidden && !choosingGeneralTarget:
                    Commands.SelectWhere(null, false);
                    break;
                case KeyCode.Tab when CommandView:
                    observer.CycleTarget();
                    break;
                case KeyCode.F when CommandView:
                    observer.FocusSelected();
                    break;
                case KeyCode.J:
                    ToggleSelectedPilot();
                    break;
                case KeyCode.PageUp:
                    CyclePilot(1);
                    break;
                case KeyCode.PageDown:
                    CyclePilot(-1);
                    break;
                case KeyCode.F4:
                    CycleView();
                    break;
                default:
                    return;
            }
            input.Use();
        }

        private void ReadCommandInput(Event input)
        {
            if (ReadSurvivalKeys(input))
                return;
            if (input.type == EventType.KeyDown && !survivalMenu && (!resultsOpen || hudHidden))
                ReadCommandHotkey(input);
            if (!CommandView || hudHidden || survivalMenu || resultsOpen)
            {
                ResetCommandInput();
                return;
            }
            if (!CanCommand)
                choosingGeneralTarget = false;
            if (economyOpen)
            {
                ResetCommandInput();
                return;
            }
            if (contextShip.IsValid && !run.TryGetLiving(contextShip, out _))
                contextShip = default;

            if (input.type is not (EventType.MouseDown or EventType.MouseDrag or EventType.MouseUp))
                return;
            if (ReadCommandPointer(input.type, input.button, input.mousePosition, input.shift))
                input.Use();
        }

        internal bool ReadCommandPointer(EventType type, int button, Vector2 position, bool additive)
        {
            commandPointer = ToGuiPoint(position);
            bool overUi = PointerOverSurvivalUi(commandPointer);
            float threshold = commandDragPixels * commandDragPixels;

            if (button == 1)
            {
                if (type == EventType.MouseDown)
                {
                    if (contextShip.IsValid && !CommandMenuArea.Contains(position / HudScale))
                        contextShip = default;
                    rightStart = commandPointer;
                    rightPressedAt = Time.unscaledTimeAsDouble;
                    rightPending = !overUi;
                    rightRotating = false;
                    leftPending = boxSelecting = false;
                    lastClickedShip = default;
                }
                if (rightPending)
                    rightRotating |= (commandPointer - rightStart).sqrMagnitude >= threshold;
                if (type == EventType.MouseUp)
                {
                    if (rightPending && !rightRotating && !overUi &&
                        Time.unscaledTimeAsDouble - rightPressedAt <= commandContextSeconds)
                    {
                        var ship = PickCommandShip(commandPointer);
                        contextShip = ship?.Id ?? default;
                        contextPointer = position / HudScale;
                        choosingGeneralTarget = false;
                    }
                    rightPending = rightRotating = false;
                }
                return false;
            }

            if (button != 0)
                return false;
            if (type == EventType.MouseDown)
            {
                leftStart = commandPointer;
                leftPending = !overUi && !rightPending && !contextShip.IsValid;
                if (contextShip.IsValid && !CommandMenuArea.Contains(position / HudScale))
                {
                    contextShip = default;
                    return true;
                }
            }
            if (leftPending && !choosingGeneralTarget)
                boxSelecting |= (commandPointer - leftStart).sqrMagnitude >= threshold;
            if (type != EventType.MouseUp)
                return false;

            if (leftPending && boxSelecting)
            {
                lastClickedShip = default;
                releasedBox = ScreenBox(ToGuiPoint(leftStart), position);
                showBoxUntil = Time.unscaledTimeAsDouble + 0.4;
                var box = ScreenBox(leftStart, commandPointer);
                var camera = ActiveCamera;
                Commands.SelectWhere(ship =>
                {
                    var screen = camera.WorldToScreenPoint(ship.Motor.Snapshot.Kinematics.Position);
                    return screen.z >= camera.nearClipPlane && screen.z <= camera.farClipPlane &&
                        camera.pixelRect.Contains(screen) && box.Contains(screen);
                }, additive);
            }
            else if (leftPending && !overUi)
                ApplyCommandClick(PickCommandShip(commandPointer), additive);
            leftPending = boxSelecting = false;
            return false;
        }

        private void ApplyCommandClick(MixedRun.Participant ship, bool additive)
        {
            var id = ship?.Id ?? default;
            if (choosingGeneralTarget)
            {
                if (Commands.SetGeneral(new FleetOrder(FleetOrderKind.AttackTarget, id)))
                    choosingGeneralTarget = false;
                return;
            }

            double now = Time.unscaledTimeAsDouble;
            if (FleetCommand.IsAlly(ship) && lastClickedShip == id && now - lastClickTime <= commandDoubleClickSeconds)
            {
                Commands.SelectClass(id, additive);
                lastClickedShip = default;
                return;
            }
            Commands.Select(id, additive);
            lastClickedShip = FleetCommand.IsAlly(ship) ? id : default;
            lastClickTime = now;
        }

        private MixedRun.Participant PickCommandShip(Vector2 pointer)
        {
            var exact = SelectedParticipant(observer.Pick(pointer));
            if (exact != null)
                return exact;

            // Distant ships can be smaller than a pixel. Their HUD markers remain clickable.
            var camera = ActiveCamera;
            var point = ToGuiPoint(pointer);
            float nearest = float.PositiveInfinity;
            MixedRun.Participant picked = null;
            foreach (var ship in run.Participants)
            {
                if (ship is not { Alive: true, Stationary: false } || views[ship.Index] == null)
                    continue;
                var snapshot = ship.Motor.Snapshot;
                var screen = camera.WorldToScreenPoint(snapshot.Kinematics.Position);
                if (screen.z <= camera.nearClipPlane || screen.z >= camera.farClipPlane)
                    continue;
                float pixels = (point - ToGuiPoint(screen)).sqrMagnitude;
                if (pixels > 11f * 11f || pixels >= nearest)
                    continue;
                nearest = pixels;
                picked = ship;
            }
            return picked;
        }

        private static Rect ScreenBox(Vector2 first, Vector2 second) =>
            Rect.MinMaxRect(Mathf.Min(first.x, second.x), Mathf.Min(first.y, second.y),
                Mathf.Max(first.x, second.x), Mathf.Max(first.y, second.y));

        private static Vector2 ToGuiPoint(Vector2 screen) => new(screen.x, Screen.height - screen.y);

        private Rect CommandSummaryArea => new(CurrentHudLayout.Station.xMax - 360,
            (survivalHelp ? CurrentHudLayout.Help.yMin : CurrentHudLayout.Bottom.yMin) - 34, 360, 29);

        private Rect CommandMenuArea
        {
            get
            {
                const float width = 256f;
                float height = Commands.IsEnemy(contextShip) ? 114f : 167f;
                return new Rect(Mathf.Clamp(contextPointer.x, 0, Screen.width / HudScale - width),
                    Mathf.Clamp(contextPointer.y, 0, Screen.height / HudScale - height), width, height);
            }
        }

        private bool PointerOverCommandUi(Vector2 gui) =>
            (contextShip.IsValid && CommandMenuArea.Contains(gui)) ||
            ((Commands.Selection.Count > 0 || choosingGeneralTarget) && CommandSummaryArea.Contains(gui));

        private void DrawCommandBox()
        {
            if (Event.current.type != EventType.Repaint || (!boxSelecting && Time.unscaledTimeAsDouble >= showBoxUntil))
                return;
            var box = boxSelecting ? ScreenBox(ToGuiPoint(leftStart), ToGuiPoint(commandPointer)) : releasedBox;
            var color = GUI.color;
            GUI.color = new Color(0.28f, 0.9f, 1f, 0.17f);
            GUI.DrawTexture(box, Texture2D.whiteTexture);
            GUI.color = WorkColor;
            GUI.DrawTexture(new Rect(box.xMin, box.yMin, box.width, 1), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(box.xMin, box.yMax - 1, box.width, 1), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(box.xMin, box.yMin, 1, box.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(box.xMax - 1, box.yMin, 1, box.height), Texture2D.whiteTexture);
            GUI.color = color;
        }

        private void DrawCommandOverlay(bool usable)
        {
            if (Commands.Selection.Count > 0 || choosingGeneralTarget)
            {
                int fighters = 0;
                foreach (var selectedId in Commands.Selection)
                    if (run.TryGetLiving(selectedId, out var ship) && ship.Class == Ballistics.ShipContactClass.Small)
                        fighters++;
                bool summaryEnabled = GUI.enabled;
                GUI.enabled = true;
                GUI.Box(CommandSummaryArea, choosingGeneralTarget ? "ЛКМ по противнику · Esc — отмена" :
                    $"Выделено {Commands.Selection.Count} · Истребители {fighters} · Фрегаты {Commands.Selection.Count - fighters}");
                GUI.enabled = summaryEnabled;
            }

            if (!contextShip.IsValid)
                return;
            if (!run.TryGetLiving(contextShip, out var target))
            {
                contextShip = default;
                return;
            }
            var id = contextShip;
            bool ally = FleetCommand.IsAlly(target);
            bool enemy = Commands.IsEnemy(id);
            bool group = Commands.IsSelected(id);
            BeginPanel(CommandMenuArea);
            GUILayout.Label(group && Commands.Selection.Count > 1 ? $"Получатели · {Commands.Selection.Count}" :
                $"{(enemy ? "Противник" : ally ? ShipName(target) : "Дредноут")} #{id.Value}", hudTitle);

            bool enabled = GUI.enabled;
            GUI.enabled = usable && CanCommand;
            if (ally)
            {
                var recipients = group ? Commands.Selection : new[] { id };
                DrawOrderButtons(order =>
                {
                    Commands.SetIndividual(recipients, order);
                    contextShip = default;
                });
            }
            else if (enemy)
            {
                GUI.enabled &= Commands.Selection.Count > 0;
                if (GUILayout.Button("Атаковать"))
                {
                    Commands.SetIndividual(Commands.Selection, new FleetOrder(FleetOrderKind.AttackTarget, id));
                    contextShip = default;
                }
            }
            if (!CanCommand)
                GUILayout.Label("Забег завершён", hudSmall);
            else if (enemy && Commands.Selection.Count == 0)
                GUILayout.Label("Не выбраны союзные корабли", hudSmall);
            GUI.enabled = usable;
            if (GUILayout.Button("Выбрать целью"))
            {
                observer.SetTarget(views[target.Index]?.Target);
                contextShip = default;
            }
            GUI.enabled = enabled;
            GUILayout.EndArea();
        }

        private void DrawFleetCommand(Rect area)
        {
            GUILayout.BeginArea(area);
            GUILayout.Label($"Общий приказ · {OrderLabel(Commands.General, "Автономная защита базы")}", hudTitle);
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && CanCommand;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Атаковать цель"))
            {
                choosingGeneralTarget = true;
                contextShip = default;

            }
            DrawOrderButtons(order => Commands.SetGeneral(order), "Отменить общий приказ");
            GUILayout.EndHorizontal();
            GUI.enabled = enabled;
            if (!Commands.CanIssue)
                GUILayout.Label("Забег завершён", hudSmall);
            GUILayout.EndArea();
        }

        private static void DrawOrderButtons(System.Action<FleetOrder?> apply, string cancel = "Отменить приказ")
        {
            if (GUILayout.Button("Атаковать противников"))
                apply(new FleetOrder(FleetOrderKind.AttackEnemies));
            if (GUILayout.Button("Защищать базу"))
                apply(new FleetOrder(FleetOrderKind.DefendBase));
            if (GUILayout.Button("Отступить к базе"))
                apply(new FleetOrder(FleetOrderKind.RetreatToBase));
            if (GUILayout.Button(cancel))
                apply(null);
        }

        private static string ShipName(MixedRun.Participant ship) =>
            ship.Class == Ballistics.ShipContactClass.Small ? "Истребитель" : "Фрегат";

        private static string OrderLabel(FleetOrder? order, string fallback) => order?.Kind switch
        {
            FleetOrderKind.AttackTarget => $"Атаковать цель #{order.Value.Target.Value}",
            FleetOrderKind.AttackEnemies => "Атаковать противников",
            FleetOrderKind.DefendBase => "Защищать базу",
            FleetOrderKind.RetreatToBase => "Отступить к базе",
            _ => fallback
        };
    }
}
