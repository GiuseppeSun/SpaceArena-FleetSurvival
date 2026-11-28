using System;
using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using NUnit.Framework;
using UnityEngine;

namespace FleetSurvival.Tests
{
    public sealed class EquipmentLoadoutTests
    {
        private static DefinitionId Fighter => MixedShipProfile.LaserFighter.Configuration.Hull.Id;
        private static DefinitionId Frigate => MixedShipProfile.LaserFrigate.Configuration.Hull.Id;
        private static readonly DefinitionId Auto = new("equipment.weapon.autocannon");
        private static readonly DefinitionId LaserId = new("equipment.weapon.laser");
        private static readonly DefinitionId CannonId = new("equipment.weapon.cannon");
        private static readonly DefinitionId Damage = new("equipment.module.weapon-amplifier");
        private static readonly DefinitionId Shield = new("equipment.module.shield-amplifier");

        [Test]
        public void LayoutsAcceptEveryWeaponAndSupportEmptyPresets()
        {
            using var run = new MixedRun(MixedLane.Survival, survivalSeed: 41);
            var loadouts = run.Loadouts;
            var fighter = loadouts.ReadConfirmed(Fighter);
            Assert.That((fighter.Layout.Width, fighter.Layout.Height, fighter.Layout.Weapons.Count), Is.EqualTo((3, 3, 1)));
            Assert.That(fighter.Items.Count(item => item != null), Is.EqualTo(1));
            Assert.That(fighter.Items[0], Is.SameAs(run.Equipment.StarterWeapon));
            Assert.That(loadouts.ReadConfirmed(Frigate), Is.Null);
            Assert.That(loadouts.BeginDraft(Dreadnought.Configuration.Hull.Id), Is.Null);
            Fund(run);
            UnlockFrigate(run);
            var frigate = loadouts.ReadConfirmed(Frigate);
            var layout = frigate.Layout;
            Assert.That((layout.Width, layout.Height, layout.Weapons.Count), Is.EqualTo((5, 5, 8)));
            Assert.That(frigate.Items, Is.All.Null);
            Assert.That(layout.Weapons.Select(slot => slot.Mount.Pivot), Is.EquivalentTo(FleetMounts.MixedHeavy.Select(m => m.Pivot)));
            Assert.That(layout.Weapons.GroupBy(slot => slot.Installation).Select(group => group.Count()),
                Is.EqualTo(new[] { 2, 2, 2, 1, 1 }));
            Assert.That(layout.Weapons.Count(slot => slot.Mount.Traverse == WeaponTraverse.Gimbal), Is.EqualTo(2));
            foreach (var definition in run.Equipment.Catalog)
            foreach (var preset in new[] { fighter, frigate })
            for (int i = 0; i < preset.Items.Count; i++)
                Assert.That(preset.Layout.Accepts(i, definition), Is.EqualTo(
                    definition.Weapon.HasValue == (i < preset.Layout.Weapons.Count)));

            var laser = Craft(run, LaserId);
            var cannon = Craft(run, CannonId);
            var draft = loadouts.BeginDraft(Frigate);
            Place(run, draft, 1, cannon);
            var secondOnly = draft.Preview.CreateBattery(24);
            Assert.That(secondOnly.InstallationCount, Is.EqualTo(1));
            Assert.That(secondOnly.Mounts[0].Spec.InstallationPivot, Is.EqualTo(layout.Weapons[0].Mount.Pivot));
            Place(run, draft, 0, laser);
            var turret = draft.Preview.CreateBattery(24);
            Assert.That(turret.InstallationCount, Is.EqualTo(1));
            Assert.That(turret.Mounts.Select(m => m.Spec.Gun.Style), Is.EqualTo(new[] { ProjectileStyle.Laser, ProjectileStyle.Cannon }));
            turret.Mounts[0].Track(0, new InstanceId(40), new Vector3(-0.2f, 0, 1).normalized, true);
            turret.Mounts[1].Track(0, new InstanceId(41), new Vector3(0.2f, 0, 1).normalized, true);
            Assert.That(turret.Mounts[0].LocalDirection.x, Is.LessThan(0));
            Assert.That(turret.Mounts[1].LocalDirection.x, Is.GreaterThan(0));

            var empty = loadouts.BeginDraft(Fighter);
            Place(run, empty, 0, null);
            Apply(run, empty);
            Assert.That(run.Lead.Battery.Mounts, Is.Empty);
            Assert.That(run.Lead.Rating.Firepower, Is.Zero);
            Assert.That(run.Lead.Ai.MainRange, Is.Zero);
            Assert.That(run.StartBattle(), Is.True);
            var lead = run.Lead.Motor.Snapshot;
            FleetMountTests.Place(run.Participants[SurvivalRun.FirstEnemy], lead.Kinematics.Position + Vector3.forward * 800);
            run.Combat.AdvanceStep();
            Assert.That(run.Lead.Ai.Target.IsValid, Is.False);
            Assert.That(run.Lead.Motor.Snapshot.Resources.WeaponEnergyJoules, Is.EqualTo(lead.Resources.WeaponEnergyJoules));
            for (int i = 0; i < run.Flights.Count; i++)
                Assert.That(run.Flights.At(i).Source, Is.Not.EqualTo(lead.Id));
        }

