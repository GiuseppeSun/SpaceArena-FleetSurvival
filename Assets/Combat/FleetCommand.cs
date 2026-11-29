using System.Collections.Generic;
using FleetSurvival.Core;

namespace FleetSurvival.Combat
{
    internal enum FleetOrderKind { AttackTarget, AttackEnemies, DefendBase, RetreatToBase }

    internal readonly struct FleetOrder : System.IEquatable<FleetOrder>
    {
        internal FleetOrderKind Kind { get; }
        internal InstanceId Target { get; }

        internal FleetOrder(FleetOrderKind kind, InstanceId target = default)
        {
            Kind = kind;
            Target = target;
        }

        public bool Equals(FleetOrder other) => Kind == other.Kind && Target == other.Target;
        public override bool Equals(object obj) => obj is FleetOrder other && Equals(other);
        public override int GetHashCode() => System.HashCode.Combine(Kind, Target);
    }

    internal sealed class FleetCommand
    {
        private readonly MixedRun run;
        private readonly HashSet<InstanceId> selection = new();
        private readonly Dictionary<InstanceId, FleetOrder> individual = new();
        private readonly List<InstanceId> expired = new();

        internal FleetCommand(MixedRun run) => this.run = run;

        internal IReadOnlyCollection<InstanceId> Selection => selection;
        internal FleetOrder? General { get; private set; }
        internal bool CanIssue => run.Allows(RunAction.ControlShips);
        internal FleetOrder? Individual(InstanceId id) => individual.TryGetValue(id, out var order) ? order : null;
        internal FleetOrder? Assigned(InstanceId id) => Individual(id) ?? General;
        internal bool IsSelected(InstanceId id) => selection.Contains(id);

        internal static bool IsAlly(MixedRun.Participant ship) =>
            ship is { Alive: true, Stationary: false } && ship.Motor.Snapshot.Side == ShipSide.Player;

        internal void ClearSelection() => selection.Clear();

        internal void Select(InstanceId id, bool toggle = false)
        {
            if (!toggle)
                selection.Clear();
            if (!run.TryGetLiving(id, out var ship) || !IsAlly(ship))
                return;
            if (!selection.Add(id) && toggle)
                selection.Remove(id);
        }

        internal void SelectWhere(System.Predicate<MixedRun.Participant> match, bool additive)
        {
            if (!additive)
                selection.Clear();
            foreach (var ship in run.Participants)
                if (IsAlly(ship) && (match == null || match(ship)))
                    selection.Add(ship.Id);
        }

        internal void SelectClass(InstanceId id, bool additive)
        {
            if (!run.TryGetLiving(id, out var ship) || !IsAlly(ship))
                return;
            var hull = ship.Motor.Snapshot.HullId;
            SelectWhere(candidate => candidate.Motor.Snapshot.HullId == hull, additive);
        }

        internal bool SetGeneral(FleetOrder? order)
        {
            if (!CanIssue || !Valid(order))
                return false;
            General = order;
            return true;
        }

        internal int SetIndividual(IEnumerable<InstanceId> recipients, FleetOrder? order)
        {
            if (!CanIssue || !Valid(order))
                return 0;
            int applied = 0;
            foreach (var id in recipients)
            {
                if (!run.TryGetLiving(id, out var ship) || !IsAlly(ship))
                    continue;
                if (order is { } next)
                    individual[id] = next;
                else
                    individual.Remove(id);
                applied++;
            }
            return applied;
        }

        internal bool IsEnemy(InstanceId id) =>
            run.TryGetLiving(id, out var ship) && ship.Motor.Snapshot.Side == ShipSide.Enemy;

        private bool Valid(FleetOrder? order) => order switch
        {
            null => true,
            { Kind: FleetOrderKind.AttackTarget } direct => IsEnemy(direct.Target),
            { Kind: FleetOrderKind.AttackEnemies or FleetOrderKind.DefendBase or FleetOrderKind.RetreatToBase } other =>
                !other.Target.IsValid,
            _ => false
        };

        internal void Remove(InstanceId id)
        {
            selection.Remove(id);
            individual.Remove(id);
            if (General is { Kind: FleetOrderKind.AttackTarget } general && general.Target == id)
                General = null;
            foreach (var (ship, order) in individual)
                if (order.Kind == FleetOrderKind.AttackTarget && order.Target == id)
                    expired.Add(ship);
            foreach (var ship in expired)
                individual.Remove(ship);
            expired.Clear();
        }
    }
}
