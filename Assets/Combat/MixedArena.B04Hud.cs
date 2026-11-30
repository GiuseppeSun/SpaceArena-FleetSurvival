using System;
using UnityEngine;

namespace FleetSurvival.Combat
{
    public sealed partial class MixedArena
    {
        private enum B04MenuPage { Menu, Setup, Confirm }

        private B04Settings b04Settings;
        private B04Settings.Configuration manualB04;
        private B04MenuPage b04Page;
        private Vector2 b04Scroll;
        private int menuInputFrame = -1;

        private bool BlockMenuInput() => survivalMenu || menuInputFrame == Time.frameCount;

        private bool ReadB04MenuInput(Event input)
        {
            if (input.type == EventType.KeyDown && input.keyCode == KeyCode.Escape)
            {
                if (survivalMenu)
                {
                    if (b04Page == B04MenuPage.Confirm)
                        ShowB04Page(B04MenuPage.Setup);
                    else if (b04Page == B04MenuPage.Setup)
                        ShowB04Page(B04MenuPage.Menu);
                    else if (menuAction != MenuAction.None)
                        menuAction = MenuAction.None;
                    else
                        CloseArenaMenu();
                }
                else if (manualB04 != null && !BlockMenuInput())
                {
                    if (ViewMode == MixedView.Observer)
                        OpenSurvivalMenu();
                    else
                        SetView(MixedView.Observer);
                }
                else
                    return BlockMenuInput();
                input.Use();
                return true;
            }
            return BlockMenuInput();
        }

        private void ReadB04Controls(Event input)
        {
            if (ReadSurvivalKeys(input))
                return;
            if (input.type == EventType.MouseDown && input.button == 0 && ViewMode == MixedView.Observer &&
                !OverB04Hud(ToGuiPoint(input.mousePosition)))
            {
                observer.SetTarget(observer.Pick(ToGuiPoint(input.mousePosition)));
                return;
            }
            if (input.type == EventType.KeyUp)
            {
                survivalKeys.Remove(input.keyCode);
                return;
            }
            if (input.type != EventType.KeyDown || !survivalKeys.Add(input.keyCode))
                return;

            switch (input.keyCode)
            {
                case KeyCode.Tab when ViewMode == MixedView.Observer:
                    observer.CycleTarget();
                    break;
                case KeyCode.F when ViewMode == MixedView.Observer:
                    observer.FocusSelected();
                    break;
                case KeyCode.J:
                    ToggleSelectedPilot();
                    break;
                case KeyCode.F4:
                    CycleView();
                    break;
                case KeyCode.PageUp:
                    CyclePilot(1);
                    break;
                case KeyCode.PageDown:
                    CyclePilot(-1);
                    break;
                case KeyCode.R when ViewMode == MixedView.Observer && !simulationTime.MemoryPause:
                    ResetLane(MixedLane.Autonomous);
                    break;
                default:
                    return;
            }
            input.Use();
        }

        private void ShowB04Page(B04MenuPage page)
        {
            GUIUtility.keyboardControl = 0;
            b04Page = page;
            if (page == B04MenuPage.Setup)
                b04Settings ??= new B04Settings();
        }

        private void CloseArenaMenu()
        {
            ShowB04Page(B04MenuPage.Menu);
            survivalMenu = false;
            menuAction = MenuAction.None;
            menuInputFrame = Time.frameCount;
        }

        internal void EnterB04(B04Settings.Configuration configuration)
        {
            if (configuration == null)
                throw new ArgumentNullException(nameof(configuration));
            if (run.Survival != null && run.Allows(RunAction.EndRun))
                run.EndRun();
            manualB04 = configuration;
            ResetB04View();
            ResetLane(MixedLane.Autonomous);
            Debug.Log($"Manual B04 ready: {configuration.Allies} allies, {configuration.Enemies} enemies, " +
                $"seed {configuration.Seed}, replenish {configuration.Replenish}.");
        }

        internal void LeaveB04()
        {
            manualB04 = null;
            b04Settings = null;
            b04Scroll = Vector2.zero;
            ResetB04View();
            ResetLane(MixedLane.Survival);
        }

        private void ResetB04View()
        {
            menuInputFrame = Time.frameCount;
            observer.SetTarget(null);
            observer.enabled = false;
            PlaceObserver(true);
            SetTimeTestsVisible(false);
            showPanel = true;
            showTrails = true;
        }

        private static Rect B04HudArea => new(12, 12, 525, 104);

        private bool OverB04Hud(Vector2 pointer)
        {
            var point = ToGuiPoint(pointer);
            return !hudHidden && showPanel && B04HudArea.Contains(point) ||
                showTimeTests && new Rect(Mathf.Max(12, Screen.width - 300), 42, 288, 230).Contains(point);
        }

        private void DrawB04Hud()
        {
            GUILayout.BeginArea(B04HudArea, GUI.skin.box);
            GUILayout.BeginHorizontal();
            GUILayout.Label($"Тестовая арена B04     {run.Combat.Movement.TimeSeconds:F1} с     " +
                $"Живые корабли {run.LiveShips}");
            if (GUILayout.Button("Меню (Esc)", GUILayout.Width(100)))
                OpenSurvivalMenu();
            GUILayout.EndHorizontal();
            GUILayout.Label($"Камера: {ViewName()}   ·   Пилот: {PilotName()}");
            GUILayout.Label("Tab / ЛКМ — выбор    F — наблюдать    J — пилот    R — перезапуск");
            GUILayout.Label("F4 — вид    Space — пауза    ↑ / ↓ — скорость    F6 — диагностика    F10 — HUD");
            GUILayout.EndArea();
        }

