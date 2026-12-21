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
            LoadLiveBattle(resumePath);
            var folder = Path.GetDirectoryName(profilePath);
            bool drawing = !Application.isBatchMode;
            bool valid = pilot.Paused && !pilot.InputActive;
            pilot.SetFocus(true);
            var trace = new System.Text.StringBuilder();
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
                run.AdvanceStep();

                trace.AppendLine($"{run.Movement.StepNumber} {waves.Active} {waves.Pending} {waves.DestroyedBr} {Yard.Balance}");
                foreach (var e in ships)
                {
                    var s=e.Motor.Snapshot;
                    trace.AppendLine($"{s.Id.Value} {s.Resources.Hull:R} {s.Resources.Shield:R} {s.P3WeaponEnergyMJ:R}");
                }
                if (drawing && i%2==0)
                {
                    yield return new WaitForEndOfFrame();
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
            if (drawing && show != null)
            {
                if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"-g56-tiny")>=0)
                {
                    valid &= show.SaturationCheck();
                    yield return null;
                }
                Debug.Log(show.Metrics+" "+show.Mix);
            }
            Debug.Log(valid ? "G56-PASS" : "G56-FAIL");
            Application.Quit(valid ? 0 : 1);
        }
    }
}
