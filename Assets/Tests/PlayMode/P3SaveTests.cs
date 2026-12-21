using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using FleetSurvival.Combat;
using NUnit.Framework;

namespace FleetSurvival.PlayMode.Tests
{
    public sealed class P3SaveTests
    {
        [Test]
        public void StaleSlotCannotReplaceCommittedRun() => InFolder(path =>
        {
            var p = new P3Progress();
            p.Begin(1);
            var id = Guid.NewGuid().ToString("N");
            var yard = new P3Workshop("gun", 1);
            var run = new P3WaveRun(yard);
            void Store(P3WaveRun r) => r.SaveRun(path, p, id, 41, 1, 4).GetAwaiter().GetResult();
            Store(run);
            var stale = P3WaveRun.ReadRun(path, p, 4);
            Assert.True(yard.BuyRight(0));
            Store(run);
            File.Copy(path, path + ".commit");
            Assert.Throws<IOException>(() => Store(stale.Run));
            foreach (var suffix in new[] { "", ".bak", ".commit" })
                Assert.AreEqual(2, P3WaveRun.ReadRun(path + suffix, p, 4).Yard.Rights(0));
        });

        [Test]
        public void RejectForeignStock()
        {
            var yard = new P3Workshop("gun", 1);
            yard.Register(new Recipe("drive", true, 1, 1));
            yard.Reward(1, "drive", false);
            var data = yard.CaptureYard();
            int index = Array.FindIndex(data.Items, i => i.Module);
            data.Items[index] = data.Items[index] with { Model = "invalid" };
            Assert.Throws<SerializationException>(() => new P3Workshop(data, 0));
        }

        [Test]
        public void BlockedLeaderDoesNotHideFreeEntry() => InFolder(path =>
        {
            var p = new P3Progress();
            p.Begin(1);
            var run = new P3WaveRun(new P3Workshop("gun", 1));
            var design = new P3EnemyDesign("a", 0, 1, new FrozenRating("D1", "fixture", 100));
            Assert.True(run.Call(new P3WavePlan(1, P3WaveProfile.Patrol, 200, 0, false,
                new[] { new P3WaveEntry(1, design, 0), new P3WaveEntry(2, design, 1) })));
            Assert.AreEqual(1, run.Release(1, 0, false, e => e.Id == 2));
            run.SaveRun(path, p, Guid.NewGuid().ToString("N"), 41, 1, 4).GetAwaiter().GetResult();
            run = P3WaveRun.ReadRun(path, p, 4).Run;
            Assert.True(run.Kill(2));
            Assert.AreEqual(1, run.Release(1, 0, false, e => e.Id == 1));
            Assert.True(run.Kill(1));
            Assert.True(run.CloseStep());
            Assert.AreEqual(200, run.DestroyedBr);
        });

        private static void InFolder(Action<string> test)
        {
            string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try { test(Path.Combine(root, "profile")); }
            finally { Directory.Delete(root, true); }
        }

        private static P3WaveRun Battle(P3Workshop yard)
        {
            var run = new P3WaveRun(yard);
            var design = new P3EnemyDesign("boss", 1, 1, new FrozenRating("D1", "fixture", 100), true);
            Assert.True(run.Call(new P3WavePlan(1, P3WaveProfile.BossGroup, 300, 0, true,
                Enumerable.Range(1, 3).Select(i => new P3WaveEntry(i, design, i)).ToArray())));
            run.Release(2, 0, false, _ => true);
            Assert.True(run.Kill(1));
            return run;
        }

        private static void Win(P3WaveRun run)
        {
            Assert.False(run.Kill(1));
            Assert.True(run.Kill(2));
            Assert.AreEqual(1, run.Release(1, 0, false, e => e.Id == 3));
            Assert.True(run.Kill(3));
            Assert.True(run.CloseStep());
        }

