using System;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed class CombatNavigation
    {
        private Vector3? bypass;
        private Vector3 bypassDirection;
        private Vector3 progressOrigin;
        private int recoveryUntil, progressStep = -1;
        internal bool RequiresCaution { get; private set; }

        internal void Reset()
        {
            bypass = null;
            recoveryUntil = 0;
            progressStep = -1;
            RequiresCaution = false;
        }

        internal Vector3 Route(int step, CombatContact own, Vector3 desiredVelocity, Bounds obstacle,
            ReadOnlySpan<CombatContact> contacts)
        {
#if FS_TECH_01_PROFILE
            using var probe = new FleetTechProbe(FleetTechProbe.Section.Navigation);
#endif
            float speed = desiredVelocity.magnitude;
            if (speed < 1f)
            {
                Reset();
                return desiredVelocity;
            }

            var direction = desiredVelocity / speed;
            var side = Perpendicular(direction);
            float clearance = obstacle.extents.magnitude + own.HalfLength + 18f;

            bool directRouteBlocked = CrossesSphere(own.Position - obstacle.center, desiredVelocity * 2f, clearance);
            if (bypass.HasValue && ((own.Position - bypass.Value).sqrMagnitude < 18f * 18f ||
                (!directRouteBlocked && Vector3.Dot(own.Position - obstacle.center, bypassDirection) > clearance)))
                bypass = null;
            if (!bypass.HasValue && directRouteBlocked)
            {
                // Use the side where the ship already is, and commit until past the obstacle.
                float sign = Vector3.Dot(own.Position - obstacle.center, side) < 0f ? -1f : 1f;
                bypass = obstacle.center + side * (sign * clearance * 1.6f) + direction * clearance;
                bypassDirection = direction;
            }

            if (progressStep < 0 || step - progressStep >= 100)
            {
                if (progressStep >= 0 && speed > 25f && (own.Position - progressOrigin).sqrMagnitude < 8f * 8f)
                {
                    bypass = null;
                    recoveryUntil = step + 90;
                }
                progressStep = step;
                progressOrigin = own.Position;
            }

            if (step < recoveryUntil)
            {
                RequiresCaution = true;
                var away = own.Position - obstacle.center;
                if (away.sqrMagnitude < 4f * clearance * clearance && away != Vector3.zero)
                    return (away.normalized + side * 0.6f).normalized * Mathf.Min(speed, 90f);
                return side * Mathf.Min(speed, 90f);
            }
            if (bypass.HasValue)
                direction = (bypass.Value - own.Position).normalized;
            RequiresCaution = bypass.HasValue;

            // Predict near-term hull crossings; the local physics scene still owns contacts.
            float closestTime = 1.25f;
            Vector3 steer = direction;
            foreach (var contact in contacts)
            {
                if (!contact.Available || contact.Id == own.Id)
                    continue;
                var offset = contact.Position - own.Position;
                var closing = direction * speed - contact.Velocity;
                float time = Vector3.Dot(offset, closing) / closing.sqrMagnitude;
                float margin = own.HalfLength + contact.HalfLength + 10f;
                if (!(time > 0f && time < closestTime) || (offset - closing * time).sqrMagnitude > margin * margin)
                    continue;

                var lateral = Perpendicular(direction);
                if (Vector3.Dot(offset, lateral) > 0.1f)
                    lateral = -lateral;
                steer = (direction * 0.35f + lateral).normalized;
                closestTime = time;
                RequiresCaution = true;
            }
            return steer * speed;
        }

        internal static Vector3 Perpendicular(Vector3 direction)
        {
            var lateral = Vector3.Cross(Vector3.up, direction);
            return lateral.sqrMagnitude > 0.01f ? lateral.normalized : Vector3.right;
        }

        internal static bool CrossesSphere(Vector3 offset, Vector3 travel, float radius)
        {
            float approach = -Vector3.Dot(offset, travel);
            if (approach <= 0f)
                return false;
            float fraction = Mathf.Min(1f, approach / travel.sqrMagnitude);
            return (offset + travel * fraction).sqrMagnitude <= radius * radius;
        }
    }
}
