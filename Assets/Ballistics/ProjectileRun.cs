using System;
using System.Diagnostics;
using System.Collections.Generic;
using FleetSurvival.Core;
using Unity.Mathematics;

namespace FleetSurvival.Ballistics
{
    public struct TickMetrics
    {
        public long Total, Index, Traversal, Broad, Narrow, Update, Raw, Candidates, Exact;
        public int Hits, Blocked, Expired, Outside, ReacquireQueries;
        public long Guidance;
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
        private readonly Dictionary<InstanceId, int> guidedTargets = new();
        readonly bool elasticCapacity, protectOutsideEnemies;
        FlightEnd[] events;
        public FlightEnd[] Events => events;
        public double ArenaRadius { get; }
        public int Count { get; private set; }
        public int EventCount { get; private set; }
        public int GuidedCount { get; private set; }
        public long Created { get; private set; }
        public long Finished { get; private set; }
        public int Tick { get; private set; }
        public TickMetrics Metrics { get; private set; }
        public long IndexBufferBytes => grid?.BufferBytes ?? 0;
        public ref readonly Projectile At(int i) => ref active[i];

        [Serializable]
        internal sealed class SavedFlight
        {
            public long Id, Source, Weapon, Target, OriginalTarget;
            public ShipSide Side;
            public ShotOrigin Origin;
            public ProjectileStyle Style;
            public string Model, Installation;
            public int Barrel, Calibre;
            public double3 Position, Velocity, LaunchPosition, LaunchDirection, CarrierVelocity, Direction;
            public double Lifetime, Path, Cost, Rate;
            public float Shield, Hull, HP, Range, Speed, Spread, Deviation;
            public bool Guided, ReacquireUsed;
            public GuidedFamily Family;
            public GuidedFuse Fuse;
            public float InitialSpeed, MaxSpeed, Acceleration, TurnRate, LaunchLifetime, MaxPath;
            public float MaxHP, Proximity, Blast, ReacquireAngle;
        }

        internal SavedFlight[] CaptureActive()
        {
            var saved = new List<SavedFlight>(Count);
            for (int i = 0; i < Count; i++)
            {
                var shot = active[i];
                var row = new SavedFlight
                {
                    Id = shot.Id.Value, Source = shot.Source.Value, Side = shot.Side, Origin = shot.Origin,
                    Style = shot.Style, Position = shot.Position, Velocity = shot.Velocity, Lifetime = shot.Lifetime,
                    Shield = shot.Shield, Hull = shot.Hull
                };
                if (shot.Guided is { } flight)
                {
                    var launch = flight.Launch;
                    var p = launch.Parameters;
                    row.Guided = true;
                    row.Model = launch.Model.Value;
                    row.Installation = launch.Installation.Value;
                    row.Weapon = launch.WeaponInstance.Value;
                    row.Target = flight.Target.Value;
                    row.OriginalTarget = launch.OriginalTarget.Value;
                    row.Barrel = launch.Barrel;
                    row.Calibre = launch.Calibre;
                    row.LaunchPosition = launch.Position;
                    row.LaunchDirection = launch.Direction;
                    row.CarrierVelocity = launch.Velocity - launch.Direction * p.InitialSpeed;
                    row.Direction = flight.Direction;
                    row.Range = launch.LaunchRange;
                    row.HP = flight.HP;
                    row.Path = flight.Path;
                    row.ReacquireUsed = flight.ReacquireUsed;
                    row.Cost = launch.ShotCostMJ;
                    row.Rate = launch.RoundsPerMinute;
                    row.Family = p.Family;
                    row.Fuse = p.Fuse;
                    row.InitialSpeed = p.InitialSpeed;
                    row.MaxSpeed = p.MaxSpeed;
                    row.Acceleration = p.Acceleration;
                    row.TurnRate = p.TurnRate;
                    row.LaunchLifetime = p.Lifetime;
                    row.MaxPath = p.MaxPath;
                    row.MaxHP = p.MaxHP;
                    row.Proximity = p.ProximityRadius;
                    row.Blast = p.BlastRadius;
                    row.ReacquireAngle = p.ReacquireAngle;
                }
                else if (shot.Ordinary is { } ordinary)
                {
                    var launch = ordinary.Launch;
                    row.Model = launch.Model.Value;
                    row.Installation = launch.Installation.Value;
                    row.Weapon = launch.WeaponInstance.Value;
                    row.Barrel = launch.Barrel;
                    row.Calibre = launch.Calibre;
                    row.LaunchPosition = launch.Position;
                    row.LaunchDirection = launch.Direction;
                    row.CarrierVelocity = launch.Velocity - launch.Direction * launch.Speed;
                    row.Speed = launch.Speed;
                    row.Range = launch.Range;
                    row.Spread = launch.Spread;
                    row.Deviation = launch.Deviation;
                }
                else continue;
                saved.Add(row);
            }
            return saved.ToArray();
        }

