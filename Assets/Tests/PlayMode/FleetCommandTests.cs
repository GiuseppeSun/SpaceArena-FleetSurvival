using System.Collections;
using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using FleetSurvival.Presentation;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace FleetSurvival.Tests
{
    public sealed class FleetCommandTests
    {
        private static readonly FleetOrder Defend = new(FleetOrderKind.DefendBase);
        private static readonly FleetOrder Attack = new(FleetOrderKind.AttackEnemies);
        private static readonly FleetOrder Rally = new(FleetOrderKind.RetreatToBase);

        [UnityTest]
        public IEnumerator ShiftClickAndShiftBoxUseTheObservedSelectionAndRightDragEnablesCamera()
        {
            var scene = EditorSceneManager.LoadSceneInPlayMode("Assets/Scenes/SurvivalArena.unity",
                new LoadSceneParameters(LoadSceneMode.Additive));
            yield return new WaitUntil(() => scene.isLoaded);
            try
            {
                var arena = scene.GetRootGameObjects().Single().GetComponent<MixedArena>();
                var run = arena.Run;
                var camera = arena.ActiveCamera;

                var first = new Vector2(Screen.width * 0.45f, Screen.height * 0.54f);
                var second = new Vector2(Screen.width * 0.60f, first.y);
                var third = new Vector2(Screen.width * 0.74f, first.y);
                Place(run.Lead, first);
                var hull = run.Lead.Motor.Snapshot.HullId;
                var exit = new Shipyard.LineData(hull.Value, 0, 1, 0);
                Assert.That(run.TryLaunch(exit, hull), Is.True);
                Place(Allies(run).Last(), second);
                Assert.That(run.TryLaunch(exit, hull), Is.True);
                Place(Allies(run).Last(), third);
                arena.Advance(0d);

                var ships = Allies(run).ToArray();
                Click(first);
                Assert.That(run.Command.Selection, Is.EquivalentTo(new[] { ships[0].Id }));
                Click(second, EventModifiers.Shift);
                Assert.That(run.Command.Selection, Is.EquivalentTo(new[] { ships[0].Id, ships[1].Id }));
                yield return new WaitForSecondsRealtime(0.35f);
                Click(second, EventModifiers.Shift);
                Assert.That(run.Command.Selection, Is.EquivalentTo(new[] { ships[0].Id }));
                var topLeft = third - new Vector2(22, 22);
                var bottomRight = third + new Vector2(22, 22);
                Send(EventType.MouseDown, topLeft, EventModifiers.Shift);
                Send(EventType.MouseDrag, bottomRight, EventModifiers.Shift);
                Send(EventType.MouseUp, bottomRight, EventModifiers.Shift);
                Assert.That(run.Command.Selection, Is.EquivalentTo(new[] { ships[0].Id, ships[2].Id }));

                Send(EventType.MouseDown, first, button: 1);
                Assert.That(arena.Observer.AllowRotation(), Is.False);
                Send(EventType.MouseDrag, first + new Vector2(35, 0), button: 1);
                Assert.That(arena.Observer.AllowRotation(), Is.True);
                var before = camera.transform.rotation;
                arena.Observer.Step(0.02f, new ObserverCommand { Look = new Vector2(35, 0) });
                Assert.That(Quaternion.Angle(before, camera.transform.rotation), Is.GreaterThan(0.1f));
                Send(EventType.MouseUp, first + new Vector2(35, 0), button: 1);
                Assert.That(arena.Observer.AllowRotation(), Is.False);
                Assert.That(run.Command.Selection, Is.EquivalentTo(new[] { ships[0].Id, ships[2].Id }));

                void Place(MixedRun.Participant ship, Vector2 gui) => FleetMountTests.Place(ship,
                    camera.ScreenToWorldPoint(new Vector3(gui.x, Screen.height - gui.y, 2500)));

                void Click(Vector2 position, EventModifiers modifiers = EventModifiers.None)
                {
                    Send(EventType.MouseDown, position, modifiers);
                    Send(EventType.MouseUp, position, modifiers);
                }

                void Send(EventType type, Vector2 position, EventModifiers modifiers = EventModifiers.None, int button = 0)
                {
                    arena.ReadCommandPointer(type, button, position, (modifiers & EventModifiers.Shift) != 0);
                }
            }
            finally
            {
                SceneManager.UnloadSceneAsync(scene);
            }
            yield return new WaitUntil(() => !scene.isLoaded);
        }

        [Test]
        public void SelectionRemainsIndependentAndNeverInheritsLaunchSlots()
        {
            using var run = NewRun(2);
            var command = run.Command;
            var fighters = Allies(run);
            var lead = run.Lead.Id;
            command.Select(lead);
            Assert.That(command.Selection, Is.EquivalentTo(new[] { lead }));
            command.Select(run.BaseId);
            Assert.That(command.Selection, Is.Empty);
            command.SelectClass(lead, false);
            Assert.That(command.Selection, Is.EquivalentTo(fighters.Select(ship => ship.Id)));
            command.Select(lead, true);
            command.Select(run.BaseId, true);
            Assert.That(command.Selection, Has.Count.EqualTo(2));
            command.SelectWhere(ship => ship.Id == lead, true);
            command.SelectWhere(ship => ship.Id == lead, true);
            Assert.That(command.Selection, Has.Count.EqualTo(3));
            command.SelectWhere(null, false);
            Assert.That(command.Selection, Has.Count.EqualTo(3));
            Assert.That(run.SetControl(lead, ShotOrigin.Manual), Is.True);
            Assert.That(command.Selection, Has.Count.EqualTo(3));
            Assert.That(command.SetIndividual(command.Selection, Attack), Is.EqualTo(3));
            Assert.That(command.SetGeneral(Rally), Is.True);
            Assert.That(command.SetGeneral(Defend), Is.True);
            Assert.That(command.Assigned(lead), Is.EqualTo(Attack));

            foreach (var ship in fighters)
                Kill(run, ship.Id);
            run.Combat.AdvanceStep();
            Assert.That(command.Selection, Is.Empty);
            Assert.That(command.Individual(lead), Is.Null);
            Assert.That(run.Piloted, Is.Null);
            Assert.That(command.General, Is.EqualTo(Defend));
            var hull = fighters[0].Motor.Snapshot.HullId;
            Assert.That(run.TryLaunch(new Shipyard.LineData(hull.Value, 0, 1, 0), hull), Is.True);
            var replacement = Allies(run).Single();
            Assert.That(replacement.Id, Is.Not.EqualTo(lead));
            Assert.That(command.Individual(replacement.Id), Is.Null);
            Assert.That(command.Selection, Is.Empty);
            Assert.That(command.SetGeneral(Rally), Is.True);
            run.Combat.AdvanceStep();
            Assert.That(replacement.Launch, Is.Not.Null);
            Assert.That(replacement.Ai.Order, Is.Null);
            for (int i = 0; i < 600 && replacement.Launch.HasValue; i++)
                run.Combat.AdvanceStep();
            Assert.That(replacement.Launch, Is.Null);
            Assert.That(replacement.Ai.Order, Is.EqualTo(Rally));
        }

        [Test]
        public void ExplicitTargetsBypassSoftLimitsAndExpireOnlyOnRemoval()
        {
            using var run = NewRun(6);
            var command = run.Command;
            var fighters = Allies(run);
            Assert.That(run.StartBattle(), Is.True);
            run.Combat.AdvanceStep();
            var enemies = run.Survival.Battle.Roster.Select(entry =>
            {
                Assert.That(run.TryGetLiving(entry.Ship, out var ship), Is.True);
                return ship;
            }).ToArray();
            var first = enemies[0];
            var second = enemies[1];
            command.Select(first.Id);
            Assert.That(command.Selection, Is.Empty);
            Assert.That(run.SetControl(first.Id, ShotOrigin.Manual), Is.False);
            Assert.That(command.SetGeneral(Defend), Is.True);
            Assert.That(command.SetGeneral(new FleetOrder(FleetOrderKind.AttackTarget, run.BaseId)), Is.False);

            var direct = new FleetOrder(FleetOrderKind.AttackTarget, first.Id);
            var group = fighters.Select(ship => ship.Id).ToArray();
            Assert.That(command.SetIndividual(group, direct), Is.EqualTo(7));
            run.Combat.AdvanceStep();
            Assert.That(command.Individual(run.Lead.Id), Is.EqualTo(direct));
            Assert.That(run.Lead.Ai.Target.IsValid, Is.False);

            FleetMountTests.Place(first, new Vector3(0, 0, 40_000));
            FleetMountTests.Place(second, new Vector3(0, 0, 44_000));
            for (int i = 0; i < FleetCombatAi.TacticalTicks; i++)
                run.Combat.AdvanceStep();
            Assert.That(fighters.Select(ship => ship.Ai.Target), Is.All.EqualTo(first.Id));
            Assert.That(run.PrimaryAttackerCount(first.Id), Is.EqualTo(7));

            Assert.That(command.SetGeneral(direct), Is.True);
            Assert.That(command.SetIndividual(new[] { run.Lead.Id }, null), Is.EqualTo(1));
            Assert.That(command.Assigned(run.Lead.Id), Is.EqualTo(direct));
            Kill(run, first.Id);
            run.Combat.AdvanceStep();
            Assert.That(command.General, Is.Null);
            Assert.That(command.Individual(group[1]), Is.Null);
            Assert.That(command.SetIndividual(group, direct), Is.Zero);

            Assert.That(command.SetGeneral(Attack), Is.True);
            run.Combat.AdvanceStep();
            Assert.That(run.Lead.Ai.Target, Is.EqualTo(second.Id));
            var third = enemies[2];
            FleetMountTests.Place(third, new Vector3(500, 0, 42_000));
            Kill(run, second.Id);
            run.Combat.AdvanceStep();
            run.Combat.AdvanceStep();
            Assert.That(run.Lead.Ai.Target, Is.EqualTo(third.Id));
            foreach (var enemy in enemies.Skip(2))
            {
                FleetMountTests.Place(enemy, new Vector3(0, 0, 38_000 + enemy.Index * 500));
                Kill(run, enemy.Id);
            }
            run.Combat.AdvanceStep();
            Assert.That(run.Survival.Phase, Is.EqualTo(RunPhase.Preparation));
            Assert.That(command.General, Is.EqualTo(Attack));
            Assert.That(run.EndRun(), Is.True);
            Assert.That(command.SetGeneral(null), Is.False);
            Assert.That(command.SetIndividual(group, Rally), Is.Zero);
            Assert.That(run.SetControl(run.Lead.Id, ShotOrigin.Manual), Is.False);
            using var fresh = NewRun();
            Assert.That(fresh.Command.General, Is.Null);
            Assert.That(fresh.Command.Selection, Is.Empty);
            Assert.That(fresh.Piloted, Is.Null);
        }

        [Test]
        public void PausedManualAndProtectiveOverridesResumeTheLatestRallyOrder()
        {
            using var run = NewRun(1);
            var lead = run.Lead;
            var wing = Allies(run).Last();
            var command = run.Command;
            var group = new[] { lead.Id };
            FleetMountTests.Place(lead, new Vector3(5600f, 0f, 0f), Quaternion.LookRotation(Vector3.left));
            command.Select(lead.Id);
            run.Combat.Movement.Paused = true;
            var before = lead.Motor.Snapshot;
            Assert.That(command.SetIndividual(group, Defend), Is.EqualTo(1));
            Assert.That(command.SetGeneral(Attack), Is.True);
            Assert.That(run.SetControl(lead.Id, ShotOrigin.Manual), Is.True);
            Assert.That(run.SetControl(wing.Id, ShotOrigin.Manual), Is.True);
            Assert.That(run.Piloted, Is.SameAs(wing));
            Assert.That(command.Selection.Single(), Is.EqualTo(lead.Id));
            run.Combat.AdvanceFrame(1d);
            Assert.That(lead.Motor.Snapshot.Kinematics.Position, Is.EqualTo(before.Kinematics.Position));
            Assert.That(lead.Motor.Snapshot.Resources.Shield, Is.EqualTo(before.Resources.Shield));
            Assert.That(run.Flights.Count, Is.Zero);

            run.Combat.Movement.Paused = false;
            Assert.That(run.SetControl(lead.Id, ShotOrigin.Manual), Is.True);
            Assert.That(run.Combat.QueueDiagnosticHit(lead.Id, before.Stats.MaxShield, 0), Is.True);
            run.Combat.AdvanceFrame(0.06d);
            Assert.That(lead.Ai.Protecting, Is.False);
            Assert.That(command.Individual(lead.Id), Is.EqualTo(Defend));
            run.ReleasePilot();
            run.Combat.AdvanceStep();
            Assert.That(lead.Ai.Protecting, Is.True);
            Assert.That(command.SetIndividual(group, Rally), Is.EqualTo(1));
            Assert.That(command.SetGeneral(null), Is.True);
            run.Combat.AdvanceFrame(60d);
            Assert.That(lead.Ai.Protecting, Is.False);
            Assert.That(lead.Ai.Order, Is.EqualTo(Rally));
            Assert.That(lead.Motor.Snapshot.Kinematics.Position.magnitude, Is.LessThan(FleetCombatAi.RallyRadius));
            Assert.That(command.Individual(lead.Id), Is.EqualTo(Rally));
        }

        private static MixedRun NewRun(int extra = 0) => new(MixedLane.Survival, survivalSeed: 41,
            diagnosticAlliedFighters: Enumerable.Range(0, extra).Select(index =>
                new ShipKinematics(new Vector3(500 * (index + 1), 0, -3000), Quaternion.identity,
                    Vector3.zero, Vector3.zero)).ToArray());

        private static MixedRun.Participant[] Allies(MixedRun run) =>
            run.Participants.Where(FleetCommand.IsAlly).ToArray();

        private static void Kill(MixedRun run, InstanceId id) =>
            Assert.That(run.Combat.QueueDiagnosticHit(id, 1e12f, 1e12f), Is.True);
    }
}
