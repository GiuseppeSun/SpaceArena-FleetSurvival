using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal enum FitGoal { Fire, Defense, Motion, Balance }

    internal sealed class P3Outfitting
    {
        private readonly CombatRun combat;
        private readonly P3WeaponRun weapons;
        private readonly P3Rating rating = new(RatingProfile.Default);
        private readonly Dictionary<string, P3WeaponModel> guns;
        private readonly Dictionary<string, P3EquipmentModel> modules;
        private readonly Dictionary<long, Plan> installed = new();
        internal readonly P3Workshop Workshop;
        internal IEnumerable<string> Modules => modules.Where(p => p.Value.Functional == null).Select(p => p.Key);
        internal IEnumerable<string> Catalog => guns.Keys.Concat(modules.Keys);

        internal P3Outfitting(CombatRun combat, P3WeaponRun weapons, InstanceId wasp, P3Workshop restored = null, bool survival = false)
        {
            this.combat = combat;
            this.weapons = weapons;
            var stock = SurvivalCatalog.Stock;
            guns = stock.P3Weapons.Models.ToDictionary(g => g.Id.Value);
            modules = stock.EquipmentModules.Models.ToDictionary(m => m.Id.Value);
            string starter = survival ? "weapon.b8.test.beam.pulse" : P3Rating.Reference(stock.FleetHulls.Ships[0]).Guns[0].Model.Id.Value;
            Workshop = restored ?? new P3Workshop(starter, wasp.Value);
            if (restored != null)
            {
                foreach (string key in modules.Keys)
                    if (restored.RecipeFor(key) == null)
                        restored.Register(new Recipe(key, true, 100, 100));
                foreach (var item in restored.Inventory)
                    if (!(item.Module ? modules.ContainsKey(item.Model) : guns.ContainsKey(item.Model)))
                        throw new System.Runtime.Serialization.SerializationException("Неизвестный предмет");
                foreach (var plan in restored.Plans)
                    if (Preview(plan) == null)
                        throw new System.Runtime.Serialization.SerializationException("Недопустимая компоновка");
                return;
            }
            Workshop.Register(new Recipe(starter, false, 100, 100));
            foreach (var gun in guns.Keys.Where(k => k != starter))
                Workshop.Register(new Recipe(gun, false, 100, 100, starter));
            foreach (var module in modules.Keys)
                Workshop.Register(new Recipe(module, true, 100, 100));
        }

        internal void RegisterReviewModule(P3EquipmentModel model)
        {
            if (modules.ContainsKey(model.Id.Value) && model.Functional != null) return;
            if (model.Functional == null || !Workshop.Register(new Recipe(model.Id.Value, true, 100, 100)))
                throw new ArgumentException(nameof(model));
            modules.Add(model.Id.Value, model);
        }

        internal void ForgetLoss(long id) => installed.Remove(id);

        internal void RememberRestoredLoadout(long ship, Plan plan) => installed.Add(ship, plan);

        internal Fit[] CaptureInstalledFits(long ship) =>
            installed.TryGetValue(ship, out var plan) ? plan.Parts.ToArray() : Array.Empty<Fit>();

        private static FleetHull Hull(Plan p) => SurvivalCatalog.Stock.FleetHulls.Ships[p.Hull];

        private P3EquipmentPlacement Placement(Fit fit)
        {
            var part = Workshop.Part(fit.Item);
            var model = modules[part.Model].Scaled(1 + .2 * part.Rarity + .05 * part.Level);
            return new P3EquipmentPlacement(new InstanceId(part.Id), model, new Vector2Int(fit.X, fit.Y), fit.Rotation);
        }

        internal IReadOnlyList<Vector2Int> Cells(Fit fit)
        {
            var part = Workshop.FindPart(fit.Item);
            return part?.Module == true ? modules[part.Model].Mask(fit.Rotation) : null;
        }

        internal InstallationCalibre Calibre(StockPart part) => guns[part.Model].Calibre;
        internal long RevisionOf(long ship) => installed.TryGetValue(ship, out var p) ? p.Revision : 0;
        internal RatingResult Preview(Plan plan) => Preview(plan, out _, out _);
        internal RatingResult Preview(Plan plan, out P3EquipmentGrid layout, out ShipStats statsPreview)
        {
            layout = null;
            statsPreview = default;
            var hull = Hull(plan);
            var placements = new List<P3EquipmentPlacement>();
            var slots = new HashSet<(int, int)>();
            foreach (var fit in plan.Parts)
            {
                var item = Workshop.Part(fit.Item);
                if (item.Module)
                {
                    if (fit.Mount != -1 || !modules.ContainsKey(item.Model)) return null;
                    placements.Add(Placement(fit));
                }
                else if ((uint)fit.Mount >= hull.Installations.Count ||
                    (uint)fit.Barrel >= hull.Installations[fit.Mount].Barrels ||
                    !slots.Add((fit.Mount, fit.Barrel)) || !guns.ContainsKey(item.Model)) return null;
            }
            if (!P3EquipmentGrid.TryBuild(hull.Grid, (P3ModuleCarrier)plan.Hull, placements,
                    out var grid, out _)) return null;
            try
            {
                var loadout = new List<RatingGun>();
                foreach (var group in plan.Parts.Where(f => f.Mount >= 0).GroupBy(f => f.Mount))
                {
                    var mount = hull.Installations[group.Key];
                    var gun = guns[Workshop.Part(group.First().Item).Model];
                    if (!P3WeaponModel.Fits(gun.Calibre, mount.Calibre) ||
                        group.Any(f => Workshop.Part(f.Item).Model != gun.Id.Value)) return null;
                    var stats = P3EquipmentStats.Weapon(gun, mount.Kind, gun.BaseStats, grid.Permanent);
                    loadout.Add(new RatingGun(mount, gun, stats, group.Count()) { Baseline = gun.BaseStats });
                }
                var ship = P3EquipmentStats.Ship(ShipStats.Calculate(hull.Configuration), grid.Permanent);
                layout = grid;
                statsPreview = ship;
                return rating.Calculate(new RatingInput(plan.Id.ToString(), ship, loadout,
                    placements.Select(p => p.Model.Functional).Where(m => m != null).ToArray()));
            }
            catch (Exception ex) when (ex is ArithmeticException or ArgumentException) { return null; }
        }

        internal IEnumerable<Fit> Positions(Plan plan, StockPart part)
        {
            var hull = Hull(plan);
            if (!part.Module)
            {
                for (int i = 0; i < hull.Installations.Count; i++)
                    if (P3WeaponModel.Fits(guns[part.Model].Calibre, hull.Installations[i].Calibre))
                        for (int j = 0; j < hull.Installations[i].Barrels; j++)
                            yield return new Fit(part.Id, i, j);
                yield break;
            }
            var model = modules[part.Model];
            if (!model.Allows((P3ModuleCarrier)plan.Hull)) yield break;
            var shapes = new HashSet<string>();
            for (int r = 0; r < 4; r++)
            {
                var mask = model.Mask(r);
                if (mask == null || !shapes.Add(string.Join("|", mask))) continue;
                for (int y = 0; y < hull.Grid.y; y++)
                    for (int x = 0; x < hull.Grid.x; x++)
                        yield return new Fit(part.Id, X: x, Y: y, Rotation: r);
            }
        }

        internal static double Score(RatingResult br, FitGoal goal) => br == null ? double.NegativeInfinity :
            goal switch { FitGoal.Fire => br.Fire, FitGoal.Defense => br.Defense,
                FitGoal.Motion => br.Motion, _ => br.Total };

        internal List<Fit> Suggest(Plan plan, FitGoal goal) => Workshop.Suggest(plan,
            part => Positions(plan, part), draft => Score(Preview(plan with { Parts = draft }), goal));

        internal bool Apply(long ship, Plan plan) => !Workshop.Active && Workshop.Assigned(ship) != 0 &&
            Install(ship, plan);

        internal bool EquipNew(long ship, Plan plan)
        {
            if (Workshop.Assigned(ship) != 0 || installed.ContainsKey(ship) || !Install(ship, plan)) return false;
            var id = new InstanceId(ship);
            if (!combat.TryGetLivingP3Target(id, out var fitted)) return false;
            // Only commissioning starts full. Refit and save restore retain their own damage clocks.
            combat.RestoreResources(id, new CombatRun.ResourceState
            {
                Hull = fitted.Stats.MaxHull, Shield = fitted.Stats.MaxShield,
                Energy = fitted.Stats.EnergyCapacityJoules, EnergyAfterSpend = fitted.Stats.EnergyCapacityJoules,
                ShieldAtAnchor = fitted.Stats.MaxShield, LastDamage = -1, ShieldAnchor = -1,
                LastSpend = combat.Movement.StepNumber
            });
            return true;
        }

        private bool Install(long ship, Plan plan)
        {
            var id = new InstanceId(ship);
            if (!Workshop.Current(plan) || Workshop.Ended ||
                !combat.TryGetModuleCarrier(id, out var snapshot, out var category) ||
                snapshot.Side != ShipSide.Player || (int)category != plan.Hull || Preview(plan) == null) return false;
            var mounts = weapons.MountsOn(id).ToArray();
            if (mounts.Length != Hull(plan).Installations.Count) return false;
            installed.TryGetValue(ship, out var old);
            var changed = new List<int>();
            for (int i = 0; i < mounts.Length; i++)
                if (old == null || !old.Parts.Where(f => f.Mount == i).SequenceEqual(plan.Parts.Where(f => f.Mount == i)))
                    changed.Add(i);
            var ids = combat.Movement.RunIds;
            if (ids.LastReserved > long.MaxValue - plan.Parts.Count) return false;
            var previous = weapons.Equipment.Read(id).Grid.Placements;
            var modulesToFit = plan.Parts.Where(f => f.Mount == -1).Select(fit =>
            {
                var placement = Placement(fit);
                var former = old?.Parts.FirstOrDefault(f => f.Item == fit.Item && f.Mount == -1);
                var retained = former == null ? null : previous.FirstOrDefault(p =>
                    p.Anchor == new Vector2Int(former.X, former.Y) && p.Model.Id == placement.Model.Id);
                return new P3EquipmentPlacement(retained?.Id ?? default, placement.Model, placement.Anchor, placement.Rotation);
            }).ToArray();
            if (!weapons.Equipment.TryApplyDiagnostic(id, modulesToFit, out _)) return false;
            foreach (int i in changed)
            {
                var mount = mounts[i];
                var slots = new P3InstalledWeapon[mount.Definition.Barrels];
                foreach (var fit in plan.Parts.Where(f => f.Mount == i))
                {
                    var gun = guns[Workshop.Part(fit.Item).Model];
                    var instance = new InstanceId(ids.LastReserved + 1);
                    ids.Register(instance);
                    slots[fit.Barrel] = weapons.Equipment.ForLoadout(mount,
                        new P3InstalledWeapon(instance, gun, gun.BaseStats));
                }
                mount.RefitSlots(weapons, combat.Movement.StepNumber, slots);
            }
            installed[ship] = plan;
            return true;
        }
    }
}