        internal void RestoreActive(SavedFlight[] saved, int tick, HashSet<long> used, Func<long, bool> living)
        {
            if (saved == null || tick < 0 || Count != 0 || !EnsureLaunchCapacity(saved.Length))
                throw new ArgumentException("Invalid projectile snapshot.");
            foreach (var row in saved)
            {
                if (row == null || row.Id <= 0 || row.Id > ids.LastReserved || !used.Add(row.Id) ||
                    row.Source <= 0 || row.Source > ids.LastReserved || row.Weapon <= 0 || row.Weapon > ids.LastReserved ||
                    row.Barrel < 0 || row.Calibre is < 0 or > 3 || !Body.Finite(row.LaunchPosition) ||
                    !Body.Finite(row.LaunchDirection) || Math.Abs(math.lengthsq(row.LaunchDirection) - 1) > 1e-6 ||
                    !Body.Finite(row.CarrierVelocity) || !float.IsFinite(row.Range) || row.Range <= 0 ||
                    !Enum.IsDefined(typeof(ProjectileStyle), row.Style) ||
                    row.Origin is not (ShotOrigin.Manual or ShotOrigin.Automatic))
                    throw new ArgumentException("Invalid projectile identity or launch.");
                var shot = new Projectile
                {
                    Id = new InstanceId(row.Id), Source = new InstanceId(row.Source), Side = row.Side,
                    Origin = row.Origin, Style = row.Style, Position = row.Position, Velocity = row.Velocity,
                    Lifetime = row.Lifetime, Shield = row.Shield, Hull = row.Hull
                };
                if (!ValidLaunch(shot)) throw new ArgumentException("Invalid active projectile.");
                var weapon = new InstanceId(row.Weapon);
                var model = new DefinitionId(row.Model);
                var installation = new DefinitionId(row.Installation);
                if (row.Guided)
                {
                    var p = new GuidedParameters(row.Family, row.Fuse, row.InitialSpeed, row.MaxSpeed,
                        row.Acceleration, row.TurnRate, row.LaunchLifetime, row.MaxPath, row.MaxHP,
                        row.Proximity, row.Blast, row.ReacquireAngle, true);
                    if (!p.IsValid || !GuidedParameters.Positive(row.HP) || row.HP > p.MaxHP ||
                        row.Lifetime > p.Lifetime || !double.IsFinite(row.Path) || row.Path < 0 || row.Path > p.MaxPath ||
                        !Body.Finite(row.Direction) || Math.Abs(math.lengthsq(row.Direction) - 1) > 1e-6 ||
                        row.OriginalTarget <= 0 || row.OriginalTarget > ids.LastReserved ||
                        row.Target < 0 || row.Target > ids.LastReserved || !double.IsFinite(row.Cost) || row.Cost <= 0 ||
                        !double.IsFinite(row.Rate) || row.Rate <= 0)
                        throw new ArgumentException("Invalid guided flight.");
                    var launch = new GuidedLaunch(shot.Source, shot.Side, shot.Origin, model, installation,
                        weapon, row.Barrel, row.Calibre, new InstanceId(row.OriginalTarget), row.LaunchPosition,
                        row.LaunchDirection, row.CarrierVelocity, row.Range, row.Shield, row.Hull, p, row.Cost, row.Rate);
                    shot.Guided = new GuidedFlight(launch)
                    {
                        Target = living(row.Target) ? new InstanceId(row.Target) : default, Direction = row.Direction,
                        Path = row.Path, HP = row.HP, ReacquireUsed = row.ReacquireUsed
                    };
                    GuidedCount++;
                }
                else
                {
                    if (!GuidedParameters.Positive(row.Speed) || row.Lifetime > (double)row.Range / row.Speed ||
                        !float.IsFinite(row.Spread) || row.Spread < 0 || row.Spread > 180 ||
                        !float.IsFinite(row.Deviation) || row.Deviation < 0 || row.Deviation > row.Spread + .001f)
                        throw new ArgumentException("Invalid ordinary flight.");
                    var launch = new OrdinaryShot(shot.Source, shot.Side, shot.Origin, model, installation, weapon,
                        row.Barrel, row.Calibre, row.LaunchPosition, row.LaunchDirection, row.CarrierVelocity,
                        row.Speed, row.Range, row.Spread, row.Deviation, row.Shield, row.Hull, row.Style);
                    shot.Ordinary = new OrdinaryFlight(shot.Id, launch);
                }
                active[Count++] = shot;
            }
            Tick = tick;
            Created = Count;
        }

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

