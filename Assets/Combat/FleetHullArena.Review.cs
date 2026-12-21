using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private bool sampling;
        private readonly List<double> samples = new(2048);
        private void StartReview(string[] args)
        {
            int path = Array.IndexOf(args,"-fleet-profile-dir");
            if (path<0 || path+1>=args.Length || !File.Exists(Path.Combine(args[path+1],"G1-test-only"))) return;
            if (args.Contains("-alpha-route")) StartCoroutine(VerifyRoute());
            else if (range) return;
            else if (args.Contains("-alpha-images") && !progress.HasOpenSlot) StartCoroutine(ReviewPanels(args[path+1]));
            else if (demoLive && args.Contains("-alpha-profile")) StartCoroutine(SampleBattle(args[path+1]));
        }

        private static int route;
        private IEnumerator VerifyRoute()
        {
            Application.runInBackground = true;
            yield return null;
            yield return null;
            int stage=route++;
            if (stage==0 && menu) RestartScene(1,false);
            else if (stage==1 && range)
            {
                ComparePlasma();
                for(int i=0; i<100 && !rangeShot; i++) yield return null;
                if (!rangeShot || ships[fireSource].Battery.Mounts[fireMount].At(0).Model.Calibre!=InstallationCalibre.XL)
                {
                    Debug.LogError("XL failed");
                    Application.Quit(1);
                    yield break;
                }
                Debug.Log("XL-PASS");
                RestartScene(0,false);
            }
            else if (stage==2 && menu) RestartScene(2,false);
            else if (stage==3 && demoLive && ships.Count==60) RestartScene(0,false);
            else if (stage==4 && menu)
            {
                Debug.Log("ROUTE-PASS");
                Application.Quit();
            }
            else
            {
                Debug.LogError($"Route failed at {stage}");
                Application.Quit(1);
            }
        }

        private IEnumerator CaptureScreen(string folder, string name)
        {
            yield return null;
            yield return new WaitForEndOfFrame();
            var shot = new Texture2D(Screen.width,Screen.height,TextureFormat.RGB24,false);
            shot.ReadPixels(new Rect(0,0,Screen.width,Screen.height),0,0);
            shot.Apply();
            File.WriteAllBytes(Path.Combine(folder,$"{name}-{Screen.width}x{Screen.height}.rgb"),shot.GetRawTextureData());
            Destroy(shot);
        }

        private IEnumerator ReviewPanels(string folder)
        {
            Application.runInBackground = true;
            yield return null;
            yield return CaptureScreen(folder,"01-menu");
            LeaveMenu();
            pilot.SetFocus(true);
            yield return CaptureScreen(folder,"02-bridge");
            foreach (int i in new[]{6,0,2,3,7,8,5})
            {
                SwitchDeck(i);
                if (i==7)
                {
                    yield return CaptureScreen(folder,"weapons");
                    catalogType=1;
                    yield return CaptureScreen(folder,"modules");
                    catalogType=2;
                }
                yield return CaptureScreen(folder,"panel-"+i);
            }
            OpenPanel(true);
            settingsSection = 1;
            yield return CaptureScreen(folder,"settings");
            ClosePanels();
            bool armed = Environment.GetCommandLineArgs().Contains("-armed");
            if (armed)
            {
                const string key = "weapon.b6.test.missile";
                if (!Yard.Research(key)) throw new InvalidOperationException("Research");
                foreach (int i in new[]{1,4,7})
                    if (!station.FitGun(i,Yard.Make(key).Id)) throw new InvalidOperationException("Battery");
                SwitchDeck(6);
                yield return CaptureScreen(folder,"battery");
                ClosePanels();
            }
            preview = MakePreview();
            if (!CallPreview()) throw new InvalidOperationException("Review wave");
            pilot.SetPaused(false);
            pilot.SetFocus(true);
            while(run.Movement.StepNumber < 140) yield return null;
            pilot.SetPaused(true);
            yield return CaptureScreen(folder,"03-battle");
            ToggleOrbit();
            SwitchDeck(1);
            yield return CaptureScreen(folder,"04-orders");
            ClosePanels();
            ToggleOrbit();
            SwitchDeck(4);
            yield return CaptureScreen(folder,"05-report");
            ClosePanels();
            for (int batch=0; batch<400 && waves.Phase is P3RunPhase.Preparation or P3RunPhase.Battle; batch++)
            {
                if (waves.Phase == P3RunPhase.Preparation)
                {
                    if (armed)
                        while (Yard.Damage>0 && Yard.Repair(Math.Min(100000,Yard.Damage))) { }
                    preview = MakePreview();
                    if (!CallPreview()) throw new InvalidOperationException("Review call");
                }
                pilot.SetPaused(false);
                for (int i=0; i<120 && waves.Phase==P3RunPhase.Battle; i++) run.AdvanceStep();
                pilot.SetPaused(true);
                RetireViews();
                yield return null;
            }
            if (waves.Phase == P3RunPhase.VictoryChoice)
            {
                yield return CaptureScreen(folder,"victory");
                FinishWaveDemo();
            }
            if (waves.Phase != P3RunPhase.Finished)
            {
                Debug.LogError("Review did not finish");
                Application.Quit(1);
                yield break;
            }
            Debug.Log($"ALPHA-WINDOW {waves.Phase} completed={waves.CompletedWaves} defeat={waves.Defeated} tick={run.Movement.StepNumber}");
            yield return CaptureScreen(folder,"06-results");
            Debug.Log("REVIEW-PASS");
            discardOnExit = true;
            Application.Quit();
        }

        private IEnumerator SampleBattle(string folder)
        {
            Application.runInBackground = true;
            yield return null;
            pilot.SetFocus(true);
            pilot.SetPaused(false);
            int start = Time.frameCount, gc = GC.CollectionCount(0);
            double then = Time.realtimeSinceStartupAsDouble;
            sampling = true;
            float peak=0;
            int clipping=0;
            var buffer = new float[2048];
            while(samples.Count<500 && Time.realtimeSinceStartupAsDouble-then < 75)
            {
                yield return null;
                if (show?.Sound == null) continue;
                AudioListener.GetOutputData(buffer,0);
                foreach (float v in buffer)
                {
                    peak = Mathf.Max(peak,Mathf.Abs(v));
                    if (!float.IsFinite(v) || Mathf.Abs(v)>=1) clipping++;
                }
            }
            Debug.Log($"AUDIO peak={peak:F6} saturated={clipping} hz={AudioSettings.outputSampleRate}");
            sampling = false;
            double seconds = Time.realtimeSinceStartupAsDouble-then;
            Debug.Log($"PROFILE frames={Time.frameCount-start} seconds={seconds:F4} steps={samples.Count} gc0={GC.CollectionCount(0)-gc} {show?.Mix} {show?.Coverage}");
            File.WriteAllLines(Path.Combine(folder,"ticks.txt"), samples.Select(v=>v.ToString("R",System.Globalization.CultureInfo.InvariantCulture)));
            pilot.SetPaused(true);
            if (show!=null)
            {
                yield return CaptureScreen(folder,"mass");
                ToggleOrbit();
                yield return CaptureScreen(folder,"mass-orbit");
                Debug.Log($"ORBIT {show.Covered} {show.Coverage}");
            }
            Application.Quit();
        }
    }
}
