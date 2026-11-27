using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.Profiling;
using Clock=System.Diagnostics.Stopwatch;

namespace FleetSurvival.Ballistics
{
    internal sealed class PlayerBenchmark
    {
        struct Sample
        {
            public TickMetrics M;
            public long Alloc, Managed, Reserved, Generator, Hashing, Used;
            public int GC, Active, After, Tick;
            public long Created, Finished, Refills;
            public ulong Hash;
        }

        readonly ProjectileStressArena arena;
        readonly string dir;
        readonly int selected;
        readonly Dictionary<string,ulong[]> reference=new();
        readonly Dictionary<string,double[]> calibration=new();
        public PlayerBenchmark(ProjectileStressArena arena,string directory,int cell)
        {
            this.arena=arena;
            dir=directory;
            selected=cell;
        }

        public static string Arg(string name,string fallback=null)
        {
            string[] args=Environment.GetCommandLineArgs();
            int i=Array.IndexOf(args,name);
            return i>=0 && i+1<args.Length?args[i+1]:fallback;
        }
        static string N(double x)=>x.ToString("R",CultureInfo.InvariantCulture);
        static double Q(double[] sorted,double fraction)=>sorted[Math.Max(0,(int)Math.Ceiling(sorted.Length*fraction)-1)];
        string FileAt(string file)=>Path.Combine(dir,file);
        const string RawHeader="scenario,tick,activeBefore,activeAfter,created,finished,refills,hits,blocked,ttl,boundary,rawCandidates,candidates,exact,totalMs,indexMs,broadMs,traversalMs,narrowMs,updateMs,generatorMs,hashMs,allocBytes,collections,managedBytes,unityUsed,unityReserved,eventHash";
        const string SummaryHeader="scenario,algorithm,cell,ships,shots,dense,seed,tracers,warmup,measured,p50,p95,p99,max,mean,indexMs,broadMs,narrowMs,updateMs,candidates,exact,hits,allocBytes,collections,indexArrayBytes,wallSeconds,cpuSeconds,endHash";

