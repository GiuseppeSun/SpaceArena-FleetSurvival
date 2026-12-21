using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using FleetSurvival.Core;
using UnityEngine;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.Combat
{
    internal sealed class P3EquipmentState
    {
        internal readonly InstanceId Carrier;
        internal readonly DefinitionId Hull;
        internal readonly long Version;
        internal readonly P3EquipmentGrid Grid;
        internal readonly ShipStats Base, Permanent, Effective;
        internal readonly IReadOnlyDictionary<(InstanceId, DefinitionId), P3ConditionState> Conditions;
        internal readonly IReadOnlyList<P3ResolvedEffect> Effects;

        internal P3EquipmentState(InstanceId carrier, DefinitionId hull, long version, P3EquipmentGrid grid,
            in ShipStats baseline, in ShipStats permanent, in ShipStats effective,
            Dictionary<(InstanceId, DefinitionId), P3ConditionState> conditions, IReadOnlyList<P3ResolvedEffect> effects)
        {
            Carrier = carrier;
            Hull = hull;
            Version = version;
            Grid = grid;
            Base = baseline;
            Permanent = permanent;
            Effective = effective;
            Conditions = new ReadOnlyDictionary<(InstanceId, DefinitionId), P3ConditionState>(conditions);
            Effects = effects;
        }
    }

    internal struct P3EquipmentMetrics
    {
        internal long ConditionChecks, ConditionTransitions, GeometryBuilds, PermanentBuilds, EffectiveBuilds;
        internal long GridTime, AdjacencyTime, PermanentTime, EffectiveTime, ApplyTime;
    }

    internal sealed class P3EquipmentSnapshot
    {
        internal readonly P3EquipmentState State;
        internal readonly long WorkingTick;
        internal readonly IReadOnlyList<P3ModuleSnapshot> Functional;
        internal readonly IReadOnlyList<P3MountSnapshot> Installations;

        internal P3EquipmentSnapshot(P3EquipmentState state, long workingTick, P3ModuleSnapshot[] functional,
            P3MountSnapshot[] installations)
        {
            State = state;
            WorkingTick = workingTick;
            Functional = Array.AsReadOnly(functional);
            Installations = Array.AsReadOnly(installations);
        }
    }

    internal sealed class P3EquipmentRun : IDisposable
    {
        internal const int UpdateTicks = 5;
        private readonly CombatRun combat;
        private readonly P3WeaponRun weapons;
        private readonly Dictionary<InstanceId, P3EquipmentState> states = new();
        private readonly SortedSet<long> conditionalCarriers = new();
        private P3EquipmentMetrics metrics;
        internal P3EquipmentMetrics Metrics => metrics;
        internal long WorkingTick => combat.Movement.StepNumber / UpdateTicks;

        internal P3EquipmentRun(CombatRun combat, P3WeaponRun weapons)
        {
            this.combat = combat;
            this.weapons = weapons;
            combat.RunReset += Reset;
            combat.Destroyed += RemoveDestroyed;
        }

        private static Vector2Int GridSize(P3ModuleCarrier carrier)
        {
            var hulls = SurvivalCatalog.Stock.FleetHulls;
            return carrier == P3ModuleCarrier.Base ? hulls.Base.Grid : hulls.Ships[(int)carrier].Grid;
        }

        internal P3EquipmentState Read(InstanceId carrier)
        {
            if (!combat.TryGetModuleCarrier(carrier, out var ship, out var category))
                return null;
            if (states.TryGetValue(carrier, out var state))
                return state;
            P3EquipmentGrid.TryBuild(GridSize(category), category, Array.Empty<P3EquipmentPlacement>(), out var grid, out _);
            return new P3EquipmentState(carrier, ship.HullId, 0, grid, ship.Stats, ship.Stats, ship.Stats,
                new Dictionary<(InstanceId, DefinitionId), P3ConditionState>(), grid.Permanent);
        }

        internal P3EquipmentSnapshot Capture(InstanceId carrier)
        {
            var state = Read(carrier);
            if (state == null)
                return null;
            var functional = state.Grid.Placements.Where(placement => placement.Model.Functional != null)
                .Select(placement => weapons.Modules.Read(placement.Id).Value).ToArray();
            int step = combat.Movement.StepNumber;
            var mounts = weapons.MountsOn(carrier).Select(mount => mount.Snapshot(carrier, step)).ToArray();
            return new P3EquipmentSnapshot(state, step / UpdateTicks, functional, mounts);
        }

        // A prototype with an empty ID requests a new instance. Existing IDs can only be moved or updated on their carrier.
        internal bool TryApplyDiagnostic(InstanceId carrier, IReadOnlyList<P3EquipmentPlacement> draft, out string error)
            => TryApply(carrier, draft, false, out error);

        internal bool TryRestore(InstanceId carrier, IReadOnlyList<P3EquipmentPlacement> draft, out string error)
            => TryApply(carrier, draft, true, out error);

        private bool TryApply(InstanceId carrier, IReadOnlyList<P3EquipmentPlacement> draft, bool restoring, out string error)
        {
            error = null;
            if (!combat.TryGetModuleCarrier(carrier, out var ship, out var category))
            {
                error = "Носитель недоступен.";
                return false;
            }
            states.TryGetValue(carrier, out var previous);
            var size = GridSize(category);
            if (draft == null || draft.Count > size.x * size.y)
            {
                error = "Недопустимое число модулей.";
                return false;
            }
            var candidate = new P3EquipmentPlacement[draft.Count];
            var ids = combat.Movement.RunIds;
            long high = ids.LastReserved;
            for (int i = 0; i < draft.Count; i++)
            {
                var entry = draft[i];
                if (entry?.Model == null)
                {
                    error = "Модель отсутствует.";
                    return false;
                }
                if (!entry.Id.IsValid)
                {
                    if (high == long.MaxValue)
                    {
                        error = "Исчерпаны ID экземпляров.";
                        return false;
                    }
                    candidate[i] = new P3EquipmentPlacement(new InstanceId(++high), entry.Model, entry.Anchor, entry.Rotation);
                }
                else if (restoring && previous == null && entry.Id.Value <= ids.LastReserved)
                    candidate[i] = entry;
                else
                {
                    var existing = previous?.Grid.Placements.FirstOrDefault(module => module.Id == entry.Id);
                    if (existing == null || existing.Model.Id != entry.Model.Id ||
                        existing.Model.Functional?.Stats.Equals(entry.Model.Functional?.Stats) == false)
                    {
                        error = "ID уже принадлежит другому экземпляру или другой модели.";
                        return false;
                    }
                    candidate[i] = entry;
                }
            }

            if (previous != null && previous.Grid.Placements.SequenceEqual(candidate.OrderBy(entry => entry.Id.Value)) ||
                previous == null && candidate.Length == 0)
                return true;
            if (!P3EquipmentGrid.TryBuild(size, category, candidate, out var grid, out error))
                return false;

            var conditions = new Dictionary<(InstanceId, DefinitionId), P3ConditionState>();
            foreach (var placement in grid.Placements)
                foreach (var definition in placement.Model.Conditions)
                {
                    var key = (placement.Id, definition.Id);
                    conditions.Add(key, previous != null && previous.Conditions.TryGetValue(key, out var old) ? old : default);
                }

            if (!TryPrepare(carrier, ship.HullId, (previous?.Version ?? 0) + 1, grid, previous?.Base ?? ship.Stats,
                    null, conditions, out var prepared, out var mounts, out error))
                return false;

            if (high != ids.LastReserved)
                ids.Register(new InstanceId(high));
            weapons.Modules.SyncCarrier(carrier, grid.Placements);
            Commit(ship, prepared, mounts);
            if (conditions.Count != 0) conditionalCarriers.Add(carrier.Value);
            else conditionalCarriers.Remove(carrier.Value);
            metrics.GeometryBuilds++;
            metrics.GridTime += grid.MapTime;
            metrics.AdjacencyTime += grid.AdjacencyTime;
            return true;
        }

        internal bool TryAutoEquip(InstanceId carrier, P3ModuleModel functional, out InstanceId id)
        {
            id = default;
            if (functional == null || !functional.Id.IsValid || !functional.Stats.IsValid(functional.Kind) ||
                functional.Size is < 1 or > 3 || !combat.TryGetModuleCarrier(carrier, out _, out var category) ||
                !functional.Allows(category))
                return false;
            var model = P3EquipmentModel.FromFunctional(functional);
            var grid = Read(carrier).Grid;
            var mask = model.Mask(0);
            var draft = grid.Placements.ToList();
            for (int y = 0; y <= grid.Size.y - functional.Size; y++)
                for (int x = 0; x <= grid.Size.x - functional.Size; x++)
                {
                    var anchor = new Vector2Int(x, y);
                    if (mask.Any(cell => grid.At(anchor + cell).IsValid))
                        continue;
                    draft.Add(new P3EquipmentPlacement(default, model, anchor, 0));
                    if (!TryApplyDiagnostic(carrier, draft, out _))
                        return false;
                    id = new InstanceId(combat.Movement.RunIds.LastReserved);
                    return true;
                }
            return false;
        }

        internal bool Remove(InstanceId carrier, InstanceId id)
        {
            if (!states.TryGetValue(carrier, out var state))
                return false;
            var draft = state.Grid.Placements.Where(placement => placement.Id != id).ToArray();
            return draft.Length != state.Grid.Placements.Count && TryApplyDiagnostic(carrier, draft, out _);
        }

        internal bool TryChangeBaselineResources(in ShipSnapshot ship, P3ResourceProfile resources)
        {
            if (!states.TryGetValue(ship.Id, out var state))
            {
                combat.Refit(ship.Id, new ShipStats(ship.Stats.Motion, resources));
                weapons.Ratings.Invalidate(ship.Id);
                return true;
            }
            var baseline = new ShipStats(state.Base.Motion, resources);
            if (SameStats(state.Base, baseline))
                return true;
            if (!TryPrepare(ship.Id, ship.HullId, state.Version + 1, state.Grid, baseline, null,
                    state.Conditions.ToDictionary(pair => pair.Key, pair => pair.Value),
                    out var prepared, out var mounts, out _))
                return false;
            Commit(ship, prepared, mounts);
            return true;
        }

        internal P3InstalledWeapon ForLoadout(P3Mount mount, P3InstalledWeapon weapon)
        {
            if (!states.TryGetValue(mount.Carrier, out var state))
                return weapon;
            // Validate both layers before a loadout change while timed effects are active.
            _ = P3EquipmentStats.Weapon(weapon.Model, mount.Definition.Kind, weapon.BaseStats, state.Grid.Permanent);
            foreach (var corner in TemporaryCorners(state.Grid))
                _ = P3EquipmentStats.Weapon(weapon.Model, mount.Definition.Kind, weapon.BaseStats, corner);
            return weapon.WithStats(P3EquipmentStats.Weapon(weapon.Model, mount.Definition.Kind, weapon.BaseStats, state.Effects));
        }

        internal P3WeaponStats PermanentWeapon(P3Mount mount, P3InstalledWeapon weapon) =>
            states.TryGetValue(mount.Carrier, out var state)
                ? P3EquipmentStats.Weapon(weapon.Model, mount.Definition.Kind, weapon.BaseStats, state.Grid.Permanent)
                : weapon.BaseStats;

        internal void RestoreTimers(InstanceId id, P3EquipmentPlacement part, int[] phases, long[] until)
        {
            var definitions = part.Model.Conditions;
            if (phases?.Length != definitions.Count || until?.Length != definitions.Count ||
                !combat.TryGetLivingP3Target(id, out var ship)) throw new ArgumentException("Condition snapshot");
            var state = states[id];
            var updated = state.Conditions.ToDictionary(p=>p.Key,p=>p.Value);
            for (int i=0;i<definitions.Count;i++)
            {
                var def = definitions[i];
                var phase = (P3ConditionPhase)phases[i];
                if (!Enum.IsDefined(typeof(P3ConditionPhase),phase) || until[i] < 0 ||
                    (phase == P3ConditionPhase.Ready ? until[i] != 0 :
                    until[i] < WorkingTick || until[i] > WorkingTick +
                        (phase == P3ConditionPhase.Active ? def.DurationTicks : def.CooldownTicks)))
                    throw new ArgumentException("Condition time");
                updated[(part.Id,def.Id)] = new P3ConditionState(phase,until[i]);
            }
            if (!TryPrepare(id,state.Hull,state.Version,state.Grid,state.Base,state.Permanent,updated,
                    out var prepared,out var mounts,out var error)) throw new ArgumentException(error);
            Commit(ship,prepared,mounts);
        }

        internal void Tick()
        {
            foreach (long number in conditionalCarriers)
            {
                var id = new InstanceId(number);
                if (!combat.TryGetLivingP3Target(id, out var ship))
                    continue;
                var state = states[id];
                Dictionary<(InstanceId, DefinitionId), P3ConditionState> updated = null;
                int transitions = 0;
                bool changesStats = false;
                foreach (var placement in state.Grid.Placements)
                    foreach (var definition in placement.Model.Conditions)
                    {
                        var key = (placement.Id, definition.Id);
                        var previous = state.Conditions[key];
                        double? ratio = null;
                        if (previous.Phase != P3ConditionPhase.Active && WorkingTick >= previous.Until)
                        {
                            ratio = definition.ReadRatio(ship, state.Permanent.P3Resources);
                            metrics.ConditionChecks++;
                        }
                        var next = previous.At(WorkingTick, definition, ratio);
                        if (previous.Phase == next.Phase && previous.Until == next.Until)
                            continue;
                        updated ??= state.Conditions.ToDictionary(pair => pair.Key, pair => pair.Value);
                        updated[key] = next;
                        transitions++;
                        changesStats |= previous.Phase == P3ConditionPhase.Active || next.Phase == P3ConditionPhase.Active;
                    }
                if (updated == null)
                    continue;
                if (!changesStats)
                    states[id] = new P3EquipmentState(id, state.Hull, state.Version, state.Grid, state.Base,
                        state.Permanent, state.Effective, updated, state.Effects);
                else
                {
                    if (!TryPrepare(id, state.Hull, state.Version, state.Grid, state.Base, state.Permanent, updated,
                            out var prepared, out var mounts, out _))
                        continue;
                    Commit(ship, prepared, mounts);
                }
                metrics.ConditionTransitions += transitions;
            }
        }

        // Absolute and relative sums bound the formula for every combination of active conditions.
        // Check these bounds while the loadout is still provisional, so an effect can always expire on time.
        private static IEnumerable<IReadOnlyList<P3ResolvedEffect>> TemporaryCorners(P3EquipmentGrid grid)
        {
            var temporary = grid.Placements.SelectMany(placement => placement.Model.Conditions.SelectMany(condition =>
                condition.Effects.Select(effect => grid.Effect(placement.Id, effect.Id)))).ToArray();
            if (temporary.Length == 0)
                yield break;
            for (int corner = 0; corner < 4; corner++)
            {
                bool negativeAbsolute = (corner & 1) != 0, negativeRelative = (corner & 2) != 0;
                yield return grid.Permanent.Concat(temporary.Where(effect => (effect.Value < 0) ==
                    (effect.Original.Kind == P3ModifierKind.Absolute ? negativeAbsolute : negativeRelative))).ToArray();
            }
        }

        private bool TryPrepare(InstanceId id, DefinitionId hull, long version, P3EquipmentGrid grid,
            in ShipStats baseline, ShipStats? permanent, Dictionary<(InstanceId, DefinitionId), P3ConditionState> conditions,
            out P3EquipmentState prepared, out List<(P3Mount Mount, P3InstalledWeapon[] Weapons)> mounts, out string error)
        {
            error = null;
            prepared = null;
            mounts = new List<(P3Mount, P3InstalledWeapon[])>();
            try
            {
                var weaponMounts = weapons.MountsOn(id).Where(mount => mount.EquippedCount != 0).ToArray();
                long start = Clock.GetTimestamp();
                if (!permanent.HasValue)
                {
                    permanent = P3EquipmentStats.Ship(baseline, grid.Permanent);
                    foreach (var mount in weaponMounts)
                        mounts.Add((mount, mount.PrepareEquipmentStats(grid.Permanent)));
                    foreach (var corner in TemporaryCorners(grid))
                    {
                        _ = P3EquipmentStats.Ship(baseline, corner);
                        foreach (var mount in weaponMounts)
                            _ = mount.PrepareEquipmentStats(corner);
                    }
                    metrics.PermanentTime += Clock.GetTimestamp() - start;
                    metrics.PermanentBuilds++;
                }
                start = Clock.GetTimestamp();
                var active = new List<P3ResolvedEffect>();
                foreach (var placement in grid.Placements)
                    foreach (var condition in placement.Model.Conditions)
                        if (conditions[(placement.Id, condition.Id)].Phase == P3ConditionPhase.Active)
                            foreach (var effect in condition.Effects)
                                active.Add(grid.Effect(placement.Id, effect.Id));
                IReadOnlyList<P3ResolvedEffect> effects = grid.Permanent;
                if (active.Count != 0)
                    effects = grid.Permanent.Concat(active).ToList().AsReadOnly();
                var effective = active.Count == 0 ? permanent.Value : P3EquipmentStats.Ship(baseline, effects);
                if (active.Count != 0 || mounts.Count == 0)
                {
                    mounts.Clear();
                    foreach (var mount in weaponMounts)
                        mounts.Add((mount, mount.PrepareEquipmentStats(effects)));
                }
                prepared = new P3EquipmentState(id, hull, version, grid, baseline, permanent.Value, effective, conditions, effects);
                metrics.EffectiveTime += Clock.GetTimestamp() - start;
                metrics.EffectiveBuilds++;
                return true;
            }
            catch (Exception failure) when (failure is ArgumentOutOfRangeException or ArithmeticException)
            {
                error = failure.Message;
                return false;
            }
        }

        private void Commit(in ShipSnapshot before, P3EquipmentState prepared,
            List<(P3Mount Mount, P3InstalledWeapon[] Weapons)> mounts)
        {
            long start = Clock.GetTimestamp();
            var old = before.Stats;
            var next = prepared.Effective;
            if (!SameStats(old, next))
                combat.Refit(before.Id, next);
            foreach (var (mount, weapons) in mounts)
                mount.ApplyEquipmentStats(weapons);
            if (!states.TryGetValue(before.Id, out var previous) || previous.Version != prepared.Version)
                weapons.Ratings.Invalidate(before.Id);
            states[before.Id] = prepared;
            metrics.ApplyTime += Clock.GetTimestamp() - start;
        }

        private static bool SameStats(in ShipStats first, in ShipStats second) => first.Motion == second.Motion &&
            first.MaxHull == second.MaxHull && first.MaxShield == second.MaxShield &&
            first.ShieldRecoveryPerSecond == second.ShieldRecoveryPerSecond && first.ShieldRecoveryDelaySeconds == second.ShieldRecoveryDelaySeconds &&
            first.EnergyCapacityJoules == second.EnergyCapacityJoules && first.EnergyGenerationWatts == second.EnergyGenerationWatts;

        private void Reset()
        {
            weapons.Ratings.Reset();
            states.Clear();
            conditionalCarriers.Clear();
            metrics = default;
        }

        private void RemoveDestroyed(CombatDamage damage)
        {
            states.Remove(damage.After.Id);
            weapons.Ratings.Invalidate(damage.After.Id);
            conditionalCarriers.Remove(damage.After.Id.Value);
        }

        public void Dispose()
        {
            combat.RunReset -= Reset;
            combat.Destroyed -= RemoveDestroyed;
            Reset();
        }
    }
}
