using System;
using System.Collections;
using System.IO;
using FleetSurvival.Ballistics;
using UnityEngine;

[assembly: UnityEngine.Scripting.AlwaysLinkAssembly]

namespace FleetSurvival.BallisticsAudit
{
    public sealed class ProjectileAuditPlayer : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void StartWhenRequested()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-fs-hit-audit") < 0) return;
            var arena = FindFirstObjectByType<ProjectileStressArena>();
            if (arena != null)
            {
                arena.Attach(arena.Scenario, false);
                arena.enabled = false;
            }
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            Application.runInBackground = true;
            new GameObject("Projectile accuracy audit").AddComponent<ProjectileAuditPlayer>();
        }

        IEnumerator Start()
        {
            yield return null;
            var audit = ProjectileAccuracyAudit.RunAll("HitAccuracy.csv");
            while (true)
            {
                bool running;
                try { running = audit.MoveNext(); }
                catch (Exception error)
                {
                    Debug.LogException(error);
                    (audit as IDisposable)?.Dispose();
                    Directory.CreateDirectory("TestResults/FS-P0-04");
                    File.WriteAllText("TestResults/FS-P0-04/HitAccuracy-error.txt", error.ToString());
                    Application.Quit(2);
                    yield break;
                }
                if (!running) break;
                yield return null;
            }
            (audit as IDisposable)?.Dispose();
            Application.Quit(0);
        }
    }
}
