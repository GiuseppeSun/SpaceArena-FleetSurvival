using System;
using System.Collections.Generic;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal enum LineState { Locked, Waiting, Building, Ready, Blocked, Stopped, Ended }

    internal sealed class Shipyard
    {
        [Serializable]
        private sealed class Settings
        {
            public int upgradeCost;
            public double upgradedMultiplier;
            public LineData[] lines;
        }

        [Serializable]
        internal sealed class LineData
        {
            public string hullId;
            public double workSeconds;
            public int side;
            public float localZ;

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

        private static readonly Lazy<Settings> settings = new(() =>
        {
            var asset = Resources.Load<TextAsset>("SurvivalShipyard");
            var data = asset == null ? null : JsonUtility.FromJson<Settings>(asset.text);
            if (data?.lines == null || data.upgradeCost <= 0 ||
                !double.IsFinite(data.upgradedMultiplier) || data.upgradedMultiplier <= 1)
                throw new InvalidOperationException("Invalid SurvivalShipyard settings.");
            return data;
        });

        private readonly MixedRun run;
        private readonly Dictionary<DefinitionId, Line> lines = new();
        internal bool Upgraded { get; private set; }
        internal double Multiplier => Upgraded ? settings.Value.upgradedMultiplier : 1d;
        internal int UpgradeCost => settings.Value.upgradeCost;
        internal bool CanOperate => run.DreadnoughtUnit.Alive && run.Survival.Phase != RunPhase.Terminal;

        internal Shipyard(MixedRun run)
        {
            this.run = run;
            var sides = new HashSet<(int, float)>();
            foreach (var data in settings.Value.lines)
            {
                var hull = new DefinitionId(data.hullId);
                if (!double.IsFinite(data.workSeconds) || data.workSeconds <= 0 ||
                    data.side is not (1 or -1) || !float.IsFinite(data.localZ) ||
                    Mathf.Abs(data.localZ) >= Dreadnought.Size.z * 0.5f || !sides.Add((data.side, data.localZ)))
                    throw new InvalidOperationException($"Invalid shipyard line for {hull}.");
                lines.Add(hull, new Line(data));
            }
            foreach (var (id, _) in run.FleetRights.Hulls)
                if (!lines.ContainsKey(id))
                    throw new InvalidOperationException($"Missing shipyard line for {id}.");
            if (lines.Count != run.FleetRights.Hulls.Count)
                throw new InvalidOperationException("Shipyard contains an unknown hull.");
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
