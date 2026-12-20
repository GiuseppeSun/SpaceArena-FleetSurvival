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
        private static readonly P3WaveRules WaveRules = new(6, 3, 32, 200, 125, 150, .15m, 1.6m, 1.25m);
        private P3WaveRun waves;
        private P3Progress progress;
        private string profilePath, runId;
        private int difficulty = 1;
        private P3WavePlan preview;
        private readonly Dictionary<InstanceId, P3WaveEntry> waveShips = new();

        private void StartWaveDemo()
        {
            profilePath = Path.Combine(Application.persistentDataPath, "fs-p3-e-profile.json");
            try { progress = P3Progress.Read(profilePath); }
            catch (Exception ex) when (ex is IOException or System.Runtime.Serialization.SerializationException)
            {
                workshopMessage = $"Профиль недоступен: {ex.Message}";
                return;
            }
            waves = new P3WaveRun(Yard);
            weaponRun.EnableAi(weaponRun.Ratings);
            weaponRun.EnableManeuvers(WaveSeed);
            foreach (var entry in ships) ConfigureWaveAi(entry);
            runId = Guid.NewGuid().ToString("N");
            run.Destroyed += RecordWaveLoss;
            run.StepCompleted += ResolveWaveStep;
        }

        private void ConfigureWaveAi(Entry entry)
        {
            if (!weaponRun.Ai.Configure(entry.Battery, SurvivalCatalog.Stock.AiProfiles.DefaultFor(entry.Hull.Class)))
                throw new InvalidOperationException("Failed to configure ship AI.");
        }

        private RatingInput EnemyInput(FleetHull hull, bool boss)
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
            for (int i = 0; i < hulls.Count; i++)
            {
                designs.Add(new P3EnemyDesign($"regular.{i}", i, 1 + i,
                    rating.Calculate(EnemyInput(hulls[i], false)).Freeze()));
                designs.Add(new P3EnemyDesign($"boss.{i}", i, 1 + i,
                    rating.Calculate(EnemyInput(hulls[i], true)).Freeze(), true));
            }
            return P3WavePlanner.Generate(WaveSeed, waves.CompletedWaves + 1, difficulty, waves.Endless, WaveRules, designs);
        }

        private bool SpawnWaveEntry(P3WaveEntry row)
        {
            var hull = SurvivalCatalog.Stock.FleetHulls.Ships[row.Design.Hull];
            var direction = Quaternion.Euler(0, row.Direction * 90, 0) * Vector3.forward;
            var pos = direction * (2000 + row.Id * 55);
            var pose = new ShipKinematics(pos, Quaternion.LookRotation(-direction), Vector3.zero, Vector3.zero);
            var entry = SpawnDiagnosticHull(hull, pose, ShipSide.Enemy);
            var input = EnemyInput(hull, row.Design.Boss);
            var id = entry.Motor.Snapshot.Id;
            if (!run.TrySetP3Resources(id, input.Ship.P3Resources))
                throw new InvalidOperationException("Failed to apply enemy profile.");
            for (int i = 0; i < input.Guns.Count; i++)
            {
                var mount = entry.Battery.Mounts[i];
                for (int slot = 1; slot < mount.Definition.Barrels; slot++)
                    weaponRun.Equip(mount, slot, null);
                if (!weaponRun.Equip(mount, 0, input.Guns[i].Model))
                    throw new InvalidOperationException("Failed to apply enemy loadout.");
            }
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
        }

        private long TrophyId(int ordinal) => (long)waves.Plan.Number * 1000 + ordinal;

        private void ResolveWaveStep()
        {
            bool completed = waves.CloseStep();
            if (completed)
            {
                preview = null;
                var trophy = P3WaveLoot.BossAward(WaveSeed, waves.Plan, outfitting.Modules);
                if (trophy != null) Yard.ReceiveTrophy(TrophyId(0), trophy.Model, trophy.Rarity);
                if (waves.Phase == P3RunPhase.VictoryChoice)
                {
                    progress.RecordVictory(difficulty);
                    SaveProfile();
                }
            }
            if (waves.Phase == P3RunPhase.Finished)
            {
                if (progress.Active) FinishWaveDemo();
                return;
            }
            waves.Release(3, 1, run.Movement.Paused, SpawnWaveEntry);
        }

        private void FinishWaveDemo()
        {
            foreach (var plan in Yard.Plans)
                progress.Remember(P3Template.Capture($"Корпус {plan.Hull}, пресет {plan.Id}", plan, Yard, "", false));
            waves.End();
            if (progress.Finish(runId, difficulty, waves)) SaveProfile();
        }

        private void SaveProfile()
        {
            try { progress.Save(profilePath); }
            catch (IOException ex) { workshopMessage = $"Запись профиля: {ex.Message}"; }
        }

        private void DrawWaveActions()
        {
            if (waves.Phase == P3RunPhase.Preparation)
            {
                try { preview ??= MakePreview(); }
                catch (InvalidOperationException ex) { workshopMessage = ex.Message; return; }
                if (GUILayout.Button($"Вызвать {preview.Number}: {preview.Profile}, {preview.Budget} BR"))
                {
                    if (!progress.Active && progress.Begin(difficulty)) Yard.ApplyStartBonus(progress.EconomyLevel * 100m);
                    Result(waves.Call(preview));
                }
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
