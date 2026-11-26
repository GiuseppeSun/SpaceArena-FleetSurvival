using UnityEngine;

namespace FleetSurvival.Movement
{
    internal readonly struct MovementCommand
    {
        public Vector3 Translation { get; }
        public Vector3 Rotation { get; }
        public bool Brake { get; }

        public MovementCommand(Vector3 translation, Vector3 rotation, bool brake = false)
        {
            Translation = Normalize(translation);
            Rotation = Normalize(rotation);
            Brake = brake;
        }

        private static Vector3 Normalize(Vector3 command)
        {
            return Vector3.ClampMagnitude(new Vector3(Axis(command.x), Axis(command.y), Axis(command.z)), 1f);
        }

        private static float Axis(float value) => float.IsFinite(value) ? Mathf.Clamp(value, -1f, 1f) : 0f;
    }
}
