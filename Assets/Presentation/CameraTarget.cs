using System.Collections.Generic;
using UnityEngine;

namespace FleetSurvival.Presentation
{
    [DisallowMultipleComponent]
    public sealed class CameraTarget : MonoBehaviour
    {
        private static readonly List<CameraTarget> registered = new();

        [SerializeField] private string identifier;
        [SerializeField] private Bounds localBounds = new(Vector3.zero, Vector3.one);

        internal static IReadOnlyList<CameraTarget> Registered => registered;
        public static int Count => registered.Count;
        public string Identifier => string.IsNullOrWhiteSpace(identifier) ? gameObject.name : identifier;
        public Vector3 Center => transform.TransformPoint(localBounds.center);
        public void SetLocalBounds(Bounds bounds) => localBounds = bounds;

        public float Radius
        {
            get
            {
                // Opposite corners have equal lengths. Four corners also cover sheared parent transforms.
                var matrix = transform.localToWorldMatrix;
                var extents = localBounds.extents;
                var x = matrix.MultiplyVector(new Vector3(extents.x, 0f, 0f));
                var y = matrix.MultiplyVector(new Vector3(0f, extents.y, 0f));
                var z = matrix.MultiplyVector(new Vector3(0f, 0f, extents.z));
                return Mathf.Sqrt(Mathf.Max(
                    Mathf.Max((x + y + z).sqrMagnitude, (x + y - z).sqrMagnitude),
                    Mathf.Max((x - y + z).sqrMagnitude, (x - y - z).sqrMagnitude)));
            }
        }

        private void OnEnable() => registered.Add(this);
        private void OnDisable() => registered.Remove(this);

        internal bool Intersects(Ray ray, out float distance)
        {
            var matrix = transform.worldToLocalMatrix;
            var localOrigin = matrix.MultiplyPoint3x4(ray.origin);
            var localDirection = matrix.MultiplyVector(ray.direction);
            var directionLength = localDirection.magnitude;
            distance = 0f;
            if (directionLength <= 0f)
                return false;
            if (localBounds.Contains(localOrigin))
                return true;
            if (!localBounds.IntersectRay(new Ray(localOrigin, localDirection), out var localDistance))
                return false;

            distance = localDistance / directionLength;
            return true;
        }
    }
}