        public IEnumerator Execute(string stage)
        {
            Directory.CreateDirectory(dir);
            QualitySettings.vSyncCount=0;
            Application.targetFrameRate=-1;
            Application.runInBackground=true;
            long minimum=long.MaxValue,totalProbe=0;
            for(int i=0;i<100000;i++)
            {
                long begin=Clock.GetTimestamp();
                long cost=Clock.GetTimestamp()-begin;
                minimum=Math.Min(minimum,cost);
                totalProbe+=cost;
            }
            File.WriteAllText(FileAt("PlayerEnvironment-"+stage+".csv"),
                "unity,width,height,fullscreen,graphics,renderPipeline,vSync,fpsLimit,clockHz,minTimestampNs,meanTimestampNs\n"+
                string.Join(",",Application.unityVersion,Screen.width,Screen.height,Screen.fullScreen,
                    SystemInfo.graphicsDeviceType,UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline.name,
                    QualitySettings.vSyncCount,Application.targetFrameRate,Clock.Frequency,
                    N(minimum*1e9/Clock.Frequency),N(totalProbe*1e4/Clock.Frequency))+"\n");
            if(stage=="confirm")
            {
                yield return Confirm();
                yield break;
            }
            bool cal=stage=="calibrate", longRun=stage=="long";
            if(!cal && !longRun && stage!="matrix") throw new ArgumentException("Invalid benchmark stage");
            string prefix=cal?"B02-GridCalibration":longRun?"B03-LongRun":"B02-Benchmark";
            using var summary=new StreamWriter(FileAt(prefix+"Summary.csv"));
            using var raw=new StreamWriter(FileAt(cal?"B02-CalibrationTicks.csv":longRun?"B03-LongRun.csv":"B02-RawTicks.csv"));
            using var checks=new StreamWriter(FileAt(prefix+"CorrectnessComparison.csv"));
            summary.WriteLine(SummaryHeader);
            raw.WriteLine(RawHeader);
            checks.WriteLine("scenario,reference,ticks,differences");
            foreach(int ships in longRun?new[]{300}:cal?new[]{100,300}:new[]{10,100,300})
            foreach(int shots in longRun?new[]{10000}:cal?new[]{ships==100?5000:10000}:new[]{100,1000,5000,10000})
            foreach(bool dense in longRun?new[]{true}:new[]{false,true})
            foreach(int seed in cal||longRun?new[]{41}:new[]{41,42,43})
            {
                string key=$"{ships}-{shots}-{(dense?"dense":"sparse")}-{seed}";
                foreach(int cell in longRun?new[]{selected}:cal?new[]{0,32,64,128,256}:new[]{0,selected})
                {
                    var algorithm=cell==0?Algorithm.Exhaustive:Algorithm.Grid;
                    int warm=200, count=longRun?15000:1000;
                    string id=$"{stage}-{key}-{algorithm}-{cell}-off";
                    var scenario=new StressScenario(ships,shots,dense,seed,algorithm,Math.Max(1,cell));
                    var samples=new Sample[count];
                    var hashes=new ulong[warm+count];
                    var watch=Clock.StartNew();
                    using var process=Process.GetCurrentProcess();
                    double cpuStart=process.TotalProcessorTime.TotalSeconds;
                    for(int i=0;i<warm+count;i++)
                    {
                        var s=Measure(scenario);
                        hashes[i]=s.Hash;
                        if(i>=warm) samples[i-warm]=s;
                        if((i&127)==127) yield return null;
                    }
                    double cpu=process.TotalProcessorTime.TotalSeconds-cpuStart;
                    double wall=watch.Elapsed.TotalSeconds;
                    int differences=0;
                    if(cell==0) reference[key]=hashes;
                    else if(!longRun)
                    {
                        var basis=reference[key];
                        for(int i=0;i<hashes.Length;i++)
                            if(basis[i]!=hashes[i])
                            {
                                differences++;
                                if(differences==1)
                                    SaveReplayInputs(id,ships,shots,dense,seed,cell,i+1);
                                File.AppendAllText(FileAt("Discrepancies.csv"),$"{id},{i+1},{basis[i]:X16},{hashes[i]:X16}\n");
                            }
                    }
                    if(!longRun) checks.WriteLine($"{id},{stage}-{key}-Exhaustive-0-off,{hashes.Length},{differences}");
                    var times=new double[count];
                    double index=0,broad=0,narrow=0,update=0,mean=0;
                    long allocations=0, gc=0,exact=0,candidates=0,hits=0;
                    for(int i=0;i<count;i++)
                    {
                        WriteSample(raw,id,samples[i]);
                        var s=samples[i];var m=s.M;
                        times[i]=m.Milliseconds;
                        mean+=times[i];index+=TickMetrics.Millis(m.Index);broad+=TickMetrics.Millis(m.Broad);
                        narrow+=TickMetrics.Millis(m.Narrow);update+=TickMetrics.Millis(m.Update);
                        allocations+=s.Alloc;gc+=s.GC;exact+=m.Exact;candidates+=m.Candidates;hits+=m.Hits;
                    }
                    Array.Sort(times);
                    double p95=Q(times,.95),p99=Q(times,.99);
                    summary.WriteLine(string.Join(",",id,algorithm,cell,ships,shots,dense,seed,"off",warm,count,
                        N(Q(times,.5)),N(p95),N(p99),N(times[count-1]),N(mean/count),N(index/count),N(broad/count),
                        N(narrow/count),N(update/count),candidates,exact,hits,allocations,gc,scenario.Run.IndexBufferBytes,
                        N(wall),N(cpu),hashes[hashes.Length-1].ToString("X16")));
                    raw.Flush();checks.Flush();summary.Flush();
                    UnityEngine.Debug.Log($"Completed {id}, p95={p95:F3} ms, differences={differences}");
                    if(differences!=0) throw new ArithmeticException($"Different outcomes: {id}. Replay with the same seed through the first recorded tick.");
                    if(cal && cell>0) calibration[key+"-"+cell]=new[]{p95,p99,(double)scenario.Run.IndexBufferBytes};
                    yield return null;
                }
                reference.Remove(key);
            }
            if(cal) ChooseCell();
        }

