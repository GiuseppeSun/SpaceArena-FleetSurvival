using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using UnityEngine;
using UnityEngine.Profiling;
#if DEVELOPMENT_BUILD
using Unity.Profiling;
#endif
using Clock = System.Diagnostics.Stopwatch;
using Debug = UnityEngine.Debug;

namespace FleetSurvival.Combat
{
    internal sealed class FleetBenchmark : IDisposable
    {
        private const int ActiveTicks = 1500;
        private const int EnduranceTicks = 30000;
        private const long PrivateLimitBytes = 3L * 1024 * 1024 * 1024;
        private readonly MixedRun run;
        private readonly FleetLoadOptions options;
        private readonly FrameTiming[] gpuTiming = new FrameTiming[1];
        private readonly List<(long wall, int step, long presentation)> frames;
        private readonly List<TickSample> ticks;
        private readonly List<MemorySample> memory = new();
        private readonly List<(long wall, int step, ulong timestamp, double ms)> gpu;
        private readonly List<string> errors = new();
        private readonly FleetBenchmarkDigest audit;
#if DEVELOPMENT_BUILD
        private ProfilerRecorder managedAllocations;
        private long managedAllocationBytes;
        private int managedAllocationFrames;
#endif
        private long started, presentation, nextMemory;
        private ulong lastGpuTimestamp;
        private int firstStep, finalStep, reportedMinute;
        private bool finished;
        private readonly int wallLimit;
        private double minimumEffectiveSpeed = 1;
        private int limitedFrames;
        internal int StepsRemaining => finalStep - run.Combat.Movement.StepNumber;

        [Serializable]
        private sealed class RunMetadata
        {
            public string scenario, status, cpu, gpu, graphicsApi, driver, os, unity, quality, pipeline, colorSpace;
            public string[] errors;
            public int logicalCpus, ramMiB, gpuMiB, width, height, msaa, vSync, frameLimit, ships, mounts;
            public int firstStep, finalStep, lastStep, playerLight, playerHeavy, enemyLight, enemyHeavy;
            public int fixedStepMs, cellMetres, seed, limitedFrames;
            public string cameraPosition, cameraRotation;
            public long privateLimitBytes;
            public float renderScale, arenaRadius, timeScale, maxDeltaTime, lightShieldRate, heavyShieldRate, shieldDelay;
            public bool dense, replenish, visible, development, gpuTiming;
            public long clockFrequency, wallTicks;
            public double minimumEffectiveSpeed;
        }

        private struct TickSample
        {
            internal long Wall, Total, Ai, Weapons, Ballistics, Grid, Traverse, Broad, Narrow, Replenish, Raw, Exact;
            internal long Fired, Finished;
            internal int Active, Ships, Mounts, Hits, Blocks, Lost, Replaced, Contacts, ProjectileSlots;
        }

