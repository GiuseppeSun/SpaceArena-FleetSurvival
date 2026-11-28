using System;
using System.Runtime.InteropServices;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.Combat
{
    internal sealed class MemoryPressure
    {
        private const ulong MiB = 1024 * 1024;
        private readonly Func<ulong?> availableCommit;
        private long nextSample;
        private bool critical;

        internal MemoryPressure(Func<ulong?> availableCommit = null) =>
            this.availableCommit = availableCommit ?? ReadAvailableCommit;

        internal bool Poll()
        {
            long now = Clock.GetTimestamp();
            if (now >= nextSample)
            {
                nextSample = now + Clock.Frequency;
                var available = availableCommit();
                if (available.HasValue)
                    critical = available.Value <= (critical ? 768UL : 512UL) * MiB;
            }
            return critical;
        }

        internal bool CanResume()
        {
            var available = availableCommit();
            if (!available.HasValue || available.Value <= 768 * MiB)
                return false;
            critical = false;
            return true;
        }

        private static ulong? ReadAvailableCommit()
        {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            if (GlobalMemoryStatusEx(ref status))
                return status.AvailablePageFile;
#endif
            return null;
        }

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatus
        {
            internal uint Length, Load;
            internal ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile;
            internal ulong TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
        }

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
#endif
    }
}
