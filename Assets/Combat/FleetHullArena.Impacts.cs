using System.Collections.Generic;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private sealed partial class FleetShow
        {
            private readonly Dictionary<long,Entry> targets=new();
            private readonly Dictionary<long,(float value,bool rising)> charges=new();
            private readonly List<long> stale=new();
            private void SampleShields(bool initial)
            {
                targets.Clear();
                foreach(var e in arena.ships)
                {
                    var s=e.Motor.Snapshot;
                    long id=s.Id.Value;
                    targets[id]=e;
                    if(s.Stats.MaxShield<=0) continue;
                    float value=s.Resources.Shield;
                    bool known=charges.TryGetValue(id,out var before);
                    bool rising=known && value>before.value;
                    if(!initial && known && (value<=0 && before.value>0 || rising && !before.rising))
                    {
                        var p=s.Kinematics.Position;
                        Add(Kind.Field,p,p,Shield,e.Hull.Flight.Size.magnitude,rising?8:18,1,rising?1:0,id);
                        Audio(rising?18:17,p,1,id);
                    }
                    charges[id]=(value,rising);
                }
                if(Tick%50!=0) return;
                stale.Clear();
                foreach(var id in charges.Keys) if(!targets.ContainsKey(id)) stale.Add(id);
                foreach(var id in stale) charges.Remove(id);
                stale.Clear();
                foreach(var pair in recoil) if(Tick-pair.Value>1500) stale.Add(pair.Key);
                foreach(var id in stale) recoil.Remove(id);
            }

            private void Field(Entry entry,float scale,float density)
            {
                var pose=entry.Motor.Snapshot.Kinematics;
                var tint=Shield;
                tint.a=density;
                light.Shell(pose.Position,pose.Orientation,entry.Hull.Flight.Size*(.71f*scale),tint,
                    pressure>0 || opt.quality==0 ? 2 : 1);
            }

            private int Layers(int c) => Mathf.Max(1,data.layers[c] >> (pressure+(opt.quality==0?1:0)));

            private void Contact(Fx e,float t)
            {
                var p=e.to;
                var normal=e.from;
                if(e.local)
                {
                    if(!targets.TryGetValue(e.owner,out var entry)) return;
                    var pose=entry.Motor.Snapshot.Kinematics;
                    p=pose.Position+pose.Orientation*e.to;
                    normal=pose.Orientation*e.from;
                }
                float w=e.width, fade=1-t;
                int c=e.calibre;
                bool shield=e.kind==Kind.Shield;
                bool plasma=e.family==0;
                bool laser=e.family==4;
                Color hot=shield ? Shield : Color.Lerp(Color.white,Fire,t);
                hot.a=fade;
                light.Flare(p,w*(1+t),hot,5);
                if(plasma) light.Flare(p,w*.84f,new Color(.25f,1,.48f,fade),4);
                if(shield && laser || plasma && c==0 || light.Pixel(p)>w*.45f) return;
                var q=Quaternion.LookRotation(normal);
                for(int i=0;i<Layers(c);i++)
                {
                    var v=stars[(e.tick+i*31)%stars.Length];
                    if(Vector3.Dot(v,normal)<0) v=-v;
                    v+=normal*(shield?.86f:.23f);
                    var a=p+v*w*t;
                    var col=plasma && (!shield || i%2==0) ? data.Tint[0] : hot;
                    col.a=fade;
                    if(plasma || shield)
                    {
                        float r=w*(.07f+.07f*Mathf.Abs(v.y))*fade;
                        light.Shell(a,Quaternion.LookRotation(v),new Vector3(r,r,r*(1+3*t)),col,2);
                        if(c>=2 && t>.36f) light.Flare(a+q*Vector3.right*w*(t-.36f),r*1.6f,col);
                    }
                    else light.Line(a,a+v*w*.18f,w*.045f,col,1);
                }
                if(!shield && (plasma || laser) && c>=2)
                {
                    var col=Color.Lerp(plasma?data.Tint[0]:Color.white,Fire,Mathf.Clamp01(t*2));
                    col.a=fade*(c==3?1:.6f);
                    light.Shell(p,q,new Vector3(.65f,.4f,.06f)*w*(.25f+t),col,2);
                }
            }

            private void Muzzle(Fx e,float t)
            {
                var p=e.to;
                float w=e.width,fade=1-t;
                var d=e.from;
                var col=e.family==1 || e.family==2 ? Fire : e.color;
                col.a=fade;
                light.Flare(p,w*fade,Color.white*fade,6);
                light.Line(p,p+d*w*(1+2*t),w*.54f*fade,col,2);
                if(e.family!=1 && e.family!=2) return;
                Illuminate(p,col,w,fade,e.calibre);
                for(int i=0;i<Layers(e.calibre);i++)
                {
                    var axis=e.family==2 ? -d : d;
                    var v=stars[(i*71+e.tick)%stars.Length];
                    var a=p+(axis+v*.78f)*w*t;
                    light.Flare(a,w*(.3f+t),new Color(.82f,.62f,.42f,.34f*fade));
                }
            }

            private void Detonation(Fx e,float t)
            {
                var p=e.to;
                bool anti=e.family==3;
                int c=e.calibre;
                float fade=1-t;
                float r=e.width*(e.family>=2?.46f:1);
                var col=anti ? Shield : Color.Lerp(new Color(1,.76f,.19f),Fire,t*2);
                col.a=fade;
                float flash=Mathf.Clamp01(1-6*t);
                light.Flare(p,r*(.5f+t),col,7);
                light.Flare(p,r*1.4f,Color.white*flash,9);
                Illuminate(p,col,r,fade*fade,c);
                if(e.family>=2)
                {
                    float wave=e.width*Mathf.Min(1,t*1.65f);
                    Ring(p,wave,col);
                    if(anti)
                    {
                        light.Shell(p,Quaternion.identity,Vector3.one*wave,new Color(.05f,.28f,1,.11f*fade),pressure>0?2:1);
                        if(c>=2 && pressure==0)
                            light.Shell(p,Quaternion.identity,Vector3.one*r*(.4f+t),new Color(.44f,.83f,1,.23f*fade));
                    }
                    if(anti && c>=2 && Distort) warp.Flare(p,wave,Color.white*fade);
                }
                if(light.Pixel(p)>r*.3f) return;
                for(int i=0;i<Layers(c);i++)
                {
                    var v=stars[(e.tick+i*79)%stars.Length];
                    var a=p+v*r*t*.78f;
                    float size=r*(.23f+.45f*t+.08f*Mathf.Sin(21*t+i));
                    var haze=col;
                    haze.a*=.24f;
                    light.Shell(a,Quaternion.identity,Vector3.one*size,haze,2);
                    var end=p+v*r*t*1.7f;
                    light.Line(end-v*r*.12f,end,r*.028f,col,1);
                    if(anti && c>0)
                    {
                        var prev=a;
                        for(int j=1;j<=6;j++)
                        {
                            var next=Vector3.Lerp(a,end,j/6f)+stars[(i*43+j+(int)(t*18))%stars.Length]*r*.09f;
                            light.Line(prev,next,r*.014f,col,1);
                            prev=next;
                        }
                    }
                }
            }

            private void Ring(Vector3 p,float radius,Color col)
            {
                var q=camera.transform.rotation;
                var prev=p+q*Vector3.right*radius;
                for(int j=1;j<=32;j++)
                {
                    var next=p+q*Quaternion.AngleAxis(j*11.25f,Vector3.forward)*Vector3.right*radius;
                    light.Line(prev,next,.045f*radius,col,1);
                    prev=next;
                }
            }
        }
    }
}
