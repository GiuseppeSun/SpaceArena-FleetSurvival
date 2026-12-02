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
        public HullFlightProfile Flight { get; }

        public HullMotion(HullFlightProfile flight)
        {
            Flight = flight ?? throw new ArgumentNullException(nameof(flight));
            // Compress the design mass range while retaining its ordering and the 10 t reference.
            MassKilograms = MathF.Sqrt(flight.DesignMassKilograms) * 100f;
            LengthMetres = flight.Size.z;
            RadiusMetres = MathF.Max(flight.Size.x, flight.Size.y) * 0.5f;
            NominalSpeed = flight.ForwardSpeed;
            ForwardThrust = MassKilograms * flight.ForwardAcceleration;
            LateralThrust = VerticalThrust = ForwardThrust * flight.LateralRatio;
            ReverseThrust = ForwardThrust * flight.ReverseRatio;
            BrakeThrust = ForwardThrust * flight.BrakeRatio;
            MaxAngularSpeed = flight.MaxAngularSpeed;
            AngularAcceleration = MaxAngularSpeed / flight.AngularRiseTime;
        }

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
