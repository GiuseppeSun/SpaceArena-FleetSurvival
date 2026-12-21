using System;
using System.Linq;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        // Batch replay through production workshop, wave and weapon APIs. Never inject hits or funds.
        private void RunTrial(string[] args)
        {
            if (!Application.isBatchMode || progress.HasOpenSlot || System.IO.File.Exists(profilePath)) throw new InvalidOperationException("Use an empty trial profile");
            bool reinforce = args.Contains("-reinforce");
            if (reinforce && args.Contains("-armed"))
            {
                Debug.LogError("Trial exceeds the starting budget");
                Application.Quit(1);
                return;
            }
            if (reinforce)
            {
                if (!Yard.BuyRight(0) || !Yard.BuyRight(0) || Yard.Schedule(editing, 3) == null)
                    throw new InvalidOperationException("Order failed");
            }
            int impacts = 0, shots = 0;
            if (args.Contains("-armed"))
            {
                string key = "weapon.b6.test.missile";
                if (!Yard.Research(key)) throw new InvalidOperationException("Research failed");
                foreach (int i in args.Contains("-four") ? new[]{1,4,7,9} : new[]{1,4,7})
                    if (!station.FitGun(i,Yard.Make(key).Id)) throw new InvalidOperationException("Equip failed");
            }
            if (args.Contains("-undefended"))
            {
                var empty = Yard.Confirm(editing, Array.Empty<Fit>(), p => outfitting.Preview(p) != null);
                if (empty == null || !Yard.Refit(ships[0].Motor.Snapshot.Id.Value, empty, outfitting.Apply))
                    throw new InvalidOperationException("Disarm failed");
                Yard.Schedule(empty, 0);
            }
            run.Damaged += _ => impacts++;
            run.Movement.Paused = false;
            for (int wave = 1; wave <= WaveRules.FinalWave; wave++)
            {
                if (args.Contains("-service") && Yard.Damage>0 && !Yard.Repair(Yard.Damage))
                    throw new InvalidOperationException("Service failed");
                preview = MakePreview();
                if (!CallPreview()) throw new InvalidOperationException("Call failed");
                if (wave == 1) ships[0].Battery.VolleyFired += _ => shots++;
                for (int i = 0; waves.Phase == P3RunPhase.Battle && i < (args.Contains("-undefended") ? 200000 : 18000); i++)
                {
                    if (i % 1500 == 0)
                    {
                        var status = ships.Select(e=>e.Motor.Snapshot).Where(s=>s.Resources.LifeStatus == ShipLifeStatus.Alive)
                            .Select(s=>$"{s.Side}{s.Id.Value} {s.Resources.Hull:0}/{s.Resources.Shield:0} @{s.Kinematics.Position.magnitude:0}");
                        Debug.Log($"TRACE {i} hits={impacts} shots={shots} base={Yard.MaxHull-Yard.Damage} {string.Join(" | ",status)}");
                    }
                    run.AdvanceStep();
                }
                CompleteSnapshot();
                if (waves.Phase != P3RunPhase.Preparation) break;
            }
            if (waves.Phase == P3RunPhase.VictoryChoice)
            {
                Debug.Log($"VICTORY completed={waves.CompletedWaves} balance={Yard.Balance} hull={Yard.MaxHull-Yard.Damage}");
                FinishWaveDemo();
            }
            Debug.Log($"TRIAL {waves.Phase} completed={waves.CompletedWaves} defeat={waves.Defeated} tick={run.Movement.StepNumber}");
            Application.Quit(waves.Phase == P3RunPhase.Battle ? 2 : 0);
        }
    }
}
