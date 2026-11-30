using System;
using System.Collections.Generic;
using FleetSurvival.Ballistics;
using FleetSurvival.Movement;
using BigInteger = System.Numerics.BigInteger;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal enum RunPhase { Preparation, Active, Terminal }
    internal enum RunEnd { None, Victory, Defeat, VoluntaryEnd }
    internal enum RunAction { StartBattle, EndRun, NewRun, ControlShips, ChangeTime }

    internal readonly struct WaveCompletion
    {
        internal readonly WaveManifest Manifest;
        internal readonly BigInteger KillReward, Bonus;

        internal WaveCompletion(WaveBattle battle, BigInteger bonus)
        {
            Manifest = battle.Manifest;
            KillReward = battle.KillReward;
            Bonus = bonus;
        }
    }

    internal readonly struct RunSummary
    {
        internal readonly int CompletedWaves, EnemiesDestroyed, AlliedLosses;
        internal readonly double Seconds;
        internal readonly BigInteger EarnedScrap;
        internal readonly float BaseHull;

        internal RunSummary(SurvivalRun run, float baseHull)
        {
            CompletedWaves = run.CompletedWaves;
            EnemiesDestroyed = run.EnemiesDestroyed;
            AlliedLosses = run.AlliedLosses;
            Seconds = run.Seconds;
            EarnedScrap = run.EarnedScrap;
            BaseHull = baseHull;
        }
    }

    internal sealed class SurvivalRun
    {
        internal const float ArenaRadius = 50_000f;
        internal const float WarningDistance = 2000f;
        internal const float ReturnMargin = 250f;
        internal const float FighterDistance = 3000f;
        internal const float EnemyDistance = 52_000f;
        internal const int FirstEnemy = 2;

        internal readonly SimulationTime Time = new();
        internal RunPhase Phase { get; private set; }
        internal RunEnd End { get; private set; }
        internal int Seed { get; }
        internal int WaveCount { get; }
        internal WaveManifest Wave { get; private set; }
        internal WaveBattle Battle { get; private set; }
        internal RunEconomy Economy { get; }
        internal int EnemiesRemaining => Battle?.Remaining ?? 0;
        internal int CompletedWaves { get; private set; }
        internal int EnemiesDestroyed { get; private set; }
        internal int AlliedLosses => lostAllies.Count;
        internal BigInteger EarnedScrap => Economy.KillIncome + Economy.CompletionIncome;
        internal double Seconds => steps * MovementSimulation.StepSeconds;
        internal WaveCompletion? LastCompletion { get; private set; }
        internal RunSummary? Summary { get; private set; }

        private readonly HashSet<InstanceId> lostAllies = new();
        private int steps;

        internal SurvivalRun(int? seed, int waveNumber = 1)
        {
            Seed = seed ?? BitConverter.ToInt32(Guid.NewGuid().ToByteArray(), 0);
            Wave = WaveGenerator.Stock.Generate(Seed, waveNumber);
            WaveCount = Wave.WaveCount;
            Economy = new RunEconomy(this);
        }

        internal bool Allows(RunAction action) => action switch
        {
            RunAction.StartBattle => Phase == RunPhase.Preparation && Wave != null,
            RunAction.NewRun => Phase == RunPhase.Terminal,
            RunAction.EndRun or RunAction.ControlShips or RunAction.ChangeTime => Phase != RunPhase.Terminal,
            _ => false
        };

        internal bool LaunchWave(bool baseAlive)
        {
            if (!baseAlive || !Allows(RunAction.StartBattle))
                return false;
            BeginBattle(new WaveBattle(Wave));
            return true;
        }

        internal void StartDiagnosticBattle(ReadOnlySpan<(InstanceId id, double actualBr)> enemies)
        {
            if (!Allows(RunAction.StartBattle))
                throw new InvalidOperationException("A diagnostic battle requires the preparation phase.");
            BeginBattle(new WaveBattle(enemies));
        }

        private void BeginBattle(WaveBattle battle)
        {
            Battle = battle;
            Phase = RunPhase.Active;
        }

        internal void EnemyDestroyed(InstanceId ship)
        {
            if (Phase != RunPhase.Active || !Battle.TryDestroy(ship, out double actualBr))
                return;
            var reward = Economy.AwardKill(actualBr, Battle.Manifest == null);
            Battle.RecordReward(reward);
            if (Battle.Manifest != null)
                EnemiesDestroyed++;
        }

        internal void AllyDestroyed(InstanceId ship)
        {
            if (Phase != RunPhase.Terminal)
                lostAllies.Add(ship);
        }

        internal void CompleteStep(bool baseAlive, float baseHull = Dreadnought.MaxHull)
        {
            if (Phase == RunPhase.Terminal)
                return;

            steps++;
            if (!baseAlive)
            {
                Finish(RunEnd.Defeat, 0f);
                return;
            }
            if (Phase != RunPhase.Active)
                return;

            Battle.CompleteStep();
            if (Battle.Remaining != 0)
                return;

            var completed = Battle;
            Battle = null;
            var bonus = Economy.AwardCompletion(completed.TotalEnemyBr(), completed.Manifest == null);
            if (completed.Manifest != null)
            {
                LastCompletion = new WaveCompletion(completed, bonus);
                CompletedWaves++;
                if (completed.Manifest.IsFinal)
                {
                    Finish(RunEnd.Victory, baseHull);
                    return;
                }
                Wave = WaveGenerator.Stock.Generate(Seed, completed.Manifest.Number + 1);
            }
            Phase = RunPhase.Preparation;
        }

        internal bool EndVoluntarily(float baseHull) => Finish(RunEnd.VoluntaryEnd, baseHull);

        private bool Finish(RunEnd reason, float baseHull)
        {
            if (Phase == RunPhase.Terminal)
                return false;
            End = reason;
            Phase = RunPhase.Terminal;
            Wave = null;
            Summary = new RunSummary(this, baseHull);
            Time.Stop();
            return true;
        }
    }

    internal static class Dreadnought
    {
        internal static readonly Vector3 Size = new(1800, 900, 3000);
        internal const float MaxShield = 5_000_000f, MaxHull = 20_000_000f;
        internal const float ShieldRate = MaxShield * 0.005f, ShieldDelay = 5f;
        internal const float Energy = 1_000_000f * Laser.JoulesPerMegajoule;
        internal const float Generator = 26_000f * Laser.JoulesPerMegajoule;
        internal static readonly ShipConfiguration Configuration = CreateConfiguration();
        internal static readonly WeaponMountSpec[] Mounts = CreateMounts();

        private static ShipConfiguration CreateConfiguration()
        {
            var hull = new DefinitionId("hull.survival.dreadnought");
            var equipment = new DefinitionId("equipment.survival.dreadnought");
            var catalog = new DefinitionCatalog();
            // The box collider defines geometry. The mass remains part of the common ram rule.
            var motion = new HullMotion(1_000_000f, Size.z, Size.x / 2, 1f, 1f, 1f, 1f, 1f,
                0f, 1f, 1f, 1f);
            catalog.Register(new HullDefinition(hull, "Dreadnought", MaxHull, motion));
            catalog.Register(new EquipmentDefinition(equipment, "Dreadnought resources", MaxShield, Energy,
                ShieldRate, ShieldDelay, Generator));
            return new ShipConfiguration(catalog, hull, equipment);
        }

        private static WeaponMountSpec[] CreateMounts()
        {
            var mounts = new WeaponMountSpec[48];
            int index = 0;
            foreach (int side in new[] { 1, -1 })
            {
                var frame = side == 1 ? Quaternion.identity : Quaternion.Euler(0f, 0f, 180f);
                for (int row = 0; row < 4; row++)
                for (int column = 0; column < 3; column++)
                {
                    var pivot = new Vector3((column - 1) * 820, side * (Size.y / 2 + 5), (row - 1.5f) * 920);
                    mounts[index++] = new WeaponMountSpec(WeaponTraverse.Turret, pivot - Vector3.right * 8,
                        0f, 20f, Laser.Mount, frame: frame, fullElevation: true);
                    mounts[index++] = new WeaponMountSpec(WeaponTraverse.Turret, pivot + Vector3.right * 8,
                        0f, 20f, CannonDreadnought.Mount, additionalBarrel: true, frame: frame, fullElevation: true);
                }
            }
            return mounts;
        }
    }

    internal static class CannonDreadnought
    {
        internal const float HullDamage = 84_348f, ShieldDamagePoints = 112_719.6f, PowerMegawatts = 278f;
        internal const int RoundsPerMinute = 5;
        internal const double IntervalMilliseconds = 60_000d / RoundsPerMinute;
        internal const float CostJoules = (float)(PowerMegawatts * Laser.JoulesPerMegajoule * IntervalMilliseconds / 1000d);
        internal static readonly FixedGun Mount = new(2, Cannon.Speed, Cannon.Lifetime, IntervalMilliseconds,
            CostJoules, ShieldDamagePoints / 1000f, HullDamage, ProjectileStyle.CannonDreadnought);
    }
}