        private struct MemorySample
        {
            internal long Wall, Working, Private, Unity, Reserved, Managed, Heap, MainThreadAllocated;
            internal int Step, Gc0, Gc1, Gc2, Actors, MovementShips, CombatShips, IndexedShips, CameraTargets;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ProcessMemory
        {
            internal uint Size, PageFaults;
            internal UIntPtr PeakWorking, Working, PeakPagedPool, PagedPool, PeakNonPagedPool, NonPagedPool;
            internal UIntPtr PageFile, PeakPageFile, Private;
        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("psapi.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetProcessMemoryInfo(IntPtr process, out ProcessMemory counters, uint size);

        private readonly Transform camera;

        internal FleetBenchmark(MixedRun run, FleetLoadOptions options, Transform camera = null)
        {
            this.run = run;
            this.options = options;
            this.camera = camera;
            bool endurance = options.Scenario == "B04" || options.IsAcceptanceLoad;
            firstStep = endurance ? 0 : -1;
            finalStep = options.IsAcceptanceLoad ? 15000 : endurance ? EnduranceTicks : int.MaxValue;
            if (options.ResearchSteps != 0)
                finalStep = options.ResearchSteps;
            if (options.ResearchAudit)
                audit = new FleetBenchmarkDigest(finalStep);
#if DEVELOPMENT_BUILD
            if (options.IsAcceptanceLoad)
                managedAllocations = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
#endif
            wallLimit = endurance ? 1200 : 180;
            ticks = new List<TickSample>(endurance ? EnduranceTicks : 5000);
            int frameCapacity = endurance ? 120000 : 16000;
            frames = new List<(long, int, long)>(frameCapacity);
            gpu = new List<(long, int, ulong, double)>(options.Visible ? frameCapacity : 0);
            Application.runInBackground = true;
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            Application.logMessageReceived += OnLog;
            run.MeasureSubsystems = true;
            run.Combat.Movement.MeasureStep = RecordTick;
        }

        internal bool BeginFrame()
        {
            if (finished)
                return false;
            long now = Clock.GetTimestamp();
            if (started == 0)
            {
                started = now;
#if FS_TECH_01_PROFILE
                if (options.ResearchProfile)
                    FleetTechProbe.Begin();
#endif
                SampleMemory(0);
                return false;
            }
            else
            {
                long elapsed = now - started;
                int step = run.Combat.Movement.StepNumber;
                frames.Add((elapsed, step, presentation));
                presentation = 0;
#if DEVELOPMENT_BUILD
                if (managedAllocations.Valid && managedAllocations.Count > 0)
                {
                    managedAllocationBytes += managedAllocations.LastValue;
                    managedAllocationFrames++;
                }
#endif
                if (options.Visible && FrameTimingManager.GetLatestTimings(1, gpuTiming) != 0)
                {
                    var timing = gpuTiming[0];
                    if (timing.frameStartTimestamp > lastGpuTimestamp && timing.gpuFrameTime > 0 &&
                        double.IsFinite(timing.gpuFrameTime))
                    {
                        gpu.Add((elapsed, step, timing.frameStartTimestamp, timing.gpuFrameTime));
                        lastGpuTimestamp = timing.frameStartTimestamp;
                    }
                }

                if (errors.Count != 0)
                    return Finish("error", elapsed);
                if (step == finalStep)
                    return Finish("complete", elapsed);
                if (elapsed >= nextMemory)
                {
                    if (SampleMemory(elapsed) >= PrivateLimitBytes)
                        return Finish("memory_limit", elapsed);
                    if (elapsed >= wallLimit * Clock.Frequency)
                        return Finish("wall_limit", elapsed);
                }
            }
            return true;
        }

        internal double LimitDelta(double seconds) =>
            Math.Min(seconds, (finalStep - run.Combat.Movement.StepNumber) * MovementSimulation.StepSeconds);

        internal void EndPresentation(long elapsed) => presentation += elapsed;

        internal void RecordFrameLimit(bool limited)
        {
            if (limited)
                limitedFrames++;
        }

        internal bool MemoryPause() => Finish("memory_pause", Clock.GetTimestamp() - started);

        internal void RecordEffectiveSpeed(double speed) =>
            minimumEffectiveSpeed = Math.Min(minimumEffectiveSpeed, speed);

        internal void Fail(Exception exception)
        {
            Debug.LogException(exception);
            Finish("error", Clock.GetTimestamp() - started);
        }

        private void OnLog(string message, string trace, LogType type)
        {
            if (type is LogType.Error or LogType.Exception or LogType.Assert)
                errors.Add(message + "\n" + trace);
        }

        private void RecordTick(long elapsed)
        {
            var movement = run.Combat.Movement;
            var flights = run.Flights;
            var flight = flights.Metrics;
            int step = movement.StepNumber;
            if (firstStep < 0 && run.Hits > 0)
            {
                firstStep = step;
                finalStep = step + ActiveTicks;
            }

            if (flights.Created != flights.Finished + flights.Count || flights.Tick != step)
                throw new InvalidOperationException($"Projectile accounting failed at step {step}.");
            if (options.Profile.Replenish && (run.LiveShips != options.Profile.Ships ||
                run.LiveMounts != run.MountCount || run.Destroyed != run.Replacements ||
                run.IndexedShips != run.LiveShips || run.Combat.TrackedShipCount != run.LiveShips ||
                movement.ShipCount != run.LiveShips || movement.ActorCount != run.LiveShips))
                throw new InvalidOperationException($"Fleet replacement accounting failed at step {step}.");

            audit?.Record(run, step);
            ticks.Add(new TickSample
            {
                Wall = Clock.GetTimestamp() - started, Total = elapsed, Ai = run.AiTicks, Weapons = run.WeaponTicks,
                Ballistics = flight.Total, Grid = flight.Index, Traverse = flight.Traversal, Broad = flight.Broad,
                Narrow = flight.Narrow, Replenish = run.ReplenishTicks, Raw = flight.Raw, Exact = flight.Exact,
                Fired = flights.Created, Finished = flights.Finished, Active = flights.Count,
                Ships = run.LiveShips, Mounts = run.LiveMounts, Hits = run.Hits, Blocks = run.Blocks,
                Lost = run.Destroyed, Replaced = run.Replacements, Contacts = movement.ActiveContactCount,
                ProjectileSlots = flights.Events.Length
            });
        }

        private long SampleMemory(long elapsed)
        {
            nextMemory = elapsed + Clock.Frequency;
            // Unity's Mono Process counters can return zero in a standalone Windows player.
            ProcessMemory native = default;
            if (Application.platform is RuntimePlatform.WindowsPlayer or RuntimePlatform.WindowsEditor)
                GetProcessMemoryInfo(GetCurrentProcess(), out native, (uint)Marshal.SizeOf<ProcessMemory>());
            var sample = new MemorySample
            {
                Wall = elapsed, Step = run.Combat.Movement.StepNumber, Working = (long)native.Working.ToUInt64(),
                Private = (long)native.Private.ToUInt64(), Unity = Profiler.GetTotalAllocatedMemoryLong(),
                Reserved = Profiler.GetTotalReservedMemoryLong(), Managed = GC.GetTotalMemory(false),
                Heap = Profiler.GetMonoHeapSizeLong(), Gc0 = GC.CollectionCount(0),
                MainThreadAllocated = GC.GetAllocatedBytesForCurrentThread(),
                Actors = run.Combat.Movement.ActorCount, MovementShips = run.Combat.Movement.ShipCount,
                CombatShips = run.Combat.TrackedShipCount, IndexedShips = run.IndexedShips,
                CameraTargets = Presentation.CameraTarget.Count
            };
            if (GC.MaxGeneration >= 1) sample.Gc1 = GC.CollectionCount(1);
            if (GC.MaxGeneration >= 2) sample.Gc2 = GC.CollectionCount(2);
            memory.Add(sample);
            int minute = sample.Step / 3000;
            if (options.Profile.Replenish && minute > reportedMinute)
            {
                reportedMinute = minute;
                Debug.Log($"Fleet benchmark {options.Scenario}: step {sample.Step}, {run.Replacements} replacements, " +
                    $"{run.Flights.Count} active shots, {sample.Private / (1024 * 1024)} MiB private.");
            }
            return Math.Max(sample.Private, sample.Reserved);
        }

        private bool Finish(string status, long elapsed)
        {
            if (finished)
                return false;

            finished = true;
            try
            {
                SampleMemory(elapsed);
                Save(status, elapsed);
                Debug.Log($"Fleet benchmark {options.Scenario} {status}: {run.Combat.Movement.StepNumber} steps, " +
                    $"{run.Flights.Created} shots, {run.Hits} hits, {run.Destroyed} lost, {errors.Count} errors.");
                Application.Quit(status == "complete" ? 0 : 2);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                Application.Quit(3);
            }
            return false;
        }

        private void Save(string status, long elapsed)
        {
            Directory.CreateDirectory(options.Output);
            using (var file = Create("frames.csv"))
            {
                file.WriteLine("wall,step,presentation");
                file.WriteLine("0,0,0");
                foreach (var frame in frames)
                    file.WriteLine(FormattableString.Invariant($"{frame.wall},{frame.step},{frame.presentation}"));
            }

            using (var file = Create("ticks.csv"))
            {
                file.WriteLine("step,wall,total,ai,weapons,ballistics,grid,traverse,broad,narrow,replenish,raw,exact," +
                    "fired,finished,active,ships,mounts,hits,blocks,lost,replaced,contacts,projectile_slots");
                for (int i = 0; i < ticks.Count; i++)
                {
                    var t = ticks[i];
                    file.WriteLine(FormattableString.Invariant(
                        $"{i + 1},{t.Wall},{t.Total},{t.Ai},{t.Weapons},{t.Ballistics},{t.Grid},{t.Traverse},{t.Broad},{t.Narrow},{t.Replenish},{t.Raw},{t.Exact},{t.Fired},{t.Finished},{t.Active},{t.Ships},{t.Mounts},{t.Hits},{t.Blocks},{t.Lost},{t.Replaced},{t.Contacts},{t.ProjectileSlots}"));
                }
            }

            using (var file = Create("memory.csv"))
            {
                file.WriteLine("wall,step,working,private,unity_allocated,unity_reserved,managed_used,managed_heap," +
                    "gc0,gc1,gc2,actors,movement_ships,combat_ships,indexed_ships,camera_targets,main_thread_allocated");
                foreach (var m in memory)
                    file.WriteLine(FormattableString.Invariant(
                        $"{m.Wall},{m.Step},{m.Working},{m.Private},{m.Unity},{m.Reserved},{m.Managed},{m.Heap},{m.Gc0},{m.Gc1},{m.Gc2},{m.Actors},{m.MovementShips},{m.CombatShips},{m.IndexedShips},{m.CameraTargets},{m.MainThreadAllocated}"));
            }

            if (audit != null)
            {
                using var file = Create("audit.csv");
                audit.Save(file);
            }
#if DEVELOPMENT_BUILD
            if (managedAllocationFrames > 0)
            {
                using var file = Create("allocations.csv");
                file.WriteLine("frames,bytes");
                file.WriteLine(FormattableString.Invariant($"{managedAllocationFrames},{managedAllocationBytes}"));
            }
#endif
#if FS_TECH_01_PROFILE
            if (options.ResearchProfile)
            {
                using var file = Create("profile.csv");
                FleetTechProbe.Save(file);
            }
#endif

            if (gpu.Count != 0)
            {
                using var file = Create("gpu.csv");
                file.WriteLine("retrieved_wall,retrieved_step,frame_timestamp,gpu_ms");
                foreach (var g in gpu)
                    file.WriteLine(FormattableString.Invariant($"{g.wall},{g.step},{g.timestamp},{g.ms:R}"));
            }

            var ally = run.LiveStrength(ShipSide.Player).Composition;
            var enemy = run.LiveStrength(ShipSide.Enemy).Composition;
            var pipeline = QualitySettings.renderPipeline ?? UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline;
            var metadata = new RunMetadata
            {
                scenario = options.Scenario, status = status, cpu = SystemInfo.processorType,
                gpu = SystemInfo.graphicsDeviceName, graphicsApi = SystemInfo.graphicsDeviceType.ToString(),
                driver = SystemInfo.graphicsDeviceVersion, os = SystemInfo.operatingSystem,
                unity = Application.unityVersion, quality = QualitySettings.names[QualitySettings.GetQualityLevel()],
                pipeline = pipeline?.name, colorSpace = QualitySettings.activeColorSpace.ToString(),
                logicalCpus = SystemInfo.processorCount, ramMiB = SystemInfo.systemMemorySize,
                gpuMiB = SystemInfo.graphicsMemorySize, width = Screen.width, height = Screen.height,
                msaa = pipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset urp ? urp.msaaSampleCount : 0,
                renderScale = pipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset asset ? asset.renderScale : 1f,
                vSync = QualitySettings.vSyncCount, frameLimit = Application.targetFrameRate,
                arenaRadius = run.ArenaRadius, fixedStepMs = MixedGun.StepMilliseconds, cellMetres = 128,
                timeScale = Time.timeScale, maxDeltaTime = Time.maximumDeltaTime,
                lightShieldRate = run.Lead.Motor.Snapshot.Stats.ShieldRecoveryPerSecond,
                heavyShieldRate = run.Frigate.Motor.Snapshot.Stats.ShieldRecoveryPerSecond,
                shieldDelay = run.Lead.Motor.Snapshot.Stats.ShieldRecoveryDelaySeconds,
                ships = options.Profile.Ships, mounts = run.MountCount, firstStep = firstStep,
                finalStep = finalStep, lastStep = run.Combat.Movement.StepNumber,
                playerLight = ally.Fighters, playerHeavy = ally.Frigates, enemyLight = enemy.Fighters,
                enemyHeavy = enemy.Frigates, dense = options.Profile.Dense, replenish = options.Profile.Replenish,
                visible = options.Visible, development = Debug.isDebugBuild, gpuTiming = gpu.Count != 0,
                clockFrequency = Clock.Frequency, wallTicks = elapsed, errors = errors.ToArray(),
                minimumEffectiveSpeed = minimumEffectiveSpeed, limitedFrames = limitedFrames,
                seed = options.Profile.SpawnSeed ?? -1, privateLimitBytes = PrivateLimitBytes,
                cameraPosition = camera == null ? null : camera.position.ToString("F3"),
                cameraRotation = camera == null ? null : camera.rotation.ToString("F5")
            };
            File.WriteAllText(Path.Combine(options.Output, "run.json"), JsonUtility.ToJson(metadata, true));
        }

        private StreamWriter Create(string name) => new(Path.Combine(options.Output, name));

        public void Dispose()
        {
#if DEVELOPMENT_BUILD
            if (managedAllocations.Valid)
                managedAllocations.Dispose();
#endif
#if FS_TECH_01_PROFILE
            if (options.ResearchProfile)
                FleetTechProbe.Stop();
#endif
            Application.logMessageReceived -= OnLog;
            run.Combat.Movement.MeasureStep = null;
        }
    }
}
