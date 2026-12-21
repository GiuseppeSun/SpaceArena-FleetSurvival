using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        // Only for the disposable acceptance slot. All ships use ordinary plans and yard issuance.
        private void PrepareReviewFleet()
        {
            if (!Yard.ApplyStartBonus(9000, 0)) throw new InvalidOperationException("Fixture budget");
            for (int i = 1; i < 7; i++)
            {
                if (!Yard.BuyRight(i)) throw new InvalidOperationException("Fixture rights");
                var plan = Yard.Create(i);
                var hull = SurvivalCatalog.Stock.FleetHulls.Ships[i];
                string model = P3Rating.Reference(hull).Guns[0].Model.Id.Value;
                if (!Yard.Known(model)) Yard.Research(model);
                var gun = Yard.Make(model);
                var fit = outfitting.Positions(plan, gun).First();
                var equipped = Yard.Confirm(plan, new[] { fit }, p => outfitting.Preview(p) != null);
                if (Yard.Schedule(equipped, 1) == null) throw new InvalidOperationException("Fixture plan");
            }
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-g234") >= 0)
                CheckLoadout();
            Yard.Advance(10000, 12, DurationRatio, LaunchWorkshopShip);
            SaveProfile();
            if (ships.Count != 7 || !progress.Begin(difficulty) || !waves.Call(MakePreview()))
                throw new InvalidOperationException("Fixture wave");
            pilot.SetPaused(false);
            run.AdvanceStep();
            pilot.SetPaused(true);
            var offset = new Vector3(5200, 3700, 0);
            view.transform.SetPositionAndRotation(new Vector3(0, 0, -2350) + offset, Quaternion.LookRotation(-offset));
            if (!SaveBeforeExit()) throw new InvalidOperationException(workshopMessage);
            Debug.Log("G1 review fleet F D C U O E A saved");
        }

        private void VerifyBindings()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            try
            {
                void Press(Key key)
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                    InputSystem.Update();
                    ReadBattleInput();
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    InputSystem.Update();
                    ReadBattleInput();
                }
                waitingForRelease = false;
                Press(Key.F);
                if (pilot.Mode != P3CameraMode.ShipFollow) throw new InvalidOperationException("Follow key");
                Press(Key.Escape);
                Press(Key.T);
                if (!orbit || Vector3.Dot(view.transform.forward,-view.transform.position.normalized)<.9999f)
                    throw new InvalidOperationException("Orbit key");
                Press(Key.T);
                if (orbit) throw new InvalidOperationException("Orbit exit");
                Press(Key.F3);
                Press(Key.F2);
                Press(Key.M);
                if (!diagnostics || !hidden || options.layer != 1 || pilot.Mode != P3CameraMode.TacticalObserver)
                    throw new InvalidOperationException("Observer keys");
                Press(Key.F2);
                Press(Key.F1);
                binding = (int)Helm.Pause;
                Press(Key.H);
                if (!settings || conflict != (int)Helm.Pilot || options[Helm.Pause] != Key.Space)
                    throw new InvalidOperationException("Binding conflict");
                Press(Key.P);
                Press(Key.P);
                if (!pilot.Paused || options[Helm.Pause] != Key.P)
                    throw new InvalidOperationException("Modal input");
                Press(Key.F1);
                Press(Key.P);
                if (pilot.Paused || settings) throw new InvalidOperationException("Pause key");
                Press(Key.P);
                Debug.Log("G1 INPUT follow exit orbit tech hide layer conflict capture rebind PASS");
            }
            finally { InputSystem.RemoveDevice(keyboard); }
        }

        private IEnumerator MeasureBattleTempo()
        {
            // Fixed one-ship scene, same Update as the windowed game. No changes to the physics step.
            pilot.SetFocus(true);
            pilot.SetPaused(true);
            int pausedAt = run.Movement.StepNumber;
            yield return new WaitForSecondsRealtime(.25f);
            bool pass = pausedAt == run.Movement.StepNumber;
            Debug.Log($"G1 pause ticks={run.Movement.StepNumber - pausedAt}");
            for (int i = 0; i < G1Clock.Rates.Length; i++)
            {
                tempo = new G1Clock { Index = i };
                pilot.SetPaused(false);
                yield return new WaitForSecondsRealtime(.5f);
                double start = Time.unscaledTimeAsDouble;
                int step = run.Movement.StepNumber;
                yield return new WaitForSecondsRealtime(2);
                double elapsed = Time.unscaledTimeAsDouble - start;
                int delta = run.Movement.StepNumber - step;
                Debug.Log($"G1 measured rate={tempo.Rate} elapsed={elapsed:F4} steps={delta} actual={delta * .02 / elapsed:F3}");
                pass &= Math.Abs(delta - elapsed * tempo.Rate * 50) <= 1.01;
            }
            int before = run.Movement.StepNumber;
            System.Threading.Thread.Sleep(220);
            yield return null;
            int first = run.Movement.StepNumber - before;
            bool limited = tempo.Limited;
            yield return null;
            int recovery = run.Movement.StepNumber - before - first;
            Debug.Log($"G1 stall limited={limited} ticks={first} next={recovery}");
            pass &= limited && first <= 8 && recovery <= Math.Ceiling(Time.unscaledDeltaTime * 200 + .01);
            Debug.Log(pass ? "TEMPO-PASS" : "TEMPO-FAIL");
            Application.Quit(pass ? 0 : 1);
        }

        private IEnumerator VerifyHud()
        {
            yield return null;
            if (Application.isBatchMode && Array.IndexOf(Environment.GetCommandLineArgs(), "-g1-time") >= 0)
            {
                yield return MeasureBattleTempo();
                yield break;
            }
            int exit = 1;
            try
            {
                if (!File.Exists(Path.Combine(Path.GetDirectoryName(profilePath), "G1-test-only")))
                    throw new InvalidOperationException("G1 requires a dedicated test profile");
                pilot.SetFocus(true);
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "-alpha-restart") >= 0)
                {
                    if (resumePath == null)
                    {
                        var parts = editing.Parts.ToList();
                        foreach (var key in new[]{"module.b9.test.reserve","module.b9.test.brace","module.b9.test.regenerator"})
                        {
                            if (!Yard.Research(key)) throw new InvalidOperationException(key);
                            var item = Yard.Make(key);
                            parts.Add(outfitting.Positions(editing,item).First(f => outfitting.Preview(editing with
                                { Parts = parts.Append(f).ToArray() }) != null));
                        }
                        var equipped = Yard.Confirm(editing,parts,p=>outfitting.Preview(p)!=null);
                        if (!Yard.Refit(Number(ships[0]),equipped,outfitting.Apply) ||
                            !station.FitGun(1,Yard.Make("weapon.b8.test.beam.pulse").Id))
                            throw new InvalidOperationException("Equip");
                        preview = MakePreview();
                        if (!CallPreview()) throw new InvalidOperationException("Call");
                        pilot.SetPaused(false);
                        run.QueueP3DiagnosticHit(ships[0].Motor.Snapshot.Id,6000,100);
                        for (int i=0;i<10;i++) run.AdvanceStep();
                        pilot.SetPaused(true);
                    }
                    else LoadLiveBattle(resumePath);
                    var ship = ships[0].Motor.Snapshot;
                    var state = weaponRun.Equipment.Read(ship.Id);
                    if (ship.Resources.Hull>=1500 || ship.Resources.Shield>0 || ship.Stats.MaxShield<=3600 ||
                        !state.Conditions.Values.Any(c=>c.Phase==P3ConditionPhase.Active) || station.StockIds[1]==0 ||
                        Yard.Free(station.StockIds[1]) || station.Battery.Mounts[0].EquippedCount!=1 || !SaveBeforeExit())
                        throw new InvalidOperationException("Damaged loadout");
                    if (Array.IndexOf(Environment.GetCommandLineArgs(), "-alpha-backup") >= 0)
                    {
                        // Exercise the real slot publisher and two distinct revisions.
                        var rejected = JsonUtility.FromJson<BattleSave>(CaptureLiveBattle());
                        rejected.CameraSize = -1;
                        waves.SaveRun(SnapshotPath,progress,runId,WaveSeed,difficulty,WaveRules.Version,
                            JsonUtility.ToJson(rejected)).GetAwaiter().GetResult();
                    }
                    Debug.Log($"ALPHA-RESTORE hp={ship.Resources.Hull} shield={ship.Resources.Shield}/{ship.Stats.MaxShield} station={station.StockIds[1]} tick={run.Movement.StepNumber}");
                }
                else if (Array.IndexOf(Environment.GetCommandLineArgs(), "-alpha-blocked") >= 0)
                {
                    preview = MakePreview();
                    foreach (var row in preview.Entries)
                    {
                        var dir = Quaternion.Euler(0,row.Direction*90,0)*Vector3.forward;
                        run.Movement.AddObstacle(dir*(2000+row.Id*55),new Vector3(80,4000,80));
                    }
                    if (!CallPreview()) throw new InvalidOperationException("Blocked call");
                    pilot.SetPaused(false);
                    run.AdvanceStep();
                    pilot.SetPaused(true);
                    if (waves.Pending!=0 || waves.Active!=2 || ships.Count!=3 ||
                        ships.Skip(1).Any(e=>e.Motor.Snapshot.Kinematics.Position.magnitude<7500))
                        throw new InvalidOperationException("Blocked reinforcements");
                    Debug.Log($"BLOCKED released={waves.Active} pending={waves.Pending}");
                }
                else if (Array.IndexOf(Environment.GetCommandLineArgs(), "-fs-clean-wave") >= 0)
                {
                    if (resumePath != null || File.Exists(profilePath) || ships.Count != 1 || Yard.Balance != 1000)
                        throw new InvalidOperationException("Expected clean start");
                    preview = MakePreview();
                    if (!CallPreview()) throw new InvalidOperationException("Wave call failed");
                    pilot.SetPaused(false);
                    for (int tick = 0; tick < 6000 && waves.Phase == P3RunPhase.Battle; tick++)
                        run.AdvanceStep();
                    Debug.Log($"CLEAN-WAVE step={run.Movement.StepNumber} kills={ledger.Kills} completed={waves.CompletedWaves} active={waves.Active} pending={waves.Pending} balance={Yard.Balance}");
                    if (!SaveBeforeExit() || waves.CompletedWaves != 1 || ledger.Kills == 0)
                        throw new InvalidOperationException("Clean fleet did not clear wave within 6000 steps");
                }
                else if (Array.IndexOf(Environment.GetCommandLineArgs(), "-g1-fleet") >= 0)
                {
                    if (resumePath != null || File.Exists(profilePath))
                        throw new InvalidOperationException("Fixture needs an empty test slot");
                    PrepareReviewFleet();
                    if (Array.IndexOf(Environment.GetCommandLineArgs(), "-g234") >= 0)
                        VerifyBridge();
                }
                else if (resumePath != null)
                {
                    if (progress.HasOpenSlot && (progress.Reset() || progress.BuyIndustry() || progress.BuyEconomy()))
                        throw new InvalidOperationException("Open slot permitted a meta transaction");
                    LoadLiveBattle(resumePath);
                    if (!pilot.Paused || pilot.InputActive || pilot.Trigger || pilot.VirtualStick != Vector2.zero)
                        throw new InvalidOperationException("Resume input");
                    if (Array.IndexOf(Environment.GetCommandLineArgs(), "-alpha-migrate") >= 0)
                    {
                        if (ships.Count < 7 || !station.Id.IsValid || !SaveBeforeExit())
                            throw new InvalidOperationException("Legacy save migration");
                        Debug.Log($"MIGRATION ships={ships.Count} station={station.Id.Value}");
                    }
                    Debug.Log($"G1 LOAD camera={pilot.Mode} tick={run.Movement.StepNumber}");
                    if (Array.IndexOf(Environment.GetCommandLineArgs(), "-check-restart") >= 0 &&
                        (pilot.Mode != P3CameraMode.ManualThirdPerson || options.language != "demo" ||
                        options[Helm.Pause] != Key.P || options.scale != 1.15f || tempo.Index != 3))
                        throw new InvalidOperationException("G1 restart");
                }
                else
                {
                    if (Application.isBatchMode) VerifyBindings();
                    for (int i = 0; i < G1Clock.Rates.Length; i++)
                    {
                        var clock = new G1Clock { Index = i };
                        int before = run.Movement.StepNumber;
                        pilot.SetPaused(false);
                        for (int frame = 0; frame < 120; frame++)
                            for (int n = clock.Budget(1d / 60, pilot.Paused); n > 0; n--) run.AdvanceStep();
                        int steps = run.Movement.StepNumber - before;
                        Debug.Log($"G1 rate={clock.Rate} ticks={steps} interval=2s");
                        if (steps != 100 * clock.Rate) throw new InvalidOperationException("Clock");
                    }
                    preview = MakePreview();
                    if (!CallPreview()) throw new InvalidOperationException("Wave");
                    run.AdvanceStep();
                    FollowPilotSelection();
                    if (pilot.Mode != P3CameraMode.ShipFollow) throw new InvalidOperationException("Follow");
                    TogglePilot(ships[selected]);
                    run.AdvanceStep();
                    if (pilot.Mode != P3CameraMode.ManualFirstPerson) throw new InvalidOperationException("FP");
                    pilot.ToggleManualView();
                    pilot.SetFocus(false);
                    if (!pilot.Paused || pilot.InputActive) throw new InvalidOperationException("Focus");
                    tempo.Index = 3;
                    options.language = "demo";
                    options.keys[(int)Helm.Pause] = Key.P;
                    options.scale = 1.15f;
                    SaveOptions();
                    if (!SaveBeforeExit()) throw new InvalidOperationException(workshopMessage);
                }
                Debug.Log("G1-PASS");
                exit = 0;
            }
            catch (Exception ex) { Debug.LogError($"G1-FAIL {ex}"); }
            discardOnExit = true;
            Application.Quit(exit);
        }
    }
}
