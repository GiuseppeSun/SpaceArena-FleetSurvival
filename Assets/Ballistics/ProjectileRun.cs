using System;
using System.Diagnostics;
using FleetSurvival.Core;
using Unity.Mathematics;

namespace FleetSurvival.Ballistics
{
    public struct TickMetrics
    {
        public long Total, Index, Traversal, Broad, Narrow, Update, Raw, Candidates, Exact;
        public int Hits, Blocked, Expired, Outside;
        public double Milliseconds => Millis(Total);
        public static double Millis(long ticks) => ticks*(1000.0/Stopwatch.Frequency);
    }

    public sealed class ProjectileRun
    {
        private enum ContactPolicy { EnemiesOnly, AllShips, Ordinary }

        Projectile[] active;
        int[] shortlist;
        readonly TrajectoryGrid grid;
        readonly RunInstanceIds ids;
        readonly bool useGrid;
        readonly bool elasticCapacity, protectOutsideEnemies;
        FlightEnd[] events;
        public FlightEnd[] Events => events;
        public double ArenaRadius { get; }
        public int Count { get; private set; }
        public int EventCount { get; private set; }
        public long Created { get; private set; }
        public long Finished { get; private set; }
        public int Tick { get; private set; }
        public TickMetrics Metrics { get; private set; }
        public long IndexBufferBytes => grid?.BufferBytes ?? 0;
        public ref readonly Projectile At(int i) => ref active[i];

        public ProjectileRun(int capacity,int bodyCapacity,RunInstanceIds ids,Algorithm algorithm,int cellSize,
            double arenaRadius = ContinuousContact.Arena, bool elasticCapacity = false,
            bool protectOutsideEnemies = false)
        {
            if(capacity<=0 || bodyCapacity<=0) throw new ArgumentOutOfRangeException(nameof(capacity));
            if (!double.IsFinite(arenaRadius) || arenaRadius <= 0)
                throw new ArgumentOutOfRangeException(nameof(arenaRadius));
            this.ids=ids ?? throw new ArgumentNullException(nameof(ids));
            this.elasticCapacity = elasticCapacity;
            this.protectOutsideEnemies = protectOutsideEnemies;
            ArenaRadius = arenaRadius;
            active=new Projectile[capacity];
            events=new FlightEnd[capacity];
            shortlist=new int[bodyCapacity];
            useGrid=algorithm==Algorithm.Grid;
            if(useGrid) grid=new TrajectoryGrid(cellSize,bodyCapacity);
        }

        public bool EnsureLaunchCapacity() => EnsureLaunchCapacity(1);

        private bool EnsureLaunchCapacity(int additional)
        {
            if (additional <= active.Length - Count)
                return true;
            if (!elasticCapacity || additional > int.MaxValue - Count)
                return false;

            int capacity = (int)Math.Max(Count + additional, Math.Min(int.MaxValue, active.Length * 2L));
            Array.Resize(ref active, capacity);
            Array.Resize(ref events, capacity);
            return true;
        }

        public event Action<Projectile> Launched;

        public InstanceId Spawn(InstanceId source,ShipSide side,ShotOrigin origin,double3 position,
            double3 carrier,double3 muzzle,double ttl,float shield=0,float hull=0,
            ProjectileStyle style=ProjectileStyle.Laser)
        {
            var shot = new Projectile { Source=source, Side=side, Origin=origin, Position=position,
                Velocity=carrier+muzzle, Lifetime=ttl, Shield=shield, Hull=hull, Style=style };
            if (!ValidLaunch(shot))
                throw new ArgumentException("Invalid projectile.");
            if (!EnsureLaunchCapacity()) throw new InvalidOperationException("Projectile capacity reached.");
            var id = AppendLaunch(shot);
            Launched?.Invoke(active[Count - 1]);
            return id;
        }

        /// <summary>Commits a preflighted batch of inert flights without per-shot callbacks.</summary>
        public bool TryLaunchDiagnosticBatch(ReadOnlySpan<Projectile> shots, Span<InstanceId> issued,
            Func<bool> acceptSpend)
        {
            if (shots.IsEmpty || shots.Length > issued.Length || shots.Length > long.MaxValue - ids.LastReserved)
                return false;
            foreach (ref readonly var shot in shots)
                if (!ValidLaunch(shot) || shot.Id.IsValid || shot.Shield != 0 || shot.Hull != 0)
                    return false;
            if (!EnsureLaunchCapacity(shots.Length) || !acceptSpend())
                return false;
            for (int i = 0; i < shots.Length; i++)
                issued[i] = AppendLaunch(shots[i]);
            return true;
        }

