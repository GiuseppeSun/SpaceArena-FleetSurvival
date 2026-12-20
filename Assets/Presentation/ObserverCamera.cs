using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FleetSurvival.Presentation
{
    [RequireComponent(typeof(Camera))]
    [DisallowMultipleComponent]
    public sealed class ObserverCamera : MonoBehaviour
    {
        [Header("Free flight")]
        [SerializeField, Min(0.01f)] private float minimumSpeed = 1f;
        [SerializeField, Min(0.01f)] private float initialSpeed = 250f;
        [SerializeField, Min(0.01f)] private float maximumSpeed = 20000f;
        [SerializeField, Min(1f)] private float boostMultiplier = 5f;
        [SerializeField, Range(0.01f, 1f)] private float slowMultiplier = 0.1f;
        [SerializeField, Min(1.01f)] private float speedPerWheelStep = 1.25f;
        [SerializeField, Min(0.01f)] private float velocityResponse = 8f;

        [Header("View")]
        [SerializeField, Range(20f, 150f)] private float horizontalFov = 90f;
        [SerializeField, Min(0.001f)] private float sensitivity = 0.15f;
        [SerializeField, Range(30f, 89.9f)] private float pitchLimit = 89f;

        [Header("Follow")]
        [SerializeField, Min(1.01f)] private float zoomPerWheelStep = 1.2f;
        [SerializeField, Min(1f)] private float framingMargin = 1.2f;
        [SerializeField, Min(0.01f)] private float surfaceClearance = 0.5f;
        [SerializeField, Min(1f)] private float maximumOrbitDistance = 50000f;

        private Camera view;
        private ObserverInput input;
        private CameraTarget selected;
        private bool following;
        private Vector3 velocity;
        private float yaw;
        private float pitch;
        private float orbitDistance;
        private bool blockRotate;
        public Func<Vector2, bool> BlockPointer { get; set; }
        public bool ExternalViewCommands { get; set; }
        public Func<Vector3> ExternalMotion { get; set; }
        public Func<bool> ExternalBoost, ExternalSlow;
        public void ConfigureView(float fov, float mouseSensitivity)
        {
            horizontalFov = fov;
            sensitivity = .15f * mouseSensitivity;
        }
        public bool InvertLookY { get; set; }
        public Func<bool> AllowRotation { get; set; }


        public void SetTarget(CameraTarget target)
        {
            selected = target;
            if (following && Selected)
                Focus();
            else if (following)
                LeaveFollow();
        }

        public void StopFollowing() => LeaveFollow();

        public void FocusSelected()
        {
            if (Selected)
                Focus();
        }

        public void RebaseFollowPose()
        {
            ReadAngles();
            velocity = Vector3.zero;
            if (following && Selected)
                orbitDistance = Vector3.Distance(transform.position, Selected.Center);
        }

        public void CycleTarget()
        {
            SelectNext();
            if (following)
                FocusSelected();
        }

        public CameraTarget Selected => selected && selected.isActiveAndEnabled ? selected : null;
        public bool IsFollowing => following;
        public float BaseSpeed { get; private set; }
        public float CurrentSpeed { get; private set; }
        public float Distance => Selected ? Vector3.Distance(transform.position, Selected.Center) : 0f;

        private void Awake()
        {
            view = GetComponent<Camera>();
            input = new ObserverInput();
            BaseSpeed = Mathf.Clamp(initialSpeed, minimumSpeed, Mathf.Max(minimumSpeed, maximumSpeed));
            UpdateFieldOfView();
        }

        private void OnEnable()
        {
            ReadAngles();
            input.Enable();
        }

        private void OnDisable() => input.Disable();
        private void OnDestroy() => input.Dispose();

        private void LateUpdate()
        {
            var command = input.Read();
            if (ExternalMotion != null)
            {
                command.Movement = ExternalMotion();
                command.Boost = ExternalBoost();
                command.Slow = ExternalSlow();
                if (InvertLookY) command.Look.y *= -1;
            }
            if (BlockPointer != null && Mouse.current is { } mouse)
            {
                bool overUi = BlockPointer(command.Pointer);
                if (!mouse.rightButton.isPressed)
                    blockRotate = false;
                else if (mouse.rightButton.wasPressedThisFrame && overUi)
                    blockRotate = true;

                if (overUi)
                {
                    command.Select = false;
                    command.Wheel = 0f;
                }
                if (overUi || blockRotate)
                    command.Look = Vector2.zero;
            }
            if (ExternalViewCommands)
                command.Select = command.Next = command.Focus = command.Exit = false;
            if (AllowRotation?.Invoke() == false)
                command.Look = Vector2.zero;
            Step(Time.unscaledDeltaTime, command);
        }

        internal void Step(float seconds, in ObserverCommand command)
        {
            UpdateFieldOfView();

            if (!Selected)
            {
                selected = null;
                if (following)
                {
                    LeaveFollow();
                    return;
                }
            }

            if (following && command.Exit)
            {
                LeaveFollow();
                return;
            }

            var previous = selected;
            if (command.Select)
                SelectAt(command.Pointer);
            if (command.Next)
                SelectNext();
            if (selected && (command.Focus || (following && selected != previous)))
                Focus();

            if (following)
            {
                ApplyLook(command.Look);
                orbitDistance /= Mathf.Pow(zoomPerWheelStep, command.Wheel);
                var minimum = MinimumOrbitDistance();
                orbitDistance = Mathf.Clamp(orbitDistance, minimum, Mathf.Max(minimum, maximumOrbitDistance));
                transform.position = selected.Center - transform.forward * orbitDistance;
                CurrentSpeed = 0f;
            }
            else
            {
                Fly(seconds, command);
            }
        }

        private void SelectAt(Vector2 pointer)
        {
            var target = Pick(pointer);
            if (target)
                selected = target;
        }

        public CameraTarget Pick(Vector2 pointer)
        {
            CameraTarget picked = null;
            var ray = view.ScreenPointToRay(pointer);
            var nearest = (view.farClipPlane - view.nearClipPlane) / Vector3.Dot(transform.forward, ray.direction);
            foreach (var candidate in CameraTarget.Registered)
            {
                if (!candidate.Intersects(ray, out var distance) || distance >= nearest)
                    continue;
                picked = candidate;
                nearest = distance;
            }
            return picked;
        }

        private void SelectNext()
        {
            CameraTarget first = null;
            var chooseNext = false;
            foreach (var candidate in CameraTarget.Registered)
            {
                if (chooseNext)
                {
                    selected = candidate;
                    return;
                }
                if (!first)
                    first = candidate;
                chooseNext = candidate == selected;
            }
            selected = first;
        }

        private void Focus()
        {
            var direction = selected.Center - transform.position;
            if (direction.sqrMagnitude > 0.000001f)
            {
                var forward = direction.normalized;
                pitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(forward.y, -1f, 1f)) * Mathf.Rad2Deg, -pitchLimit, pitchLimit);
                if (forward.x * forward.x + forward.z * forward.z > 0.000001f)
                    yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
                transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
            }

            var halfFov = 0.5f * Mathf.Min(horizontalFov, view.fieldOfView) * Mathf.Deg2Rad;
            orbitDistance = Mathf.Max(framingMargin * selected.Radius / Mathf.Sin(halfFov), MinimumOrbitDistance());
            following = true;
            velocity = Vector3.zero;
        }

        private float MinimumOrbitDistance()
        {
            var tanH = Mathf.Tan(horizontalFov * 0.5f * Mathf.Deg2Rad);
            var tanV = tanH / view.aspect;
            var nearCorner = view.nearClipPlane * Mathf.Sqrt(1f + tanH * tanH + tanV * tanV);
            return selected.Radius + nearCorner + surfaceClearance;
        }

        private void LeaveFollow()
        {
            following = false;
            velocity = Vector3.zero;
            CurrentSpeed = 0f;
            ReadAngles();
        }

        private void ReadAngles()
        {
            var angles = transform.eulerAngles;
            yaw = angles.y;
            pitch = Mathf.DeltaAngle(0f, angles.x);
        }

        private void ApplyLook(Vector2 delta)
        {
            if (delta == Vector2.zero)
                return;

            yaw = Mathf.Repeat(yaw + delta.x * sensitivity + 180f, 360f) - 180f;
            pitch = Mathf.Clamp(pitch - delta.y * sensitivity, -pitchLimit, pitchLimit);
            transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
        }

        private void Fly(float seconds, in ObserverCommand command)
        {
            ApplyLook(command.Look);
            BaseSpeed = Mathf.Clamp(BaseSpeed * Mathf.Pow(speedPerWheelStep, command.Wheel),
                minimumSpeed, Mathf.Max(minimumSpeed, maximumSpeed));

            var speed = BaseSpeed;
            if (command.Boost)
                speed *= boostMultiplier;
            if (command.Slow)
                speed *= slowMultiplier;

            var desired = transform.rotation * Vector3.ClampMagnitude(command.Movement, 1f) *
                Mathf.Clamp(speed, minimumSpeed, Mathf.Max(minimumSpeed, maximumSpeed));
            // Integrate the exponential velocity response over the frame, including acceleration and braking.
            var response = 1f - Mathf.Exp(-velocityResponse * seconds);
            transform.position += desired * seconds + (velocity - desired) * (response / velocityResponse);
            velocity += (desired - velocity) * response;
            CurrentSpeed = velocity.magnitude;
        }

        private void UpdateFieldOfView()
        {
            view.fieldOfView = Camera.HorizontalToVerticalFieldOfView(horizontalFov, view.aspect);
        }
    }
}
