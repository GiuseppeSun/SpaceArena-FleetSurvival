using System;
using System.Linq;
using FleetSurvival.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private bool demoLive;
        private int salvos, batches, nextCheck;
        private void MassView(bool fresh = false)
        {
            discardOnExit = true;
            if (!fresh) LoadLiveBattle(resumePath);
            run.StepCompleted -= AdvanceWorkshop;
            run.StepCompleted -= ResolveWaveStep;
            run.Destroyed -= RecordWaveLoss;
            hidden = !fresh;
            if (!fresh || Array.IndexOf(Environment.GetCommandLineArgs(),"-alpha-profile")>=0)
            {
                if(Array.IndexOf(Environment.GetCommandLineArgs(),"-g56-low")<0) options.quality=2;
            }
            if (!fresh) options.fov=65;
            ApplyOptions();
            tempo.Index=fresh ? 2 : 1;
            var center=new Vector3(0,0,-440);
            var offset=new Vector3(450,3050,-2080);
            view.transform.SetPositionAndRotation(center+offset, Quaternion.LookRotation(-offset));
            observer.RebaseFollowPose();
            AddSquad(30 - ships.Count(e => e.Motor.Snapshot.Side == ShipSide.Player),ShipSide.Player);
            AddSquad(30 - ships.Count(e => e.Motor.Snapshot.Side == ShipSide.Enemy),ShipSide.Enemy);
            demoLive=true;
            pilot.SetFocus(true);
            pilot.SetPaused(false);
            Debug.Log($"MASS LIVE {ships.Count} ships, paused={pilot.Paused}, rate={tempo.Rate}");
        }

        private void AddSquad(int count, ShipSide side)
        {
            var hulls=SurvivalCatalog.Stock.FleetHulls.Ships;
            var models=SurvivalCatalog.Stock.P3Weapons.Models;
            string[] keys={"weapon.b8.test.energy","weapon.b8.test.burst","weapon.b6.test.missile","weapon.b8.test.ballistic","weapon.b8.test.energy","weapon.b8.test.beam.pulse","weapon.b8.test.burst","weapon.b8.test.beam.continuous"};
            float sign=side==ShipSide.Player ? -1:1;
            for (int i=0;i<count;i++)
            {
                var hull=hulls[i%12==0 ? 4 : i%5==1 ? 3 : i%3==0 ? 1:2];
                var pos=new Vector3(sign*(1480+455*(i/8)+batches*10),((i*3)%7-3)*100+(batches%2)*70,
                    (i%8-3.5f)*395-450+(i/8)*48);
                var rotation=Quaternion.LookRotation(new Vector3(-sign,0,0));
                var entry=SpawnDiagnosticHull(hull,new ShipKinematics(pos,rotation,Vector3.zero,Vector3.zero),side);
                int n=0;
                foreach(var mount in entry.Battery.Mounts)
                {
                    var key=mount.Definition.Calibre>=InstallationCalibre.L && n%2==1 ?
                        "weapon.b6.test.torpedo" : keys[(i+n*3+batches)%keys.Length];
                    if (mount.Definition.Calibre==InstallationCalibre.S && key=="weapon.b6.test.missile") key=keys[0];
                    var model=models.Single(m=>m.Id.Value==key);
                    weaponRun.EquipVolley(mount,model,model.BaseStats,mount.Definition.Barrels);
                    n++;
                }
                entry.Battery.VolleyFired+=v=>salvos++;
                ConfigureWaveAi(entry);
            }
        }

        private void CheckMass()
        {
            if (Keyboard.current?.rKey.wasPressedThisFrame==true) {pilot.SetPaused(false);}
            var tick=run.Movement.StepNumber;
            if(tick<nextCheck) return;
            nextCheck=tick+75;
            int a=0,b=0;
            foreach(var e in ships)
            {
                var s=e.Motor.Snapshot;
                if(s.Resources.LifeStatus!=ShipLifeStatus.Alive) continue;
                if(s.Side==ShipSide.Player) a++; else b++;
            }
            Debug.Log($"MASS tick={tick} live={a}/{b} salvos={salvos} inFlight={weaponRun.Flights.Count} {show?.Metrics} {show?.Mix} {show?.Coverage}");
            if(batches<12 && (a<14 || b<14))
            {
                batches++;
                if(a<22) AddSquad(12,ShipSide.Player);
                if(b<22) AddSquad(12,ShipSide.Enemy);
            }
        }
    }
}
