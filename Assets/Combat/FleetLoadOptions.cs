using System;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal readonly struct FleetLoadProfile
    {
        internal const float ArenaRadius = 50000f;
        internal readonly int Ships;
        internal readonly bool Dense, Replenish, MixedWeapons;
        internal readonly bool RandomSpawn;
        internal readonly int? SpawnSeed;
        internal static FleetLoadProfile B04(int? seed = null, int ships = 200) => new(ships, replenish: true, mixedWeapons: true,
            randomSpawn: true, spawnSeed: seed);
        internal FleetComposition PerSide => new(Ships / 5 * 2, Ships / 10);

        internal FleetLoadProfile(int ships, bool dense = false, bool replenish = false, bool mixedWeapons = false,
            bool randomSpawn = false, int? spawnSeed = null)
        {
            if (ships < 100 || ships % 100 != 0)
                throw new ArgumentOutOfRangeException(nameof(ships), "Use a positive multiple of 100 ships.");
            Ships = ships;
            Dense = dense;
            Replenish = replenish;
            MixedWeapons = mixedWeapons;
            RandomSpawn = randomSpawn;
            SpawnSeed = spawnSeed;
        }

        internal Vector3 SpawnPosition(ShipSide side, bool fighter, int index)
        {
            const int columns = 10;
            int rows = (fighter ? PerSide.Fighters : PerSide.Frigates) / columns;
            float sideSign = side == ShipSide.Player ? -1f : 1f;
            return new Vector3(
                (index % columns - (columns - 1) * 0.5f) * (Dense ? 75f : 210f),
                fighter ? 70f : -280f,
                sideSign * ((Dense ? 650f : 5000f) +
                    (index / columns - (rows - 1) * 0.5f) * (Dense ? 52f : 160f)));
        }
    }

    internal sealed class FleetLoadOptions
    {
        internal FleetLoadProfile Profile { get; private set; }
        internal bool Visible { get; private set; } = true;
        internal string Scenario { get; private set; }
        internal string Output { get; private set; }
        internal int ResearchSteps { get; private set; }
        internal bool ResearchAudit { get; private set; }
#if FS_TECH_01_PROFILE
        internal bool ResearchProfile { get; private set; }
#endif
        internal bool IsBenchmark => Scenario != null;
        internal bool IsAcceptanceLoad => Scenario is "Load-100" or "Load-200" or "Load-500" or "Load-1000";

        internal static FleetLoadOptions FromArguments(string[] arguments, bool defaultLoad, bool continuousByDefault = false)
        {
            int? ships = null, spawnSeed = null;
            int researchSteps = 0;
            bool researchAudit = false;
#if FS_TECH_01_PROFILE
            bool researchProfile = false;
#endif
            bool dense = false, replenish = false, visible = true;
            string scenario = null, output = null;
            for (int i = 0; i < arguments.Length; i++)
            {
                switch (arguments[i])
                {
                    case "-fleet-ships":
                        if (!int.TryParse(Value(arguments, ref i), out int count))
                            throw new ArgumentException("Invalid -fleet-ships.");
                        ships = count;
                        break;
                    case "-fleet-dense": dense = true; break;
                    case "-fleet-replenish": replenish = true; break;
                    case "-fleet-no-view": visible = false; break;
                    case "-fleet-seed":
                        if (!int.TryParse(Value(arguments, ref i), out int seed) || seed < 0)
                            throw new ArgumentException("Invalid -fleet-seed.");
                        spawnSeed = seed;
                        break;
                    case "-fleet-benchmark": scenario = Value(arguments, ref i); break;
                    case "-fleet-results": output = Value(arguments, ref i); break;
                    case "-fleet-tech-steps":
                        if (!int.TryParse(Value(arguments, ref i), out researchSteps) ||
                            researchSteps < 1 || researchSteps > 15000)
                            throw new ArgumentException("-fleet-tech-steps requires 1–15000 steps.");
                        break;
                    case "-fleet-tech-audit": researchAudit = true; break;
                    case "-fleet-tech-profile":
#if FS_TECH_01_PROFILE
                        researchProfile = true;
                        break;
#else
                        throw new ArgumentException("-fleet-tech-profile requires the profiling build.");
#endif
                }
            }

            bool defaultB04 = continuousByDefault && !ships.HasValue && !dense && !replenish;
            bool acceptanceLoad = scenario is "Load-100" or "Load-200" or "Load-500" or "Load-1000";
            if (!acceptanceLoad && (researchSteps != 0 || researchAudit
#if FS_TECH_01_PROFILE
                || researchProfile
#endif
                ))
                throw new ArgumentException("FS-TECH-01 options require a Load benchmark.");
            if (spawnSeed.HasValue && !(acceptanceLoad || scenario == "B04" || (scenario == null && defaultB04)))
                throw new ArgumentException("-fleet-seed requires B04.");

            if (scenario != null)
            {
                if (string.IsNullOrWhiteSpace(output) || dense || replenish || (!visible && scenario != "B01"))
                    throw new ArgumentException("Benchmarks require -fleet-results and use the prescribed scenario settings.");
                int required = scenario switch
                {
                    "B01" or "P1-06" => 100,
                    "B02" or "B03" or "B04" => 200,
                    "Load-100" => 100,
                    "Load-200" => 200,
                    "Load-500" => 500,
                    "Load-1000" => 1000,
                    "B05" when ships is 300 or 400 or 500 => ships.Value,
                    _ => throw new ArgumentException("Unknown benchmark or missing B05 ship count.")
                };
                if (ships.HasValue && ships != required)
                    throw new ArgumentException("Ship count does not match this benchmark.");
                return new FleetLoadOptions
                {
                    Profile = acceptanceLoad || scenario == "B04" ? FleetLoadProfile.B04(spawnSeed ?? (acceptanceLoad ? (int?)41 : null), required)
                        : new FleetLoadProfile(required, scenario == "B03"),
                    Visible = visible, Scenario = scenario, Output = output,
                    ResearchSteps = researchSteps, ResearchAudit = researchAudit,
#if FS_TECH_01_PROFILE
                    ResearchProfile = researchProfile
#endif
                };
            }

            if (output != null)
                throw new ArgumentException("-fleet-results requires -fleet-benchmark.");
            if (defaultB04)
                return new FleetLoadOptions { Profile = FleetLoadProfile.B04(spawnSeed), Visible = visible };
            if (defaultLoad || ships.HasValue || dense || replenish || !visible)
                return new FleetLoadOptions
                {
                    Profile = new FleetLoadProfile(ships ?? 100, dense, replenish), Visible = visible
                };
            return null;
        }

        private static string Value(string[] args, ref int i)
        {
            if (++i == args.Length || args[i].StartsWith("-", StringComparison.Ordinal))
                throw new ArgumentException($"Missing value for {args[i - 1]}.");
            return args[i];
        }
    }
}
