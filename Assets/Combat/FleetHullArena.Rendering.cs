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
                if (arena.outfitting == null || arena.waves?.Defeated == true) return;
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
                var thrust=entry.Motor.FlightThrust/entry.Hull.Flight.ForwardAcceleration;
                float unit = size.y;
                float pixels = size.magnitude/Mathf.Max(.001f,light.Pixel(p));
                if (pixels < 5) return;
                if(ship.Resources.Shield>0 && ship.Stats.MaxShield>0 && pixels>16)
                    Field(entry,1,.022f*ship.Resources.Shield/ship.Stats.MaxShield);
                var armour = Color.Lerp(Steel,Colours[cls],.17f);
                Panel(0,.52f,-.04f,.28f,.22f,.76f,armour);
                Panel(0,.68f,-.18f,.18f,.14f,.22f,Steel*.6f);
                light.Line(Point(-.08f,.755f,-.09f),Point(.08f,.755f,-.09f),unit*.07f,side,1);
                for (int i=-1;i<=1;i+=2)
                {
                    float x = i * .29f;
                    var nozzle=Point(x,0,-.52f);
                    Jet(nozzle,q*Vector3.back,unit,Mathf.Clamp01(thrust.z),cls,tick);
                    Jet(Point(x,0,.51f),q*Vector3.forward,unit*.67f,Mathf.Clamp01(-thrust.z),cls,tick);
                    Jet(Point(.51f*i,0,0),q*Vector3.right*i,unit*.56f,Mathf.Clamp01(-thrust.x*i),cls,tick);
                    Jet(Point(x,-Mathf.Sign(thrust.y)*.52f,0),q*Vector3.down*Mathf.Sign(thrust.y),
                        unit*.56f,Mathf.Clamp01(Mathf.Abs(thrust.y)),cls,tick);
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
                    var mounts=entry.Battery.Mounts;
                    for(int i=0;i<mounts.Count;i++) Turret(entry,mounts[i],tick);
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
                        w*=e.calibre>=2 ? remaining : 1; min*=remaining; goto case Kind.Intercept;
                    case Kind.Intercept:
                    case Kind.Repair:
                        light.Line(e.from,p,w*(1+.17f*Mathf.Sin(tick*1.7f)),tint,min);
                        if(e.kind==Kind.Beam)
                        {
                            var haze=tint;
                            haze.a*=.25f;
                            light.Line(e.from,p,w*4,haze,min*4);
                            light.Line(e.from,p,w*.25f,Color.white*remaining,min*.25f);
                        }
                        light.Flare(e.from,w*5,tint,min*2);
                        light.Flare(p,w*3,tint,min);
                        break;
                    case Kind.Scar:
                        if(targets.TryGetValue(e.owner,out var victim))
                        {
                            var pose=victim.Motor.Snapshot.Kinematics;
                            light.Line(pose.Position+pose.Orientation*e.from,pose.Position+pose.Orientation*p,
                                w*remaining,tint,remaining);
                        }
                        break;
                    case Kind.Afterglow:
                        light.Line(e.from,p,w*remaining,tint,0,.4f);
                        break;
                    case Kind.Field:
                        if(targets.TryGetValue(e.owner,out var entry))
                            Field(entry,e.family==0?1+t*.55f:1,remaining*(e.family==0?.12f:.32f));
                        break;
                    case Kind.Flash: Muzzle(e,t); break;
                    case Kind.Shield:
                    case Kind.Spark: Contact(e,t); break;
                    case Kind.Blast: Detonation(e,t); break;
                    case Kind.Wreck: Wreck(e,t); break;
                }
            }

            internal void Frame()
            {
                int tick=Tick;
                bool paused=arena.run.Movement.Paused;
                if (arena.waves?.Phase==P3RunPhase.Finished)
                {
                    paused=false;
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
                        if(e.kind==Kind.Wreck && e.calibre>=2 && lastTick<e.tick+e.life/2 && tick>=e.tick+e.life/2)
                            Audio(8,e.from+e.to*(e.life*.01f),e.calibre);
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
                float nearest=float.MaxValue;
                if (light!=null)
                {
                    light.Begin(); metal.Begin(); BeginOptics();
                    Sky();
                    foreach (var e in arena.ships)
                    {
                        if (!e.View.isActiveAndEnabled) continue;
                        bool selected=arena.pilot!=null && e.Motor.Snapshot.Id==arena.pilot.PilotedCarrier;
                        float level=Mathf.Clamp01(e.Motor.FlightThrust.magnitude/e.Hull.Flight.ForwardAcceleration);
                        float d=selected?0:(Eye-e.View.Center).sqrMagnitude;
                        if(level>.002f && d<nearest)
                        {
                            nearest=d;
                            engine=e.View.Center; power=level; cls=(int)e.Hull.Class;
                        }
                        if(e.Marker || selected && arena.pilot.Mode==P3CameraMode.ManualFirstPerson) continue;
                        Ship(e,tick);
                    }
                    DrawLive(); DrawRays(tick);
                    foreach (var e in pool) if (!arena.orbit || e.kind != Kind.Beam) Draw(e,tick);
                    vertexCount=light.VertexCount+metal.VertexCount+ink.VertexCount+(warp?.VertexCount??0);
                    light.End(); metal.End(); ink.End(); warp?.End();
                }
                Vector3? beam=null;
                float distance=float.MaxValue;
                foreach(var ray in rays.Values)
                {
                    float d=(ray.a-Eye).sqrMagnitude;
                    if(!ray.continuous || d>=distance) continue;
                    beam=ray.a;
                    distance=d;
                }
                Sound?.Frame(paused,arena.waves?.Phase ?? P3RunPhase.Battle,arena.waves?.Defeated ?? false,engine,power,cls,beam,(float)arena.tempo.Rate);
            }
        }
    }
}
