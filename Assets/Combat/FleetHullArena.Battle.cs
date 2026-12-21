using System;
using System.IO;
using FleetSurvival.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private G1Options options;
        private G1Catalog catalog;
        private G1Clock tempo = new();
        private bool hidden, settings, diagnostics, yardOpen, waitingForRelease, dirty;
        private int binding = -1, conflict = -1;
        private string settingsFile;
        private readonly System.Diagnostics.Stopwatch tickTimer = new();
        private bool Modal => settings || yardOpen || exitBlocked;
        private string T(string key, params object[] args) =>
            (catalog ??= new G1Catalog(Path.Combine(Application.streamingAssetsPath, "Languages"))).Text(key, args);

        private void StartBattleHud()
        {
            settingsFile = Path.Combine(Path.GetDirectoryName(profilePath), "hud.json");
            options = G1Options.Read(settingsFile);
            catalog = new G1Catalog(Path.Combine(Application.streamingAssetsPath, "Languages"));
            weaponRun.Ai.EnableFleetGroups();
            BindLedger();
            AttachPilot();
            ApplyOptions();
            pilot.SetPaused(true);
            Debug.Log($"G1 READY {options.language} scale={options.scale} pause={options[Helm.Pause]}");
            if (resumePath != null && Array.IndexOf(Environment.GetCommandLineArgs(), "-mass-view") >= 0)
                MassView();
            else if (Array.IndexOf(Environment.GetCommandLineArgs(), "-fleet-g1-verify") >= 0)
                StartCoroutine(VerifyHud());
            else if (resumePath != null && Array.IndexOf(Environment.GetCommandLineArgs(), "-g56-review") >= 0)
                pendingLoad = resumePath;
            else if (resumePath != null && Array.IndexOf(Environment.GetCommandLineArgs(), "-g56-check") >= 0 &&
                     File.Exists(Path.Combine(Path.GetDirectoryName(profilePath),"G1-test-only")))
                StartCoroutine(CheckPresentation());
        }

        private void ApplyOptions()
        {
            catalog.Language = options.language;
            observer.ConfigureView(options.fov, options.sensitivity);
            observer.InvertLookY = options.invert;
            observer.ExternalMotion = options.Motion;
            observer.ExternalBoost = () => options.Held(Helm.Boost) ||
                options[Helm.Boost] == Key.LeftShift && Keyboard.current?.rightShiftKey.isPressed == true;
            observer.ExternalSlow = () => options.Held(Helm.Slow) ||
                options[Helm.Slow] == Key.LeftCtrl && Keyboard.current?.rightCtrlKey.isPressed == true;
            pilotCamera.Fov = options.fov;
        }

        private void SaveOptions()
        {
            ApplyOptions();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(settingsFile));
                options.Save(settingsFile);
                dirty = false;
            }
            catch (Exception ex) when (SaveFailure(ex))
            {
                workshopMessage = T("writeError", ex.Message);
                Debug.LogWarning(workshopMessage);
            }
        }

        private void RestoreBattleHud(BattleSave saved, int selection)
        {
            tempo = new G1Clock { Index = saved.HasHud ? Mathf.Clamp(saved.Tempo, 0, 4) : 2 };
            settings = yardOpen = hidden = false;
            waitingForRelease = true;
            AttachPilot();
            ApplyOptions();
            pilot.SetPaused(true);
            if (saved.HasHud && selection >= 0 && ships[selection].Motor.Snapshot.Id.Value == saved.Selected)
            {
                pilot.RestorePaused(ships[selection].Motor.Snapshot.Id, saved.CameraMode, saved.Setpoint);
                view.transform.SetPositionAndRotation(saved.CameraPosition, saved.CameraRotation);
            }
            else if (!saved.HasHud && !saved.Overview && selection >= 0) FollowPilotSelection();
            else if (ships.Count > 1)
            {
                var bounds = new Bounds(ships[0].View.Center, Vector3.zero);
                foreach (var ship in ships) bounds.Encapsulate(ship.View.Center);
                var direction = new Vector3(0, 1, -.65f).normalized;
                view.transform.SetPositionAndRotation(bounds.center + direction * Mathf.Max(3500, bounds.extents.magnitude * 2.8f),
                    Quaternion.LookRotation(-direction));
            }
            observer.RebaseFollowPose();
        }

        private void ClosePanels()
        {
            if (settings)
            {
                if (dirty) SaveOptions();
                pilotInput.Dispose();
                pilotInput = new MixedPilotInput(options);
            }
            dragging = planning = pickingTarget = false;
            feedback = "";
            binding = conflict = -1;
            settings = yardOpen = false;
            waitingForRelease = true;
            GUIUtility.keyboardControl = 0;
        }

        private void OpenPanel(bool preferences)
        {
            ClosePanels();
            hidden = false;
            settings = preferences;
            page = 0;
            yardOpen = !settings;
            pilot.SetInterfaceCapture(true);
            observer.enabled = false;
        }

        private void ReadBattleInput()
        {
            var mouse = Mouse.current;
            var keyboard = Keyboard.current;
            if (waitingForRelease && keyboard?.anyKey.isPressed != true && mouse?.leftButton.isPressed != true &&
                mouse?.rightButton.isPressed != true) waitingForRelease = false;
            bool blocked = !pilot.Focused || waitingForRelease || exitBlocked;
            if (!blocked && binding >= 0 && keyboard != null)
            {
                foreach (var key in keyboard.allKeys)
                {
                    if (!key.wasPressedThisFrame) continue;
                    conflict = options.Conflict((Helm)binding, key.keyCode);
                    if (conflict < 0)
                    {
                        options.keys[binding] = key.keyCode;
                        binding = -1;
                        dirty = true;
                        waitingForRelease = true;
                    }
                    break;
                }
            }
            else if (!blocked && keyboard != null)
            {
                if (Modal)
                {
                    if (page == 3 || page == 5) { pilot.SetInterfaceCapture(true); observer.enabled = false; return; }
                    if (FleetOpen && options.Press(Helm.Pause)) TogglePause();
                    if (options.Press(Helm.Overview) && planning) planning = false;
                    else if (options.Press(Helm.Overview) || options.Press(settings ? Helm.Options : Helm.Yard))
                        ClosePanels();
                }
                else if (GUIUtility.keyboardControl == 0)
                {
                    if (options.Press(Helm.Options)) OpenPanel(true);
                    else if (options.Press(Helm.Yard)) OpenPanel(false);
                    else BattleKeys();
                }
            }
            blocked |= Modal || waitingForRelease || GUIUtility.keyboardControl != 0;
            pilot.SetInterfaceCapture(blocked);
            SynchronizePilotInput();
            observer.enabled = (!blocked || FleetOpen && pilot.Focused && !waitingForRelease) && !pilot.PilotedCarrier.IsValid;
            if (blocked) return;
            if (pilot.InputActive)
            {
                var (held, edges, look) = pilotInput.Read();
                if (options.invert) look.y *= -1;
                pilot.Sample(held, edges, discardPilotDelta ? Vector2.zero : look * options.sensitivity, Screen.height);
                discardPilotDelta = false;
            }
            else if (!pilot.PilotedCarrier.IsValid && mouse?.leftButton.wasPressedThisFrame == true &&
                !OverHud(mouse.position.ReadValue())) PickCarrier(mouse.position.ReadValue());
        }

        private void BattleKeys()
        {
            if (options.Press(Helm.Hide)) hidden = !hidden;
            if (options.Press(Helm.Tech)) diagnostics = !diagnostics;
            if (options.Press(Helm.Layer)) CycleLayer();
            if (options.Press(Helm.Slower)) tempo.Index = Math.Max(0, tempo.Index - 1);
            if (options.Press(Helm.Faster)) tempo.Index = Math.Min(4, tempo.Index + 1);
            if (options.Press(Helm.Pause)) TogglePause();
            if (options.Press(Helm.Overview)) ReturnToOverview();
            if (options.Press(Helm.View)) pilot.ToggleManualView();
            if (pilot.SelectedCarrier.IsValid && options.Press(Helm.Pilot))
                TogglePilot(ships[selected]);
            if (pilot.PilotedCarrier.IsValid) return;
            if (options.Press(Helm.Next))
            {
                SelectNextPilotCarrier();
                if (pilot.Mode == P3CameraMode.ShipFollow) FollowPilotSelection();
            }
            if (options.Press(Helm.Follow)) FollowPilotSelection();
        }

        private void ReturnToOverview()
        {
            bool follow = pilot.Mode == P3CameraMode.ShipFollow;
            var position = view.transform.position;
            var rotation = view.transform.rotation;
            pilot.Tactical();
            if (!follow) return;
            view.transform.SetPositionAndRotation(position, rotation);
            observer.RebaseFollowPose();
        }

        private void CycleLayer()
        {
            options.layer = (options.layer + 1) % 3;
            SaveOptions();
        }

        private readonly double[] sampledTicks = new double[1200];
        private readonly bool sampleMass = Array.IndexOf(Environment.GetCommandLineArgs(), "-sample-mass") >= 0;
        private int sampleIndex, sampledFrames, gcBase;
        private long allocBase;
        private double sampleStart;
        private void SampleFrame()
        {
            if (sampledFrames++ == 0)
            {
                Application.runInBackground = true;
                sampleStart = Time.realtimeSinceStartupAsDouble;
                gcBase = GC.CollectionCount(0);
                allocBase = GC.GetAllocatedBytesForCurrentThread();
            }
            pilot.SetFocus(true);
            pilot.SetPaused(false);
            double elapsed = Time.realtimeSinceStartupAsDouble - sampleStart;
            if (elapsed < 24 && sampleIndex < sampledTicks.Length - 10) return;
            var bytes = GC.GetAllocatedBytesForCurrentThread() - allocBase;
            Debug.Log(FormattableString.Invariant($"MASS-SAMPLE seconds={elapsed:F3} fps={(sampledFrames-1)/elapsed:F3} tempo={sampleIndex*.02/elapsed:F3} frames={sampledFrames-1} ticks={sampleIndex} bytesThread={bytes} gc={GC.CollectionCount(0)-gcBase} ships={ships.Count} heap={GC.GetTotalMemory(false)}"));
            File.WriteAllLines(Path.Combine(Path.GetDirectoryName(profilePath),"ticks.txt"),
                System.Array.ConvertAll(sampledTicks,x=>x.ToString("R",System.Globalization.CultureInfo.InvariantCulture)));
            Application.Quit(0);
        }

        private void UpdateBattle()
        {
            if (checkingMedia) return;
            if (demoLive) { CheckMass(); if (sampleMass) SampleFrame(); }
            ReadBattleInput();
            int steps = tempo.Budget(Time.unscaledDeltaTime, pilot.Paused);
            int start = run.Movement.StepNumber;
            tickTimer.Restart();
            for (int i = 0; i < steps && !pilot.Paused; i++)
            {
                long stamp = sampleMass ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                run.AdvanceStep();
                if (demoLive && sampleMass && sampleIndex < sampledTicks.Length)
                    sampledTicks[sampleIndex++] = (System.Diagnostics.Stopwatch.GetTimestamp() - stamp) * 1000d / System.Diagnostics.Stopwatch.Frequency;
                if (tickTimer.Elapsed.TotalMilliseconds >= 16 && i + 1 < steps)
                {
                    tempo.Throttle();
                    break;
                }
            }
            tickTimer.Stop();
            tempo.Measure(Time.unscaledDeltaTime, run.Movement.StepNumber - start, tickTimer.Elapsed.TotalMilliseconds);
            if (!pilot.SelectedCarrier.IsValid) SelectNextPilotCarrier();
        }

        internal static bool MarkerAt(int layer, float pixels, bool wasMarker) =>
            layer == 2 || layer == 0 && pixels < (wasMarker ? 16 : 12);

        private void LateUpdate()
        {
            if (options == null) return;
            float focal = .5f * Screen.height / Mathf.Tan(view.fieldOfView * Mathf.Deg2Rad * .5f);
            foreach (var entry in ships)
            {
                if (!entry.View.isActiveAndEnabled) continue;
                float depth = Vector3.Dot(entry.View.Center - view.transform.position, view.transform.forward);
                bool marker = !range && !hidden && MarkerAt(options.layer, entry.View.Radius * focal / Mathf.Max(1, depth), entry.Marker);
                marker |= pilot != null && pilot.Mode == P3CameraMode.ManualFirstPerson && entry.Motor.Snapshot.Id == pilot.SelectedCarrier;
                if (entry.Marker == marker) continue;
                entry.Marker = marker;
                entry.Models ??= entry.View.GetComponentsInChildren<Renderer>();
                foreach (var model in entry.Models) model.forceRenderingOff = marker;
            }
            show?.Frame();
        }
    }
}
