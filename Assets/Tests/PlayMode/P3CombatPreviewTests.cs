using System;
using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using NUnit.Framework;
using UnityEngine;

namespace FleetSurvival.Tests
{
    public sealed class P3CombatPreviewTests
    {
        [TestCase(0, 12)]
        [TestCase(1, 11)]
        [TestCase(2, 8)]
        [TestCase(3, 12)]
        [TestCase(4, 2)]
        [TestCase(5, 12)]
        [TestCase(5, 50)]
        [TestCase(5, 100)]
        [TestCase(5, 200)]
        public void RecipesStartPausedWithExactPhysicalRosters(int recipe, int expected)
        {
            var draft = P3PreviewDraft.Scenario(recipe, expected);
            Assert.That(P3PreviewPlacement.TryPlan(draft, (float)ContinuousContact.Arena, out var initial, out var error), Is.True, error);
            Assert.That(initial.Count, Is.EqualTo(expected));
            Assert.That(P3PreviewPlacement.TryPlan(draft, (float)ContinuousContact.Arena, out var repeated, out error), Is.True, error);
            CollectionAssert.AreEqual(initial.Select(item => item.Pose.Position), repeated.Select(item => item.Pose.Position));
            using var battle = Create(draft);
            Assert.That(battle.Combat.Movement.StepNumber, Is.Zero);
            Assert.That(battle.Pilot.Paused, Is.True);
            Assert.That(battle.Initial.Sum(), Is.EqualTo(expected));
            CollectionAssert.AreEqual(initial.Select(item => item.Pose.Position), battle.Ships.Select(item => item.Motor.Snapshot.Kinematics.Position));
            var boxes = battle.Ships.Select(item => item.Motor.HullCollider.bounds).ToArray();
            for (int i = 0; i < boxes.Length; i++)
                for (int j = i + 1; j < boxes.Length; j++)
                    Assert.That(boxes[i].Intersects(boxes[j]), Is.False);
        }

        [Test]
        public void BothSidesCanUseEveryClassAndCopiesKeepIndependentKits()
        {
            var draft = new P3PreviewDraft();
            foreach (var side in new[] { ShipSide.Player, ShipSide.Enemy })
                for (int hull = 0; hull < 7; hull++)
                    draft.Add(side, (FleetHullClass)hull);
            var original = draft.Templates[0];
            var copy = draft.Add(ShipSide.Player, original.Hull.Class);
            copy.CopyKit(original);
            copy.Weapons[0][0] = null;
            Place(copy, "module.b9.test.shield", 0, 0);
            using var battle = Create(draft);
            var source = battle.Ships.Single(ship => ship.Template == original);
            var modified = battle.Ships.Single(ship => ship.Template == copy);
            var opponent = battle.Ships.Single(ship => ship.Template.Side == ShipSide.Enemy && ship.Template.Hull.Class == original.Hull.Class);
            Assert.That(source.Battery.Mounts[0].EquippedCount, Is.EqualTo(opponent.Battery.Mounts[0].EquippedCount));
            Assert.That(modified.Battery.Mounts[0].EquippedCount, Is.EqualTo(source.Battery.Mounts[0].EquippedCount - 1));
            Assert.That(modified.Motor.Snapshot.Stats.MaxShield, Is.GreaterThan(source.Motor.Snapshot.Stats.MaxShield));
            Assert.That(opponent.Motor.Snapshot.Stats.MaxShield, Is.EqualTo(source.Motor.Snapshot.Stats.MaxShield));
            var expectedFamilies = Enum.GetValues(typeof(P3WeaponFamily)).Cast<P3WeaponFamily>();
            CollectionAssert.AreEquivalent(expectedFamilies, SurvivalCatalog.Stock.P3Weapons.Models.Select(model => model.Family).Distinct());
        }

        [Test]
        public void InvalidCountGeometryAndKitFailWithoutPublishingBattle()
        {
            var draft = P3PreviewDraft.Scenario(4);
            var template = draft.Templates[0];
            template.Count = 0;
            Reject(draft);
            template.Count = 1;
            draft.Separation = 60000;
            Reject(draft);
            draft.Separation = 2600;
            Place(template, "module.b9.test.shield", template.Hull.Grid.x, 0);
            Reject(draft);
            template.Equipment.Clear();
            var incompatible = SurvivalCatalog.Stock.P3Weapons.Models.First(model => !P3WeaponModel.Fits(model.Calibre,
                template.Hull.Installations[0].Calibre));
            Assert.That(template.CanEquip(0, 0, incompatible), Is.False);
            Assert.That(template.CanEquip(0, template.Weapons[0].Length, incompatible), Is.False);
            template.Weapons[0][0] = incompatible;
            Reject(draft);
            template.Weapons[0][0] = null;
            var broken = draft.AddGroup(ShipSide.Player, "Проверка", Color.cyan);
            broken.Flagship = draft.Templates[1].Id;
            Reject(draft);
            broken.Flagship = default;
            using var battle = Create(draft);
            Assert.That(battle.Ships.Count, Is.EqualTo(2));
        }