        [Test]
        public void ContinueBattleAndBlockedLaunch() => InFolder(path =>
        {
            var p = new P3Progress();
            p.Begin(1);
            var w = new P3Workshop("gun", 7);
            w.Register(new Recipe("shield", true, 10, 20));
            w.Reward(17, "shield", true);
            var item = w.Make("shield");
            w.BuyRight(0);
            w.Schedule(w.Plans.Single(), 2);
            w.Advance(20, 1, _ => 1, _ => 8);
            w.PauseLine(0, true);
            w.HitBase(19);
            var run = Battle(w);
            var task = run.SaveRun(path, p, Guid.NewGuid().ToString("N"), 41, 1, 4);
            Win(run);
            task.GetAwaiter().GetResult();
            Assert.Throws<NotSupportedException>(() => P3WaveRun.ReadRun(path, p, 5));
            var copy = P3WaveRun.ReadRun(path, p, 4);
            Assert.AreEqual(41, copy.Seed);
            Assert.AreEqual(1, copy.Run.Active);
            Assert.AreEqual(1, copy.Run.Pending);
            Win(copy.Run);
            Assert.AreEqual(w.Balance, copy.Yard.Balance);
            Assert.AreEqual(19, copy.Yard.Damage);
            Assert.True(copy.Yard.Lines[0].Ready && copy.Yard.Lines[0].Paused);
            copy.Yard.PauseLine(0, false);
            copy.Yard.Advance(.02, 2, _ => 1, _ => 8);
            Assert.AreEqual(w.Assigned(7), copy.Yard.Assigned(8));
            Assert.AreEqual(item, copy.Yard.Stock.Single());
            Assert.False(copy.Yard.Reward(17, "shield", true));
            Assert.Greater(copy.Yard.Make("shield").Id, item.Id);
        });

        [Test]
        public void RejectBrokenReferences()
        {
            var data = new P3Workshop("gun", 7).CaptureYard();
            data.Plans[0].Parts[0] = new Fit(999);
            Assert.Throws<SerializationException>(() => new P3Workshop(data, 0));
        }

        [Test]
        public void ResumeRandomStream()
        {
            var stream = new P3WaveRandom(42, 3, 5, 11);
            stream.Index(7);
            var copy = P3WaveRandom.Restore(P3SaveFile.Decode<ulong>(P3SaveFile.Encode(stream.State)));
            for (int i = 0; i < 50; i++) Assert.AreEqual(stream.Index(101), copy.Index(101));
        }

        [Test]
        public void MigrateAndRejectFutureProfile() => InFolder(path =>
        {
            File.WriteAllText(path, @"{""version"":1,""unlocked"":2,""balance"":27,""economy"":1,""industry"":2,
                ""victories"":[1],""completedRuns"":[""00000000000000000000000000000001""],""templates"":[]}");
            var p = P3Progress.Read(path);
            p.Save(path);
            var copy = P3Progress.Read(path);
            Assert.AreEqual(27m, copy.Balance);
            Assert.AreEqual(2, copy.IndustryLevel);
            Assert.AreEqual(1, copy.EconomyLevel);
            Assert.True(copy.Closed("00000000000000000000000000000001"));
            File.WriteAllText(path, @"{""version"":99}");
            Assert.Throws<NotSupportedException>(() => P3Progress.Read(path));
            Assert.AreEqual(@"{""version"":99}", File.ReadAllText(path));
        });

