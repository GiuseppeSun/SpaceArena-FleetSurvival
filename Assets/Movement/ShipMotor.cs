using System;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Movement
{
    internal sealed class ShipMotor
    {
        private readonly ShipState state;
        private readonly HullMotion motion;
        public Rigidbody Body { get; }
        internal bool Stationary { get; }
        public ShipSnapshot Snapshot => state.Read();
        public Vector3 Acceleration { get; private set; }
        private MovementCommand command;
        internal ShipState State => state;
        public MovementCommand Command
        {
            get => IsAlive ? command : default;
            set
            {
                if (IsAlive)
                    command = value;
            }
        }

        private bool IsAlive => Snapshot.Resources.LifeStatus == ShipLifeStatus.Alive;

        public ShipMotor(GameObject hull, RunInstanceIds ids, ShipConfiguration configuration, ShipSide side,
            ShipKinematics initial, Vector3? stationaryBox = null, ShipStats? effective = null)
        {
            state = ShipState.Create(ids, configuration, side, initial, effective);
            motion = Snapshot.Stats.Motion ?? throw new ArgumentException("A motion profile is required.", nameof(configuration));

            hull.transform.SetPositionAndRotation(initial.Position, initial.Orientation);
            Stationary = stationaryBox.HasValue;
            if (stationaryBox is Vector3 size)
                hull.AddComponent<BoxCollider>().size = size;
            else
            {
                var capsule = hull.AddComponent<CapsuleCollider>();
                capsule.direction = 2;
                capsule.height = motion.LengthMetres;
                capsule.radius = motion.RadiusMetres;
            }

            Body = hull.AddComponent<Rigidbody>();
            Body.mass = motion.MassKilograms;
            Body.useGravity = false;
            Body.linearDamping = 0f;
            Body.angularDamping = 0f;
            Body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            Body.maxLinearVelocity = float.MaxValue;
            Body.maxAngularVelocity = motion.MaxAngularSpeed;
            Body.linearVelocity = initial.LinearVelocity;
            Body.angularVelocity = initial.AngularVelocity;
            if (Stationary)
                Body.constraints = RigidbodyConstraints.FreezeAll;
        }

        public void ApplyForces(float seconds)
        {
            if (Stationary)
                return;
            var velocity = Body.linearVelocity;
            var drag = -Body.mass * motion.DragRate * velocity;
            Vector3 thrust;
            if (Command.Brake)
            {
                // Drag contributes to the same stopping impulse.
                float remainingForce = Mathf.Max(0f, Body.mass * velocity.magnitude / seconds - drag.magnitude);
                var speed = velocity.magnitude;
                thrust = speed > 0f ? -(velocity / speed) * Mathf.Min(motion.BrakeThrust, remainingForce) : Vector3.zero;
            }
            else
            {
                var axes = Command.Translation;
                thrust = Body.rotation * new Vector3(axes.x * motion.LateralThrust, axes.y * motion.VerticalThrust,
                    axes.z * (axes.z < 0f ? motion.ReverseThrust : motion.ForwardThrust));
            }
            Body.AddForce(drag + thrust, ForceMode.Force);

            var targetRate = Body.rotation * Command.Rotation * motion.MaxAngularSpeed;
            var acceleration = Vector3.ClampMagnitude((targetRate - Body.angularVelocity) / seconds,
                motion.AngularAcceleration);
            var principalAxes = Body.rotation * Body.inertiaTensorRotation;
            var principalAcceleration = Quaternion.Inverse(principalAxes) * acceleration;
            Body.AddTorque(principalAxes * Vector3.Scale(Body.inertiaTensor, principalAcceleration), ForceMode.Force);
        }

        public void CaptureAfterStep(float seconds)
        {
            var velocity = Body.linearVelocity;
            Acceleration = (velocity - Snapshot.Kinematics.LinearVelocity) / seconds;
            state.SetKinematics(new ShipKinematics(Body.position, Body.rotation, velocity, Body.angularVelocity));
        }
    }
}