        public bool TryLaunchGuidedBatch(ReadOnlySpan<GuidedLaunch> shots, Span<InstanceId> issued,
            Func<bool> acceptSpend)
        {
            if (shots.IsEmpty || shots.Length > issued.Length || shots.Length > long.MaxValue - ids.LastReserved)
                return false;
            foreach (ref readonly var shot in shots)
                if (!ValidLaunch(shot.Begin()) || !shot.Model.IsValid || !shot.Installation.IsValid ||
                    !shot.WeaponInstance.IsValid || shot.Barrel < 0 || shot.Calibre is < 0 or > 3 ||
                    shot.Origin is not (ShotOrigin.Manual or ShotOrigin.Automatic) ||
                    !shot.OriginalTarget.IsValid || shot.OriginalTarget == shot.Source ||
                    !shot.Parameters.IsValid || !GuidedParameters.Positive(shot.LaunchRange) ||
                    !double.IsFinite(shot.ShotCostMJ) || shot.ShotCostMJ <= 0 ||
                    !double.IsFinite(shot.RoundsPerMinute) || shot.RoundsPerMinute <= 0 ||
                    !Body.Finite(shot.Direction) || Math.Abs(math.lengthsq(shot.Direction) - 1) > 1e-6 ||
                    !double.IsFinite(math.lengthsq(shot.Velocity)))
                    return false;
            if (!EnsureLaunchCapacity(shots.Length) || !acceptSpend())
                return false;
            for (int i = 0; i < shots.Length; i++)
            {
                var shot = shots[i].Begin();
                shot.Guided = new GuidedFlight(shots[i]);
                issued[i] = AppendLaunch(shot);
            }
            GuidedCount += shots.Length;
            return true;
        }

        public bool TryGetGuided(InstanceId id, out GuidedSnapshot snapshot)
        {
            for (int i = 0; i < Count; i++)
                if (active[i].Id == id && active[i].IsGuided)
                {
                    snapshot = new GuidedSnapshot(active[i]);
                    return true;
                }
            snapshot = default;
            return false;
        }

        public void CollectGuidedInSphere(double3 center, double radius, List<GuidedSnapshot> destination)
        {
            if (!Body.Finite(center) || !double.IsFinite(radius) || radius < 0)
                throw new ArgumentOutOfRangeException(nameof(radius));
            double radiusSquared = radius * radius;
            for (int i = 0; i < Count; i++)
                if (active[i].IsGuided && math.distancesq(active[i].Position, center) <= radiusSquared)
                    destination.Add(new GuidedSnapshot(active[i]));
        }

