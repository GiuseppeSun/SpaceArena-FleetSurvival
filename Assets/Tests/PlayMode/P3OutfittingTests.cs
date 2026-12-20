using System.Linq;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using NUnit.Framework;
using UnityEngine;

namespace FleetSurvival.PlayMode.Tests
{
    public sealed class P3OutfittingTests
    {
        [Test]
        public void RefitChangesOnlySelectedWaspAndPreservesSpentResources()
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat);
            var hull = SurvivalCatalog.Stock.FleetHulls.Ships[0];
            var first = hull.Spawn(combat, new ShipKinematics(Vector3.zero, Quaternion.identity, Vector3.zero, Vector3.zero));
            var id = first.Snapshot.Id;
            weapons.Attach(first, hull.Class, hull.Installations);
            var adapter = new P3Outfitting(combat, weapons, id);
            var yard = adapter.Workshop;
            var plan = yard.Plans.Single();
            Assert.True(yard.Refit(id.Value, plan, adapter.Apply));
            Assert.True(yard.BuyRight(0));
            plan = yard.Schedule(plan, 2);
            var second = hull.Spawn(combat, new ShipKinematics(Vector3.right * 500, Quaternion.identity, Vector3.zero, Vector3.zero));
            weapons.Attach(second, hull.Class, hull.Installations);
            var other = second.Snapshot.Id;
            yard.Advance(10, 2, _ => 1, p => adapter.EquipNew(other.Value, p) ? other.Value : 0);
            Assert.AreEqual(plan.Id, yard.Assigned(other.Value));
            var original = weapons.Ratings.Read(other);
            Assert.True(combat.TrySetDiagnosticP3Energy(id, 1));
            var before = first.Snapshot;
            const string model = "module.b9.test.shield";
            Assert.True(yard.Research(model));
            Assert.NotNull(yard.Make(model));
            var draft = adapter.Suggest(plan, FitGoal.Defense);
            var saved = yard.Confirm(plan, draft, p => adapter.Preview(p) != null);
            Assert.NotNull(saved);
            Assert.AreEqual(before.Stats.MaxShield, first.Snapshot.Stats.MaxShield);
            Assert.True(yard.Refit(id.Value, saved, adapter.Apply));
            Assert.Greater(first.Snapshot.Stats.MaxShield, before.Stats.MaxShield);
            Assert.AreEqual(before.Resources.Shield, first.Snapshot.Resources.Shield);
            Assert.AreEqual(before.P3WeaponEnergyMJ, first.Snapshot.P3WeaponEnergyMJ);
            Assert.AreEqual(before.Kinematics.Position, first.Snapshot.Kinematics.Position);
            Assert.AreEqual(original.Total, weapons.Ratings.Read(other).Total);
            Assert.AreEqual(adapter.Preview(saved).Total, weapons.Ratings.Read(id).Total, .001);
        }
    }
}
