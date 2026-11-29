using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace FleetSurvival.Combat
{
    public sealed partial class MixedArena
    {
        private static readonly Color[] ApproachColors =
        {
            new(0.37f, 0.83f, 0.99f), new(1f, 0.73f, 0.35f), new(0.65f, 0.92f, 0.54f), new(0.87f, 0.65f, 1f)
        };
        private readonly HashSet<string> expandedWavePresets = new();
        private const int ApproachMapSize = 124;
        private WaveManifest diagnosticWave;
        private Texture2D waveApproachMap;
        private Vector2 waveScroll;
        private float enemyRosterTop = 300;

        private void ResetWaveHud()
        {
            waveScroll = Vector2.zero;
            expandedWavePresets.Clear();
            Destroy(waveApproachMap);
            waveApproachMap = null;
            diagnosticWave = null;
            if (run.Survival == null)
                return;
            var arguments = Environment.GetCommandLineArgs();
            int option = Array.IndexOf(arguments, "-wave-preview");
            if (option < 0)
                return;
            if (option + 1 >= arguments.Length ||
                !int.TryParse(arguments[option + 1], NumberStyles.None, CultureInfo.InvariantCulture, out int number) ||
                number < 1 || number > run.Survival.Wave.WaveCount)
            {
                Debug.LogWarning($"-wave-preview requires a wave number from 1 to {run.Survival.Wave.WaveCount}.");
                return;
            }
            diagnosticWave = WaveGenerator.Stock.Generate(41, number);
            section = SurvivalSection.Wave;
        }

        internal WaveManifest DisplayedWave => diagnosticWave ?? run?.Survival?.Wave;

        private bool DrawWavePreview(Rect area)
        {
            var wave = DisplayedWave;
            if (diagnosticWave == null && run.Survival.Phase == RunPhase.Active)
            {
                DrawActiveWave(area, run.Survival.Battle);
                return false;
            }
            if (wave == null)
            {
                GUILayout.BeginArea(area);
                GUILayout.Label(EndTitle(run.Survival.End), hudTitle);
                GUILayout.Label($"Пройдено волн · {run.Survival.CompletedWaves} / {run.Survival.WaveCount}");
                GUILayout.EndArea();
                return false;
            }

            GUILayout.BeginArea(area);
            GUILayout.BeginHorizontal();
            GUILayout.Label(diagnosticWave != null ? "Диагностический предпросмотр" :
                "ПРЕДСТОЯЩАЯ ВОЛНА", hudTitle);
            GUILayout.FlexibleSpace();
            GUILayout.Label(wave.IsFinal ? $"{wave.Number:D2} / {wave.WaveCount:D2} · ФИНАЛ" :
                $"{wave.Number:D2} / {wave.WaveCount:D2}", hudTitle, GUILayout.Width(wave.IsFinal ? 142 : 62));
            GUILayout.EndHorizontal();
            GUILayout.Label($"Целевой бюджет  {Br(wave.TargetBr)}     ·     Фактическая мощь  {Br(wave.ActualBr)}", hudSmall);
            GUILayout.Label($"Противников  {wave.Count:N0}     ·     Направлений  {wave.Directions.Count}");
            GUILayout.Space(6);

            waveScroll = GUILayout.BeginScrollView(waveScroll);
            GUILayout.BeginHorizontal();
            DrawApproaches(wave);
            GUILayout.Space(8);
            GUILayout.BeginVertical(GUI.skin.box, GUILayout.ExpandWidth(true));
            GUILayout.Label("Потенциальная награда", hudTitle);
            GUILayout.Label($"Уничтожение · {wave.KillReward.ToString("N0", Russian)}");
            GUILayout.Label($"Завершение · {wave.CompletionReward.ToString("N0", Russian)}");
            GUILayout.Label($"Всего · {wave.TotalReward.ToString("N0", Russian)} металлолома", hudSmall);
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
            GUILayout.Space(6);
            GUILayout.Label("Состав противников", hudTitle);
            foreach (var group in wave.Groups)
                DrawWaveGroup(group);
            GUILayout.EndScrollView();

            GUILayout.Space(7);
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && diagnosticWave == null && run.Allows(RunAction.StartBattle);
            bool start = GUILayout.Button("Начать волну", GUILayout.Height(30));
            GUI.enabled = enabled;
            GUILayout.EndArea();
            return start;
        }

        private void DrawActiveWave(Rect area, WaveBattle battle)
        {
            var wave = battle.Manifest;
            GUILayout.BeginArea(area);
            if (wave == null)
            {
                GUILayout.Label("Диагностический бой", hudTitle);
                GUILayout.EndArea();
                return;
            }
            GUILayout.Label($"ВОЛНА {wave.Number} / {wave.WaveCount}", hudTitle);
            GUILayout.Label(wave.IsFinal ? "Финальный бой" : "Активный бой");
            GUILayout.Space(10);
            GUILayout.Label($"Уничтожено · {battle.Destroyed} / {battle.Total}", hudTitle);
            Bar(battle.Progress, WorkColor);
            GUILayout.Label(battle.Progress.ToString("P1", Russian), hudRight);
            StatRow("Внутри арены", battle.InArena.ToString("N0", Russian));
            StatRow("За пределами арены", battle.Approaching.ToString("N0", Russian));
            StatRow("Ожидают появления", battle.Pending.ToString("N0", Russian));

            GUILayout.Space(12);
            GUILayout.Label("Оставшиеся противники по классам", hudTitle);
            foreach (var entry in battle.RemainingByClass)
                if (entry.Value > 0)
                    StatRow(entry.Key.Name, entry.Value.ToString("N0", Russian));

            GUILayout.Space(12);
            StatRow("Время боя", GameClock(battle.Seconds));
            StatRow("Получено", Scrap(battle.KillReward));
            StatRow("Бонус за завершение", Scrap(wave.CompletionReward));
            if (GUILayout.Button(enemiesExpanded ? "▾ Живые противники" : "▸ Живые противники", GUILayout.Height(26)))
            {
                enemiesExpanded = !enemiesExpanded;
                nextRosterSample = 0;
            }
            var rosterSpace = GUILayoutUtility.GetRect(1, 1000, 1, 1000, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            GUILayout.EndArea();
            if (Event.current.type == EventType.Repaint)
                enemyRosterTop = rosterSpace.y;
            if (enemiesExpanded)
            {
                var rosterArea = new Rect(area.x, area.y + enemyRosterTop, area.width, area.height - enemyRosterTop);
                DrawEnemyRoster(rosterArea);
            }
        }

        private void DrawApproaches(WaveManifest wave)
        {
            GUILayout.BeginVertical(GUI.skin.box, GUILayout.ExpandWidth(true));
            GUILayout.Label("Направления наступления", hudTitle);
            GUILayout.BeginHorizontal();
            var plane = GUILayoutUtility.GetRect(ApproachMapSize, ApproachMapSize,
                GUILayout.Width(ApproachMapSize), GUILayout.Height(ApproachMapSize));
            if (Event.current.type == EventType.Repaint)
            {
                if (waveApproachMap == null)
                    waveApproachMap = CreateApproachMap(wave);
                GUI.DrawTexture(plane, waveApproachMap);
            }
            GUILayout.BeginVertical();
            for (int i = 0; i < wave.Directions.Count; i++)
            {
                var approach = wave.Directions[i];
                var direction = approach.Outward;
                float azimuth = Mathf.Repeat(Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg, 360f);
                float elevation = Mathf.Asin(Mathf.Clamp(direction.y, -1, 1)) * Mathf.Rad2Deg;
                var previous = GUI.contentColor;
                GUI.contentColor = ApproachColors[i];
                GUILayout.Label($"{i + 1} · {approach.Count} кор.  ·  {azimuth:F0}° / {elevation:+0;-0;0}°", hudSmall);
                GUI.contentColor = previous;
            }
            GUILayout.Label("Азимут / угол возвышения", hudSmall);
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
        }

        private static Texture2D CreateApproachMap(WaveManifest wave)
        {
            var pixels = new Color32[ApproachMapSize * ApproachMapSize];
            var center = Vector2.one * (ApproachMapSize * 0.5f);
            const float radius = 51f;
            var previous = center + Vector2.right * radius;
            for (int k = 1; k <= 48; k++)
            {
                float angle = k * (Mathf.PI * 2f / 48);
                var next = center + radius * new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                DrawMapLine(pixels, previous, next, BorderColor);
                previous = next;
            }
            for (int i = 0; i < wave.Directions.Count; i++)
            {
                var direction = wave.Directions[i].Outward;
                var projection = new Vector2(direction.x, direction.z);
                var radial = projection.sqrMagnitude > 1e-8f ? projection.normalized : Vector2.up;
                float extent = Mathf.Lerp(radius * 0.52f, radius - 2f, projection.magnitude);
                var from = center + radial * extent;
                var to = center + radial * 11f;
                var wing = new Vector2(-radial.y, radial.x);
                var color = ApproachColors[i];
                DrawMapLine(pixels, from, to, color);
                DrawMapLine(pixels, to + radial * 7f + wing * 4f, to, color);
                DrawMapLine(pixels, to + radial * 7f - wing * 4f, to, color);
            }
            for (int y = -7; y <= 7; y++)
            {
                int halfWidth = Mathf.Abs(y) <= 3 ? 7 : 4;
                DrawMapLine(pixels, center + new Vector2(-halfWidth, y), center + new Vector2(halfWidth, y), WorkColor);
            }
            var texture = new Texture2D(ApproachMapSize, ApproachMapSize, TextureFormat.RGBA32, false)
                { name = "Wave approach map", wrapMode = TextureWrapMode.Clamp };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        private static void DrawMapLine(Color32[] pixels, Vector2 from, Vector2 to, Color32 color)
        {
            var delta = to - from;
            int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(Mathf.Abs(delta.x), Mathf.Abs(delta.y))));
            for (int i = 0; i <= steps; i++)
            {
                var point = from + delta * (i / (float)steps);
                int pixel = Mathf.RoundToInt(point.y) * ApproachMapSize + Mathf.RoundToInt(point.x);
                pixels[pixel] = color;
            }
        }

        private void DrawWaveGroup(WaveEnemyGroup group)
        {
            var preset = group.Preset;
            bool expanded = expandedWavePresets.Contains(preset.Id);
            GUILayout.BeginVertical(GUI.skin.box);
            if (GUILayout.Button($"{(expanded ? "▾" : "▸")}  {group.Class.Name} · {preset.Id}  ×{group.Count}", GUILayout.Height(25)))
            {
                if (!expandedWavePresets.Add(preset.Id))
                    expandedWavePresets.Remove(preset.Id);
            }
            GUILayout.Label($"{Br(preset.Rating.Actual)} / корабль    ·    {Br(group.ActualBr)} / группа", hudSmall);
            var weapons = preset.Weapons.GroupBy(item => item);
            GUILayout.Label(string.Join("   ·   ", weapons.Select(guns => $"{guns.Count()} × {guns.Key.Name}")), hudSmall);
            if (expanded)
            {
                var stats = preset.Stats;
                GUILayout.Label($"Корпус {stats.MaxHull:N0} HP  ·  Щиты {stats.MaxShield:N1} МДж  ·  " +
                    $"Восстановление {stats.ShieldRecoveryPerSecond:N2} МДж/с", hudSmall);
                GUILayout.Label($"Скорость {stats.Motion.NominalSpeed:N0} м/с  ·  " +
                    $"Энергия {stats.MaxWeaponEnergyJoules / Laser.JoulesPerMegajoule:N0} МДж  ·  " +
                    $"Генерация {stats.WeaponEnergyRecoveryPerSecond / Laser.JoulesPerMegajoule:N0} МВт", hudSmall);
                foreach (var guns in weapons)
                {
                    var gun = guns.Key.Weapon.Value;
                    double rate = 1000d * guns.Count() / gun.IntervalMilliseconds;
                    GUILayout.Label($"{guns.Key.Name} ×{guns.Count()}  ·  {gun.Range:N0} м  ·  " +
                        $"{gun.HullDamage:N0} HP / {gun.ShieldDamageMegajoules:N2} МДж за выстрел  ·  " +
                        $"{gun.HullDamage * rate:N0} HP/с / {gun.ShieldDamageMegajoules * rate:N2} МДж/с", hudSmall);
                }
                GUILayout.Label($"Модульная сетка {preset.Layout.Width}×{preset.Layout.Height}", hudSmall);
                for (int row = 0; row < preset.Layout.Height; row++)
                {
                    GUILayout.BeginHorizontal();
                    for (int column = 0; column < preset.Layout.Width; column++)
                    {
                        var cell = GUILayoutUtility.GetRect(15, 15, GUILayout.Width(15), GUILayout.Height(15));
                        FillRect(cell, BorderColor);
                        FillRect(new Rect(cell.x + 1, cell.y + 1, cell.width - 2, cell.height - 2), PanelColor);
                    }
                    GUILayout.EndHorizontal();
                }
            }
            GUILayout.EndVertical();
        }

        private static string Br(double rating) => rating.ToString("N2", Russian) + " BR";
    }
}