        // Only called after the timed sequence, on the first mismatching tick.
        // Persist both input populations in case previous divergence changed refills.
        void SaveReplayInputs(string id,int ships,int shots,bool dense,int seed,int cell,int tick)
        {
            foreach(Algorithm algorithm in Enum.GetValues(typeof(Algorithm)))
            {
                var replay=new StressScenario(ships,shots,dense,seed,algorithm,Math.Max(1,cell));
                while(replay.Run.Tick<tick-1)
                {
                    replay.Prepare();
                    replay.Fill();
                    replay.Run.Advance(replay.Bodies,replay.Ships+1);
                }
                replay.Prepare();
                replay.Fill();
                string prefix=$"Mismatch-{id}-tick{tick}-{algorithm}";
                using var shotsFile=new StreamWriter(FileAt(prefix+"-Shots.csv"));
                shotsFile.WriteLine("id,source,side,origin,position,velocity,remainingTTL,shield,hull");
                for(int j=0;j<replay.Run.Count;j++)
                {
                    ref readonly var shot=ref replay.Run.At(j);
                    shotsFile.WriteLine(string.Join(",",shot.Id.Value,shot.Source.Value,shot.Side,shot.Origin,
                        Vector(shot.Position),Vector(shot.Velocity),N(shot.Lifetime),shot.Shield,shot.Hull));
                }
                using var bodiesFile=new StreamWriter(FileAt(prefix+"-Bodies.csv"));
                bodiesFile.WriteLine("id,side,box,min,max,center0,center1,axis0,spin,angle,halfSegment,radius");
                for(int j=0;j<=replay.Ships;j++)
                {
                    ref var b=ref replay.Bodies[j];
                    bodiesFile.WriteLine(string.Join(",",b.Id.Value,b.Side,b.IsBox,Vector(b.Min),Vector(b.Max),
                        Vector(b.Start),Vector(b.End),Vector(b.Axis),Vector(b.Spin),N(b.Angle),N(b.HalfSegment),N(b.Radius)));
                }
            }
        }
        static string Vector(Unity.Mathematics.double3 v)=>N(v.x)+" "+N(v.y)+" "+N(v.z);

        void ChooseCell()
        {
            int[] cells={32,64,128,256};
            var score=new double[4];var dense99=new double[4];var memory=new double[4];
            foreach(int ships in new[]{100,300})
            foreach(string density in new[]{"dense","sparse"})
            {
                string key=$"{ships}-{(ships==100?5000:10000)}-{density}-41-";
                double best=double.PositiveInfinity;
                foreach(int cell in cells) best=Math.Min(best,calibration[key+cell][0]);
                for(int i=0;i<4;i++)
                {
                    var stats=calibration[key+cells[i]];
                    score[i]=Math.Max(score[i],stats[0]/best);
                    if(density=="dense") dense99[i]=Math.Max(dense99[i],stats[1]);
                    memory[i]=Math.Max(memory[i],stats[2]);
                }
            }
            double threshold=Math.Min(Math.Min(score[0],score[1]),Math.Min(score[2],score[3]))*1.05;
            int chosen=-1;
            for(int i=0;i<4;i++)
                if(score[i]<=threshold && (chosen<0 || dense99[i]<dense99[chosen] ||
                   (dense99[i]==dense99[chosen] && memory[i]<memory[chosen]))) chosen=i;
            File.WriteAllText(FileAt("SelectedCell.txt"),cells[chosen].ToString());
        }

        static Sample Measure(StressScenario scenario)
        {
            var run=scenario.Run;
            long gen=Clock.GetTimestamp();
            scenario.Prepare();
            scenario.Fill();
            var s=new Sample { Active=run.Count,Generator=Clock.GetTimestamp()-gen };
            int gc=GC.CollectionCount(0);
            long before=GC.GetAllocatedBytesForCurrentThread();
            run.Advance(scenario.Bodies,scenario.Ships+1);
            s.Alloc=GC.GetAllocatedBytesForCurrentThread()-before;
            s.GC=GC.CollectionCount(0)-gc;
            long hashing=Clock.GetTimestamp();
            s.Hash=scenario.EventHash(14695981039346656037UL);
            s.Hashing=Clock.GetTimestamp()-hashing;
            s.M=run.Metrics;s.Tick=run.Tick;s.After=run.Count;s.Created=run.Created;s.Finished=run.Finished;s.Refills=scenario.Refills;
            s.Managed=GC.GetTotalMemory(false);
            s.Used=Profiler.GetTotalAllocatedMemoryLong();
            s.Reserved=Profiler.GetTotalReservedMemoryLong();
            return s;
        }

        static void WriteSample(StreamWriter w,string id,Sample s)
        {
            var m=s.M;
            w.WriteLine(string.Join(",",id,s.Tick,s.Active,s.After,s.Created,s.Finished,s.Refills,m.Hits,m.Blocked,
                m.Expired,m.Outside,m.Raw,m.Candidates,m.Exact,N(m.Milliseconds),N(TickMetrics.Millis(m.Index)),
                N(TickMetrics.Millis(m.Broad)),N(TickMetrics.Millis(m.Traversal)),N(TickMetrics.Millis(m.Narrow)),N(TickMetrics.Millis(m.Update)),
                N(TickMetrics.Millis(s.Generator)),N(TickMetrics.Millis(s.Hashing)),s.Alloc,s.GC,s.Managed,s.Used,
                s.Reserved,s.Hash.ToString("X16")));
        }

