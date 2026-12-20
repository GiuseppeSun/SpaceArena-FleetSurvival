using System;
using System.IO;
using System.Linq;
using FleetSurvival.Combat;
using NUnit.Framework;

namespace FleetSurvival.PlayMode.Tests
{
    public sealed class P3WaveRunTests
    {
        private static P3EnemyDesign Design(bool boss) =>
            new(boss ? "boss" : "enemy", 0, 1, new FrozenRating("D1", "fixture", boss ? 80 : 50), boss);

        private static P3WavePlan Plan(int number, int count, bool final = false) =>
            new(number, final ? P3WaveProfile.SoloBoss : P3WaveProfile.Patrol,
                count * 50 + 10, 10, final,
                Enumerable.Range(1, count).Select(i => new P3WaveEntry(i, Design(false), 0)).ToArray());

        [Test]
        public void GeneratorIsStableAndBalancesWholeUnits()
        {
            var rules = new P3WaveRules(4, 2, 20, 200, 30, 40, .1m, 1.5m, 1.2m);
            var catalog = new[] { Design(true), Design(false) };
            for (int seed = 0; seed < 100; seed++)
            {
                var a = P3WavePlanner.Generate(seed, 1, 1, false, rules, catalog);
                var b = P3WavePlanner.Generate(seed, 1, 1, false, rules, catalog.Reverse());
                CollectionAssert.AreEqual(a.Entries, b.Entries);
                Assert.That(a.Budget, Is.InRange(180m, 220m));
                Assert.AreEqual(a.Budget, a.Unspent + a.Entries.Sum(e => e.Design.Rating.Units));
                var final = P3WavePlanner.Generate(seed, 4, 1, false, rules, catalog);
                Assert.True(final.Final);
                Assert.True(final.Entries.Any(e => e.Design.Boss));
                Assert.AreEqual(final.Budget, final.Unspent + final.Entries.Sum(e => e.Design.Rating.Units));
                if (final.Profile == P3WaveProfile.EscortBoss)
                    Assert.True(final.Entries.Any(e => !e.Design.Boss));
            }
        }

        [Test]
        public void PendingPreventsCompletionAndBlocksSecondCall()
        {
            var yard = new P3Workshop("gun", 1);
            var run = new P3WaveRun(yard);
            Assert.True(run.Call(Plan(1, 2)));
            Assert.False(run.Call(Plan(2, 1)));
            Assert.AreEqual(0, run.Release(1, 0, true, _ => true));
            Assert.AreEqual(1, run.Release(1, 0, false, _ => true));
            Assert.False(run.Kill(2));
            Assert.True(run.Kill(1));
            Assert.False(run.Kill(1));
            Assert.False(run.CloseStep());
            Assert.AreEqual(1, run.Pending);
            Assert.AreEqual(1, run.Release(1, 0, false, _ => true));
            Assert.True(run.Kill(2));
            Assert.True(run.CloseStep());
            Assert.AreEqual(1120, yard.Balance);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void BaseLossPrecedesNewVictoryButPreservesRecordedVictory(bool sameStep)
        {
            var yard = new P3Workshop("gun", 1);
            var run = new P3WaveRun(yard);
            Assert.True(run.Call(Plan(1, 1, true)));
            run.Release(1, 0, false, _ => true);
            Assert.True(run.Kill(1));
            if (!sameStep)
            {
                Assert.True(run.CloseStep());
                Assert.True(run.ContinueEndless());
            }
            yard.HitBase(yard.MaxHull);
            Assert.False(run.CloseStep());
            Assert.True(run.Defeated);
            Assert.AreEqual(!sameStep, run.Won);
        }

        [Test]
        public void TrophyEventsAreIdempotentAndBossRewardIsRare()
        {
            var yard = new P3Workshop("gun", 1);
            Assert.True(yard.Register(new Recipe("shield", true, 10, 10)));
            var boss = P3WaveLoot.BossAward(41, Plan(1, 1, true), new[] { "shield" });
            Assert.GreaterOrEqual(boss.Rarity, 2);
            Assert.True(yard.ReceiveTrophy(10, boss.Model, boss.Rarity));
            Assert.False(yard.ReceiveTrophy(10, boss.Model, boss.Rarity));
            Assert.AreEqual(1, yard.Stock.Single().Level);
            Assert.False(yard.Known(boss.Model));
        }

        [Test]
        public void ProfileRetainsSinglePaymentAndTemplateAcrossReload()
        {
            var yard = new P3Workshop("gun", 1);
            var run = new P3WaveRun(yard);
            Assert.True(run.Call(Plan(1, 1, true)));
            run.Release(1, 0, false, _ => true);
            run.Kill(1);
            run.CloseStep();
            run.End();
            var profile = new P3Progress();
            var id = Guid.NewGuid().ToString("N");
            Assert.True(profile.Begin(1));
            Assert.False(profile.Reset());
            Assert.True(profile.Finish(id, 1, run));
            profile.Remember(P3Template.Capture("starter", yard.Plans.Single(), yard, "escort", true));
            string path = Path.Combine(Path.GetTempPath(), id + ".json");
            try
            {
                profile.Save(path);
                profile = P3Progress.Read(path);
                Assert.AreEqual(12, profile.Balance);
                Assert.AreEqual(2, profile.Unlocked);
                var draft = profile.Templates.Single().Resolve(yard, out var missing);
                Assert.IsEmpty(draft);
                Assert.AreEqual("gun", missing.Single().Model);
                Assert.True(profile.Begin(1));
                Assert.False(profile.Finish(id, 1, run));
                Assert.AreEqual(12, profile.Balance);
            }
            finally { File.Delete(path); }
        }
    }
}
