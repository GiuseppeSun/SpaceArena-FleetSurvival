using System;
using System.Collections.Generic;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using UnityEngine;
using BigInteger = System.Numerics.BigInteger;

namespace FleetSurvival.Combat
{
    internal enum WaveParticipantState { Pending, Approaching, InArena, Destroyed }

    internal sealed class WaveBattle
    {
        internal sealed class Entry
        {
            internal readonly int Ordinal, Direction;
            internal readonly WaveEnemyGroup Group;
            internal readonly ShipKinematics Arrival;
            internal InstanceId Ship { get; set; }
            internal double ActualBr { get; set; }
            internal WaveParticipantState State { get; set; }

            internal Entry(int ordinal, int direction, WaveEnemyGroup group, in ShipKinematics arrival)
            {
                Ordinal = ordinal;
                Direction = direction;
                Group = group;
                Arrival = arrival;
            }
        }

        private readonly Entry[] roster;
        private readonly List<Entry> pending;
        private readonly Dictionary<InstanceId, Entry> byShip = new();
        private readonly Dictionary<WaveEnemyClass, int> remainingByClass = new();
        private readonly int[] counts = new int[4];
        private int steps;

        internal WaveManifest Manifest { get; }
        internal IReadOnlyList<Entry> Roster => roster;
        internal IReadOnlyList<Entry> PendingArrivals => pending;
        internal IReadOnlyDictionary<WaveEnemyClass, int> RemainingByClass => remainingByClass;
        internal int Total => roster.Length;
        internal int Pending => counts[(int)WaveParticipantState.Pending];
        internal int Approaching => counts[(int)WaveParticipantState.Approaching];
        internal int InArena => counts[(int)WaveParticipantState.InArena];
        internal int Destroyed => counts[(int)WaveParticipantState.Destroyed];
        internal int Remaining => Total - Destroyed;
        internal float Progress => (float)Destroyed / Total;
        internal double Seconds => steps * MovementSimulation.StepSeconds;
        internal BigInteger KillReward { get; private set; }

        internal WaveBattle(WaveManifest manifest)
        {
            Manifest = manifest;
            roster = PlanArrivals(manifest);
            pending = new List<Entry>(roster);
            counts[(int)WaveParticipantState.Pending] = Total;
            foreach (var group in manifest.Groups)
                remainingByClass[group.Class] = remainingByClass.GetValueOrDefault(group.Class) + group.Count;
        }

        internal WaveBattle(ReadOnlySpan<(InstanceId id, double actualBr)> diagnosticEnemies)
        {
            if (diagnosticEnemies.IsEmpty)
                throw new ArgumentException("A battle requires enemies.", nameof(diagnosticEnemies));

            roster = new Entry[diagnosticEnemies.Length];
            pending = new List<Entry>();
            counts[(int)WaveParticipantState.Pending] = Total;
            for (int i = 0; i < roster.Length; i++)
            {
                var (id, actualBr) = diagnosticEnemies[i];
                roster[i] = new Entry(i, 0, null, default);
                RegisterArrival(roster[i], id, actualBr);
                ObservePosition(roster[i], Vector3.zero);
            }
        }

        internal void RegisterArrival(Entry entry, InstanceId id, double actualBr)
        {
            if (entry.State != WaveParticipantState.Pending || !id.IsValid ||
                !double.IsFinite(actualBr) || actualBr < 0)
                throw new InvalidOperationException("Invalid wave arrival.");
            byShip.Add(id, entry);
            entry.Ship = id;
            entry.ActualBr = actualBr;
            Move(entry, WaveParticipantState.Approaching);
        }

        internal void FinishArrivals() => pending.RemoveAll(entry => entry.State != WaveParticipantState.Pending);

        internal void ObservePosition(Entry entry, Vector3 position)
        {
            if (entry.State is WaveParticipantState.Approaching or WaveParticipantState.InArena)
                Move(entry, position.sqrMagnitude <= SurvivalRun.ArenaRadius * SurvivalRun.ArenaRadius
                    ? WaveParticipantState.InArena : WaveParticipantState.Approaching);
        }

        internal bool TryDestroy(InstanceId ship, out double actualBr)
        {
            actualBr = 0d;
            if (!byShip.Remove(ship, out var entry))
                return false;

            Move(entry, WaveParticipantState.Destroyed);
            if (entry.Group != null)
                remainingByClass[entry.Group.Class]--;
            actualBr = entry.ActualBr;
            return true;
        }

        internal double TotalEnemyBr()
        {
            double total = 0d;
            foreach (var entry in roster)
                total += entry.ActualBr;
            return total;
        }

        internal void CompleteStep() => steps++;
        internal void RecordReward(BigInteger reward) => KillReward += reward;

        private void Move(Entry entry, WaveParticipantState next)
        {
            if (entry.State == next)
                return;
            counts[(int)entry.State]--;
            counts[(int)next]++;
            entry.State = next;
        }

        private static Entry[] PlanArrivals(WaveManifest wave)
        {
            var roster = new Entry[wave.Count];
            float spacing = 440f;
            foreach (var group in wave.Groups)
            {
                var motion = group.Preset.Stats.Motion;
                spacing = Mathf.Max(spacing, 2f * (motion.LengthMetres + motion.RadiusMetres));
            }

            int index = 0;
            for (int d = 0; d < wave.Directions.Count; d++)
            {
                var approach = wave.Directions[d];
                if (approach.Count == 0)
                    continue;

                var direction = approach.Outward;
                var right = CombatNavigation.Perpendicular(direction);
                var up = Vector3.Cross(direction, right);
                int columns = Mathf.CeilToInt(Mathf.Sqrt(approach.Count));
                int rows = (approach.Count - 1) / columns + 1;
                float distance = SurvivalRun.EnemyDistance;
                for (int other = 0; other < wave.Directions.Count; other++)
                {
                    if (other == d || wave.Directions[other].Count == 0)
                        continue;
                    var facing = wave.Directions[other];
                    int otherColumns = Mathf.CeilToInt(Mathf.Sqrt(facing.Count));
                    int otherRows = (facing.Count - 1) / otherColumns + 1;
                    float totalExtent = (Mathf.Max(columns, rows) + Mathf.Max(otherColumns, otherRows)) * spacing;
                    distance = Mathf.Max(distance, totalExtent / (direction - facing.Outward).magnitude);
                }

                // Lay out each direction on its tangent plane, with spacing set by the largest hull.
                int cell = 0;
                foreach (var group in wave.Groups)
                    for (int ship = 0; ship < group.ByDirection[d]; ship++, cell++)
                    {
                        var offset = right * ((cell % columns - (columns - 1) * 0.5f) * spacing) +
                            up * ((cell / columns - (rows - 1) * 0.5f) * spacing);
                        var position = direction * distance + offset;
                        var pose = new ShipKinematics(position, Quaternion.LookRotation(-position.normalized, up),
                            Vector3.zero, Vector3.zero);
                        roster[index] = new Entry(index, d, group, pose);
                        index++;
                    }
            }
            return roster;
        }
    }
}
