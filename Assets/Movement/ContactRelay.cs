using UnityEngine;

namespace FleetSurvival.Movement
{
    internal sealed class ContactRelay : MonoBehaviour
    {
        internal MovementSimulation Simulation { private get; set; }

        private void OnCollisionEnter(Collision collision) =>
            Simulation.EnterContact(gameObject, OtherActor(collision), collision);

        private void OnCollisionExit(Collision collision) =>
            Simulation.ExitContact(gameObject, OtherActor(collision));

        private static GameObject OtherActor(Collision collision) => collision.rigidbody
            ? collision.rigidbody.gameObject
            : collision.collider.gameObject;
    }
}
