using System;
using System.IO;
using System.Linq;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using FleetSurvival.Ballistics;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private bool range, rangeTest, rangeShot;
        private int rangePage, rangeModel, rangeVariant, rangeFocus;
        private bool bareHull, rangeDrive;
        private float rangeZoom=1;
        private string[] rangeLabels;
        private static readonly string[] Guns =
        {
            "weapon.b8.test.energy","weapon.b8.test.burst","weapon.b6.test.missile",
            "weapon.b6.test.torpedo","weapon.b8.test.beam.pulse","weapon.b8.test.beam.continuous"
        };

        // Standalone B5 geometry, never opens a profile or awards anything.
        private void StartRange()
        {
            range=true;
            var args = Environment.GetCommandLineArgs();
            int profile = Array.IndexOf(args,"-fleet-profile-dir");
            string folder = profile>=0 && profile+1<args.Length ? args[profile+1] : Application.persistentDataPath;
            options=G1Options.Read(Path.Combine(folder,"hud.json"));
            catalog=new G1Catalog(Path.Combine(Application.streamingAssetsPath,"Languages"));
            rangeLabels=Enumerable.Range(0,7).Select(i=>T("range"+i)).ToArray();
            rangeTest=Array.IndexOf(Environment.GetCommandLineArgs(),"-range-check")>=0;
            RangePage(0);
            StartReview(args);
        }

        private void RangePage(int page)
        {
            rangePage=page;
            rangeShot=rangeDrive=false;
            fireManual=false;
            fireRepeat=true;
            if (page<Guns.Length)
            {
                var models=SurvivalCatalog.Stock.P3Weapons.Models;
                var model=models.Single(m=>m.Id.Value==Guns[page]);
                var variants=models.Where(m=>m.Family==model.Family && m.Id.Value!=Guns[page]).ToArray();
                int variant=rangeTest?0:rangeVariant%(variants.Length+1);
                if(variant>0) model=variants[variant-1];
                var hulls=SurvivalCatalog.Stock.FleetHulls.Ships;
                var source=Enumerable.Range(1,hulls.Count-1)
                    .SelectMany(i=>hulls[i].Installations.Select((m,j)=>(i,j,m)))
                    .First(t=>(!model.Id.Value.EndsWith(".sequential") || t.m.Barrels>1) && t.m.Calibre>=model.Calibre && (t.m.Orientation*Vector3.forward).z>.95f);
                fireSource=source.i;
                fireMount=source.j;
                fireEnergy="20000";
                fireTarget=0;
                fireBarrels=model.Id.Value.EndsWith(".sequential") ? source.m.Barrels : 1;
                LoadFireSettings(model);
                PrepareFire(model);
                if(bareHull)
                {
                    var target=ships[fireTarget].Motor.Snapshot;
                    var r=target.Stats.P3Resources;
                    run.TrySetP3Resources(target.Id,new P3ResourceProfile(r.MaxHullHP,0,0,0,
                        r.MaxWeaponEnergyMJ,r.GeneratorPowerMW));
                }
                var battery=ships[fireSource].Battery;
                battery.VolleyFired+=v=>rangeShot=true;
                weaponRun.BeamApplied+=b=>rangeShot=true;
                battery.Request(fireMount,ShotOrigin.Automatic);
            }
            else ResetFleet();
            BindShow();
            observer.enabled=false;
            view.orthographic=false;
            view.fieldOfView=46;
            FrameRange();
            run.Movement.Paused=page==Guns.Length;
            Debug.Log($"Range {page} paused={run.Movement.Paused}");
        }

        private void FrameRange()
        {
            bool lineup=rangePage==Guns.Length;
            var target=lineup ? ships[rangeModel].Motor.Snapshot.Kinematics.Position :
                DiagnosticPoint(rangeFocus==1?3:rangeFocus==2?1800:900);
            if(!lineup && rangeFocus==3 && weaponRun.Flights.Count>0)
                target=(Vector3)(Unity.Mathematics.float3)weaponRun.Flights.At(0).Position;
            float distance=lineup ? ships[rangeModel].Hull.Flight.Size.magnitude*1.35f : rangeFocus==0?1530:65;
            var direction=new Vector3(1,lineup ? .97f : .55f,lineup ? -.67f : -.16f).normalized;
            view.transform.SetPositionAndRotation(target+direction*distance*rangeZoom,Quaternion.LookRotation(-direction));
        }

        private void ComparePlasma()
        {
            bool heavy = ships[fireSource].Battery.Mounts[fireMount].At(0)?.Model.Calibre==InstallationCalibre.XL;
            var variants = SurvivalCatalog.Stock.P3Weapons.Models.Where(m=>m.Family==P3WeaponFamily.Energy && m.Id.Value!=Guns[0]).ToArray();
            rangeVariant = heavy ? 0 : Array.FindIndex(variants,m=>m.Calibre==InstallationCalibre.XL)+1;
            RangePage(0);
        }

        private void UpdateRange()
        {
            var key=Keyboard.current;
            if (key!=null)
            {
                if(key.escapeKey.wasPressedThisFrame && launchMode==1) { RestartScene(0,false); return; }
                if(key.spaceKey.wasPressedThisFrame) run.Movement.Paused=!run.Movement.Paused;
                if(key.f2Key.wasPressedThisFrame) hidden=!hidden;
                if(key.rKey.wasPressedThisFrame) RangePage(rangePage);
                if(key.tabKey.wasPressedThisFrame) { rangeModel=(rangeModel+1)%7; RangePage(6); }
                if(!rangeTest && rangePage<6)
                {
                    if(key.xKey.wasPressedThisFrame)
                    {
                        ComparePlasma();
                    }
                    if(key.cKey.wasPressedThisFrame) { rangeVariant++; RangePage(rangePage); }
                    if(key.hKey.wasPressedThisFrame) { bareHull=!bareHull; RangePage(rangePage); }
                    if(key.fKey.wasPressedThisFrame) rangeFocus=(rangeFocus+1)%4;
                }
                if(!rangeTest && rangePage==6)
                {
                    var motor=ships[rangeModel].Motor;
                    if(key.dKey.wasPressedThisFrame)
                    {
                        run.Movement.Paused=false;
                        run.QueueP3DiagnosticHit(motor.Snapshot.Id,motor.Snapshot.Stats.MaxShield*2,
                            motor.Snapshot.Stats.MaxHull*2);
                    }
                    if(key.tKey.wasPressedThisFrame)
                    {
                        rangeDrive=true;
                        run.Movement.Paused=false;
                    }
                }
                for(int i=0;i<rangeLabels.Length;i++)
                    if(key[(Key)((int)Key.Digit1+i)].wasPressedThisFrame) { rangeVariant=0; RangePage(i); }
            }
            rangeZoom=Mathf.Clamp(rangeZoom*Mathf.Exp(-(Mouse.current?.scroll.ReadValue().y ?? 0)*.001f),.08f,12);
            FrameRange();
            if(rangePage==Guns.Length && rangeDrive)
            {
                int phase=run.Movement.StepNumber/60%4;
                ships[rangeModel].Motor.Command=new MovementCommand(phase==0?Vector3.forward:
                    phase==1?Vector3.right:Vector3.zero,Vector3.zero,phase==2);
            }
            if (!rangeTest && rangePage<6 && run.Movement.StepNumber > 430) { RangePage(rangePage); return; }
            if (rangeTest)
            {
                if(show==null || !show.Covered)
                {
                    Debug.LogError("Range media failure "+show?.Coverage);
                    Application.Quit(1);
                    return;
                }
                if (!rangeShot && run.Movement.StepNumber>=90)
                {
                    Debug.LogError("Range failed "+rangePage);
                    Application.Quit(1);
                    return;
                }
                if (rangeShot && run.Movement.StepNumber>=100)
                {
                    if(rangePage==5)
                    {
                        RangePage(6);
                        Debug.Log("RANGE-PASS");
                        Application.Quit(0);
                        return;
                    }
                    RangePage(rangePage+1);
                    return;
                }
                run.AdvanceStep();
                if (run.Movement.StepNumber==(rangePage>=4 ? 5 : 28))
                    StartCoroutine(CaptureRange(rangePage));
            }
            else run.AdvanceFrame(Time.unscaledDeltaTime);
            foreach (var e in ships)
            {
                var s=e.Motor.Snapshot;
                e.View.transform.SetPositionAndRotation(s.Kinematics.Position,s.Kinematics.Orientation);
                if (s.Resources.LifeStatus==ShipLifeStatus.Destroyed) e.View.gameObject.SetActive(false);
            }
        }

        private System.Collections.IEnumerator CaptureRange(int page)
        {
            var args=Environment.GetCommandLineArgs();
            int index=Array.IndexOf(args,"-fleet-profile-dir");
            if (Application.isBatchMode || index<0 || index+1>=args.Length ||
                !File.Exists(Path.Combine(args[index+1],"G1-test-only"))) yield break;
            yield return new WaitForEndOfFrame();
            var frame=new Texture2D(Screen.width,Screen.height,TextureFormat.RGB24,false);
            frame.ReadPixels(new Rect(0,0,Screen.width,Screen.height),0,0);
            frame.Apply();
            File.WriteAllBytes(Path.Combine(args[index+1],$"range-{page}.rgb"),frame.GetRawTextureData());
            Destroy(frame);
        }

        private void DrawRange()
        {
            if (hidden) return;
            Theme();
            float scale = Mathf.Min(options.scale,Screen.width/1060f,Screen.height/460f);
            var prior = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale,scale,1));
            const float w=1000;
            float left=(Screen.width/scale-w)/2, bottom=Screen.height/scale;
            if (launchMode==1 && GUI.Button(new Rect(12,65,136,32),"В меню   Esc")) RestartScene(0);
            int next=GUI.Toolbar(new Rect(left,20,w,35),rangePage,rangeLabels);
            if(next!=rangePage) { rangeVariant=0; RangePage(next); }
            var label=rangePage==6 ? ships[rangeModel].Hull.Class.ToString() : rangeLabels[rangePage];
            string tools=rangePage==6 ? "D   Разрушение      T   Двигатель" :
                $"C   Вариант    /    {EquipmentName(ships[fireSource].Battery.Mounts[fireMount].At(0).Model.Id.Value)}     ·     X   Плазма S / XL     ·     H   {(bareHull?"Корпус":"Щит")}     ·     F   Камера {rangeFocus+1}";
            Fill(left,bottom-89,w,72,Ink);
            Label(left+18,bottom-81,w-36,tools,Aqua,true);
            Label(left+18,bottom-51,w-36,label+"     ·     "+T("rangeHelp"),Pale);
            GUI.matrix = prior;
        }
    }
}
