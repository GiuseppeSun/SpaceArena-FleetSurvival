using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private sealed partial class FleetShow
        {
            private static readonly Vector2[][] Outlines=System.Array.ConvertAll(
                (FleetHullClass[])System.Enum.GetValues(typeof(FleetHullClass)),HullOutline);
            private static readonly Vector3[][] Debris={Cells(1),Cells(2),Cells(3),Cells(4)};
            private static Vector3[] Cells(int n)
            {
                var cells=new Vector3[2*n*n*n];
                int index=0;
                for(int x=0;x<n;x++)
                for(int y=0;y<n;y++)
                for(int z=0;z<n*2;z++)
                    cells[index++]=new Vector3((x+.5f)/n-.5f,(y+.5f)/n-.5f,(z+.5f)/(2*n)-.5f);
                return cells;
            }

            private void Wreck(Fx e,float t)
            {
                var p=e.from+e.to*(e.life*t*.02f);
                var q=e.orientation;
                float r=e.width;
                int cls=e.family;
                float heat=Mathf.Min(1,t*2);
                var white=new Color(3,2.85f,2.6f);
                var outline=Outlines[cls];
                float HalfWidth(float z)
                {
                    if(z<outline[1].y) return Mathf.Lerp(.4f,.5f,Mathf.InverseLerp(-.5f,outline[1].y,z));
                    return Mathf.Lerp(.5f,-outline[3].x,Mathf.InverseLerp(outline[2].y,.5f,z));
                }
                if(t<.5f)
                {
                    metal.Hull(p,q,e.size,outline,Color.Lerp(Steel,white,heat*heat));
                    light.Flare(p,r*1.25f,new Color(1,.83f,.62f,.72f*heat));
                    for(int i=0;i<2+cls*3;i++)
                    {
                        var v=stars[(e.tick+i*113)%stars.Length];
                        v/=2*Mathf.Max(Mathf.Abs(v.x),Mathf.Max(Mathf.Abs(v.y),Mathf.Abs(v.z)));
                        v.x*=2*HalfWidth(v.z);
                        var spot=p+q*Vector3.Scale(e.size,v);
                        float f=(heat*3+i*.37f)%1;
                        light.Flare(spot,r*(.06f+.32f*f),new Color(1,.46f,.1f,1-f),5);
                        light.Line(spot,spot+q*v*r*f*.52f,r*.022f,Color.white*(1-f));
                    }
                    return;
                }
                float u=t*2-1;
                float fade=1-u;
                var col=Color.Lerp(white,Fire,Mathf.Min(1,u*2));
                col.a=fade;
                light.Flare(p,r*(1+u),Color.white*Mathf.Max(0,1-4*u),12);
                Illuminate(p,col,r,fade*fade,e.calibre);
                if(cls>=2)
                {
                    Ring(p,r*(.25f+u*2),col);
                    light.Shell(p,q,Vector3.one*r*(.5f+u),new Color(1,.64f,.35f,.13f*fade),2);
                    if(cls==6 && Distort) warp.Flare(p,r*2*u,col);
                }
                int level=Mathf.Clamp(e.calibre-pressure-(opt.quality==0?1:0),0,3);
                if(light.Pixel(p)>r*.08f) level=0;
                var cells=Debris[level];
                var dimensions=Vector3.Scale(e.size,new Vector3(1,1,.5f))/(level+1);
                for(int i=0;i<cells.Length;i++)
                {
                    var v=cells[i];
                    float taper=2*HalfWidth(v.z);
                    v.x*=taper;
                    var jitter=stars[(i*11+e.tick)%stars.Length];
                    var offset=Vector3.Scale(v,e.size);
                    var dir=offset.normalized+jitter*.33f;
                    var point=p+q*(offset+dir*r*u*1.9f);
                    float k=.87f+.13f*jitter.x;
                    metal.Box(point,q*Quaternion.AngleAxis(340*u*k,jitter),Vector3.Scale(dimensions,new Vector3(taper,1,1))*(k*Mathf.Sqrt(fade)),col*(k*fade));
                }
            }

            private void Jet(Vector3 nozzle,Vector3 dir,float unit,float power,int cls,int tick)
            {
                if(power<.002f) return;
                float w=unit*.158f*Mathf.Sqrt(power);
                float length=unit*power*(1.15f+.09f*cls)*(1+.045f*Mathf.Sin(tick*2.35f));
                var end=nozzle+dir*length;
                var blue=new Color(.07f,.32f,1,power);
                light.Line(end,nozzle,w*1.54f,blue,0,0);
                light.Flare(nozzle,w*1.8f,blue);
                if(cls<2) return;
                light.Line(Vector3.Lerp(nozzle,end,.77f),nozzle,w*.65f,new Color(.72f,.91f,1,power),0,0);
                if(cls<4 || pressure>0 || light.Pixel(nozzle)>w) return;
                var q=Quaternion.LookRotation(dir);
                light.Shell(Vector3.Lerp(nozzle,end,.31f),q,new Vector3(w,w,length*.35f),new Color(.14f,.5f,1,.21f*power),2);
                if(cls<6) return;
                for(int i=0;i<3;i++)
                {
                    var offset=q*Quaternion.AngleAxis(120*i,Vector3.forward)*Vector3.right*w*.61f;
                    light.Line(end,nozzle+offset,w*.25f,blue,0,0);
                }
                Illuminate(nozzle,blue,unit*.62f,power,2);
                if(Distort) warp.Line(end,nozzle,w*2,blue);
            }
        }
    }
}
