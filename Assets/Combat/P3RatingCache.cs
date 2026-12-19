using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Core;

namespace FleetSurvival.Combat
{
    internal sealed class P3RatingCache : IP3AiBattleRating
    {
        private readonly P3WeaponRun run;
        private readonly Dictionary<InstanceId, RatingResult> presets = new();
        private readonly Dictionary<FleetHullClass, RatingResult> references = new();
        private P3Rating service = new(RatingProfile.Default);
        internal int Calculations { get; private set; }

        internal P3RatingCache(P3WeaponRun run) => this.run = run;

        internal void ChangeProfile(RatingProfile profile)
        {
            service = new P3Rating(profile);
            presets.Clear();
            references.Clear();
        }

        internal void Invalidate(InstanceId id) => presets.Remove(id);
        internal void Reset() => presets.Clear();

        internal RatingResult Reference(FleetHull hull)
        {
            if (!references.TryGetValue(hull.Class, out var value))
                references[hull.Class] = value = service.Calculate(P3Rating.Reference(hull));
            return value;
        }

        internal RatingResult Read(InstanceId id)
        {
            if (presets.TryGetValue(id, out var value)) return value;
            var state = run.Equipment.Read(id);
            if (state?.Permanent.Motion.Flight == null) return null;
            var guns = new List<RatingGun>();
            foreach (var mount in run.MountsOn(id))
            {
                var weapon = mount.EquippedWeapon;
                if (weapon == null) continue;
                guns.Add(new RatingGun(mount.Definition, weapon.Model,
                    run.Equipment.PermanentWeapon(mount, weapon), mount.EquippedCount) { Baseline = weapon.BaseStats });
            }
            var modules = state.Grid.Placements.Select(x => x.Model.Functional).Where(x => x != null).ToArray();
            var preset = $"{state.Hull}/{id.Value}/{state.Version}/" + string.Join(",", guns.Select(g =>
                $"{g.Mount.Id}={g.Model.Id}x{g.Count}"));
            value = service.Calculate(new RatingInput(preset, state.Permanent, guns, modules, state));
            Calculations++;
            return presets[id] = value;
        }

        public bool TryGet(InstanceId id, out double rating)
        {
            var result = Read(id);
            rating = result?.Total ?? 0;
            return result != null;
        }
    }
}
