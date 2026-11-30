using System;
using System.Collections;
using System.Linq;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace FleetSurvival.Tests
{
    public sealed class WaveGenerationTests
    {
        private const int ControlSeed = 41;

        private static double ExpectedFighterRating(int ships) =>
            Enumerable.Repeat(SurvivalEconomyTests.StarterFighterRating, ships).Sum();

        [Test]
        public void StockBudgetsPresetsAndManifestsAgreeForTwentyWaves()
        {
            var generator = WaveGenerator.Stock;
            var presets = generator.Classes.SelectMany(enemyClass => enemyClass.Presets).ToArray();
            Assert.That(presets.Select(preset => preset.Id), Is.EquivalentTo(new[]
            {
                "Fighter-Autocannon", "Fighter-Laser", "Fighter-Cannon",
                "Frigate-Universal", "Frigate-Energy", "Frigate-Artillery"
            }));
            foreach (var preset in presets)
            {
                var guns = preset.Mounts.ToArray();
                bool frigate = preset.Id.StartsWith("Frigate-", StringComparison.Ordinal);
                int size = frigate ? 5 : 3;
                Assert.That(preset.Layout.Width, Is.EqualTo(size));
                Assert.That(preset.Layout.Height, Is.EqualTo(size));
                Assert.That(preset.Weapons.Select(item => item.Weapon.Value), Is.EqualTo(guns.Select(mount => mount.Gun)));
                Assert.That(preset.Rating.Actual, Is.EqualTo(BattleRatingCalculator.Stock.Calculate(preset.Stats, guns).Actual));
                if (frigate)
                {
                    Assert.That(guns.Count(mount => mount.Traverse == WeaponTraverse.Turret), Is.EqualTo(6));
                    Assert.That(guns.Count(mount => mount.AdditionalBarrel), Is.EqualTo(3));
                    Assert.That(guns.Count(mount => mount.Traverse == WeaponTraverse.Gimbal), Is.EqualTo(2));
                    var types = preset.Id switch
                    {
                        "Frigate-Universal" => new[] { Laser.Mount, Cannon.Mount, Laser.Mount, Cannon.Mount,
                            Laser.Mount, Cannon.Mount, Laser.Mount, Laser.Mount },
                        "Frigate-Energy" => Enumerable.Repeat(Laser.Mount, 8).ToArray(),
                        _ => Enumerable.Repeat(Cannon.Mount, 8).ToArray()
                    };
                    Assert.That(guns.Select(mount => mount.Gun), Is.EqualTo(types));
                    if (preset.Id == "Frigate-Universal")
                        Assert.That(guns, Is.EquivalentTo(FleetMounts.MixedHeavy));
                }
                else
                {
                    var gun = preset.Id switch
                    {
                        "Fighter-Autocannon" => Autocannon.Mount,
                        "Fighter-Laser" => Laser.Mount,
                        _ => Cannon.Mount
                    };
                    Assert.That(guns.Single().Gun, Is.EqualTo(gun));
                }
                TestContext.WriteLine(FormattableString.Invariant($"PRESET|{preset.Id}|{preset.Rating.Actual:F8}"));
            }

            int[] checkWaves = { 1, 2, 5, 10, 15, 20 };
            int[] checkBudgets = { 1000, 1250, 2441, 7451, 22737, 69389 };
            Assert.That(checkWaves.Select(number => (int)Math.Round(generator.Target(number))), Is.EqualTo(checkBudgets));

            foreach (int seed in new[] { ControlSeed, -17, 2026 })
            {
                double previous = 0;
                for (int number = 1; number <= 20; number++)
                {
                    var wave = generator.Generate(seed, number);
                    var replay = generator.Generate(seed, number);
                    Assert.That(wave.TargetBr, Is.GreaterThan(previous));
                    previous = wave.TargetBr;
                    Assert.That(wave.Directions.Count, Is.EqualTo(1 + (number - 1) / 5));
                    Assert.That(wave.IsFinal, Is.EqualTo(number == 20));
                    Assert.That(wave.Count, Is.EqualTo(wave.Groups.Sum(group => group.Count)));
                    Assert.That(wave.Count, Is.EqualTo(wave.Directions.Sum(direction => direction.Count)));
                    Assert.That(wave.Directions.Select(direction => direction.Outward), Is.EqualTo(replay.Directions.Select(direction => direction.Outward)));
                    Assert.That(wave.Groups.Select(group => group.Preset.Id + ":" + string.Join(",", group.ByDirection)),
                        Is.EqualTo(replay.Groups.Select(group => group.Preset.Id + ":" + string.Join(",", group.ByDirection))));
                    Assert.That(wave.Id, Is.EqualTo(replay.Id));
                    Assert.That(wave.ActualBr, Is.EqualTo(replay.ActualBr));
                    Assert.That(wave.ActualBr, Is.EqualTo(wave.Groups.Sum(group => group.ActualBr)).Within(1e-6));
                    Assert.That(wave.ActualBr, Is.InRange(wave.TargetBr * 0.9, wave.TargetBr * 1.1));
                    Assert.That(wave.CompletionReward, Is.EqualTo(RunEconomy.QuoteCompletion(wave.ActualBr)));
                    Assert.That(wave.KillReward, Is.EqualTo(wave.Groups.Aggregate(System.Numerics.BigInteger.Zero,
                        (sum, group) => sum + group.Count * RunEconomy.QuoteKill(group.Preset.Rating.Actual))));

                    for (int i = 0; i < wave.Directions.Count; i++)
                    {
                        var direction = wave.Directions[i].Outward;
                        Assert.That(direction.magnitude, Is.EqualTo(1f).Within(1e-5f));
                        Assert.That(wave.Directions[i].Count, Is.EqualTo(wave.Groups.Sum(group => group.ByDirection[i])));
                        for (int j = 0; j < i; j++)
                            Assert.That(Vector3.Angle(direction, wave.Directions[j].Outward), Is.GreaterThanOrEqualTo(45f));
                    }
                    var frigates = wave.Groups.Where(group => group.Class.Hierarchy == 2).ToArray();
                    double heavyBr = frigates.Sum(group => group.ActualBr);
                    Assert.That(heavyBr, Is.LessThanOrEqualTo(wave.TargetBr * 0.5));
                    Assert.That(wave.Groups.All(group => group.Preset.Rating.Actual <= wave.TargetBr * 0.5), Is.True);
                    foreach (var enemyClass in wave.Groups.GroupBy(group => group.Class))
                    {
                        var counts = Enumerable.Range(0, wave.Directions.Count)
                            .Select(i => enemyClass.Sum(group => group.ByDirection[i])).ToArray();
                        Assert.That(counts.Max() - counts.Min(), Is.LessThanOrEqualTo(1));
                    }
                    if (number == 1)
                    {
                        Assert.That(wave.Groups.Single().Preset.Id, Is.EqualTo("Fighter-Autocannon"));
                        Assert.That(wave.Count, Is.EqualTo(10));
                        Assert.That(wave.ActualBr, Is.EqualTo(ExpectedFighterRating(10)));
                        Assert.That(wave.TotalReward.ToString(), Is.EqualTo("1200"));
                    }
                    if (seed == ControlSeed)
                    {
                        int heavyCount = frigates.Sum(group => group.Count);
                        double deviation = 100d * (wave.ActualBr / wave.TargetBr - 1d);
                        TestContext.WriteLine(FormattableString.Invariant(
                            $"WAVE|{number}|{wave.TargetBr:F2}|{wave.ActualBr:F2}|{deviation:F3}|{wave.Count - heavyCount}|{heavyCount}|{wave.Count}|{wave.Directions.Count}|{wave.TotalReward}"));
                    }
                }
            }
            Assert.That(generator.Generate(ControlSeed, 1).Directions[0].Outward.y, Is.Not.Zero);
            Assert.That(generator.Generate(ControlSeed, 1).Directions[0].Outward,
                Is.Not.EqualTo(generator.Generate(-17, 1).Directions[0].Outward));
        }

        [Test]
        public void CascadePassesActualUnspentFundsAcrossSevenClassesAndBoundsTopUp()
        {
            var fighter = WaveGenerator.Stock.Classes.Last().Presets.First();
            var classes = Enumerable.Range(1, 7).Select(rank => new WaveEnemyClass(rank, $"Class {rank}",
                new[] { new WaveEnemyPreset($"Test-{rank}", fighter.Layout, fighter.Weapons.ToArray()) })).ToArray();
            var settings = new WaveGenerator.Settings
            {
                version = 1, waveCount = 2, wavesPerDirection = 5, maxDirections = 4, firstCount = 10,
                initialBudget = 10000, growthMultiplier = 1.25, minimumBudgetFraction = 0.9, maximumBudgetFraction = 1.1,
                singleShipFraction = 0.5, seniorClassFraction = 0.5, minimumDirectionAngle = 45, firstPreset = "Test-1"
            };
            var wave = new WaveGenerator(settings, classes).Generate(ControlSeed, 2);
            Assert.That(wave.Groups.Select(group => group.Class.Hierarchy), Is.EqualTo(new[] { 7, 6, 5, 4, 3, 2, 1 }));
            Assert.That(wave.Groups.Select(group => group.Count), Is.EqualTo(new[] { 62, 31, 16, 8, 4, 2, 2 }));
            Assert.That(wave.ActualBr, Is.EqualTo(ExpectedFighterRating(125)));

            settings.firstCount = 2;
            settings.initialBudget = 230;
            settings.growthMultiplier = 1.2;
            var toppedUp = new WaveGenerator(settings, classes).Generate(ControlSeed, 2);
            Assert.That(toppedUp.Groups.Select(group => (group.Class.Hierarchy, group.Count)),
                Is.EqualTo(new[] { (7, 1), (1, 2) }));
            Assert.That(toppedUp.ActualBr, Is.EqualTo(ExpectedFighterRating(3)));

            settings.initialBudget = 225;
            var belowBand = new WaveGenerator(settings, classes).Generate(ControlSeed, 2);
            Assert.That(belowBand.ActualBr, Is.EqualTo(ExpectedFighterRating(2)));

            settings.growthMultiplier = double.NaN;
            Assert.That(() => new WaveGenerator(settings, classes), Throws.InvalidOperationException);
        }

        [UnityTest]
        public IEnumerator NewRunPreviewSurvivesPurchasesAndSpawnsExactlyItsManifest()
        {
            var scene = EditorSceneManager.LoadSceneInPlayMode("Assets/Scenes/SurvivalArena.unity",
                new LoadSceneParameters(LoadSceneMode.Additive));
            yield return new WaitUntil(() => scene.isLoaded);
            try
            {
                var arena = scene.GetRootGameObjects().Single().GetComponent<MixedArena>();
                var run = arena.Run;
                var preview = arena.DisplayedWave;
                Assert.That(preview, Is.SameAs(run.Survival.Wave));
                Assert.That(preview.TotalReward.ToString(), Is.EqualTo("1200"));
                var hull = run.Lead.Motor.Snapshot.HullId;
                Assert.That(run.Survival.Economy.Balance.ToString(), Is.EqualTo("1000"));
                Assert.That(run.FleetRights.RequestPurchase(Guid.NewGuid(), hull, HullPurchaseKind.AdditionalSlot),
                    Is.EqualTo(HullPurchaseResult.Applied));
                Assert.That(run.Equipment.RequestCraft(Guid.NewGuid(), run.Equipment.StarterWeapon.Definition.Id),
                    Is.EqualTo(CraftResult.Crafted));
                Assert.That(run.Survival.Economy.Balance.IsZero, Is.True);
                Assert.That(arena.DisplayedWave, Is.SameAs(preview));
                Assert.That(run.StartBattle(), Is.True);
                run.Combat.AdvanceStep();
                AssertSpawned(run, preview);
                Assert.That(run.StartBattle(), Is.False);
                Assert.That(arena.DisplayedWave, Is.SameAs(preview));
                Assert.That(run.EnemiesRemaining, Is.EqualTo(preview.Count));
            }
            finally
            {
                SceneManager.UnloadSceneAsync(scene);
            }
        }

        [Test]
        public void MixedWaveSpawnsEveryGroupOnItsAssignedDirection()
        {
            using var run = new MixedRun(MixedLane.Survival, survivalSeed: ControlSeed, diagnosticWaveNumber: 20);
            var wave = run.Survival.Wave;
            Assert.That(wave.Groups.Select(group => group.Class.Hierarchy).Distinct().Count(), Is.EqualTo(2));
            Assert.That(run.StartBattle(), Is.True);
            run.Combat.AdvanceStep();
            AssertSpawned(run, wave);
        }

        private static void AssertSpawned(MixedRun run, WaveManifest wave)
        {
            var ships = run.Participants.Skip(SurvivalRun.FirstEnemy).ToArray();
            Assert.That(ships, Has.Length.EqualTo(wave.Count));
            int index = 0;
            for (int direction = 0; direction < wave.Directions.Count; direction++)
                foreach (var group in wave.Groups)
                    for (int ship = 0; ship < group.ByDirection[direction]; ship++)
                    {
                        var enemy = ships[index++];
                        var snapshot = enemy.Motor.Snapshot;
                        Assert.That(snapshot.Side, Is.EqualTo(ShipSide.Enemy));
                        Assert.That(snapshot.HullId, Is.EqualTo(group.Preset.Layout.Hull));
                        Assert.That(snapshot.Stats, Is.EqualTo(group.Preset.Stats));
                        Assert.That(enemy.Rating.Actual, Is.EqualTo(group.Preset.Rating.Actual));
                        Assert.That(enemy.Battery.Mounts.Select(mount => mount.Spec), Is.EqualTo(group.Preset.Mounts.ToArray()));
                        Assert.That(snapshot.Kinematics.Position.magnitude, Is.GreaterThan(run.ArenaRadius));
                        Assert.That(Vector3.Angle(snapshot.Kinematics.Position, wave.Directions[direction].Outward), Is.LessThan(15));
                    }
        }
    }
}
