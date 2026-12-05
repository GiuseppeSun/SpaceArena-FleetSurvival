using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.Combat
{
    internal enum P3PilotMetric { Input, Motor, Transition, Camera, Hud }

    internal sealed class P3PilotMeasurements
    {
        private readonly List<(P3PilotMetric Metric, long Duration, long Bytes)> samples;

        internal P3PilotMeasurements(int capacity) => samples = new(capacity);

        internal Measurement Begin(P3PilotMetric metric) => new(this, metric);

        internal readonly struct Measurement : IDisposable
        {
            private readonly P3PilotMeasurements owner;
            private readonly P3PilotMetric metric;
            private readonly long time, bytes;

            internal Measurement(P3PilotMeasurements owner, P3PilotMetric metric)
            {
                this.owner = owner;
                this.metric = metric;
                bytes = GC.GetAllocatedBytesForCurrentThread();
                time = Clock.GetTimestamp();
            }

            public void Dispose()
            {
                if (owner != null && owner.samples.Count < owner.samples.Capacity)
                    owner.samples.Add((metric, Clock.GetTimestamp() - time, GC.GetAllocatedBytesForCurrentThread() - bytes));
            }
        }

        internal string Results()
        {
            var result = new StringBuilder();
            double us = 1_000_000d / Clock.Frequency;
            foreach (var group in samples.GroupBy(sample => sample.Metric))
            {
                var sorted = group.Select(sample => sample.Duration).OrderBy(value => value).ToArray();
                int p95 = (int)Math.Ceiling(sorted.Length * 0.95) - 1;
                result.AppendLine(FormattableString.Invariant(
                    $"C5-PROFILE {group.Key} samples={sorted.Length} meanUs={sorted.Average() * us:F4} p95Us={sorted[p95] * us:F4} bytes={group.Sum(sample => sample.Bytes)} maxBytes={group.Max(sample => sample.Bytes)}"));
            }
            result.AppendLine("phase,microseconds,managed_bytes");
            foreach (var (phase, duration, bytes) in samples)
                result.AppendLine(FormattableString.Invariant($"{phase},{duration * us:F4},{bytes}"));
            return result.ToString();
        }
    }
}
