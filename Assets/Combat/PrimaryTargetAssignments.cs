using System;
using System.Collections.Generic;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed class PrimaryTargetAssignments
    {
        private readonly Dictionary<InstanceId, HashSet<FleetCombatAi>> attackers = new();
        private readonly Dictionary<InstanceId, CombatContact> playerRoom = new(), enemyRoom = new();

        internal int Count(InstanceId target) => attackers.TryGetValue(target, out var group) ? group.Count : 0;

        private static int Limit(in CombatContact target) => target.Class == ShipContactClass.Small ? 5 : 50;
        private Dictionary<InstanceId, CombatContact> Room(ShipSide side) =>
            side == ShipSide.Player ? playerRoom : enemyRoom;

        internal void BeginStep()
        {
            playerRoom.Clear();
            enemyRoom.Clear();
        }

        internal void Observe(in CombatContact contact)
        {
            if (contact.Available && Count(contact.Id) < Limit(contact))
                Room(contact.Side)[contact.Id] = contact;
        }

        internal CombatContact Choose(FleetCombatAi ai, in CombatContact own, in CombatContact tracked,
            ReadOnlySpan<CombatContact> opponents, Vector3 defendedPoint)
        {
            var room = Room(own.Side == ShipSide.Player ? ShipSide.Enemy : ShipSide.Player);
            if (tracked.Available && (room.ContainsKey(tracked.Id) ||
                (attackers.TryGetValue(tracked.Id, out var current) && current.Contains(ai) &&
                    (current.Count <= Limit(tracked) || room.Count == 0))))
                return tracked;

            CombatContact best = default;
            float bestCost = float.PositiveInfinity;
            foreach (var contact in room.Values)
            {
                float cost = CombatTargeting.Cost(own, contact, ai.Task, defendedPoint);
                if (cost < bestCost || (cost == bestCost && contact.Id.Value < best.Id.Value))
                {
                    best = contact;
                    bestCost = cost;
                }
            }
            return best.Available ? best
                : CombatTargeting.Select(own, ai.Target, opponents, ai.Task, defendedPoint);
        }

        internal void Assign(FleetCombatAi ai, in CombatContact target)
        {
            if (!target.Available)
                return;
            if (!attackers.TryGetValue(target.Id, out var group))
                attackers.Add(target.Id, group = new HashSet<FleetCombatAi>());
            if (group.Add(ai) && group.Count == Limit(target))
                Room(target.Side).Remove(target.Id);
        }

        internal void Release(FleetCombatAi ai, in CombatContact previous)
        {
            if (!attackers.TryGetValue(ai.Target, out var group) || !group.Remove(ai))
                return;
            if (group.Count == 0)
                attackers.Remove(ai.Target);
            Observe(previous);
        }

        internal void RemoveTarget(InstanceId id, ShipSide side)
        {
            Room(side).Remove(id);
            if (attackers.Remove(id, out var group))
                foreach (var ai in group)
                    ai.ForgetTarget();
        }
    }
}
