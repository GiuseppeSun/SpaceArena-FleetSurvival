using FleetSurvival.Combat;
using FleetSurvival.Core;
using NUnit.Framework;
using UnityEngine;

namespace FleetSurvival.PlayMode.Tests
{
    public sealed class P3RatingPlayTests
    {
        [TestCase(0,"stock"), TestCase(1,"stock"), TestCase(2,"stock"), TestCase(3,"stock")]
        [TestCase(4,"stock"), TestCase(5,"stock"), TestCase(6,"stock")]
        [TestCase(0,"beam.continuous"), TestCase(0,"beam.charged"), TestCase(0,"beam.pulse"), TestCase(0,"burst")]
        [TestCase(3,"support"), TestCase(3,"reserve"), TestCase(1,"limited"), TestCase(0,"boost")]
        [TestCase(0,"drive"), TestCase(0,"shield"), TestCase(0,"regenerator"), TestCase(0,"empty")]
        public void T09_T11_T13_T16_T17_Battle(int index, string variant)
        {
            foreach (int seed in new[] { 41, 97 })
                Debug.Log(P3RatingTrial.Battle(index, seed, variant));
        }

        [Test] public void T16_T18_AiReadsCanonicalRevision()
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat);
            var hull = SurvivalCatalog.Stock.FleetHulls.Ships[0];
            var ship = hull.Spawn(combat, new ShipKinematics(Vector3.zero, Quaternion.identity, Vector3.zero, Vector3.zero));
            var id = ship.Snapshot.Id;
            var cache = weapons.Ratings;
            var ai = weapons.EnableAi(cache);
            var battery = weapons.Attach(ship,hull.Class,hull.Installations);
            Assert.True(ai.Configure(battery, SurvivalCatalog.Stock.AiProfiles.DefaultFor(hull.Class)));
            Assert.True(cache.TryGet(id,out var first));
            for (int i = 0; i < 10; i++) combat.AdvanceStep();
            Assert.AreEqual(first,cache.Read(id).Total);
            Assert.AreEqual(1,cache.Calculations);
            cache.ChangeProfile(RatingProfile.Default with { Version = "test", Motion = 30 });
            Assert.Greater(cache.Read(id).Total, first);
            Assert.AreEqual(2,cache.Calculations);
        }
    }
}