        [Test]
        public void AdditiveBonusesAndRatingUseTheSameResolvedValues()
        {
            using var run = new MixedRun(MixedLane.Survival);
            Fund(run);
            UnlockFrigate(run);
            var draft = run.Loadouts.BeginDraft(Fighter);
            for (int i = 1; i <= 8; i++)
                Place(run, draft, i, Craft(run, i <= 3 ? Damage : Shield));
            var preview = draft.Preview;
            var old = run.Lead.Motor.Snapshot.Stats;
            var gun = preview.GunAt(0).Value;
            Assert.That(gun.HullDamage, Is.EqualTo(115.2f).Within(0.0001f));
            Assert.That(gun.ShieldDamageMegajoules, Is.EqualTo(1.088f).Within(0.0001f));
            Assert.That((gun.Range, gun.Speed, gun.IntervalMilliseconds, gun.CostJoules, gun.Style),
                Is.EqualTo((Autocannon.Range, Autocannon.Speed, Autocannon.IntervalMilliseconds, Autocannon.CostJoules,
                    ProjectileStyle.Autocannon)));
            Assert.That((preview.Stats.MaxShield, preview.Stats.ShieldRecoveryPerSecond), Is.EqualTo((150f, 4.5f)));
            Assert.That((preview.Stats.MaxHull, preview.Stats.MaxWeaponEnergyJoules, preview.Stats.Motion),
                Is.EqualTo((old.MaxHull, old.MaxWeaponEnergyJoules, old.Motion)));
            Assert.That(preview.Rating.Actual, Is.EqualTo(150d).Within(0.0001d));
            Assert.That(run.Loadouts.Move(draft, 1, 9), Is.True);
            Assert.That(draft.Preview.Rating.Actual, Is.EqualTo(preview.Rating.Actual));
            Apply(run, draft);
            Assert.That(run.Lead.Motor.Snapshot.Stats, Is.EqualTo(preview.Stats));
            Assert.That(run.Lead.Battery.Mounts[0].Spec.Gun, Is.EqualTo(gun));
            Assert.That(run.Lead.Rating.Actual, Is.EqualTo(preview.Rating.Actual));
            Assert.That(run.Loadouts.Apply(draft), Is.EqualTo(RefitAvailability.StaleDraft));
            TestContext.WriteLine($"Fighter: BR {preview.Rating.Actual:R}, shield {preview.Stats.MaxShield:R}, " +
                $"recovery {preview.Stats.ShieldRecoveryPerSecond:R}, Autocannon {gun.HullDamage:R}/{gun.ShieldDamageMegajoules:R}");

            var maxFighter = run.Loadouts.BeginDraft(Fighter);
            for (int i = 1; i < maxFighter.Items.Count; i++)
                if (maxFighter.Items[i]?.Definition.Id != Damage)
                    Place(run, maxFighter, i, Craft(run, Damage));
            Assert.That(maxFighter.Preview.GunAt(0).Value.HullDamage, Is.EqualTo(201.6f).Within(0.0001f));
            var maxFrigate = run.Loadouts.BeginDraft(Frigate);
            Place(run, maxFrigate, 7, Craft(run, CannonId));
            for (int i = 8; i < maxFrigate.Items.Count; i++)
                Place(run, maxFrigate, i, Craft(run, Damage));
            Assert.That(maxFrigate.Preview.GunAt(7).Value.HullDamage, Is.EqualTo(17_820f));
            Assert.That(maxFrigate.Preview.Stats.MaxShield, Is.EqualTo(1000f));
            Assert.That(BattleRatingCalculator.Stock.NominalLight, Is.EqualTo(100d));
            Assert.That(BattleRatingCalculator.Stock.NominalHeavy, Is.EqualTo(7804.02d));
        }