        IEnumerator Confirm()
        {
            using var w=new StreamWriter(FileAt("B03-PresentationComparison.csv"));
            using var frames=new StreamWriter(FileAt("B03-Frames.csv"));
            w.WriteLine("scenario,ships,shots,dense,seed,visible,frames,wallSeconds,steps,simRate,fps,p95FrameMs,p99FrameMs,tickP95,allocBytes,collections,wholeWindowAlloc,wholeWindowCollections,commonTicks,differences");
            using var windowTicks=new StreamWriter(FileAt("B03-WindowTicks.csv"));
            windowTicks.WriteLine("scenario,tick,totalMs,eventHash");
            frames.WriteLine("scenario,frame,frameMs,steps");
            foreach(int ships in new[]{100,300})
            foreach(bool dense in new[]{false,true})
            foreach(int seed in new[]{41,42,43})
            {
                int shots=ships==100?5000:10000;
                ulong[] basis=null;
                foreach(bool visible in new[]{false,true})
                {
                    string id=$"confirm-{ships}-{shots}-{dense}-{seed}-Grid-{selected}-{visible}";
                    var scenario=new StressScenario(ships,shots,dense,seed,Algorithm.Grid,selected);
                    arena.Attach(scenario,visible);
                    var durations=new List<double>(100000);
                    var steps=new List<int>(100000);
                    var tickTimes=new List<double>(3500);
                    var hashes=new List<ulong>(4000);
                    var clock=Clock.StartNew();
                    double last=0, measuredStart=0;
                    int startTick=0, collections=0;long allocated=0;
                    long frameAlloc=0; int frameGC=0;
                    while(true)
                    {
                        yield return null;
                        double now=clock.Elapsed.TotalSeconds;
                        if(measuredStart==0 && last>=10)
                        {
                            measuredStart=last;startTick=scenario.Run.Tick;
                            frameAlloc=GC.GetAllocatedBytesForCurrentThread();frameGC=GC.CollectionCount(0);
                        }
                        bool measure=measuredStart!=0;
                        int due=(int)Math.Floor(now/ContinuousContact.Step);
                        while(scenario.Run.Tick<due)
                        {
                            var sample=Measure(scenario);
                            hashes.Add(sample.Hash);
                            if(measure) {tickTimes.Add(sample.M.Milliseconds);allocated+=sample.Alloc;collections+=sample.GC;}
                        }
                        if(visible) arena.Draw();
                        if(measure){durations.Add(1000*(now-last));steps.Add(scenario.Run.Tick);}
                        last=now;
                        if(measure && now-measuredStart>=60) break;
                    }
                    frameAlloc=GC.GetAllocatedBytesForCurrentThread()-frameAlloc;
                    frameGC=GC.CollectionCount(0)-frameGC;
                    int common=0,differences=0;
                    if(basis==null) basis=hashes.ToArray();
                    else
                    {
                        common=Math.Min(basis.Length,hashes.Count);
                        for(int i=0;i<common;i++) if(basis[i]!=hashes[i]) differences++;
                    }
                    for(int i=0;i<durations.Count;i++) frames.WriteLine($"{id},{i},{N(durations[i])},{steps[i]}");
                    for(int i=0;i<tickTimes.Count;i++)
                        windowTicks.WriteLine($"{id},{startTick+i+1},{N(tickTimes[i])},{hashes[startTick+i]:X16}");
                    windowTicks.Flush();
                    var f=durations.ToArray();Array.Sort(f);
                    var ticks=tickTimes.ToArray();Array.Sort(ticks);
                    double wall=last-measuredStart;
                    int completed=scenario.Run.Tick-startTick;
                    w.WriteLine(string.Join(",",id,ships,shots,dense,seed,visible,f.Length,N(wall),completed,
                        N(completed*ContinuousContact.Step/wall),N(f.Length/wall),N(Q(f,.95)),N(Q(f,.99)),
                        N(Q(ticks,.95)),allocated,collections,frameAlloc,frameGC,common,differences));
                    w.Flush();frames.Flush();
                    if(differences!=0) throw new ArithmeticException("Presentation changed outcomes in "+id);
                }
            }
        }
    }
}
