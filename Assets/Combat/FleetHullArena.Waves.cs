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
        private P3Station station;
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
            if (Array.IndexOf(args, "-mass-view") >= 0 && (profile < 0 || profile + 1 >= args.Length))
            {
                Debug.LogError("Mass view requires -fleet-profile-dir with a separate review slot.");
                Application.Quit(1);
                return;
            }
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
                progress.HasOpenSlot = resumePath != null;
            }
            catch (Exception ex) when (SaveFailure(ex))
            {
                workshopMessage = T("ui39", ex.Message);
                return;
            }
            waves = new P3WaveRun(Yard);
            station = new P3Station(run, weaponRun, Yard);
            weaponRun.EnableAi(weaponRun.Ratings);
            weaponRun.EnableManeuvers(WaveSeed);
            foreach (var entry in ships) ConfigureWaveAi(entry);
            view.orthographicSize = AiOverviewSize;
            Overview();
            runId = Guid.NewGuid().ToString("N");
            BindWaveRun();
            if (Array.IndexOf(args, "-alpha-trial") >= 0 && profile >= 0) RunTrial(args);
            else if (verifyResume) StartCoroutine(VerifyLiveBattle());
            else if (verify) StartCoroutine(VerifyWaves());
            else
            {
                StartBattleHud();
                Application.wantsToQuit += SaveBeforeExit;
            }
        }

        private void BindWaveRun()
        {
            run.Destroyed += RecordWaveLoss;
            run.StepStarting += step =>
            {
                if ((step+1) % WeaponBattery.UpdateTicks == 0) station.Track(waveShips.Keys);
            };
            run.StepCompleted += ResolveWaveStep;
        }

        private bool CallPreview()
        {
            if (progress.HasOpenSlot) return false;
            if (!progress.Active)
            {
                SaveProfile();
                if (savePending) return false;
            }
            if (!progress.Active && (!progress.Begin(difficulty) ||
                !Yard.ApplyStartBonus(progress.EconomyLevel, progress.IndustryLevel))) return false;
            if (!waves.Call(preview)) return false;
            Notify("started");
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
            var input = enemyInputs[row.Design.Key];
            var rotation = Quaternion.LookRotation(-direction);
            var pos = direction * (2000 + row.Id * 55);
            if (!run.Movement.IsSpawnFree(pos, rotation, input.Ship.Motion, waveObstacles))
            {
                bool found = false;
                foreach (var other in waves.Plan.Entries)
                {
                    if (other.Id == row.Id) continue;
                    pos = direction * (2000 + other.Id * 55);
                    if (!run.Movement.IsSpawnFree(pos, rotation, input.Ship.Motion, waveObstacles)) continue;
                    found = true;
                    break;
                }
                // Keep the manifest direction. Probe a deterministic vertical stack outside
                // the main lane, even for a single-entry wave with its only berth occupied.
                for (int ring = 1; !found && ring <= 16; ring++)
                {
                    float lift = (ring + 1) / 2 * (hull.Flight.Size.y + 160);
                    pos = direction * (2000 + row.Id * 55) + Vector3.up * (ring % 2 == 0 ? -lift : lift);
                    found = run.Movement.IsSpawnFree(pos, rotation, input.Ship.Motion, waveObstacles);
                }
                // 16 candidates for at most 12 player hulls and two active enemies.
                // With a 2.2 km maximum hull diagonal, a single blocker cannot
                // obstruct two of these 4.6 km spaced entry points.
                Vector3 side = Vector3.Cross(Vector3.up,direction);
                for (int i=0; !found && i<16; i++)
                {
                    pos = 7600*direction + 4600*((i%4-1.5f)*side+(i/4-1.5f)*Vector3.up);
                    found = run.Movement.IsSpawnFree(pos,rotation,input.Ship.Motion,waveObstacles);
                }
                if (!found) return false;
            }
            var pose = new ShipKinematics(pos, rotation, Vector3.zero, Vector3.zero);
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
                Notify("completed");
                Debug.Log($"WAVE-COMPLETE {waves.CompletedWaves} tick={run.Movement.StepNumber}");
                preview = null;
                workshopMessage = T("completed");
                var trophy = P3WaveLoot.BossAward(WaveSeed, waves.Plan, outfitting.Modules);
                if (trophy != null) Yard.ReceiveTrophy(TrophyId(0), trophy.Model, trophy.Rarity);
                if (waves.Phase == P3RunPhase.VictoryChoice)
                {
                    progress.RecordVictory(difficulty);
                    SaveProfile();
                    if (options != null)
                    {
                        pilot.SetPaused(true);
                        OpenPanel(false);
                        page = 4;
                        panelScroll = default;
                    }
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
            if (demoLive) return;
            if (waves.Phase != P3RunPhase.Finished) waves.CloseStep();
            foreach (var plan in Yard.Plans)
                progress.Remember(P3Template.Capture(T("detail.11", plan.Hull, plan.Id), plan, Yard, "", false));
            CompleteSnapshot();
            waves.End();
            snapshotPending = false;
            PauseDiagnostics();
            if (progress.Finish(runId, difficulty, waves))
            {
                if (options != null)
                {
                    Notify("finished");
                    progress.LastSummary = ReportText();
                    hidden = false;
                    OpenPanel(false);
                    page = 4;
                    panelScroll = default;
                }
                SaveProfile();
            }
        }

        private void SaveProfile()
        {
            if (demoLive) return;
            try
            {
                progress.Save(profilePath);
                savePending = false;
                workshopMessage = T("ui40");
            }
            catch (Exception ex) when (SaveFailure(ex))
            {
                savePending = true;
                workshopMessage = T("ui41", ex.Message);
            }
        }

        private void CompleteSnapshot()
        {
            if (snapshotWrite == null) return;
            try { snapshotWrite.GetAwaiter().GetResult(); }
            catch (Exception ex) when (SaveFailure(ex) || ex is InvalidOperationException)
            {
                snapshotPending = true;
                workshopMessage = T("ui42", ex.Message);
            }
            finally { snapshotWrite = null; }
        }

        private void SaveSnapshot()
        {
            if (demoLive) return;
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
                workshopMessage = T("ui42", ex.Message);
            }
        }

        private bool SaveBeforeExit()
        {
            if (dirty) SaveOptions();
            if (discardOnExit) return true;
            if (savePending) SaveProfile();
            if (progress.Active) SaveSnapshot();
            CompleteSnapshot();
            exitBlocked = savePending || snapshotPending;
            if (exitBlocked) PauseDiagnostics();
            return !exitBlocked;
        }

        private void DrawExitFailure()
        {
            GUILayout.BeginArea(new Rect(16, 16, Screen.width - 32, 180), GUI.skin.box);
            GUILayout.Label(T("ui43", workshopMessage));
            if (GUILayout.Button(T("ui44"))) Application.Quit();
            if (GUILayout.Button(T("ui45")))
            {
                discardOnExit = true;
                Application.Quit();
            }
            if (GUILayout.Button(T("ui46"))) exitBlocked = false;
            GUILayout.EndArea();
        }

        private void DrawWaveActions()
        {
            if (snapshotPending && GUILayout.Button(T("ui47"))) SaveSnapshot();
            if (waves.Phase == P3RunPhase.Preparation)
            {
                try { preview ??= MakePreview(); }
                catch (InvalidOperationException ex) { workshopMessage = ex.Message; return; }
                if (GUILayout.Button(T("ui48", preview.Number, T(preview.Profile.ToString()), preview.Budget)))
                    Result(CallPreview());
            }
            else if (waves.Phase == P3RunPhase.Battle)
            {
                GUILayout.Label(T("ui49", waves.Plan.Number, waves.Active, waves.Pending));
                if (options == null && GUILayout.Button("Диагностика: поразить активных"))
                    foreach (var id in waveShips.Keys) run.QueueP3DiagnosticHit(id, float.MaxValue, float.MaxValue);
            }
            else if (waves.Phase == P3RunPhase.VictoryChoice && GUILayout.Button(T("ui50")))
                Result(waves.ContinueEndless());
            if (!demoLive && progress.Active && GUILayout.Button(T("ui51"))) FinishWaveDemo();
        }

        private void DrawProfile()
        {
            GUILayout.Label(T("ui52", progress.Balance, difficulty, progress.Unlocked));
            if (!progress.Active && !savePending && resumePath != null &&
                GUILayout.Button(T("ui53")))
                pendingLoad = resumePath;
            if (savePending && GUILayout.Button(T("ui54"))) SaveProfile();
            if (!progress.Active && waves.Phase == P3RunPhase.Preparation && GUILayout.Button(T("ui55")))
            {
                difficulty = difficulty == progress.Unlocked ? 1 : difficulty + 1;
                preview = null;
            }
            if (waves.Won) GUILayout.Label(T("ui56", waves.EndlessWaves));
            if (waves.Defeated) GUILayout.Label(T("ui57"));
            if (!progress.Active && !progress.HasOpenSlot)
            {
                if (ActionButton(T("ui58", progress.EconomyLevel)+"   /   5 очков",progress.EconomyLevel>=5 ? "Достигнут предел" : progress.Balance<5 ? "Нужно 5 очков" : null))
                {
                    bool ok = progress.BuyEconomy();
                    Result(ok);
                    if (ok) SaveProfile();
                }
                if (ActionButton(T("ui59", progress.IndustryLevel),progress.IndustryLevel>=5 ? "Достигнут предел" : progress.Balance<8 ? "Нужно 8 очков" : null))
                {
                    bool ok = progress.BuyIndustry();
                    Result(ok);
                    if (ok) SaveProfile();
                }
                if (GUILayout.Button(T("ui60")) && progress.Reset()) SaveProfile();
            }
            foreach (var template in progress.Templates)
            {
                if (!GUILayout.Button(T("ui61", template.Name)) || Yard.Ended || Yard.Active) continue;
                var target = Yard.Create(template.Hull);
                if (target == null) continue;
                target = Yard.Schedule(target, 0, template.Priority);
                var parts = template.Resolve(Yard, out var missing);
                EditPlan(target);
                draft = parts;
                workshopMessage = T("ui23", missing.Count);
            }
        }
    }
}
