using System;

namespace FleetSurvival.Core
{
    /// <summary>Immutable Rigidbody profile. Units are kg, m, N, seconds and radians.</summary>
    public sealed record HullMotion
    {
        public float MassKilograms { get; }
        public float LengthMetres { get; }
        public float RadiusMetres { get; }
        public float NominalSpeed { get; }
        public float ForwardThrust { get; }
        public float ReverseThrust { get; }
        public float LateralThrust { get; }
        public float VerticalThrust { get; }
        public float BrakeThrust { get; }
        public float DragRate { get; }
        public float MaxAngularSpeed { get; }
        public float AngularAcceleration { get; }

        public HullMotion(float massKilograms, float lengthMetres, float radiusMetres, float nominalSpeed,
            float forwardThrust, float reverseThrust, float lateralThrust, float verticalThrust,
            float brakeFraction, float dragRate, float maxAngularSpeed, float angularAcceleration)
        {
            MassKilograms = Positive(massKilograms, nameof(massKilograms));
            RadiusMetres = Positive(radiusMetres, nameof(radiusMetres));
            LengthMetres = Positive(lengthMetres, nameof(lengthMetres));
            if (lengthMetres < 2f * radiusMetres)
                throw new ArgumentOutOfRangeException(nameof(lengthMetres), "The capsule must fit the hull length.");
            NominalSpeed = Positive(nominalSpeed, nameof(nominalSpeed));
            ForwardThrust = Positive(forwardThrust, nameof(forwardThrust));
            ReverseThrust = Positive(reverseThrust, nameof(reverseThrust));
            LateralThrust = Positive(lateralThrust, nameof(lateralThrust));
            VerticalThrust = Positive(verticalThrust, nameof(verticalThrust));
            if (!float.IsFinite(brakeFraction) || brakeFraction < 0f || brakeFraction > 1f)
                throw new ArgumentOutOfRangeException(nameof(brakeFraction));
            BrakeThrust = forwardThrust * brakeFraction;
            DragRate = Positive(dragRate, nameof(dragRate));
            MaxAngularSpeed = Positive(maxAngularSpeed, nameof(maxAngularSpeed));
            AngularAcceleration = Positive(angularAcceleration, nameof(angularAcceleration));
        }

        private static float Positive(float value, string parameterName)
        {
            if (!float.IsFinite(value) || value <= 0f)
                throw new ArgumentOutOfRangeException(parameterName);
            return value;
        }
    }
}
