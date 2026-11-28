using System;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal enum GunLane { Targets, Barrier, Miss }

    // Temporary test fixture for one fixed forward mount.
    internal static class DiagnosticGun
    {
        public const int IntervalTicks = 25;
        public const float Cost = 20f, Speed = 500f, ShieldDamage = 25f, HullDamage = 50f;
        public const double Lifetime = 0.6;
        public static readonly Vector3 Muzzle = new(0, 0, 8);
    }

    internal sealed class GunRun : IDisposable
    {
        internal readonly CombatRun Combat = new();
        internal readonly ProjectileRun Flights;
        internal readonly ShipMotor Shooter, Near, Far;
        internal readonly GunLane Lane;
        internal readonly Body Barrier;
        internal static readonly Vector3 BarrierCenter = new(0, 0, 44);
        internal static readonly Vector3 BarrierSize = new(100, 12, 4);
        private readonly ShipMotor[] ships;
        private readonly ShipSnapshot[] starts = new ShipSnapshot[3];
        private readonly Body[] bodies = new Body[4];
        private readonly Action spawn;
        private bool held, pressed;
        private int nextShot;
        internal Projectile LastLaunch { get; private set; }
        internal int Hits { get; private set; }
        internal int Blocks { get; private set; }
        internal int Expired { get; private set; }
        internal event Action FlightAdvanced;

        internal GunRun(GunLane lane, ShipKinematics? shooterPose = null)
        {
            Lane = lane;
            var profile = DiagnosticShipProfile.Create();
            var velocity = Vector3.right * 8f;
            ShipKinematics Pose(float x, float z) =>
                new(new Vector3(x, 0, z), Quaternion.identity, velocity, Vector3.zero);
            Shooter = Combat.AddShip(profile, shooterPose ?? Pose(0, 0), ShipSide.Player);
            float offset = lane == GunLane.Miss ? 25 : 0;
            Near = Combat.AddShip(profile, Pose(offset, 75), ShipSide.Enemy);
            Far = Combat.AddShip(profile, Pose(offset, 145), ShipSide.Enemy);
            ships = new[] { Shooter, Near, Far };
            var ids = Combat.Movement.RunIds;
            if (lane == GunLane.Barrier)
            {
                Combat.Movement.AddObstacle(BarrierCenter, BarrierSize);
                Barrier = Body.Box(ids.Issue(), (float3)(BarrierCenter - BarrierSize / 2),
                    (float3)(BarrierCenter + BarrierSize / 2));
            }
            // With one mount at most two shots overlap during the 0.60 s lifetime.
            Flights = new ProjectileRun(2, bodies.Length, ids, Algorithm.Grid, 128);
            spawn = Spawn;
            Combat.StepStarting += BeforeMovement;
            Combat.FlightPhase += ResolveFlights;
        }

        internal void SetTrigger(bool down, bool edge)
        {
            held = down;
            pressed |= edge && !Combat.Movement.Paused;
        }

        private void BeforeMovement(int step)
        {
            // A prescribed lateral manoeuvre keeps the diagnostic ships in view.
            float phase = (float)(step * MovementSimulation.StepSeconds * 0.4);
            foreach (var ship in ships)
            {
                var motion = ship.Snapshot.Stats.Motion;
                float force = motion.MassKilograms * (8f * Mathf.Cos(phase) * motion.DragRate - 3.2f * Mathf.Sin(phase));
                ship.Command = new MovementCommand(Vector3.right * (force / motion.LateralThrust), Vector3.zero);
            }
            for (int i = 0; i < ships.Length; i++)
                starts[i] = ships[i].Snapshot;
            bool requested = held || pressed;
            pressed = false;
            if (!requested || step < nextShot)
                return;
            var pose = starts[0].Kinematics;
            var muzzle = pose.Position + pose.Orientation * DiagnosticGun.Muzzle;
            if (muzzle.sqrMagnitude <= ContinuousContact.Arena * ContinuousContact.Arena &&
                Combat.TrySpend(starts[0].Id, DiagnosticGun.Cost, step, spawn))
                nextShot = step + DiagnosticGun.IntervalTicks;
        }

        private void Spawn()
        {
            var source = starts[0];
            var pose = source.Kinematics;
            Flights.Spawn(source.Id, source.Side, ShotOrigin.Manual,
                (float3)(pose.Position + pose.Orientation * DiagnosticGun.Muzzle), (float3)pose.LinearVelocity,
                (float3)(pose.Orientation * Vector3.forward * DiagnosticGun.Speed),
                DiagnosticGun.Lifetime, DiagnosticGun.ShieldDamage, DiagnosticGun.HullDamage);
            LastLaunch = Flights.At(Flights.Count - 1);
        }

        private void ResolveFlights()
        {
            int count = 0;
            for (int i = 0; i < ships.Length; i++)
                if (starts[i].Resources.LifeStatus == ShipLifeStatus.Alive)
                    bodies[count++] = Body.FromSnapshots(starts[i], ships[i].Snapshot);
            if (Lane == GunLane.Barrier)
                bodies[count++] = Barrier;
            Flights.Advance(bodies, count);
            for (int i = 0; i < Flights.EventCount; i++)
            {
                var end = Flights.Events[i];
                switch (end.Reason)
                {
                    case EndReason.Hit:
                        Combat.QueueHit(end.Target, end.Shot.Shield, end.Shot.Hull, end.Shot.Source, DamageCause.Projectile);
                        Hits++;
                        break;
                    case EndReason.Obstacle: Blocks++; break;
                    case EndReason.Lifetime: Expired++; break;
                }
            }
            FlightAdvanced?.Invoke();
        }

        public void Dispose() => Combat.Dispose();
    }
}
