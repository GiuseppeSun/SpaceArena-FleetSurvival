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
        internal const double StepSeconds = 0.02;
        internal const float FixedStep = (float)StepSeconds;
        private static int nextScene;

        private readonly Scene scene;
        private readonly PhysicsScene physics;
        private readonly List<ShipMotor> ships = new();
        private readonly Dictionary<int, ShipMotor> actors = new();
        private readonly Dictionary<(int, int), float> incomingSpeeds = new();
        private readonly Dictionary<int, (Vector3 start, Vector3 change)> stepVelocities = new();
        private readonly HashSet<(int, int)> activeContacts = new();
        private readonly HashSet<(int, int)> endedContacts = new();
        private readonly List<(int, int)> startedContacts = new();
        private RunInstanceIds ids = new();
        internal RunInstanceIds RunIds => ids;
        private double queuedSeconds;

        public event Action<(int, int)> ContactStarted;
        internal event Action<ShipMotor, ShipMotor, float> ShipContactStarted;
        public int RunNumber { get; private set; } = 1;
        public int StepNumber { get; private set; }
        public double TimeSeconds => StepNumber * StepSeconds;
        public bool Paused { get; set; }
        internal int ActiveContactCount => activeContacts.Count;
        internal int ShipCount => ships.Count;
        internal int ActorCount => actors.Count;
        internal double QueuedSeconds => queuedSeconds;
        internal Action<long> MeasureStep { get; set; }

        public MovementSimulation()
        {
            scene = SceneManager.CreateScene($"Movement physics {++nextScene}",
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            physics = scene.GetPhysicsScene();
        }

        public ShipMotor AddShip(ShipConfiguration configuration, ShipKinematics initial, ShipSide side = ShipSide.Player,
            Vector3? stationaryBox = null, ShipStats? effective = null)
        {
            var hull = CreateActor(configuration.Hull.DisplayName);
            var ship = new ShipMotor(hull, ids, configuration, side, initial, stationaryBox, effective);
            hull.AddComponent<ContactRelay>().Simulation = this;
            ships.Add(ship);
            actors.Add(hull.GetInstanceID(), ship);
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

        public void AdvanceFrame(double seconds, Action<int> beforeStep = null, Action<int> afterStep = null)
        {
            if (Paused)
                return;

            queuedSeconds += seconds;
            while (!Paused && queuedSeconds + 1e-10 >= StepSeconds)
            {
                queuedSeconds -= StepSeconds;
                AdvanceStep(beforeStep, afterStep);
            }
        }

        /// <summary>Admits at most the available queue capacity and returns unadmitted wall time.</summary>
        internal double AdvanceBudgetedFrame(double seconds, int maximumQueuedSteps, int maximumSteps, long budgetTicks,
            Action<int> beforeStep, Action<int> afterStep)
        {
            if (Paused || seconds < 0 || !double.IsFinite(seconds))
                return 0;
            double admitted = Math.Min(seconds, Math.Max(0, maximumQueuedSteps * StepSeconds - queuedSeconds));
            queuedSeconds += admitted;
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            int steps = 0;
            while (!Paused && queuedSeconds + 1e-10 >= StepSeconds)
            {
                queuedSeconds -= StepSeconds;
                AdvanceStep(beforeStep, afterStep);
                if (++steps >= maximumSteps || System.Diagnostics.Stopwatch.GetTimestamp() - start >= budgetTicks)
                    break;
            }
            return seconds - admitted;
        }

        internal void AdvanceStep(Action<int> beforeStep, Action<int> afterStep)
        {
            var measure = MeasureStep;
            long started = measure == null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
            beforeStep?.Invoke(StepNumber);
            foreach (var ship in ships)
                ship.ApplyForces(FixedStep);

            if (ShipContactStarted != null)
                CaptureIncomingVelocities();

            physics.Simulate(FixedStep);

            foreach (var ship in ships)
                ship.CaptureAfterStep(FixedStep);
            StepNumber++;
            PublishContacts();
            afterStep?.Invoke(StepNumber);
            measure?.Invoke(System.Diagnostics.Stopwatch.GetTimestamp() - started);
        }

        internal bool IsSpawnFree(Vector3 position, Quaternion rotation, HullMotion hull, Collider[] result,
            float forwardClearance = 0f)
        {
            var forward = rotation * Vector3.forward;
            if (hull.Flight is HullFlightProfile flight)
            {
                var half = flight.Size * 0.5f;
                half.z += forwardClearance * 0.5f;
                return physics.OverlapBox(position + forward * (forwardClearance * 0.5f), half, result,
                    rotation, ~0, QueryTriggerInteraction.Ignore) == 0;
            }
            var axis = forward * (hull.LengthMetres * 0.5f - hull.RadiusMetres);
            return physics.OverlapCapsule(position - axis, position + axis + forward * forwardClearance, hull.RadiusMetres,
                result, ~0, QueryTriggerInteraction.Ignore) == 0;
        }

        internal void RemoveDestroyedShip(ShipMotor ship)
        {
            if (!ships.Remove(ship))
                return;

            var hull = ship.Body.gameObject;
            int actor = hull.GetInstanceID();
            actors.Remove(actor);
            activeContacts.RemoveWhere(pair => pair.Item1 == actor || pair.Item2 == actor);
            hull.SetActive(false);
            UnityEngine.Object.Destroy(hull);
        }

        public void BeginNewRun()
        {
            foreach (var ship in ships)
            {
                ship.Body.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(ship.Body.gameObject);
            }
            ships.Clear();
            actors.Clear();
            incomingSpeeds.Clear();
            stepVelocities.Clear();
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
        internal void EnterContact(GameObject first, GameObject second, Collision contact)
        {
            int a = first.GetInstanceID();
            int b = second.GetInstanceID();
            var pair = Sort(a, b);
            endedContacts.Remove(pair);
            bool began = activeContacts.Add(pair);
            if (began)
                startedContacts.Add(pair);

            if (!stepVelocities.TryGetValue(a, out var firstVelocity) ||
                !stepVelocities.TryGetValue(b, out var secondVelocity))
                return;

            bool pending = incomingSpeeds.TryGetValue(pair, out float closing);
            if (!began && !pending)
                return;

            var relative = contact.relativeVelocity;
            var stepStart = secondVelocity.start - firstVelocity.start;
            // Unity 6.3 can report the start-of-step velocity even for a CCD contact.
            // Compare the header to the captured start and account for forces integrated before the solve.
            if ((relative - stepStart).sqrMagnitude <= 1e-6f)
                relative += secondVelocity.change - firstVelocity.change;

            for (int i = 0; i < contact.contactCount; i++)
                closing = Mathf.Max(closing, Vector3.Dot(relative, contact.GetContact(i).normal));
            incomingSpeeds[pair] = closing;
        }

        private void CaptureIncomingVelocities()
        {
            stepVelocities.Clear();
            foreach (var (key, ship) in actors)
            {
                var body = ship.Body;
                var constraints = body.constraints;
                var change = body.GetAccumulatedForce(FixedStep) * (FixedStep / body.mass);
                if ((constraints & RigidbodyConstraints.FreezePositionX) != 0)
                    change.x = 0f;
                if ((constraints & RigidbodyConstraints.FreezePositionY) != 0)
                    change.y = 0f;
                if ((constraints & RigidbodyConstraints.FreezePositionZ) != 0)
                    change.z = 0f;
                stepVelocities.Add(key, (body.linearVelocity, change));
            }
        }

        internal void ExitContact(GameObject first, GameObject second) =>
            endedContacts.Add(Sort(first.GetInstanceID(), second.GetInstanceID()));

        private void PublishContacts()
        {
            activeContacts.ExceptWith(endedContacts);
            endedContacts.Clear();

            foreach (var pair in startedContacts)
            {
                if (incomingSpeeds.TryGetValue(pair, out float closing))
                    ShipContactStarted?.Invoke(actors[pair.Item1], actors[pair.Item2], closing);
                ContactStarted?.Invoke(pair);
            }
            startedContacts.Clear();
            incomingSpeeds.Clear();
            stepVelocities.Clear();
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
