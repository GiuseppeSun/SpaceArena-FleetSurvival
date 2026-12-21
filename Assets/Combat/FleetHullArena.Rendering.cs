using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private sealed partial class FleetShow
        {
            private readonly Vector3[] stars = new Vector3[1550];
            private static readonly Color Steel = new(.19f,.26f,.34f);
            private void Stars()
            {
                var rng = new System.Random(1903);
                for (int i=0;i<stars.Length;i++)
                {
                    float z = (float)rng.NextDouble()*2-1;
                    float a = (float)rng.NextDouble()*Mathf.PI*2;
                    float r = Mathf.Sqrt(1-z*z);
                    stars[i]=new Vector3(Mathf.Cos(a)*r,z,Mathf.Sin(a)*r);
                }
            }

            private void Sky()
            {
                float distance = camera.farClipPlane*.87f;
                var forward = camera.transform.forward;
                for (int i=0; i<stars.Length; i++)
                {
                    if (Vector3.Dot(stars[i],forward)<.22f) continue;
                    var p = Eye+stars[i]*distance;
                    light.Flare(p,0,new Color(.61f,.77f,1,i%12==0 ? .43f : .19f),i%12==0 ? 5 : 2);
                    if (i%43==0 && opt.quality>0 && pressure==0)
                        light.Flare(p,distance*.53f,new Color(.15f,.23f,.65f,.024f));
                }
                // The yard is represented by the existing strategic base at sector centre.
                if (arena.outfitting == null) return;
                float damage = (float)(arena.Yard.Damage / arena.Yard.MaxHull);
                metal.Box(Vector3.zero,Quaternion.identity,new Vector3(80,115,80),Steel);
                for (int i=0;i<8;i++)
                {
                    var q=Quaternion.Euler(0,45*i,0);
                    var p=q*Vector3.forward*95;
                    metal.Box(p,q,new Vector3(81,22,32),Steel*1.6f);
                    if (i%2==0) metal.Box(p*.5f,q,new Vector3(24,16,95),Steel);
                    light.Line(p-q*Vector3.right*35+Vector3.up*12,p+q*Vector3.right*35+Vector3.up*12,
                        4,i<damage*8 ? Fire : Shield);
                }
                light.Flare(Vector3.up*62,40,Shield,3);
            }

            private void Ship(Entry entry, int tick)
            {
                var ship=entry.Motor.Snapshot;
                var pose=ship.Kinematics;
                var p=pose.Position;
                var q=pose.Orientation;
                var size=entry.Hull.Flight.Size;
                int cls=(int)entry.Hull.Class;
                Color side = ship.Side == ShipSide.Player ? Allies[opt.palette] : Enemies[opt.palette];
                Vector3 Point(float x,float y,float z) => p+q*Vector3.Scale(size,new Vector3(x,y,z));
                void Panel(float x,float y,float z,float w,float h,float l,Color tint) =>
                    metal.Box(Point(x,y,z),q,Vector3.Scale(size,new Vector3(w,h,l)),tint);
                float thrust = entry.Motor.Command.Translation.magnitude;
                float unit = size.y;
                float pixels = size.magnitude/Mathf.Max(.001f,light.Pixel(p));
                if (pixels < 5) return;
                var armour = Color.Lerp(Steel,Colours[cls],.17f);
                Panel(0,.52f,-.04f,.28f,.22f,.76f,armour);
                Panel(0,.68f,-.18f,.18f,.14f,.22f,Steel*.6f);
                light.Line(Point(-.08f,.755f,-.09f),Point(.08f,.755f,-.09f),unit*.07f,side,1);
                for (int i=-1;i<=1;i+=2)
                {
                    float x = i * .29f;
                    var nozzle=Point(x,0,-.52f);
                    var exhaust=nozzle-q*Vector3.forward*unit*(.26f+thrust*1.45f);
                    light.Flare(nozzle,unit*.4f,side,2);
                    light.Line(nozzle,exhaust,unit*.21f,side,1);
                    Panel(x,0,-.44f,.21f,.65f,.15f,Steel*.68f);
                    switch (entry.Hull.Class)
                    {
                        case FleetHullClass.F: Panel(x,.5f,-.12f,.10f,.14f,.43f,Steel); break;
                        case FleetHullClass.D: Panel(x,.46f,.17f,.21f,.45f,.54f,armour); break;
                        case FleetHullClass.C: Panel(i*.43f,.12f,0,.14f,1.1f,.88f,armour); break;
                        case FleetHullClass.U: Panel(i*.37f,.33f,-.06f,.23f,.7f,.28f,armour); break;
                        case FleetHullClass.O: Panel(x,.58f,-.32f,.11f,.59f,.26f,Steel); break;
                        case FleetHullClass.E: Panel(x,.55f,.01f,.26f,.23f,.87f,armour); break;
                        case FleetHullClass.A: Panel(i*.38f,.46f,-.16f,.18f,.55f,.6f,Steel); break;
                    }
                    light.Line(Point(x,.51f,-.33f),Point(x,.51f,.18f),unit*.035f,side,1);
                }
                if (pixels > 24)
                {
                    foreach (var m in entry.Battery.Mounts)
                    for (int j=0;j<m.Definition.Barrels;j++)
                    {
                        var gun=m.At(j);
                        if (gun == null) continue;
                        var b=m.Barrel(pose,j);
                        var width=Mathf.Max(.5f,unit*.029f)*(1+(int)gun.Model.Calibre*.38f);
                        metal.Box((b.Breech+b.Muzzle)*.5f,Quaternion.LookRotation(b.Direction),
                            new Vector3(width,width,(b.Muzzle-b.Breech).magnitude),Steel*.5f);
                        light.Flare(b.Muzzle,width*.87f,data.Tint[(int)gun.Model.Family]);
                    }
                }
                int level=FleetMedia.Damage(ship.Resources.Hull/ship.Stats.P3Resources.MaxHullHP);
                for (int i=0;i<level;i++)
                {
                    var hot=Point(i*.27f-.27f,.53f,.21f-i*.24f);
                    light.Flare(hot,unit*(.27f+.12f*Mathf.Sin(.7f*tick+i)),Fire,2);
                    if (level>=2) light.Line(hot,hot+q*stars[(tick/3+i)%stars.Length]*unit*.6f,unit*.04f,Fire);
                    if (level==3 && pressure==0 && opt.quality>0)
                        light.Flare(hot+Vector3.up*unit*(tick%35)/22,unit,new Color(.2f,.21f,.23f,.12f));
                }
            }

            private void DrawLive()
            {
                var flights=weapons.Flights;
                drawn=0;
                for (int i=0;i<flights.Count;i++)
                {
                    var shot=flights.At(i);
                    if (!tracks.TryGetValue(shot.Id.Value,out var path))
                    {
                        missing++;
                        Flight(shot,true);
                        if (!tracks.TryGetValue(shot.Id.Value,out path)) continue;
                    }
                    var head=V(shot.Position);
                    var tint=path.tint;
                    var px=light.Pixel(head);
                    float w=Mathf.Max(path.width,px*(opt.quality==0 ? 3.5f : 4.7f));
                    int count=path.length-1;
                    bool guided=path.family==2 || path.family==3;
                    int sections=guided ? Mathf.Min(6,count) : Mathf.Min(2,count);
                    Vector3 axis=V(shot.Velocity).normalized;
                    Vector3 right=Vector3.Cross(axis,Eye-head).normalized;
                    Vector3 next=head, edge=right*w;
                    float intensity=1;
                    for (int j=1;j<=sections;j++)
                    {
                        int back=(count*j+sections-1)/sections;
                        Vector3 point=path.Back(back);
                        float remaining=1f-(float)back/path.tail;
                        Vector3 side=Vector3.Cross(next-point,Eye-point).normalized;
                        if(Vector3.Dot(side,edge)<0) side=-side;
                        var startEdge=side*w*(.12f+.88f*remaining);
                        var color=tint;
                        color.a*=intensity;
                        light.Ribbon(point,next,startEdge,edge,color,remaining/intensity);
                        if(opt.quality>0)
                        {
                            color.a*=.13f;
                            light.Ribbon(point,next,startEdge*2.7f,edge*2.7f,color,remaining/intensity);
                        }
                        intensity=remaining;
                        next=point; edge=startEdge;
                    }
                    light.Flare(head,w*2.3f,tint);
                    light.Flare(head,w*.87f,Color.white);
                    if(guided && axis.sqrMagnitude>.5f)
                    {
                        var body=path.width;
                        metal.Box(head,Quaternion.LookRotation(axis),new Vector3(body*.42f,body*.42f,body*2),Steel*2);
                        if(path.family==3 && count>0)
                        {
                            var twin=right*w*.48f;
                            for(int j=-1;j<=1;j+=2)
                                light.Line(head+twin*j,head-axis*body*8+twin*j*1.6f,w*.34f,tint,1.3f);
                        }
                    }
                    drawn++;
                }
                peak=Mathf.Max(peak,drawn);
                if(drawn!=flights.Count) Debug.LogWarning($"Projectile coverage {drawn}/{flights.Count}");
            }

            private void Draw(Fx e,int tick)
            {
                float t = Mathf.Clamp01((tick-e.tick)/(float)e.life);
                if (e.frame==Time.frameCount && t>=1) t=.5f;
                float remaining=1-t;
                var tint=e.color;
                tint.a*=remaining;
                float w=e.width;
                var p=e.to;
                float min=opt.quality==0 ? 3.6f : opt.quality==1 ? 5.4f : 6.4f;
                switch(e.kind)
                {
                    case Kind.Beam:
                    case Kind.Intercept:
                    case Kind.Repair:
                        light.Line(e.from,p,w*(1+.17f*Mathf.Sin(tick*1.7f)),tint,min);
                        if(e.kind==Kind.Beam)
                        {
                            var haze=tint;
                            haze.a*=.25f;
                            light.Line(e.from,p,w*4,haze,min*4);
                            light.Line(e.from,p,w*.25f,Color.white,min*.25f);
                        }
                        light.Flare(e.from,w*5,tint,min*2);
                        light.Flare(p,w*3,tint,min);
                        break;
                    case Kind.Flash:
                        light.Flare(p,w,tint,12);
                        light.Line(p-camera.transform.right*w,p+camera.transform.right*w,w*.055f,tint,1);
                        break;
                    case Kind.Shield:
                        light.Flare(p,w,tint,12);
                        int n=opt.quality==0 ? 8 : 18;
                        Vector3 ring = p+camera.transform.right*w*(.25f+t);
                        for (int i=1;i<=n;i++)
                        {
                            float a=i*2*Mathf.PI/n;
                            var next=p+(camera.transform.right*Mathf.Cos(a)+camera.transform.up*Mathf.Sin(a))*w*(.25f+t);
                            light.Line(ring,next,w*.081f,tint,1);
                            ring=next;
                        }
                        break;
                    case Kind.Spark:
                        light.Flare(p,w,tint,6);
                        if (pressure>0) break;
                        for (int i=0;i<4+opt.quality*3;i++)
                        {
                            var v=stars[(e.tick+i)%stars.Length]*w;
                            light.Line(p+v*t,p+v*(t+.25f),w*.053f,tint,1);
                        }
                        break;
                    case Kind.Wreck:
                    case Kind.Blast:
                        if (e.kind==Kind.Wreck) p=e.from+e.to*(tick-e.tick)*.02f;
                        light.Flare(p,w*(.5f+2*t),tint,12);
                        for(int i=0;i<=e.family*2;i++)
                        {
                            float age=t-i*.095f;
                            if (age<0 || age>.46f) continue;
                            var q=p+stars[(e.tick+i)%stars.Length]*w*.6f;
                            light.Flare(q,w*(.2f+age*2),new Color(1,.64f,.16f,1-age*2),7);
                        }
                        if (pressure>0 || opt.quality==0) break;
                        for(int i=0;i<8+e.family*4;i++)
                        {
                            var dir=stars[(e.tick+23+i)%stars.Length];
                            var q=p+dir*w*t*2;
                            light.Line(q-dir*w*.19f,q,w*.054f,tint,1);
                            if(e.kind==Kind.Wreck && e.family>=2)
                                metal.Box(q,Quaternion.Euler(t*240,i*20,t*110),new Vector3(1,.6f,2)*w*.05f*remaining,Steel);
                        }
                        break;
                }
            }

            internal void Frame()
            {
                int tick=Tick;
                bool paused=arena.run.Movement.Paused;
                if (arena.waves?.Phase==P3RunPhase.Finished)
                {
                    clock+=Time.unscaledDeltaTime*50;
                    tick+=(int)clock;
                }
                if (Time.unscaledDeltaTime>.032f) { high++; low=0; }
                else if (Time.unscaledDeltaTime<.021f) { low++; high=0; }
                else high=low=0;
                if (high>=12) { pressure=Mathf.Min(2,pressure+1); high=0; }
                if (low>=90) { pressure=Mathf.Max(0,pressure-1); low=0; }
                if (tick!=lastTick || pool.Count>Limit || added>0)
                {
                    for (int i=pool.Count-1;i>=0;i--)
                    {
                        var e=pool[i];
                        if (tick-e.tick < e.life || e.frame==Time.frameCount && !paused) continue;
                        pool[i]=pool[pool.Count-1]; pool.RemoveAt(pool.Count-1);
                    }
                    lastTick=tick;
                    if (pool.Count>Limit)
                    {
                        pool.Sort((x,y)=>y.priority.CompareTo(x.priority));
                        rejected+=pool.Count-Limit;
                        pool.RemoveRange(Limit,pool.Count-Limit);
                    }
                }
                added=0;
                Vector3? engine=null;
                float power=0;
                int cls=0;
                if (light!=null)
                {
                    light.Begin(); metal.Begin();
                    Sky();
                    foreach (var e in arena.ships)
                    {
                        if (!e.View.isActiveAndEnabled || e.Marker) continue;
                        bool selected=arena.pilot!=null && e.Motor.Snapshot.Id==arena.pilot.PilotedCarrier;
                        if (selected && arena.pilot.Mode!=P3CameraMode.TacticalObserver)
                        {
                            engine=e.View.Center; power=e.Motor.Command.Translation.magnitude; cls=(int)e.Hull.Class;
                            if (arena.pilot.Mode==P3CameraMode.ManualFirstPerson) continue;
                        }
                        Ship(e,tick);
                    }
                    DrawLive();
                    foreach (var e in pool) Draw(e,tick);
                    light.End(); metal.End();
                }
                Sound?.Frame(paused,arena.waves?.Phase ?? P3RunPhase.Battle,arena.waves?.Defeated ?? false,engine,power,cls);
            }
        }
    }
}
