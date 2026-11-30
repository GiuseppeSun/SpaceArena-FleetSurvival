using System;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed class WeaponBattery
    {
        private readonly struct Candidate : IComparable<Candidate>
        {
            internal readonly int Index;
            private readonly float cost;
            internal readonly long Id;

            internal Candidate(int index, float cost, long id)
            {
                Index = index;
                this.cost = cost;
                Id = id;
            }

            public int CompareTo(Candidate other)
            {
                int order = cost.CompareTo(other.cost);
                return order != 0 ? order : Id.CompareTo(other.Id);
            }
        }

        private readonly struct Request : IComparable<Request>
        {
            internal readonly int Index;
            private readonly int priority, waitingSince;

            internal Request(int index, int priority, int waitingSince)
            {
                Index = index;
                this.priority = priority;
                this.waitingSince = waitingSince;
            }

            public int CompareTo(Request other)
            {
                int order = priority.CompareTo(other.priority);
                if (order == 0)
                    order = waitingSince.CompareTo(other.waitingSince);
                return order != 0 ? order : Index.CompareTo(other.Index);
            }
        }

        internal readonly WeaponMount[] Mounts;
        internal readonly int InstallationCount, ProjectileSlots;
        private Candidate[] candidates;
        private CombatContact[] blockers;
        private readonly Request[] requests;
        private readonly int mainTier;
        private readonly float searchRange;
        private int candidateCount, blockerCount, requestCount, nextSearch;

        internal WeaponBattery(ReadOnlySpan<WeaponMountSpec> specs, int contactCapacity,
            WeaponMount[] previousByMount = null, int? installedAt = null)
        {
            Mounts = new WeaponMount[specs.Length];
            requests = new Request[specs.Length];
            candidates = new Candidate[contactCapacity];
            blockers = new CombatContact[contactCapacity];
            for (int i = 0; i < specs.Length; i++)
            {
                Mounts[i] = new WeaponMount(specs[i], previousByMount?[i], installedAt);
                var gun = specs[i].Gun;
                if (!specs[i].AdditionalBarrel)
                    InstallationCount++;
                ProjectileSlots += MixedGun.SlotsPerMount(gun.FlightLifetime, gun.IntervalMilliseconds);
                mainTier = Math.Max(mainTier, specs[i].Gun.Tier);
                searchRange = Mathf.Max(searchRange, specs[i].Gun.Range + specs[i].Pivot.magnitude +
                    specs[i].BarrelLength);
            }
        }

        internal void Track(int step, in ShipKinematics pose, in CombatContact own, in CombatContact primary,
            ReadOnlySpan<CombatContact> contacts, CombatTask task, Bounds obstacle, ShotOrigin origin, bool trigger,
            double arenaRadius = ContinuousContact.Arena, bool directPrimary = false)
        {
            if (contacts.Length > candidates.Length)
            {
                Array.Resize(ref candidates, contacts.Length);
                Array.Resize(ref blockers, contacts.Length);
            }
            if (step >= nextSearch)
            {
                RefreshCandidates(own, contacts, task, obstacle);
                nextSearch = step + FleetCombatAi.TacticalTicks;
            }

            blockerCount = 0;
            if (origin == ShotOrigin.Automatic)
            {
#if FS_TECH_01_PROFILE
                using var probe = new FleetTechProbe(FleetTechProbe.Section.BlockerCollection);
#endif
                // Large allies can block automatic fire. Use their current positions for permission on this tick.
                foreach (ref readonly var contact in contacts)
                    if (contact.Available && contact.Id != own.Id && contact.Side == own.Side &&
                        contact.Class == ShipContactClass.Large && !contact.StationaryBase)
                        blockers[blockerCount++] = contact;
            }

            var alliedBlockers = blockers.AsSpan(0, blockerCount);
            requestCount = 0;
            for (int i = 0; i < Mounts.Length; i++)
            {
                var mount = Mounts[i];
                var spec = mount.Spec;
                var frame = pose.Orientation * spec.Frame;
                var pivot = pose.Position + pose.Orientation * spec.Pivot;
                Vector3 aim = default;
                CombatContact target = default;
                if (own.Available)
                {
                    if (TryAim(spec, pose, pivot, frame, own, primary, alliedBlockers, obstacle, arenaRadius, out aim))
                        target = primary;
                    else if (!directPrimary || (own.Class == ShipContactClass.Large && spec.Gun.Tier < mainTier))
                    {
                        for (int j = 0; j < candidateCount; j++)
                        {
                            ref readonly var option = ref contacts[candidates[j].Index];
                            if (option.Id == primary.Id || option.Id.Value != candidates[j].Id ||
                                !TryAim(spec, pose, pivot, frame, own, option, alliedBlockers, obstacle, arenaRadius, out aim))
                                continue;
                            target = option;
                            break;
                        }
                    }
                }

                mount.Track(step, target.Id, aim, trigger);
                if (mount.ReadySince < 0)
                    continue;

                var actual = frame * mount.LocalDirection;
                mount.CheckActualLine(ClearsBarrel(own, pivot, actual, spec.BarrelLength, obstacle) &&
                    CombatTargeting.HasFiringLine(pivot + actual * spec.BarrelLength,
                    pose.LinearVelocity + actual * spec.Gun.Speed, target, spec.Gun, alliedBlockers, obstacle, arenaRadius));
                if (mount.ReadySince >= 0)
                {
                    int priority = spec.Gun.Tier == mainTier ? (target.Id == primary.Id ? 0 : 1) : 2;
                    requests[requestCount++] = new Request(i, priority, mount.ReadySince);
                }
            }
        }

        internal void Resolve(CombatRun combat, ProjectileRun flights, in ShipSnapshot source, ShotOrigin origin,
            int step)
        {
#if FS_TECH_01_PROFILE
            using var probe = new FleetTechProbe(FleetTechProbe.Section.WeaponResolve);
#endif
            Array.Sort(requests, 0, requestCount);
            for (int i = 0; i < requestCount; i++)
            {
                var mount = Mounts[requests[i].Index];
                var pose = source.Kinematics;
                var muzzle = mount.Muzzle(pose);
                var gun = mount.Spec.Gun;
                if (!flights.EnsureLaunchCapacity() || !combat.TrySpend(source.Id, gun.CostJoules, step))
                    break;
                flights.Spawn(source.Id, source.Side, origin, (float3)muzzle, (float3)pose.LinearVelocity,
                    (float3)(pose.Orientation * mount.HullDirection * gun.Speed),
                    gun.FlightLifetime, gun.ShieldDamageMegajoules, gun.HullDamage, gun.Style);
                mount.Fired(step);
            }
        }

        private void RefreshCandidates(in CombatContact own, ReadOnlySpan<CombatContact> contacts,
            CombatTask task, Bounds obstacle)
        {
#if FS_TECH_01_PROFILE
            using var probe = new FleetTechProbe(FleetTechProbe.Section.CandidateRefresh);
#endif
            candidateCount = 0;
            // Include the maximum relative travel before the next refresh, so a new in-range contact can be used.
            float range = searchRange + 40f;
            for (int i = 0; i < contacts.Length; i++)
            {
                ref readonly var contact = ref contacts[i];
                if (contact.Available && contact.Side != own.Side &&
                    (contact.ForAim(own.Position, obstacle).Position - own.Position).sqrMagnitude <= range * range)
                    candidates[candidateCount++] = new Candidate(i, CombatTargeting.Cost(own, contact, task, obstacle.center),
                        contact.Id.Value);
            }
            Array.Sort(candidates, 0, candidateCount);
        }

        private static bool ClearsBarrel(in CombatContact own, Vector3 pivot, Vector3 direction, float length,
            Bounds obstacle) => !own.StationaryBase ||
            !obstacle.IntersectRay(new Ray(pivot, direction), out float distance) || distance > length;

        private static bool TryAim(in WeaponMountSpec spec, in ShipKinematics pose, Vector3 pivot, Quaternion frame,
            in CombatContact own, in CombatContact target, ReadOnlySpan<CombatContact> blockers, Bounds obstacle,
            double arenaRadius, out Vector3 aim)
        {
            aim = default;
            var offset = target.ForAim(pivot, obstacle).Position - pivot;
            float outerRange = spec.Gun.Range + spec.BarrelLength;
            if (!target.Available || target.Side == own.Side || offset.sqrMagnitude > outerRange * outerRange ||
                !InterceptSolver.TrySolve(offset, target.Velocity - pose.LinearVelocity, spec.Gun.Speed,
                    spec.Gun.Lifetime, spec.BarrelLength, out var solution))
                return false;

            aim = Quaternion.Inverse(frame) * solution.Direction;
            return spec.Contains(aim) && ClearsBarrel(own, pivot, solution.Direction, spec.BarrelLength, obstacle) &&
                CombatTargeting.HasFiringLine(pivot + solution.Direction * spec.BarrelLength,
                pose.LinearVelocity + solution.Direction * spec.Gun.Speed, target, spec.Gun, blockers, obstacle, arenaRadius);
        }
    }
}
