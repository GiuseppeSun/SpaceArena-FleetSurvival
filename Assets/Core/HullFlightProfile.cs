using System;
using UnityEngine;

namespace FleetSurvival.Core
{
    /// <summary>Catalog movement and collision geometry for the P3 hulls, in SI units.</summary>
    public sealed class HullFlightProfile
    {
        public Vector3 Size { get; }
        public float DesignMassKilograms { get; }
        public float ForwardSpeed { get; }
        public float LateralSpeed { get; }
        public float ReverseSpeed { get; }
        public float TimeToNinetyPercent { get; }
        public float TurnTime { get; }
        public float AngularRiseTime { get; }
        public float LateralRatio { get; }
        public float ReverseRatio { get; }
        public float BrakeRatio { get; }
        public float ForwardAcceleration { get; }
        public float MaxAngularSpeed { get; }

        public HullFlightProfile(Vector3 size, float mass, float forward, float lateral, float reverse,
            float timeToNinetyPercent, float turnTime, float angularRiseTime, float lateralRatio,
            float reverseRatio, float brakeRatio)
            : this(size, mass, forward, lateral, reverse, timeToNinetyPercent, turnTime, angularRiseTime,
                lateralRatio, reverseRatio, brakeRatio, 0.9f * forward / timeToNinetyPercent,
                Mathf.PI / (turnTime - angularRiseTime)) { }

        private HullFlightProfile(Vector3 size, float mass, float forward, float lateral, float reverse,
            float timeToNinetyPercent, float turnTime, float angularRiseTime, float lateralRatio,
            float reverseRatio, float brakeRatio, float acceleration, float angularSpeed)
        {
            Size = size;
            DesignMassKilograms = mass;
            ForwardSpeed = forward;
            LateralSpeed = lateral;
            ReverseSpeed = reverse;
            TimeToNinetyPercent = timeToNinetyPercent;
            TurnTime = turnTime;
            AngularRiseTime = angularRiseTime;
            LateralRatio = lateralRatio;
            ReverseRatio = reverseRatio;
            BrakeRatio = brakeRatio;
            ForwardAcceleration = acceleration;
            MaxAngularSpeed = angularSpeed;
        }

        internal HullFlightProfile WithDynamics(float forward, float lateral, float reverse, float acceleration, float turnRate) =>
            new(Size, DesignMassKilograms, forward, lateral, reverse, 0.9f * forward / acceleration,
                AngularRiseTime + Mathf.PI / turnRate, AngularRiseTime, LateralRatio, ReverseRatio, BrakeRatio,
                acceleration, turnRate);
    }
}
