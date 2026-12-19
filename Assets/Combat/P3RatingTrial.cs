using System;
using System.Linq;
using System.Text;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using UnityEngine;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.Combat
{
    internal static class P3RatingTrial
    {
        private static void Require(bool ok, string detail)
        {
            if (!ok) throw new InvalidOperationException("D1 " + detail);
        }

        internal static string Describe(RatingResult r) => FormattableString.Invariant(
            $"{r.Preset} BR={r.Total:F3} F={r.Fire:F3} D={r.Defense:F3} M={r.Motion:F3} S={r.Support:F3} X={r.Special:F3} PD={r.PD:F3} repair={r.Repair:F3} peak={r.Peak:F4} sustained={r.Sustained:F4}");

        internal static string Battle(int index, int seed, string variant)
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat, seed: (ulong)seed);
            var catalog = SurvivalCatalog.Stock;
            var hull = catalog.FleetHulls.Ships[index];
            var cache = weapons.Ratings;
            var reference = cache.Reference(hull);
            ShipMotor Spawn(FleetHull type, Vector3 position, bool enemy = false) =>
                type.Spawn(combat, new ShipKinematics(position, Quaternion.Euler(0, enemy ? 180 : 0, 0),
                    Vector3.zero, Vector3.zero), enemy ? ShipSide.Enemy : ShipSide.Player);
            var source = Spawn(hull, Vector3.zero);
            var id = source.Snapshot.Id;
            var target = Spawn(catalog.FleetHulls.Ships[6], index >= 4 ? new Vector3(seed == 41 ? 2100 : 2650, 400, 0) :
                new Vector3(seed == 41 ? 0 : 140, 0, seed == 41 ? 2600 : 3150), true);
            var battery = weapons.Attach(source, hull.Class, hull.Installations);
            int volleys = 0, interceptions = 0, active = 0;
            double repaired = 0;
            battery.VolleyFired += _ => volleys++;
            weapons.Modules.Interception += _ => interceptions++;
            weapons.Modules.RepairApplied += e => repaired += e.Actual;
            void Arm(P3Battery pack, FleetHull type, ShipMotor victim, string mode)
            {
                var guns = P3Rating.Reference(type).Guns;
                for (int i = 0; i < guns.Count; i++)
                {
                    var model = mode.StartsWith("beam.") || mode == "burst"
                        ? catalog.P3Weapons.B8Models.Single(x => x.Id.Value == "weapon.b8.test." + mode) : guns[i].Model;
                    var mount = pack.Mounts[i];
                    Require(weapons.Equip(mount, 0, model), "mount " + model.Id);
                    mount.LockedTarget = victim.Snapshot.Id;
                    mount.Target = victim.Snapshot.Kinematics.Position;
                    mount.RepeatAutomatic = true;
                }
            }
            var empty = cache.Read(id);
            if (variant != "empty") Arm(battery, hull, target, variant);
            var stock = cache.Read(id);
            if (variant == "stock") Require(stock.Total == reference.Total, "reference drift");
            var snapshot = stock.Freeze();
            if (variant == "support")
            {
                var ally = Spawn(catalog.FleetHulls.Ships[2], Vector3.right * 350);
                combat.QueueP3DiagnosticHit(ally.Snapshot.Id, float.MaxValue, 0);
                combat.QueueP3DiagnosticHit(ally.Snapshot.Id, 0, 9000);
                var attacker = catalog.FleetHulls.Ships[1];
                var enemy = Spawn(attacker, new Vector3(-120,0,1200), true);
                Arm(weapons.Attach(enemy, attacker.Class, attacker.Installations), attacker, source, "stock");
                foreach (var m in catalog.DiagnosticModules.Models.Where(x => x.Size == 1 || x.Kind == P3ModuleKind.Repair))
                    Require(weapons.Modules.TryEquip(id, m, out _), "functional " + m.Id);
            }
            if (variant is "reserve" or "shield" or "drive" or "regenerator")
            {
                var model = catalog.EquipmentModules.Find(new DefinitionId("module.b9.test." + variant));
                Require(weapons.Equipment.TryApplyDiagnostic(id, new[] {
                    new P3EquipmentPlacement(default, model, Vector2Int.zero, 0) }, out var error), error);
            }
            if (variant is "boost" or "limited")
            {
                var r = source.Snapshot.Stats.P3Resources;
                Require(combat.TrySetP3Resources(id, new P3ResourceProfile(r.MaxHullHP * (variant == "boost" ? 2 : 1),
                    r.MaxShieldF, r.ShieldRecoveryFPerSecond, r.ShieldRecoveryDelaySeconds,
                    variant == "limited" ? 600 : r.MaxWeaponEnergyMJ, variant == "limited" ? 0 : r.GeneratorPowerMW)), "resources");
            }
            var current = cache.Read(id);
            int builds = cache.Calculations;
            if (variant == "reserve") combat.QueueP3DiagnosticHit(id, source.Snapshot.Stats.MaxShield * .9f, 0);
            var before = target.Snapshot.Resources;
            double hits = 0, hullHits = 0;
            float maxSpeed = 0;
            for (int tick = 0; tick < 600; tick++)
            {
                if (variant == "reserve")
                {
                    battery.Piloted = tick >= 80 && tick < 100;
                    if (weapons.Equipment.Read(id).Conditions.Values.Any(c => c.Phase == P3ConditionPhase.Active)) active++;
                }
                if (variant == "drive") source.Command = new MovementCommand(tick < 180 ? Vector3.forward : Vector3.zero, Vector3.zero);
                var prior = target.Snapshot.Resources;
                combat.AdvanceStep();
                maxSpeed = Math.Max(maxSpeed, source.Snapshot.Kinematics.LinearVelocity.magnitude);
                hits += Math.Max(0, prior.Shield - target.Snapshot.Resources.Shield);
                hullHits += Math.Max(0, prior.Hull - target.Snapshot.Resources.Hull);
                Require(ReferenceEquals(cache.Read(id), current), "temporary invalidation");
            }
            Require(snapshot.Value == stock.Total && cache.Calculations == builds &&
                ReferenceEquals(reference, cache.Reference(hull)), "snapshot or cache");
            if (variant == "reserve") Require(active > 0 && current.Special > 0 && volleys > 0, "condition");
            if (variant == "support") Require(current.PD > 0 && current.Repair > 0 && interceptions > 0 && repaired > 0,  $"support {current.PD} {current.Repair} {interceptions} {repaired}");
            if (variant == "boost") Require(current.Total > stock.Total, "boost");
            if (variant == "limited") Require(current.Sustained < stock.Sustained, "energy");
            if (variant == "empty") Require(current.Fire == 0, "unarmed");
            if (variant == "stock") Require(volleys > 0 && current.Total > empty.Total, "refit");
            var after = target.Snapshot.Resources;
            var own = source.Snapshot;
            return FormattableString.Invariant($"D1-TRIAL seed={seed} variant={variant} class={index} ref={reference.Total:F4} fixed={snapshot.Value:F4} empty={empty.Total:F4} volleys={volleys} hitsF={hits} hitsHP={hullHits} vmax={maxSpeed} netF={before.Shield-after.Shield} netHP={before.Hull-after.Hull} HP={own.Resources.Hull} F={own.Resources.Shield} MJ={own.P3WeaponEnergyMJ:F2} speed={own.Stats.Motion.Flight.ForwardSpeed} interceptions={interceptions} repaired={repaired:F2} activeTicks={active} builds={builds} {Describe(current)}");
        }
    }
}