        public bool TryDamageGuided(InstanceId id, float hp, out FlightEnd? end)
        {
            end = null;
            if (!id.IsValid || !GuidedParameters.Positive(hp))
                return false;
            for (int i = 0; i < Count; i++)
            {
                ref var shot = ref active[i];
                if (shot.Id != id || !shot.IsGuided)
                    continue;
                shot.Guided.HP = Math.Max(0, shot.Guided.HP - hp);
                if (shot.Guided.HP == 0)
                {
                    shot.Guided.End = EndReason.Intercepted;
                    end = new FlightEnd { Shot = shot, Reason = EndReason.Intercepted, Tick = Tick, Time = ContinuousContact.Step };
                    Count--;
                    Array.Copy(active, i + 1, active, i, Count - i);
                    active[Count] = default;
                    GuidedCount--;
                    Finished++;
                }
                return true;
            }
            return false;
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
            if (GuidedCount != 0)
            {
                guidedTargets.Clear();
                for (int i = 0; i < bodyCount; i++)
                    guidedTargets[bodies[i].Id] = i;
            }
            m.Index = useGrid || GuidedCount != 0 ? Stopwatch.GetTimestamp() - start : 0;
            EventCount=0;
            Tick++;
            int kept=0;
            for(int i=0;i<Count;i++)
            {
                ref var shot=ref active[i];
                double progressSpeed = 0;
                double pathLimit = double.PositiveInfinity;
                double proximity = 0;
                if (shot.Guided is { } flight)
                {
                    long startGuidance = Stopwatch.GetTimestamp();
                    UpdateGuidance(ref shot, flight, bodies, bodyCount, ref m);
                    progressSpeed = math.length(shot.Velocity);
                    double remainingPath = Math.Max(0, (double)flight.Launch.Parameters.MaxPath - flight.Path);
                    pathLimit = remainingPath == 0 ? 0
                        : progressSpeed > 0 ? remainingPath / progressSpeed : double.PositiveInfinity;
                    proximity = flight.Launch.Parameters.ProximityRadius;
                    m.Guidance += Stopwatch.GetTimestamp() - startGuidance;
                }
                double exit=ContinuousContact.ArenaExit(shot.Position,shot.Velocity,ArenaRadius);
                double limit=Math.Min(ContinuousContact.Step, Math.Min(pathLimit, Math.Min(shot.Lifetime,exit)));
                var endpoint=shot.Position+shot.Velocity*limit;
                var min=math.min(shot.Position,endpoint) - proximity;
                var max=math.max(shot.Position,endpoint) + proximity;
                long filterStart=Stopwatch.GetTimestamp();
                int n=bodyCount;
                if(useGrid)
                {
                    n = proximity > 0 ? grid.QueryBounds(min, max, ref m.Raw)
                        : grid.Query(shot.Position, endpoint, ref m.Raw);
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
                bool nearestIsProximity = false;
                for(int j=0;j<exact;j++)
                {
                    int index=shortlist[j];
                    ref var b=ref bodies[index];
                    double t=protectOutsideEnemies && b.Side==ShipSide.Enemy
                        ? ContinuousContact.FirstInsideArena(shot,b,limit,ArenaRadius)
                        : ContinuousContact.First(shot,b,limit);
                    bool viaProximity = false;
                    if (proximity > 0 && b.IsOrientedBox && b.Side != shot.Side)
                    {
                        m.Exact++;
                        double near = OrientedBoxContact.First(shot, b, limit, proximity);
                        if (near < t)
                        {
                            t = near;
                            viaProximity = true;
                        }
                    }
                    if(double.IsPositiveInfinity(t)) continue;
                    if (t < time || t == time && (nearestIsProximity != viaProximity
                        ? !viaProximity : Before(shot, b, bodies[first], policy)))
                    {
                        first = index;
                        time = t;
                        nearestIsProximity = viaProximity;
                    }
                }
                m.Narrow+=Stopwatch.GetTimestamp()-narrowStart;
                EndReason reason;
                if(first>=0)
                {
                    reason = nearestIsProximity ? EndReason.Proximity
                        : BlocksShot(shot, bodies[first], policy) ? EndReason.Obstacle : EndReason.Hit;
                    if(reason==EndReason.Obstacle) m.Blocked++; else m.Hits++;
                }
                else
                {
                    time=limit;
                    if(shot.Lifetime<=limit) {reason=EndReason.Lifetime;m.Expired++;}
                    else if(pathLimit<=limit) {reason=EndReason.MaxPath;m.Expired++;}
                    else if(exit<=limit) {reason=EndReason.Boundary;m.Outside++;}
                    else
                    {
                        shot.Position=endpoint;
                        shot.Lifetime-=limit;
                        if (shot.Guided != null)
                            shot.Guided.Path += progressSpeed * limit;
                        if(kept!=i) active[kept]=shot;
                        kept++;
                        continue;
                    }
                }
                shot.Position+=shot.Velocity*time;
                shot.Lifetime-=time;
                if (shot.Guided != null)
                {
                    shot.Guided.Path += progressSpeed * time;
                    shot.Guided.End = reason;
                    GuidedCount--;
                }
                Events[EventCount++]=new FlightEnd {Shot=shot,Target=first<0?default:bodies[first].Id,
                    Reason=reason,Tick=Tick,Time=time,Normal=first>=0 && !nearestIsProximity && bodies[first].IsOrientedBox
                        ? OrientedBoxContact.Normal(shot.Position,bodies[first],time) : default};
            }
            Array.Clear(active, kept, Count - kept);
            Count=kept;
            Finished+=EventCount;
            Array.Sort(Events,0,EventCount);
            m.Total=Stopwatch.GetTimestamp()-start;
            m.Update=m.Total-m.Index-m.Broad-m.Narrow;
            Metrics=m;
        }

        internal int QueryBodyBounds(Body[] bodies, int count, double3 min, double3 max, List<int> result,
            ref long raw)
        {
            result.Clear();
            int candidates = useGrid ? grid.QueryBounds(min, max, ref raw) : count;
            if (!useGrid)
                raw += count;
            for (int i = 0; i < candidates; i++)
            {
                int index = useGrid ? grid.Candidates[i] : i;
                ref var body = ref bodies[index];
                if (math.all(body.Min <= max) && math.all(body.Max >= min))
                    result.Add(index);
            }
            return candidates;
        }

        private void UpdateGuidance(ref Projectile shot, GuidedFlight flight, Body[] bodies, int count, ref TickMetrics metrics)
        {
            if (!flight.Target.IsValid)
                return;
            if (!guidedTargets.TryGetValue(flight.Target, out int index) || bodies[index].Side == shot.Side ||
                !bodies[index].IsOrientedBox)
            {
                index = -1;
                if (!flight.ReacquireUsed)
                {
                    flight.ReacquireUsed = true;
                    metrics.ReacquireQueries++;
                    index = FindReplacement(shot, flight, bodies, count, ref metrics);
                }
                flight.Target = index < 0 ? default : bodies[index].Id;
            }
            if (index >= 0)
                flight.Steer(ref shot, bodies[index]);
        }

        private int FindReplacement(in Projectile shot, GuidedFlight flight, Body[] bodies, int count, ref TickMetrics metrics)
        {
            double range = flight.Launch.LaunchRange;
            double cone = Math.Cos(math.radians((double)flight.Launch.Parameters.ReacquireAngle));
            int candidates = useGrid ? grid.QueryBounds(shot.Position - range, shot.Position + range, ref metrics.Raw) : count;
            metrics.Candidates += candidates;
            if (!useGrid)
                metrics.Raw += count;
            double closest = range * range;
            int first = -1;
            for (int i = 0; i < candidates; i++)
            {
                int index = useGrid ? grid.Candidates[i] : i;
                ref var body = ref bodies[index];
                if (body.Side == shot.Side || !body.IsOrientedBox)
                    continue;
                var offset = body.Start - shot.Position;
                double squared = math.lengthsq(offset);
                if (squared > closest || math.dot(flight.Direction, offset) < (cone - 1e-14) * Math.Sqrt(squared) ||
                    squared == closest && first >= 0 && body.Id.Value >= bodies[first].Id.Value)
                    continue;
                closest = squared;
                first = index;
            }
            return first;
        }

        static bool Before(in Projectile shot,in Body a,in Body b,ContactPolicy policy)
        {
            if (shot.Ordinary != null || shot.IsGuided)
            {
                bool aBlocks=BlocksShot(shot,a,policy), bBlocks=BlocksShot(shot,b,policy);
                if (aBlocks!=bBlocks) return aBlocks;
                return a.Id.Value<b.Id.Value;
            }
            return a.IsBox!=b.IsBox?a.IsBox:a.Id.Value<b.Id.Value;
        }

        private static bool SkipsAlly(in Projectile shot, in Body body, ContactPolicy policy)
            => SkipsAlly(shot.Side, shot.Origin, body, policy);

        internal static bool CanContactP3(in Projectile shot, in Body body) =>
            shot.Source != body.Id && !SkipsAlly(shot, body, ContactPolicy.Ordinary);

        internal static bool CanDamageP3Direct(in Projectile shot, in Body body) =>
            CanContactP3(shot, body) && !BlocksShot(shot, body, ContactPolicy.Ordinary);

        private static bool SkipsAlly(ShipSide side, ShotOrigin origin, in Body body, ContactPolicy policy)
        {
            if (body.IsBox || body.Side != side)
                return false;
            return policy == ContactPolicy.EnemiesOnly
                || (policy == ContactPolicy.Ordinary && origin != ShotOrigin.Manual
                    && (origin != ShotOrigin.Automatic || body.ShipClass == ShipContactClass.Small));
        }

        private static bool BlocksShot(in Projectile shot, in Body body, ContactPolicy policy)
            => BlocksShot(shot.Side, shot.Origin, body, policy);

        private static bool BlocksShot(ShipSide side, ShotOrigin origin, in Body body, ContactPolicy policy)
            => (body.IsBox && (!body.IsArmedBase || side == body.Side)) || (policy == ContactPolicy.Ordinary && origin == ShotOrigin.Automatic
                && body.Side == side && body.ShipClass == ShipContactClass.Large);

        internal (InstanceId Target, double3 End, double3 Normal, bool Blocked) TraceDirectRay(
            Body[] bodies, int count, InstanceId source, ShipSide side, ShotOrigin origin,
            double3 start, double3 direction, double range, Predicate<InstanceId> living,
            ref long candidateCount, ref long exactCount, bool snapshotScan = false)
        {
            var end = start + direction * range;
            double distance = double.PositiveInfinity;
            int nearest = -1;
            bool blocked = false;
            long raw = 0;
            // Very long segments use the bounded index scan to avoid crossing unoccupied space cell by cell.
            bool indexed = useGrid && !snapshotScan;
            int candidates = !indexed ? count : range <= 128 * 4096
                ? grid.Query(start, end, ref raw) : grid.QueryBounds(math.min(start, end), math.max(start, end), ref raw);
            candidateCount += candidates;
            for (int i = 0; i < candidates; i++)
            {
                int index = indexed ? grid.Candidates[i] : i;
                ref readonly var body = ref bodies[index];
                if (!body.IsOrientedBox || body.Id == source || !living(body.Id) ||
                    SkipsAlly(side, origin, body, ContactPolicy.Ordinary))
                    continue;
                exactCount++;
                double hit = OrientedBoxContact.RayAtEnd(start, direction, range, body);
                if (double.IsPositiveInfinity(hit) || hit > distance)
                    continue;
                bool obstacle = BlocksShot(side, origin, body, ContactPolicy.Ordinary);
                if (hit == distance && (obstacle != blocked ? !obstacle : body.Id.Value > bodies[nearest].Id.Value))
                    continue;
                nearest = index;
                distance = hit;
                blocked = obstacle;
            }
            if (nearest < 0)
                return (default, end, default, false);
            end = start + direction * distance;
            return (bodies[nearest].Id, end, OrientedBoxContact.Normal(end, bodies[nearest], ContinuousContact.Step), blocked);
        }
    }
}
