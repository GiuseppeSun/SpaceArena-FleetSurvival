using System.Collections.Generic;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private sealed partial class FleetShow
        {
            private readonly Dictionary<long,int> recoil = new();

            private void Turret(Entry entry,P3Mount mount,int tick)
            {
                var pose=entry.Motor.Snapshot.Kinematics;
                mount.Geometry(pose,out var pivot,out var frame);
                var flat=Vector3.ProjectOnPlane(mount.LocalAim,Vector3.up);
                var yaw=flat.sqrMagnitude>.0001f ? frame*Quaternion.LookRotation(flat) : frame;
                int slots=mount.Definition.Barrels;
                float r=.36f+.09f*(int)mount.Definition.Calibre;
                var up=frame*Vector3.up;
                metal.Tube(pivot-up*r,pivot,frame*Quaternion.Euler(-90,0,0),r*2,r*1.6f,Steel);
                metal.Box(pivot,yaw,new Vector3((slots-1)*1.5f+r*2.6f,1.8f*r,3*r),Steel*1.4f);
                for (int j=0;j<slots;j++)
                {
                    var gun=mount.At(j);
                    if (gun==null) continue;
                    var b=mount.Barrel(pose,j);
                    var q=frame*Quaternion.LookRotation(mount.LocalAim);
                    var a=b.Breech;
                    var z=b.Muzzle;
                    var axis=b.Direction;
                    int c=(int)gun.Model.Calibre;
                    int f=(int)gun.Model.Family;
                    var tint=data.Tint[f];
                    var phase=mount.Phase(tick);
                    var pattern=gun.Stats.Pattern;
                    double seconds=pattern?.CooldownSeconds ?? (60d/gun.Stats.RoundsPerMinute);
                    float progress=1-Mathf.Clamp01((float)((mount.FireAt-tick)/System.Math.Max(1,seconds*50)));
                    float charge=phase==P3MountPhase.Charging ?
                        Mathf.Clamp01((float)((tick-mount.ActionStart)/System.Math.Max(1,50*(pattern?.DurationSeconds ?? 0)))) :
                        phase==P3MountPhase.Cooldown && pattern?.Mode!=P3FireMode.Continuous ?
                            Mathf.InverseLerp(.72f,1,progress) : 0;
                    switch(f)
                    {
                        case 1:
                            if (recoil.TryGetValue(gun.Id.Value,out int fired))
                            {
                                double ready=mount.HasAction?mount.ActionAt:mount.FireAt;
                                float kick=1-Mathf.Clamp01((tick-fired)/Mathf.Max(1,(float)(ready-fired)));
                                z-=axis*(r*1.65f*kick*kick);
                                if(kick<=0) recoil.Remove(gun.Id.Value);
                            }
                            metal.Tube(a,z,q,r,r*.7f,Steel*.74f);
                            metal.Tube(z-axis*r,z,q,r,r,Steel*1.35f);
                            break;
                        case 0:
                            light.Line(a,z,r*.8f,Color.Lerp(tint,Color.white,charge)*(.4f+charge));
                            for(int k=0;k<4+c;k++)
                            {
                                var p=Vector3.Lerp(a,z,(k+.7f)/(4+c));
                                metal.Tube(p-axis*.13f,p+axis*.13f,q,r*1.18f,r*1.18f,Steel*1.3f);
                                if(c>0 && charge>0 && (c<3 || k<charge*7))
                                    light.Flare(p,r*2,new Color(.3f,1,.6f,charge));
                            }
                            break;
                        case 2:
                            metal.Box((a+z)*.5f,q,new Vector3(r*2,r*2,(z-a).magnitude),Steel);
                            metal.Tube(z,z+axis*.06f,q,r*.88f,0,Color.black);
                            for(int k=0;k<4;k++)
                                metal.Box(a+axis*(.4f+k*.22f)+q*Vector3.up*r,q,new Vector3(r*1.6f,.06f,.12f),Steel*.16f);
                            break;
                        case 3:
                            for(int k=-1;k<=1;k+=2)
                                metal.Box((a+z)*.5f+q*new Vector3(k*r,-r*.6f,0),q,
                                    new Vector3(.26f,.45f,(z-a).magnitude),Steel);
                            if(phase==P3MountPhase.Ready || phase==P3MountPhase.SequentialVolley && j>=mount.NextSlot)
                                Round(a,z,q,r,Steel*2);
                            break;
                        case 4:
                            metal.Tube(a,z,q,r*1.25f,r*.6f,Steel);
                            light.Flare(z,r,tint);
                            break;
                    }
                    if ((f==0 || f==4) && charge>0)
                        light.Flare(z,r*(1+5*charge),new Color(2,2,2,charge*charge));
                }
            }

            private void Round(Vector3 a,Vector3 z,Quaternion q,float radius, Color tint)
            {
                var shoulder=Vector3.Lerp(a,z,.67f);
                var tip=Vector3.Lerp(a,z,.87f);
                metal.Tube(a,shoulder,q,radius,radius,tint,2);
                metal.Tube(shoulder,tip,q,radius,radius*.7f,tint*1.2f,2);
                metal.Tube(tip,z,q,radius*.7f,0,tint*1.35f,2);
            }
        }
    }
}
