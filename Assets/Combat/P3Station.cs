using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using UnityEngine;

namespace FleetSurvival.Combat
{
    // Stationary combat participant. It has no fleet slot, pilot, production plan or movement AI.
    internal sealed class P3Station
    {
        internal static readonly Vector3 Size = new(224, 115, 224);
        internal readonly ShipMotor Motor;
        internal readonly P3Battery Battery;
        private readonly CombatRun combat;
        private readonly P3WeaponRun weapons;
        private readonly P3Workshop yard;
        internal InstanceId Id => Motor.Snapshot.Id;
        internal readonly long[] StockIds = new long[17];
        private P3ResourceProfile Profile() => new((float)yard.MaxHull, (float)(6000 * yard.Multiplier(1)),
            (float)(60 * yard.Multiplier(2)), 4, (float)(3000 * yard.Multiplier(4)), (float)(150 * yard.Multiplier(3)));

        internal P3Station(CombatRun combat, P3WeaponRun weapons, P3Workshop yard, InstanceId restored = default)
        {
            this.combat = combat;
            this.weapons = weapons;
            this.yard = yard;
            var catalog = new DefinitionCatalog();
            var geometry = SurvivalCatalog.Stock.FleetHulls.Base;
            var motion = SurvivalCatalog.Stock.FleetHulls.Ships[6].Configuration.Hull.Motion;
            catalog.Register(new HullDefinition(geometry.Id, "Дредноут", Profile(), motion));
            Motor = combat.AddShip(new ShipConfiguration(catalog, geometry.Id),
                new ShipKinematics(Vector3.zero, Quaternion.identity, Vector3.zero, Vector3.zero),
                ShipSide.Player, Size, restoredId: restored);
            combat.ProtectedBase = Id;
            var mounts = new List<HullInstallation>();
            for (int i = 0; i < 7; i++)
            {
                bool heavy = i < 3;
                var point = heavy ? new Vector3(0, 80, (i - 1) * 87) :
                    new Vector3(i % 2 == 0 ? 80 : -80, -80, i <= 4 ? -80 : 80);
                mounts.Add(new HullInstallation(new DefinitionId("station." + i), InstallationKind.Turret,
                    heavy ? InstallationCalibre.XL : InstallationCalibre.L, point, Quaternion.identity,
                    heavy ? 3 : 2, heavy ? 10 : 30, 0, 180, heavy ? -20 : -80, heavy ? 80 : 20));
            }
            Battery = weapons.Attach(Motor, null, mounts);
            if (!restored.IsValid && yard.Damage > 0) RepairToLedger();
            combat.Damaged += hit =>
            {
                if (hit.After.Id != Id) return;
                yard.HitBase(hit.Destroyed ? yard.MaxHull : yard.MaxHull - yard.Damage - (decimal)hit.After.Resources.ExactHull);
            };
            yard.StationChanged = Sync;
            yard.StationSlots = StockIds;
        }

        private void Sync()
        {
            if (!combat.TrySetP3Resources(Id, Profile())) throw new InvalidOperationException("Station refit failed");
            RepairToLedger();
        }

        private void RepairToLedger()
        {
            var current = combat.CaptureResources(Id);
            current.Hull = (float)(yard.MaxHull - yard.Damage);
            combat.RestoreResources(Id, current);
        }

        internal void Track(IEnumerable<InstanceId> enemies)
        {
            if (Battery.Destroyed || Array.TrueForAll(StockIds,x => x == 0)) return;
            foreach (var mount in Battery.Mounts)
            {
                if (mount.EquippedCount == 0) continue;
                float best = float.MaxValue;
                InstanceId target = default;
                foreach (var id in enemies)
                {
                    if (!combat.TryGetLivingP3Target(id, out var ship)) continue;
                    var delta = ship.Kinematics.Position - mount.Definition.Position;
                    if (delta.sqrMagnitude >= best || !P3MountAim.Contains(mount.Definition, delta.normalized)) continue;
                    if (P3OwnHullLine.BlockedLocal(mount.Definition.Position,delta,Size*.5f)) continue;
                    best = delta.sqrMagnitude;
                    target = id;
                }
                mount.LockedTarget = target;
                mount.TrackAiTarget = true;
                mount.RepeatAutomatic = target.IsValid;
            }
        }

        internal bool FitGun(int slot, long item)
        {
            if (yard.Ended || yard.Active || (uint)slot >= StockIds.Length || StockIds[slot] == item) return false;
            int first = 0;
            foreach (var mount in Battery.Mounts)
            {
                int count = mount.Definition.Barrels;
                if (slot >= first + count) { first += count; continue; }
                var replacement = new P3InstalledWeapon[count];
                var ids = combat.Movement.RunIds;
                for (int i = 0; i < count; i++)
                {
                    if (first + i != slot) { replacement[i] = mount.ActiveBarrel(i); continue; }
                    if (item == 0) continue;
                    var part = yard.FindPart(item);
                    if (part == null || part.Module || !yard.Free(item) || ids.LastReserved == long.MaxValue) return false;
                    var model = SurvivalCatalog.Stock.P3Weapons.Models.Single(x => x.Id.Value == part.Model);
                    if (!P3WeaponModel.Fits(model.Calibre, mount.Definition.Calibre) ||
                        mount.EquippedCount > (StockIds[slot] == 0 ? 0 : 1) && mount.EquippedWeapon.Model.Id != model.Id)
                        return false;
                    var instance = new InstanceId(ids.LastReserved + 1);
                    ids.Register(instance);
                    replacement[i] = new P3InstalledWeapon(instance, model, model.BaseStats);
                }
                mount.RefitSlots(weapons, combat.Movement.StepNumber, replacement);
                StockIds[slot] = item;
                return true;
            }
            return false;
        }

        [Serializable]
        internal sealed class Save
        {
            public long Id;
            public CombatRun.ResourceState Resources;
            public P3Mount.SavedMount[] Mounts;
            public long[] Stock;
        }

        internal Save Capture() => new()
        {
            Id = Id.Value, Resources = combat.CaptureResources(Id), Stock = StockIds,
            Mounts = Battery.Mounts.Select(m => m.CaptureForSave()).ToArray()
        };

        internal void Restore(Save state, long last, HashSet<long> used, Func<long,bool> living)
        {
            if (state.Mounts?.Length != Battery.Mounts.Count || state.Stock?.Length != StockIds.Length ||
                state.Resources == null || Math.Abs((double)(yard.MaxHull - yard.Damage) - state.Resources.Hull) > 1)
                throw new ArgumentException("Station snapshot");
            combat.RestoreResources(Id, state.Resources);
            int slot = 0;
            for (int i = 0; i < state.Mounts.Length; i++)
            {
                var mount = Battery.Mounts[i];
                mount.RestoreFromSave(state.Mounts[i], weapons.Equipment, last, used, living, combat.Movement.StepNumber);
                foreach (var model in state.Mounts[i].Models)
                {
                    long part = state.Stock[slot];
                    if (part == 0 ? !string.IsNullOrEmpty(model) :
                        !yard.Free(part) || yard.FindPart(part)?.Model != model)
                        throw new ArgumentException("Station inventory");
                    StockIds[slot++] = part;
                }
            }
        }
    }
}