        [Test]
        public void B9PreviewMatchesRuntimeAndStartedCarriersHaveFullEffectiveResources()
        {
            var draft = P3PreviewDraft.Scenario(4);
            draft.Remove(draft.Templates[0]);
            var template = draft.Add(ShipSide.Player, FleetHullClass.D);
            Place(template, "module.b9.test.shield", 0, 0);
            Place(template, "module.b9.test.coupler", 2, 0);
            Place(template, "module.b9.test.reserve", 3, 0);
            Assert.That(template.TryStats(out var stats, out var grid, out var error), Is.True, error);
            Assert.That(grid.Adjustments.Count, Is.Positive);
            using var battle = Create(draft);
            var ship = battle.Ships[0].Motor.Snapshot;
            Assert.That(ship.Stats.MaxShield, Is.EqualTo(stats.MaxShield));
            Assert.That(ship.Resources.Shield, Is.EqualTo(stats.MaxShield));
            Assert.That(ship.Resources.Hull, Is.EqualTo(stats.MaxHull));
            Assert.That(ship.P3WeaponEnergyMJ, Is.EqualTo(stats.P3Resources.MaxWeaponEnergyMJ));
            Assert.That(battle.Combat.CompleteP3Spawn(ship.Id), Is.False);
            Assert.That(battle.Combat.TrySetDiagnosticP3Shield(ship.Id, stats.MaxShield * 0.10f), Is.True);
            battle.Pilot.SetPaused(false);
            for (int i = 0; i < 10; i++) battle.Combat.AdvanceStep();
            Assert.That(battle.Ships[0].Motor.Snapshot.Stats.MaxShield, Is.GreaterThan(stats.MaxShield));
        }

        [TestCase(false, true, "Victory")]
        [TestCase(true, false, "Defeat")]
        [TestCase(true, true, "Draw")]
        [TestCase(false, false, "Stopped")]
        public void EndsAtOneAgreedTickAndKeepsDiagnosticDamageSeparate(bool player, bool enemy, string expected)
        {
            var draft = P3PreviewDraft.Scenario(4);
            using var battle = Create(draft);
            foreach (var ship in battle.Ships.Where(item => item.Template.Side == ShipSide.Player ? player : enemy))
            {
                var snapshot = ship.Motor.Snapshot;
                Assert.That(battle.Combat.QueueP3DiagnosticHit(snapshot.Id, snapshot.Stats.MaxShield * 2, snapshot.Stats.MaxHull * 2), Is.True);
                battle.RecordIntervention($"Потеря #{snapshot.Id.Value}");
            }
            if (player || enemy)
            {
                battle.Pilot.SetPaused(false);
                battle.Combat.AdvanceFrame(1.0);
            }
            else
                battle.Stop();
            Assert.That(battle.Result.ToString(), Is.EqualTo(expected));
            Assert.That(battle.EndTick, Is.EqualTo(player || enemy ? 1 : 0));
            Assert.That(battle.Pilot.Paused, Is.True);
            Assert.That(battle.Live, Is.EqualTo(new[] { player ? 0 : 1, enemy ? 0 : 1 }));
            Assert.That(battle.Hits, Is.EqualTo(new[] { 0, 0 }));
            Assert.That(battle.Interventions.Count, Is.EqualTo((player ? 1 : 0) + (enemy ? 1 : 0)));
            using var fresh = Create(draft);
            Assert.That(fresh.Live, Is.EqualTo(new[] { 1, 1 }));
            Assert.That(fresh.Interventions, Is.Empty);
            Assert.That(fresh.Ships[0].Motor.Snapshot.Resources.Shield, Is.EqualTo(fresh.Ships[0].Motor.Snapshot.Stats.MaxShield));
        }

