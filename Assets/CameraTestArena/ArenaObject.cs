using UnityEngine;

namespace FleetSurvival.CameraTesting
{
    [DisallowMultipleComponent]
    public sealed class ArenaObject : MonoBehaviour
    {
        [SerializeField] private Vector3 displacement;
        [SerializeField, Min(1f)] private float periodSeconds = 18f;
        [SerializeField] private Vector3 degreesPerSecond;

        private Vector3 origin;
        private Quaternion startingRotation;
        private float elapsed;

        private void Awake()
        {
            origin = transform.position;
            startingRotation = transform.rotation;
        }

        private void Update()
        {
            elapsed += Time.deltaTime;
            if (displacement != Vector3.zero)
                transform.position = origin + displacement * Mathf.Sin(2f * Mathf.PI * elapsed / periodSeconds);
            if (degreesPerSecond != Vector3.zero)
                transform.rotation = startingRotation * Quaternion.Euler(degreesPerSecond * elapsed);
        }
    }
}
