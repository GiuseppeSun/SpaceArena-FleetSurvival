using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private bool showAi;
        private string currentAiDemo, aiNote = "";
        private string aiPriorities = "", aiCalibre = "", aiRange = "", aiConcentration = "2";
        private string aiRatingText = "400", aiShield = "", aiEnergy = "";
        private P3AiDiagnosticRating aiRating;
        private InstanceId aiEdited;
        private Vector2 aiScroll;
        private int aiTargetIndex;

        private IEnumerator CaptureAiScreenshot(string path)
        {
            yield return new WaitForEndOfFrame();
            yield return new WaitForEndOfFrame();
            int width = Screen.width, height = Screen.height;
            var frame = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                frame.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                var pixels = frame.GetPixels32();
                int imageBytes = pixels.Length * 4;
                const int headerBytes = 54;
                using var output = new BinaryWriter(File.Create(path));
                // A bottom-up uncompressed BMP matches the framebuffer's row order.
                output.Write((ushort)0x4D42);
                output.Write(imageBytes + headerBytes);
                output.Write(0);
                output.Write(headerBytes);
                output.Write(40);
                output.Write(width);
                output.Write(height);
                output.Write((ushort)1);
                output.Write((ushort)32);
                output.Write(0);
                output.Write(imageBytes);
                for (int i = 0; i < 4; i++) output.Write(0);
                foreach (var pixel in pixels)
                    output.Write(pixel.b | (uint)pixel.g << 8 | (uint)pixel.r << 16 | 0xFF000000);
            }
            finally { Destroy(frame); }
        }

        private static FleetHull[] ConcentrationHulls(FleetHull hull) => Enumerable.Repeat(hull, 8).ToArray();

        private float AiOverviewSize => currentAiDemo == "concentration" ? 5000 : 3600;

        private void FrameAiScenario()
        {
            float z = currentAiDemo == "concentration" ? 4250 : -200;
            var center = new Vector3(-AiOverviewSize * view.aspect * 0.53f, 9000, z);
            view.transform.SetPositionAndRotation(center, Quaternion.LookRotation(Vector3.down, Vector3.forward));
        }

        private static ShipSide AiDemoSide(int index, string demo) =>
            (demo == "concentration" ? index >= 6 : index is 1 or 2 or 5) ? ShipSide.Enemy : ShipSide.Player;

        private static ShipKinematics AiDemoPose(int index, string demo)
        {
            Vector3 position = demo == "concentration"
                ? index < 6 ? new Vector3((index - 3) * 100, 0, 0) : new Vector3(0, 0, 7000 + (index - 6) * 1500)
                : index switch
            {
                0 => new(-450, 0, -1800),
                1 => new(-430, 0, 900),
                2 => new(450, 0, 1700),
                3 => new(120, 0, -1700),
                4 => new(900, 0, -2400),
                5 => new(-180, 0, 2700),
                _ => new(-1400, 0, -3100)
            };
            var orientation = AiDemoSide(index, demo) == ShipSide.Enemy ? Quaternion.Euler(0, 180, 0) : Quaternion.identity;
            return new ShipKinematics(position, orientation, Vector3.zero, Vector3.zero);
        }

        private void StartAiDemo(string name)
        {
            currentAiDemo = name is "retreat" or "mixed" or "range" or "concentration" ? name : "targeting";
            bool mixed = currentAiDemo == "mixed";
            if (mixed)
                StartEquipmentDemo(mixed: true);
            else
                ResetFleet(aiDemo: currentAiDemo);

            if (mixed)
            {
                ArmAiGuidedWeapons();
            }
            if (currentAiDemo == "range")
                ArmAiRangeFixture();

            var profiles = SurvivalCatalog.Stock.AiProfiles;
            aiRating = new P3AiDiagnosticRating();
            var ai = weaponRun.EnableAi(aiRating);
            foreach (var entry in ships)
            {
                var ship = entry.Motor.Snapshot;
                aiRating.Set(ship.Id, ship.Side == ShipSide.Enemy ? 1000 : 400);
                if (!ai.Configure(entry.Battery, profiles.DefaultFor(entry.Hull.Class)))
                    throw new InvalidOperationException("Could not configure the C1 diagnostic carrier.");
                if (!mixed)
                {
                    var r = ship.Stats.P3Resources;
                    run.TrySetP3Resources(ship.Id, new P3ResourceProfile(r.MaxHullHP, r.MaxShieldF, 0,
                        r.ShieldRecoveryDelaySeconds, r.MaxWeaponEnergyMJ, 0));
                }
            }

            int focus = currentAiDemo switch { "targeting" or "concentration" => 0, "range" => 6, _ => 3 };
            Select(focus);
            var selectedShip = ships[focus].Motor.Snapshot;
            if (currentAiDemo == "retreat")
            {
                StepGuided(25);
                run.TrySetDiagnosticP3Shield(selectedShip.Id, selectedShip.Stats.MaxShield * 0.2f);
            }
            if (mixed)
                ai.SetForcedAttackTarget(selectedShip.Id, ships[5].Motor.Snapshot.Id);

            StepGuided(currentAiDemo == "retreat" ? 25 : 50);
            Overview();
            showEquipment = showModules = showFire = showWeapons = showBallistics = showGuided = false;
            showAi = true;
            aiEdited = default;
            aiNote = "";
            var result = ai.Capture(selectedShip.Id);
            Debug.Log($"FS-P3-C1 {currentAiDemo} ready: participants={ai.Count}, target={result.Task.Target.Value}, " +
                $"mode={result.Intent.Mode}, calibre={result.Loadout.Calibre}, " +
                $"resourceChecks={ai.Metrics.ResourceChecks}, localRequests={ai.Metrics.LocalRequests}.");
        }

        private void ArmAiGuidedWeapons()
        {
            var guided = SurvivalCatalog.Stock.GuidedWeapons.Models;
            for (int i = 0; i < guided.Count && i < 2; i++)
            {
                var model = guided[i];
                var mount = ships[i + 3].Battery.Mounts.FirstOrDefault(candidate =>
                    P3WeaponModel.Fits(model.Calibre, candidate.Definition.Calibre));
                if (mount != null)
                    weaponRun.EquipVolley(mount, model, model.BaseStats, 1);
            }
        }

        private void ArmAiRangeFixture()
        {
            var model = SurvivalCatalog.Stock.DiagnosticWeapons.Models[(int)InstallationCalibre.M];
            var baseline = model.BaseStats;
            float[] ranges = { 6000, 4500, 8000 };
            int index = 0;
            foreach (var mount in ships[6].Battery.Mounts)
            {
                for (int slot = 0; slot < mount.Definition.Barrels; slot++)
                    weaponRun.Equip(mount, slot, null);
                if (mount.Definition.Calibre != InstallationCalibre.XL || index == ranges.Length)
                    continue;
                var stats = new P3WeaponStats(baseline.ShotCostMJ, baseline.RoundsPerMinute, ranges[index++],
                    baseline.SpeedMetresPerSecond, baseline.ShieldDamageF, baseline.HullDamageHP);
                if (!weaponRun.EquipVolley(mount, model, stats, 1))
                    throw new InvalidOperationException("Could not equip the C1 range fixture.");
            }
        }

        private void DrawAi()
        {
            GUILayout.BeginArea(new Rect(16, 79, Mathf.Min(790, Screen.width - 32), Screen.height - 98), GUI.skin.box);
            aiScroll = GUILayout.BeginScrollView(aiScroll);
            GUILayout.BeginHorizontal();
            string restart = null;
            if (GUILayout.Button("Цели")) restart = "targeting";
            if (GUILayout.Button("Отход")) restart = "retreat";
            if (GUILayout.Button("Смешанный бой")) restart = "mixed";
            if (GUILayout.Button("Дальность")) restart = "range";
            if (GUILayout.Button("Концентрация BR")) restart = "concentration";
            if (GUILayout.Button("Сброс сценария")) restart = currentAiDemo ?? "targeting";
            if (GUILayout.Button("1 физический тик")) StepGuided(1);
            if (GUILayout.Button("1 оружейный тик")) StepWeapons();
            GUILayout.EndHorizontal();

            var entry = ships[selected];
            var ship = entry.Motor.Snapshot;
            var ai = weaponRun.Ai;
            var state = ai?.Capture(ship.Id);
            if (state == null)
                GUILayout.Label("Выберите сценарий. Состояние доступно для живых кораблей.");
            else
            {
                if (ship.Id != aiEdited)
                    LoadAiInputs(state, ship);
                DrawAiStatus(state, ship, ai);
                DrawAiControls(entry, state, ship, ai);
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();

            if (state != null)
                DrawAiIntent(state.Intent, ship.Kinematics.Position);
            if (restart != null)
                StartAiDemo(restart);
        }

        private void LoadAiInputs(P3AiSnapshot state, in ShipSnapshot ship)
        {
            aiEdited = ship.Id;
            aiPriorities = string.Join(",", state.Profile.Priorities);
            aiCalibre = state.Profile.CalibreOverride?.ToString() ?? "";
            aiRange = state.Profile.RangeOverride?.ToString("G9", CultureInfo.InvariantCulture) ?? "";
            aiConcentration = state.Profile.Concentration.ToString("G9", CultureInfo.InvariantCulture);
            aiRatingText = aiRating.TryGet(ship.Id, out double rating) ? rating.ToString("G9", CultureInfo.InvariantCulture) : "";
            aiShield = ship.Resources.Shield.ToString("G9", CultureInfo.InvariantCulture);
            aiEnergy = ship.P3WeaponEnergyMJ.ToString("G9", CultureInfo.InvariantCulture);
            aiTargetIndex = 0;
        }

        private void DrawAiStatus(P3AiSnapshot state, in ShipSnapshot ship, P3AiRun ai)
        {
            GUILayout.Label($"{ship.Configuration.Hull.DisplayName} · {state.Profile.Behavior} · {state.Intent.Mode}" +
                $" · главный калибр {state.Loadout.Calibre?.ToString() ?? "—"} ({state.Loadout.Source})" +
                $" · рабочая дальность {state.Intent.WorkingRange?.ToString("G5") ?? "—"} м");
            GUILayout.Label($"Основная цель {AiName(state.Task.Target)} · {state.Task.Source} / {state.LastTargetReason}" +
                $" · BR {state.Concentration} · прямой приказ {AiName(state.ForcedAttackTarget)}");
            GUILayout.Label($"Щит {ship.Resources.Shield:g7}/{ship.Stats.MaxShield:g7} Ф" +
                $" · энергия {ship.P3WeaponEnergyMJ:g7}/{ship.Stats.P3Resources.MaxWeaponEnergyMJ:g7} МДж" +
                $" · отход {state.RetreatReason} · сохранена цель {AiName(state.SavedTask.Target)}");
            var direction = state.Intent.RetreatDirection;
            var orientation = state.Intent.PreferredOrientation;
            GUILayout.Label($"Направление отхода {direction.ToString("F2")}" +
                $" · предпочтительный курс {(orientation.HasValue ? (orientation.Value * Vector3.forward).ToString("F2") : "—")}");
            GUILayout.Label($"Следующие тики · ресурсы {state.NextResource}, поиск {state.NextSearch}, " +
                $"переоценка {state.NextReassessment}, оружие {state.NextLocal}");
            foreach (var entry in ships)
            {
                var other = entry.Motor.Snapshot;
                if (other.Side != ship.Side && other.Resources.LifeStatus == ShipLifeStatus.Alive)
                    GUILayout.Label($"{AiName(other.Id)} · {P3AiGeometry.Distance(ship.Kinematics.Position, other.Kinematics.Position):F0} м" +
                        $" · назначено {ai.AssignedTo(other.Id, ship.Side):g7} BR");
            }
            var mounts = ships[selected].Battery.Mounts;
            for (int i = 0; i < mounts.Count; i++)
            {
                var mount = mounts[i];
                GUILayout.Label($"{state.LocalTargets[i].Mount} · {mount.EquippedCount} стволов" +
                    $" · {mount.EquippedWeapon?.Model.Calibre.ToString() ?? "—"}" +
                    $" · {mount.EquippedWeapon?.Stats.RangeMetres.ToString("G5") ?? "—"} м · {AiName(state.LocalTargets[i].Target)}" +
                    $" · {mount.Phase(run.Movement.StepNumber)}");
            }
        }

        private void DrawAiIntent(in P3AiIntent intent, Vector3 position)
        {
            if (intent.RetreatDirection != Vector3.zero)
                DrawBarrelSegment(position, position + intent.RetreatDirection * 850, Color.yellow, 4);
            if (intent.PreferredOrientation is { } orientation)
                DrawBarrelSegment(position, position + (orientation * Vector3.forward) * 700, Color.cyan, 3);
        }

        private void DrawAiControls(Entry entry, P3AiSnapshot state, in ShipSnapshot ship, P3AiRun ai)
        {
            GUILayout.BeginHorizontal();
            foreach (var profile in SurvivalCatalog.Stock.AiProfiles.Profiles)
                if (profile.Allows(entry.Hull.Class) && GUILayout.Button(profile.Behavior.ToString()))
                {
                    ai.Configure(entry.Battery, profile);
                    aiEdited = default;
                }
            bool manual = GUILayout.Toggle(entry.Battery.Piloted, "Ручное управление");
            if (manual != entry.Battery.Piloted)
            {
                if (pilot != null)
                    TogglePilot(entry);
                else
                {
                    ai.SetManualOverride(ship.Id, manual);
                    entry.Motor.Command = default;
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("Приоритеты");
            aiPriorities = GUILayout.TextField(aiPriorities, GUILayout.MinWidth(110));
            GUILayout.Label("Калибр");
            aiCalibre = GUILayout.TextField(aiCalibre, GUILayout.Width(44));
            GUILayout.Label("Дальность, м");
            aiRange = GUILayout.TextField(aiRange, GUILayout.Width(74));
            GUILayout.Label("Коэф. BR");
            aiConcentration = GUILayout.TextField(aiConcentration, GUILayout.Width(55));
            if (GUILayout.Button("Применить"))
                ApplyAiOverrides(entry, state.Profile, ai);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("BR");
            aiRatingText = GUILayout.TextField(aiRatingText, GUILayout.Width(75));
            if (GUILayout.Button("Задать BR"))
                aiNote = TryNumber(aiRatingText, out double br) && aiRating.Set(ship.Id, br) ? "BR принят." : "Требуется положительный BR.";
            GUILayout.Label("Щит, Ф");
            aiShield = GUILayout.TextField(aiShield, GUILayout.Width(100));
            GUILayout.Label("Энергия, МДж");
            aiEnergy = GUILayout.TextField(aiEnergy, GUILayout.Width(88));
            if (GUILayout.Button("Задать ресурсы"))
                aiNote = SetAiResources(ship) ? "Ресурсы приняты." : "Ресурсы выходят за допустимые максимумы.";
            GUILayout.EndHorizontal();

            var side = ship.Side;
            var enemies = ships.Where(other => other.Motor.Snapshot.Side != side &&
                other.Motor.Snapshot.Resources.LifeStatus == ShipLifeStatus.Alive).ToArray();
            if (enemies.Length > 0)
            {
                GUILayout.BeginHorizontal();
                aiTargetIndex = GUILayout.SelectionGrid(Mathf.Clamp(aiTargetIndex, 0, enemies.Length - 1),
                    enemies.Select(other => AiName(other.Motor.Snapshot.Id)).ToArray(), enemies.Length);
                if (GUILayout.Button("Назначить прямую цель"))
                    ai.SetForcedAttackTarget(ship.Id, enemies[aiTargetIndex].Motor.Snapshot.Id);
                GUILayout.EndHorizontal();
            }
            if (GUILayout.Button("Очистить прямую цель"))
                ai.SetForcedAttackTarget(ship.Id, default);
            if (!string.IsNullOrEmpty(aiNote))
                GUILayout.Label(aiNote);
        }

        private bool SetAiResources(in ShipSnapshot ship)
        {
            if (!TryNumber(aiShield, out double shield) || !TryNumber(aiEnergy, out double energy) ||
                !double.IsFinite(shield) || !double.IsFinite(energy) ||
                shield < 0 || shield > ship.Stats.MaxShield || energy < 0 ||
                energy > ship.Stats.P3Resources.MaxWeaponEnergyMJ)
                return false;
            return run.TrySetDiagnosticP3Shield(ship.Id, (float)shield) && run.TrySetDiagnosticP3Energy(ship.Id, energy);
        }

        private void ApplyAiOverrides(Entry entry, P3AiProfile profile, P3AiRun ai)
        {
            try
            {
                T Parse<T>(string text) where T : struct, Enum =>
                    Enum.TryParse(text, out T parsed) && parsed.ToString() == text
                        ? parsed : throw new InvalidOperationException($"Некорректное значение {text}.");
                var categories = aiPriorities.Length == 0 ? Array.Empty<P3ModuleCarrier>() :
                    Array.ConvertAll(aiPriorities.Split(','), item => Parse<P3ModuleCarrier>(item.Trim()));
                InstallationCalibre? calibre = aiCalibre.Length == 0 ? null : Parse<InstallationCalibre>(aiCalibre.Trim());
                double? range = aiRange.Length == 0 ? null :
                    TryNumber(aiRange, out double parsedRange) ? parsedRange : double.NaN;
                double concentration = TryNumber(aiConcentration, out double value) ? value : double.NaN;
                var configured = profile.WithDiagnostics(categories, calibre, range, concentration);
                aiNote = ai.Configure(entry.Battery, configured) ? "Настройки приняты." : "Профиль несовместим с корпусом.";
            }
            catch (InvalidOperationException failure)
            {
                aiNote = failure.Message;
            }
        }

        private string AiName(InstanceId id)
        {
            if (previewBattle != null)
                return previewBattle.CarrierName(id);
            if (!id.IsValid)
                return "—";
            foreach (var entry in ships)
                if (entry.Motor.Snapshot.Id == id)
                    return currentAiDemo == "concentration" ? $"#{id.Value}" : entry.View.Identifier;
            return id.Value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
