using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using FleetSurvival.Core;
using Unity.Profiling;
using UnityEngine;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private void StartPreviewVerification(string[] args)
        {
            int check = Array.IndexOf(args, "-fleet-preview-check");
            int profile = Array.IndexOf(args, "-fleet-preview-profile");
            int trace = Array.IndexOf(args, "-fleet-preview-trace");
            int soak = Array.IndexOf(args, "-fleet-preview-soak");
            if (check >= 0 && check + 1 < args.Length)
                StartCoroutine(VerifyPreview(args[check + 1]));
            else if (profile >= 0 && profile + 2 < args.Length && int.TryParse(args[profile + 1], out int count) &&
                Array.IndexOf(PreviewLoads, count) >= 0)
                StartCoroutine(ProfilePreview(count, args[profile + 2]));
            else if (trace >= 0 && trace + 2 < args.Length && int.TryParse(args[trace + 1], out int traceCount) &&
                (traceCount is 11 or 66 || Array.IndexOf(PreviewLoads, traceCount) >= 0))
                StartCoroutine(TracePreview(traceCount, args[trace + 2], Array.IndexOf(args, "-fleet-preview-trace-hud") >= 0,
                    Array.IndexOf(args, "-fleet-preview-trace-unattended") >= 0));
            else if (soak >= 0 && soak + 2 < args.Length &&
                args[soak + 1] is "historical" or "heavy" or "repeat" or "interactive")
                StartCoroutine(SoakPreview(args[soak + 1], args[soak + 2]));
        }

        private IEnumerator VerifyPreview(string directory)
        {
            Directory.CreateDirectory(directory);
            yield return CaptureAiScreenshot(Path.Combine(directory, "01-setup.bmp"));
            if (!VerifyPreviewStart(directory)) yield break;
            yield return CaptureAiScreenshot(Path.Combine(directory, "02-tactical.bmp"));

            var battle = previewBattle;
            var player = battle.Ships.Where(ship => ship.Template.Side == ShipSide.Player).ToArray();
            var first = player[0];
            var firstEnemy = battle.Ships.First(ship => ship.Template.Side == ShipSide.Enemy);
            if (!PreviewCheck(battle.Ai.IssueOrder(first.Id, new P3OrderRequest(P3OrderKind.MoveTo, point: Vector3.zero),
                P3OrderMode.Replace), "C3 move", directory)) yield break;
            var groupId = battle.Groups.GroupOf(first.Id);
            if (!PreviewCheck(groupId.IsValid && battle.Groups.IssueGroup(groupId, new P3OrderRequest(P3OrderKind.AttackTarget,
                firstEnemy.Id), P3OrderMode.Replace) && battle.Groups.IssueFleet(ShipSide.Player, new P3OrderRequest(P3OrderKind.AttackEnemies),
                P3OrderMode.Replace), "C4 group and fleet order", directory)) yield break;
            pilot.RequestPilot(first.Id);
            StepGuided(1);
            if (!PreviewCheck(pilot.PilotedCarrier == first.Id && pilot.Mode == P3CameraMode.ManualFirstPerson,
                "C5 pilot", directory)) yield break;
            pilot.ToggleManualView();
            if (!PreviewCheck(pilot.Mode == P3CameraMode.ManualThirdPerson, "C5 third person", directory)) yield break;
            yield return CaptureAiScreenshot(Path.Combine(directory, "03-manual.bmp"));
            pilot.RequestPilot(player[1].Id);
            StepGuided(1);
            if (!PreviewCheck(pilot.PilotedCarrier == player[1].Id, "C5 transfer", directory)) yield break;
            pilot.SetFocus(false);
            if (!PreviewCheck(run.Movement.Paused && !pilot.InputActive && !pilot.Trigger, "C5 focus contract", directory)) yield break;
            pilot.SetFocus(true);
            pilot.RequestRelease();
            StepGuided(1);
            if (!PreviewCheck(!pilot.PilotedCarrier.IsValid && pilot.Mode == P3CameraMode.TacticalObserver, "C5 release", directory)) yield break;

            if (!PreviewCheck(battle.Combat.QueueP3DiagnosticHit(first.Id, first.Motor.Snapshot.Stats.MaxShield * 2,
                first.Motor.Snapshot.Stats.MaxHull * 3), "diagnostic loss queued", directory)) yield break;
            battle.RecordIntervention($"Запрошена потеря · #{first.Id.Value}");
            StepGuided(1);
            if (!PreviewCheck(pilot.SelectedCarrier == player[1].Id && PreviewSelection?.Motor == player[1].Motor &&
                AiName(first.Id) == "Нет цели" && pilot.Mode == P3CameraMode.TacticalObserver && !pilot.InputActive,
                "selected loss repairs live HUD context", directory)) yield break;
            var vacancy = battle.Groups.Capture(groupId).Slots.FirstOrDefault(slot => slot.Reserved && slot.Preset == first.Template.Id);
            if (!PreviewCheck(vacancy.Reserved &&
                battle.TryReinforce(first.Template, out var _, out var assigned, out _) && assigned == groupId &&
                battle.Groups.Capture(groupId).Slots.Any(slot => slot.Id == vacancy.Id && !slot.Reserved),
                "C4 exact reinforcement and vacancy", directory)) yield break;
            var arrival = battle.Ships.Last();
            DisplayPreviewShip(arrival);
            if (!PreviewCheck(arrival.Id != first.Id && arrival.Template.Id == first.Template.Id &&
                arrival.Motor.Snapshot.Resources.Hull == arrival.Motor.Snapshot.Stats.MaxHull, "new full carrier", directory)) yield break;
            battle.Stop();
            yield return CaptureAiScreenshot(Path.Combine(directory, "04-result.bmp"));
            var draft = previewDraft;
            var name = draft.Templates[0].Name;
            int total = battle.Initial.Sum();
            if (!PreviewCheck(LaunchPreview() && previewBattle != battle && previewBattle.Seed == battle.Seed &&
                previewBattle.Live.Sum() == total && previewBattle.Interventions.Count == 0 &&
                run.Movement.Paused && run.Movement.StepNumber == 0, "fresh retry", directory)) yield break;
            ClearPreviewBattle();
            if (!PreviewCheck(previewDraft == draft && previewDraft.Templates[0].Name == name, "edit retains recipe", directory)) yield break;
            File.AppendAllText(Path.Combine(directory, "preview-check.txt"), "PASS Combat Preview lifecycle" + Environment.NewLine);
            Debug.Log("FS-COMBAT-PREVIEW-01 lifecycle PASS");
            Application.Quit(0);
        }

        private bool VerifyPreviewStart(string directory)
        {
            return PreviewCheck(LaunchPreview() && run.Movement.Paused && run.Movement.StepNumber == 0 &&
                pilot.Focused && pilot.Mode == P3CameraMode.TacticalObserver && ships.Count == previewDraft.Templates.Sum(item => item.Count),
                previewMessage ?? "paused start", directory);
        }

        private static bool PreviewCheck(bool success, string check, string directory)
        {
            File.AppendAllText(Path.Combine(directory, "preview-check.txt"), $"{(success ? "PASS" : "FAIL")} {check}{Environment.NewLine}");
            if (success) return true;
            Debug.LogError($"FS-COMBAT-PREVIEW-01 failed {check}");
            Application.Quit(1);
            return false;
        }

        private IEnumerator ProfilePreview(int count, string path)
        {
            previewScenario = 5;
            previewLoad = count;
            LoadPreviewRecipe();
            if (!LaunchPreview())
            {
                Debug.LogError(previewMessage);
                Application.Quit(1);
                yield break;
            }
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            yield return null;
            var steps = new List<double>(750);
            var frames = new List<double>(950);
            var allocated = new List<double>(950);
            using var memory = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
            if (!pilot.Focused)
            {
                Debug.LogError("FS-COMBAT-PREVIEW-01 profiling requires a focused Player window.");
                Application.Quit(1);
                yield break;
            }
            pilot.SetPaused(false);
            double deadline = Time.realtimeSinceStartupAsDouble + 90;
            while (run.Movement.StepNumber < 50 && previewBattle.Result == P3PreviewResult.Running &&
                Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;
            int startTick = run.Movement.StepNumber;
            int[] collections = { GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2) };
            double start = Time.realtimeSinceStartupAsDouble;
            run.Movement.MeasureStep = elapsed => steps.Add(elapsed * 1000.0 / Clock.Frequency);
            while (run.Movement.StepNumber < startTick + 600 && previewBattle.Result == P3PreviewResult.Running &&
                Time.realtimeSinceStartupAsDouble < deadline)
            {
                yield return null;
                frames.Add(Time.unscaledDeltaTime * 1000.0);
                if (memory.Valid) allocated.Add(memory.LastValue);
            }
            run.Movement.MeasureStep = null;
            double seconds = Time.realtimeSinceStartupAsDouble - start;
            int tickCount = run.Movement.StepNumber - startTick;
            string metrics = FormattableString.Invariant($"ships={count};seed={previewBattle.Seed};ticks={tickCount};wallSeconds={seconds:F3};tempo={tickCount * 0.02 / seconds:F3};frames={frames.Count};") +
                $"stepsMs={PreviewQuantiles(steps)};frameMs={PreviewQuantiles(frames)};allocatedBytesPerFrame={PreviewQuantiles(allocated)};" +
                $"gc={string.Join(",", collections.Select((previous, generation) => GC.CollectionCount(generation) - previous))};" +
                $"live={string.Join(",", previewBattle.Live)};volleys={previewBattle.Volleys.Sum()};hits={previewBattle.Hits.Sum()};development={Debug.isDebugBuild}";
            File.WriteAllText(path, metrics + Environment.NewLine);
            Debug.Log($"FS-COMBAT-PREVIEW-01 profile {metrics}");
            Application.Quit(tickCount > 0 ? 0 : 1);
        }

        private static string PreviewQuantiles(List<double> data)
        {
            if (data.Count == 0) return "unavailable";
            data.Sort();
            double Percentile(double p) => data[Mathf.Clamp((int)Math.Ceiling(p * data.Count) - 1, 0, data.Count - 1)];
            return string.Join(",", new[] { data.Average(), Percentile(0.95), Percentile(0.99), data[^1] }
                .Select(value => value.ToString("F4", CultureInfo.InvariantCulture)));
        }
    }
}
