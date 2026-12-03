using UnityEngine;

namespace FleetSurvival.Movement
{
    internal sealed class FlightContactRelay : MonoBehaviour
    {
        internal bool Touched { get; set; }
        private void OnCollisionEnter(Collision collision) => Touched = true;
        private void OnCollisionStay(Collision collision) => Touched = true;
    }
}
