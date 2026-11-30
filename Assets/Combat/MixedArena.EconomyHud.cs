using System.Collections.Generic;
using UnityEngine;
using BigInteger = System.Numerics.BigInteger;

namespace FleetSurvival.Combat
{
    public sealed partial class MixedArena
    {
        private bool economyOpen;
        private readonly HashSet<KeyCode> survivalKeys = new();

        private bool ReadSurvivalKeys(Event input)
        {
            var key = input.keyCode;
            if (key is not (KeyCode.F6 or KeyCode.F10 or KeyCode.UpArrow or KeyCode.DownArrow or KeyCode.Space) ||
                input.type is not (EventType.KeyDown or EventType.KeyUp))
                return false;

            if (input.type == EventType.KeyUp)
                survivalKeys.Remove(key);
            else if (survivalKeys.Add(key))
            {
                if (key == KeyCode.F6)
                {
                    if (manualB04 != null)
                        SetTimeTestsVisible(!showTimeTests);
                    else
                        ToggleSurvivalDiagnostics();
                }
                else if (key == KeyCode.F10)
                    ToggleSurvivalHud();
                else if (run.Allows(RunAction.ChangeTime))
                {
                    if (key == KeyCode.Space)
                        ToggleTimePause();
                    else
                        simulationTime.ChangeSpeed(key == KeyCode.UpArrow ? 1 : -1);
                }
            }
            input.Use();
            return true;
        }

        private static Rect EconomyArea(in HudLayout layout) => new(layout.Top.x, layout.Top.yMax + 9, 438, 490);

        private void DrawEconomy(Rect area)
        {
            var economy = run.Survival.Economy;
            BeginPanel(area, 14);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Экономика забега", hudTitle);
            if (GUILayout.Button("Закрыть", GUILayout.Width(84)))
                economyOpen = false;
            GUILayout.EndHorizontal();
            StatRow("Текущий баланс", Scrap(economy.Balance));
            if (economy.DiagnosticAdjustment != BigInteger.Zero)
                StatRow("Диагностическая корректировка", Scrap(economy.DiagnosticAdjustment));
            GUILayout.Space(8);
            GUILayout.Label("Поступления", hudTitle);
            StatRow("Начальный капитал", Scrap(economy.StartingCapital));
            StatRow("Награды за уничтожение", Scrap(economy.KillIncome));
            StatRow("Бонусы за завершение волн", Scrap(economy.CompletionIncome));
            StatRow("Всего поступлений", Scrap(economy.TotalIncome));

            GUILayout.Space(8);
            GUILayout.Label("Расходы", hudTitle);
            var total = economy.TotalExpenses;
            foreach (var item in ExpenseRows)
            {
                var amount = economy.Expense(item.Category);
                var percent = total.IsZero ? 0 : (int)(amount * 1000 / total) / 10m;
                GUILayout.BeginHorizontal();
                var marker = GUILayoutUtility.GetRect(14, 19, GUILayout.Width(14), GUILayout.Height(19));
                FillRect(new Rect(marker.x + 2, marker.y + 5, 9, 9), item.Color);
                GUILayout.Label(item.Label);
                GUILayout.Label($"{Scrap(amount)}   ·   {percent.ToString("0.#", Russian)} %", hudRight);
                GUILayout.EndHorizontal();
            }
            StatRow("Всего расходов", Scrap(total));
            GUILayout.Space(5);
            var bar = GUILayoutUtility.GetRect(10, 12, GUILayout.ExpandWidth(true));
            FillRect(bar, BorderColor);
            if (!total.IsZero)
            {
                BigInteger cumulative = 0;
                float edge = bar.x;
                foreach (var item in ExpenseRows)
                {
                    cumulative += economy.Expense(item.Category);
                    float next = bar.x + bar.width * (int)(cumulative * 10_000 / total) / 10_000f;
                    FillRect(new Rect(edge, bar.y, next - edge, bar.height), item.Color);
                    edge = next;
                }
            }
            GUILayout.EndArea();
        }

        private void ToggleSurvivalHud()
        {
            hudHidden = !hudHidden;
            ResetCommandInput();
            if (SurvivalOverlayOpen)
                SetCapture(false);
        }

        private void OpenSurvivalMenu()
        {
            if (!survivalMenu)
            {
                menuAction = MenuAction.None;
                b04Page = B04MenuPage.Menu;
                survivalKeys.Clear();
                ResetCommandInput();
            }
            survivalMenu = true;
            SetCapture(false);
        }

        private MenuAction RequestMenuAction(MenuAction action)
        {
            menuAction = action;
            return MenuAction.None;
        }

        private bool ConfirmApplicationQuit()
        {
            if (quitConfirmed || trial?.Finished == true || Application.isBatchMode ||
                run?.Allows(RunAction.EndRun) != true || run.Survival == null)
                return true;
            OpenSurvivalMenu();
            b04Page = B04MenuPage.Menu;
            menuAction = MenuAction.Exit;
            return false;
        }

        private Rect MemoryAlertArea(in HudLayout layout) =>
            new(layout.Top.center.x - 252, hudHidden ? layout.Top.y : layout.Top.yMax + 8, 504, 28);

        private void DrawMemoryAlert(in HudLayout layout)
        {
            if (!simulationTime.MemoryPause)
                return;
            var color = GUI.contentColor;
            GUI.contentColor = CautionColor;
            GUI.Box(MemoryAlertArea(layout), "Симуляция остановлена: критическая нехватка памяти · Space — повторить");
            GUI.contentColor = color;
        }
    }
}