        [Test]
        public void OwnershipCancelAndCommitAreAtomicAcrossPresetsAndAllies()
        {
            var pose = new ShipKinematics(new Vector3(300, 0, -3200), Quaternion.identity, Vector3.right, Vector3.zero);
            using var run = new MixedRun(MixedLane.Survival, diagnosticAlliedFighters: new[] { pose });
            using var other = new MixedRun(MixedLane.Survival);
            Fund(run);
            UnlockFrigate(run);
            var loadouts = run.Loadouts;
            var starter = run.Equipment.StarterWeapon;
            var module = Craft(run, Shield);
            var frigateDraft = loadouts.BeginDraft(Frigate);
            var draft = loadouts.BeginDraft(Fighter);
            var balance = run.Survival.Economy.Balance;
            Place(run, draft, 0, null);
            Assert.That(loadouts.Assign(frigateDraft, 0, starter), Is.False);
            Assert.That(loadouts.Assign(draft, 0, module), Is.False);
            Assert.That(loadouts.Assign(draft, 0, Craft(other, Auto)), Is.False);
            Assert.That(loadouts.Assign(draft, draft.Items.Count, module), Is.False);
            Place(run, draft, 1, module);
            Assert.That(loadouts.Assign(draft, 2, module), Is.False);
            Assert.That(starter.Location, Is.EqualTo(EquipmentLocation.Installed));
            Assert.That(run.Equipment.Stock.Single(), Is.SameAs(module));
            loadouts.Cancel(draft);
            Assert.That(run.Lead.Battery.Mounts.Length, Is.EqualTo(1));
            Assert.That(loadouts.Apply(draft), Is.EqualTo(RefitAvailability.StaleDraft));
            Assert.That(run.Survival.Economy.Balance, Is.EqualTo(balance));

            Place(run, frigateDraft, 8, module);
            var ally = run.Participants[SurvivalRun.FirstEnemy];
            var lead = run.Lead;
            var allyId = ally.Id;
            Assert.That(run.SetMoveOrder(ally.Id, new Vector3(200, 0, -4100)), Is.True);
            Assert.That(run.SetControl(lead.Id, ShotOrigin.Manual), Is.True);
            draft = loadouts.BeginDraft(Fighter);
            var stale = loadouts.BeginDraft(Fighter);
            Place(run, draft, 1, module);
            Place(run, stale, 0, null);
            Apply(run, draft);
            Assert.That(ally.Id, Is.EqualTo(allyId));
            Assert.That(ally.Motor.Snapshot.Kinematics, Is.EqualTo(pose));
            Assert.That(ally.Ai.Maneuver, Is.EqualTo(CombatManeuver.MoveOrder));
            Assert.That(run.Piloted, Is.SameAs(lead));
            Assert.That(ally.Rating.Actual, Is.EqualTo(lead.Rating.Actual));
            Assert.That(ally.Motor.Snapshot.Stats.MaxShield, Is.EqualTo(90f));
            Assert.That(run.Equipment.Stock, Is.Empty);
            Assert.That(loadouts.Apply(frigateDraft), Is.EqualTo(RefitAvailability.InvalidEquipment));
            Assert.That(loadouts.ReadConfirmed(Frigate).Items, Is.All.Null);
            Assert.That(loadouts.Apply(stale), Is.EqualTo(RefitAvailability.StaleDraft));
            Assert.That(module.Placement.Value.Position, Is.EqualTo(draft.Original.Layout.Placement(1).Position));
            Assert.That(run.Combat.QueueDiagnosticHit(ally.Id, 1e10f, 1e10f), Is.True);
            run.Combat.AdvanceStep();
            Assert.That(ally.Alive, Is.False);
            Assert.That(module.Location, Is.EqualTo(EquipmentLocation.Installed));
            Assert.That(starter.Location, Is.EqualTo(EquipmentLocation.Installed));

            draft = loadouts.BeginDraft(Fighter);
            Assert.That(loadouts.Move(draft, 1, 9), Is.True);
            Apply(run, draft);
            Assert.That(module.Placement.Value.Position, Is.EqualTo(draft.Original.Layout.Placement(9).Position));
            draft = loadouts.BeginDraft(Fighter);
            Place(run, draft, 9, null);
            Apply(run, draft);
            Assert.That(run.Equipment.Stock.Single(), Is.SameAs(module));
            Assert.That(module.Placement, Is.Null);
        }

