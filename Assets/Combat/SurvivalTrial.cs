using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using UnityEngine;
using UnityEngine.Profiling;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.Combat
{
    internal sealed class SurvivalTrial : IDisposable
    {
        private sealed class Counters
        {
            internal int Shots, Hits;
            internal double Shield, Hull;
        }

        private readonly MixedRun run;
        private readonly SurvivalTrialOptions options;
        private readonly SurvivalTrialPolicy policy;
        private readonly StreamWriter waves, weapons;
        private readonly long started = Clock.GetTimestamp();
        private readonly List<long> frames = new(8192);
        private readonly List<long> ticks = new(8192);
        private readonly Counters[,] weaponCounts = new Counters[3, 4];
        private readonly Counters[,] runWeaponCounts = new Counters[3, 4];
        private readonly int[] losses = new int[2], produced = new int[2];
        private readonly System.Numerics.BigInteger[] expenses = new System.Numerics.BigInteger[5];
        private System.Numerics.BigInteger opening, launchBalance, killIncome, bonusIncome;
        private WaveManifest manifest;
        private WaveBattle battle;
        private double prepStart, battleStart, launchFleetBr, maxFleetBr, shieldBefore, hullBefore;
        private double shieldLost, hullLost;
        private long battleStarted, lastFrame;
        private int rosterVersion = -1, maxFleet, peakShots, terminalStep;
        private long terminalStarted;
        private bool finished;
        internal bool Finished => finished;
        private string fatalLog;
        private SurvivalRun Survival => run.Survival;
        private RunEconomy Economy => Survival.Economy;
        private static readonly string[] Sides = { "allies", "enemies", "dreadnought" };

        internal SurvivalTrial(MixedRun run, SurvivalTrialOptions options)
        {
            this.run = run;
            this.options = options;
            policy = new SurvivalTrialPolicy(run, options.Strategy);
            Directory.CreateDirectory(options.Output);
            waves = Create("waves.csv",
                "strategy,seed,wave,status,completed_waves,wave_open_scrap,battle_open_scrap,kill_scrap,completion_scrap," +
                "rights_spend,weapon_spend,module_spend,shipyard_spend,repair_spend,closing_scrap,cumulative_earned,cumulative_spent," +
                "fighter_rights,frigate_rights,fighter_desired,frigate_desired,fighter_alive,frigate_alive,fighter_building," +
                "frigate_building,fighter_ready,frigate_ready,fleet_br_at_launch,fleet_br_at_end,peak_fleet_br,peak_combat_fleet," +
                "fighter_items,frigate_items,fighter_lost,frigate_lost,fighter_produced,frigate_produced," +
                "base_shield_before,base_hull_before,base_shield_after,base_hull_after,base_shield_damage,base_hull_damage," +
                "target_br,manifest_br,enemy_count,enemy_by_class,enemy_by_preset,directions,enemies_destroyed,enemies_remaining," +
                "battle_game_s,battle_wall_s,prep_game_s,avg_fps,p95_frame_ms,p99_frame_ms,p95_tick_ms,sim_speed," +
                "peak_active_shots,unity_allocated_end_bytes,managed_end_bytes,run_game_s,run_wall_s");
            weapons = Create("weapons.csv", "strategy,wave,side,weapon,shots,hits,accuracy,shield_damage,hull_damage");
            for (int side = 0; side < 3; side++)
                for (int style = 0; style < 4; style++)
                {
                    weaponCounts[side, style] = new Counters();
                    runWeaponCounts[side, style] = new Counters();
                }

            Application.runInBackground = true;
            Application.logMessageReceived += OnLog;
            run.Flights.Launched += OnLaunch;
            run.Combat.Damaged += OnDamage;
            run.Combat.Destroyed += OnDestroy;
            run.ShipProduced += OnProduction;
            run.Combat.Movement.MeasureStep += OnStep;
            for (int i = 0; i < 3; i++)
                Survival.Time.ChangeSpeed(1);
            SaveStatus("running");
        }

        private StreamWriter Create(string name, string header)
        {
            var writer = new StreamWriter(Path.Combine(options.Output, name));
            writer.WriteLine(header);
            writer.Flush();
            return writer;
        }

        internal bool BeforeFrame()
        {
            if (finished)
                return false;
            if (fatalLog != null)
            {
                Finish("error");
                return false;
            }
            if (Survival.Time.MemoryPause)
            {
                Finish("memory_pause");
                return false;
            }
            if (Survival.Phase == RunPhase.Terminal)
            {
                if (terminalStarted == 0)
                {
                    terminalStarted = Clock.GetTimestamp();
                    terminalStep = run.Combat.Movement.StepNumber;
                    SaveStatus("terminal_" + Survival.End);
                }
                if (Seconds(Clock.GetTimestamp() - terminalStarted) >= 3)
                {
                    if (!Survival.Time.Stopped || !run.Combat.Movement.Paused ||
                        terminalStep != run.Combat.Movement.StepNumber)
                        throw new InvalidOperationException("The terminal simulation was not frozen.");
                    Finish(Survival.End.ToString());
                }
                return false;
            }

            long now = Clock.GetTimestamp();
            if (Seconds(now - started) >= 1800 || battle != null && Survival.Seconds - battleStart >= 900)
            {
                Finish("time_limit");
                return false;
            }

            if (battle != null)
            {
                if (lastFrame != 0)
                    frames.Add(now - lastFrame);
                lastFrame = now;
                return true;
            }

            if (manifest != Survival.Wave)
            {
                manifest = Survival.Wave;
                prepStart = Survival.Seconds;
                opening = Economy.Balance;
                killIncome = Economy.KillIncome;
                bonusIncome = Economy.CompletionIncome;
                foreach (RunExpense category in Enum.GetValues(typeof(RunExpense)))
                    expenses[(int)category] = Economy.Expense(category);
                Array.Clear(losses, 0, losses.Length);
                Array.Clear(produced, 0, produced.Length);
                shieldLost = hullLost = 0;
                policy.Prepare(manifest.Number);
            }
            if (policy.Ready(Survival.Seconds - prepStart))
            {
                var station = run.DreadnoughtUnit.Motor.Snapshot.Resources;
                shieldBefore = station.Shield;
                hullBefore = station.Hull;
                launchBalance = Economy.Balance;
                (maxFleet, launchFleetBr) = Fleet();
                maxFleetBr = launchFleetBr;
                rosterVersion = run.RosterVersion;
                peakShots = run.Flights.Count;
                if (!run.StartBattle())
                    throw new InvalidOperationException("Survival trial could not call its wave.");
                battle = Survival.Battle;
                battleStart = Survival.Seconds;
                battleStarted = Clock.GetTimestamp();
                lastFrame = battleStarted;
                Debug.Log($"Survival trial {options.Strategy}: wave {manifest.Number} launched with " +
                    $"{maxFleet} ships, {launchBalance} scrap.");
            }
            return true;
        }

        private void OnStep(long elapsed)
        {
            if (battle == null)
                return;
            ticks.Add(elapsed);
            peakShots = Math.Max(peakShots, run.Flights.Count);
            if (rosterVersion != run.RosterVersion)
            {
                rosterVersion = run.RosterVersion;
                var (size, br) = Fleet();
                maxFleet = Math.Max(maxFleet, size);
                maxFleetBr = Math.Max(maxFleetBr, br);
            }
            if (Survival.Phase != RunPhase.Active)
                WriteWave(Survival.LastCompletion?.Manifest == manifest ? "complete" : Survival.End.ToString());
        }

        private (int Ships, double Br) Fleet()
        {
            int count = 0;
            double br = 0;
            foreach (var participant in run.Participants)
                if (FleetCommand.IsAlly(participant))
                {
                    count++;
                    br += participant.Rating.Actual;
                }
            return (count, br);
        }

        private void OnLaunch(Projectile shot)
        {
            int side = Side(shot.Side, shot.Source);
            runWeaponCounts[side, (int)shot.Style].Shots++;
            if (battle != null)
                weaponCounts[side, (int)shot.Style].Shots++;
        }

        private void OnDamage(CombatDamage damage)
        {
            if (damage.After.Id == run.BaseId)
            {
                shieldLost += damage.ShieldLost;
                hullLost += damage.HullLost;
            }
            if (damage.Projectile is { } shot && damage.Source is { } source)
            {
                int side = Side(shot.Side, source), style = (int)shot.Style;
                CountDamage(runWeaponCounts[side, style], damage);
                if (battle != null)
                    CountDamage(weaponCounts[side, style], damage);
            }
        }

        private static void CountDamage(Counters counters, CombatDamage damage)
        {
            counters.Hits++;
            counters.Shield += damage.ShieldLost;
            counters.Hull += damage.HullLost;
        }

        private int Side(ShipSide side, InstanceId source) => source == run.BaseId ? 2 : side == ShipSide.Player ? 0 : 1;

        private void OnDestroy(CombatDamage damage)
        {
            if (damage.After.Side == ShipSide.Player && damage.After.Id != run.BaseId)
                losses[HullIndex(damage.After.HullId)]++;
        }

        private void OnProduction(DefinitionId hull) => produced[HullIndex(hull)]++;

        private static int HullIndex(DefinitionId hull) => hull == SurvivalTrialPolicy.Fighter ? 0 : 1;

        private void WriteWave(string status)
        {
            var measuredBattle = battle;
            battle = null;
            long now = Clock.GetTimestamp();
            if (lastFrame > 0 && now > lastFrame)
                frames.Add(now - lastFrame);
            var light = run.FleetRights.ReadHull(SurvivalTrialPolicy.Fighter);
            var heavy = run.FleetRights.ReadHull(SurvivalTrialPolicy.Frigate);
            var station = run.DreadnoughtUnit.Motor.Snapshot.Resources;
            var actual = Fleet().Br;
            double wall = Seconds(now - battleStarted), game = Survival.Seconds - battleStart;
            Row(waves, options.Strategy, options.Seed, manifest.Number, status, Survival.CompletedWaves, opening, launchBalance,
                Economy.KillIncome - killIncome, Economy.CompletionIncome - bonusIncome,
                Spend(RunExpense.FleetRights), Spend(RunExpense.Weapons), Spend(RunExpense.Modules), Spend(RunExpense.Shipyard),
                Spend(RunExpense.BaseRepair), Economy.Balance, Survival.EarnedScrap, Economy.TotalExpenses,
                light.PurchasedSlots, heavy.PurchasedSlots, light.DesiredCount, heavy.DesiredCount, light.AliveCount, heavy.AliveCount,
                light.BuildingCount, heavy.BuildingCount, light.ReadyCount, heavy.ReadyCount, launchFleetBr, actual, maxFleetBr,
                maxFleet, Items(SurvivalTrialPolicy.Fighter), Items(SurvivalTrialPolicy.Frigate),
                losses[0], losses[1], produced[0], produced[1], shieldBefore, hullBefore, station.Shield, station.Hull,
                shieldLost, hullLost, manifest.TargetBr, manifest.ActualBr, manifest.Count,
                string.Join(";", manifest.Groups.GroupBy(g => g.Class.Name).Select(g => $"{g.Key}={g.Sum(x => x.Count)}")),
                string.Join(";", manifest.Groups.Select(g => $"{g.Preset.Id}={g.Count}")), manifest.Directions.Count,
                measuredBattle.Destroyed, measuredBattle.Remaining, game, wall, battleStart - prepStart,
                wall > 0 ? frames.Count / wall : 0, Percentile(frames, .95), Percentile(frames, .99), Percentile(ticks, .95),
                wall > 0 ? game / wall : 0, peakShots, Profiler.GetTotalAllocatedMemoryLong(), GC.GetTotalMemory(false),
                Survival.Seconds, Seconds(now - started));
            WriteWeapons(weaponCounts, manifest.Number);
            waves.Flush();
            weapons.Flush();
            Debug.Log($"Survival trial {options.Strategy}: wave {manifest.Number} {status} after {game:F2} game seconds. " +
                $"Base hull {station.Hull}, {measuredBattle.Remaining} enemies remaining.");
            frames.Clear();
            ticks.Clear();
            lastFrame = 0;
            SaveStatus("running");

            System.Numerics.BigInteger Spend(RunExpense category) => Economy.Expense(category) - expenses[(int)category];
        }

        private string Items(DefinitionId hull)
        {
            var preset = run.Loadouts.ReadConfirmed(hull);
            if (preset == null)
                return null;
            return preset.Layout.Id + ":" + string.Join(";", preset.Items.Select((item, i) => (item, i))
                .Where(entry => entry.item != null).Select(entry => $"{entry.i}={entry.item.Definition.Id}"));
        }

        private void WriteWeapons(Counters[,] counters, int wave)
        {
            for (int side = 0; side < 3; side++)
                for (int style = 0; style < 4; style++)
                {
                    var value = counters[side, style];
                    if (value.Shots != 0 || value.Hits != 0)
                        Row(weapons, options.Strategy, wave, Sides[side], (ProjectileStyle)style,
                            value.Shots, value.Hits, value.Shots == 0 ? null : (double?)value.Hits / value.Shots,
                            value.Shield, value.Hull);
                    value.Shots = value.Hits = 0;
                    value.Shield = value.Hull = 0;
                }
        }

        private void SaveStatus(string status)
        {
            using var file = Create("status.csv",
                "strategy,seed,status,completed_waves,game_s,wall_s,earned,spent,scrap,base_hull,error");
            Row(file, options.Strategy, options.Seed, status, Survival.CompletedWaves, Survival.Seconds,
                Seconds(Clock.GetTimestamp() - started), Survival.EarnedScrap, Economy.TotalExpenses, Economy.Balance,
                run.DreadnoughtUnit.Motor.Snapshot.Resources.Hull, fatalLog);
        }

        private static void Row(StreamWriter file, params object[] fields) => file.WriteLine(string.Join(",",
            fields.Select(field => field is string text ? "\"" + text.Replace("\"", "\"\"") + "\"" :
                Convert.ToString(field, CultureInfo.InvariantCulture))));

        private static double Seconds(long ticks) => (double)ticks / Clock.Frequency;

        private static double? Percentile(List<long> samples, double fraction)
        {
            if (samples.Count == 0)
                return null;
            samples.Sort();
            return Seconds(samples[(int)Math.Ceiling(fraction * samples.Count) - 1]) * 1000;
        }

        private void Finish(string status)
        {
            if (finished)
                return;
            finished = true;
            if (battle != null)
                WriteWave(status);
            WriteWeapons(runWeaponCounts, 0);
            weapons.Flush();
            SaveStatus(status);
            Debug.Log($"Survival trial {options.Strategy}: {status}, {Survival.CompletedWaves} waves.");
            Application.Quit(status is "Victory" or "Defeat" ? 0 : 2);
        }

        private void OnLog(string message, string trace, LogType type)
        {
            if (type is LogType.Error or LogType.Exception or LogType.Assert)
                fatalLog ??= message;
        }

        internal void Fail(Exception exception)
        {
            Debug.LogException(exception);
            Finish("error");
        }

        public void Dispose()
        {
            Application.logMessageReceived -= OnLog;
            run.Flights.Launched -= OnLaunch;
            run.Combat.Damaged -= OnDamage;
            run.Combat.Destroyed -= OnDestroy;
            run.ShipProduced -= OnProduction;
            run.Combat.Movement.MeasureStep -= OnStep;
            weapons.Dispose();
            waves.Dispose();
        }
    }
}
