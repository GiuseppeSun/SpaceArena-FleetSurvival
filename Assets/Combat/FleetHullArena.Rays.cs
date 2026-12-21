using System.Collections.Generic;
using UnityEngine;
using FleetSurvival.Core;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private sealed partial class FleetShow
        {
            private struct RayFrame
            {
                internal Vector3 a,b,scar;
                internal long target;
                internal Color color;
                internal int tick,calibre,frame;
                internal float width;
                internal bool continuous,shield;
            }
            private readonly Dictionary<long,RayFrame> rays=new();
            private readonly HashSet<long> emitting=new();
            private readonly List<long> ended=new();
            private int rayCount,rayExpected,rayMissing,rayClipped,rayVisible;
            private readonly Plane[] frustum=new Plane[6];
            private readonly Dictionary<long,int> rayDetail=new();

            private void SyncRays(bool restoring)
            {
                emitting.Clear();
                foreach(var e in arena.ships) Scan(e.Motor.Snapshot,e.Battery);
                if (arena.station != null) Scan(arena.station.Motor.Snapshot,arena.station.Battery);

                void Scan(ShipSnapshot s,P3Battery battery)
                {
                    if(battery==null || s.Resources.LifeStatus!=ShipLifeStatus.Alive) return;
                    var mounts=battery.Mounts;
                    for(int index=0;index<mounts.Count;index++)
                    {
                        var m=mounts[index];
                        if(m.Phase(Tick)!=P3MountPhase.ActiveBeam) continue;
                        for(int j=0;j<m.Definition.Barrels;j++)
                        {
                            var gun=m.ActiveBarrel(j);
                            if(gun==null) continue;
                            emitting.Add(gun.Id.Value);
                            if(restoring) RegisterRay(weapons.InspectBeam(m,s,j),true);
                        }
                    }
                }
                ended.Clear();
                foreach(var pair in rays)
                {
                    var r=pair.Value;
                    if(r.continuous ? emitting.Contains(pair.Key) : Tick-r.tick<5 || r.frame==Time.frameCount) continue;
                    if(r.calibre>0) Add(Kind.Beam,r.a,r.b,r.color,r.width,3+r.calibre*2,r.calibre);
                    ended.Add(pair.Key);
                }
                foreach(long key in ended) { rays.Remove(key); rayDetail.Remove(key); }
            }

            private void Beam(P3BeamEvent b) => RegisterRay(b,false);
            private void RegisterRay(P3BeamEvent b,bool restoring)
            {
                var a=V(b.Start);
                var end=V(b.End);
                int c=(int)b.Calibre;
                bool sustain=b.Mode==P3FireMode.Continuous;
                var col=data.Tint[4];
                float width=data.widths[4]*data.scale[c]*(sustain?1:1.55f);
                if(data.Overrides.TryGetValue(b.Model.Value,out var style))
                {
                    ColorUtility.TryParseHtmlString(style.color,out col);
                    col.a=style.gain;
                    width*=style.width;
                }
                long id=b.Barrel.Value;
                bool prior=rays.TryGetValue(id,out var previous);
                bool start=!sustain || !prior;
                Vector3 scar=default;
                if(c>=2 && b.HullLostHP>0 && targets.TryGetValue(b.Target.Value,out var victim))
                {
                    var pose=victim.Motor.Snapshot.Kinematics;
                    scar=Quaternion.Inverse(pose.Orientation)*(end-pose.Position);
                    if(!start && previous.target==b.Target.Value && previous.scar!=default)
                        Add(Kind.Scar,previous.scar,scar,Fire,width*.43f,36,c,4,b.Target.Value);
                }
                rays[id]=new RayFrame {a=a,b=end,color=col,width=width,calibre=c,tick=Tick,frame=Time.frameCount,
                    scar=scar,target=b.Target.Value,continuous=sustain,shield=b.ShieldLostF>0};
                if(restoring) return;
                if(start)
                {
                    Audio(4,a,c,b.Source.Value);
                    Add(Kind.Flash,V(b.Direction),a,col,width*(b.Mode==P3FireMode.Charged?9:4),4,c,4);
                }
                Impact(end,b.ShieldLostF,b.HullLostHP,c,4,b.Target.Value);
            }

            private void DrawRays(int tick)
            {
                rayExpected=emitting.Count;
                rayCount=rayClipped=rayVisible=0;
                GeometryUtility.CalculateFrustumPlanes(camera,frustum);
                foreach(var pair in rays)
                {
                    var r=pair.Value;
                    if(!r.continuous) rayExpected++;
                    int c=r.calibre;
                    var a=r.a;
                    var b=r.b;
                    float lo=0,hi=1;
                    foreach(var plane in frustum)
                    {
                        float da=plane.GetDistanceToPoint(a),db=plane.GetDistanceToPoint(b);
                        if(da<0 && db<0) { hi=-1; break; }
                        if(da<0) lo=Mathf.Max(lo,da/(da-db));
                        if(db<0) hi=Mathf.Min(hi,da/(da-db));
                    }
                    if(hi<lo) { rayClipped++; continue; }
                    rayVisible++;
                    a=Vector3.Lerp(r.a,r.b,lo);
                    b=Vector3.Lerp(r.a,r.b,hi);
                    int before=ink.VertexCount+light.VertexCount;
                    float w=r.width;
                    float min=1.1f+c*.42f;
                    var tint=r.color;
                    if(c==3) w*=1+.13f*Mathf.Sin(tick*1.13f);
                    rayDetail.TryGetValue(pair.Key,out var last);
                    int detail=FleetMedia.Detail(r.width/light.Pixel((a+b)*.5f),last,data.lod[0],data.lod[1]);
                    rayDetail[pair.Key]=detail;
                    bool far=arena.orbit;
                    if(far) ink.Line(a,b,min*light.Pixel(b),new Color(1,.035f,.19f),min);
                    else
                    {
                        if(r.shield && hi==1)
                        {
                            float length=(b-a).magnitude;
                            var absorption=Vector3.Lerp(b,a,Mathf.Min(.4f,w*6/Mathf.Max(.001f,length)));
                            light.Line(a,absorption,w,tint,min);
                            light.Line(b,absorption,w,tint,min,.13f);
                        }
                        else light.Line(a,b,w,tint,min);
                        if(c>0)
                        {
                            tint.a*=.19f;
                            light.Line(a,b,w*3,tint,min*2);
                            light.Line(a,b,w*.25f,Color.white,min*.28f);
                        }
                        if(c==3 && pressure==0)
                        {
                            for(int i=0;i<5;i++)
                                light.Flare(Vector3.Lerp(a,b,(tick*.09f+i*.2f)%1),w*2,tint);
                            if(Distort) warp.Line(a,b,w*5,Color.white);
                        }
                        if(r.shield && hi==1) light.Flare(b,w*4,Shield);
                    }
                    if(ink.VertexCount+light.VertexCount>before) rayCount++; else rayMissing++;
                }
                foreach(var id in emitting) if(!rays.ContainsKey(id)) rayMissing++;
            }
        }
    }
}
