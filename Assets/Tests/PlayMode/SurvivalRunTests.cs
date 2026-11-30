using System.Collections;
using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace FleetSurvival.Tests
{
    public sealed class SurvivalRunTests
    {
        private const double Step = MovementSimulation.StepSeconds;

        [UnityTest]
        public IEnumerator NewRunOpensInObserverWithApprovedBaseFighterAndWeapons()
        {
            var scene = EditorSceneManager.LoadSceneInPlayMode("Assets/Scenes/SurvivalArena.unity",
                new LoadSceneParameters(LoadSceneMode.Additive));
            yield return new WaitUntil(() => scene.isLoaded);
            try
            {
                var arena = scene.GetRootGameObjects().Single().GetComponent<MixedArena>();
                var run = arena.Run;
                Assert.That(arena.ViewMode, Is.EqualTo(MixedView.Observer));
                Assert.That(run.Survival.Phase, Is.EqualTo(RunPhase.Preparation));
                Assert.That(run.Survival.Time.Requested, Is.EqualTo(1d));
                Assert.That(run.ArenaRadius, Is.EqualTo(50000f));
                Assert.That(run.LiveShips, Is.EqualTo(2));
                Assert.That(run.EnemiesRemaining, Is.Zero);
                Assert.That(run.Piloted, Is.Null);
                Assert.That(run.Lead.Ai.Task, Is.EqualTo(CombatTask.DefendArea));
                Assert.That(run.Lead.Battery.Mounts.Single().Spec.Gun.Style, Is.EqualTo(ProjectileStyle.Autocannon));
                var fighter = run.Lead.Motor.Snapshot;
                Assert.That(fighter.Kinematics.Position.magnitude, Is.EqualTo(3000f));
                Assert.That(fighter.Kinematics.LinearVelocity, Is.EqualTo(Vector3.zero));
                Assert.That(fighter.Resources.Shield, Is.EqualTo(fighter.Stats.MaxShield));
                Assert.That(fighter.Resources.Hull, Is.EqualTo(fighter.Stats.MaxHull));
                Assert.That(fighter.Resources.WeaponEnergyJoules, Is.EqualTo(fighter.Stats.MaxWeaponEnergyJoules));

                var station = run.DreadnoughtUnit.Motor;
                Assert.That(station.Body.GetComponent<BoxCollider>().size, Is.EqualTo(new Vector3(1800, 900, 3000)));
                Assert.That(station.Body.constraints, Is.EqualTo(RigidbodyConstraints.FreezeAll));
                var snapshot = station.Snapshot;
                Assert.That(snapshot.Kinematics.Position, Is.EqualTo(Vector3.zero));
                Assert.That(snapshot.Kinematics.Orientation, Is.EqualTo(Quaternion.identity));
                Assert.That(snapshot.Resources.Shield, Is.EqualTo(5_000_000f));
                Assert.That(snapshot.Resources.Hull, Is.EqualTo(20_000_000f));
                Assert.That(snapshot.Resources.WeaponEnergyJoules, Is.EqualTo(1e12f));
                Assert.That(snapshot.Stats.WeaponEnergyRecoveryPerSecond, Is.EqualTo(26_000f * 1e6f));
                Assert.That(snapshot.Stats.ShieldRecoveryPerSecond, Is.EqualTo(25_000f));
                Assert.That(snapshot.Stats.ShieldRecoveryDelaySeconds, Is.EqualTo(5f));
                var mounts = run.DreadnoughtUnit.Battery.Mounts;
                Assert.That(run.DreadnoughtUnit.Battery.InstallationCount, Is.EqualTo(24));
                Assert.That(mounts.Count(m => m.Spec.Pivot.y > 0), Is.EqualTo(24));
                Assert.That(mounts.Count(m => m.Spec.Pivot.y < 0), Is.EqualTo(24));
                Assert.That(mounts.Count(m => m.Spec.Gun.Style == ProjectileStyle.Laser), Is.EqualTo(24));
                var cannons = mounts.Where(m => m.Spec.Gun.Style == ProjectileStyle.CannonDreadnought).ToArray();
                Assert.That(cannons.Length, Is.EqualTo(24));
                var gun = cannons[0].Spec.Gun;
                Assert.That(gun.ShieldDamageMegajoules, Is.EqualTo(112.7196f).Within(0.00001f));
                Assert.That(gun.HullDamage, Is.EqualTo(84_348f));
                Assert.That(gun.Speed, Is.EqualTo(2561f));
                Assert.That(gun.Range, Is.EqualTo(6376f));
                Assert.That(gun.IntervalMilliseconds, Is.EqualTo(12_000d));
                Assert.That(gun.CostJoules, Is.EqualTo(3336e6f));
                Assert.That(mounts.Sum(m => m.Spec.Gun.CostJoules / m.Spec.Gun.IntervalMilliseconds / 1000),
                    Is.EqualTo(25_872d).Within(0.001d));
                Assert.That(arena.transform.Find("Arena boundary").GetComponent<Collider>(), Is.Null);
            }
            finally
            {
                SceneManager.UnloadSceneAsync(scene);
            }
            yield return new WaitUntil(() => !scene.isLoaded);
        }

        [Test]
        public void AlliedShotsStopAtTheBaseAndShieldRecoveryUsesGameTime()
        {
            using var run = new MixedRun(MixedLane.Survival, survivalSeed: 41);
            var station = run.DreadnoughtUnit;
            var start = station.Motor.Snapshot;
            foreach (var origin in new[] { ShotOrigin.Manual, ShotOrigin.Automatic })
                run.Flights.Spawn(run.Lead.Id, ShipSide.Player, origin, new double3(0, 0, -1510),
                    default, new double3(0, 0, 1000), 1, 1e7f, 1e8f);
            run.Combat.AdvanceStep();
            Assert.That(run.Blocks, Is.EqualTo(2));
            Assert.That(run.Flights.Count, Is.Zero);
            Assert.That(station.Motor.Snapshot, Is.EqualTo(start));

            Assert.That(run.Combat.QueueDiagnosticHit(station.Id, 100_000f, 0), Is.True);
            Assert.That(run.Combat.QueueEnergySpend(station.Id, 5e11f), Is.True);
            run.Combat.AdvanceStep();
            Assert.That(station.Motor.Snapshot.Resources.Shield, Is.EqualTo(4_900_000f));
            run.Combat.AdvanceFrame(5d);
            Assert.That(station.Motor.Snapshot.Resources.Shield, Is.EqualTo(4_900_000f));
            run.Combat.AdvanceFrame(1d);
            Assert.That(station.Motor.Snapshot.Resources.Shield, Is.EqualTo(4_925_000f));
            Assert.That(station.Motor.Snapshot.Resources.WeaponEnergyJoules, Is.LessThan(1e12f));
            Assert.That(station.Motor.Snapshot.Resources.Hull, Is.EqualTo(start.Resources.Hull));
        }

        [Test]
        public void ShellExitAndEnemyCenterEntryAreOrderedContinuously()
        {
            using var run = new MixedRun(MixedLane.Survival, survivalSeed: 41);
            Assert.That(run.StartBattle(), Is.True);
            run.Combat.AdvanceStep();
            var enemy = run.Participants[SurvivalRun.FirstEnemy];
            FleetMountTests.Place(enemy, new Vector3(0, 0, 50004), Quaternion.Euler(0, 180, 0));
            FleetMountTests.Place(run.Lead, new Vector3(0, 0, 49900));
            Assert.That(run.Combat.QueueDiagnosticHit(enemy.Id, 100, 10000), Is.True);
            run.Flights.Spawn(run.Lead.Id, ShipSide.Player, ShotOrigin.Manual, new double3(0, 0, 49990),
                default, new double3(0, 0, 1000), 1, 100, 10000);
            run.Combat.AdvanceStep();
            Assert.That(enemy.Motor.Snapshot.Resources.Shield, Is.EqualTo(enemy.Motor.Snapshot.Stats.MaxShield));
            Assert.That(enemy.Motor.Snapshot.Resources.Hull, Is.EqualTo(enemy.Motor.Snapshot.Stats.MaxHull));
            Assert.That(run.Flights.EventCount, Is.EqualTo(1));
            Assert.That(run.Flights.Events[0].Reason, Is.EqualTo(EndReason.Boundary));
            Assert.That(run.Flights.Events[0].Time, Is.EqualTo(0.01d).Within(1e-10));
            Assert.That(run.Flights.Count, Is.Zero);
            Assert.That(FleetMountTests.SourceShots(run, enemy), Is.Empty);

            var pose = new Quaternion(0, 1, 0, 0);
            var body = Body.Capsule(enemy.Id, ShipSide.Enemy, new double3(0, 0, 50001),
                new double3(0, 0, 49996), pose, pose, 15, 2.5);
            run.Flights.Spawn(run.Lead.Id, ShipSide.Player, ShotOrigin.Manual, new double3(0, 0, 49993),
                default, new double3(0, 0, 1000), 1);
            run.Flights.AdvanceOrdinary(new[] { body }, 1);
            Assert.That(run.Flights.EventCount, Is.EqualTo(1));
            Assert.That(run.Flights.Events[0].Reason, Is.EqualTo(EndReason.Hit));
            Assert.That(run.Flights.Events[0].Time, Is.EqualTo(0.004d).Within(1e-10));
        }

        [Test]
        public void BoundaryAutopilotReturnsAlliesAndRestoresTheirOrdersOrManualControl()
        {
            using var run = new MixedRun(MixedLane.Survival, survivalSeed: 41);
            var fighter = run.Lead;
            Assert.That(run.SetMoveOrder(fighter.Id, new Vector3(0, 0, 47000)), Is.True);
            FleetMountTests.Place(fighter, new Vector3(0, 0, 50010));
            run.Combat.AdvanceStep();
            Assert.That(fighter.Returning, Is.True);
            AdvanceUntil(run, () => !fighter.Returning, 15);
            Assert.That(fighter.Ai.Maneuver, Is.EqualTo(CombatManeuver.MoveOrder));
            Assert.That(fighter.Motor.Snapshot.Kinematics.Position.magnitude, Is.LessThan(50000f));
            Assert.That(fighter.Alive, Is.True);

            Assert.That(run.SetControl(fighter.Id, ShotOrigin.Manual), Is.True);
            FleetMountTests.Place(fighter, new Vector3(0, 0, 48001));
            Assert.That(run.PilotBoundaryWarning, Is.True);
            FleetMountTests.Place(fighter, new Vector3(0, 0, 50010));
            run.Combat.AdvanceStep();
            Assert.That(run.PilotAutopilot, Is.True);
            Assert.That(run.RequestShot(fighter.Id), Is.False);
            AdvanceUntil(run, () => !run.PilotAutopilot, 15);
            Assert.That(run.Piloted, Is.SameAs(fighter));
            Assert.That(run.RequestShot(fighter.Id), Is.True);
            Assert.That(fighter.Alive, Is.True);
        }

        [Test]
        public void SeededFightEntersEngagesAnUnescortedBaseAndResolvesPhases()
        {
            using var run = new MixedRun(MixedLane.Survival, survivalSeed: 41);
            var station = run.DreadnoughtUnit;
            Assert.That(run.StartBattle(), Is.True);
            Assert.That(run.StartBattle(), Is.False);
            run.Combat.AdvanceStep();
            var enemies = run.Participants.Skip(SurvivalRun.FirstEnemy).ToArray();
            Assert.That(enemies.Length, Is.EqualTo(10));
            Assert.That(enemies.All(e => e.Class == ShipContactClass.Small), Is.True);
            var spawn = enemies.Select(e => e.Motor.Snapshot.Kinematics.Position).ToArray();
            using (var replay = new MixedRun(MixedLane.Survival, survivalSeed: 41))
            {
                Assert.That(replay.StartBattle(), Is.True);
                replay.Combat.AdvanceStep();
                Assert.That(replay.Participants.Skip(SurvivalRun.FirstEnemy).Select(e => e.Motor.Snapshot.Kinematics.Position),
                    Is.EqualTo(spawn));
                Assert.That(replay.EndRun(), Is.True);
                Assert.That(replay.Survival.End, Is.EqualTo(RunEnd.VoluntaryEnd));
                Assert.That(replay.EndRun(), Is.False);
            }
            for (int i = 0; i < enemies.Length; i++)
            {
                Assert.That(spawn[i].magnitude, Is.InRange(52000f, 52100f));
                Assert.That(Vector3.Dot(enemies[i].Motor.Snapshot.Kinematics.Orientation * Vector3.forward,
                    -spawn[i].normalized), Is.GreaterThan(0.999f));
                Assert.That(spawn.Skip(i + 1).All(p => Vector3.Distance(p, spawn[i]) >= 430f), Is.True);
            }

            Assert.That(run.FleetRights.TrySetDesired(run.Lead.Motor.Snapshot.HullId, 0), Is.True);
            Defeat(run, run.Lead);
            run.Combat.AdvanceStep();
            Assert.That(run.LiveStrength(ShipSide.Player).Composition.Fighters, Is.Zero);
            Assert.That(run.Survival.Phase, Is.EqualTo(RunPhase.Active));
            var time = run.Survival.Time;
            time.TogglePause(true);
            run.Combat.Movement.Paused = time.Paused;
            var beforePause = run.Combat.Movement.StepNumber;
            var pausedShips = run.Participants.Select(e => e.Motor.Snapshot).ToArray();
            Assert.That(time.Advance(4, run.Combat.AdvanceStep), Is.Zero);
            run.Combat.AdvanceFrame(4);
            Assert.That(run.Flights.Created, Is.Zero);
            Assert.That(run.Combat.Movement.StepNumber, Is.EqualTo(beforePause));
            Assert.That(run.Participants.Select(e => e.Motor.Snapshot), Is.EqualTo(pausedShips));
            Assert.That(run.Survival.Phase, Is.EqualTo(RunPhase.Active));
            time.TogglePause(true);
            run.Combat.Movement.Paused = time.Paused;

            AdvanceUntil(run, () => enemies.All(e => e.Motor.Snapshot.Kinematics.Position.magnitude <= 50000f), 40);
            Assert.That(run.EnemiesRemaining, Is.EqualTo(10));
            foreach (var enemy in enemies)
                Assert.That(enemy.Ai.PreferredTarget, Is.EqualTo(station.Id));

            // Skip the long transit to weapon range after the real boundary crossings.
            FleetMountTests.Place(enemies[0], new Vector3(100, 1400, 0), Quaternion.LookRotation(Vector3.down, Vector3.forward));
            FleetMountTests.Place(enemies[1], new Vector3(0, -1300, 800), Quaternion.LookRotation(Vector3.up, Vector3.forward));
            bool dealt = false, received = false;
            run.Combat.Damaged += damage =>
            {
                if (damage.Cause != DamageCause.Projectile)
                    return;
                dealt |= damage.Source == station.Id && damage.After.Side == ShipSide.Enemy;
                received |= damage.After.Id == station.Id && damage.Projectile?.Side == ShipSide.Enemy;
            };
            AdvanceUntil(run, () => dealt && received, 8);
            Assert.That(station.Motor.Snapshot.Kinematics.Position, Is.EqualTo(Vector3.zero));
            Assert.That(station.Motor.Snapshot.Kinematics.Orientation, Is.EqualTo(Quaternion.identity));
            foreach (var enemy in enemies.Where(e => e.Alive))
                Defeat(run, enemy);
            run.Combat.AdvanceStep();
            Assert.That(run.Survival.Phase, Is.EqualTo(RunPhase.Preparation));
            Assert.That(run.EnemiesRemaining, Is.Zero);
            Assert.That(run.LiveShips, Is.EqualTo(1));
            Assert.That(run.Replacements, Is.Zero);

            Assert.That(run.Allows(RunAction.StartBattle), Is.True);
            Assert.That(run.Survival.Wave.Number, Is.EqualTo(2));
            Assert.That(run.Participants.Skip(SurvivalRun.FirstEnemy), Is.All.Null);
            Defeat(run, station);
            time.ChangeSpeed(1);
            time.Advance(0.25, run.Combat.AdvanceStep); // First frame after unpause clears governor debt.
            int terminalStep = run.Combat.Movement.StepNumber + 1;
            time.Advance(0.25, run.Combat.AdvanceStep);
            Assert.That(run.EnemiesRemaining, Is.Zero);
            Assert.That(run.Survival.Phase, Is.EqualTo(RunPhase.Terminal));
            Assert.That(run.Survival.End, Is.EqualTo(RunEnd.Defeat));
            Assert.That(run.Allows(RunAction.NewRun), Is.True);
            Assert.That(run.StartBattle(), Is.False);
            Assert.That(run.EndRun(), Is.False);
            Assert.That(run.SetControl(run.Lead.Id, ShotOrigin.Manual), Is.False);
            Assert.That(run.Allows(RunAction.ControlShips), Is.False);
            Assert.That(run.Allows(RunAction.ChangeTime), Is.False);
            Assert.That(time.Effective, Is.Zero);
            run.Combat.AdvanceFrame(10);
            run.Combat.AdvanceStep();
            Assert.That(run.Combat.Movement.StepNumber, Is.EqualTo(terminalStep));
        }

        [UnityTest]
        public IEnumerator RestartAfterVictoryDefeatAndVoluntaryEndCreatesAnEmptyRun()
        {
            var scene = EditorSceneManager.LoadSceneInPlayMode("Assets/Scenes/SurvivalArena.unity",
                new LoadSceneParameters(LoadSceneMode.Additive));
            yield return new WaitUntil(() => scene.isLoaded);
            try
            {
                var arena = scene.GetRootGameObjects().Single().GetComponent<MixedArena>();
                foreach (var end in new[] { RunEnd.Victory, RunEnd.Defeat, RunEnd.VoluntaryEnd })
                {
                    var old = arena.Run;
                    var hull = old.Lead.Motor.Snapshot.HullId;
                    var laser = new DefinitionId("equipment.weapon.laser");
                    var cannon = new DefinitionId("equipment.weapon.cannon");
                    Assert.That(old.Equipment.RequestCraft(System.Guid.NewGuid(), laser), Is.EqualTo(CraftResult.Crafted));
                    var draft = old.Loadouts.BeginDraft(hull);
                    Assert.That(old.Loadouts.Assign(draft, 0, old.Equipment.Stock.Single()), Is.True);
                    Assert.That(old.Loadouts.Apply(draft), Is.EqualTo(RefitAvailability.Available));
                    Assert.That(old.Command.SetGeneral(new FleetOrder(FleetOrderKind.AttackEnemies)), Is.True);
                    old.Command.Select(old.Lead.Id);
                    if (end == RunEnd.VoluntaryEnd)
                        Assert.That(old.EndRun(), Is.True);
                    else if (end == RunEnd.Defeat)
                    {
                        Assert.That(old.StartBattle(), Is.True);
                        Defeat(old, old.DreadnoughtUnit);
                        old.Combat.AdvanceStep();
                    }
                    else
                    {
                        for (int number = 1; number <= 20; number++)
                        {
                            Assert.That(old.StartBattle(), Is.True);
                            old.Combat.AdvanceStep();
                            foreach (var entry in old.Survival.Battle.Roster)
                            {
                                Assert.That(old.TryGetLiving(entry.Ship, out var enemy), Is.True);
                                FleetMountTests.Place(enemy,
                                    new Vector3((entry.Ordinal % 12 - 6) * 1500, (entry.Ordinal / 12 - 2) * 1500, 40_000));
                                Defeat(old, enemy);
                            }
                            old.Combat.AdvanceStep();
                        }
                        Assert.That(old.Survival.CompletedWaves, Is.EqualTo(20));
                        Assert.That(old.Equipment.Availability(cannon), Is.EqualTo(CraftAvailability.RunEnded));
                    }

                    Assert.That(old.Survival.End, Is.EqualTo(end));
                    Assert.That(old.Allows(RunAction.NewRun), Is.True);
                    arena.ResetLane(MixedLane.Survival);
                    var fresh = arena.Run;
                    Assert.That(fresh, Is.Not.SameAs(old));
                    Assert.That(fresh.Survival.Phase, Is.EqualTo(RunPhase.Preparation));
                    Assert.That(fresh.Survival.Wave.Number, Is.EqualTo(1));
                    Assert.That(fresh.Survival.Battle, Is.Null);
                    Assert.That(fresh.Survival.Summary, Is.Null);
                    Assert.That(fresh.Survival.Economy.Balance, Is.EqualTo(new System.Numerics.BigInteger(1000)));
                    Assert.That(fresh.AlliedShipCount, Is.EqualTo(1));
                    Assert.That(fresh.Equipment.Stock, Is.Empty);
                    Assert.That(fresh.Lead.Battery.Mounts.Single().Spec.Gun.Style, Is.EqualTo(ProjectileStyle.Autocannon));
                    Assert.That(fresh.Command.General, Is.Null);
                    Assert.That(fresh.Command.Selection, Is.Empty);
                    Assert.That(fresh.Shipyard.Upgraded, Is.False);
                }
            }
            finally
            {
                SceneManager.UnloadSceneAsync(scene);
            }
            yield return new WaitUntil(() => !scene.isLoaded);
        }

        private static void Defeat(MixedRun run, MixedRun.Participant ship)
        {
            var resources = ship.Motor.Snapshot.Resources;
            Assert.That(run.Combat.QueueDiagnosticHit(ship.Id, resources.Shield + 1f, 1e15f), Is.True);
        }

        private static void AdvanceUntil(MixedRun run, System.Func<bool> condition, int gameSeconds)
        {
            for (int i = 0; i < gameSeconds / Step && !condition(); i++)
                run.Combat.AdvanceStep();
            Assert.That(condition(), Is.True, $"Condition was not reached within {gameSeconds} game seconds.");
        }
    }
}