        [Test]
        public void CrashRecoveryPaysOnceEvenWithRunBackup() => InFolder(path =>
        {
            for (int stop = 0; stop <= 3; stop++)
            {
                var file = path + stop;
                var p = new P3Progress();
                p.Save(file);
                p.Begin(1);
                var w = new P3Workshop("gun", 7);
                var run = Battle(w);
                var id = Guid.NewGuid().ToString("N");
                run.SaveRun(file + ".run", p, id, 41, 1, 4).GetAwaiter().GetResult();
                Win(run);
                run.ContinueEndless();
                w.HitBase(w.MaxHull);
                run.CloseStep();
                Assert.True(p.Finish(id, 1, run));
                Assert.Throws<IOException>(() => p.Save(file, step =>
                {
                    if (step == stop) throw new IOException("Interrupted");
                }));
                var recovered = P3Progress.Read(file);
                if (stop == 0)
                {
                    Assert.AreEqual(0, recovered.Balance);
                    recovered.Begin(1);
                    var retry = P3WaveRun.ReadRun(file + ".run", recovered, 4);
                    Win(retry.Run);
                    retry.Run.End();
                    Assert.True(recovered.Finish(retry.Id, retry.Difficulty, retry.Run));
                }
                recovered.Save(file);
                File.WriteAllText(file, "{broken");
                File.Delete(file + ".run");
                var backup = P3Progress.Read(file);
                Assert.AreEqual(15m, backup.Balance);
                Assert.AreEqual(2, backup.Unlocked);
                Assert.Throws<InvalidOperationException>(() => P3WaveRun.ReadRun(file + ".run", backup, 4));
                backup.Begin(1);
                Assert.False(backup.Finish(id, 1, run));
                Assert.True(backup.Finish(Guid.NewGuid().ToString("N"), 1, run));
                Assert.AreEqual(20m, backup.Balance);
            }
        });

        [Test]
        public void StaleSessionCannotReopenClosedRun() => InFolder(path =>
        {
            var p = new P3Progress();
            p.Save(path);
            var stale = P3Progress.Read(path);
            var run = Battle(new P3Workshop("gun", 7));
            var id = Guid.NewGuid().ToString("N");
            p.Begin(1);
            run.End();
            Assert.True(p.Finish(id, 1, run));
            p.Save(path);
            Assert.Throws<IOException>(() => stale.Save(path));
            Assert.True(P3Progress.Read(path).Closed(id));
        });

        [Test]
        public void DamagedDigestFallsBackAndCanBeReplaced() => InFolder(path =>
        {
            var p = new P3Progress();
            p.Save(path);
            string corrupted = File.ReadAllText(path).Replace(p.ProfileId, Guid.NewGuid().ToString("N"));
            File.WriteAllText(path, corrupted);
            File.WriteAllText(path + ".commit", corrupted);
            var copy = P3Progress.Read(path);
            Assert.AreEqual(p.ProfileId, copy.ProfileId);
            copy.Save(path);
            File.Delete(path + ".bak");
            Assert.AreEqual(p.ProfileId, P3Progress.Read(path).ProfileId);
            File.WriteAllText(path, corrupted);
            Assert.Throws<SerializationException>(() => P3Progress.Read(path));
        });

        [Test]
        public void VictoryChoiceAndEndlessSurviveReload() => InFolder(path =>
        {
            var p = new P3Progress();
            p.Begin(1);
            var run = Battle(new P3Workshop("gun", 7));
            Win(run);
            var id = Guid.NewGuid().ToString("N");
            run.SaveRun(path, p, id, 41, 1, 4).GetAwaiter().GetResult();
            Assert.Throws<NotSupportedException>(() =>
                run.SaveRun(path, p, id, 41, 1, 5).GetAwaiter().GetResult());
            var choice = P3WaveRun.ReadRun(path, p, 4);
            Assert.True(choice.Run.ContinueEndless());
            choice.Run.SaveRun(path, p, id, 41, 1, 4).GetAwaiter().GetResult();
            var next = P3WaveRun.ReadRun(path, p, 4);
            Assert.True(next.Run.Won && next.Run.Endless);
            Assert.AreEqual(P3RunPhase.Preparation, next.Run.Phase);
            Assert.True(next.Run.Call(run.Plan with { Number = 2, Final = false }));
        });

        [Test]
        public void RetryAfterMissingDirectory() => InFolder(path =>
        {
            var p = new P3Progress();
            var file = Path.Combine(path, "profile");
            Assert.Throws<DirectoryNotFoundException>(() => p.Save(file));
            Directory.CreateDirectory(path);
            p.Save(file);
            File.Delete(file);
            Assert.AreEqual(p.ProfileId, P3Progress.Read(file).ProfileId);
        });
    }
}
