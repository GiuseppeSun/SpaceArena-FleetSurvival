using System.Collections;
using System.Globalization;
using System.Linq;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace FleetSurvival.Tests
{
    public sealed class B04SettingsTests
    {
        private const double Step = MovementSimulation.StepSeconds;

        [Test]
        public void StandardFleetUsesTheCatalogAndMatchesContinuousB04()
        {
            var settings = new B04Settings();
            Assert.That(settings.Rows.Select(row => row.Preset),
                Is.EquivalentTo(WaveGenerator.Stock.Classes.SelectMany(enemyClass => enemyClass.Presets)));
            var configuration = Build(settings);
            Assert.That((configuration.Allies, configuration.Enemies, configuration.Seed, configuration.Replenish),
                Is.EqualTo((100, 100, 41, true)));

            using var standard = new MixedRun(MixedLane.Autonomous, FleetLoadProfile.B04(41));
            using var manual = Start(configuration);
            foreach (var (expected, actual) in standard.Participants.Zip(manual.Participants, (a, b) => (a, b)))
            {
                var old = expected.Motor.Snapshot;
                var current = actual.Motor.Snapshot;
                Assert.That((current.Stats, current.Kinematics, current.Side), Is.EqualTo((old.Stats, old.Kinematics, old.Side)));
                Assert.That(actual.Battery.Mounts.Select(mount => (mount.Spec.Pivot, mount.Spec.Gun)),
                    Is.EquivalentTo(expected.Battery.Mounts.Select(mount => (mount.Spec.Pivot, mount.Spec.Gun))));
            }
        }

        [TestCase(1)]
        [TestCase(10)]
        [TestCase(50)]
        [TestCase(100)]
        [TestCase(250)]
        [TestCase(500)]
        public void SymmetricFleetsKeepTheExactSideCounts(int count)
        {
            var settings = EmptyFleet();
            int frigates = (count + 2) / 5;
            Row(settings, "Fighter-Autocannon").Allies = (count - frigates).ToString(CultureInfo.InvariantCulture);
            Row(settings, "Frigate-Universal").Allies = frigates.ToString(CultureInfo.InvariantCulture);
            settings.CopyAllies();
            using var run = Start(Build(settings));
            Assert.That(run.LiveShips, Is.EqualTo(count * 2));
            foreach (var side in new[] { ShipSide.Player, ShipSide.Enemy })
            {
                var fleet = run.LiveStrength(side).Composition;
                Assert.That((fleet.Fighters, fleet.Frigates), Is.EqualTo((count - frigates, frigates)));
            }
        }

        [Test]
        public void EveryPresetSpawnsExactlyAsSelectedAndIsReplacedOnItsOwnSide()
        {
            var settings = new B04Settings();
            for (int i = 0; i < settings.Rows.Count; i++)
            {
                settings.Rows[i].Allies = (i + 1).ToString(CultureInfo.InvariantCulture);
                settings.Rows[i].Enemies = (i + 2).ToString(CultureInfo.InvariantCulture);
            }
            settings.Seed = "123";
            var configuration = Build(settings);
            using var run = Start(configuration);
            using var sameSeed = Start(configuration);
            settings.Seed = "124";
            using var differentSeed = Start(Build(settings));
            var poses = run.Participants.Select(ship => ship.Motor.Snapshot.Kinematics).ToArray();
            Assert.That(sameSeed.Participants.Select(ship => ship.Motor.Snapshot.Kinematics), Is.EqualTo(poses));
            Assert.That(differentSeed.Participants.Select(ship => ship.Motor.Snapshot.Kinematics), Is.Not.EqualTo(poses));
            Assert.That(configuration.Allies, Is.Not.EqualTo(configuration.Enemies));
            AssertRoster(run, configuration);

            var losses = run.Participants.GroupBy(ship => (ship.Preset, ship.Motor.Snapshot.Side))
                .Select(group => group.First()).ToArray();
            foreach (var ship in losses)
                Assert.That(run.Combat.QueueDiagnosticHit(ship.Id, 1_000_000f, 1_000_000f), Is.True);
            run.Combat.AdvanceStep();
            Assert.That(run.Replacements, Is.EqualTo(losses.Length));
            Assert.That(run.IndexedShips, Is.EqualTo(configuration.Allies + configuration.Enemies));
            foreach (var lost in losses)
            {
                var replacement = run.Participants[lost.Index];
                Assert.That(replacement.Id, Is.Not.EqualTo(lost.Id));
                Assert.That(replacement.Preset, Is.SameAs(lost.Preset));
                Assert.That(replacement.Motor.Snapshot.Side, Is.EqualTo(lost.Motor.Snapshot.Side));
                Assert.That(replacement.Motor.Snapshot.Resources.Hull, Is.EqualTo(lost.Preset.Stats.MaxHull));
            }
            AssertRoster(run, configuration);
        }

        [Test]
        public void BothSidesCanContainFiveHundredShipsOfOneHeavyPreset()
        {
            var settings = EmptyFleet();
            var heavy = Row(settings, "Frigate-Artillery");
            heavy.Allies = heavy.Enemies = "500";
            var configuration = Build(settings);
            using var run = Start(configuration);
            Assert.That(run.LiveShips, Is.EqualTo(1000));
            Assert.That(run.GunCount, Is.EqualTo(8000));
            AssertRoster(run, configuration);
            run.Combat.AdvanceStep();
            Assert.That(run.LiveShips, Is.EqualTo(1000));
        }

        [TestCase("")]
        [TestCase("-1")]
        [TestCase("1.5")]
        [TestCase("1,5")]
        [TestCase("abc")]
        [TestCase("501")]
        [TestCase("2147483648")]
        public void InvalidCountPreventsLaunch(string input)
        {
            var settings = new B04Settings();
            settings.Rows[0].Allies = input;
            Assert.That(settings.Validate(out _, out _, out _), Is.Not.Empty);
            Assert.That(settings.TryBuild(out _), Is.False);
        }

        [TestCase("")]
        [TestCase("-1")]
        [TestCase("0.5")]
        [TestCase("2147483648")]
        public void InvalidSeedPreventsLaunch(string input)
        {
            var settings = new B04Settings { Seed = input };
            Assert.That(settings.TryBuild(out _), Is.False);
        }

        [Test]
        public void BoundsCopyAndRestoreApplyToBothSides()
        {
            var settings = EmptyFleet();
            Assert.That(settings.TryBuild(out _), Is.False);
            settings.Rows[0].Allies = "500";
            Assert.That(settings.TryBuild(out _), Is.False);
            settings.CopyAllies();
            Assert.That(Build(settings).Enemies, Is.EqualTo(500));
            settings.Rows[1].Enemies = "1";
            Assert.That(settings.TryBuild(out _), Is.False);
            settings.Seed = "2147483647";
            settings.Replenish = false;
            settings.RestoreStandardFleet();
            var configuration = Build(settings);
            Assert.That((configuration.Allies, configuration.Enemies, configuration.Seed, configuration.Replenish),
                Is.EqualTo((100, 100, int.MaxValue, false)));
            Assert.That(configuration.Entries.Select(entry => (entry.Preset.Id, entry.Allies, entry.Enemies)),
                Is.EquivalentTo(new[] { ("Fighter-Autocannon", 80, 80), ("Frigate-Universal", 20, 20) }));
        }

        [UnityTest]
        public IEnumerator LosingOneSideDoesNotEndTheArenaAndLeavingCreatesACleanSurvivalRun()
        {
            const string path = "Assets/Scenes/SurvivalArena.unity";
            float timeScale = Time.timeScale;
            Scene scene = default;
            try
            {
                Time.timeScale = 0;
                scene = EditorSceneManager.LoadSceneInPlayMode(path, new LoadSceneParameters(LoadSceneMode.Additive));
                yield return new WaitUntil(() => scene.isLoaded);
                var arena = scene.GetRootGameObjects().Single().GetComponent<MixedArena>();
                var original = arena.Run;
                var economy = original.Survival.Economy;
                var startingBalance = economy.Balance;
                var settings = EmptyFleet();
                settings.Replenish = false;
                Row(settings, "Fighter-Laser").Allies = "1";
                Row(settings, "Frigate-Energy").Enemies = "2";
                var configuration = Build(settings);

                arena.EnterB04(configuration);
                Assert.That(original.Survival.End, Is.EqualTo(RunEnd.VoluntaryEnd));
                var battle = arena.Run;
                Assert.That(battle.LiveShips, Is.EqualTo(3));
                Assert.That(battle.Survival, Is.Null);
                Assert.That(battle.Equipment, Is.Null);
                Assert.That(battle.Shipyard, Is.Null);
                var ally = battle.Participants.Single(ship => ship.Motor.Snapshot.Side == ShipSide.Player);
                Assert.That(battle.Combat.QueueDiagnosticHit(ally.Id, 1_000_000f, 1_000_000f), Is.True);
                arena.Advance(3 * Step);
                Assert.That(battle.LiveShips, Is.EqualTo(2));
                Assert.That(battle.Replacements, Is.Zero);
                Assert.That(battle.Combat.Movement.StepNumber, Is.GreaterThanOrEqualTo(2));
                Assert.That(arena.Run, Is.SameAs(battle));
                Assert.That(arena.ViewMode, Is.EqualTo(MixedView.Observer));
                Assert.That(economy.Balance, Is.EqualTo(startingBalance));

                Row(settings, "Frigate-Energy").Enemies = "4";
                arena.EnterB04(Build(settings));
                Assert.That(arena.Run.LiveShips, Is.EqualTo(5));
                Assert.That(arena.Run.Destroyed, Is.Zero);
                Assert.That(arena.Run.Flights.Count, Is.Zero);
                Assert.That(arena.Run.Combat.Movement.StepNumber, Is.Zero);
                Assert.That(arena.Run.Piloted, Is.Null);

                arena.LeaveB04();
                Assert.That(arena.Run.Lane, Is.EqualTo(MixedLane.Survival));
                Assert.That(arena.Run.Survival.Phase, Is.EqualTo(RunPhase.Preparation));
                Assert.That(arena.Run.Survival.Economy.Balance, Is.EqualTo(startingBalance));
                Assert.That(arena.Run.LiveShips, Is.EqualTo(2));
                Assert.That(arena.Run.Flights.Count, Is.Zero);
                Assert.That(arena.Run.Participants.Where(ship => ship != null).All(ship => ship.Preset == null), Is.True);
                Assert.That(arena.Observer.Selected, Is.Null);
            }
            finally
            {
                Time.timeScale = timeScale;
                if (scene.isLoaded)
                    SceneManager.UnloadSceneAsync(scene);
            }
            yield return new WaitUntil(() => !scene.isLoaded);
        }

        private static MixedRun Start(B04Settings.Configuration configuration) =>
            new(MixedLane.Autonomous, manualB04: configuration);

        private static B04Settings.Configuration Build(B04Settings settings)
        {
            Assert.That(settings.TryBuild(out var configuration), Is.True, settings.Validate(out _, out _, out _));
            return configuration;
        }

        private static B04Settings EmptyFleet()
        {
            var settings = new B04Settings();
            foreach (var row in settings.Rows)
                row.Allies = row.Enemies = "0";
            return settings;
        }

        private static B04Settings.Row Row(B04Settings settings, string id) =>
            settings.Rows.Single(row => row.Preset.Id == id);

        private static void AssertRoster(MixedRun run, B04Settings.Configuration configuration)
        {
            foreach (var entry in configuration.Entries)
            {
                var ships = run.Participants.Where(ship => ship.Preset == entry.Preset && ship.Alive).ToArray();
                Assert.That(ships.Count(ship => ship.Motor.Snapshot.Side == ShipSide.Player), Is.EqualTo(entry.Allies));
                Assert.That(ships.Count(ship => ship.Motor.Snapshot.Side == ShipSide.Enemy), Is.EqualTo(entry.Enemies));
                foreach (var ship in ships)
                {
                    Assert.That(ship.Motor.Snapshot.Stats, Is.EqualTo(entry.Preset.Stats));
                    Assert.That(ship.Battery.Mounts.Select(mount => mount.Spec), Is.EqualTo(entry.Preset.Mounts.ToArray()));
                }
            }
        }
    }
}
