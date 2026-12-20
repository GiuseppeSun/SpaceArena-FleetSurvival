using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private const int WaveSeed = 41;
        private static readonly P3WaveRules WaveRules = new(6, 3, 32, 200, 125, 150, .15m, 1.6m, 1.25m, 1.1m, 1.2m, 4);
        private P3WaveRun waves;
        private P3Progress progress;
        private string profilePath, runId;
        private bool savePending, snapshotPending, exitBlocked, discardOnExit;
        private System.Threading.Tasks.Task snapshotWrite;
        private string SnapshotPath => profilePath + "." + runId + ".run";
        private static bool SaveFailure(Exception ex) => ex is IOException or UnauthorizedAccessException
            or System.Runtime.Serialization.SerializationException or NotSupportedException;
        private int difficulty = 1;
        private P3WavePlan preview;
        private readonly Dictionary<string, RatingInput> enemyInputs = new();
        private readonly Collider[] waveObstacles = new Collider[1];
        private readonly Dictionary<InstanceId, P3WaveEntry> waveShips = new();

        private void StartWaveDemo()
        {
            var args = Environment.GetCommandLineArgs();
            bool verify = Array.IndexOf(args, "-fleet-e-verify") >= 0;
            bool verifyResume = Array.IndexOf(args, "-fleet-f3-verify") >= 0;
            int profile = Array.IndexOf(args, "-fleet-profile-dir");
            profilePath = verify || verifyResume ? Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N") + ".json")
                : Path.Combine(Application.persistentDataPath, "fs-p3-e-profile.json");
            try
            {
                if (!verify && !verifyResume && profile >= 0 && profile + 1 < args.Length)
                    profilePath = Path.Combine(Directory.CreateDirectory(args[profile + 1]).FullName,
                        "fs-p3-e-profile.json");
                profilePath = Path.GetFullPath(profilePath);
                progress = P3Progress.Read(profilePath);
                if (!verify && !verifyResume) resumePath = FindResumePath();
            }
            catch (Exception ex) when (SaveFailure(ex))
            {
                workshopMessage = $"Профиль недоступен: {ex.Message}";
                return;
            }
            waves = new P3WaveRun(Yard);
            weaponRun.EnableAi(weaponRun.Ratings);
            weaponRun.EnableManeuvers(WaveSeed);
            foreach (var entry in ships) ConfigureWaveAi(entry);
            view.orthographicSize = AiOverviewSize;
            Overview();
            runId = Guid.NewGuid().ToString("N");
            BindWaveRun();
            if (verifyResume) StartCoroutine(VerifyLiveBattle());
            else if (verify) StartCoroutine(VerifyWaves());
            else Application.wantsToQuit += SaveBeforeExit;
        }

        private void BindWaveRun()
        {
            run.Destroyed += RecordWaveLoss;
            run.StepCompleted += ResolveWaveStep;
        }

        private bool CallPreview()
        {
            if (!progress.Active)
            {
                SaveProfile();
                if (savePending) return false;
            }
            if (!progress.Active && (!progress.Begin(difficulty) ||
                !Yard.ApplyStartBonus(progress.EconomyLevel, progress.IndustryLevel))) return false;
            if (!waves.Call(preview)) return false;
            Debug.Log($"WAVE-CALLED {preview.Number} enemies={preview.Entries.Count}");
            return true;
        }

        private System.Collections.IEnumerator VerifyWaves()
        {
            yield return null;
            int exit = 1;
            try
            {
                run.Movement.Paused = false;
                for (int wave = 1; wave <= WaveRules.FinalWave + 1; wave++)
                {
                    preview = MakePreview();
                    if (!CallPreview()) throw new InvalidOperationException("Wave call failed");
                    int ticks = 0;
                    while (waves.Phase == P3RunPhase.Battle)
                    {
                        if (++ticks > 500) throw new InvalidOperationException($"Wave {wave} stalled");
                        foreach (var id in waveShips.Keys)
                            run.QueueP3DiagnosticHit(id, float.MaxValue, float.MaxValue);
                        run.AdvanceStep();
                    }
                    if (waves.CompletedWaves != wave || waveShips.Count != 0)
                        throw new InvalidOperationException("Incomplete roster");
                    CompleteSnapshot();
                    var copy = P3WaveRun.ReadRun(SnapshotPath, progress, WaveRules.Version);
                    if (copy == null || snapshotPending || copy.Id != runId || copy.Run.CompletedWaves != wave ||
                        copy.Yard.Balance != Yard.Balance) throw new InvalidOperationException("Wave snapshot failed");
                    Debug.Log($"WAVE {wave} BR={waves.DestroyedBr} stock={Yard.Stock.Count()}");
                    if (wave == WaveRules.FinalWave && (!waves.Won || !waves.ContinueEndless()))
                        throw new InvalidOperationException("Victory transition failed");
                }
                Yard.HitBase(Yard.MaxHull);
                run.AdvanceStep();
                var saved = P3Progress.Read(profilePath);
                if (savePending || !waves.Defeated || !waves.Won || waves.EndlessWaves != 1 ||
                    saved.Unlocked != 2 || saved.Balance <= 0 || saved.Balance != progress.Balance ||
                    saved.Templates.Count == 0) throw new InvalidOperationException("Profile verification failed");
                Debug.Log("WAVES-PASS");
                exit = 0;
            }
            catch (Exception ex) { Debug.LogError($"WAVES-FAIL {ex}"); }
            finally
            {
                foreach (string file in new[] { profilePath, SnapshotPath })
                    foreach (string suffix in new[] { "", ".bak", ".tmp", ".commit" })
                        File.Delete(file + suffix);
            }
            Application.Quit(exit);
        }

        private void ConfigureWaveAi(Entry entry)
        {
            if (!weaponRun.Ai.Configure(entry.Battery, SurvivalCatalog.Stock.AiProfiles.DefaultFor(entry.Hull.Class)))
                throw new InvalidOperationException("Failed to configure ship AI.");
        }

        internal static RatingInput EnemyInput(FleetHull hull, bool boss, int difficulty)
        {
            var input = P3Rating.Reference(hull);
            var baseline = input.Ship.P3Resources;
            double power = 1 + .10 * (difficulty - 1) + (boss ? .45 : 0);
            var resources = new P3ResourceProfile((float)(baseline.MaxHullHP * power),
                (float)(baseline.MaxShieldF * power), baseline.ShieldRecoveryFPerSecond,
                baseline.ShieldRecoveryDelaySeconds, baseline.MaxWeaponEnergyMJ, baseline.GeneratorPowerMW);
            return input with { Ship = new ShipStats(input.Ship.Motion, resources) };
        }

        private P3WavePlan MakePreview()
        {
            var rating = new P3Rating(RatingProfile.Default);
            var hulls = SurvivalCatalog.Stock.FleetHulls.Ships;
            var designs = new List<P3EnemyDesign>();
            enemyInputs.Clear();
            for (int i = 0; i < hulls.Count; i++)
            {
                AddDesign(i, false);
                AddDesign(i, true);
            }

            void AddDesign(int index, bool boss)
            {
                string key = (boss ? "boss." : "regular.") + index;
                var input = EnemyInput(hulls[index], boss, difficulty);
                enemyInputs.Add(key, input);
                designs.Add(new P3EnemyDesign(key, index, 1 + index, rating.Calculate(input).Freeze(), boss));
            }
            return P3WavePlanner.Generate(WaveSeed, waves.CompletedWaves + 1, difficulty, waves.Endless, WaveRules, designs);
        }

        private bool SpawnWaveEntry(P3WaveEntry row)
        {
            var hull = SurvivalCatalog.Stock.FleetHulls.Ships[row.Design.Hull];
            var direction = Quaternion.Euler(0, row.Direction * 90, 0) * Vector3.forward;
            var pos = direction * (2000 + row.Id * 55);
            var pose = new ShipKinematics(pos, Quaternion.LookRotation(-direction), Vector3.zero, Vector3.zero);
            var input = enemyInputs[row.Design.Key];
            if (!run.Movement.IsSpawnFree(pos, pose.Orientation, input.Ship.Motion, waveObstacles))
                return false;
            var entry = SpawnDiagnosticHull(hull, pose, ShipSide.Enemy, input.Ship);
            var id = entry.Motor.Snapshot.Id;
            for (int i = 0; i < input.Guns.Count; i++)
            {
                var mount = entry.Battery.Mounts[i];
                for (int slot = 1; slot < mount.Definition.Barrels; slot++)
                    weaponRun.Equip(mount, slot, null);
                if (!weaponRun.Equip(mount, 0, input.Guns[i].Model))
                    throw new InvalidOperationException("Failed to apply enemy loadout.");
            }
            var actual = weaponRun.Ratings.Read(id);
            if (actual == null || Math.Abs(actual.Total - row.Design.Rating.Value) > .001)
                throw new InvalidOperationException($"Wave BR mismatch for {row.Design.Key}");
            ConfigureWaveAi(entry);
            waveShips.Add(id, row);
            return true;
        }

        private void RecordWaveLoss(CombatDamage loss)
        {
            if (!waveShips.TryGetValue(loss.After.Id, out var enemy) || !waves.Kill(enemy.Id)) return;
            waveShips.Remove(loss.After.Id);
            var loot = P3WaveLoot.Roll(WaveSeed, waves.Plan.Number, enemy, outfitting.Modules);
            for (int i = 0; i < loot.Length; i++)
                Yard.ReceiveTrophy(TrophyId(enemy.Id * 4 + i), loot[i].Model, loot[i].Rarity);
            string blueprint = P3WaveLoot.Blueprint(WaveSeed, waves.Plan.Number, enemy, outfitting.Modules);
            if (blueprint != null) Yard.Reward(TrophyId(enemy.Id * 4 + 3), blueprint, true);
        }

        private long TrophyId(int ordinal) => (long)waves.Plan.Number * 1000 + ordinal;

        private void ResolveWaveStep()
        {
            bool completed = waves.CloseStep();
            if (completed)
            {
                Debug.Log($"WAVE-COMPLETE {waves.CompletedWaves} tick={run.Movement.StepNumber}");
                preview = null;
                var trophy = P3WaveLoot.BossAward(WaveSeed, waves.Plan, outfitting.Modules);
                if (trophy != null) Yard.ReceiveTrophy(TrophyId(0), trophy.Model, trophy.Rarity);
                if (waves.Phase == P3RunPhase.VictoryChoice)
                {
                    progress.RecordVictory(difficulty);
                    SaveProfile();
                }
                SaveSnapshot();
            }
            if (waves.Phase == P3RunPhase.Finished)
            {
                if (progress.Active) FinishWaveDemo();
                return;
            }
            if (waves.Phase == P3RunPhase.Battle)
            {
                int threshold = waves.Plan.Profile == P3WaveProfile.Patrol ? 0 : 1;
                waves.Release(3, threshold, run.Movement.Paused, SpawnWaveEntry);
            }
        }

        private void FinishWaveDemo()
        {
            if (waves.Phase != P3RunPhase.Finished) waves.CloseStep();
            foreach (var plan in Yard.Plans)
                progress.Remember(P3Template.Capture($"Корпус {plan.Hull}, пресет {plan.Id}", plan, Yard, "", false));
            CompleteSnapshot();
            waves.End();
            snapshotPending = false;
            run.Movement.Paused = true;
            if (progress.Finish(runId, difficulty, waves)) SaveProfile();
        }

        private void SaveProfile()
        {
            try
            {
                progress.Save(profilePath);
                savePending = false;
                workshopMessage = "Профиль сохранён";
            }
            catch (Exception ex) when (SaveFailure(ex))
            {
                savePending = true;
                workshopMessage = $"Запись профиля: {ex.Message}";
            }
        }

        private void CompleteSnapshot()
        {
            if (snapshotWrite == null) return;
            try { snapshotWrite.GetAwaiter().GetResult(); }
            catch (Exception ex) when (SaveFailure(ex) || ex is InvalidOperationException)
            {
                snapshotPending = true;
                workshopMessage = $"Запись забега: {ex.Message}";
            }
            finally { snapshotWrite = null; }
        }

        private void SaveSnapshot()
        {
            CompleteSnapshot();
            try
            {
                snapshotWrite = waves.SaveRun(SnapshotPath, progress, runId, WaveSeed, difficulty,
                    WaveRules.Version, CaptureLiveBattle());
                snapshotPending = false;
            }
            catch (Exception ex) when (SaveFailure(ex) || ex is InvalidOperationException)
            {
                snapshotPending = true;
                workshopMessage = $"Запись забега: {ex.Message}";
            }
        }

        private bool SaveBeforeExit()
        {
            if (discardOnExit) return true;
            if (savePending) SaveProfile();
            if (progress.Active) SaveSnapshot();
            CompleteSnapshot();
            exitBlocked = savePending || snapshotPending;
            if (exitBlocked) run.Movement.Paused = true;
            return !exitBlocked;
        }

        private void DrawExitFailure()
        {
            GUILayout.BeginArea(new Rect(16, 16, Screen.width - 32, 180), GUI.skin.box);
            GUILayout.Label("Не удалось сохранить данные. " + workshopMessage);
            if (GUILayout.Button("Повторить сохранение и выйти")) Application.Quit();
            if (GUILayout.Button("Выйти без сохранения"))
            {
                discardOnExit = true;
                Application.Quit();
            }
            if (GUILayout.Button("Остаться на паузе")) exitBlocked = false;
            GUILayout.EndArea();
        }

        private void DrawWaveActions()
        {
            if (snapshotPending && GUILayout.Button("Повторить запись забега")) SaveSnapshot();
            if (waves.Phase == P3RunPhase.Preparation)
            {
                try { preview ??= MakePreview(); }
                catch (InvalidOperationException ex) { workshopMessage = ex.Message; return; }
                if (GUILayout.Button($"Вызвать {preview.Number}: {preview.Profile}, {preview.Budget} BR"))
                    Result(CallPreview());
            }
            else if (waves.Phase == P3RunPhase.Battle)
            {
                GUILayout.Label($"Волна {waves.Plan.Number}   в бою {waves.Active}   ожидают {waves.Pending}");
                if (GUILayout.Button("Диагностика: поразить активных"))
                    foreach (var id in waveShips.Keys) run.QueueP3DiagnosticHit(id, float.MaxValue, float.MaxValue);
            }
            else if (waves.Phase == P3RunPhase.VictoryChoice && GUILayout.Button("Продолжить бесконечно"))
                Result(waves.ContinueEndless());
            if (progress.Active && GUILayout.Button("Завершить забег")) FinishWaveDemo();
        }

        private void DrawProfile()
        {
            GUILayout.Label($"Профиль   {progress.Balance} очков   сложность {difficulty}/{progress.Unlocked}");
            if (!progress.Active && !savePending && resumePath != null &&
                GUILayout.Button("Загрузить сохранённый забег"))
                pendingLoad = resumePath;
            if (savePending && GUILayout.Button("Повторить запись профиля")) SaveProfile();
            if (!progress.Active && waves.Phase == P3RunPhase.Preparation && GUILayout.Button("Сменить сложность"))
            {
                difficulty = difficulty == progress.Unlocked ? 1 : difficulty + 1;
                preview = null;
            }
            if (waves.Won) GUILayout.Label($"Победа   волн в бесконечности: {waves.EndlessWaves}");
            if (waves.Defeated) GUILayout.Label("База уничтожена");
            if (!progress.Active)
            {
                if (GUILayout.Button($"Стартовые ресурсы, уровень {progress.EconomyLevel} (+100 МЛ)"))
                {
                    bool ok = progress.BuyEconomy();
                    Result(ok);
                    if (ok) SaveProfile();
                }
                if (GUILayout.Button($"Промышленность {progress.IndustryLevel}/5 (+10% скорости, 8 очков)"))
                {
                    bool ok = progress.BuyIndustry();
                    Result(ok);
                    if (ok) SaveProfile();
                }
                if (GUILayout.Button("Сбросить метаулучшения") && progress.Reset()) SaveProfile();
            }
            foreach (var template in progress.Templates)
            {
                if (!GUILayout.Button($"Шаблон: {template.Name}") || Yard.Ended || Yard.Active) continue;
                var target = Yard.Create(template.Hull);
                if (target == null) continue;
                target = Yard.Schedule(target, 0, template.Priority);
                var parts = template.Resolve(Yard, out var missing);
                EditPlan(target);
                draft = parts;
                workshopMessage = $"Не хватает предметов: {missing.Count}";
            }
        }
    }
}
