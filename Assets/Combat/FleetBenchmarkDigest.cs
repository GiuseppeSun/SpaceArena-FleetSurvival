using System;
using System.IO;
using FleetSurvival.Ballistics;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.Combat
{
    // Diagnostic only. Bitwise checkpoints are intended for the same Player backend and machine.
    internal sealed class FleetBenchmarkDigest
    {
        private const int CheckpointInterval = 100;
        private const ulong InitialHash = 14695981039346656037UL;
        private readonly (ulong events, ulong state)[] samples;
        private ulong events = InitialHash;
        private int measured;

        internal FleetBenchmarkDigest(int steps) => samples = new (ulong, ulong)[steps];

        internal void Record(MixedRun run, int step)
        {
            var flights = run.Flights;
            Add(ref events, step);
            for (int i = 0; i < flights.EventCount; i++)
            {
                ref readonly var end = ref flights.Events[i];
                Add(ref events, end.Target.Value);
                Add(ref events, (int)end.Reason);
                Add(ref events, BitConverter.DoubleToInt64Bits(end.Time));
                Add(ref events, end.Shot);
            }

            ulong state = 0;
            if (step % CheckpointInterval == 0 || step == samples.Length)
            {
                state = InitialHash;
                foreach (var participant in run.Participants)
                {
                    var ship = participant.Motor.Snapshot;
                    var pose = ship.Kinematics;
                    Add(ref state, ship.Id.Value);
                    Add(ref state, pose.Position);
                    Add(ref state, pose.LinearVelocity);
                    Add(ref state, pose.AngularVelocity);
                    Add(ref state, pose.Orientation.x);
                    Add(ref state, pose.Orientation.y);
                    Add(ref state, pose.Orientation.z);
                    Add(ref state, pose.Orientation.w);
                    Add(ref state, ship.Resources.Hull);
                    Add(ref state, ship.Resources.Shield);
                    Add(ref state, ship.Resources.WeaponEnergyJoules);
                    Add(ref state, participant.Ai.Target.Value);
                    Add(ref state, (int)participant.Ai.Maneuver);
                    foreach (var mount in participant.Battery.Mounts)
                    {
                        Add(ref state, mount.Target.Value);
                        Add(ref state, mount.LocalDirection);
                        Add(ref state, mount.NextShotStep);
                        Add(ref state, mount.ReadySince);
                    }
                }
                for (int i = 0; i < flights.Count; i++)
                    Add(ref state, flights.At(i));
            }
            samples[step - 1] = (events, state);
            measured = step;
        }

        internal void Save(StreamWriter file)
        {
            file.WriteLine("step,events,state");
            for (int i = 0; i < measured; i++)
                file.WriteLine(FormattableString.Invariant(
                    $"{i + 1},{samples[i].events:x16},{samples[i].state:x16}"));
        }

        private static void Add(ref ulong hash, long value) =>
            hash = unchecked((hash ^ (ulong)value) * 1099511628211UL);

        private static void Add(ref ulong hash, float value) => Add(ref hash, (long)BitConverter.SingleToInt32Bits(value));

        private static void Add(ref ulong hash, Vector3 value)
        {
            Add(ref hash, value.x);
            Add(ref hash, value.y);
            Add(ref hash, value.z);
        }

        private static void Add(ref ulong hash, double3 value)
        {
            Add(ref hash, BitConverter.DoubleToInt64Bits(value.x));
            Add(ref hash, BitConverter.DoubleToInt64Bits(value.y));
            Add(ref hash, BitConverter.DoubleToInt64Bits(value.z));
        }

        private static void Add(ref ulong hash, in Projectile shot)
        {
            Add(ref hash, shot.Id.Value);
            Add(ref hash, shot.Source.Value);
            Add(ref hash, (int)shot.Origin);
            Add(ref hash, (int)shot.Style);
            Add(ref hash, (int)shot.Side);
            Add(ref hash, shot.Position);
            Add(ref hash, shot.Velocity);
            Add(ref hash, BitConverter.DoubleToInt64Bits(shot.Lifetime));
            Add(ref hash, shot.Shield);
            Add(ref hash, shot.Hull);
        }
    }
}
