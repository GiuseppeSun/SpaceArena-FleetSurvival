using System;
using System.Collections.Generic;
using FleetSurvival.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FleetSurvival.Movement
{
    /// <summary>Owns one isolated 3D physics scene and publishes completed steps.</summary>
    internal sealed class MovementSimulation : IDisposable
    {
        private const double StepSeconds = 0.02;
        internal const float FixedStep = (float)StepSeconds;
        private static int nextScene;

        private readonly Scene scene;
        private readonly PhysicsScene physics;
        private readonly List<ShipMotor> ships = new();
        private readonly HashSet<(int, int)> activeContacts = new();
        private readonly HashSet<(int, int)> endedContacts = new();
        private readonly List<(int, int)> startedContacts = new();
        private RunInstanceIds ids = new();
        private double queuedSeconds;

        public event Action<(int, int)> ContactStarted;
        public int RunNumber { get; private set; } = 1;
        public int StepNumber { get; private set; }
        public double TimeSeconds => StepNumber * StepSeconds;
        public bool Paused { get; set; }
        internal int ActiveContactCount => activeContacts.Count;

        public MovementSimulation()
        {
            scene = SceneManager.CreateScene($"Movement physics {++nextScene}",
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            physics = scene.GetPhysicsScene();
        }

        public ShipMotor AddShip(ShipConfiguration configuration, ShipKinematics initial, ShipSide side = ShipSide.Player)
        {
            var hull = CreateActor(configuration.Hull.DisplayName);
            var ship = new ShipMotor(hull, ids, configuration, side, initial);
            hull.AddComponent<ContactRelay>().Simulation = this;
            ships.Add(ship);
            return ship;
        }

        public BoxCollider AddObstacle(Vector3 center, Vector3 size)
        {
            var obstacle = CreateActor("Static test obstacle");
            obstacle.transform.position = center;
            var box = obstacle.AddComponent<BoxCollider>();
            box.size = size;
            return box;
        }

        public void AdvanceFrame(double seconds, Action<int> beforeStep = null)
        {
            if (Paused)
                return;

            queuedSeconds += seconds;
            while (queuedSeconds + 1e-10 >= StepSeconds)
            {
                queuedSeconds -= StepSeconds;
                beforeStep?.Invoke(StepNumber);
                foreach (var ship in ships)
                    ship.ApplyForces(FixedStep);

                physics.Simulate(FixedStep);

                foreach (var ship in ships)
                    ship.CaptureAfterStep(FixedStep);
                StepNumber++;
                PublishContacts();
            }
        }

        public void BeginNewRun()
        {
            foreach (var ship in ships)
            {
                ship.Body.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(ship.Body.gameObject);
            }
            ships.Clear();
            activeContacts.Clear();
            startedContacts.Clear();
            endedContacts.Clear();
            ids = new RunInstanceIds();
            RunNumber++;
            StepNumber = 0;
            queuedSeconds = 0d;
            Paused = false;
        }

        public void Dispose()
        {
            if (scene.isLoaded)
                SceneManager.UnloadSceneAsync(scene);
        }

        // Every actor in this diagnostic scene has one collider. Both Rigidbody receivers use the same key.
        internal void EnterContact(GameObject first, GameObject second)
        {
            var pair = Sort(first.GetInstanceID(), second.GetInstanceID());
            endedContacts.Remove(pair);
            if (activeContacts.Add(pair))
                startedContacts.Add(pair);
        }

        internal void ExitContact(GameObject first, GameObject second) =>
            endedContacts.Add(Sort(first.GetInstanceID(), second.GetInstanceID()));

        private void PublishContacts()
        {
            activeContacts.ExceptWith(endedContacts);
            endedContacts.Clear();

            foreach (var pair in startedContacts)
                ContactStarted?.Invoke(pair);
            startedContacts.Clear();
        }

        private GameObject CreateActor(string name)
        {
            var actor = new GameObject(name);
            SceneManager.MoveGameObjectToScene(actor, scene);
            return actor;
        }

        private static (int, int) Sort(int first, int second) => first < second ? (first, second) : (second, first);
    }
}
