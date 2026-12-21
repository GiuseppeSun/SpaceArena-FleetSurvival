using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private sealed partial class FleetShow
        {
            private FleetCanvas ink,warp;
            private UniversalAdditionalCameraData pipeline;
            private CameraOverrideOption oldTexture;
            private bool oldPost,oldHdr;
            private Volume volume;
            private Bloom bloom;
            private readonly Light[] lamps=new Light[6];
            private readonly int[] scores=new int[6];
            private int lampBudget,activeLamps,vertexCount;
            private bool Distort => warp!=null && opt.quality==2 && pressure==0;

            private void SetupOptics()
            {
                ink=new FleetCanvas(camera,arena.transform,Resources.Load<Shader>("FleetInk"));
                var shader=Resources.Load<Shader>("FleetWarp");
                if(shader && shader.isSupported) warp=new FleetCanvas(camera,arena.transform,shader);
                pipeline=camera.GetUniversalAdditionalCameraData();
                oldTexture=pipeline.requiresColorOption;
                oldPost=pipeline.renderPostProcessing;
                oldHdr=camera.allowHDR;
                camera.allowHDR=true;
                pipeline.renderPostProcessing=true;
                volume=new GameObject("Fleet bloom").AddComponent<Volume>();
                volume.transform.SetParent(arena.transform,false);
                volume.isGlobal=true;
                volume.priority=12;
                volume.sharedProfile=ScriptableObject.CreateInstance<VolumeProfile>();
                bloom=volume.sharedProfile.Add<Bloom>();
                bloom.threshold.Override(1.15f);
                bloom.scatter.Override(.46f);
                for(int i=0;i<lamps.Length;i++)
                {
                    var l=lamps[i]=new GameObject("Fleet flash").AddComponent<Light>();
                    l.transform.SetParent(volume.transform,false);
                    l.type=LightType.Point;
                    l.shadows=LightShadows.None;
                    l.enabled=false;
                }
            }

            private void BeginOptics()
            {
                ink.Begin();
                warp?.Begin();
                pipeline.requiresColorTexture=Distort;
                bloom.intensity.Override(.11f+.075f*opt.quality);
                activeLamps=0;
                lampBudget=Mathf.Max(0,opt.quality*3-pressure*2);
                for(int i=0;i<lamps.Length;i++)
                {
                    scores[i]=0;
                    lamps[i].enabled=false;
                }
            }

            private void Illuminate(Vector3 p,Color color,float radius,float strength,int c)
            {
                if(c==0 || lampBudget==0 || strength<.03f) return;
                float distance=Vector3.Distance(Eye,p);
                if(distance>radius*60) return;
                int score=FleetMedia.Score(c,distance)+(int)(strength*100);
                int slot=0;
                for(int i=1;i<lampBudget;i++) if(scores[i]<scores[slot]) slot=i;
                if(scores[slot]>=score) return;
                if(scores[slot]==0) activeLamps++;
                scores[slot]=score;
                var lamp=lamps[slot];
                lamp.transform.position=p;
                lamp.range=radius*3;
                lamp.color=color;
                lamp.intensity=Mathf.Min(9000,radius*radius*.55f*strength);
                lamp.enabled=true;
            }

            private void ReleaseOptics()
            {
                warp?.Dispose();
                ink?.Dispose();
                if(pipeline)
                {
                    pipeline.requiresColorOption=oldTexture;
                    pipeline.renderPostProcessing=oldPost;
                    camera.allowHDR=oldHdr;
                }
                if(!volume) return;
                volume.gameObject.SetActive(false);
                Object.Destroy(bloom);
                Object.Destroy(volume.sharedProfile);
                Object.Destroy(volume.gameObject);
            }
        }
    }
}