        [Test]
        public void RefitKeepsResourcesRecoveryCooldownAndInFlightShot()
        {
            using var run = new MixedRun(MixedLane.Survival);
            Fund(run);
            var module = Craft(run, Shield);
            var laser = Craft(run, LaserId);
            var lead = run.Lead;
            var combat = run.Combat;
            var before = lead.Motor.Snapshot;
            var own = CombatContact.Observe(before, lead.Class);
            var target = new CombatContact(new InstanceId(900), ShipSide.Enemy, ShipContactClass.Small,
                own.Position + new Vector3(0, 1.25f, 500), Vector3.zero, 2.5f, 7.5f, true);
            lead.Battery.Track(0, before.Kinematics, own, target, new[] { target }, CombatTask.DefendArea,
                new Bounds(Vector3.zero, Vector3.one), ShotOrigin.Manual, true);
            lead.Battery.Resolve(combat, run.Flights, before, ShotOrigin.Manual, 0);
            Assert.That(run.Flights.Count, Is.EqualTo(1));
            var oldShot = run.Flights.At(0);
            int ready = lead.Battery.Mounts[0].NextShotStep;
            lead.Motor.State.SetResources(75f, 11900f, lead.Motor.Snapshot.Resources.WeaponEnergyJoules, ShipLifeStatus.Alive);
            Assert.That(combat.QueueDiagnosticHit(lead.Id, 35f, 0f), Is.True);
            combat.AdvanceStep();
            oldShot = run.Flights.At(0);
            var retained = lead.Motor.Snapshot.Resources;
            var delay = combat.ShieldDelayRemaining(lead.Id);
            var draft = run.Loadouts.BeginDraft(Fighter);
            Place(run, draft, 1, module);
            Apply(run, draft);
            Assert.That(lead.Motor.Snapshot.Resources, Is.EqualTo(retained));
            Assert.That(lead.Motor.Snapshot.Resources.Shield, Is.EqualTo(40f));
            Assert.That(lead.Motor.Snapshot.Stats.MaxShield, Is.EqualTo(90f));
            Assert.That(combat.ShieldDelayRemaining(lead.Id), Is.EqualTo(delay));
            Assert.That(lead.Battery.Mounts[0].NextShotStep, Is.EqualTo(ready));
            Assert.That(run.Flights.At(0), Is.EqualTo(oldShot));
            TestContext.WriteLine($"Resources at refit: shield {retained.Shield:R}/75 → {retained.Shield:R}/90; " +
                $"hull {retained.Hull:R}; energy {retained.WeaponEnergyJoules / Laser.JoulesPerMegajoule:R} MJ; delay {delay:R} s");

            draft = run.Loadouts.BeginDraft(Fighter);
            Place(run, draft, 0, laser);
            Apply(run, draft);
            int installedAt = combat.Movement.StepNumber;
            Assert.That(lead.Battery.Mounts[0].NextShotStep, Is.EqualTo(installedAt + 10));
            Assert.That(lead.Ai.MainRange, Is.EqualTo(Laser.Range));
            draft = run.Loadouts.BeginDraft(Fighter);
            Place(run, draft, 0, null);
            Apply(run, draft);
            combat.AdvanceStep();
            draft = run.Loadouts.BeginDraft(Fighter);
            Place(run, draft, 0, laser);
            Apply(run, draft);
            Assert.That(lead.Battery.Mounts[0].NextShotStep, Is.EqualTo(installedAt + 11));
            Assert.That((run.Flights.At(0).Id, run.Flights.At(0).Style, run.Flights.At(0).Hull, run.Flights.At(0).Shield),
                Is.EqualTo((oldShot.Id, oldShot.Style, oldShot.Hull, oldShot.Shield)));

            while (combat.Movement.StepNumber < 152)
                combat.AdvanceStep();
            Assert.That(lead.Motor.Snapshot.Resources.Shield, Is.EqualTo(40.054f).Within(0.0001f));
            while (combat.Movement.StepNumber < 900)
                combat.AdvanceStep();
            Assert.That(lead.Motor.Snapshot.Resources.Shield, Is.GreaterThan(75f));
            draft = run.Loadouts.BeginDraft(Fighter);
            Place(run, draft, 1, null);
            Apply(run, draft);
            Assert.That(lead.Motor.Snapshot.Resources.Shield, Is.EqualTo(75f));
            combat.AdvanceStep();
            Assert.That(lead.Motor.Snapshot.Resources.Shield, Is.EqualTo(75f));
        }

