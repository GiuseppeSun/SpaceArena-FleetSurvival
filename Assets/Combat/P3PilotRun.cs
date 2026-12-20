using System;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal enum P3CameraMode { TacticalObserver, ShipFollow, ManualFirstPerson, ManualThirdPerson }

    internal enum P3PilotEventKind
    {
        ManualControlEntered, ManualControlExited, ManualControlTransferred, ManualControlRejected,
        CameraModeChanged, ControlledCarrierDestroyed, InputSuspended, InputResumed, FocusLost, FocusRestored
    }

    internal enum P3PilotReason { Player, InvalidCarrier, Destroyed, Paused, Focus, Interface, Reset }

    internal readonly struct P3PilotEvent
    {
        internal readonly P3PilotEventKind Kind;
        internal readonly P3PilotReason Reason;
        internal readonly int Tick;
        internal readonly InstanceId Previous, Current, Requested;
        internal readonly P3CameraMode PreviousMode, Mode;
        internal readonly bool Paused;

        internal P3PilotEvent(P3PilotEventKind kind, P3PilotReason reason, int tick, InstanceId previous,
            InstanceId current, InstanceId requested, P3CameraMode previousMode, P3CameraMode mode, bool paused)
        {
            Kind = kind;
            Reason = reason;
            Tick = tick;
            Previous = previous;
            Current = current;
            Requested = requested;
            PreviousMode = previousMode;
            Mode = mode;
            Paused = paused;
        }
    }

    // The persistent part of the controller and presentation. Device state belongs to the input session.
    internal readonly struct P3PilotSnapshot
    {
        internal readonly InstanceId Selected, Observed, Piloted;
        internal readonly P3CameraMode Mode;
        internal readonly Vector3 CameraPosition;
        internal readonly Quaternion CameraRotation;
        internal readonly float VerticalFov, Setpoint;
        internal readonly bool Paused;

        internal P3PilotSnapshot(P3PilotRun pilot, Camera view)
        {
            Selected = pilot.SelectedCarrier;
            Observed = pilot.ObservedCarrier;
            Piloted = pilot.PilotedCarrier;
            Mode = pilot.Mode;
            CameraPosition = view.transform.position;
            CameraRotation = view.transform.rotation;
            VerticalFov = view.fieldOfView;
            Setpoint = pilot.Setpoint;
            Paused = pilot.Paused;
        }
    }

    internal sealed class P3PilotRun : IDisposable
    {
        private readonly CombatRun combat;
        private readonly P3AiRun ai;
        private readonly P3ManeuverRun maneuvers;
        private readonly MixedPilotFlight flight = new();
        private P3Battery carrier;
        private InstanceId? requestedPilot;
        private bool shotPressed, focused = true, blockedByInterface, disposed;

        internal InstanceId PendingPilot => requestedPilot ?? default;
        internal InstanceId SelectedCarrier { get; private set; }
        internal InstanceId ObservedCarrier { get; private set; }
        internal InstanceId PilotedCarrier => carrier?.Source ?? default;
        internal P3CameraMode Mode { get; private set; }
        internal bool InputActive { get; private set; }
        internal bool Paused => combat.Movement.Paused;
        internal bool Focused => focused;
        internal float Setpoint => carrier != null ? flight.Setpoint : 0f;
        internal Vector2 VirtualStick => flight.VirtualStick;
        internal bool Trigger => InputActive && (flight.TriggerHeld || shotPressed);
        internal P3PilotMeasurements Measurements { get; set; }
        internal event Action<P3PilotEvent> Changed;

        internal P3PilotRun(CombatRun combat, P3AiRun ai, P3ManeuverRun maneuvers)
        {
            this.combat = combat;
            this.ai = ai;
            this.maneuvers = maneuvers;
            ai.AttachPilot(this);
            combat.ControlStarting += Apply;
            combat.Destroyed += OnDestroyed;
            combat.RunReset += Reset;
        }

        internal bool Select(InstanceId target)
        {
            if (!combat.TryGetModuleCarrier(target, out _, out _))
                return false;
            SelectedCarrier = target;
            return true;
        }

        internal bool Follow(InstanceId target)
        {
            if (carrier != null || !combat.TryGetModuleCarrier(target, out _, out _))
                return false;
            ObservedCarrier = target;
            ChangeCamera(P3CameraMode.ShipFollow, P3PilotReason.Player);
            return true;
        }

        internal void Tactical()
        {
            if (carrier != null)
                RequestRelease();
            else
            {
                requestedPilot = null;
                ObservedCarrier = default;
                ChangeCamera(P3CameraMode.TacticalObserver, P3PilotReason.Player);
            }
        }

        internal void ToggleManualView()
        {
            if (carrier != null)
                ChangeCamera(Mode == P3CameraMode.ManualFirstPerson ? P3CameraMode.ManualThirdPerson :
                    P3CameraMode.ManualFirstPerson, P3PilotReason.Player);
        }

        internal void RequestPilot(InstanceId target)
        {
            // An invalid zero ID is a rejected entry request. Release travels through its own entry point.
            if (!Eligible(target, out _, out _))
            {
                Emit(P3PilotEventKind.ManualControlRejected, P3PilotReason.InvalidCarrier, PilotedCarrier, Mode, target);
                return;
            }
            requestedPilot = target;
        }

        internal void RestorePaused(InstanceId target, P3CameraMode camera, float speed)
        {
            SetPaused(true);
            if (!Select(target)) return;
            if (camera == P3CameraMode.ShipFollow) Follow(target);
            if (camera is not (P3CameraMode.ManualFirstPerson or P3CameraMode.ManualThirdPerson) ||
                !Eligible(target, out var ship, out _)) return;
            Transfer(target, combat.Movement.StepNumber);
            flight.RestoreSetpoint(float.IsFinite(speed) ? speed : 0);
            flight.ClampSetpoint(ship.Stats.Motion.Flight);
            if (camera != Mode) ToggleManualView();
            ClearInput(cancelActions: false);
        }

        internal void RequestRelease() => requestedPilot = default(InstanceId);

        private bool Eligible(InstanceId id, out ShipSnapshot ship, out P3Battery battery)
        {
            battery = ai.PilotBattery(id);
            return combat.TryGetModuleCarrier(id, out ship, out var type) && type != P3ModuleCarrier.Base &&
                ship.Side == ShipSide.Player && ship.Stats.Motion.Flight != null && battery != null;
        }

        internal void SetPaused(bool paused)
        {
            if (!paused && !focused)
                return;
            if (paused && !Paused)
                requestedPilot = null;
            combat.Movement.Paused = paused;
            UpdateInput();
        }

        internal void SetFocus(bool value)
        {
            if (focused == value)
                return;
            focused = value;
            if (!focused)
            {
                combat.Movement.Paused = true;
                requestedPilot = null;
                ClearInput(cancelActions: true);
            }
            UpdateInput();
            Emit(value ? P3PilotEventKind.FocusRestored : P3PilotEventKind.FocusLost,
                P3PilotReason.Focus, PilotedCarrier, Mode);
        }

        internal void SetInterfaceCapture(bool value)
        {
            blockedByInterface = value;
            UpdateInput();
        }

        internal void Sample(PilotButtons held, PilotButtons edges, Vector2 delta, float screenHeight)
        {
            if (InputActive)
            {
                flight.Sample(held, edges, delta, screenHeight);
                shotPressed |= (edges & PilotButtons.Fire) != 0;
            }
        }

        private void UpdateInput()
        {
            bool active = carrier != null && focused && !Paused && !blockedByInterface;
            if (active == InputActive)
                return;
            InputActive = active;
            if (!active)
                ClearInput(cancelActions: false);
            var reason = !focused ? P3PilotReason.Focus : Paused ? P3PilotReason.Paused :
                blockedByInterface ? P3PilotReason.Interface : P3PilotReason.Player;
            Emit(active ? P3PilotEventKind.InputResumed : P3PilotEventKind.InputSuspended, reason, PilotedCarrier, Mode);
        }

        private void ClearInput(bool cancelActions)
        {
            flight.ClearInput();
            shotPressed = false;
            carrier?.CancelManual(cancelActions);
        }

        private void Apply(int tick)
        {
            if (requestedPilot is InstanceId target)
            {
                requestedPilot = null;
                Transfer(target, tick);
            }
            UpdateInput();
            var id = PilotedCarrier;
            if (carrier == null || !combat.TryGetLivingP3Target(id, out var ship))
                return;
            using (Measurements?.Begin(P3PilotMetric.Motor) ?? default)
                combat.ApplyManeuverCommand(id, flight.ConsumeFlight(ship.Stats.Motion.Flight));
            if ((tick + 1) % WeaponBattery.UpdateTicks == 0)
            {
                if (Trigger)
                    for (int i = 0; i < carrier.Mounts.Count; i++)
                        if (carrier.AllowedOrigin(carrier.Mounts[i]) == ShotOrigin.Manual)
                            carrier.Request(i, ShotOrigin.Manual);
                shotPressed = false;
            }
        }

        private void Transfer(InstanceId next, int tick)
        {
            using var measurement = Measurements?.Begin(P3PilotMetric.Transition) ?? default;
            var previous = PilotedCarrier;
            var before = Mode;
            if (next == previous)
                return;
            ShipSnapshot ship = default;
            P3Battery battery = null;
            if (next.IsValid && !Eligible(next, out ship, out battery))
            {
                Emit(P3PilotEventKind.ManualControlRejected, P3PilotReason.InvalidCarrier, previous, before, next);
                return;
            }

            ClearInput(cancelActions: true);
            if (previous.IsValid)
            {
                ai.SetManualOverride(previous, false, this);
                combat.ApplyManeuverCommand(previous, default);
                maneuvers.PrepareReleasedPilot(previous, tick);
            }
            carrier = battery;
            ObservedCarrier = default;
            if (battery != null)
            {
                ai.SetManualOverride(next, true, this);
                flight.Adopt(ship);
                flight.ClampSetpoint(ship.Stats.Motion.Flight);
            }
            Mode = battery == null ? P3CameraMode.TacticalObserver :
                previous.IsValid ? before : P3CameraMode.ManualFirstPerson;
            Emit(battery == null ? P3PilotEventKind.ManualControlExited : previous.IsValid
                ? P3PilotEventKind.ManualControlTransferred : P3PilotEventKind.ManualControlEntered,
                P3PilotReason.Player, previous, before, next);
            if (Mode != before)
                Emit(P3PilotEventKind.CameraModeChanged, P3PilotReason.Player, previous, before);
        }

        private void ChangeCamera(P3CameraMode next, P3PilotReason reason)
        {
            var before = Mode;
            if (before == next)
                return;
            Mode = next;
            Emit(P3PilotEventKind.CameraModeChanged, reason, PilotedCarrier, before);
        }

        private void OnDestroyed(CombatDamage loss)
        {
            var id = loss.After.Id;
            if (SelectedCarrier == id)
                SelectedCarrier = default;
            if (ObservedCarrier == id)
            {
                ObservedCarrier = default;
                ChangeCamera(P3CameraMode.TacticalObserver, P3PilotReason.Destroyed);
            }
            if (PilotedCarrier != id)
                return;
            requestedPilot = null;
            var mode = Mode;
            ClearInput(cancelActions: true);
            carrier.Piloted = false; // The destroyed carrier has already been removed from the AI roster.
            carrier = null;
            UpdateInput();
            Mode = P3CameraMode.TacticalObserver;
            Emit(P3PilotEventKind.ControlledCarrierDestroyed, P3PilotReason.Destroyed, id, mode);
            Emit(P3PilotEventKind.CameraModeChanged, P3PilotReason.Destroyed, id, mode);
        }

        private void Emit(P3PilotEventKind kind, P3PilotReason reason, InstanceId previous,
            P3CameraMode before, InstanceId requested = default) =>
            Changed?.Invoke(new P3PilotEvent(kind, reason, combat.Movement.StepNumber, previous,
                PilotedCarrier, requested, before, Mode, Paused));

        private void Reset()
        {
            ClearInput(cancelActions: true);
            if (carrier != null)
            {
                var previous = carrier.Source;
                if (!ai.SetManualOverride(previous, false, this))
                    carrier.Piloted = false;
                combat.ApplyManeuverCommand(previous, default);
                carrier = null;
                Emit(P3PilotEventKind.ManualControlExited, P3PilotReason.Reset, previous, Mode);
            }
            SelectedCarrier = ObservedCarrier = default;
            requestedPilot = null;
            UpdateInput();
            ChangeCamera(P3CameraMode.TacticalObserver, P3PilotReason.Reset);
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            combat.ControlStarting -= Apply;
            combat.Destroyed -= OnDestroyed;
            combat.RunReset -= Reset;
            Reset();
            ai.Pilot = null;
        }
    }
}
