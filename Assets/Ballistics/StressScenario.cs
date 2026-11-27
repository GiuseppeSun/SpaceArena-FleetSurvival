using System;
using FleetSurvival.Core;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.Ballistics
{
    public sealed class StressScenario
    {
        struct Path
        {
            public InstanceId Id;
            public ShipSide Side;
            public double3 Origin, Velocity;
            public Quaternion Rotation;
            public Vector3 Spin;
            public float Degrees;
        }
        readonly Path[] paths;
        readonly System.Random random;
        readonly HullMotion hull;
        readonly int population;
        readonly double extent;
        readonly InstanceId source;
        public readonly ProjectileRun Run;
        public readonly Body[] Bodies;
        public readonly Quaternion[] Rotations;
        public int Ships { get; private set; }
        public long Refills { get; private set; }
        public TickMetrics Metrics => Run.Metrics;

        public StressScenario(int ships,int shots,bool dense,int seed,Algorithm algorithm,int cell)
        {
            var ids=new RunInstanceIds();
            source=ids.Issue();
            hull=DiagnosticShipProfile.Create().Hull.Motion;
            extent=dense?250:5000;
            population=shots;
            random=new System.Random(seed);
            Ships=ships;
            paths=new Path[ships];
            Bodies=new Body[ships+1];
            Rotations=new Quaternion[ships];
            Run=new ProjectileRun(shots,ships+1,ids,algorithm,cell);
            for(int i=0;i<Ships;i++)
            {
                paths[i]=new Path { Id=ids.Issue(), Side=i%2==0?ShipSide.Enemy:ShipSide.Player,
                    Origin=Point(),Velocity=Direction()*Range(0,350),
                    Rotation=Quaternion.AngleAxis((float)Range(0,360),(Vector3)(float3)Direction()),
                    Spin=(Vector3)(float3)Direction(),Degrees=i%4==0?0:(float)Range(0,90) };
            }
            var center=new double3(0,0,extent*0.25);
            Bodies[ships]=Body.Box(ids.Issue(),center-new double3(9,11,6),center+new double3(9,11,6));
            Prepare();
            Fill();
            Refills=0;
        }

        double Range(double min,double max) => min+(max-min)*random.NextDouble();
        double3 Point() => new(Range(-extent,extent),Range(-extent,extent),Range(-extent,extent));
        double3 Direction()
        {
            double z=Range(-1,1), a=Range(0,Math.PI*2), r=Math.Sqrt(1-z*z);
            return new double3(r*Math.Cos(a),r*Math.Sin(a),z);
        }
        double3 Center(in Path path,double time)
        {
            // Reflect each component into the requested cube; the per-step model
            // interpolates the resulting endpoint snapshots.
            double3 u=(path.Origin+extent+path.Velocity*time)/(2*extent);
            return extent-2*extent*math.abs(2*math.frac(u/2)-1);
        }
        public void RemoveLastShip()
        {
            if(Ships==0) return;
            Bodies[Ships-1]=Bodies[Ships];
            Ships--;
        }
        public void Prepare()
        {
            double t=Run.Tick*ContinuousContact.Step;
            for(int i=0;i<Ships;i++)
            {
                ref var path=ref paths[i];
                Quaternion a=Quaternion.AngleAxis((float)(path.Degrees*t),path.Spin)*path.Rotation;
                Quaternion b=Quaternion.AngleAxis((float)(path.Degrees*(t+ContinuousContact.Step)),path.Spin)*path.Rotation;
                Bodies[i]=Body.Capsule(path.Id,path.Side,Center(path,t),Center(path,t+ContinuousContact.Step),
                    a,b,hull.LengthMetres,hull.RadiusMetres);
                Rotations[i]=b;
            }
        }

        public void Fill()
        {
            while(Run.Count<population)
            {
                var direction=Direction();
                double speed=random.Next(4)==0?Range(500,10000):3000;
                var position=Point();
                var inherited=Direction()*Range(0,350);
                if(Ships>0 && random.Next(4)==0)
                {
                    // Quarter of spawns approach an enemy snapshot within the next tick.
                    int i=2*random.Next((Ships+1)/2);
                    double delay=Range(0.002,0.018);
                    double3 aim=math.lerp(Bodies[i].Start,Bodies[i].End,delay/ContinuousContact.Step);
                    position=aim-(inherited+direction*speed)*delay;
                    // Select the launch octant before spawning. Reflecting both
                    // velocity components keeps their lengths and the arrival time.
                    // Maximum backtrack (186.3 m) is below either cube half-width.
                    for(int axis=0;axis<3;axis++)
                    {
                        if(Math.Abs(position[axis])<=extent) continue;
                        inherited[axis]=-inherited[axis];
                        direction[axis]=-direction[axis];
                        position[axis]=aim[axis]-(inherited[axis]+direction[axis]*speed)*delay;
                    }
                }
                double ttl=random.Next(4)==0?Range(0.5,2):2;
                Run.Spawn(source,ShipSide.Player,ShotOrigin.Diagnostic,position,inherited,direction*speed,ttl,3,4);
                Refills++;
            }
        }

        public ulong EventHash(ulong hash)
        {
            hash=Mix(hash,Run.Count);
            for(int i=0;i<Run.EventCount;i++)
            {
                ref var e=ref Run.Events[i];
                hash=Mix(hash,e.Shot.Id.Value);
                hash=Mix(hash,e.Target.Value);
                hash=Mix(hash,(int)e.Reason);
                hash=Mix(hash,BitConverter.DoubleToInt64Bits(e.Time));
                for(int k=0;k<3;k++) hash=Mix(hash,BitConverter.DoubleToInt64Bits(e.Shot.Position[k]));
            }
            return hash;
        }
        static ulong Mix(ulong hash,long value) => unchecked((hash^(ulong)value)*1099511628211UL);
    }
}
