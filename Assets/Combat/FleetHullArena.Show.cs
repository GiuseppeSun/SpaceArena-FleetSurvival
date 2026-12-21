using System;
using System.Collections.Generic;
using FleetSurvival.Core;
using FleetSurvival.Ballistics;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private FleetShow show;
        private void BindShow()
        {
            if (show != null || !material || !view || Array.IndexOf(Environment.GetCommandLineArgs(), "-fleet-no-media") >= 0) return;
            var media = FleetMedia.Read(false);
            if (media == null) return;
            show = new FleetShow(this,media);
            foreach (var e in ships) FinishHull(e);
            weaponTrails?.SetVisible(false);
        }

        private void FinishHull(Entry e)
        {
            var root = e.View.transform;
            Paint(root.GetComponent<MeshRenderer>(),Color.Lerp(new Color(.115f,.16f,.22f),Colours[(int)e.Hull.Class],.27f));
            foreach (Transform child in root)
                if (child.name == "Cube") child.gameObject.SetActive(false);
        }

        private sealed partial class FleetShow : IDisposable
        {
            private readonly FleetHullArena arena;
            private readonly FleetMedia data;
            private readonly FleetCanvas light, metal;
            private readonly ArenaBoundaryView grid;
            internal readonly FleetSound Sound;
            private readonly Camera camera;
            private readonly G1Options opt;
            private readonly P3WeaponRun weapons;
            private int Tick => arena.run.Movement.StepNumber;
            private Vector3 Eye => camera.transform.position;
            private static Vector3 V(double3 p) => (Vector3)(float3)p;
            private static readonly Color Fire = new(1,.26f,.038f), Shield = new(.04f,.6f,1);
            private enum Kind { Scar, Afterglow, Field, Beam, Flash, Shield, Spark, Blast, Wreck, Intercept, Repair }
            private struct Fx
            {
                internal Kind kind;
                internal int calibre;
                internal bool local;
                internal Vector3 from,to,size;
                internal Quaternion orientation;
                internal Color color;
                internal float width;
                internal int tick,life,priority,family,frame;
                internal long owner;
            }

            private readonly List<Fx> pool = new();
            // The lifetime of a projectile is independent of the transient effects budget.
            private sealed class Trace
            {
                internal readonly Vector3[] samples = new Vector3[51];
                internal int latest, length, family, tail, calibre, detail;
                internal Vector2 heading;
                internal Color tint;
                internal float width;
                internal void Append(Vector3 p)
                {
                    latest=(latest+1)%samples.Length;
                    samples[latest]=p;
                    length=Math.Min(length+1,tail+1);
                }
                internal Vector3 Back(int offset) => samples[(latest+samples.Length-offset)%samples.Length];
            }

            private readonly Dictionary<long,Trace> tracks = new();
            private readonly Stack<Trace> spare = new();
            private int drawn, missing, peak;
            private void Retire(long id)
            {
                if (tracks.Remove(id,out var trace)) spare.Push(trace);
            }

            internal string Coverage => $"heads={drawn} peak={peak} missing={missing} visible={submitted}/{visible} behind={behind} clipped={outside} " +
                $"markers={markers}/{expectedMarkers} beams={rayCount}/{rayVisible} beamClipped={rayClipped} beamExpected={rayExpected} missingBeams={rayMissing}";
            internal bool Covered => missing==0 && rayMissing==0 && visible==submitted && markers==expectedMarkers && rayCount+rayClipped==rayExpected;

            private int demand, rejected, replaced, pressure, high, low, added;
            private int Limit => data.limits[opt.quality] >> pressure;
            private int lastTick, cursor;
            private float clock;
            internal bool SaturationCheck()
            {
                if (Sound == null) return false;
                for (int i=0;i<Sound.Limit*2;i++)
                    Sound.Emit(1,Eye+Vector3.right*(i*450),15+i);
                Sound.Emit(8,Eye,1200,3);
                Sound.Alert();
                return Sound.Stolen>0 && Sound.HasHeavyVoice;
            }
            internal string Metrics => $"FX {pool.Count}/{Limit} +{demand} -{rejected} ↺{replaced} " +
                $"tracks={tracks.Count} lights={activeLamps} vertices={vertexCount} pressure={pressure}";
            internal string Mix => Sound == null ? "Audio —" :
                $"♫ {Sound.Active}/{Sound.Limit} ↑{Sound.Peak} +{Sound.Merged} -{Sound.Dropped} ↺{Sound.Stolen}";

            internal FleetShow(FleetHullArena a, FleetMedia m)
            {
                arena = a; camera = a.view; data = m; opt = a.options; weapons = a.weaponRun;
                lastTick = Tick;
                var args=Environment.GetCommandLineArgs();
                if (Array.IndexOf(args,"-g56-check")>=0 || a.range || Array.IndexOf(args,"-mass-view")>=0)
                {
                    if (Array.IndexOf(args,"-g56-tiny")>=0) data.limits=new[] { 24,24,24 };
                    if (Array.IndexOf(args,"-g56-low")>=0) { opt.quality=0; m.voices=16; }
                    if (Array.IndexOf(args,"-g56-high")>=0) { opt.quality=2; m.voices=64; }
                }
                camera.farClipPlane = Mathf.Max(camera.farClipPlane,(float)weapons.Flights.ArenaRadius * 2.4f);
                var glow = Resources.Load<Shader>("FleetGlow");
                var steel = Resources.Load<Shader>("FleetMetal");
                if (glow && steel && Resources.Load<Shader>("FleetInk") && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                {
                    light = new FleetCanvas(camera,a.transform,glow);
                    metal = new FleetCanvas(camera,a.transform,steel);
                    grid = new ArenaBoundaryView(a.transform,a.material,(float)weapons.Flights.ArenaRadius);
                    Stars();
                    SetupOptics();
                }
                if (AudioSettings.outputSampleRate > 0 && !Application.isBatchMode)
                    Sound = new FleetSound(a.transform,camera,opt,m,m.voices);
                var f = weapons.Flights;
                for (int i=0;i<f.Count;i++)
                {
                    var shot = f.At(i);
                    // Restore a stationary head on the pause frame without a launch sound.
                    Flight(shot,true);
                }
                SampleShields(true);
                SyncRays(true);
                weapons.FlightsAdvanced += Capture;
                a.run.StepCompleted += CaptureLaunches;
                weapons.FlightFinished += Hit;
                weapons.GuidedFinished += End;
                weapons.Explosion += Explosion;
                weapons.ExplosionImpact += Splash;
                weapons.BeamApplied += Beam;
                weapons.Modules.Interception += Intercept;
                weapons.Modules.RepairApplied += Repair;
                a.run.Destroyed += Death;
            }

            public void Dispose()
            {
                weapons.FlightsAdvanced -= Capture;
                arena.run.StepCompleted -= CaptureLaunches;
                weapons.FlightFinished -= Hit;
                weapons.GuidedFinished -= End;
                weapons.Explosion -= Explosion;
                weapons.ExplosionImpact -= Splash;
                weapons.BeamApplied -= Beam;
                weapons.Modules.Interception -= Intercept;
                weapons.Modules.RepairApplied -= Repair;
                arena.run.Destroyed -= Death;
                ReleaseOptics();
                Sound?.Dispose(); grid?.Dispose(); light?.Dispose(); metal?.Dispose();
            }

            private void Add(Kind kind, Vector3 from, Vector3 to, Color color, float width, int life,
                int calibre, int family = 0, long owner = 0, Vector3 size=default, Quaternion orientation=default)
            {
                demand++;
                int priority = FleetMedia.Score(calibre,Vector3.Distance(Eye,kind==Kind.Wreck?from:to),kind == Kind.Wreck && calibre >= 2);
                if (kind == Kind.Beam || kind==Kind.Blast) priority += 90;
                if (kind == Kind.Flash || kind == Kind.Repair) priority -= 30;
                if (added >= Limit && priority < 300) { rejected++; return; }
                var e = new Fx { kind=kind, size=size, orientation=orientation, calibre=calibre, from=from, to=to, color=color, width=width, life=life,
                    tick=Tick, priority=priority, family=family, frame=Time.frameCount, owner=owner };
                if ((kind==Kind.Shield || kind==Kind.Spark) && targets.TryGetValue(owner,out var target))
                {
                    var pose=target.Motor.Snapshot.Kinematics;
                    var inv=Quaternion.Inverse(pose.Orientation);
                    e.local=true;
                    e.to=inv*(to-pose.Position);
                    e.from=e.to.sqrMagnitude>.0001f ? e.to.normalized : Vector3.up;
                }
                if (pool.Count < Limit) pool.Add(e);
                else
                {
                    int slot = -1;
                    // Bound admission work even during a simultaneous broadside.
                    int probes = Math.Min(32,pool.Count);
                    for (int probe = 0; probe < probes; probe++)
                    {
                        int i = cursor = (cursor+1)%pool.Count;
                        var prev = pool[i];
                        if (Tick-prev.tick >= prev.life && prev.frame != Time.frameCount) { slot=i; break; }
                        if (prev.priority > priority || prev.priority == priority && prev.tick == Tick) continue;
                        if (slot < 0 || prev.priority < pool[slot].priority ||
                            prev.priority == pool[slot].priority && prev.tick < pool[slot].tick) slot=i;
                    }
                    if (slot < 0) { rejected++; return; }
                    pool[slot] = e; replaced++;
                }
                added++;
            }

            private void Audio(int key, Vector3 p, int cal, long carrier = 0)
            {
                if (Sound == null) return;
                int score = FleetMedia.Score(cal,Vector3.Distance(Eye,p),key==8 || key==19 || key==21);
                if (arena.pilot?.InputActive == true && arena.pilot.SelectedCarrier.Value == carrier) score += 240;
                Sound.Emit(key,p,score,cal);
            }

            private void Capture()
            {
                var f = weapons.Flights;
                for (int i=0;i<f.Count;i++) Flight(f.At(i));
                for (int i=0;i<f.EventCount;i++) Flight(f.Events[i].Shot);
            }

            // Batteries launch after FlightsAdvanced. Capture their initial state before drawing.
            private void CaptureLaunches()
            {
                SampleShields(false);
                SyncRays(false);
                var f=weapons.Flights;
                for(int i=0;i<f.Count;i++)
                    if (!tracks.ContainsKey(f.At(i).Id.Value)) Flight(f.At(i));
            }

            private void Flight(in Projectile shot, bool restored=false)
            {
                var id = shot.Id.Value;
                Vector3 p = V(shot.Position);
                if (tracks.TryGetValue(id,out var active))
                {
                    active.Append(p);
                    return;
                }
                Vector3 start;
                int family,cal;
                string model;
                if (shot.IsGuided)
                {
                    var launch = shot.Guided.Launch;
                    family = launch.Parameters.Family == GuidedFamily.Torpedo ? 3 : 2;
                    cal = launch.Calibre;
                    model = launch.Model.Value;
                    start = V(launch.Position);
                }
                else if (shot.Ordinary != null)
                {
                    var launch = shot.Ordinary.Launch;
                    family = launch.Style == ProjectileStyle.Cannon ? 1 : 0;
                    cal = launch.Calibre;
                    model = launch.Model.Value;
                    start = V(launch.Position);
                }
                else return;
                var color = data.Tint[family];
                float width = data.widths[family]*data.scale[cal];
                int tail = data.tails[family];
                if (data.Overrides.TryGetValue(model,out var style))
                {
                    ColorUtility.TryParseHtmlString(style.color,out color);
                    color.a = style.gain; width *= style.width; tail = style.tail;
                }
                var track = spare.Count==0 ? new Trace() : spare.Pop();
                track.latest=track.length=0;
                track.calibre=cal; track.detail=1; track.heading=Vector2.up;
                track.tail=tail; track.family=family; track.width=width; track.tint=color;
                tracks.Add(id,track);
                if (!restored)
                {
                    if ((start-p).sqrMagnitude>1e-8f) track.Append(start);
                    var dir=shot.IsGuided ? V(shot.Guided.Launch.Direction) : V(shot.Ordinary.Launch.Direction);
                    if (family==1) recoil[shot.Ordinary.Launch.WeaponInstance.Value]=Tick;
                    Add(Kind.Flash,dir,start,color,width*3,4+cal*2,cal,family);
                    Audio(family,start,cal,shot.Source.Value);
                }
                track.Append(p);
            }

            private void Hit(P3FlightResult hit)
            {
                var shot = hit.Flight.Shot;
                Retire(shot.Id.Value);
                if(shot.Style==ProjectileStyle.Cannon && hit.Flight.Reason==EndReason.Hit)
                {
                    int c=shot.Ordinary?.Launch.Calibre ?? 0;
                    Add(Kind.Blast,Vector3.zero,V(shot.Position),Fire,14*data.scale[c],data.duration[c],c,1);
                    Audio(7,V(shot.Position),c);
                }
                Impact(V(shot.Position),hit.ShieldLostF,hit.HullLostHP,shot.Ordinary?.Launch.Calibre ?? 0,
                    shot.Style == ProjectileStyle.Laser ? 0 : 1,hit.Flight.Target.Value);
            }

            private void End(FlightEnd end)
            {
                long id=end.Shot.Id.Value;
                if(tracks.TryGetValue(id,out var path))
                {
                    var next=V(end.Shot.Position);
                    int n=path.length-1;
                    for(int j=1;j<=Mathf.Min(n,6);j++)
                    {
                        var point=path.Back(n*j/Mathf.Min(n,6));
                        Add(Kind.Afterglow,point,next,path.tint,path.width,18-j*2,path.calibre);
                        next=point;
                    }
                }
                Retire(id);
            }
            private void Explosion(GuidedExplosion e)
            {
                int cal = e.Ordnance.Launch.Calibre;
                var p = V(e.Position);
                blastFamily=e.Ordnance.Launch.Parameters.Family==GuidedFamily.Torpedo ? 3 : 2;
                blastCal=cal;
                Add(Kind.Blast,p,p,blastFamily==3?Shield:Fire,e.Radius,data.duration[cal]*2,cal,blastFamily);
                Audio(blastFamily==3?19:7,p,cal);
            }

            // B publishes the explosion immediately before its contiguous impact list.
            private int blastFamily,blastCal;
            private void Splash(GuidedImpact hit) =>
                Impact(V(hit.ClosestPoint),hit.ShieldLostF,hit.HullLostHP,blastCal,blastFamily,hit.Target.Value);

            private void Impact(Vector3 p, float shield, float hull, int cal, int family, long target)
            {
                if (shield > 0)
                {
                    Add(Kind.Shield,Vector3.up,p,Shield,10*data.scale[cal],data.duration[cal],cal,family,target);
                    Audio(5,p,cal,target);
                }
                if (hull > 0)
                {
                    Add(Kind.Spark,Vector3.up,p,family==0 ? data.Tint[0] : Fire,
                        8*data.scale[cal],data.duration[cal]*(cal>=2?2:1),cal,family,target);
                    if (hull>0) Audio(6,p,cal,target);
                }
            }

            private void Intercept(P3PointDefenseEvent e)
            {
                Add(Kind.Intercept,V(e.Origin),V(e.Position),new Color(.84f,.22f,1),2,3,1);
                if (e.Destroyed)
                {
                    Add(Kind.Spark,V(e.Position),V(e.Position),Color.magenta,25,7,2);
                    Audio(9,V(e.Position),1);
                }
            }

            private void Repair(P3RepairEvent e)
            {
                if (e.Actual>0) Add(Kind.Repair,V(e.Origin),V(e.ClosestPoint),Color.green,2,2,0);
            }

            private void Death(CombatDamage d)
            {
                foreach (var e in arena.ships)
                {
                    if (e.Motor.Snapshot.Id != d.After.Id) continue;
                    var pose=d.After.Kinematics;
                    int c=(int)e.Hull.Class;
                    int size = c < 2 ? 0 : c < 4 ? 1 : c < 6 ? 2 : 3;
                    Add(Kind.Wreck,pose.Position,pose.LinearVelocity,Fire,e.Hull.Flight.Size.magnitude*.55f,20+c*c*5,size,c,0,e.Hull.Flight.Size,pose.Orientation);
                    Audio(size>=2?21:7,pose.Position,size);
                    break;
                }
            }
        }
    }
}
