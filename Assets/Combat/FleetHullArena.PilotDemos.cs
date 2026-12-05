using System;
using System.Collections;
using System.IO;
using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private string pilotEquipmentNote;
        private bool showPilotEvents = true;
        private int focusManualVolleys;

        private void StartPilotDemo(string scenario)
        {
            if (scenario is not ("flight" or "weapons" or "transitions" or "retreat" or "groups" or "focus" or "mixed"))
                scenario = "flight";
            diagnosticSeed = 41;
            bool combatDemo = scenario is "weapons" or "retreat" or "groups" or "mixed";
            var fixtures = new P3ManeuverFixture[combatDemo ? 10 : scenario == "focus" ? 8 : 7];
            for (int i = 0; i < 7; i++)
            {
                var position = new Vector3((i - 3) * 820, 0, i < 4 ? -950 : -2200);
                fixtures[i] = new P3ManeuverFixture((FleetHullClass)i, position);
            }
            if (combatDemo)
                for (int i = 0; i < 3; i++)
                    fixtures[i + 7] = new P3ManeuverFixture((FleetHullClass)(i + 2),
                        new Vector3((i - 2) * 1150, 0, 850), side: ShipSide.Enemy, yaw: 180);
            if (scenario == "focus")
                fixtures[7] = new P3ManeuverFixture(FleetHullClass.A, new Vector3(-2460, 0, 1800), side: ShipSide.Enemy, yaw: 180);

            ResetFleet(maneuvers: fixtures);
            showAi = showWeapons = showFire = showModules = showGuided = showBallistics = showEquipment = false;
            currentPilotDemo = scenario;
            showPilotEvents = true;
            pilotEquipmentNote = "";
            if (scenario is "weapons" or "mixed")
                ArmPilotWeapons();
            if (scenario == "mixed")
                EquipPilotModules();
            EnablePilot();
            if (scenario is "groups" or "retreat" or "mixed")
                OrganizePilotGroups();
            var first = ships[0].Motor.Snapshot;
            if (scenario == "retreat")
                run.TrySetDiagnosticP3Shield(first.Id, first.Stats.MaxShield * 0.1f);
            if (scenario == "focus")
            {
                var target = ships[7].Battery;
                foreach (var mount in target.Mounts)
                    for (int barrel = 0; barrel < mount.Definition.Barrels; barrel++)
                        weaponRun.Equip(mount, barrel, null);
                focusManualVolleys = 0;
                ships[0].Battery.VolleyFired += volley =>
                {
                    if (volley.Origin == ShotOrigin.Manual)
                    {
                        focusManualVolleys++;
                        Debug.Log($"FS-P3-C5 focus manualVolley tick={volley.Step}, count={focusManualVolleys}.");
                    }
                };
                pilot.SetPaused(true);
            }
            showPilotPanel = true;
            Debug.Log($"FS-P3-C5 {scenario} ready: seed={diagnosticSeed}, ships={ships.Count}, " +
                $"groups={weaponRun.Ai.FleetGroups.Count}, mode={pilot.Mode}, paused={pilot.Paused}.");
        }

        private void ArmPilotWeapons()
        {
            EquipPilotWeapon(0, "weapon.b8.test.beam.charged", InstallationKind.Gimbal);
            EquipPilotWeapon(1, "weapon.b8.test.burst", InstallationKind.Gimbal);
            EquipPilotWeapon(2, "weapon.b8.test.energy", InstallationKind.Gimbal);
            EquipPilotWeapon(2, "weapon.b8.test.beam.continuous", InstallationKind.Turret);
            EquipPilotWeapon(3, "weapon.b8.test.beam.pulse", InstallationKind.Gimbal);
            EquipPilotWeapon(3, "weapon.b6.test.missile", InstallationKind.Turret);
            EquipPilotWeapon(4, "weapon.b6.test.torpedo", InstallationKind.Turret);
            EquipPilotWeapon(5, "weapon.b8.test.sequential", InstallationKind.Turret);
            EquipPilotWeapon(9, "weapon.b6.test.missile", InstallationKind.Turret);
        }

        private void EquipPilotWeapon(int index, string id, InstallationKind kind)
        {
            var model = SurvivalCatalog.Stock.P3Weapons.Models.Single(item => item.Id.Value == id);
            var mount = ships[index].Battery.Mounts.FirstOrDefault(candidate => candidate.Definition.Kind == kind &&
                P3WeaponModel.Fits(model.Calibre, candidate.Definition.Calibre));
            if (mount == null || !weaponRun.EquipVolley(mount, model, model.BaseStats, mount.Definition.Barrels))
                throw new InvalidOperationException($"Could not equip {id} on {ships[index].Hull.Class} for C5.");
        }

        private void EquipPilotModules()
        {
            var engine = ships[3].Motor.Snapshot.Id;
            var equipment = weaponRun.Equipment;
            var reserve = new P3EquipmentPlacement(default, EquipmentModel("reserve"), new Vector2Int(3, 1), 0);
            if (!equipment.TryApplyDiagnostic(engine, new[] { reserve }, out var issue))
                throw new InvalidOperationException(issue);
            foreach (var (index, module) in new[] { (3, "repair"), (4, "pd.1x1") })
                if (!weaponRun.Modules.TryEquip(ships[index].Motor.Snapshot.Id, SurvivalCatalog.Stock.DiagnosticModules.Find(
                        new DefinitionId("module.b7.test." + module)), out _))
                    throw new InvalidOperationException($"Could not equip the C5 fixture with {module}.");
        }

        private void OrganizePilotGroups()
        {
            var groups = weaponRun.Ai.FleetGroups;
            activeGroup = groups.Create(ShipSide.Player, "Авангард", new Color32(101, 220, 201, 255));
            var escort = groups.Create(ShipSide.Player, "Эскорт", new Color32(245, 180, 95, 255));
            for (int i = 0; i < 6; i++)
            {
                var id = ships[i].Motor.Snapshot.Id;
                if (!groups.Add(i < 4 ? activeGroup : escort, id))
                    throw new InvalidOperationException("Could not assign a diagnostic pilot group member.");
            }
            groups.AssignFlagship(activeGroup, ships[0].Motor.Snapshot.Id);
            groupPreset = ships[1].Hull.Configuration.Hull.Id.Value;
            groups.SetDesired(activeGroup, new DefinitionId(groupPreset), 1);
            groups.IssueGroup(activeGroup, new P3OrderRequest(P3OrderKind.MoveTo, point: new Vector3(-800, 0, 1800)),
                P3OrderMode.Replace);
            groups.IssueGroup(activeGroup, new P3OrderRequest(P3OrderKind.AttackEnemies), P3OrderMode.Append);
            groups.IssueGroup(escort, new P3OrderRequest(P3OrderKind.AttackEnemies), P3OrderMode.Replace);
            groupReadyClass = (int)FleetHullClass.D;
            fleetScope = false;
            groupFeedback = "";
            orderKind = (int)P3OrderKind.MoveTo;
            orderX = "-900";
            orderY = "0";
            orderZ = "900";
        }

        private void TogglePilotDrive(InstanceId id)
        {
            var equipment = weaponRun.Equipment;
            var state = equipment.Read(id);
            if (state == null || !run.TryGetLivingP3Target(id, out _))
                return;
            var model = EquipmentModel("drive");
            var placements = state.Grid.Placements;
            var installed = placements.FirstOrDefault(item => item.Model == model);
            if (installed != null)
            {
                pilotEquipmentNote = equipment.Remove(id, installed.Id) ? "Двигательный блок снят" : "Снятие отклонено";
                return;
            }
            var draft = placements.ToList();
            draft.Add(new P3EquipmentPlacement(default, model, Vector2Int.zero, 0));
            if (equipment.TryApplyDiagnostic(id, draft, out pilotEquipmentNote))
                pilotEquipmentNote = "Двигательный блок установлен";
        }

        private IEnumerator RecordPilotVisuals(string path)
        {
            const int frames = 480;
            yield return null;
            if (!pilot.Focused)
                throw new InvalidOperationException("The C5 visual profile requires a focused Player window.");
            showPilotEvents = false;
            using var measurements = new P3PilotMeasurements(frames * 7);
            pilot.Measurements = measurements;
            pilot.SetPaused(false);
            var first = ships[0].Motor.Snapshot.Id;
            var last = ships[6].Motor.Snapshot.Id;
            for (int frame = 0; frame < frames; frame++)
            {
                if (frame == 0 || frame % 12 == 0)
                    pilot.RequestPilot(frame % 24 == 0 ? first : last);
                if (frame % 12 == 6)
                    pilot.ToggleManualView();
                yield return null;
            }
            var results = pilot.Measurements.Results();
            pilot.Measurements = null;
            File.WriteAllText(path, results);
            Application.Quit();
        }

        private IEnumerator VerifyPilotMixed()
        {
            yield return null;
            if (!pilot.Focused)
                throw new InvalidOperationException("The C5 integrated run requires a focused Player window.");
            pilot.SetPaused(false);

            var flag = ships[0];
            var wing = ships[1];
            var flagId = flag.Motor.Snapshot.Id;
            var wingId = wing.Motor.Snapshot.Id;
            var ai = weaponRun.Ai;
            var groups = ai.FleetGroups;
            int manualVolleys = 0;
            wing.Battery.VolleyFired += volley =>
            {
                if (volley.Origin == ShotOrigin.Manual)
                    manualVolleys++;
            };
            void Steps(int count)
            {
                for (int i = 0; i < count; i++)
                    run.AdvanceStep();
            }
            void Require(bool condition, string stage)
            {
                if (!condition)
                    throw new InvalidOperationException($"C5 mixed verification failed at {stage}, tick {run.Movement.StepNumber}.");
            }

            Require(pilot.Mode == P3CameraMode.TacticalObserver && !pilot.PilotedCarrier.IsValid, "tactical entry");
            var order = new P3OrderRequest(P3OrderKind.MoveTo, point: new Vector3(-800, 0, 1800));
            Require(groups.IssueGroup(activeGroup, order, P3OrderMode.Replace), "group order");
            Steps(10);
            var group = groups.Capture(activeGroup);
            long wingSlot = group.Slots.Single(slot => slot.Carrier == wingId).Id;
            long groupOrder = group.Orders[0].Id;
            var wingStart = wing.Motor.Snapshot.Kinematics;
            Require(weaponRun.Flights.Created > 0 && group.Leader == flagId, "autonomous battle");
            Select(1);
            FollowPilotSelection();
            Require(pilot.ObservedCarrier == wingId && !wing.Battery.Piloted, "observer follow");
            Require(ai.IssueOrder(wingId, new P3OrderRequest(P3OrderKind.MoveTo, point: new Vector3(-1500, 50, 900)),
                P3OrderMode.Replace), "individual order");
            pilot.RequestPilot(wingId);
            Steps(1);
            pilot.Sample(PilotButtons.Fire | PilotButtons.Right, 0, Vector2.zero, 900);
            for (int wait = 0; wait < 150 && manualVolleys == 0; wait++)
                Steps(1);
            if (manualVolleys == 0)
                Debug.Log("C5 mixed nose: " + string.Join(", ", wing.Battery.Mounts.Select(mount =>
                    $"{mount.Definition.Id} {mount.Phase(run.Movement.StepNumber)} {mount.AimStatus} {mount.LastAttempt}")));
            Require(wing.Battery.Piloted && manualVolleys > 0 &&
                (wing.Motor.Snapshot.Kinematics.Position - wingStart.Position).sqrMagnitude > 1, "manual move and fire");
            pilot.ToggleManualView();
            Require(pilot.Mode == P3CameraMode.ManualThirdPerson && pilot.PilotedCarrier == wingId, "third person");
            pilot.ToggleManualView();
            Require(pilot.Mode == P3CameraMode.ManualFirstPerson && pilot.PilotedCarrier == wingId, "first person");
            pilot.RequestRelease();
            Steps(1);
            Require(!wing.Battery.Piloted && ai.CaptureOrders(wingId).Value.Active.Source == P3OrderSource.Individual, "individual resume");
            ai.CancelOrders(wingId);
            Steps(5);
            Require(groups.Capture(activeGroup).Slots.Any(slot => slot.Carrier == wingId && slot.Id == wingSlot &&
                slot.Status is P3FormationStatus.Returning or P3FormationStatus.InLine), "formation resume");

            Select(0);
            pilot.RequestPilot(flagId);
            Steps(1);
            group = groups.Capture(activeGroup);
            Require(group.Flagship == flagId && group.Leader != flagId && group.Leader.IsValid, "acting leader");
            pilot.RequestRelease();
            Steps(1);
            Require(groups.Capture(activeGroup).Leader == flagId, "permanent leader restored");
            run.TrySetDiagnosticP3Shield(flagId, 0);
            Steps(6);
            Require(groups.Capture(activeGroup).Retreat && groups.Capture(activeGroup).Orders[0].Id == groupOrder, "group retreat");
            run.TrySetDiagnosticP3Shield(flagId, flag.Motor.Snapshot.Stats.MaxShield);
            Steps(6);
            Require(!groups.Capture(activeGroup).Retreat && groups.Capture(activeGroup).Orders[0].Id == groupOrder, "group order resumed");
            DiagnosticLoss(wing.Motor.Snapshot);
            Steps(1);
            group = groups.Capture(activeGroup);
            Require(group.Slots.Any(slot => slot.Id == wingSlot && slot.Reserved), "reserved casualty slot");
            SpawnGroupReinforcement(groups, group, new DefinitionId(groupPreset));
            pilot.SetPaused(false);
            Steps(30);
            bool refilled = groups.Capture(activeGroup).Slots.Any(slot => slot.Id == wingSlot && !slot.Reserved && slot.Carrier != wingId);
            Require(refilled && !pilot.PilotedCarrier.IsValid, "replenishment and combat continuation");
            Debug.Log($"FS-P3-C5 mixed verified: tick={run.Movement.StepNumber}, manualVolleys={manualVolleys}, slot={wingSlot}, refilled={refilled}.");
        }
    }
}
