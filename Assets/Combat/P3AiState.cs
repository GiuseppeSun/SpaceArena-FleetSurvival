using System;
using System.Collections.Generic;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal enum P3AiMode { Combat, Retreat, ManualOverride }
    internal enum P3AiTargetSource { None, Automatic, ForcedAttack }
    internal enum P3AiTargetReason { Search, Reassessment, DirectOrder, OrderCleared, Invalid, Destroyed }
    internal enum P3AiConcentration { NotApplicable, WithinLimit, Exceeded, MissingRating }
    internal enum P3AiCalibreSource { Unarmed, LargestInstalled, Override, OverrideUnavailable }

    [Flags]
    internal enum P3AiRetreatReason { None = 0, Shield = 1, Energy = 2, ShieldAndEnergy = Shield | Energy }

    internal interface IP3AiBattleRating
    {
        bool TryGet(InstanceId id, out double rating);
    }

    internal sealed class P3AiDiagnosticRating : IP3AiBattleRating
    {
        private readonly Dictionary<InstanceId, double> ratings = new();

        internal bool Set(InstanceId id, double rating)
        {
            if (!id.IsValid || !P3AiProfile.Positive(rating))
                return false;
            ratings[id] = rating;
            return true;
        }

        public bool TryGet(InstanceId id, out double rating) => ratings.TryGetValue(id, out rating);
    }

    internal readonly struct P3AiContact
    {
        internal readonly ShipSnapshot Ship;
        internal readonly P3ModuleCarrier Category;
        internal readonly Vector3 LocalColliderCenter, ColliderHalfSize;

        internal P3AiContact(in ShipSnapshot ship, P3ModuleCarrier category, Vector3 center, Vector3 halfSize)
        {
            Ship = ship;
            Category = category;
            LocalColliderCenter = center;
            ColliderHalfSize = halfSize;
        }
    }

    internal readonly struct P3AiTask
    {
        internal readonly InstanceId Target;
        internal readonly P3AiTargetSource Source;

        internal P3AiTask(InstanceId target, P3AiTargetSource source)
        {
            Target = target;
            Source = source;
        }
    }

    internal readonly struct P3AiIntent
    {
        internal readonly DefinitionId Profile;
        internal readonly InstanceId Target;
        internal readonly P3AiMode Mode;
        internal readonly double? WorkingRange;
        internal readonly Vector3 RetreatDirection;
        internal readonly Quaternion? PreferredOrientation;
        internal readonly P3Order Order;
        internal readonly Vector3 EscortLocalDirection;

        internal P3AiIntent(P3AiProfile profile, P3AiTask task, P3AiMode mode, double? range,
            Vector3 direction, Quaternion? orientation, P3Order order, Vector3 escortLocalDirection)
        {
            Profile = profile.Id;
            Target = task.Target;
            Mode = mode;
            WorkingRange = range;
            RetreatDirection = direction;
            PreferredOrientation = orientation;
            Order = order;
            EscortLocalDirection = escortLocalDirection;
        }

        internal bool HasTarget => Target.IsValid;
    }

    internal readonly struct P3AiLoadout
    {
        internal readonly InstallationCalibre? Calibre;
        internal readonly P3AiCalibreSource Source;
        internal readonly double? WorkingRange;

        internal P3AiLoadout(InstallationCalibre? calibre, P3AiCalibreSource source, double? workingRange)
        {
            Calibre = calibre;
            Source = source;
            WorkingRange = workingRange;
        }

        internal static P3AiLoadout Read(P3Battery battery, P3AiProfile profile)
        {
            Span<double> minima = stackalloc double[4];
            minima.Fill(double.PositiveInfinity);
            InstallationCalibre? largest = null;
            foreach (var mount in battery.Mounts)
            {
                if (mount.EquippedWeapon is not { } weapon)
                    continue;
                var calibre = weapon.Model.Calibre;
                if (!largest.HasValue || calibre > largest.Value)
                    largest = calibre;
                // Guided RangeMetres is the launch range. A projectile's maximum path is separate.
                minima[(int)calibre] = Math.Min(minima[(int)calibre], weapon.Stats.RangeMetres);
            }
            if (!largest.HasValue)
                return new P3AiLoadout(null, P3AiCalibreSource.Unarmed, null);

            var selected = largest.Value;
            var source = P3AiCalibreSource.LargestInstalled;
            if (profile.CalibreOverride is { } requested)
            {
                if (double.IsFinite(minima[(int)requested]))
                {
                    selected = requested;
                    source = P3AiCalibreSource.Override;
                }
                else
                    source = P3AiCalibreSource.OverrideUnavailable;
            }
            return new P3AiLoadout(selected, source, profile.RangeOverride ?? profile.RangeFactor * minima[(int)selected]);
        }
    }

    internal readonly struct P3AiLocalTarget
    {
        internal readonly DefinitionId Mount;
        internal readonly InstanceId Target;
        internal P3AiLocalTarget(DefinitionId mount, InstanceId target) { Mount = mount; Target = target; }
    }

    internal sealed class P3AiState
    {
        internal readonly P3Battery Battery;
        internal readonly ShipSide Side;
        internal readonly FleetHullClass Class;
        internal P3AiProfile Profile;
        internal P3AiLoadout Loadout;
        internal P3AiTask Task, SavedTask;
        internal P3AiMode Mode;
        internal P3AiRetreatReason RetreatReason;
        internal P3AiTargetReason LastTargetReason;
        internal P3AiConcentration Concentration;
        internal P3OrderQueue Orders;
        internal P3Order ActiveOrder => Orders?.Active ?? default;
        internal InstanceId ForcedAttackTarget =>
            ActiveOrder.Kind == P3OrderKind.AttackTarget ? ActiveOrder.Target : default;
        internal P3OrderMotionStatus OrderMotion;
        internal long LoadoutRevision = -1;
        internal long NextResource, NextSearch, NextReassessment, NextLocal;
        internal long? RetreatStarted;
        internal double? ShieldRatio, EnergyRatio;
        internal bool Retreating, ManualObserved, CheckResources, OrderChanged;
        internal int LastFleetResourceTick;
        internal Vector3 RetreatDirection;
        internal Quaternion? PreferredOrientation;

        internal P3AiState(P3Battery battery, ShipSide side, FleetHullClass hullClass, P3AiProfile profile)
        {
            Battery = battery;
            Side = side;
            Class = hullClass;
            Profile = profile;
        }

        internal P3AiIntent Intent => new(Profile, Task, Mode, Loadout.WorkingRange, RetreatDirection,
            PreferredOrientation, ActiveOrder, Orders?.EscortLocalDirection ?? Vector3.zero);
    }

    internal sealed class P3AiSnapshot
    {
        internal readonly InstanceId Carrier, ForcedAttackTarget;
        internal readonly P3AiProfile Profile;
        internal readonly P3AiLoadout Loadout;
        internal readonly P3AiTask Task, SavedTask;
        internal readonly P3AiIntent Intent;
        internal readonly P3AiTargetReason LastTargetReason;
        internal readonly P3AiConcentration Concentration;
        internal readonly P3AiRetreatReason RetreatReason;
        internal readonly bool Retreating, ManualOverride, OrderChanged, ResourceCheckPending;
        internal readonly long? RetreatStarted;
        internal readonly double? ShieldRatio, EnergyRatio;
        internal readonly long NextResource, NextSearch, NextReassessment, NextLocal;
        internal readonly IReadOnlyList<P3AiLocalTarget> LocalTargets;

        internal P3AiSnapshot(InstanceId carrier, P3AiState state, P3AiLocalTarget[] local)
        {
            Carrier = carrier;
            ForcedAttackTarget = state.ForcedAttackTarget;
            Profile = state.Profile;
            Loadout = state.Loadout;
            Task = state.Task;
            SavedTask = state.SavedTask;
            Intent = state.Intent;
            LastTargetReason = state.LastTargetReason;
            Concentration = state.Concentration;
            RetreatReason = state.RetreatReason;
            RetreatStarted = state.RetreatStarted;
            Retreating = state.Retreating;
            ManualOverride = state.Battery.Piloted;
            OrderChanged = state.OrderChanged;
            ResourceCheckPending = state.CheckResources;
            ShieldRatio = state.ShieldRatio;
            EnergyRatio = state.EnergyRatio;
            NextResource = state.NextResource;
            NextSearch = state.NextSearch;
            NextReassessment = state.NextReassessment;
            NextLocal = state.NextLocal;
            LocalTargets = Array.AsReadOnly(local);
        }
    }

    internal readonly struct P3AiTargetEvent
    {
        internal readonly int Tick;
        internal readonly InstanceId Carrier, Previous, Current;
        internal readonly DefinitionId Profile;
        internal readonly P3AiTargetReason Reason;
        internal readonly P3ModuleCarrier? Category;
        internal readonly double? Distance;
        internal readonly P3AiTargetSource Source;
        internal readonly P3AiConcentration Concentration;

        internal P3AiTargetEvent(int tick, InstanceId carrier, InstanceId previous, P3AiState state,
            P3ModuleCarrier? category, double? distance)
        {
            Tick = tick;
            Carrier = carrier;
            Previous = previous;
            Current = state.Task.Target;
            Profile = state.Profile.Id;
            Reason = state.LastTargetReason;
            Category = category;
            Distance = distance;
            Source = state.Task.Source;
            Concentration = state.Concentration;
        }
    }

    internal readonly struct P3AiResourceEvent
    {
        internal readonly int Tick;
        internal readonly InstanceId Carrier;
        internal readonly P3AiMode Previous, Current;
        internal readonly double? ShieldRatio, EnergyRatio;
        internal readonly P3AiRetreatReason Reason;
        internal readonly P3AiThresholds Thresholds;

        internal P3AiResourceEvent(int tick, InstanceId carrier, P3AiMode previous, P3AiState state,
            P3AiRetreatReason reason)
        {
            Tick = tick;
            Carrier = carrier;
            Previous = previous;
            Current = state.Mode;
            ShieldRatio = state.ShieldRatio;
            EnergyRatio = state.EnergyRatio;
            Reason = reason;
            Thresholds = state.Profile.Thresholds;
        }
    }

    internal struct P3AiMetrics
    {
        internal long Searches, Reassessments, StrategicCandidates, LocalCandidates, LocalRequests, TargetChanges;
        internal long ResourceChecks, ResourceTransitions, SearchTime, LocalTime, RatingTime, ResourceTime, IntentTime;
        internal long LastStrategicTime, LastLocalTime, MaximumUpdatesPerTick;
    }
}
