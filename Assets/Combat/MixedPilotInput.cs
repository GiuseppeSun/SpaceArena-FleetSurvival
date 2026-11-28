using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace FleetSurvival.Combat
{
    [Flags]
    internal enum PilotButtons
    {
        Forward = 1 << 0, Reverse = 1 << 1,
        Left = 1 << 2, Right = 1 << 3,
        Down = 1 << 4, Up = 1 << 5,
        RollLeft = 1 << 6, RollRight = 1 << 7,
        Brake = 1 << 8, Fire = 1 << 9
    }

    internal sealed class MixedPilotInput : IDisposable
    {
        private readonly InputActionMap map = new("Pilot");
        private readonly (PilotButtons Button, InputAction Action)[] bindings;
        private readonly InputAction look;
        private PilotButtons blocked;

        internal bool Enabled => map.enabled;

        internal MixedPilotInput()
        {
            bindings = new[]
            {
                Bind(PilotButtons.Forward, "<Keyboard>/w"), Bind(PilotButtons.Reverse, "<Keyboard>/s"),
                Bind(PilotButtons.Left, "<Keyboard>/a"), Bind(PilotButtons.Right, "<Keyboard>/d"),
                Bind(PilotButtons.Down, "<Keyboard>/f"), Bind(PilotButtons.Up, "<Keyboard>/r"),
                Bind(PilotButtons.RollLeft, "<Keyboard>/q"), Bind(PilotButtons.RollRight, "<Keyboard>/e"),
                Bind(PilotButtons.Brake, "<Keyboard>/x"), Bind(PilotButtons.Fire, "<Mouse>/leftButton")
            };
            look = map.AddAction("Virtual stick", InputActionType.Value, "<Mouse>/delta");
        }

        internal void Enable()
        {
            map.Enable();
            blocked = 0;
            foreach (var (button, action) in bindings)
                if (IsPhysicallyHeld(action))
                    blocked |= button;
        }

        internal void Disable() => map.Disable();

        internal (PilotButtons Held, PilotButtons Pressed, Vector2 Look) Read()
        {
            PilotButtons held = 0, pressed = 0;
            foreach (var (button, action) in bindings)
            {
                if ((blocked & button) != 0)
                {
                    if (!IsPhysicallyHeld(action))
                        blocked &= ~button;
                    continue;
                }

                if (action.IsPressed())
                    held |= button;
                if (action.WasPressedThisFrame())
                    pressed |= button;
            }

            return (held, pressed, look.ReadValue<Vector2>());
        }

        private (PilotButtons, InputAction) Bind(PilotButtons button, string path) =>
            (button, map.AddAction(button.ToString(), InputActionType.Button, path));

        private static bool IsPhysicallyHeld(InputAction action)
        {
            foreach (var control in action.controls)
                if (control is ButtonControl button && button.isPressed)
                    return true;
            return false;
        }

        public void Dispose() => map.Dispose();
    }
}