        [Test]
        public void ActivePauseAndTerminalRejectApplyButKeepConfirmedView()
        {
            using var run = new MixedRun(MixedLane.Survival, survivalSeed: 41);
            var item = Craft(run, LaserId);
            var loadouts = run.Loadouts;
            var original = loadouts.ReadConfirmed(Fighter);
            var draft = loadouts.BeginDraft(Fighter);
            Assert.That(run.StartBattle(), Is.True);
            Place(run, draft, 0, item);
            Assert.That(loadouts.Apply(draft), Is.EqualTo(RefitAvailability.ActiveBattle));
            run.Survival.Time.TogglePause(true);
            run.Combat.Movement.Paused = run.Survival.Time.Paused;
            Assert.That(run.Survival.Time.TacticalPause, Is.True);
            Assert.That(loadouts.Apply(draft), Is.EqualTo(RefitAvailability.ActiveBattle));
            Assert.That(run.EndRun(), Is.True);
            Assert.That(loadouts.Apply(draft), Is.EqualTo(RefitAvailability.RunEnded));
            Assert.That(loadouts.Assign(draft, 0, null), Is.False);
            Assert.That(loadouts.BeginDraft(Fighter), Is.Null);
            Assert.That(loadouts.ReadConfirmed(Fighter), Is.SameAs(original));
            Assert.That(run.Equipment.Stock.Single(), Is.SameAs(item));
            Assert.That(run.Equipment.Availability(Auto), Is.EqualTo(CraftAvailability.RunEnded));

            using var lost = new MixedRun(MixedLane.Survival);
            var dying = lost.Loadouts.BeginDraft(Fighter);
            Place(lost, dying, 0, null);
            RefitAvailability? availabilityAtDestruction = null;
            lost.Combat.Destroyed += _ => availabilityAtDestruction = lost.Loadouts.Apply(dying);
            Assert.That(lost.Combat.QueueDiagnosticHit(lost.BaseId, 1e10f, 1e10f), Is.True);
            lost.Combat.AdvanceStep();
            Assert.That(availabilityAtDestruction, Is.EqualTo(RefitAvailability.BaseDestroyed));
            Assert.That(lost.Equipment.StarterWeapon.Location, Is.EqualTo(EquipmentLocation.Installed));
        }

