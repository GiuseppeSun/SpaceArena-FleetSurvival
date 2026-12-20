using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Combat;
using NUnit.Framework;

namespace FleetSurvival.PlayMode.Tests
{
    public sealed class P3WorkshopTests
    {
        private static P3Workshop New()
        {
            var w = new P3Workshop("gun", 1);
            w.Register(new Recipe("gun", false, 50, 25));
            w.Register(new Recipe("shield", true, 50, 10));
            return w;
        }

        private static void Award(P3Workshop w, int value)
        {
            Assert.True(w.Call(1, new Dictionary<long, FrozenRating> { [1] = new FrozenRating("D1", "test", value) }, value));
            Assert.True(w.Kill(1));
            Assert.True(w.Complete());
        }

        [Test] public void RightsAndSharedPresets()
        {
            var w = New();
            var first = w.Plans.Single();
            Assert.AreEqual(7, w.Lines.Count);
            var copy = w.Copy(first, out var missing);
            Assert.AreEqual(1, missing.Count);
            Assert.IsNull(w.Schedule(copy, 1));
            Assert.True(w.BuyRight(0));
            Assert.AreEqual(500, w.Balance);
            var next = w.Schedule(copy, 1);
            Assert.IsNull(w.Schedule(copy, 0));
            Assert.False(w.Delete(next));
            Assert.False(w.Delete(w.Schedule(first, 0)));
            Assert.True(w.Delete(w.Schedule(next, 0)));
            Assert.False(w.BuyRight(1));
            Assert.AreEqual(500, w.Balance);
        }

        [Test] public void DuplicateStaleAndForeignDraftItemsFail()
        {
            var w = New();
            var first = w.Plans.Single();
            var gun = w.Make("gun");
            var fit = new Fit(gun.Id, 0);
            Assert.IsNull(w.Confirm(first, new[] { fit, fit }, _ => true));
            var copy = w.Copy(first, out var missing);
            Assert.IsEmpty(missing);
            Assert.IsNull(w.Confirm(first, new[] { fit }, _ => true));
            Assert.True(w.Delete(copy));
            Assert.True(w.Recycle(gun.Id));
            Assert.IsNull(w.Confirm(first, new[] { fit }, _ => true));
            Assert.False(w.Refit(1, first, (_, _) => false));
            Assert.AreEqual(first.Id, w.Assigned(1));
        }

        [Test] public void ReservedOrderSurvivesReductionAndWaitsForCapacity()
        {
            var w = New();
            var plan = w.Plans.Single();
            Assert.True(w.Lost(1));
            w.Advance(4, 0, _ => 1, _ => 2);
            plan = w.Schedule(plan, 0);
            Assert.False(w.Delete(plan));
            w.PauseLine(0, true);
            w.Advance(10, 0, _ => 1, _ => 2);
            Assert.AreEqual(4, w.Lines[0].Work);
            w.PauseLine(0, false);
            w.Advance(1, 0, _ => .5, _ => 2);
            Assert.True(w.Lines[0].Ready);
            Assert.False(w.Delete(plan));
            int launches = 0;
            for (int i = 0; i < 3; i++)
                w.Advance(1, 1, _ => .5, _ => ++launches + 1);
            Assert.AreEqual(1, launches);
            Assert.AreEqual(plan.Id, w.Assigned(2));
        }

        [Test] public void ParallelPriorityAndAcceleration()
        {
            var w = New();
            Award(w, 50000);
            Assert.True(w.BuyLine(0));
            Assert.True(w.BuyRight(0));
            Assert.True(w.BuyRight(0));
            var a = w.Schedule(w.Plans.Single(), 2);
            var b = w.Schedule(w.Create(0), 1, 1);
            w.Advance(2, 0, _ => 1, _ => 0);
            Assert.AreEqual(b.Id, w.Lines[0].Order);
            Assert.AreEqual(a.Id, w.Lines.Last().Order);
            Assert.True(w.Accelerate());
            w.Advance(2, 0, _ => 1, _ => 0);
            Assert.AreEqual(5, w.Lines[0].Work);
        }

        [Test] public void WaveAndRepairArePhaseBound()
        {
            var w = New();
            w.HitBase(200000);
            var wave = new Dictionary<long, FrozenRating> { [10] = new FrozenRating("D1", "fixture", 100000) };
            Assert.True(w.Call(1, wave, 100000));
            Assert.False(w.Repair(200000));
            Assert.False(w.Refit(1, w.Plans.Single(), (_, _) => true));
            Assert.False(w.Complete());
            Assert.True(w.Kill(10));
            Assert.False(w.Kill(10));
            Assert.True(w.Complete());
            Assert.False(w.Complete());
            Assert.False(w.Call(1, wave, 100000));
            Assert.True(w.Repair(100000));
            Assert.True(w.Repair(200000));
            Assert.AreEqual(120900, w.Balance);
            Assert.True(w.Improve(0));
            Assert.AreEqual(1000000, w.MaxHull - w.Damage);
        }

        [Test] public void ResearchAndBlueprintRewards()
        {
            var w = New();
            w.Register(new Recipe("beam", false, 5, 10, "gun"));
            w.Register(new Recipe("pulse", false, 5, 10, "beam"));
            Assert.False(w.Research("pulse"));
            Assert.True(w.Research("beam"));
            Assert.True(w.Research("pulse"));
            Assert.False(w.Research("pulse"));
            Assert.True(w.Reward(1, "shield", false));
            Assert.IsNull(w.Make("shield"));
            Assert.True(w.Reward(2, "shield", true));
            Assert.False(w.Reward(2, "shield", true));
            Assert.True(w.Reward(3, "shield", true));
            Assert.AreEqual(2, w.Stock.Count());
        }

        [Test] public void LegendaryCarriesCostsExactlyOnce()
        {
            var w = New();
            Award(w, 10000);
            Assert.True(w.Research("shield"));
            var start = w.Balance;
            var parts = Enumerable.Range(0, 81).Select(_ => w.Make("shield")).ToList();
            Assert.True(w.Upgrade(parts[0].Id));
            Assert.True(w.Upgrade(parts[1].Id));
            Assert.True(w.Upgrade(parts[1].Id));
            Assert.IsNull(w.Merge(parts[0].Id, parts[0].Id, parts[1].Id));
            Assert.AreEqual(81, w.Stock.Count());
            while (parts.Count > 1)
            {
                var next = new List<StockPart>();
                for (int i = 0; i < parts.Count; i += 3)
                    next.Add(w.Merge(parts[i].Id, parts[i+1].Id, parts[i+2].Id));
                parts = next;
            }
            var item = parts.Single();
            Assert.AreEqual(4, item.Rarity);
            Assert.AreEqual(2, item.Level);
            Assert.AreEqual(400, item.Invested);
            Assert.True(w.Recycle(item.Id));
            Assert.False(w.Recycle(item.Id));
            Assert.AreEqual(start - 605, w.Balance);
            Assert.AreEqual(1000 + w.Earned - w.Spent, w.Balance);
        }
    }
}