        [TestCase("TacticalObserver")]
        [TestCase("ShipFollow")]
        [TestCase("ManualFirstPerson")]
        public void SelectedFlagshipLossSkipsOtherLossesInTheSameTick(string cameraMode)
        {
            var mode = Enum.Parse<P3CameraMode>(cameraMode);
            var draft = P3PreviewDraft.Scenario(4);
            var ally = draft.Templates.First(template => template.Side == ShipSide.Player);
            ally.Count = 3;
            var group = draft.AddGroup(ShipSide.Player, "Выбор", Color.cyan);
            group.Flagship = ally.Id;
            ally.Group = group.Id;
            using var battle = Create(draft);
            var allies = battle.Ships.Where(ship => ship.Template.Side == ShipSide.Player).ToArray();
            var pilot = battle.Pilot;
            var first = allies[0].Id;
            var survivor = allies[2].Id;
            Assert.That(pilot.SelectedCarrier, Is.EqualTo(first));
            Assert.That(battle.Groups.Capture(battle.Groups.GroupOf(first)).Flagship, Is.EqualTo(first));
            if (mode == P3CameraMode.ShipFollow)
                Assert.That(pilot.Follow(first), Is.True);
            if (mode == P3CameraMode.ManualFirstPerson)
            {
                pilot.RequestPilot(first);
                Advance(battle);
            }
            Assert.That(pilot.Mode, Is.EqualTo(mode));
            Assert.That(battle.NextCarrier(first), Is.EqualTo(allies[1].Id));
            QueueLoss(battle, allies[0]);
            QueueLoss(battle, allies[1]);
            Advance(battle);

            Assert.That(pilot.Mode, Is.EqualTo(P3CameraMode.TacticalObserver));
            Assert.That(pilot.ObservedCarrier.IsValid || pilot.PilotedCarrier.IsValid || pilot.InputActive || pilot.Trigger,
                Is.False);
            Assert.That(pilot.SelectedCarrier, Is.EqualTo(survivor));
            Assert.That(battle.Groups.Capture(battle.Groups.GroupOf(survivor)).Leader, Is.EqualTo(survivor));
            Assert.That(pilot.Select(first) || pilot.Follow(first), Is.False);
            pilot.RequestPilot(first);
            Assert.That(battle.Ai.IssueOrder(first, new P3OrderRequest(P3OrderKind.AttackEnemies), P3OrderMode.Replace),
                Is.False);
            Assert.That(battle.CarrierName(first), Is.EqualTo("Нет цели"));
            Assert.That(battle.CarrierName(survivor), Is.EqualTo($"Союзник · {ally.Name} #{survivor.Value}"));
            Assert.That(pilot.Paused, Is.True);
            Advance(battle);
            Assert.That(pilot.PilotedCarrier.IsValid, Is.False);
            Assert.That(pilot.SelectedCarrier, Is.EqualTo(survivor));

            QueueLoss(battle, allies[2]);
            Advance(battle);
            Assert.That(battle.Result, Is.EqualTo(P3PreviewResult.Defeat));
            Assert.That(pilot.SelectedCarrier.IsValid, Is.False);
            using var fresh = Create(draft);
            Assert.That(fresh.Pilot.SelectedCarrier, Is.EqualTo(fresh.Ships[0].Id));
            Assert.That(fresh.CarrierName(fresh.Pilot.SelectedCarrier), Is.EqualTo($"Союзник · {ally.Name} #{fresh.Ships[0].Id.Value}"));
        }

        [Test]
        public void SameModelLabelsIdentifyBothSidesAndDistinctRuntimeIds()
        {
            var draft = new P3PreviewDraft();
            var ally = draft.Add(ShipSide.Player, FleetHullClass.F);
            ally.Count = 2;
            var enemy = draft.Add(ShipSide.Enemy, ally.Hull.Class);
            using var battle = Create(draft);
            var ids = battle.Ships.Select(ship => ship.Id).ToArray();
            Assert.That(battle.CarrierName(ids[0]), Is.EqualTo($"Союзник · {ally.Name} #{ids[0].Value}"));
            Assert.That(battle.CarrierName(ids[1]), Is.EqualTo($"Союзник · {ally.Name} #{ids[1].Value}"));
            Assert.That(battle.CarrierName(ids[2]), Is.EqualTo($"Противник · {enemy.Name} #{ids[2].Value}"));
            Assert.That(battle.CarrierName(default), Is.EqualTo("Нет цели"));
        }

        private static void QueueLoss(P3PreviewBattle battle, P3PreviewShip ship)
        {
            var stats = ship.Motor.Snapshot.Stats;
            Assert.That(battle.Combat.QueueP3DiagnosticHit(ship.Id, stats.MaxShield * 2, stats.MaxHull * 2), Is.True);
        }

        private static void Advance(P3PreviewBattle battle)
        {
            battle.Combat.Movement.Paused = false;
            battle.Combat.AdvanceStep();
            battle.Pilot.SetPaused(true);
        }

        private static P3PreviewBattle Create(P3PreviewDraft draft)
        {
            Assert.That(P3PreviewBattle.TryCreate(draft, out var battle, out var error), Is.True, error);
            return battle;
        }

        private static void Reject(P3PreviewDraft draft)
        {
            Assert.That(P3PreviewBattle.TryCreate(draft, out var battle, out var error), Is.False);
            Assert.That(battle, Is.Null);
            Assert.That(error, Is.Not.Null.And.Not.Empty);
        }

        private static void Place(P3PreviewTemplate template, string module, int x, int y) =>
            template.Equipment.Add(new P3EquipmentPlacement(default, SurvivalCatalog.Stock.EquipmentModules.Find(new DefinitionId(module)),
                new Vector2Int(x, y), 0));
    }
}
