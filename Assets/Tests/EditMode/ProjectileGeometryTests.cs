using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.Tests
{
    public sealed class ProjectileGeometryTests
    {
        static readonly InstanceId Source=new(1), Target=new(2);
        static readonly Quaternion Q=Quaternion.identity;
        static readonly double3 X=new(1,0,0);
        static readonly List<string> rows=new();
        static Body Capsule(double3 a,double3 b,Quaternion q0,Quaternion q1) =>
            Body.Capsule(Target,ShipSide.Enemy,a,b,q0,q1,15,2.5);
        static string N(double x)=>x.ToString("R",CultureInfo.InvariantCulture);
        static string Vec(double3 v)=>N(v.x)+" "+N(v.y)+" "+N(v.z);
        static string Rot(Quaternion q)=>Vec(new double3(q.x,q.y,q.z))+" "+N(q.w);

        [OneTimeSetUp] public void Begin() { rows.Clear(); rows.Add("case,algorithm,start,velocity,ttl,center0,center1,q0,q1,length,radius,expectedId,actualId,expectedTime,actualTime,expectedPoint,actualPoint"); }
        [OneTimeTearDown] public void Export()
        {
            const string path="TestResults/FS-P0-04";
            Directory.CreateDirectory(path);
            File.WriteAllLines(path+"/B01-Geometry.csv",rows);
        }

        [TestCase("static")][TestCase("crossing")][TestCase("fast")][TestCase("near miss")]
        [TestCase("tangent")][TestCase("nearly tangent")][TestCase("inside")][TestCase("rotation")]
        [TestCase("rotation moving")][TestCase("rotation miss")][TestCase("short ttl")][TestCase("ttl tie")][TestCase("boundary tie")]
        [TestCase("after boundary")][TestCase("rotation tangent")][TestCase("rotation grazing miss")][TestCase("rotation moving tangent")][TestCase("rotation moving grazing miss")]
        public void FirstContactHasIndependentWitness(string example)
        {
            double3 p=-10*X,v=1000*X,a=default,b=default;
            var q0=Q; var q1=Q;
            double ttl=2, expected=.0075;
            switch(example)
            {
                case "crossing": p=default;v=default;a=-10*X;b=10*X;break;
                case "fast": p=default;v=default;a=-100*X;b=100*X;expected=.00975;break;
                case "tangent": p.y=2.5;expected=.01;break;
                case "nearly tangent": p.y=2.49999999;expected=(10-Math.Sqrt(6.25-p.y*p.y))/1000;break;
                case "near miss": p.y=2.50000001;expected=double.PositiveInfinity;break;
                case "inside": p=default;expected=0;break;
                case "rotation moving grazing miss":
                case "rotation moving tangent":
                    q0=Quaternion.AngleAxis(-60,Vector3.up);q1=Quaternion.AngleAxis(60,Vector3.up);
                    p=new double3(-10,example=="rotation moving tangent"?2.5:2.50000001,4);v=1000*X;
                    expected=example=="rotation moving tangent"?.01:double.PositiveInfinity;
                    break;
                case "rotation moving":
                    q0=Quaternion.AngleAxis(-30,Vector3.up);q1=Quaternion.AngleAxis(30,Vector3.up);
                    p=new double3(-13,0,3);v=1400*X;b=2*X;
                    double theta=2*Math.Atan2(q1.y,q1.w);
                    double lo=0,hi=.01;
                    for(int i=0;i<70;i++)
                    {
                        double mid=(lo+hi)/2, angle=theta*(2*mid/.02-1);
                        double normal=(1300*mid-13)*Math.Cos(angle)-3*Math.Sin(angle);
                        if(normal < -2.5) lo=mid; else hi=mid;
                    }
                    expected=hi;
                    break;
                case "rotation":
                case "rotation grazing miss":
                case "rotation miss":
                case "rotation tangent":
                    q0=Quaternion.AngleAxis(-60,Vector3.up);q1=Quaternion.AngleAxis(60,Vector3.up);
                    p=new double3(0,example=="rotation tangent"?2.5:0,example=="rotation miss"?7.500001:5);
                    if(example=="rotation grazing miss") p.y=BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(2.5)+1);
                    v=default;
                    double halfAngle=2*Math.Atan2(q1.y,q1.w);
                    expected=example=="rotation miss" || example=="rotation grazing miss"?double.PositiveInfinity:
                        example=="rotation tangent"?.01:.02*(halfAngle-Math.Asin(.5))/(2*halfAngle);
                    break;
                case "short ttl": p=default;v=default;a=-10*X;b=10*X;ttl=.005;expected=double.PositiveInfinity;break;
                case "ttl tie": ttl=expected;break;
                case "boundary tie": p=24990*X;a=b=25002.5*X;expected=.01;break;
                case "after boundary": p=24990*X;a=b=25002.500001*X;expected=double.PositiveInfinity;break;
            }
            foreach(Algorithm algorithm in Enum.GetValues(typeof(Algorithm)))
            {
                var run=new ProjectileRun(1,1,new RunInstanceIds(2),algorithm,32);
                run.Spawn(Source,ShipSide.Player,ShotOrigin.Diagnostic,p,default,v,ttl);
                run.Advance(new[]{Capsule(a,b,q0,q1)},1);
                bool hit=run.EventCount==1 && run.Events[0].Reason==EndReason.Hit;
                bool wanted=double.IsFinite(expected);
                var e=run.Events[0];
                rows.Add(string.Join(",",example,algorithm,Vec(p),Vec(v),N(ttl),Vec(a),Vec(b),Rot(q0),Rot(q1),15,"2.5",
                    wanted?2:0,hit?e.Target.Value:0,wanted?N(expected):"",hit?N(e.Time):"",
                    wanted?Vec(p+expected*v):"",hit?Vec(e.Shot.Position):""));
                Assert.That(hit,Is.EqualTo(wanted),algorithm.ToString());
                if(!wanted) continue;
                Assert.That(e.Target,Is.EqualTo(Target));
                Assert.That(Math.Abs(e.Time-expected),Is.LessThanOrEqualTo(.00001));
                Assert.That(math.distance(e.Shot.Position,p+v*expected),Is.LessThanOrEqualTo(.1));
            }
        }

        [TestCase(Algorithm.Exhaustive)][TestCase(Algorithm.Grid)]
        public void SourceSideDistanceAndStableTieBreak(Algorithm algorithm)
        {
            var run=new ProjectileRun(4,6,new RunInstanceIds(10),algorithm,32);
            var owner=Body.Capsule(Source,ShipSide.Enemy,default,default,Q,Q,15,2.5);
            var ally=Body.Capsule(new InstanceId(9),ShipSide.Player,default,default,Q,Q,15,2.5);
            var far=Capsule(10*X,10*X,Q,Q);
            var near=Body.Capsule(new InstanceId(8),ShipSide.Enemy,5*X,5*X,Q,Q,15,2.5);
            var low=Body.Capsule(new InstanceId(4),ShipSide.Enemy,5*X,5*X,Q,Q,15,2.5);
            var box=Body.Box(new InstanceId(7),new double3(2.5,-1,-2),new double3(3,1,2));
            var bodies=new[]{owner,ally,far,near,low,box};
            foreach(var n in new[]{6,5,4})
            {
                run.Spawn(Source,ShipSide.Player,ShotOrigin.Automatic,default,100*X,900*X,2,3,4);
                run.Advance(bodies,n);
                var e=run.Events[0];
                Assert.That(run.EventCount,Is.EqualTo(1));
                Assert.That(e.Target.Value,Is.EqualTo(n==6?7:n==5?4:8));
                Assert.That(e.Reason,Is.EqualTo(n==6?EndReason.Obstacle:EndReason.Hit));
                Assert.That(e.Time,Is.EqualTo(.0025).Within(1e-12));
                Assert.That(e.Shot.Hull,Is.EqualTo(4));
            }
        }

        [TestCase(Algorithm.Exhaustive)][TestCase(Algorithm.Grid)]
        public void LifetimePopulationAndRemoval(Algorithm algorithm)
        {
            var run=new ProjectileRun(1000,1,new RunInstanceIds(2),algorithm,32);
            for(int i=0;i<1000;i++) run.Spawn(Source,ShipSide.Player,ShotOrigin.Manual,default,100*X,400*X,.025);
            var bodies=new[]{Capsule(-100*X,-100*X,Q,Q)};
            run.Advance(bodies,1);
            Assert.That(run.Count,Is.EqualTo(1000));
            Assert.That(run.At(0).Position.x,Is.EqualTo(10));
            bodies[0]=Capsule(12*X,12*X,Q,Q);
            run.Advance(bodies,0);
            Assert.That(run.Count,Is.Zero);
            Assert.That(run.EventCount,Is.EqualTo(1000));
            Assert.That(run.Events[999].Shot.Position.x,Is.EqualTo(12.5));
            Assert.That(run.Events[0].Shot.Source,Is.EqualTo(Source));
            Assert.That(run.Events[0].Time,Is.EqualTo(.005).Within(1e-14));
            Assert.That(run.Events[999].Shot.Id.Value,Is.EqualTo(1002));
            run.Advance(bodies,0);
            Assert.That(run.EventCount,Is.Zero);
            Assert.That(run.Spawn(Source,ShipSide.Player,ShotOrigin.Manual,default,default,X,2).Value,Is.EqualTo(1003));
            Assert.That(run.Created-run.Finished,Is.EqualTo(run.Count));
        }

        [TestCase(32)][TestCase(64)][TestCase(128)][TestCase(256)]
        public void ClosedGridFacesEdgesCornersAndMovingBounds(int cell)
        {
            foreach(var dir in new[]{new double3(1,0,0),new double3(1,1,0),new double3(1,1,1),new double3(-1,1,-1)})
            foreach(var sign in new[]{-1,1})
            {
                var joint=new double3(sign*2*cell);
                var box=Body.Box(Target,joint,joint+cell);
                var run=new ProjectileRun(1,1,new RunInstanceIds(2),Algorithm.Grid,cell);
                run.Spawn(Source,ShipSide.Player,ShotOrigin.Manual,joint-dir*cell*3,default,dir*cell*300,2);
                run.Advance(new[]{box},1);
                Assert.That(run.EventCount,Is.EqualTo(1));
                Assert.That(run.Events[0].Time,Is.EqualTo(.01).Within(1e-12));
                Assert.That(run.Metrics.Exact,Is.EqualTo(1));
                Assert.That(run.Metrics.Candidates,Is.EqualTo(1));
            }
        }

        [TestCase(Algorithm.Exhaustive)][TestCase(Algorithm.Grid)]
        public void ShotSurvivesSourceTurnAndRemoval(Algorithm algorithm)
        {
            var run=new ProjectileRun(1,1,new RunInstanceIds(2),algorithm,32);
            var bodies=new[]{Body.Capsule(Source,ShipSide.Player,default,-10*X,Q,
                Quaternion.AngleAxis(90,Vector3.up),15,2.5)};
            var carrier=new double3(20,-30,100);
            var muzzle=new double3(50,60,-10);
            var start=new double3(1,2,3);
            var id=run.Spawn(Source,ShipSide.Player,ShotOrigin.Manual,start,carrier,muzzle,.04,11,13);
            run.Advance(bodies,1,false);
            Assert.That(run.Count,Is.EqualTo(1));
            Assert.That(run.At(0).Position,Is.EqualTo(start+(carrier+muzzle)*.02));
            run.Advance(bodies,0,false);
            var e=run.Events[0];
            Assert.That(e.Reason,Is.EqualTo(EndReason.Lifetime));
            Assert.That(e.Shot.Velocity,Is.EqualTo(carrier+muzzle));
            Assert.That(math.distance(e.Shot.Position,start+(carrier+muzzle)*.04),Is.LessThan(1e-12));
            Assert.That(e.Shot.Side,Is.EqualTo(ShipSide.Player));
            Assert.That(e.Shot.Origin,Is.EqualTo(ShotOrigin.Manual));
            Assert.That(e.Shot.Shield,Is.EqualTo(11));
            Assert.That(e.Shot.Hull,Is.EqualTo(13));
            Assert.That(e.Shot.Id,Is.EqualTo(id));
            Assert.That(e.Shot.Source,Is.EqualTo(Source));
        }

        [Test] public void InitialContactOnRotatingTangentPlaneHasTimeZero()
        {
            var body=Capsule(default,default,Quaternion.AngleAxis(-60,Vector3.up),
                Quaternion.AngleAxis(60,Vector3.up));
            var shot=new Projectile { Position=new double3(0,2.5,0) };
            Assert.That(ContinuousContact.First(shot,body,0),Is.Zero);
            Assert.That(ContinuousContact.First(shot,body,.02),Is.Zero);
        }

        [TestCase(false)][TestCase(true)]
        public void AllBirthsStayInsideTheConfiguredPlacement(bool dense)
        {
            double extent=dense?250:5000;
            foreach(int seed in new[]{41,42,43})
            {
                var scenario=new StressScenario(100,1000,dense,seed,Algorithm.Grid,128);
                long last=0;
                int checkedBirths=0;
                for(int step=0;step<110;step++)
                {
                    scenario.Prepare();
                    scenario.Fill();
                    long latest=last;
                    for(int j=0;j<scenario.Run.Count;j++)
                    {
                        ref readonly var shot=ref scenario.Run.At(j);
                        if(shot.Id.Value<=last) continue;
                        Assert.That(math.cmax(math.abs(shot.Position)),Is.LessThanOrEqualTo(extent));
                        latest=Math.Max(latest,shot.Id.Value);
                        checkedBirths++;
                    }
                    last=latest;
                    scenario.Run.Advance(scenario.Bodies,scenario.Ships+1);
                }
                Assert.That(checkedBirths,Is.EqualTo(scenario.Run.Created));
                Assert.That(checkedBirths,Is.GreaterThan(1000));
            }
        }

        [Test] public void EventsAreChronologicalThenOrderedById()
        {
            var run=new ProjectileRun(3,1,new RunInstanceIds(2),Algorithm.Grid,32);
            foreach(var time in new[]{.012,.002,.002})
                run.Spawn(Source,ShipSide.Player,ShotOrigin.Diagnostic,default,default,X,time);
            run.Advance(Array.Empty<Body>(),0);
            Assert.That(run.EventCount,Is.EqualTo(3));
            Assert.That(run.Events[0].Shot.Id.Value,Is.EqualTo(4));
            Assert.That(run.Events[1].Shot.Id.Value,Is.EqualTo(5));
            Assert.That(run.Events[2].Shot.Id.Value,Is.EqualTo(3));
        }

        [Test] public void RejectsInvalidInputsAndKeepsIdSequence()
        {
            var run=new ProjectileRun(2,1,new RunInstanceIds(2),Algorithm.Grid,32);
            void Spawn(InstanceId id,double3 p,double3 v,double ttl)=>run.Spawn(id,ShipSide.Player,ShotOrigin.Manual,p,default,v,ttl);
            Assert.Throws<ArgumentException>(()=>Spawn(default,default,X,2));
            Assert.Throws<ArgumentException>(()=>Spawn(Source,25001*X,X,2));
            Assert.Throws<ArgumentException>(()=>Spawn(Source,new double3(double.NaN),X,2));
            Assert.Throws<ArgumentException>(()=>Spawn(Source,default,new double3(double.PositiveInfinity),2));
            Assert.Throws<ArgumentException>(()=>Spawn(Source,new double3(double.NegativeInfinity),X,2));
            Assert.Throws<ArgumentException>(()=>Spawn(Source,default,new double3(double.NaN),2));
            Assert.Throws<ArgumentException>(()=>Spawn(Source,default,X,-1));
            Assert.Throws<ArgumentException>(()=>Body.Capsule(Target,ShipSide.Enemy,default,default,Q,Q,2,2));
            Assert.Throws<ArgumentException>(()=>Body.Box(Target,X,default));
            Assert.That(run.Created,Is.Zero);
            Spawn(Source,25000*X,X,.02);
            Spawn(Source,24990*X,1000*X,.01);
            run.Advance(Array.Empty<Body>(),0);
            Assert.That(run.Events[0].Reason,Is.EqualTo(EndReason.Boundary));
            Assert.That(run.Events[0].Time,Is.Zero);
            Assert.That(run.Events[1].Reason,Is.EqualTo(EndReason.Lifetime));
        }
    }
}
