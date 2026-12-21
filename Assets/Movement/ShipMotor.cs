using System;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Movement
{
    internal sealed class ShipMotor
    {
        private readonly ShipState state;
        private HullMotion motion;
        private bool settlingFlightLimit;
        private readonly FlightContactRelay flightContacts;
        public Rigidbody Body { get; }
        internal bool Stationary { get; }
        internal Collider HullCollider { get; }
        internal Bounds BroadphaseBounds => HullCollider.bounds;
        internal bool HasPhysicalContactDamage => motion.Flight == null;
        public ShipSnapshot Snapshot => state.Read();
        public Vector3 Acceleration { get; private set; }
        // Local acceleration from the last applied flight impulse, excluding contacts.
        internal Vector3 FlightThrust { get; private set; }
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
            ShipKinematics initial, Vector3? stationaryBox = null, ShipStats? effective = null,
            InstanceId restoredId = default)
        {
            state = ShipState.Create(ids, configuration, side, initial, effective, restoredId);
            motion = Snapshot.Stats.Motion ?? throw new ArgumentException("A motion profile is required.", nameof(configuration));

            hull.transform.SetPositionAndRotation(initial.Position, initial.Orientation);
            Stationary = stationaryBox.HasValue;
            if ((stationaryBox ?? motion.Flight?.Size) is Vector3 size)
            {
                var box = hull.AddComponent<BoxCollider>();
                box.size = size;
                HullCollider = box;
            }
            else
            {
                var capsule = hull.AddComponent<CapsuleCollider>();
                capsule.direction = 2;
                capsule.height = motion.LengthMetres;
                capsule.radius = motion.RadiusMetres;
                HullCollider = capsule;
            }

            Body = hull.AddComponent<Rigidbody>();
            Body.mass = motion.MassKilograms;
            Body.useGravity = false;
            Body.linearDamping = 0f;
            Body.angularDamping = 0f;
            Body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            if (motion.Flight != null)
            {
                Body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                Body.maxDepenetrationVelocity = motion.NominalSpeed;
                flightContacts = hull.AddComponent<FlightContactRelay>();
            }
            Body.maxLinearVelocity = float.MaxValue;
            Body.maxAngularVelocity = motion.MaxAngularSpeed;
            Body.linearVelocity = initial.LinearVelocity;
            Body.angularVelocity = initial.AngularVelocity;
            if (Stationary)
                Body.constraints = RigidbodyConstraints.FreezeAll;
        }

        public void ApplyForces(float seconds)
        {
            FlightThrust=Vector3.zero;
            if (Stationary)
                return;
            if (motion.Flight is HullFlightProfile flight)
                ApplyFlightThrust(flight, seconds);
            else
                ApplyLegacyThrust(seconds);

            var targetRate = Command.Heading is Quaternion heading && motion.Flight != null
                ? HeadingRate(heading, seconds)
                : Body.rotation * Command.Rotation * motion.MaxAngularSpeed;
            var acceleration = Vector3.ClampMagnitude((targetRate - Body.angularVelocity) / seconds,
                motion.AngularAcceleration);
            var principalAxes = Body.rotation * Body.inertiaTensorRotation;
            var principalAcceleration = Quaternion.Inverse(principalAxes) * acceleration;
            Body.AddTorque(principalAxes * Vector3.Scale(Body.inertiaTensor, principalAcceleration), ForceMode.Force);
        }

        internal void UpdateFlightMotion(HullMotion effective)
        {
            motion = effective;
            if (Stationary || motion.Flight == null)
                return;
            settlingFlightLimit = SpeedFraction(motion.Flight, Body.linearVelocity).sqrMagnitude > 1.000002f;
            Body.maxDepenetrationVelocity = motion.NominalSpeed;
            Body.maxAngularVelocity = Mathf.Max(motion.MaxAngularSpeed, Body.angularVelocity.magnitude);
        }

        private void ApplyLegacyThrust(float seconds)
        {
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
        }

        private void ApplyFlightThrust(HullFlightProfile flight, float seconds)
        {
            var velocity = Body.linearVelocity;
            if (Command.Brake)
            {
                var impulse = Vector3.ClampMagnitude(-velocity, flight.ForwardAcceleration * flight.BrakeRatio * seconds);
                FlightThrust=Quaternion.Inverse(Body.rotation)*impulse/seconds;
                Body.AddForce(impulse * (Body.mass / seconds), ForceMode.Force);
                return;
            }

            var rotation = Body.rotation;
            var axes = Command.Translation;
            var speedLimits = new Vector3(flight.LateralSpeed, flight.LateralSpeed,
                axes.z < 0f ? flight.ReverseSpeed : flight.ForwardSpeed);
            var delta = Vector3.Scale(axes, speedLimits) - Quaternion.Inverse(rotation) * velocity;
            float lateralStep = flight.ForwardAcceleration * flight.LateralRatio * seconds;
            float longitudinalStep = flight.ForwardAcceleration * seconds * (delta.z < 0f ? flight.ReverseRatio : 1f);
            var normalizedDelta = new Vector3(delta.x / lateralStep, delta.y / lateralStep, delta.z / longitudinalStep);
            var applied=delta / Mathf.Max(1f, normalizedDelta.magnitude);
            FlightThrust=applied/seconds;
            Body.AddForce(rotation * applied *
                (Body.mass / seconds), ForceMode.Force);
        }

        private Vector3 HeadingRate(Quaternion heading, float seconds)
        {
            Quaternion error = heading * Quaternion.Inverse(Body.rotation);
            var axis = new Vector3(error.x, error.y, error.z);
            if (error.w < 0f)
                axis = -axis;
            float sine = axis.magnitude;
            if (sine < 0.000005f)
                return Vector3.zero;

            float angle = 2f * Mathf.Atan2(sine, Mathf.Abs(error.w));
            float stepRate = motion.AngularAcceleration * seconds;
            // Invert the sum dt * (rate + (rate - stepRate) + ...) used during braking.
            float steps = Mathf.Max(1f, Mathf.Ceil((Mathf.Sqrt(1f + 8f * angle / (seconds * stepRate)) - 1f) * 0.5f));
            float rate = angle / (seconds * steps) + stepRate * (steps - 1f) * 0.5f;
            return axis * (Mathf.Min(rate, motion.MaxAngularSpeed) / sine);
        }

        public void CaptureAfterStep(float seconds)
        {
            var velocity = Body.linearVelocity;
            if (motion.Flight is HullFlightProfile flight)
            {
                if (!flightContacts.Touched && !Stationary)
                {
                    // Rotation also rotates the local speed envelope. Preserve the direction of travel.
                    var fraction = SpeedFraction(flight, velocity);
                    if (fraction.sqrMagnitude <= 1.000002f)
                        settlingFlightLimit = false;
                    else if (!settlingFlightLimit)
                        Body.linearVelocity = velocity /= fraction.magnitude;
                    if (Body.maxAngularVelocity > motion.MaxAngularSpeed &&
                        Body.angularVelocity.sqrMagnitude <= motion.MaxAngularSpeed * motion.MaxAngularSpeed)
                        Body.maxAngularVelocity = motion.MaxAngularSpeed;
                }
                flightContacts.Touched = false;
            }
            Acceleration = (velocity - Snapshot.Kinematics.LinearVelocity) / seconds;
            state.SetKinematics(new ShipKinematics(Body.position, Body.rotation, velocity, Body.angularVelocity));
        }

        private Vector3 SpeedFraction(HullFlightProfile flight, Vector3 velocity)
        {
            var local = Quaternion.Inverse(Body.rotation) * velocity;
            float longitudinal = local.z < 0f ? flight.ReverseSpeed : flight.ForwardSpeed;
            return new Vector3(local.x / flight.LateralSpeed, local.y / flight.LateralSpeed, local.z / longitudinal);
        }
    }
}
