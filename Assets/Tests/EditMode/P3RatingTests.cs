using System;
using System.Linq;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using NUnit.Framework;

namespace FleetSurvival.EditMode.Tests
{
    public sealed class P3RatingTests
    {
        private readonly P3Rating service = new(RatingProfile.Default);
        private static RatingInput Stock(int i = 0) => P3Rating.Reference(SurvivalCatalog.Stock.FleetHulls.Ships[i]);

        [Test]
        public void D1_FuseContactsMatchScanExcludingEachObserverEvenOnTies()
        {
            // Cover empty, single, tied and distinct times in all orders.
            for (int mask = 0; mask < 256; mask++)
            {
                var contacts = P3ManeuverThreats.FuseContacts.Empty;
                var times = new float[4];
                for (int i = 0; i < times.Length; i++)
                {
                    int sample = (mask >> (i * 2)) & 3;
                    times[i] = sample == 3 ? float.PositiveInfinity : sample * .25f;
                    if (float.IsFinite(times[i]))
                        contacts.Include(new InstanceId(i + 1), times[i]);
                }
                for (int observer = 0; observer <= times.Length; observer++)
                {
                    float expected = times.Where((_, i) => i != observer).Min();
                    Assert.AreEqual(expected, contacts.Except(new InstanceId(observer + 1)));
                }
            }
        }

        [Test] public void T01_T03_ReferencesAndEmptySlots()
        {
            for (int i = 0; i < 7; i++)
            {
                var input = Stock(i);
                var r = service.Calculate(input);
                Assert.That(r.Total, Is.EqualTo(r.Fire + r.Defense + r.Motion + r.PD + r.Repair + r.Special).Within(1e-9));
                Assert.That(double.IsFinite(r.Total) && r.Total > 0);
                Assert.That(service.Calculate(input with { Guns = Array.Empty<RatingGun>() }).Fire, Is.Zero);
            }
        }

        [Test] public void T02_T10_T12_OrderLabelsAndBoosts()
        {
            var input = Stock(6);
            var r = service.Calculate(input);
            Assert.AreEqual(r.Total, service.Calculate(input with { Preset = "boss-level-9", Guns = input.Guns.Reverse().ToArray() }).Total);
            var boosted = input with { Ship = new ShipStats(input.Ship.Motion, new P3ResourceProfile(900000,6000000,60000,8,1500000,30000)) };
            Assert.Greater(service.Calculate(boosted).Total, r.Total);
            Assert.AreEqual(service.Calculate(boosted).Total, service.Calculate(boosted with { Preset = "normal" }).Total);
        }

        [Test] public void T04_AllFireModesAndSharedGenerator()
        {
            var input = Stock();
            foreach (var model in SurvivalCatalog.Stock.P3Weapons.B8Models)
            {
                var gun = new RatingGun(input.Guns[0].Mount, model, model.BaseStats, 1);
                var full = service.Calculate(input with { Guns = new[] { gun } });
                Assert.Greater(full.Peak, 0, model.Name);
                var limited = service.Calculate(input with { Guns = new[] { gun, gun },
                    Ship = new ShipStats(input.Ship.Motion, new P3ResourceProfile(1500,3000,150,2,3000,0)) });
                Assert.LessOrEqual(limited.Sustained, 2 * full.Sustained);
                Assert.Less(limited.Sustained, limited.Peak);
            }
        }

        [Test] public void T05_ReachSpreadSectorAndGuidance()
        {
            var input = Stock();
            var g = input.Guns[0];
            double Score(float range, float spread, float angle)
            {
                var m = g.Mount;
                var mount = new HullInstallation(m.Id, m.Kind, m.Calibre, m.Position, m.Orientation, 1, 180, angle, 0, 0, 0);
                return service.Calculate(input with { Guns = new[] { g with { Mount = mount,
                    Stats = new P3WeaponStats(10,60,range,900,300,300,spread) } } }).Fire;
            }
            Assert.Greater(Score(4000,0,45), Score(3000,0,45));
            Assert.Greater(Score(4000,0,45), Score(4000,1,45));
            Assert.Greater(Score(4000,0,45), Score(4000,0,20));
            var guided = Enumerable.Range(0,7).Select(i => Stock(i)).First(x => x.Guns.Any(a => a.Stats.Guided.HasValue));
            Assert.Greater(service.Calculate(guided with { Guns = guided.Guns.Where(a => a.Stats.Guided.HasValue).ToArray() }).Fire, 0);
        }

        [Test] public void T06_T07_DefenseAndMotion()
        {
            var input = Stock();
            double Life(float hp, float shield, float recovery, float delay) => service.Calculate(input with {
                Ship = new ShipStats(input.Ship.Motion, new P3ResourceProfile(hp,shield,recovery,delay,0,0)) }).Defense;
            var baseline = Life(100,100,10,2);
            Assert.Greater(Life(101,100,10,2), baseline);
            Assert.Greater(Life(100,101,10,2), baseline);
            Assert.Greater(Life(100,100,11,2), baseline);
            Assert.Less(Life(100,100,10,3), baseline);
            Assert.Greater(service.Calculate(input).Motion, service.Calculate(Stock(6)).Motion);
        }

        [Test] public void T08_SupportWithoutGuns()
        {
            var input = Stock(3) with { Guns = Array.Empty<RatingGun>(), Modules = SurvivalCatalog.Stock.DiagnosticModules.Models };
            var result = service.Calculate(input);
            Assert.Greater(result.PD, 0);
            Assert.Greater(result.Repair, 0);
            Assert.Zero(result.Fire);
        }

        [Test] public void T13_T14_T15_ManifestUsesOnlyCommittedUnits()
        {
            var ship = new FrozenRating("v","id",2.5);
            Assert.AreEqual(3m, ship.Units);
            var entries = Enumerable.Repeat(ship,100000);
            Assert.AreEqual((300000m,60000m), FrozenRating.Settle(400000m,entries));
            Assert.Throws<InvalidOperationException>(() => FrozenRating.Settle(299999m,entries));
            Assert.Throws<OverflowException>(() => new FrozenRating("v","id",double.MaxValue));
            Assert.Throws<ArithmeticException>(() => new FrozenRating("v","id",.49));
            foreach (double x in new[] { 0, -1, double.NaN, double.PositiveInfinity })
            {
                Assert.Throws<ArgumentException>(() => new FrozenRating("v","id",x));
                Assert.Throws<ArgumentException>(() => new P3Rating(RatingProfile.Default with { Fire = x }));
            }
        }
    }
}
