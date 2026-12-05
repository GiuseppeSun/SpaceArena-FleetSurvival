using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Profiling;
using UnityEngine;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private PreviewTrace previewTrace;
        private bool previewTraceUnattended;

        private sealed class PreviewTrace
        {
            internal readonly List<TraceTick> Ticks = new(768);
            internal readonly List<TraceFrame> Frames = new(4096);
            internal bool Measure;
            internal long GuiClock;
            internal P3ManeuverMetrics Previous;
            internal double Start;
        }

        private struct TraceTick
        {
            internal double Wall;
            internal int Tick, ClassF, ClassD, ClassC, ClassU, ClassO, ClassE, ClassA;
            internal int Ordinary, Guided, Mounts, Plans;
            internal long Cost, Strategic, Local, Orders, Groups, Battle, Weapon, C2, Threat, Navigation, Index;
            internal long Candidates, Exact, FuseQueries, FuseExact, Legs, Options, Evasions, Avoidances, Path, Fuse, Risk;
        }

        private struct TraceFrame
        {
            internal int First, Steps, Collections;
            internal bool Focused;
            internal double Delta, DebtBefore, DebtAfter, Unadmitted;
            internal long Advance, Gui, Bytes;
        }

        private void AdvanceTracedPreviewFrame()
        {
            var trace = previewTrace;
            if (!trace.Measure)
            {
                AdvancePreviewFrame();
                return;
            }
            int before = run.Movement.StepNumber;
            double debt = run.Movement.QueuedSeconds;
            long start = Clock.GetTimestamp();
            AdvancePreviewFrame();
            long elapsed = Clock.GetTimestamp() - start;
            if (trace.Frames.Count < trace.Frames.Capacity)
            {
                trace.Frames.Add(new TraceFrame
                {
                    First = before + 1,
                    Steps = run.Movement.StepNumber - before,
                    Focused = Application.isFocused,
                    DebtBefore = debt,
                    DebtAfter = run.Movement.QueuedSeconds,
                    Unadmitted = previewUnadmittedSeconds,
                    Advance = elapsed,
                    Delta = Time.unscaledDeltaTime,
                    Gui = trace.GuiClock,
                    Collections = GC.CollectionCount(0),
                    Bytes = -1
                });
            }
            trace.GuiClock = 0;
        }

        private void DrawTracedPreview()
        {
            var trace = previewTrace;
            long start = Clock.GetTimestamp();
            try { DrawPreview(); }
            finally { trace.GuiClock += Clock.GetTimestamp() - start; }
        }

        private void RecordTraceTick(long elapsed)
        {
            var trace = previewTrace;
            if (!trace.Measure || trace.Ticks.Count >= trace.Ticks.Capacity)
                return;
            var c1 = previewBattle.Ai.Metrics;
            var c2 = weaponRun.Maneuvers.Metrics;
            var previous = trace.Previous;
            var battle = weaponRun.BattleMetrics;
            var sample = new TraceTick
            {
                Wall = Time.realtimeSinceStartupAsDouble - trace.Start,
                Tick = run.Movement.StepNumber, Cost = elapsed,
                Ordinary = weaponRun.Flights.Count - weaponRun.Flights.GuidedCount, Guided = weaponRun.Flights.GuidedCount,
                Mounts = battle.Installations, Plans = c2.PlannedThisTick, C2 = c2.LastTickTime,
                Strategic = c1.LastStrategicTime, Local = c1.LastLocalTime,
                Orders = previewBattle.Ai.OrderMetrics.LastTicks, Groups = previewBattle.Groups.Metrics.LastTicks,
                Battle = battle.BattleTime, Weapon = battle.WeaponTime,
                Threat = c2.ThreatTime - previous.ThreatTime, Navigation = c2.GeometryTime - previous.GeometryTime,
                Index = c2.IndexTime - previous.IndexTime, Candidates = c2.Candidates - previous.Candidates,
                Exact = c2.Exact - previous.Exact, FuseQueries = c2.FuseQueries - previous.FuseQueries,
                FuseExact = c2.FuseExact - previous.FuseExact, Legs = c2.PredictionLegs - previous.PredictionLegs,
                Options = c2.EvasionOptions - previous.EvasionOptions, Evasions = c2.Evasions - previous.Evasions,
                Avoidances = c2.Avoidances - previous.Avoidances, Path = c2.PathTime - previous.PathTime,
                Fuse = c2.FuseTime - previous.FuseTime, Risk = c2.RiskTime - previous.RiskTime
            };
            foreach (var ship in previewBattle.Ships)
            {
                if (ship.Motor.Snapshot.Resources.LifeStatus != Core.ShipLifeStatus.Alive)
                    continue;
                switch (ship.Template.Hull.Class)
                {
                    case FleetHullClass.F: sample.ClassF++; break;
                    case FleetHullClass.D: sample.ClassD++; break;
                    case FleetHullClass.C: sample.ClassC++; break;
                    case FleetHullClass.U: sample.ClassU++; break;
                    case FleetHullClass.O: sample.ClassO++; break;
                    case FleetHullClass.E: sample.ClassE++; break;
                    case FleetHullClass.A: sample.ClassA++; break;
                }
            }
            trace.Previous = c2;
            trace.Ticks.Add(sample);
        }

        private IEnumerator TracePreview(int count, string directory, bool showHud, bool unattended)
        {
            previewTraceUnattended = unattended;
            if (unattended)
                Application.runInBackground = true;
            Directory.CreateDirectory(directory);
            previewScenario = count == 11 ? 1 : 5;
            previewLoad = count;
            LoadPreviewRecipe();
            if (count == 66)
                previewDraft = HeavySoakDraft();
            if (!LaunchPreview())
            {
                Debug.LogError(previewMessage);
                Application.Quit(1);
                yield break;
            }
            var trace = new PreviewTrace();
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            if (unattended)
                pilot.SetFocus(true);
            double focusDeadline = Time.realtimeSinceStartupAsDouble + 12;
            while (!pilot.Focused && Time.realtimeSinceStartupAsDouble < focusDeadline)
                yield return null;
            if (!pilot.Focused)
            {
                Debug.LogError("Preview trace requires a focused Player window.");
                Application.Quit(1);
                yield break;
            }
            WriteTraceRoster(directory);
            previewDiagnostics = showHud;
            yield return null;
            StepGuided(50);
            yield return null; // Drain the frame that performed the synchronous warmup.

            previewTrace = trace;
            double deadline = Time.realtimeSinceStartupAsDouble + 90;
            int startTick = run.Movement.StepNumber, endTick = startTick + 600;
            using var memory = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
            trace.Start = Time.realtimeSinceStartupAsDouble;
            int collections = GC.CollectionCount(0);
            trace.Previous = weaponRun.Maneuvers.Metrics;
            weaponRun.Maneuvers.TraceTimings = true;
            trace.Measure = true;
            run.Movement.MeasureStep += RecordTraceTick;
            pilot.SetPaused(false);
            while (run.Movement.StepNumber < endTick && previewBattle.Result == P3PreviewResult.Running &&
                pilot.Focused && Time.realtimeSinceStartupAsDouble < deadline)
            {
                yield return null;
                if (memory.Valid && trace.Frames.Count > 0)
                {
                    var frame = trace.Frames[^1];
                    frame.Bytes = memory.LastValue;
                    trace.Frames[^1] = frame;
                }
            }
            run.Movement.MeasureStep -= RecordTraceTick;
            weaponRun.Maneuvers.TraceTimings = false;
            previewTrace = null;
            int steps = run.Movement.StepNumber - startTick;
            double wall = Time.realtimeSinceStartupAsDouble - trace.Start;
            int gc = GC.CollectionCount(0) - collections;
            WriteTrace(directory, trace);
            File.WriteAllText(Path.Combine(directory, "summary.txt"), FormattableString.Invariant(
                $"ships={count};seed={previewBattle.Seed};warmup={startTick};ticks={steps};wall={wall:F6};tempo={steps * 0.02 / wall:F5};gc={gc};development={Debug.isDebugBuild};focus={pilot.Focused};live={previewBattle.Live[0]},{previewBattle.Live[1]};volleys={previewBattle.Volleys.Sum()};hits={previewBattle.Hits.Sum()};result={previewBattle.Result};hud={showHud};unattended={unattended}\n"));
            Application.Quit(pilot.Focused && (steps >= 600 || previewBattle.Result != P3PreviewResult.Running) ? 0 : 1);
        }

        private void WriteTraceRoster(string directory)
        {
            using var output = File.CreateText(Path.Combine(directory, "roster.tsv"));
            output.WriteLine("id\tside\tclass\tname\tprofile\tposition\torientation\tvelocity\tgroup\torder\tweapons\tmodules");
            foreach (var entry in previewBattle.Ships)
            {
                var ship = entry.Motor.Snapshot;
                var pose = ship.Kinematics;
                var kit = entry.Template;
                var active = previewBattle.Ai.CaptureOrders(ship.Id)?.Active;
                var mounts = string.Join("|", kit.Weapons.Select(mount => string.Join("/", mount.Select(model => model?.Id.Value ?? "-"))));
                var modules = string.Join("|", kit.Equipment.Select(module => $"{module.Model.Id}@{module.Anchor}:{module.Rotation}"));
                output.WriteLine($"{ship.Id.Value}\t{ship.Side}\t{kit.Hull.Class}\t{kit.Name}\t{kit.Profile.Id}\t" +
                    $"{pose.Position.ToString("R")}\t{pose.Orientation.ToString("R")}\t{pose.LinearVelocity.ToString("R")}\t" +
                    $"{previewBattle.Groups.GroupOf(ship.Id).Value}\t{active?.Kind}\t{mounts}\t{modules}");
            }
        }

        private static void WriteTrace(string directory, PreviewTrace trace)
        {
            double ms = 1000.0 / Clock.Frequency;
            using var ticks = File.CreateText(Path.Combine(directory, "ticks.csv"));
            ticks.WriteLine("tick,wallS,ms,c1StrategicMs,c1LocalMs,c3Ms,c4Ms,battleMs,weaponMs,c2Ms,threatInclusiveMs,navigationGeometryMs,indexMs,F,D,C,U,O,E,A,ordinary,guided,mounts,plans,candidates,exact,fuseQueries,fuseExact,legs,options,evasions,avoidances,pathMs,fuseMs,riskMs");
            foreach (var s in trace.Ticks)
                ticks.WriteLine(FormattableString.Invariant(
                    $"{s.Tick},{s.Wall:F6},{s.Cost * ms:F6},{s.Strategic * ms:F6},{s.Local * ms:F6},{s.Orders * ms:F6},{s.Groups * ms:F6},{s.Battle * ms:F6},{s.Weapon * ms:F6},{s.C2 * ms:F6},{s.Threat * ms:F6},{s.Navigation * ms:F6},{s.Index * ms:F6},{s.ClassF},{s.ClassD},{s.ClassC},{s.ClassU},{s.ClassO},{s.ClassE},{s.ClassA},{s.Ordinary},{s.Guided},{s.Mounts},{s.Plans},{s.Candidates},{s.Exact},{s.FuseQueries},{s.FuseExact},{s.Legs},{s.Options},{s.Evasions},{s.Avoidances},{s.Path * ms:F6},{s.Fuse * ms:F6},{s.Risk * ms:F6}"));
            using var frames = File.CreateText(Path.Combine(directory, "frames.csv"));
            frames.WriteLine("firstTick,steps,inputDeltaMs,advanceMs,queuedBeforeMs,queuedAfterMs,previousGuiMs,gcGeneration0,allocatedBytes,focused,unadmittedSeconds");
            foreach (var s in trace.Frames)
                frames.WriteLine(FormattableString.Invariant(
                    $"{s.First},{s.Steps},{s.Delta * 1000:F6},{s.Advance * ms:F6},{s.DebtBefore * 1000:F6},{s.DebtAfter * 1000:F6},{s.Gui * ms:F6},{s.Collections},{s.Bytes},{s.Focused},{s.Unadmitted:F6}"));
        }
    }
}
