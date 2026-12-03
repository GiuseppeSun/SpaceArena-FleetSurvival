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
        public float ForwardAcceleration => 0.9f * ForwardSpeed / TimeToNinetyPercent;
        public float MaxAngularSpeed => Mathf.PI / (TurnTime - AngularRiseTime);

        public HullFlightProfile(Vector3 size, float mass, float forward, float lateral, float reverse,
            float timeToNinetyPercent, float turnTime, float angularRiseTime, float lateralRatio,
            float reverseRatio, float brakeRatio)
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
        }
    }
}