        [Test]
        public void NewRunCanFundCraftRefitRemoveAndUnlockBeforeNextBattle()
        {
            using var run = new MixedRun(MixedLane.Survival, survivalSeed: 41);
            Assert.That(run.Lead.Battery.Mounts.Single().Spec.Gun, Is.EqualTo(Autocannon.Mount));
            Assert.That(run.Equipment.Stock, Is.Empty);
            Assert.That(run.StartBattle(), Is.True);
            foreach (var enemy in run.Participants.Skip(SurvivalRun.FirstEnemy))
            {
                FleetMountTests.Place(enemy, enemy.Motor.Snapshot.Kinematics.Position.normalized * 49_000f);
                Assert.That(run.Combat.QueueDiagnosticHit(enemy.Id, 1e12f, 1e12f), Is.True);
            }
            run.Combat.AdvanceStep();
            Assert.That(run.Survival.Phase, Is.EqualTo(RunPhase.Preparation));
            Assert.That(run.Survival.Economy.Balance.ToString(), Is.EqualTo("40379"));

            var loadouts = run.Loadouts;
            var draft = loadouts.BeginDraft(Fighter);
            Place(run, draft, 0, Craft(run, CannonId));
            for (int i = 1; i <= 4; i++)
                Place(run, draft, i, Craft(run, i <= 2 ? Damage : Shield));
            var preview = draft.Preview;
            Assert.That(preview.Stats.MaxShield, Is.EqualTo(105f));
            Assert.That(preview.GunAt(0).Value.HullDamage, Is.EqualTo(4158f));
            Assert.That(preview.Rating.Actual, Is.GreaterThan(100d));
            Apply(run, draft);
            Assert.That(run.Lead.Motor.Snapshot.Stats, Is.EqualTo(preview.Stats));
            Assert.That(run.Lead.Rating.Actual, Is.EqualTo(preview.Rating.Actual));
            Assert.That(run.Lead.Ai.MainRange, Is.EqualTo(Cannon.Range));
            TestContext.WriteLine($"Battle funded 40379 scrap. Cannon BR {preview.Rating.Actual:R}; " +
                $"damage {preview.GunAt(0).Value.HullDamage:R}/{preview.GunAt(0).Value.ShieldDamageMegajoules:R}; " +
                $"shield {preview.Stats.MaxShield:R} at {preview.Stats.ShieldRecoveryPerSecond:R} MJ/s");

            draft = loadouts.BeginDraft(Fighter);
            for (int i = 0; i <= 4; i++)
                Place(run, draft, i, null);
            Apply(run, draft);
            Assert.That(run.Equipment.Stock.Count, Is.EqualTo(6));
            UnlockFrigate(run);
            Assert.That(loadouts.ReadConfirmed(Frigate).Items, Is.All.Null);
            Assert.That(run.Equipment.Stock.Count, Is.EqualTo(6));
            Assert.That(run.StartBattle(), Is.True);
            var enemyFighter = run.Participants[SurvivalRun.FirstEnemy];
            var enemyFrigate = run.Participants[SurvivalRun.FirstEnemy + SurvivalRun.LightEnemies];
            Assert.That(enemyFighter.Battery.Mounts.Single().Spec.Gun, Is.EqualTo(Autocannon.Mount));
            Assert.That(enemyFrigate.Battery.Mounts.Select(m => m.Spec), Is.EqualTo(FleetMounts.MixedHeavy));
            draft = loadouts.BeginDraft(Fighter);
            Place(run, draft, 0, run.Equipment.StarterWeapon);
            Assert.That(loadouts.Apply(draft), Is.EqualTo(RefitAvailability.ActiveBattle));
            Assert.That(run.Lead.Battery.Mounts, Is.Empty);
            Assert.That(run.Equipment.Stock.Count, Is.EqualTo(6));
        }

        private static void Fund(MixedRun run)
        {
            var enemy = new InstanceId(long.MaxValue);
            run.Survival.BattleStarted(new[] { (enemy, 200000d) });
            run.Survival.EnemyDestroyed(enemy, 200000d);
            run.Survival.CompleteStep(run.DreadnoughtUnit.Alive);
        }

        private static void UnlockFrigate(MixedRun run)
        {
            var command = Guid.NewGuid();
            Assert.That(run.FleetRights.RequestPurchase(command, Frigate, HullPurchaseKind.Unlock),
                Is.EqualTo(HullPurchaseResult.AwaitingConfirmation));
            Assert.That(run.FleetRights.ConfirmPurchase(command), Is.True);
        }

        private static EquipmentInstance Craft(MixedRun run, DefinitionId id)
        {
            Assert.That(run.Equipment.RequestCraft(Guid.NewGuid(), id), Is.EqualTo(CraftResult.Crafted));
            return run.Equipment.Stock.Last();
        }

        private static void Place(MixedRun run, EquipmentDraft draft, int slot, EquipmentInstance item) =>
            Assert.That(run.Loadouts.Assign(draft, slot, item), Is.True, $"Assign slot {slot}");

        private static void Apply(MixedRun run, EquipmentDraft draft) =>
            Assert.That(run.Loadouts.Apply(draft), Is.EqualTo(RefitAvailability.Available));
    }
}
