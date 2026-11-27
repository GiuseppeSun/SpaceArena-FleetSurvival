using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using FleetSurvival.Presentation;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace FleetSurvival.Ballistics
{
    public sealed class ProjectileStressArena : MonoBehaviour
    {
        [SerializeField] Material unlitMaterial;
        readonly int[] shipCounts={10,100,300}, shotCounts={100,1000,5000,10000};
        int shipSelection=1,shotSelection=1,seed=41,cell=64;
        bool dense=true,visual=true,panel=true,paused,benchmark;
        Algorithm algorithm=Algorithm.Grid;
        StressScenario scenario;
        GameObject visuals;
        Transform[] targets;
        Mesh traces;
        MeshRenderer traceRenderer;
        bool tracerEnabled=true;
        Material blue,amber,line;
        Vector3[] vertices;
        int[] indices;
        double accumulator,elapsed,sum;
        string measurementStatus;
        long hits,ttl,blocked,outside;
        public StressScenario Scenario=>scenario;
        public bool Paused=>paused;
        public bool Tracers=>visual && tracerEnabled;

        public void ToggleTracers()
        {
            tracerEnabled=!tracerEnabled;
            if(traceRenderer) traceRenderer.enabled=tracerEnabled;
        }

        void Awake()
        {
            Culture();
            var cameraObject=new GameObject("Observer");
            cameraObject.transform.SetParent(transform,false);
            cameraObject.transform.position=new Vector3(-80,100,-360);
            cameraObject.transform.LookAt(Vector3.zero);
            var camera=cameraObject.AddComponent<Camera>();
            camera.farClipPlane=75000;
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=new Color(.018f,.026f,.047f);
            cameraObject.AddComponent<ObserverCamera>();
            blue=Tint(new Color(.19f,.72f,1));amber=Tint(new Color(1,.51f,.18f));line=Tint(new Color(.55f,1,.78f));
            string stage=PlayerBenchmark.Arg("-fs-stage");
            cell=int.Parse(PlayerBenchmark.Arg("-fs-cell","64"));
            benchmark=stage!=null;
            if(benchmark)
            {
                panel=false;
                string dir=PlayerBenchmark.Arg("-fs-out",Path.GetFullPath("TestResults/FS-P0-04"));
                StartCoroutine(RunSuite(stage,dir));
            }
            else Restart();
        }
        static void Culture()=>System.Threading.Thread.CurrentThread.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
        Material Tint(Color color)
        {
            var material=new Material(unlitMaterial);
            material.SetColor("_BaseColor",color);
            return material;
        }

        IEnumerator RunSuite(string stage,string dir)
        {
            yield return null;
            var stack=new Stack<IEnumerator>();
            stack.Push(new PlayerBenchmark(this,dir,cell).Execute(stage));
            while(stack.Count>0)
            {
                object yielded=null;
                try
                {
                    var top=stack.Peek();
                    if(!top.MoveNext()) { (top as IDisposable)?.Dispose(); stack.Pop();continue; }
                    yielded=top.Current;
                    if(yielded is IEnumerator nested) {stack.Push(nested);continue;}
                }
                catch(Exception e)
                {
                    Debug.LogException(e);
                    while(stack.Count>0) (stack.Pop() as IDisposable)?.Dispose();
                    File.WriteAllText(Path.Combine(dir,stage+"-error.txt"),e.ToString());
                    Application.Quit(2);
                    yield break;
                }
                yield return yielded;
            }
            Debug.Log("FS-P0-04 completed "+stage);
            Application.Quit(0);
        }

        public void Restart()
        {
            Attach(new StressScenario(shipCounts[shipSelection],shotCounts[shotSelection],dense,seed,algorithm,cell),visual);
            accumulator=elapsed=sum=0;
            measurementStatus=null;
            hits=ttl=blocked=outside=0;
            paused=false;
        }
        public void Attach(StressScenario model,bool visible)
        {
            if(visuals) {visuals.name="Retired presentation";visuals.SetActive(false);Destroy(visuals);}
            if(traces) Destroy(traces);
            scenario=model;
            visual=visible;
            visuals=null;
            if(!visible) return;
            visuals=new GameObject("Presentation");
            visuals.transform.SetParent(transform,false);
            targets=new Transform[model.Ships];
            for(int i=0;i<targets.Length;i++)
            {
                var root=new GameObject("Ship "+model.Bodies[i].Id.Value);
                root.transform.SetParent(visuals.transform,false);
                root.transform.localScale=new Vector3(5,5,15);
                root.AddComponent<CameraTarget>();
                targets[i]=root.transform;
                var shell=GameObject.CreatePrimitive(PrimitiveType.Capsule);
                Destroy(shell.GetComponent<Collider>());
                shell.transform.SetParent(root.transform,false);
                shell.transform.localRotation=Quaternion.Euler(90,0,0);
                shell.transform.localScale=new Vector3(1,.5f,1);
                shell.GetComponent<Renderer>().sharedMaterial=i%2==0?amber:blue;
            }
            var obstacle=GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(obstacle.GetComponent<Collider>());
            obstacle.transform.SetParent(visuals.transform,false);
            ref var box=ref model.Bodies[model.Ships];
            obstacle.transform.position=(float3)box.Start;
            obstacle.transform.localScale=(float3)(box.Max-box.Min);
            obstacle.GetComponent<Renderer>().sharedMaterial=amber;
            var go=new GameObject("Flight segments");
            go.transform.SetParent(visuals.transform,false);
            traces=new Mesh {name="Actual flight segments",indexFormat=IndexFormat.UInt32};
            traces.MarkDynamic();
            go.AddComponent<MeshFilter>().sharedMesh=traces;
            traceRenderer=go.AddComponent<MeshRenderer>();
            traceRenderer.sharedMaterial=line;
            traceRenderer.enabled=tracerEnabled;
            vertices=new Vector3[2*(model.Run.Count+model.Run.EventCount)];
            indices=new int[vertices.Length];
            for(int i=0;i<indices.Length;i++) indices[i]=i;
            Draw();
        }

        public void Draw()
        {
            if(!visual || scenario==null) return;
            for(int i=0;i<scenario.Ships;i++)
                targets[i].SetPositionAndRotation((float3)scenario.Bodies[i].End,scenario.Rotations[i]);
            for(int i=scenario.Ships;i<targets.Length;i++)
                if(targets[i].gameObject.activeSelf) targets[i].gameObject.SetActive(false);
            if(!tracerEnabled) return;
            var run=scenario.Run;
            int count=0;
            if(run.Tick>0)
            {
                for(int i=0;i<run.Count;i++)
                {
                    ref readonly var shot=ref run.At(i);
                    vertices[count++]=(float3)(shot.Position-shot.Velocity*ContinuousContact.Step);
                    vertices[count++]=(float3)shot.Position;
                }
                for(int i=0;i<run.EventCount;i++)
                {
                    ref var e=ref run.Events[i];
                    vertices[count++]=(float3)(e.Shot.Position-e.Shot.Velocity*e.Time);
                    vertices[count++]=(float3)e.Shot.Position;
                }
            }
            traces.SetVertices(vertices);
            traces.SetIndices(indices,0,count,MeshTopology.Lines,0,false);
            traces.bounds=new Bounds(Vector3.zero,Vector3.one*50001);
        }

        void Update()
        {
            if(benchmark) return;
            var keys=Keyboard.current;
            if(keys!=null)
            {
                if(keys.f3Key.wasPressedThisFrame) panel=!panel;
                if(keys.rKey.wasPressedThisFrame) { Restart(); return; }
                if(keys.spaceKey.wasPressedThisFrame) paused=!paused;
            }
            if(paused) return;
            elapsed+=Time.unscaledDeltaTime;
            accumulator+=Time.unscaledDeltaTime;
            while(accumulator>=ContinuousContact.Step)
            {
                scenario.Prepare();scenario.Fill();
                scenario.Run.Advance(scenario.Bodies,scenario.Ships+1);
                var m=scenario.Metrics;
                sum+=m.Milliseconds;hits+=m.Hits;ttl+=m.Expired;blocked+=m.Blocked;outside+=m.Outside;
                accumulator-=ContinuousContact.Step;
            }
            Draw();
        }

        void OnGUI()
        {
            if(!panel || scenario==null) return;
            GUILayout.BeginArea(new Rect(12,12,355,335),GUI.skin.box);
            GUILayout.Label($"ProjectileStressTestArena   |   {algorithm}   |   {cell} m");
            GUILayout.Label($"Step {scenario.Run.Tick}   |   {scenario.Ships} ships   |   {scenario.Run.Count} in flight");
            GUILayout.Label($"Created {scenario.Run.Created}   |   ended {scenario.Run.Finished}   |   hits {hits}");
            GUILayout.Label($"Obstacle {blocked}   |   TTL {ttl}   |   boundary {outside}");
            GUILayout.Label($"Tick {scenario.Metrics.Milliseconds:F2} ms   |   mean {sum/Math.Max(1,scenario.Run.Tick):F2} ms");
            GUILayout.Label($"Frame {Time.unscaledDeltaTime*1000:F1} ms   |   simulation {scenario.Run.Tick*.02/Math.Max(.001,elapsed):F2}×");
            bool controlsEnabled=GUI.enabled;
            GUI.enabled=controlsEnabled && !benchmark;
            GUILayout.BeginHorizontal();
            if(GUILayout.Button(algorithm.ToString())) {algorithm=algorithm==Algorithm.Grid?Algorithm.Exhaustive:Algorithm.Grid;Restart();}
            if(GUILayout.Button(dense?"Dense":"Sparse")) {dense=!dense;Restart();}
            if(GUILayout.Button("Seed "+seed)) {seed=41+(seed-40)%3;Restart();}
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if(GUILayout.Button(shipCounts[shipSelection]+" ships")) {shipSelection=(shipSelection+1)%3;Restart();}
            if(GUILayout.Button(shotCounts[shotSelection]+" shots")) {shotSelection=(shotSelection+1)%4;Restart();}
            if(GUILayout.Button(Tracers?"Tracers on":"Tracers off")) ToggleTracers();
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if(GUILayout.Button(paused?"Resume":"Pause")) paused=!paused;
            if(GUILayout.Button("Restart")) Restart();
            if(GUILayout.Button("Measure 1000 ticks") && !benchmark)
            {
                benchmark=true;StartCoroutine(InteractiveMeasure());
            }
            GUILayout.EndHorizontal();
            GUI.enabled=controlsEnabled;
            if(measurementStatus!=null) GUILayout.Label(measurementStatus);
            GUILayout.Label("Space pause   ·   R restart   ·   F3 panel");
            GUILayout.EndArea();
        }
        IEnumerator InteractiveMeasure()
        {
            var model=new StressScenario(shipCounts[shipSelection],shotCounts[shotSelection],dense,seed,algorithm,cell);
            measurementStatus="Measuring 200 warm-up + 1000 recorded ticks";
            var samples=new double[1000];
            for(int i=0;i<1200;i++)
            {
                model.Prepare();model.Fill();model.Run.Advance(model.Bodies,model.Ships+1);
                if(i>=200) samples[i-200]=model.Metrics.Milliseconds;
                if(i%16==0) yield return null;
            }
            Array.Sort(samples);
            measurementStatus=$"p50 {samples[499]:F2}   p95 {samples[949]:F2}   p99 {samples[989]:F2} ms";
            Debug.Log($"Interactive measurement: {algorithm}, {measurementStatus}");
            benchmark=false;
        }
        void OnDestroy()
        {
            if(traces) Destroy(traces);
            if(blue) Destroy(blue);
            if(amber) Destroy(amber);
            if(line) Destroy(line);
        }
    }
}
