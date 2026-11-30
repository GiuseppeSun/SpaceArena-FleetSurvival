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
    public sealed class FleetQolTests
    {
        private const double Step = MovementSimulation.StepSeconds;

        [TestCase(false, 180f, 27f, 21.5f, 75f, 2.25f, 5600f, 140f, 12000f)]
        [TestCase(true, 100f, 10f, 4f, 1000f, 30f, 63000f, 1575f, 120000f)]
        public void ShipProfileInMotionAndResources(bool heavy, float speed, float acceleration, float rpm,
            float shield, float shieldMegawatts, float weaponMegajoules, float weaponMegawatts, float hull)
        {
            using var movement = new MovementSimulation();
            var profile = heavy ? MixedShipProfile.LaserFrigate : MixedShipProfile.LaserFighter;
            var pose = new ShipKinematics(Vector3.zero, Quaternion.identity, Vector3.zero, Vector3.zero);
            var ship = movement.AddShip(profile.Configuration, pose);
            var stats = ship.Snapshot.Stats;
            Assert.That(stats.Motion.NominalSpeed, Is.EqualTo(speed));
            Assert.That(stats.Motion.MaxAngularSpeed * Mathf.Rad2Deg, Is.EqualTo(rpm * 6f).Within(1e-4f));
            Assert.That(stats.MaxShield, Is.EqualTo(shield));
            Assert.That(stats.ShieldRecoveryPerSecond, Is.EqualTo(shieldMegawatts).Within(1e-5f));
            Assert.That(stats.MaxWeaponEnergyJoules, Is.EqualTo(weaponMegajoules * 1_000_000f));
            Assert.That(stats.WeaponEnergyRecoveryPerSecond, Is.EqualTo(weaponMegawatts * 1_000_000f));
            Assert.That(ship.Snapshot.Resources.Hull, Is.EqualTo(hull));

            ship.Command = new MovementCommand(Vector3.forward, Vector3.zero);
            movement.AdvanceFrame(Step);
            Assert.That(ship.Acceleration.z, Is.EqualTo(acceleration).Within(0.001f));
            movement.AdvanceFrame(65d);
            Assert.That(ship.Snapshot.Kinematics.LinearVelocity.z, Is.EqualTo(speed).Within(0.25f));
            ship.Command = new MovementCommand(Vector3.zero, Vector3.up);
            movement.AdvanceFrame(2d);
            Assert.That(ship.Snapshot.Kinematics.AngularVelocity.magnitude * Mathf.Rad2Deg,
                Is.EqualTo(rpm * 6f).Within(0.05f));
        }

        [Test]
        public void LaserLaunchCadenceEnergyAndShieldRecoveryUseConsistentUnits()
        {
            using var run = new MixedRun(MixedLane.Autonomous);
            var lead = run.Lead;
            var opponentStart = run.EnemyFighter.Motor.Snapshot.Kinematics.Position;
            FleetMountTests.Place(run.EnemyFighter, lead.Motor.Snapshot.Kinematics.Position + Vector3.forward * 600f);
            Assert.That(run.SetControl(lead.Id, ShotOrigin.Manual), Is.True);
            run.SamplePilot(PilotButtons.Fire, PilotButtons.Fire, Vector2.zero, 1000f);
            run.Combat.AdvanceFrame(Step);

            var shot = run.Flights.At(0);
            Assert.That(shot.Source, Is.EqualTo(lead.Id));
            Assert.That(math.length(shot.Velocity), Is.EqualTo(550d).Within(1e-4));
            Assert.That((shot.Lifetime + Step) * math.length(shot.Velocity), Is.EqualTo(2300d).Within(1e-3));
            Assert.That(shot.Shield, Is.EqualTo(16f));
            Assert.That(shot.Hull, Is.EqualTo(2400f));
            Assert.That(run.Flights.Created, Is.EqualTo(2));
            Assert.That(lead.Motor.Snapshot.Resources.WeaponEnergyJoules,
                Is.EqualTo(5_600_000_000f - 2 * 320_000_000f + 2_800_000f).Within(512f));
            run.Combat.AdvanceFrame(19 * Step);
            Assert.That(FleetMountTests.SourceShots(run, lead).Count(), Is.EqualTo(2));
            run.Combat.AdvanceFrame(Step);
            Assert.That(FleetMountTests.SourceShots(run, lead).Count(), Is.EqualTo(4));
            Assert.That(lead.Motor.Snapshot.Resources.WeaponEnergyJoules,
                Is.EqualTo(5_600_000_000f - 4 * 320_000_000f + 21 * 2_800_000f).Within(512f));
            Assert.That(Laser.CostJoules / (Laser.IntervalMilliseconds * 0.001d) / 1_000_000d,
                Is.EqualTo(800d).Within(1e-6));
            Assert.That(60000 / Laser.IntervalMilliseconds, Is.EqualTo(150));

            run.SamplePilot(0, 0, Vector2.zero, 1000f);
            FleetMountTests.Place(run.EnemyFighter, opponentStart);
            Assert.That(run.Combat.QueueDiagnosticHit(lead.Id, shot.Shield, shot.Hull), Is.True);
            Assert.That(run.Combat.QueueDiagnosticHit(run.Frigate.Id, shot.Shield, shot.Hull), Is.True);
            run.Combat.AdvanceFrame(Step);
            Assert.That(lead.Motor.Snapshot.Resources.Shield, Is.EqualTo(59f));
            Assert.That(run.Frigate.Motor.Snapshot.Resources.Shield, Is.EqualTo(984f));
            run.Combat.AdvanceFrame(3d);
            Assert.That(lead.Motor.Snapshot.Resources.Shield, Is.EqualTo(59f));
            Assert.That(run.Frigate.Motor.Snapshot.Resources.Shield, Is.EqualTo(984f));
            run.Combat.AdvanceFrame(Step);
            Assert.That(lead.Motor.Snapshot.Resources.Shield, Is.EqualTo(59.045f).Within(1e-4f));
            Assert.That(run.Frigate.Motor.Snapshot.Resources.Shield, Is.EqualTo(984.6f).Within(1e-4f));
            run.Combat.AdvanceFrame(2d);
            Assert.That(run.Frigate.Motor.Snapshot.Resources.Shield, Is.EqualTo(1000f));
            Assert.That(lead.Motor.Snapshot.Resources.Shield, Is.EqualTo(63.545f).Within(1e-4f));
            run.Combat.AdvanceFrame(5.1d);
            Assert.That(lead.Motor.Snapshot.Resources.Shield, Is.EqualTo(75f));
            Assert.That(lead.Motor.Snapshot.Resources.WeaponEnergyJoules, Is.EqualTo(5_600_000_000f));
        }

        [UnityTest]
        public IEnumerator AutonomousSceneProjectsFleetAndRendersLaserWithoutChangingCombatState()
        {
            float timeScale = Time.timeScale;
            Scene scene = default;
            try
            {
                Time.timeScale = 0f;
                scene = EditorSceneManager.LoadSceneInPlayMode("Assets/Scenes/AutonomousFleetArena.unity",
                    new LoadSceneParameters(LoadSceneMode.Additive));
                yield return new WaitUntil(() => scene.isLoaded);
                var arena = scene.GetRootGameObjects().Single().GetComponent<MixedArena>();
                var run = arena.Run;
                var camera = arena.ActiveCamera;
                Assert.That(arena.ViewMode, Is.EqualTo(MixedView.Observer));
                Assert.That(arena.GetComponentsInChildren<MeshFilter>().Count(filter => filter.name == "Barrel"),
                    Is.EqualTo(70));
                Assert.That(camera.clearFlags, Is.EqualTo(CameraClearFlags.Skybox));
                Assert.That(camera.GetComponent<Skybox>().material.GetTexture("_Stars"), Is.TypeOf<Cubemap>());
                var host = arena.transform.Find("Laser tracers");
                var mesh = host.GetComponent<MeshFilter>().sharedMesh;
                var bounds = new Bounds(Vector3.zero, new Vector3(5f, 5f, 15f));
                foreach (var participant in run.Participants)
                    Assert.That(FleetHud.TryProject(camera, bounds, participant.Motor.Snapshot, out _), Is.True);
                var lead = run.Lead;
                var start = lead.Motor.Snapshot;
                Assert.That(FleetHud.TryProject(camera, bounds, start, out var distant), Is.True);
                var eyePosition = camera.transform.position;
                camera.transform.position = start.Kinematics.Position - camera.transform.forward * 45f;
                Assert.That(FleetHud.TryProject(camera, bounds, start, out var close), Is.True);
                Assert.That(close.width, Is.GreaterThan(distant.width));
                Assert.That(close.width, Is.LessThanOrEqualTo(180f));
                camera.transform.position = start.Kinematics.Position + camera.transform.forward * 45f;
                Assert.That(FleetHud.TryProject(camera, bounds, start, out _), Is.False);
                camera.transform.position = eyePosition;

                FleetMountTests.Place(run.EnemyFighter, start.Kinematics.Position + Vector3.forward * 600f);
                Assert.That(run.SetControl(lead.Id, ShotOrigin.Manual), Is.True);
                Assert.That(run.RequestShot(lead.Id), Is.True);
                arena.Advance(Step);
                var flight = run.Flights.At(0);
                var afterShot = lead.Motor.Snapshot;
                yield return null;
                Assert.That(mesh.GetIndexCount(0), Is.EqualTo(6));
                Assert.That(mesh.GetIndexCount(1), Is.EqualTo(12));
                arena.SetTrailsVisible(false);
                yield return null;
                Assert.That(host.gameObject.activeSelf, Is.False);
                Assert.That(run.Flights.At(0), Is.EqualTo(flight));
                Assert.That(lead.Motor.Snapshot, Is.EqualTo(afterShot));
                arena.SetTrailsVisible(true);
                yield return null;
                Assert.That(host.gameObject.activeSelf, Is.True);
                Assert.That(run.Flights.Created, Is.EqualTo(2));
                Assert.That(run.Flights.At(0), Is.EqualTo(flight));

                Assert.That(FleetHud.ResourceFractions(start), Is.EqualTo(Vector2.one));
                Assert.That(run.Combat.QueueDiagnosticHit(lead.Id, 15f, 0f), Is.True);
                arena.Advance(Step);
                Assert.That(FleetHud.ResourceFractions(lead.Motor.Snapshot).x, Is.EqualTo(0.8f).Within(1e-5f));
                Assert.That(run.Combat.QueueDiagnosticHit(lead.Id, 120f, 100f), Is.True);
                arena.Advance(Step);
                var fractions = FleetHud.ResourceFractions(lead.Motor.Snapshot);
                Assert.That(fractions.x, Is.Zero);
                Assert.That(fractions.y, Is.EqualTo(11950f / 12000f).Within(1e-5f));
                Assert.That(run.Combat.QueueDiagnosticHit(lead.Id, 0f, 12000f), Is.True);
                arena.Advance(Step);
                Assert.That(FleetHud.TryProject(camera, bounds, lead.Motor.Snapshot, out _), Is.False);

                var eye = camera.transform;
                run.Flights.Spawn(lead.Id, ShipSide.Player, ShotOrigin.Automatic,
                    (float3)(eye.position + eye.forward * 500f), default, (float3)(eye.right * 1560f),
                    1d, 0.68f, 72f, ProjectileStyle.Autocannon);
                yield return null;
                Assert.That(mesh.GetIndexCount(2), Is.EqualTo(3));
                Assert.That(mesh.GetIndexCount(4), Is.EqualTo(6));
                var materials = host.GetComponent<MeshRenderer>().sharedMaterials;
                Assert.That(materials[2].GetColor("_BaseColor"), Is.EqualTo(Color.white));
                Assert.That(materials[4].GetColor("_BaseColor"), Is.EqualTo(new Color(0.24f, 0.76f, 1f)));
            }
            finally
            {
                Time.timeScale = timeScale;
                if (scene.isLoaded)
                    SceneManager.UnloadSceneAsync(scene);
            }
        }
    }
}
