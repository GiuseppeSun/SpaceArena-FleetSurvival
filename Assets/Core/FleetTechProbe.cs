#if FS_TECH_01_PROFILE
using System;
using System.Diagnostics;
using System.IO;

namespace FleetSurvival.Core
{
    // Main-thread-only instrumentation compiled into the separate research Player.
    public readonly struct FleetTechProbe : IDisposable
    {
        public enum Section
        {
            ContactSnapshot, TargetSelection, Navigation, LeadSolver, CandidateRefresh, BlockerCollection,
            FiringLine, MountTracking, WeaponResolve, Movement, ShipRemoval, Replacements, ShipViewLifecycle,
            ShipViewRender, ProjectileRender, Hud
        }

        private static readonly (long ticks, long calls)[] totals = new (long, long)[Enum.GetValues(typeof(Section)).Length];
        private static bool enabled;
        private readonly long start;
        private readonly Section section;

        public FleetTechProbe(Section section)
        {
            this.section = section;
            start = enabled ? Stopwatch.GetTimestamp() : 0;
        }

        public void Dispose()
        {
            if (start == 0)
                return;
            ref var total = ref totals[(int)section];
            total.ticks += Stopwatch.GetTimestamp() - start;
            total.calls++;
        }

        public static void Begin()
        {
            Array.Clear(totals, 0, totals.Length);
            enabled = true;
        }

        public static void Stop() => enabled = false;

        public static void Save(StreamWriter file)
        {
            Stop();
            file.WriteLine("section,clock_ticks,calls");
            foreach (Section section in Enum.GetValues(typeof(Section)))
            {
                var total = totals[(int)section];
                file.WriteLine(FormattableString.Invariant($"{section},{total.ticks},{total.calls}"));
            }
        }
    }
}
#endif
