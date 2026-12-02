using System;
using System.Collections.Generic;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using UnityEngine;

using static FleetSurvival.Combat.CatalogDocument;
using static FleetSurvival.Combat.SurvivalCatalog;

namespace FleetSurvival.Combat
{
    internal enum LineState { Locked, Waiting, Building, Ready, Blocked, Stopped, Ended }

    internal sealed class Shipyard
    {
        [Serializable]
        private sealed class SettingsData
        {
            public int upgradeCost;
            public double upgradedMultiplier;
            public LineDocument[] lines;
        }

        [Serializable]
        private sealed class LineDocument
        {
            public string hullId;
            public double workSeconds;
            public int side;
            public float localZ;
        }

        internal sealed class Settings
        {
            internal readonly int upgradeCost;
            internal readonly double upgradedMultiplier;
            internal readonly IReadOnlyList<LineData> lines;

            internal Settings(int upgradeCost, double upgradedMultiplier, List<LineData> lines)
            {
                this.upgradeCost = upgradeCost;
                this.upgradedMultiplier = upgradedMultiplier;
                this.lines = lines.AsReadOnly();
            }
        }

        internal sealed class LineData
        {
            internal readonly string hullId;
            internal readonly double workSeconds;
            private readonly int side;
            private readonly float localZ;

            internal LineData(string hullId, double workSeconds, int side, float localZ)
            {
                this.hullId = hullId;
                this.workSeconds = workSeconds;
                this.side = side;
                this.localZ = localZ;
            }

            internal (ShipKinematics Pose, float Clearance) LaunchPose(in ShipKinematics station, HullMotion hull)
            {
                var outward = Vector3.right * side;
                var offset = outward * (Dreadnought.Size.x * 0.5f + hull.LengthMetres * 0.5f + 12f)
                    + Vector3.forward * localZ;
                var direction = station.Orientation * outward;
                var rotation = Quaternion.LookRotation(direction, station.Orientation * Vector3.up);
                var pose = new ShipKinematics(station.Position + station.Orientation * offset, rotation,
                    direction * (2f * hull.NominalSpeed), Vector3.zero);
                return (pose, Mathf.Max(120f, hull.LengthMetres * 2f));
            }
        }

        private sealed class Line
        {
            internal readonly LineData Data;
            internal bool Enabled = true, HasJob, Blocked;
            internal double Work;
            internal bool Ready => HasJob && Work >= Data.workSeconds;

            internal Line(LineData data) => Data = data;
        }

        internal readonly struct Snapshot
        {
            internal readonly HullRightsSnapshot Fleet;
            internal readonly LineState State;
            internal readonly bool Enabled;
            internal readonly double Progress, Cycle, Remaining;

            internal Snapshot(HullRightsSnapshot fleet, LineState state, bool enabled,
                double progress, double cycle, double remaining)
            {
                Fleet = fleet;
                State = state;
                Enabled = enabled;
                Progress = progress;
                Cycle = cycle;
                Remaining = remaining;
            }
        }

        internal const string CatalogName = "SurvivalShipyard";
        private static Settings StockSettings => SurvivalCatalog.Stock.Yard;

        internal static Settings Load(CatalogDocument document, IReadOnlyList<EquipmentLayout> layouts, float baseLength)
        {
            var data = document.Read<SettingsData>();
            Require(CatalogName, "$", "upgradeCost", data.upgradeCost > 0, "expected positive price");
            Require(CatalogName, "$", "upgradedMultiplier", data.upgradedMultiplier > 1, "expected multiplier above one");
            var entries = new List<LineData>();
            var sides = new HashSet<(int, float)>();
            var remaining = new HashSet<DefinitionId>();
            foreach (var layout in layouts)
                remaining.Add(layout.Hull);
            foreach (var line in data.lines)
            {
                string key = line.hullId;
                var hull = Id(CatalogName, key, "hullId", key);
                Require(CatalogName, key, "hullId", remaining.Remove(hull), "unknown or duplicate hull");
                Require(CatalogName, key, "workSeconds", line.workSeconds > 0, "expected positive work duration");
                Require(CatalogName, key, "side", line.side is 1 or -1, "side must be 1 or -1");
                Require(CatalogName, key, "localZ", Mathf.Abs(line.localZ) < baseLength * 0.5f &&
                    sides.Add((line.side, line.localZ)), "position is outside the base or overlaps another line");
                entries.Add(new LineData(key, line.workSeconds, line.side, line.localZ));
            }
            foreach (var id in remaining)
                throw Error(CatalogName, id.Value, "hullId", "missing shipyard line");
            return new Settings(data.upgradeCost, data.upgradedMultiplier, entries);
        }

        private readonly MixedRun run;
        private readonly Dictionary<DefinitionId, Line> lines = new();
        internal bool Upgraded { get; private set; }
        internal double Multiplier => Upgraded ? StockSettings.upgradedMultiplier : 1d;
        internal int UpgradeCost => StockSettings.upgradeCost;
        internal bool CanOperate => run.DreadnoughtUnit.Alive && run.Survival.Phase != RunPhase.Terminal;

        internal Shipyard(MixedRun run)
        {
            this.run = run;
            foreach (var data in StockSettings.lines)
                lines.Add(new DefinitionId(data.hullId), new Line(data));
        }

        internal Snapshot Read(DefinitionId hull)
        {
            var line = lines[hull];
            var fleet = run.FleetRights.ReadHull(hull);
            var state = !fleet.Unlocked ? LineState.Locked : !CanOperate ? LineState.Ended :
                !line.Enabled ? LineState.Stopped : !line.HasJob ? LineState.Waiting : !line.Ready ? LineState.Building :
                line.Blocked ? LineState.Blocked : LineState.Ready;
            return new Snapshot(fleet, state, line.Enabled, line.Work / line.Data.workSeconds,
                line.Data.workSeconds / Multiplier, line.HasJob ? (line.Data.workSeconds - line.Work) / Multiplier : 0);
        }

        internal bool SetEnabled(DefinitionId hull, bool enabled)
        {
            if (!CanOperate || !lines.TryGetValue(hull, out var line) || !run.FleetRights.ReadHull(hull).Unlocked)
                return false;
            line.Enabled = enabled;
            return true;
        }

        internal bool TryUpgrade(Guid command) => CanOperate && !Upgraded &&
            run.Survival.Economy.TrySpend(command, UpgradeCost, RunExpense.Shipyard, () => Upgraded = true);

        internal void Step()
        {
            if (!CanOperate || run.Combat.Movement.Paused)
                return;
            foreach (var (hull, line) in lines)
            {
                if (!line.Enabled)
                    continue;
                if (!line.HasJob)
                {
                    var rights = run.FleetRights.ReadHull(hull);
                    if (!rights.Unlocked || rights.Deficit == 0 || rights.FreeSlots == 0)
                        continue;
                    line.HasJob = true;
                }
                if (!line.Ready)
                {
                    line.Work += MovementSimulation.StepSeconds * Multiplier;
                    if (line.Work + 1e-9 < line.Data.workSeconds)
                        continue;
                    line.Work = line.Data.workSeconds;
                    // Keep the completed reservation observable before attempting release on the next step.
                    continue;
                }

                line.Blocked = !run.TryLaunch(line.Data, hull);
                if (!line.Blocked)
                {
                    line.HasJob = false;
                    line.Work = 0;
                }
            }
        }

        internal (int Building, int Ready) Reservations(DefinitionId hull)
        {
            var line = lines[hull];
            return (line.HasJob && !line.Ready ? 1 : 0, line.Ready ? 1 : 0);
        }
    }
}
