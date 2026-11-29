using System;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal enum RunPhase { Preparation, Active, Terminal }
    internal enum RunEnd { None, BaseDestroyed, Voluntary }
    internal enum RunAction { StartBattle, EndRun, NewRun, ControlShips, ChangeTime }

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
        internal WaveManifest Wave { get; }
        internal bool WaveLaunched { get; private set; }
        internal RunEconomy Economy { get; }
        internal int EnemiesRemaining => battle?.Remaining ?? 0;
        private BattleGroup battle;

        internal SurvivalRun(int? seed, int waveNumber = 1)
        {
            Seed = seed ?? BitConverter.ToInt32(Guid.NewGuid().ToByteArray(), 0);
            Wave = PrepareWave(waveNumber);
            Economy = new RunEconomy(this);
        }

        // The lifecycle can call this after completion and reward settlement when it advances the run.
        internal WaveManifest PrepareWave(int number) => WaveGenerator.Stock.Generate(Seed, number);

        internal bool Allows(RunAction action) => action switch
        {
            RunAction.StartBattle => Phase == RunPhase.Preparation && !WaveLaunched,
            RunAction.NewRun => Phase == RunPhase.Terminal,
            RunAction.EndRun or RunAction.ControlShips or RunAction.ChangeTime => Phase != RunPhase.Terminal,
            _ => false
        };

        internal void BattleStarted(ReadOnlySpan<(InstanceId id, double actualBr)> enemies)
        {
            if (Phase != RunPhase.Preparation)
                throw new InvalidOperationException("A new battle requires the preparation phase.");
            battle = new BattleGroup(enemies);
            Phase = RunPhase.Active;
        }

        internal void LaunchWave(ReadOnlySpan<(InstanceId id, double actualBr)> enemies)
        {
            if (!Allows(RunAction.StartBattle) || enemies.Length != Wave.Count)
                throw new InvalidOperationException("A wave requires its uncalled manifest and complete roster.");
            BattleStarted(enemies);
            WaveLaunched = true;
        }

        internal void EnemyDestroyed(InstanceId ship, double actualBr)
        {
            if (Phase == RunPhase.Active)
                Economy.AwardKill(battle, ship, actualBr);
        }

        internal void CompleteStep(bool baseAlive)
        {
            if (!baseAlive)
                Finish(RunEnd.BaseDestroyed);
            else if (Phase == RunPhase.Active && battle.Remaining == 0)
            {
                Economy.AwardCompletion(battle);
                Phase = RunPhase.Preparation;
            }
        }

        internal bool Finish(RunEnd reason)
        {
            if (!Allows(RunAction.EndRun))
                return false;
            End = reason;
            Phase = RunPhase.Terminal;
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
        internal const float HullDamage = 14_058f, ShieldDamagePoints = 18_786.6f, PowerMegawatts = 278f;
        internal const int RoundsPerMinute = 30;
        internal const double IntervalMilliseconds = 60_000d / RoundsPerMinute;
        internal const float CostJoules = 556f * Laser.JoulesPerMegajoule;
        internal static readonly FixedGun Mount = new(2, Cannon.Speed, Cannon.Lifetime, IntervalMilliseconds,
            CostJoules, ShieldDamagePoints / 1000f, HullDamage, ProjectileStyle.CannonDreadnought);
    }
}
