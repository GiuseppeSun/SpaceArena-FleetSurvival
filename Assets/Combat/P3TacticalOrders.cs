using System;
using System.Collections.Generic;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal enum P3OrderKind { AttackEnemies, AttackTarget, MoveTo, Follow, Protect }
    internal enum P3OrderSource { Default, Fleet, Group, Individual }
    internal enum P3OrderMode { Replace, Append }
    internal enum P3OrderEventKind { Issued, Rejected, Replaced, Appended, Cleared, Activated, Completed, Skipped, Suspended, Resumed }
    internal enum P3OrderReason { None, InvalidCarrier, InvalidType, InvalidTarget, InvalidPoint, TargetLost, Arrived, Replaced, Cancelled }
    internal enum P3OrderSuppression { None, Retreat, Evasion, Navigation, Manual }

    internal readonly struct P3OrderRequest
    {
        internal readonly P3OrderKind Kind;
        internal readonly InstanceId Target;
        internal readonly Vector3 Point;

        internal P3OrderRequest(P3OrderKind kind, InstanceId target = default, Vector3 point = default)
        {
            Kind = kind;
            Target = target;
            Point = point;
        }
    }

    internal readonly struct P3Order : IEquatable<P3Order>
    {
        internal readonly long Id;
        internal readonly P3OrderSource Source;
        internal readonly P3OrderRequest Request;
        internal readonly int IssuedAtTick;
        internal readonly long AssignmentVersion;

        internal P3Order(long id, P3OrderSource source, P3OrderRequest request, int issuedAtTick, long assignmentVersion = 0)
        {
            Id = id;
            Source = source;
            Request = request;
            IssuedAtTick = issuedAtTick;
            AssignmentVersion = assignmentVersion;
        }

        internal P3OrderKind Kind => Request.Kind;
        internal InstanceId Target => Request.Target;
        internal Vector3 Point => Request.Point;
        internal bool IsIndependentMovement => Kind is P3OrderKind.MoveTo or P3OrderKind.Follow;
        public bool Equals(P3Order other) => Id == other.Id && Source == other.Source && AssignmentVersion == other.AssignmentVersion;
        public override bool Equals(object obj) => obj is P3Order other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Id, Source, AssignmentVersion);
        public static bool operator ==(P3Order left, P3Order right) => left.Equals(right);
        public static bool operator !=(P3Order left, P3Order right) => !left.Equals(right);
    }

    // Providers supply stable positive IDs within their own source. A finished task must receive a new ID to run again.
    internal interface IP3OrderProvider
    {
        bool TryGetOrder(InstanceId carrier, out P3Order order);
    }

    internal interface IP3OrderResultProvider : IP3OrderProvider
    {
        void OrderEnded(InstanceId carrier, in P3Order order, P3OrderReason reason);
    }

    internal readonly struct P3OrderEvent
    {
        internal readonly int Tick;
        internal readonly InstanceId Carrier;
        internal readonly P3OrderEventKind Kind;
        internal readonly P3Order Order;
        internal readonly P3Order Previous;
        internal readonly P3Order Current;
        internal readonly P3OrderReason Reason;
        internal readonly P3OrderSuppression Suppression;
        internal readonly int Length;
        internal readonly long Version;

        internal P3OrderEvent(int tick, InstanceId carrier, P3OrderEventKind kind, P3Order order,
            P3Order previous, P3Order current, P3OrderReason reason, P3OrderSuppression suppression,
            int length, long version)
        {
            Tick = tick;
            Carrier = carrier;
            Kind = kind;
            Order = order;
            Previous = previous;
            Current = current;
            Reason = reason;
            Suppression = suppression;
            Length = length;
            Version = version;
        }
    }

    internal readonly struct P3OrderSnapshot
    {
        internal readonly InstanceId Carrier;
        internal readonly IReadOnlyList<P3Order> Queue;
        internal readonly P3Order Active;
        internal readonly long Version;
        internal readonly P3OrderReason LastTransition;
        internal readonly P3OrderReason LastRejection;
        internal readonly P3OrderSuppression Suppression;
        internal readonly Vector3 EscortLocalDirection;
        internal readonly InstanceId ProtectThreat;
        internal readonly int NextCheck;
        internal readonly float Distance;
        internal readonly float Speed;
        internal readonly float DesiredGap;
        internal readonly float SurfaceGap;
        internal readonly bool Constrained, ProtectEngaged;
        internal readonly long EndedGroup, EndedFleet;

        internal P3OrderSnapshot(InstanceId carrier, IReadOnlyList<P3Order> queue, P3Order active, long version,
            P3OrderReason lastTransition, P3OrderReason lastRejection, P3OrderSuppression suppression, Vector3 escortLocalDirection,
            InstanceId protectThreat, int nextCheck, float distance, float speed,
            float desiredGap, float surfaceGap, bool constrained, bool protectEngaged = false,
            long endedGroup = 0, long endedFleet = 0)
        {
            Carrier = carrier;
            Queue = queue;
            Active = active;
            Version = version;
            LastTransition = lastTransition;
            LastRejection = lastRejection;
            Suppression = suppression;
            EscortLocalDirection = escortLocalDirection;
            ProtectThreat = protectThreat;
            NextCheck = nextCheck;
            Distance = distance;
            Speed = speed;
            DesiredGap = desiredGap;
            SurfaceGap = surfaceGap;
            Constrained = constrained;
            ProtectEngaged = protectEngaged;
            EndedGroup = endedGroup;
            EndedFleet = endedFleet;
        }
    }

    internal sealed class P3OrderQueue
    {
        private readonly Queue<P3Order> queue = new();
        internal P3Order Active;
        internal Vector3 EscortLocalDirection;
        internal P3OrderSuppression Suppression;
        internal P3OrderReason LastTransition, LastRejection;
        internal long Version, EndedGroup, EndedFleet, EndedGroupAssignment, EndedFleetAssignment;
        internal int NextCheck;
        internal int Count => queue.Count;
        internal P3Order Head => queue.Peek();
        internal IEnumerable<P3Order> Pending => queue;

        internal void Push(in P3Order order, bool replace)
        {
            if (replace)
                queue.Clear();
            queue.Enqueue(order);
            Version++;
        }

        internal void Clear()
        {
            queue.Clear();
            Version++;
        }

        internal void Pop()
        {
            queue.Dequeue();
            Version++;
        }

        internal P3OrderSnapshot Capture(InstanceId carrier, InstanceId protectThreat,
            in P3OrderMotionStatus motion) => new(carrier, Array.AsReadOnly(queue.ToArray()), Active, Version,
                LastTransition, LastRejection, Suppression, EscortLocalDirection, protectThreat, NextCheck,
                motion.Distance, motion.Speed, motion.DesiredGap, motion.SurfaceGap, motion.Constrained,
                motion.ProtectEngaged, EndedGroup, EndedFleet);
    }

    internal readonly struct P3OrderMotionStatus
    {
        internal readonly P3Order Order;
        internal readonly P3OrderSuppression Suppression;
        internal readonly float Distance;
        internal readonly float Speed;
        internal readonly float DesiredGap;
        internal readonly float SurfaceGap;
        internal readonly bool Constrained;
        internal readonly bool ProtectEngaged;

        internal P3OrderMotionStatus(P3Order order, P3OrderSuppression suppression, float distance, float speed,
            float desiredGap, float surfaceGap, bool constrained, bool protectEngaged)
        {
            Order = order;
            Suppression = suppression;
            Distance = distance;
            Speed = speed;
            DesiredGap = desiredGap;
            SurfaceGap = surfaceGap;
            Constrained = constrained;
            ProtectEngaged = protectEngaged;
        }
    }

    internal struct P3OrderMetrics
    {
        internal long Replacements, Appends, Completed, Skipped, Checks, Activations, Clears, LastTicks;
    }
}
