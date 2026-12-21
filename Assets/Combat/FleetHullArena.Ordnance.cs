using UnityEngine;
using FleetSurvival.Ballistics;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private sealed partial class FleetShow
        {
            private int visible,behind,outside,markers,expectedMarkers,submitted;
            private void DrawLive()
            {
                var flights=weapons.Flights;
                drawn=visible=behind=outside=markers=expectedMarkers=submitted=0;
                for(int i=0;i<flights.Count;i++)
                {
                    var shot=flights.At(i);
                    var p=V(shot.Position);
                    var screen=camera.WorldToViewportPoint(p);
                    bool inView=screen.z>=camera.nearClipPlane && screen.z<=camera.farClipPlane &&
                        screen.x>=0 && screen.x<=1 && screen.y>=0 && screen.y<=1;
                    if(inView) visible++;
                    else if(screen.z<=0) behind++;
                    else outside++;
                    if(!tracks.TryGetValue(shot.Id.Value,out var path))
                    {
                        missing++;
                        Flight(shot,true);
                        if(!tracks.TryGetValue(shot.Id.Value,out path)) continue;
                    }
                    var axis=V(shot.Velocity).normalized;
                    if(axis.sqrMagnitude<.5f) axis=Vector3.forward;
                    float px=light.Pixel(p);
                    path.detail=FleetMedia.Detail(path.width/px,path.detail,data.lod[0],data.lod[1]);
                    int before=ink.VertexCount+light.VertexCount+metal.VertexCount;
                    if(path.detail==0)
                    {
                        if(inView)
                        {
                            expectedMarkers++;
                            int inkStart=ink.VertexCount;
                            Marker(path,p,axis,px);
                            if(ink.VertexCount>inkStart) markers++;
                        }
                    }
                    else if(inView || path.family>=2)
                    {
                        float age=shot.IsGuided?0:Mathf.Clamp01(1-(float)(shot.Lifetime/shot.Ordinary.Launch.Lifetime));
                        if(path.family==0) Plasma(path,p,axis,age);
                        else Exhaust(path,p,axis,age);
                    }
                    if(inView)
                    {
                        if(ink.VertexCount+light.VertexCount+metal.VertexCount>before) submitted++;
                        else missing++;
                    }
                    drawn++;
                }
                peak=Mathf.Max(peak,drawn);
            }

            private void Marker(Trace path,Vector3 p,Vector3 axis,float px)
            {
                float radius=data.marker[path.calibre]*px;
                var q=camera.transform.rotation;
                var x=q*Vector3.right*radius;
                var y=q*Vector3.up*radius;
                if(path.family==1)
                {
                    ink.Tube(p,p,q,radius*.79f,0,new Color(1,.9f,.04f));
                    return;
                }
                if(path.family==0)
                {
                    var green=new Color(.14f,1,.29f);
                    ink.Line(p-x,p+x,radius*.31f,green);
                    ink.Line(p-y,p+y,radius*.31f,green);
                    return;
                }
                path.heading=FleetMedia.Heading(camera.WorldToScreenPoint(p),camera.WorldToScreenPoint(p+axis*px*4),path.heading);
                var nose=x*path.heading.x+y*path.heading.y;
                var wing=(x*path.heading.y-y*path.heading.x)*.91f;
                var a=p+nose*1.35f;
                var b=p-nose*.8f+wing;
                var c=p-nose*.8f-wing;
                if(path.family==2) ink.Face(a,b,c,new Color(1,.37f,.03f));
                else
                {
                    var blue=new Color(.09f,.48f,1);
                    ink.Line(a,b,.14f*radius,blue,1);
                    ink.Line(b,c,.14f*radius,blue,1);
                    ink.Line(c,a,.14f*radius,blue,1);
                    ink.Tube(p,p,q,radius*.24f,0,blue);
                }
            }

            private void Plasma(Trace path,Vector3 p,Vector3 axis,float age)
            {
                float w=path.width;
                int c=path.calibre;
                var q=Quaternion.LookRotation(axis);
                float phase=Tick*.29f;
                float stretch=1+Mathf.Max(0,1-age*18)+(.04f+c*.095f)*Mathf.Sin(phase);
                float cross=1/Mathf.Sqrt(stretch);
                var tint=path.tint;
                light.Flare(p,w*1.9f,tint,4);
                light.Flare(p,w*.87f,Color.white,2);
                if(path.detail<2) return;
                tint.a*=.38f;
                light.Shell(p,q,new Vector3(cross,cross,stretch)*w,tint);
                if(c>=2)
                    for(int i=0;i<Layers(c);i++)
                    {
                        var v=stars[i*37];
                        var pos=p+v*w*(.51f+.32f*Mathf.Sin(phase+i));
                        light.Shell(pos,q,Vector3.one*w*.38f,tint,2);
                    }
                for(int i=0;i<(c==0?0:c==1?1:Layers(c));i++)
                {
                    float t=(Tick*.036f+i*.373f)%1;
                    if(c==1 && t>.33f) continue;
                    var drop=path.Back(Mathf.Min(path.length-1,(int)(t*4)))+stars[i*29]*w*(1+t);
                    float r=w*.11f*c*(1-t);
                    tint.a=1-t;
                    light.Shell(drop,q,new Vector3(r,r,r*(1+2*t)),tint,2);
                    if(c>=2 && t>.5f) light.Flare(drop+stars[i*11]*w*(t-.5f),r,tint);
                }
            }

            private void Exhaust(Trace path,Vector3 p,Vector3 axis,float age)
            {
                bool he=path.family==1;
                float w=path.width;
                var tint=he?Color.Lerp(new Color(1,1,.57f),new Color(1,.11f,.02f),age):path.tint;
                var q=Quaternion.LookRotation(axis);
                if(path.detail==2) Round(p-axis*w,p+axis*w,q,w*.34f,he?tint:Steel*2);
                light.Flare(p,he?w:w*.7f,tint,3);
                if(!he)
                {
                    var nozzle=p-axis*w;
                    light.Line(nozzle-axis*w*4,nozzle,w*.64f,tint,1,0);
                    light.Line(nozzle-axis*w*2,nozzle,w*.31f,Color.white,1,0);
                }
                else if(path.detail==2 && Tick%4<2)
                    light.Flare(p-axis*w*2+stars[Tick/4%stars.Length]*w,w*.18f,tint);
                int n=path.length-1;
                int segments=Mathf.Min(n,he?2:path.detail==1?4:9);
                Vector3 edge=Vector3.Cross(axis,Eye-p).normalized*w;
                float alpha=he?.17f*(1-age):.78f;
                var next=p;
                for(int j=1;j<=segments;j++)
                {
                    var point=path.Back((n*j+segments-1)/segments);
                    float fade=1-(float)j/segments;
                    var side=Vector3.Cross(next-point,Eye-point).normalized*w*(.18f+.82f*fade);
                    if(Vector3.Dot(edge,side)<0) side=-side;
                    tint.a=alpha;
                    light.Ribbon(point,next,side,edge,tint,fade);
                    if(path.family==2 && pressure==0)
                    {
                        var smoke=new Color(.14f,.13f,.12f,.47f*fade);
                        ink.Ribbon(point,next,side*1.85f,edge*1.85f,smoke,fade);
                    }
                    next=point;
                    edge=side;
                    alpha*=fade;
                }
            }
        }
    }
}
