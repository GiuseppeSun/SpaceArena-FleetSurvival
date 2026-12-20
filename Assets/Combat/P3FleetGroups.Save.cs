using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class P3FleetGroups
    {
        [Serializable] internal sealed class Layout
        {
            public long LastGroup, LastSlot, LastOrder, LastAssignment;
            public Division[] Groups;
            public P3AiRun.SavedOrder[] Fleet;
            public Recipient[] Started, Completed;
        }

        [Serializable] internal sealed class Recipient { public long Group, Ship; }

        [Serializable] internal sealed class Division
        {
            public long Id, Flag, Lead, Revision, Assignment;
            public string Name;
            public Color Color;
            public Place[] Slots;
            public P3AiRun.SavedOrder[] Orders;
            public string[] Presets;
            public int[] Desired;
        }

        [Serializable] internal sealed class Place
        {
            public long Id, Ship, Escort, EscortTarget;
            public int EscortTick;
            public int Lane;
            public string Preset;
            public FleetHullClass Class;
            public Vector3 Half, Center, Offset, Position;
            public Quaternion Rotation;
            public bool Positioned;
        }

        internal Layout SaveLayout()
        {
            Recipient[] ToRows(IEnumerable<Receiver> set) => set.Select(r =>
                new Recipient { Group = r.Group.Value, Ship = r.Carrier.Value }).ToArray();
            return new Layout
            {
                LastGroup = groupHigh, LastSlot = slotHigh, LastOrder = orderHigh, LastAssignment = assignmentHigh,
                Fleet = player.Orders.Pending.Select(P3AiRun.SavedOrder.Capture).ToArray(),
                Started = ToRows(player.Started), Completed = ToRows(player.Completed),
                Groups = groups.Values.Where(g => g.Side == ShipSide.Player).Select(g => new Division
                {
                    Id = g.Id.Value, Name = g.Name, Color = g.Color, Flag = g.Flagship.Value, Lead = g.Leader.Value,
                    Revision = g.MembershipVersion, Assignment = g.CommandVersion,
                    Orders = g.Orders.Pending.Select(P3AiRun.SavedOrder.Capture).ToArray(),
                    Presets = g.Desired.Keys.Select(k => k.Value).ToArray(), Desired = g.Desired.Values.ToArray(),
                    Slots = g.Slots.Values.Select(s => new Place
                    {
                        Id = s.Id, Ship = s.Carrier.Value, Escort = s.Escort.Id,
                        EscortTarget = s.Escort.Target.Value, EscortTick = s.Escort.IssuedAtTick, Lane = s.Lane, Preset = s.Preset.Value, Class = s.Class,
                        Half = s.Half, Center = s.Center, Rotation = s.Orientation, Position = s.Position,
                        Positioned = s.HasPosition, Offset = s.Offset
                    }).ToArray()
                }).ToArray()
            };
        }

        internal void RestoreLayout(Layout layout)
        {
            if (layout == null) return;
            var slots = new HashSet<long>();
            var orders = new HashSet<long>();
            void Require(bool ok)
            {
                if (!ok) throw new ArgumentException("Invalid fleet layout");
            }
            InstanceId Ship(long value) => value == 0 ? default : new InstanceId(value);
            Require(groups.Count == 0 && layout.Groups != null && layout.LastGroup >= 0 &&
                layout.LastOrder >= 0 && layout.LastAssignment >= 0 && layout.LastSlot >= 0);
            groupHigh = layout.LastGroup;
            slotHigh = layout.LastSlot;
            orderHigh = layout.LastOrder;
            assignmentHigh = layout.LastAssignment;
            foreach (var row in layout.Groups)
            {
                Require(row != null && row.Id > 0 && row.Id <= groupHigh && ValidMetadata(row.Name, row.Color) &&
                    row.Slots != null && row.Presets != null && row.Desired?.Length == row.Presets.Length &&
                    row.Assignment >= 0 && row.Assignment <= layout.LastAssignment && row.Revision >= 0);
                var group = new Group(new P3GroupId(row.Id), ShipSide.Player, row.Name, row.Color);
                groups.Add(row.Id, group);
                for (int i = 0; i < row.Desired.Length; i++)
                    group.Desired.Add(new DefinitionId(row.Presets[i]), row.Desired[i]);
                foreach (var p in row.Slots)
                {
                    Require(p != null && p.Id > 0 && p.Id <= slotHigh && slots.Add(p.Id) && p.Ship >= 0 &&
                        Math.Abs((long)p.Lane) < 100000 && (uint)p.Class < 7);
                    var slot = new Slot(p.Id, p.Lane) { Preset = new DefinitionId(p.Preset), Class = p.Class,
                        Half = p.Half, Center = p.Center, Orientation = p.Rotation, Position = p.Position,
                        HasPosition = p.Positioned, Offset = p.Offset };
                    group.Slots.Add(p.Lane, slot);
                    group.MinLane = Math.Min(group.MinLane, p.Lane);
                    group.MaxLane = Math.Max(group.MaxLane, p.Lane);
                    if (p.Ship == 0) continue;
                    var id = Ship(p.Ship);
                    Require(TryParticipant(id, group.Side, out var contact) && !members.ContainsKey(id));
                    slot.Carrier = id;
                    if (p.Escort > 0 && p.EscortTarget == row.Lead && row.Lead > 0)
                    {
                        Require(p.Escort <= orderHigh && orders.Add(p.Escort));
                        slot.Escort = new P3Order(p.Escort, P3OrderSource.Group,
                            new P3OrderRequest(P3OrderKind.Protect, Ship(p.EscortTarget)), p.EscortTick);
                    }
                    members.Add(id, (group, slot));
                    presets[id] = slot.Preset;
                    UpdateAlive(group, slot.Preset, 1);
                    InvalidateSource(id);
                }
                Require((row.Flag == 0 || GroupOf(Ship(row.Flag)) == group.Id) &&
                    (row.Lead == 0 || GroupOf(Ship(row.Lead)) == group.Id));
                group.Flagship = Ship(row.Flag);
                group.Leader = Ship(row.Lead);
                group.MembershipVersion = row.Revision;
                group.CommandVersion = row.Assignment;
            }
            foreach (var row in layout.Groups)
                RestoreOrders(groups[row.Id].Orders, row.Orders, P3OrderSource.Group);
            foreach (var group in groups.Values)
                foreach (var order in group.Orders.Pending)
                    if (IsEscort(order.Request))
                        Require(!Reaches(GroupOf(order.Target), group.Id, default, null, new HashSet<P3GroupId>()));
            RestoreOrders(player.Orders, layout.Fleet, P3OrderSource.Fleet);
            RestoreReceivers(layout.Started, player.Started);
            RestoreReceivers(layout.Completed, player.Completed);
            dirty = true;

            void RestoreReceivers(Recipient[] rows, HashSet<Receiver> set)
            {
                Require(rows != null);
                foreach (var r in rows)
                {
                    Require(r != null);
                    if (groups.ContainsKey(r.Group) || r.Ship > 0 && ai.HasFleetPilot(Ship(r.Ship)))
                        set.Add(new Receiver(new P3GroupId(r.Group), Ship(r.Ship)));
                }
            }

            void RestoreOrders(P3OrderQueue queue, P3AiRun.SavedOrder[] rows, P3OrderSource source)
            {
                Require(rows != null);
                foreach (var row in rows)
                {
                    Require(row != null && row.Id > 0 && row.Id <= orderHigh && orders.Add(row.Id) &&
                        row.Issued >= 0 && row.Issued <= combat.Movement.StepNumber && row.Target >= 0);
                    var request = new P3OrderRequest(row.Kind, Ship(row.Target), row.Point);
                    if (row.Target > 0 && !ai.HasFleetPilot(request.Target)) continue;
                    Require(ai.ValidateFleetOrder(ShipSide.Player, default, request) == P3OrderReason.None);
                    queue.Push(new P3Order(row.Id, source, request, row.Issued), false);
                }
                if (queue.Count > 0) queue.Active = queue.Head;
            }
        }
    }
}
