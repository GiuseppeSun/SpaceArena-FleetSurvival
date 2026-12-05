using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Unity.Profiling;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.Combat
{
    internal enum P3PilotMetric { Input, Motor, Transition, Camera, Hud }

    internal sealed class P3PilotMeasurements : IDisposable
    {
        private readonly List<(P3PilotMetric Metric, long Duration, long Bytes)> samples;
        private ProfilerRecorder allocation = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");

        internal P3PilotMeasurements(int capacity) => samples = new(capacity);

        internal Measurement Begin(P3PilotMetric metric) => new(this, metric);

        private long Allocated => allocation.Valid ? allocation.CurrentValue : -1;

        internal readonly struct Measurement : IDisposable
        {
            private readonly P3PilotMeasurements owner;
            private readonly P3PilotMetric metric;
            private readonly long time, bytes;

            internal Measurement(P3PilotMeasurements owner, P3PilotMetric metric)
            {
                this.owner = owner;
                this.metric = metric;
                bytes = owner.Allocated;
                time = Clock.GetTimestamp();
            }

            public void Dispose()
            {
                if (owner != null && owner.samples.Count < owner.samples.Capacity)
                {
                    long elapsed = Clock.GetTimestamp() - time;
                    long after = owner.Allocated;
                    owner.samples.Add((metric, elapsed, bytes < 0 || after < bytes ? -1 : after - bytes));
                }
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
                var measured = group.Where(sample => sample.Bytes >= 0).ToArray();
                long bytes = measured.Length == 0 ? -1 : measured.Sum(sample => sample.Bytes);
                long maxBytes = measured.Length == 0 ? -1 : measured.Max(sample => sample.Bytes);
                result.AppendLine(FormattableString.Invariant(
                    $"C5-PROFILE {group.Key} samples={sorted.Length} meanUs={sorted.Average() * us:F4} p95Us={sorted[p95] * us:F4} bytes={bytes} maxBytes={maxBytes}"));
            }
            result.AppendLine("phase,microseconds,managed_bytes");
            foreach (var (phase, duration, bytes) in samples)
                result.AppendLine(FormattableString.Invariant($"{phase},{duration * us:F4},{bytes}"));
            return result.ToString();
        }

        public void Dispose() => allocation.Dispose();
    }
}