        private void DrawB04Menu()
        {
            var matrix = GUI.matrix;
            GUI.matrix = matrix * Matrix4x4.Scale(new Vector3(HudScale, HudScale, 1));
            MenuAction action = MenuAction.None;
            if (b04Page == B04MenuPage.Setup)
                action = DrawB04Setup();
            else
            {
                DrawMenuShade();
                BeginPanel(CurrentHudLayout.Menu, 14);
                GUILayout.Label("Тестовая арена B04", hudTitle);
                if (GUILayout.Button("Продолжить", GUILayout.Height(31)))
                    CloseArenaMenu();
                if (GUILayout.Button("Настроить состав", GUILayout.Height(31)))
                    ShowB04Page(B04MenuPage.Setup);
                if (GUILayout.Button("Завершить арену и начать новый забег", GUILayout.Height(31)))
                    action = MenuAction.LeaveB04;
                GUILayout.EndArea();
            }
            GUI.matrix = matrix;
            if (action != MenuAction.None)
                ApplyMenuAction(action);
        }

        private static void DrawMenuShade() =>
            FillRect(new Rect(0, 0, Screen.width / HudScale, Screen.height / HudScale), new Color(0, 0, 0, 0.48f));

        private MenuAction DrawB04Confirmation()
        {
            DrawMenuShade();
            BeginPanel(CurrentHudLayout.Menu, 14);
            GUILayout.Label("Тестовая арена B04", hudTitle);
            GUILayout.Label("Запуск арены завершит текущий забег. Его прогресс будет потерян.", hudSmall);
            var action = GUILayout.Button("Подтвердить запуск", GUILayout.Height(32))
                ? MenuAction.EnterB04 : MenuAction.None;
            if (GUILayout.Button("Отмена", GUILayout.Height(32)))
                ShowB04Page(B04MenuPage.Setup);
            GUILayout.EndArea();
            return action;
        }

        private MenuAction DrawB04Setup()
        {
            DrawMenuShade();
            float screenWidth = Screen.width / HudScale;
            float screenHeight = Screen.height / HudScale;
            float width = Mathf.Min(670, screenWidth - 24);
            float rowsHeight = Mathf.Min(245, b04Settings.Rows.Count * 25 + 6);
            const float controlsHeight = 250;
            float height = Mathf.Min(rowsHeight + controlsHeight, screenHeight - 24);
            BeginPanel(new Rect((screenWidth - width) / 2, (screenHeight - height) / 2, width, height), 14);
            GUILayout.Label("Тестовая арена B04", hudTitle);

            const float countWidth = 97f;
            GUILayout.BeginHorizontal();
            GUILayout.Label("Пресет", GUILayout.ExpandWidth(true));
            GUILayout.Label("Союзники", GUILayout.Width(countWidth));
            GUILayout.Label("Противники", GUILayout.Width(countWidth + 16));
            GUILayout.EndHorizontal();

            b04Scroll = GUILayout.BeginScrollView(b04Scroll, false, true, GUILayout.Height(Mathf.Max(40, height - controlsHeight)));
            foreach (var row in b04Settings.Rows)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(row.Preset.Id, GUILayout.ExpandWidth(true));
                row.Allies = GUILayout.TextField(row.Allies, GUILayout.Width(countWidth));
                row.Enemies = GUILayout.TextField(row.Enemies, GUILayout.Width(countWidth));
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Копировать союзников противнику"))
            {
                GUIUtility.keyboardControl = 0;
                b04Settings.CopyAllies();
            }
            if (GUILayout.Button("Восстановить стандартный состав"))
            {
                GUIUtility.keyboardControl = 0;
                b04Settings.RestoreStandardFleet();
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            b04Settings.Replenish = GUILayout.Toggle(b04Settings.Replenish, "Автоматически восполнять потери");
            GUILayout.FlexibleSpace();
            GUILayout.Label("Seed симуляции");
            b04Settings.Seed = GUILayout.TextField(b04Settings.Seed, GUILayout.Width(countWidth));
            GUILayout.EndHorizontal();

            string error = b04Settings.Validate(out long? allies, out long? enemies, out _);
            GUILayout.Label($"Союзники {B04Count(allies)}   ·   Противники {B04Count(enemies)}   ·   " +
                $"Всего {B04Count(allies + enemies)}", hudTitle);
            var color = GUI.contentColor;
            GUI.contentColor = CautionColor;
            GUILayout.Label(error ?? "Допустимо от 1 до 500 кораблей на каждой стороне.", hudSmall, GUILayout.Height(32));
            GUI.contentColor = color;

            GUILayout.BeginHorizontal();
            bool enabled = GUI.enabled;
            var action = MenuAction.None;
            GUI.enabled = enabled && error == null;
            if (GUILayout.Button("Запустить арену", GUILayout.Height(32)))
            {
                if (run.Survival != null && run.Allows(RunAction.EndRun))
                    ShowB04Page(B04MenuPage.Confirm);
                else
                    action = MenuAction.EnterB04;
            }
            GUI.enabled = enabled;
            if (GUILayout.Button("Назад", GUILayout.Height(32)))
                ShowB04Page(B04MenuPage.Menu);
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
            return action;
        }

        private static string B04Count(long? count) => count?.ToString("N0", Russian) ?? "—";
    }
}
