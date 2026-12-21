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
            private enum Kind { Beam, Flash, Shield, Spark, Blast, Wreck, Intercept, Repair }
            private struct Fx
            {
                internal Kind kind;
                internal Vector3 from,to;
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
                internal int latest, length, family, tail;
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

            internal string Coverage => $"heads={drawn} peak={peak} missing={missing}";
            private readonly Dictionary<long, int> beamSound = new();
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
            internal string Metrics => $"FX {pool.Count}/{Limit} +{demand} -{rejected} ↺{replaced}";
            internal string Mix => Sound == null ? "Audio —" :
                $"♫ {Sound.Active}/{Sound.Limit} ↑{Sound.Peak} +{Sound.Merged} -{Sound.Dropped} ↺{Sound.Stolen}";

            internal FleetShow(FleetHullArena a, FleetMedia m)
            {
                arena = a; camera = a.view; data = m; opt = a.options; weapons = a.weaponRun;
                lastTick = Tick;
                var args=Environment.GetCommandLineArgs();
                if (Array.IndexOf(args,"-g56-check")>=0)
                {
                    if (Array.IndexOf(args,"-g56-tiny")>=0) data.limits=new[] { 24,24,24 };
                    if (Array.IndexOf(args,"-g56-low")>=0) { opt.quality=0; m.voices=16; }
                    if (Array.IndexOf(args,"-g56-high")>=0) { opt.quality=2; m.voices=64; }
                }
                camera.farClipPlane = Mathf.Max(camera.farClipPlane,(float)weapons.Flights.ArenaRadius * 2.4f);
                var glow = Resources.Load<Shader>("FleetGlow");
                var steel = Resources.Load<Shader>("FleetMetal");
                if (glow && steel && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                {
                    light = new FleetCanvas(camera,a.transform,glow);
                    metal = new FleetCanvas(camera,a.transform,steel);
                    grid = new ArenaBoundaryView(a.transform,a.material,(float)weapons.Flights.ArenaRadius);
                    Stars();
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
                Sound?.Dispose(); grid?.Dispose(); light?.Dispose(); metal?.Dispose();
            }

            private void Add(Kind kind, Vector3 from, Vector3 to, Color color, float width, int life,
                int calibre, int family = 0, long owner = 0)
            {
                demand++;
                int priority = FleetMedia.Score(calibre,Vector3.Distance(Eye,to),kind == Kind.Wreck && calibre >= 2);
                if (kind == Kind.Beam) priority += 90;
                if (kind == Kind.Flash || kind == Kind.Repair) priority -= 30;
                if (added >= Limit && priority < 300) { rejected++; return; }
                var e = new Fx { kind=kind, from=from, to=to, color=color, width=width, life=life,
                    tick=Tick, priority=priority, family=family, frame=Time.frameCount, owner=owner };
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
                int score = FleetMedia.Score(cal,Vector3.Distance(Eye,p),key == 8);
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
                float width = data.widths[family]*(2+cal*1.6f);
                int tail = data.tails[family];
                if (data.Overrides.TryGetValue(model,out var style))
                {
                    ColorUtility.TryParseHtmlString(style.color,out color);
                    color.a = style.gain; width *= style.width; tail = style.tail;
                }
                var track = spare.Count==0 ? new Trace() : spare.Pop();
                track.latest=track.length=0;
                track.tail=tail; track.family=family; track.width=width; track.tint=color;
                tracks.Add(id,track);
                if (!restored)
                {
                    if ((start-p).sqrMagnitude>1e-8f) track.Append(start);
                    Add(Kind.Flash,start,start,color,width*5,4,cal);
                    Audio(family,start,cal,shot.Source.Value);
                }
                track.Append(p);
            }

            private void Beam(P3BeamEvent b)
            {
                var p = V(b.Start); var q = V(b.End);
                int c = (int)b.Calibre;
                bool sustain = b.Mode == P3FireMode.Continuous;
                var col = data.Tint[4];
                float width = (sustain ? 3+2*c : 6+3*c)*data.widths[4];
                if (!sustain) col=Color.Lerp(col,Color.white,.36f);
                if (data.Overrides.TryGetValue(b.Model.Value,out var style))
                {
                    ColorUtility.TryParseHtmlString(style.color,out col);
                    col.a=style.gain; width*=style.width;
                }
                Add(Kind.Beam,p,q,col,width,sustain ? 1 : 5,c,4,b.Barrel.Value);
                if (!sustain || !beamSound.TryGetValue(b.Barrel.Value,out var last) || Tick-last >= 10)
                {
                    Audio(4,p,c,b.Source.Value);
                    beamSound[b.Barrel.Value]=Tick;
                }
                if (b.HullLostHP > 0 && c >= 2)
                    Add(Kind.Beam,q,q+Vector3.Cross(V(b.Normal),camera.transform.up).normalized*15,Fire,3,14,c);
                Impact(q,b.ShieldLostF,b.HullLostHP,c,4,b.Target.Value);
            }

            private void Hit(P3FlightResult hit)
            {
                var shot = hit.Flight.Shot;
                Retire(shot.Id.Value);
                Impact(V(shot.Position),hit.ShieldLostF,hit.HullLostHP,shot.Ordinary?.Launch.Calibre ?? 0,
                    shot.Style == ProjectileStyle.Laser ? 0 : 1,hit.Flight.Target.Value);
            }

            private void End(FlightEnd end) => Retire(end.Shot.Id.Value);
            private void Explosion(GuidedExplosion e)
            {
                int cal = e.Ordnance.Launch.Calibre;
                var p = V(e.Position);
                Add(Kind.Blast,p,p,Fire,Mathf.Clamp(e.Radius,20,180),16+cal*4,cal);
                Audio(7,p,cal);
            }

            private void Splash(GuidedImpact hit) =>
                Impact(V(hit.ClosestPoint),hit.ShieldLostF,hit.HullLostHP,1,2,hit.Target.Value);

            private void Impact(Vector3 p, float shield, float hull, int cal, int family, long target)
            {
                if (shield > 0)
                {
                    Add(Kind.Shield,p,p,Shield,12+Mathf.Min(80,Mathf.Sqrt(shield)),8,cal,family);
                    Audio(5,p,cal,target);
                }
                if (hull > 0 || family==0 && cal>=2 && shield>0)
                {
                    Add(Kind.Spark,p,p,family==0 ? data.Tint[0] : Fire,
                        10+cal*7+Mathf.Min(65,Mathf.Sqrt(hull)),10,cal,family);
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
                    Add(Kind.Wreck,pose.Position,pose.LinearVelocity,Fire,e.Hull.Flight.Size.magnitude*.55f,15+size*19,size,size);
                    Audio(size >= 2 ? 8 : 7,pose.Position,size);
                    break;
                }
            }
        }
    }
}
