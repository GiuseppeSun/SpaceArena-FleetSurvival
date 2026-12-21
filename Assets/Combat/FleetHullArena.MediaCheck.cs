using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private bool checkingMedia;
        private IEnumerator CheckPresentation()
        {
            yield return null;
            discardOnExit = checkingMedia = true;
            var slot=resumePath;
            LoadLiveBattle(slot);
            var args=System.Environment.GetCommandLineArgs();
            if (System.Array.IndexOf(args,"-g56-cycle")>=0)
            {
                for (int n=0;n<10;n++)
                {
                    pilot.SetFocus(true);
                    pilot.SetPaused(false);
                    for (int k=0;k<15;k++) run.AdvanceStep();
                    progress=P3Progress.Read(profilePath);
                    LoadLiveBattle(slot);
                    yield return null;
                    if (!pilot.Paused || transform.Cast<Transform>().Count(c=>c.name=="Fleet mix" && c.gameObject.activeSelf)>1)
                    {
                        Debug.LogError("G56 reload failure");
                        Application.Quit(1);
                        yield break;
                    }
                    Debug.Log($"G56 reload {n+1} {show?.Metrics} memory={UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()}");
                }
            }
            var folder = Path.GetDirectoryName(profilePath);
            bool drawing = !Application.isBatchMode;
            bool valid = pilot.Paused && !pilot.InputActive;
            pilot.SetFocus(true);
            var trace = new System.Text.StringBuilder();
            var ticks = new System.Collections.Generic.List<double>();
            var frames = new System.Collections.Generic.List<double>();
            var watch = new System.Diagnostics.Stopwatch();
            run.Damaged += d => trace.AppendLine($"hit {d.Step} {d.Source?.Value} {d.After.Id.Value} {d.ShieldLost:R} {d.HullLost:R} {d.Destroyed}");
            weaponRun.FlightFinished += e => trace.AppendLine($"end {e.Flight.Tick} {e.Flight.Shot.Id.Value} {e.Flight.Reason}");
            weaponRun.BeamApplied += e => trace.AppendLine($"beam {e.Step} {e.Barrel.Value} {e.Contact}");
            weaponRun.Modules.Interception += e => trace.AppendLine($"pd {e.Step} {e.Ordnance.Value} {e.Destroyed}");
            foreach (var e in ships)
                e.Battery.VolleyFired += v => trace.AppendLine($"shot {v.Step} {v.Source.Value} {string.Join(",",v.Projectiles.Select(x=>x.Value))}");
            if (drawing)
            {
                view.transform.SetPositionAndRotation(new Vector3(3300,2000,-1900),
                    Quaternion.LookRotation(new Vector3(-3300,-2000,1100)));
                hidden=true;
            }
            // Drive the same tick sequence independent of refresh rate.
            for (int i=0;i<800 && waves.Phase==P3RunPhase.Battle;i++)
            {
                pilot.SetPaused(false);
                watch.Restart();
                run.AdvanceStep();
                watch.Stop();
                ticks.Add(watch.Elapsed.TotalMilliseconds);

                trace.AppendLine($"{run.Movement.StepNumber} {waves.Active} {waves.Pending} {waves.DestroyedBr} {Yard.Balance}");
                foreach (var e in ships)
                {
                    var s=e.Motor.Snapshot;
                    trace.AppendLine($"{s.Id.Value} {s.Resources.Hull:R} {s.Resources.Shield:R} {s.P3WeaponEnergyMJ:R}");
                }
                if (drawing && i%2==0)
                {
                    yield return new WaitForEndOfFrame();
                    if (i>12 && (i-2)%30!=0) frames.Add(Time.unscaledDeltaTime*1000);
                    if (i%30==0 || i==10)
                    {
                        var frame=new Texture2D(Screen.width,Screen.height,TextureFormat.RGB24,false);
                        frame.ReadPixels(new Rect(0,0,Screen.width,Screen.height),0,0);
                        frame.Apply();
                        File.WriteAllBytes(Path.Combine(folder,$"shot-{i}.rgb"),frame.GetRawTextureData());
                        Destroy(frame);
                    }
                }
            }
            File.WriteAllText(Path.Combine(folder,"combat.txt"),trace.ToString());
            valid &= waves.CompletedWaves==1 && ledger.Kills==2;
            if(drawing) valid &= show!=null && show.Covered;
            if (drawing && show != null)
            {
                if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"-g56-tiny")>=0)
                {
                    valid &= show.SaturationCheck();
                    yield return null;
                }
                Debug.Log(show.Metrics+" "+show.Mix+" "+show.Coverage);
                void Report(string key,System.Collections.Generic.List<double> list)
                {
                    list.Sort();
                    if (list.Count==0) return;
                    double P(double p)=>list[(int)((list.Count-1)*p)];
                    Debug.Log($"G56 {key} ms N={list.Count} p50={P(.5):F3} p95={P(.95):F3} p99={P(.99):F3}");
                }
                Report("frame",frames);
                Report("tick",ticks);
            }
            Debug.Log(valid ? "G56-PASS" : "G56-FAIL");
            Application.Quit(valid ? 0 : 1);
        }
    }
}
