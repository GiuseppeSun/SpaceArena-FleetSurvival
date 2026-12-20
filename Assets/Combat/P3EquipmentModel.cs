using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal enum P3EquipmentCategory { Shield, Structure, Energy, Drive, Weapon, Adjacency, Conditional, Functional }
    internal enum P3EquipmentStat
    {
        Hull, Shield, ShieldRecovery, ShieldDelay, EnergyCapacity, EnergyGeneration,
        ForwardSpeed, LateralSpeed, ReverseSpeed, Acceleration, TurnRate,
        WeaponShieldDamage, WeaponHullDamage, WeaponRange, WeaponRate, WeaponCost, BeamPower, WeaponSpread
    }
    internal enum P3ModifierKind { Absolute, Relative }
    internal enum P3AdjacencyMode { Orthogonal, IncludingDiagonal, PerSide }
    internal enum P3LocalChange { IncreaseMagnitude, CompensatePenalty }
    internal enum P3ConditionResource { Hull, Shield, Energy }
    internal enum P3ConditionOperator { Below, AtMost, Above, AtLeast }
    internal enum P3ConditionPhase { Ready, Active, Cooldown }

    internal sealed class P3WeaponSelector
    {
        internal readonly P3WeaponFamily? Family;
        internal readonly InstallationCalibre? Calibre;
        internal readonly InstallationKind? Mount;
        internal readonly DefinitionId? Model;

        internal P3WeaponSelector(P3WeaponFamily? family = null, InstallationCalibre? calibre = null,
            InstallationKind? mount = null, DefinitionId? model = null)
        {
            Family = family;
            Calibre = calibre;
            Mount = mount;
            Model = model;
        }

        internal bool Matches(P3WeaponModel weapon, InstallationKind kind) =>
            (!Family.HasValue || weapon.Family == Family) && (!Calibre.HasValue || weapon.Calibre == Calibre) &&
            (!Mount.HasValue || kind == Mount) && (!Model.HasValue || weapon.Id == Model);
    }

    internal sealed class P3EquipmentEffect
    {
        internal readonly DefinitionId Id;
        internal readonly P3EquipmentStat Stat;
        internal readonly P3ModifierKind Kind;
        internal readonly double Value;
        internal readonly P3WeaponSelector Selector;

        internal P3EquipmentEffect(DefinitionId id, P3EquipmentStat stat, P3ModifierKind kind,
            double value, P3WeaponSelector selector = null)
        {
            Id = id;
            Stat = stat;
            Kind = kind;
            Value = value;
            Selector = selector;
        }
    }

    internal sealed class P3LocalEffect
    {
        internal readonly DefinitionId Id, TargetEffect;
        internal readonly P3AdjacencyMode Mode;
        internal readonly P3LocalChange Change;
        internal readonly double Fraction;

        internal P3LocalEffect(DefinitionId id, DefinitionId targetEffect, P3AdjacencyMode mode,
            P3LocalChange change, double fraction)
        {
            Id = id;
            TargetEffect = targetEffect;
            Mode = mode;
            Change = change;
            Fraction = fraction;
        }
    }

    internal sealed class P3ConditionDefinition
    {
        internal DefinitionId Id { get; }
        internal P3ConditionResource Resource { get; }
        internal P3ConditionOperator Operator { get; }
        internal double Threshold { get; }
        internal int DurationTicks { get; }
        internal int CooldownTicks { get; }
        internal IReadOnlyList<P3EquipmentEffect> Effects { get; }

        internal P3ConditionDefinition(DefinitionId id, P3ConditionResource resource, P3ConditionOperator comparison,
            double threshold, double duration, double cooldown, IEnumerable<P3EquipmentEffect> effects)
        {
            if (!id.IsValid || !Enum.IsDefined(typeof(P3ConditionResource), resource) ||
                !Enum.IsDefined(typeof(P3ConditionOperator), comparison) || !double.IsFinite(threshold) ||
                threshold is < 0 or > 1 || duration <= 0)
                throw new ArgumentException("Invalid equipment condition.");
            Id = id;
            Resource = resource;
            Operator = comparison;
            Threshold = threshold;
            DurationTicks = Math.Max(1, Ticks(duration));
            CooldownTicks = Ticks(cooldown);
            Effects = Array.AsReadOnly(effects.ToArray());
            if (Effects.Count == 0)
                throw new ArgumentException("An equipment condition needs a modifier.");
        }

        private static int Ticks(double seconds)
        {
            double ticks = Math.Ceiling(seconds * 10);
            if (!double.IsFinite(ticks) || seconds < 0 || ticks > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(seconds));
            return (int)ticks;
        }

        internal double? ReadRatio(in ShipSnapshot ship, P3ResourceProfile permanent)
        {
            var (current, maximum) = Resource switch
            {
                P3ConditionResource.Hull => (ship.Resources.ExactHull, permanent.MaxHullHP),
                P3ConditionResource.Shield => ((double)ship.Resources.Shield, permanent.MaxShieldF),
                _ => (ship.P3WeaponEnergyMJ, permanent.MaxWeaponEnergyMJ)
            };
            return maximum > 0 ? current / maximum : null;
        }

        internal bool Meets(double ratio) => Operator switch
        {
            P3ConditionOperator.Below => ratio < Threshold,
            P3ConditionOperator.AtMost => ratio <= Threshold,
            P3ConditionOperator.Above => ratio > Threshold,
            _ => ratio >= Threshold
        };
    }

    internal readonly struct P3ConditionState
    {
        internal readonly P3ConditionPhase Phase;
        internal readonly long Until;

        internal P3ConditionState(P3ConditionPhase phase, long until) { Phase = phase; Until = until; }

        internal P3ConditionState At(long tick, P3ConditionDefinition definition, double? ratio)
        {
            if (Phase != P3ConditionPhase.Ready && tick < Until)
                return this;
            if (Phase == P3ConditionPhase.Active)
                return new P3ConditionState(P3ConditionPhase.Cooldown, tick + definition.CooldownTicks);
            return ratio.HasValue && definition.Meets(ratio.Value)
                ? new P3ConditionState(P3ConditionPhase.Active, tick + definition.DurationTicks) : default;
        }
    }

    internal sealed class P3EquipmentModel
    {
        private readonly IReadOnlyList<Vector2Int>[] masks = new IReadOnlyList<Vector2Int>[4];
        private readonly int carriers, rotations;
        internal DefinitionId Id { get; }
        internal string Name { get; }
        internal P3EquipmentCategory Category { get; }
        internal int? Limit { get; }
        internal IReadOnlyList<P3EquipmentEffect> Permanent { get; }
        internal IReadOnlyList<P3LocalEffect> Local { get; }
        internal IReadOnlyList<P3ConditionDefinition> Conditions { get; }
        internal P3ModuleModel Functional { get; }
        internal double Scale { get; private set; } = 1;

        internal P3EquipmentModel(DefinitionId id, string name, P3EquipmentCategory category,
            IEnumerable<Vector2Int> cells, int carriers, int rotations = 15, int? limit = null,
            IEnumerable<P3EquipmentEffect> permanent = null, IEnumerable<P3LocalEffect> local = null,
            IEnumerable<P3ConditionDefinition> conditions = null, P3ModuleModel functional = null)
        {
            if (!id.IsValid || string.IsNullOrWhiteSpace(name) || !Enum.IsDefined(typeof(P3EquipmentCategory), category) ||
                carriers is <= 0 or > 255 || rotations is <= 0 or > 15 || limit is <= 0 or > 256 ||
                (category == P3EquipmentCategory.Functional) != (functional != null))
                throw new ArgumentException("Invalid equipment model metadata.");
            var shape = cells.ToArray();
            if (shape.Length is 0 or > 256 || shape.Any(cell => (uint)cell.x >= 16 || (uint)cell.y >= 16) ||
                shape.Distinct().Count() != shape.Length || shape.Min(cell => cell.x) != 0 || shape.Min(cell => cell.y) != 0)
                throw new ArgumentException("The mask needs unique, normalized cells within 16×16.");

            Id = id;
            Name = name;
            Category = category;
            this.carriers = carriers;
            this.rotations = rotations;
            Limit = limit;
            Functional = functional;
            Permanent = Array.AsReadOnly(permanent?.ToArray() ?? Array.Empty<P3EquipmentEffect>());
            Local = Array.AsReadOnly(local?.ToArray() ?? Array.Empty<P3LocalEffect>());
            Conditions = Array.AsReadOnly(conditions?.ToArray() ?? Array.Empty<P3ConditionDefinition>());

            var ids = new HashSet<DefinitionId>();
            if (Conditions.Any(condition => condition == null))
                throw new ArgumentException("An equipment condition is missing.");
            foreach (var effect in Permanent.Concat(Conditions.SelectMany(condition => condition.Effects)))
                if (effect == null || !ids.Add(effect.Id) || !P3EquipmentStats.Valid(effect))
                    throw new ArgumentException("Invalid or duplicated equipment modifier.");
            foreach (var effect in Local)
                if (effect == null || !effect.Id.IsValid || !ids.Add(effect.Id) || !effect.TargetEffect.IsValid ||
                    !Enum.IsDefined(typeof(P3AdjacencyMode), effect.Mode) || !Enum.IsDefined(typeof(P3LocalChange), effect.Change) ||
                    !double.IsFinite(effect.Fraction) || effect.Fraction < 0)
                    throw new ArgumentException("Invalid or duplicated adjacency modifier.");
            foreach (var condition in Conditions)
                if (!ids.Add(condition.Id))
                    throw new ArgumentException("Duplicated condition ID.");

            for (int angle = 0; angle < masks.Length; angle++)
            {
                int left = shape.Min(cell => cell.x), top = shape.Min(cell => cell.y);
                masks[angle] = Array.AsReadOnly(shape.Select(cell => new Vector2Int(cell.x - left, cell.y - top))
                    .OrderBy(cell => cell.y).ThenBy(cell => cell.x).ToArray());
                shape = shape.Select(cell => new Vector2Int(-cell.y, cell.x)).ToArray();
            }
        }

        internal P3EquipmentModel Scaled(double factor)
        {
            if (factor == 1) return this;
            var effects = Permanent.Select(e => new P3EquipmentEffect(e.Id, e.Stat, e.Kind,
                e.Value > 0 ? e.Value * factor : e.Value, e.Selector));
            return new P3EquipmentModel(Id, Name, Category, masks[0], carriers, rotations, Limit,
                effects, Local, Conditions, Functional) { Scale = Scale * factor };
        }

        internal bool Allows(P3ModuleCarrier carrier) => (carriers & (1 << (int)carrier)) != 0;
        internal IReadOnlyList<Vector2Int> Mask(int rotation) => (uint)rotation < 4 && (rotations & (1 << rotation)) != 0
            ? masks[rotation] : null;

        internal static P3EquipmentModel FromFunctional(P3ModuleModel model)
        {
            var cells = from y in Enumerable.Range(0, model.Size) from x in Enumerable.Range(0, model.Size)
                select new Vector2Int(x, y);
            int allowed = 0;
            foreach (P3ModuleCarrier carrier in Enum.GetValues(typeof(P3ModuleCarrier)))
                if (model.Allows(carrier))
                    allowed |= 1 << (int)carrier;
            return new P3EquipmentModel(model.Id, model.Name, P3EquipmentCategory.Functional, cells, allowed, functional: model);
        }
    }
}