        public bool TryLaunchOrdinaryBatch(ReadOnlySpan<OrdinaryShot> shots, Span<InstanceId> issued,
            Func<bool> acceptSpend)
        {
            if (shots.IsEmpty || shots.Length > issued.Length || shots.Length > long.MaxValue - ids.LastReserved)
                return false;
            foreach (ref readonly var shot in shots)
                if (!ValidLaunch(shot.Begin()) || !shot.Model.IsValid || !shot.Installation.IsValid ||
                    !shot.WeaponInstance.IsValid || shot.Barrel < 0 || shot.Calibre is < 0 or > 3 ||
                    shot.Origin is not (ShotOrigin.Manual or ShotOrigin.Automatic) ||
                    !float.IsFinite(shot.Speed) || shot.Speed <= 0 || !float.IsFinite(shot.Range) || shot.Range <= 0 ||
                    !Body.Finite(shot.Direction) || Math.Abs(math.lengthsq(shot.Direction) - 1) > 1e-6 ||
                    !float.IsFinite(shot.Spread) || shot.Spread is < 0 or > 180 ||
                    !float.IsFinite(shot.Deviation) || shot.Deviation < 0 || shot.Deviation > shot.Spread + 0.001f)
                    return false;
            if (!EnsureLaunchCapacity(shots.Length) || !acceptSpend())
                return false;
            for (int i = 0; i < shots.Length; i++)
            {
                issued[i] = AppendLaunch(shots[i].Begin());
                active[Count - 1].Ordinary = new OrdinaryFlight(issued[i], shots[i]);
            }
            return true;
        }

        private bool ValidLaunch(in Projectile shot) =>
            shot.Source.IsValid && Body.ValidSide(shot.Side) && Body.Finite(shot.Position) &&
            Body.Finite(shot.Velocity) && math.lengthsq(shot.Position) <= ArenaRadius * ArenaRadius &&
            double.IsFinite(shot.Lifetime) && shot.Lifetime >= 0 &&
            float.IsFinite(shot.Shield) && shot.Shield >= 0 && float.IsFinite(shot.Hull) && shot.Hull >= 0 &&
            shot.Origin is >= ShotOrigin.Diagnostic and <= ShotOrigin.Automatic;

        private InstanceId AppendLaunch(Projectile shot)
        {
            shot.Id = ids.Issue();
            active[Count++] = shot;
            Created++;
            return shot.Id;
        }

        public void Advance(Body[] bodies,int bodyCount,bool enemiesOnly=true)
            => Advance(bodies, bodyCount, enemiesOnly ? ContactPolicy.EnemiesOnly : ContactPolicy.AllShips);

        public void AdvanceOrdinary(Body[] bodies, int bodyCount)
            => Advance(bodies, bodyCount, ContactPolicy.Ordinary);

