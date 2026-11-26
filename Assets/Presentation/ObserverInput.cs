using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.InputSystem;

[assembly: InternalsVisibleTo("FleetSurvival.PlayMode.Tests")]

namespace FleetSurvival.Presentation
{
    internal struct ObserverCommand
    {
        public Vector3 Movement;
        public Vector2 Look;
        public Vector2 Pointer;
        public float Wheel;
        public bool Boost;
        public bool Slow;
        public bool Select;
        public bool Focus;
        public bool Next;
        public bool Exit;
    }

    internal sealed class ObserverInput
    {
        private readonly InputActionMap map = new("Observer");
        private readonly InputAction horizontal;
        private readonly InputAction vertical;
        private readonly InputAction forward;
        private readonly InputAction rotate;
        private readonly InputAction look;
        private readonly InputAction pointer;
        private readonly InputAction wheel;
        private readonly InputAction boost;
        private readonly InputAction slow;
        private readonly InputAction select;
        private readonly InputAction focus;
        private readonly InputAction next;
        private readonly InputAction exit;

        public ObserverInput()
        {
            horizontal = Axis("Horizontal", "a", "d");
            vertical = Axis("Vertical", "q", "e");
            forward = Axis("Forward", "s", "w");
            rotate = Button("Rotate", "<Mouse>/rightButton");
            look = map.AddAction("Look", InputActionType.Value, "<Mouse>/delta");
            pointer = map.AddAction("Pointer", InputActionType.Value, "<Mouse>/position");
            wheel = map.AddAction("Wheel", InputActionType.Value, "<Mouse>/scroll/y");
            boost = Button("Boost", "<Keyboard>/leftShift");
            boost.AddBinding("<Keyboard>/rightShift");
            slow = Button("Slow", "<Keyboard>/leftCtrl");
            slow.AddBinding("<Keyboard>/rightCtrl");
            select = Button("Select", "<Mouse>/leftButton");
            focus = Button("Focus", "<Keyboard>/f");
            next = Button("Next", "<Keyboard>/tab");
            exit = Button("Exit", "<Keyboard>/escape");
        }

        public void Enable() => map.Enable();
        public void Disable() => map.Disable();
        public void Dispose() => map.Dispose();

        public ObserverCommand Read() => new()
        {
            Movement = new Vector3(horizontal.ReadValue<float>(), vertical.ReadValue<float>(), forward.ReadValue<float>()),
            Look = rotate.IsPressed() ? look.ReadValue<Vector2>() : Vector2.zero,
            Pointer = pointer.ReadValue<Vector2>(),
            Wheel = wheel.ReadValue<float>(),
            Boost = boost.IsPressed(),
            Slow = slow.IsPressed(),
            Select = select.WasPressedThisFrame(),
            Focus = focus.WasPressedThisFrame(),
            Next = next.WasPressedThisFrame(),
            Exit = exit.WasPressedThisFrame()
        };

        private InputAction Axis(string name, string negative, string positive)
        {
            var action = map.AddAction(name);
            action.AddCompositeBinding("1DAxis")
                .With("Negative", "<Keyboard>/" + negative)
                .With("Positive", "<Keyboard>/" + positive);
            return action;
        }

        private InputAction Button(string name, string binding) => map.AddAction(name, InputActionType.Button, binding);
    }
}
