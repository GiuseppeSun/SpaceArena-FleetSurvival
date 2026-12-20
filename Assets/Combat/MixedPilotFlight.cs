using FleetSurvival.Core;
using FleetSurvival.Movement;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed class MixedPilotFlight
    {
        private const float SetpointRate = 175f;
        private const float MouseSensitivity = 4f;
        private const float DeadZone = 0.05f;
        private PilotButtons held;
        private PilotButtons pressed;
        private float setpoint;

        internal Vector2 VirtualStick { get; private set; }
        internal float Setpoint => setpoint;
        internal bool TriggerHeld => (held & PilotButtons.Fire) != 0;

        internal void Adopt(ShipSnapshot ship)
        {
            ClearInput();
            var pose = ship.Kinematics;
            setpoint = Vector3.Dot(pose.LinearVelocity, pose.Orientation * Vector3.forward);
        }

        internal void RestoreSetpoint(float value) => setpoint = value;

        internal void ClearInput()
        {
            held = pressed = 0;
            VirtualStick = Vector2.zero;
        }

        internal void Sample(PilotButtons current, PilotButtons edges, Vector2 mouseDelta, float screenHeight)
        {
            held = current;
            pressed |= edges & ~PilotButtons.Fire;
            VirtualStick = Vector2.ClampMagnitude(
                VirtualStick + mouseDelta * (MouseSensitivity / Mathf.Max(1f, screenHeight)), 1f);
        }

        internal MovementCommand Consume(HullMotion motion)
        {
            var buttons = ConsumeButtons();
            bool brake = (buttons & PilotButtons.Brake) != 0;
            float dragPerSpeed = motion.MassKilograms * motion.DragRate;
            if (brake)
                setpoint = Mathf.MoveTowards(setpoint, 0f, SetpointRate * MovementSimulation.FixedStep);
            else
            {
                float throttle = Axis(buttons, PilotButtons.Reverse, PilotButtons.Forward);
                setpoint = Mathf.Clamp(setpoint + throttle * SetpointRate * MovementSimulation.FixedStep,
                    -motion.ReverseThrust / dragPerSpeed, motion.NominalSpeed);
            }

            // Request the fraction of available thrust that balances the existing motor's drag at the setpoint.
            float longitudinal = setpoint * dragPerSpeed /
                (setpoint < 0f ? motion.ReverseThrust : motion.ForwardThrust);
            return Command(buttons, longitudinal, brake);
        }

        internal void ClampSetpoint(HullFlightProfile flight) =>
            setpoint = Mathf.Clamp(setpoint, -flight.ReverseSpeed, flight.ForwardSpeed);

        internal MovementCommand ConsumeFlight(HullFlightProfile flight)
        {
            var buttons = ConsumeButtons();
            bool brake = (buttons & PilotButtons.Brake) != 0;
            float change = Mathf.Min(SetpointRate, flight.ForwardSpeed * 0.5f) * MovementSimulation.FixedStep;
            ClampSetpoint(flight);
            if (brake)
                setpoint = Mathf.MoveTowards(setpoint, 0f, change);
            else
            {
                setpoint += Axis(buttons, PilotButtons.Reverse, PilotButtons.Forward) * change;
                ClampSetpoint(flight);
            }
            float longitudinal = brake ? 0f : setpoint / (setpoint < 0f ? flight.ReverseSpeed : flight.ForwardSpeed);
            return Command(buttons, longitudinal, brake);
        }

        private PilotButtons ConsumeButtons()
        {
            var buttons = held | pressed;
            pressed = 0;
            return buttons;
        }

        private MovementCommand Command(PilotButtons buttons, float longitudinal, bool brake)
        {
            var translation = new Vector3(Axis(buttons, PilotButtons.Left, PilotButtons.Right),
                Axis(buttons, PilotButtons.Down, PilotButtons.Up), longitudinal);

            float radius = VirtualStick.magnitude;
            float outside = Mathf.InverseLerp(DeadZone, 1f, radius);
            var turn = outside > 0f ? VirtualStick / radius * (outside * outside) : Vector2.zero;
            var rotation = new Vector3(-turn.y, turn.x, Axis(buttons, PilotButtons.RollRight, PilotButtons.RollLeft));
            return new MovementCommand(translation, rotation, brake);
        }

        private static float Axis(PilotButtons buttons, PilotButtons negative, PilotButtons positive) =>
            ((buttons & positive) != 0 ? 1f : 0f) - ((buttons & negative) != 0 ? 1f : 0f);
    }
}
