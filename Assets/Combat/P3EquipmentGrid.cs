using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Core;
using UnityEngine;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.Combat
{
    internal sealed record P3EquipmentPlacement
    {
        internal InstanceId Id { get; }
        internal P3EquipmentModel Model { get; }
        internal Vector2Int Anchor { get; }
        internal int Rotation { get; }

        internal P3EquipmentPlacement(InstanceId id, P3EquipmentModel model, Vector2Int anchor, int rotation)
        {
            Id = id;
            Model = model;
            Anchor = anchor;
            Rotation = rotation;
        }
    }

    internal readonly struct P3EquipmentNeighbors
    {
        internal readonly InstanceId First, Second;
        internal readonly int Sides, Corners;

        internal P3EquipmentNeighbors(InstanceId first, InstanceId second, int sides, int corners)
        { First = first; Second = second; Sides = sides; Corners = corners; }
    }

    internal readonly struct P3EquipmentAdjustment
    {
        internal readonly InstanceId Source, Target;
        internal readonly DefinitionId Modifier, TargetEffect;
        internal readonly int Applications;

        internal P3EquipmentAdjustment(InstanceId source, InstanceId target, DefinitionId modifier,
            DefinitionId targetEffect, int applications)
        { Source = source; Target = target; Modifier = modifier; TargetEffect = targetEffect; Applications = applications; }
    }

    internal readonly struct P3ResolvedEffect
    {
        internal readonly InstanceId Source;
        internal readonly P3EquipmentEffect Original;
        internal readonly double Value;

        internal P3ResolvedEffect(InstanceId source, P3EquipmentEffect original, double value)
        { Source = source; Original = original; Value = value; }
    }

    internal sealed class P3EquipmentGrid
    {
        private readonly int[] occupied;
        private readonly Dictionary<(InstanceId, DefinitionId), P3ResolvedEffect> resolved = new();
        private readonly Dictionary<(InstanceId, DefinitionId), double> localMagnitudes = new();
        private static readonly Vector2Int[] directions =
        {
            Vector2Int.right, Vector2Int.up, new Vector2Int(1, 1), new Vector2Int(-1, 1)
        };

        internal Vector2Int Size { get; }
        internal IReadOnlyList<P3EquipmentPlacement> Placements { get; }
        internal IReadOnlyList<P3EquipmentNeighbors> Neighbors { get; }
        internal IReadOnlyList<P3EquipmentAdjustment> Adjustments { get; }
        internal IReadOnlyList<P3ResolvedEffect> Permanent { get; }
        internal int OccupiedCount { get; }
        internal long MapTime { get; }
        internal long AdjacencyTime { get; }

        private P3EquipmentGrid(Vector2Int size, P3EquipmentPlacement[] placements, int[] occupied,
            int occupiedCount, long mapTime)
        {
            Size = size;
            Placements = Array.AsReadOnly(placements);
            this.occupied = occupied;
            OccupiedCount = occupiedCount;
            MapTime = mapTime;
            long start = Clock.GetTimestamp();
            var edges = BuildNeighbors();
            Neighbors = edges.Select(edge => new P3EquipmentNeighbors(placements[edge.Key.Item1].Id,
                placements[edge.Key.Item2].Id, edge.Value.Sides, edge.Value.Corners)).ToList().AsReadOnly();
            var adjustments = new List<P3EquipmentAdjustment>();
            var contributions = new Dictionary<(InstanceId, DefinitionId), (double Increase, double Compensation)>();
            foreach (var edge in edges)
            {
                var (first, second) = edge.Key;
                var (sides, corners) = edge.Value;
                ApplyLocal(placements[first], placements[second], sides, corners, contributions, adjustments);
                ApplyLocal(placements[second], placements[first], sides, corners, contributions, adjustments);
            }
            Adjustments = adjustments.AsReadOnly();
            var permanent = new List<P3ResolvedEffect>();
            foreach (var placement in Placements)
            {
                foreach (var effect in placement.Model.Permanent)
                    permanent.Add(Resolve(placement.Id, effect, contributions));
                foreach (var condition in placement.Model.Conditions)
                    foreach (var effect in condition.Effects)
                        Resolve(placement.Id, effect, contributions);
                foreach (var local in placement.Model.Local)
                    localMagnitudes.Add((placement.Id, local.Id), Adjust(placement.Id, local.Id, local.Fraction, contributions));
            }
            Permanent = permanent.AsReadOnly();
            AdjacencyTime = Clock.GetTimestamp() - start;
        }

        internal P3ResolvedEffect Effect(InstanceId id, DefinitionId effect) => resolved[(id, effect)];
        internal double LocalMagnitude(InstanceId id, DefinitionId effect) => localMagnitudes[(id, effect)];

        internal InstanceId At(Vector2Int cell)
        {
            if (!Inside(Size, cell) || occupied[cell.y * Size.x + cell.x] == 0)
                return default;
            return Placements[occupied[cell.y * Size.x + cell.x] - 1].Id;
        }

        internal static bool TryBuild(Vector2Int size, P3ModuleCarrier carrier,
            IReadOnlyList<P3EquipmentPlacement> source, out P3EquipmentGrid grid, out string error)
        {
            grid = null;
            error = null;
            if (size.x is <= 0 or > 16 || size.y is <= 0 or > 16 || source.Count > size.x * size.y)
                return Reject("Недопустимый размер сетки или число модулей.", out error);

            long start = Clock.GetTimestamp();
            if (source.Any(placement => placement == null))
                return Reject("Пустая запись размещения.", out error);
            var placements = source.OrderBy(placement => placement.Id.Value).ToArray();
            var occupied = new int[size.x * size.y];
            var seen = new HashSet<InstanceId>();
            var counts = new Dictionary<DefinitionId, int>();
            int used = 0;
            for (int i = 0; i < placements.Length; i++)
            {
                var placement = placements[i];
                if (!placement.Id.IsValid || !seen.Add(placement.Id))
                    return Reject("Недопустимый или повторный ID экземпляра.", out error);
                if (placement.Model == null || !placement.Model.Allows(carrier))
                    return Reject("Модель несовместима с классом носителя.", out error);
                var mask = placement.Model.Mask(placement.Rotation);
                if (mask == null)
                    return Reject("Ориентация модели недоступна.", out error);
                if (!Inside(size, placement.Anchor))
                    return Reject("Координата размещения вне сетки.", out error);
                counts.TryGetValue(placement.Model.Id, out int limit);
                counts[placement.Model.Id] = ++limit;
                if (limit > placement.Model.Limit.GetValueOrDefault(int.MaxValue))
                    return Reject("Достигнут лимит модели.", out error);
                foreach (var offset in mask)
                {
                    var cell = placement.Anchor + offset;
                    if (!Inside(size, cell))
                        return Reject($"Занятая клетка {cell} выходит за границу сетки.", out error);
                    int index = cell.y * size.x + cell.x;
                    if (occupied[index] != 0)
                        return Reject($"Клетка {cell} уже занята модулем #{placements[occupied[index] - 1].Id.Value}.", out error);
                    occupied[index] = i + 1;
                    used++;
                }
            }
            try { grid = new P3EquipmentGrid(size, placements, occupied, used, Clock.GetTimestamp() - start); }
            catch (ArithmeticException) { return Reject("Эффекты соседства выходят за числовой диапазон.", out error); }
            return true;
        }

        private static bool Inside(Vector2Int size, Vector2Int cell) =>
            (uint)cell.x < (uint)size.x && (uint)cell.y < (uint)size.y;

        private static bool Reject(string reason, out string error) { error = reason; return false; }

        private SortedDictionary<(int, int), (int Sides, int Corners)> BuildNeighbors()
        {
            var edges = new SortedDictionary<(int, int), (int Sides, int Corners)>();
            for (int index = 0; index < occupied.Length; index++)
            {
                int first = occupied[index];
                if (first == 0)
                    continue;
                var cell = new Vector2Int(index % Size.x, index / Size.x);
                for (int direction = 0; direction < directions.Length; direction++)
                {
                    var next = cell + directions[direction];
                    if (!Inside(Size, next))
                        continue;
                    int second = occupied[next.y * Size.x + next.x];
                    if (second == 0 || second == first)
                        continue;
                    var key = (Math.Min(first, second) - 1, Math.Max(first, second) - 1);
                    edges.TryGetValue(key, out var tally);
                    if (direction < 2) tally.Sides++;
                    else tally.Corners++;
                    edges[key] = tally;
                }
            }
            return edges;
        }

        private static void ApplyLocal(P3EquipmentPlacement source, P3EquipmentPlacement target, int sides, int corners,
            Dictionary<(InstanceId, DefinitionId), (double Increase, double Compensation)> contributions,
            List<P3EquipmentAdjustment> adjustments)
        {
            foreach (var local in source.Model.Local)
            {
                int applications = local.Mode switch
                {
                    P3AdjacencyMode.PerSide => sides,
                    P3AdjacencyMode.IncludingDiagonal => sides + corners > 0 ? 1 : 0,
                    _ => sides > 0 ? 1 : 0
                };
                if (applications == 0)
                    continue;
                var effect = target.Model.Permanent.FirstOrDefault(effect => effect.Id == local.TargetEffect) ??
                    target.Model.Conditions.SelectMany(condition => condition.Effects)
                        .FirstOrDefault(effect => effect.Id == local.TargetEffect);
                double? value = effect?.Value ?? target.Model.Local.FirstOrDefault(effect => effect.Id == local.TargetEffect)?.Fraction;
                if (!value.HasValue || local.Change == P3LocalChange.CompensatePenalty && value.Value >= 0)
                    continue;
                var key = (target.Id, local.TargetEffect);
                contributions.TryGetValue(key, out var totals);
                double fraction = local.Fraction * applications;
                if (local.Change == P3LocalChange.IncreaseMagnitude) totals.Increase += fraction;
                else totals.Compensation += fraction;
                if (!double.IsFinite(totals.Increase) || !double.IsFinite(totals.Compensation))
                    throw new ArithmeticException();
                contributions[key] = totals;
                adjustments.Add(new P3EquipmentAdjustment(source.Id, target.Id, local.Id, local.TargetEffect, applications));
            }
        }

        private P3ResolvedEffect Resolve(InstanceId id, P3EquipmentEffect effect,
            Dictionary<(InstanceId, DefinitionId), (double Increase, double Compensation)> contributions)
        {
            var result = new P3ResolvedEffect(id, effect, Adjust(id, effect.Id, effect.Value, contributions));
            resolved.Add((id, effect.Id), result);
            return result;
        }

        private static double Adjust(InstanceId id, DefinitionId effect, double original,
            Dictionary<(InstanceId, DefinitionId), (double Increase, double Compensation)> contributions)
        {
            contributions.TryGetValue((id, effect), out var total);
            double value = original * Math.Max(0, 1 + total.Increase - total.Compensation);
            if (!double.IsFinite(value))
                throw new ArithmeticException();
            return value;
        }
    }
}