        private void Advance(Body[] bodies, int bodyCount, ContactPolicy policy)
        {
            if(bodyCount<0 || bodyCount>bodies.Length || (bodyCount>shortlist.Length && !elasticCapacity))
                throw new ArgumentOutOfRangeException(nameof(bodyCount));
            if (bodyCount > shortlist.Length)
                Array.Resize(ref shortlist, Math.Max(bodyCount, checked(shortlist.Length * 2)));
            long start=Stopwatch.GetTimestamp();
            TickMetrics m=default;
            if(useGrid) grid.Build(bodies,bodyCount);
            m.Index=useGrid?Stopwatch.GetTimestamp()-start:0;
            EventCount=0;
            Tick++;
            int kept=0;
            for(int i=0;i<Count;i++)
            {
                ref var shot=ref active[i];
                double exit=ContinuousContact.ArenaExit(shot.Position,shot.Velocity,ArenaRadius);
                double limit=Math.Min(ContinuousContact.Step,Math.Min(shot.Lifetime,exit));
                var endpoint=shot.Position+shot.Velocity*limit;
                var min=math.min(shot.Position,endpoint);
                var max=math.max(shot.Position,endpoint);
                long filterStart=Stopwatch.GetTimestamp();
                int n=bodyCount;
                if(useGrid)
                {
                    n=grid.Query(shot.Position,endpoint,ref m.Raw);
                    m.Traversal+=Stopwatch.GetTimestamp()-filterStart;
                }
                else m.Raw+=n;
                m.Candidates+=n;
                int exact=0;
                for(int j=0;j<n;j++)
                {
                    int index=useGrid?grid.Candidates[j]:j;
                    ref var b=ref bodies[index];
                    bool outsideBounds = b.Min.x>max.x || b.Max.x<min.x || b.Min.y>max.y || b.Max.y<min.y ||
                        b.Min.z>max.z || b.Max.z<min.z;
                    if ((useGrid || shot.Ordinary == null) && outsideBounds || b.Id==shot.Source ||
                        SkipsAlly(shot, b, policy)) continue;
                    shortlist[exact++]=index;
                }
                long narrowStart=Stopwatch.GetTimestamp();
                m.Broad+=narrowStart-filterStart;
                m.Exact+=exact;
                int first=-1;
                double time=double.PositiveInfinity;
                for(int j=0;j<exact;j++)
                {
                    int index=shortlist[j];
                    ref var b=ref bodies[index];
                    double t=protectOutsideEnemies && b.Side==ShipSide.Enemy
                        ? ContinuousContact.FirstInsideArena(shot,b,limit,ArenaRadius)
                        : ContinuousContact.First(shot,b,limit);
                    if(double.IsPositiveInfinity(t)) continue;
                    if(t<time || (t==time && Before(shot,b,bodies[first],policy))) {first=index;time=t;}
                }
                m.Narrow+=Stopwatch.GetTimestamp()-narrowStart;
                EndReason reason;
                if(first>=0)
                {
                    reason=BlocksShot(shot, bodies[first], policy)?EndReason.Obstacle:EndReason.Hit;
                    if(reason==EndReason.Obstacle) m.Blocked++; else m.Hits++;
                }
                else
                {
                    time=limit;
                    if(shot.Lifetime<=limit) {reason=EndReason.Lifetime;m.Expired++;}
                    else if(exit<=limit) {reason=EndReason.Boundary;m.Outside++;}
                    else
                    {
                        shot.Position=endpoint;
                        shot.Lifetime-=limit;
                        if(kept!=i) active[kept]=shot;
                        kept++;
                        continue;
                    }
                }
                shot.Position+=shot.Velocity*time;
                shot.Lifetime-=time;
                Events[EventCount++]=new FlightEnd {Shot=shot,Target=first<0?default:bodies[first].Id,
                    Reason=reason,Tick=Tick,Time=time,Normal=first>=0 && bodies[first].IsOrientedBox
                        ? OrientedBoxContact.Normal(shot.Position,bodies[first],time) : default};
            }
            Count=kept;
            Finished+=EventCount;
            Array.Sort(Events,0,EventCount);
            m.Total=Stopwatch.GetTimestamp()-start;
            m.Update=m.Total-m.Index-m.Broad-m.Narrow;
            Metrics=m;
        }

        static bool Before(in Projectile shot,in Body a,in Body b,ContactPolicy policy)
        {
            if (shot.Ordinary != null)
            {
                bool aBlocks=BlocksShot(shot,a,policy), bBlocks=BlocksShot(shot,b,policy);
                if (aBlocks!=bBlocks) return aBlocks;
                return a.Id.Value<b.Id.Value;
            }
            return a.IsBox!=b.IsBox?a.IsBox:a.Id.Value<b.Id.Value;
        }

        private static bool SkipsAlly(in Projectile shot, in Body body, ContactPolicy policy)
        {
            if (body.IsBox || body.Side != shot.Side)
                return false;
            return policy == ContactPolicy.EnemiesOnly
                || (policy == ContactPolicy.Ordinary && shot.Origin != ShotOrigin.Manual
                    && (shot.Origin != ShotOrigin.Automatic || body.ShipClass == ShipContactClass.Small));
        }

        private static bool BlocksShot(in Projectile shot, in Body body, ContactPolicy policy)
            => (body.IsBox && (!body.IsArmedBase || shot.Side == body.Side)) || (policy == ContactPolicy.Ordinary && shot.Origin == ShotOrigin.Automatic
                && body.Side == shot.Side && body.ShipClass == ShipContactClass.Large);
    }
}
