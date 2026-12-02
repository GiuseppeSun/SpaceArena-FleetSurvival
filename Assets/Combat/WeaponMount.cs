using FleetSurvival.Core;
using FleetSurvival.Movement;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal enum WeaponTraverse { Gimbal, Turret }

    internal readonly struct WeaponMountSpec
    {
        internal const float AimToleranceDegrees = 0.5f;
        internal const float GimbalHalfAngle = 30f;
        internal const float MinimumElevation = -20f;
        internal const float MaximumElevation = 70f;
        internal readonly WeaponTraverse Traverse;
        internal readonly Vector3 Pivot, InstallationPivot;
        internal readonly Quaternion Frame;
        internal readonly float BarrelLength, Rate, AimCosine, MinElevation, MaxElevation;
        internal readonly FixedGun Gun;
        internal readonly bool AdditionalBarrel;

        internal WeaponMountSpec(WeaponTraverse traverse, Vector3 pivot, float yaw, float barrelLength, FixedGun gun,
            float aimTolerance = AimToleranceDegrees, bool additionalBarrel = false,
            Quaternion? frame = null, bool fullElevation = false)
        {
            Traverse = traverse;
            Pivot = pivot;
            InstallationPivot = pivot;
            Frame = frame ?? Quaternion.Euler(0f, yaw, 0f);
            MinElevation = fullElevation ? -90f : MinimumElevation;
            MaxElevation = fullElevation ? 90f : MaximumElevation;
            BarrelLength = barrelLength;
            Gun = gun;
            AdditionalBarrel = additionalBarrel;
            Rate = traverse == WeaponTraverse.Gimbal ? 120f : 60f;
            AimCosine = Mathf.Cos(aimTolerance * Mathf.Deg2Rad);
        }

        internal WeaponMountSpec(in WeaponMountSpec mount, FixedGun gun, bool additionalBarrel, Vector3 installationPivot)
        {
            Traverse = mount.Traverse;
            Pivot = mount.Pivot;
            InstallationPivot = installationPivot;
            Frame = mount.Frame;
            MinElevation = mount.MinElevation;
            MaxElevation = mount.MaxElevation;
            BarrelLength = mount.BarrelLength;
            Gun = gun;
            AdditionalBarrel = additionalBarrel;
            Rate = mount.Rate;
            AimCosine = mount.AimCosine;
        }

        internal bool Contains(Vector3 direction)
        {
            const float edgeEpsilon = 0.000001f;
            if (Traverse == WeaponTraverse.Gimbal)
                return direction.z >= Mathf.Cos(GimbalHalfAngle * Mathf.Deg2Rad) - edgeEpsilon;
            return direction.y >= Mathf.Sin(MinElevation * Mathf.Deg2Rad) - edgeEpsilon &&
                direction.y <= Mathf.Sin(MaxElevation * Mathf.Deg2Rad) + edgeEpsilon;
        }
    }

    internal sealed class WeaponMount
    {
        internal readonly WeaponMountSpec Spec;
        internal Vector3 LocalDirection { get; private set; } = Vector3.forward;
        internal Vector3 HullDirection => Spec.Frame * LocalDirection;
        internal InstanceId Target { get; private set; }
        internal int ReadySince { get; private set; } = -1;
        internal int NextShotStep => (int)System.Math.Ceiling(nextShotMilliseconds / MixedGun.StepMilliseconds);
        private double nextShotMilliseconds;
        private float yaw, elevation;

        internal WeaponMount(WeaponMountSpec spec, WeaponMount previous = null, int? installedAt = null)
        {
            Spec = spec;
            if (previous != null)
            {
                LocalDirection = previous.LocalDirection;
                Target = previous.Target;
                ReadySince = previous.ReadySince;
                nextShotMilliseconds = previous.nextShotMilliseconds;
                yaw = previous.yaw;
                elevation = previous.elevation;
            }
            else if (installedAt is int step)
                nextShotMilliseconds = (double)step * MixedGun.StepMilliseconds + spec.Gun.IntervalMilliseconds;
        }

        internal void Track(int step, InstanceId target, Vector3 aim, bool fireAllowed,
            float traverseSeconds = MovementSimulation.FixedStep)
        {
            if (target != Target)
                ReadySince = -1;
            Target = target;
            if (target.IsValid)
                Slew(aim, traverseSeconds);

            if (!target.IsValid || !fireAllowed || step < NextShotStep ||
                Vector3.Dot(LocalDirection, aim) < Spec.AimCosine)
                ReadySince = -1;
            else if (ReadySince < 0)
                ReadySince = step;
        }

        internal void CheckActualLine(bool clear)
        {
            if (!clear)
                ReadySince = -1;
        }

        internal void ForgetTarget(InstanceId target)
        {
            if (Target != target)
                return;
            Target = default;
            ReadySince = -1;
        }

        internal void Fired(int step)
        {
            long now = (long)step * MixedGun.StepMilliseconds;
            // Carry the fractional interval through the fixed-step cadence while the gun keeps firing.
            nextShotMilliseconds = (now - nextShotMilliseconds < MixedGun.StepMilliseconds ? nextShotMilliseconds : now)
                + Spec.Gun.IntervalMilliseconds;
            ReadySince = -1;
        }

        private void Slew(Vector3 aim, float traverseSeconds)
        {
            float maxStep = Spec.Rate * traverseSeconds;
            if (Spec.Traverse == WeaponTraverse.Gimbal)
            {
                // A short great-circle arc between two directions in this cone stays inside it.
                float radians = maxStep * Mathf.Deg2Rad;
                LocalDirection = Vector3.Dot(LocalDirection, aim) >= Mathf.Cos(radians) ? aim
                    : Vector3.RotateTowards(LocalDirection, aim, radians, 0f).normalized;
                return;
            }

            float aimYaw = aim.x * aim.x + aim.z * aim.z < 1e-8f && Spec.MaxElevation == 90f
                ? yaw : Mathf.Atan2(aim.x, aim.z) * Mathf.Rad2Deg;
            float aimElevation = Mathf.Asin(Mathf.Clamp(aim.y, -1f, 1f)) * Mathf.Rad2Deg;
            var axes = Vector2.ClampMagnitude(new Vector2(Mathf.DeltaAngle(yaw, aimYaw),
                Mathf.Clamp(aimElevation, Spec.MinElevation, Spec.MaxElevation) -
                elevation), maxStep);
            yaw = Mathf.Repeat(yaw + axes.x + 180f, 360f) - 180f;
            elevation += axes.y;
            LocalDirection = Quaternion.Euler(-elevation, yaw, 0f) * Vector3.forward;
        }

        internal Vector3 Muzzle(in ShipKinematics pose) =>
            pose.Position + pose.Orientation * (Spec.Pivot + HullDirection * Spec.BarrelLength);
    }

    internal static class FleetMounts
    {
        internal static readonly WeaponMountSpec[] Light =
        {
            new(WeaponTraverse.Gimbal, new Vector3(-2.15f, 0.45f, 0.6f), 0f, 2f, Laser.Mount),
            new(WeaponTraverse.Gimbal, new Vector3(2.15f, 0.45f, 0.6f), 0f, 2f, Laser.Mount)
        };

        internal static readonly WeaponMountSpec[] AutocannonLight =
        {
            new(WeaponTraverse.Gimbal, new Vector3(0f, 1.25f, 5.5f), 0f, 2f, Autocannon.Mount)
        };

        internal static readonly WeaponMountSpec[] Heavy =
        {
            new(WeaponTraverse.Turret, new Vector3(0f, 7.5f, -13f), 0f, 4f, Laser.Mount),
            new(WeaponTraverse.Turret, new Vector3(0f, 7.5f, 0f), 0f, 4f, Laser.Mount),
            new(WeaponTraverse.Turret, new Vector3(0f, 7.5f, 13f), 0f, 4f, Laser.Mount),
            new(WeaponTraverse.Gimbal, new Vector3(-8.05f, 0f, 0f), -90f, 4f, Laser.Mount),
            new(WeaponTraverse.Gimbal, new Vector3(8.05f, 0f, 0f), 90f, 4f, Laser.Mount)
        };

        internal static readonly WeaponMountSpec[] MixedHeavy =
        {
            Heavy[0], Heavy[1], Heavy[2], Heavy[3], Heavy[4],
            CannonBarrel(Heavy[0]), CannonBarrel(Heavy[1]), CannonBarrel(Heavy[2])
        };

        private static WeaponMountSpec CannonBarrel(WeaponMountSpec turret) =>
            new(turret.Traverse, turret.Pivot + Vector3.right, 0f, turret.BarrelLength, Cannon.Mount, additionalBarrel: true);
    }
}
