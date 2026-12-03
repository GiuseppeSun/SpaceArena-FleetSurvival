using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace FleetSurvival.Ballistics
{
    internal sealed class TrajectoryGrid
    {
        private const long MaxIndexedCellsPerBody = 512;
        readonly Dictionary<int3,int> heads = new();
        int[] stamp, candidates, largeBodies;
        int[] next, bodyIndex;
        int entries, generation, largeCount;
        int3 minIndexedCell, maxIndexedCell;
        readonly int size;

        public TrajectoryGrid(int size,int capacity)
        {
            if (size<=0) throw new ArgumentOutOfRangeException(nameof(size));
            this.size=size;
            candidates=new int[capacity];
            stamp=new int[capacity];
            largeBodies=new int[capacity];
            next=new int[capacity*16];
            bodyIndex=new int[next.Length];
        }

        int3 Cell(double3 point) => (int3)math.floor(point/size);
        public long BufferBytes => 4L*(next.Length+bodyIndex.Length+candidates.Length+stamp.Length+largeBodies.Length);
        public void Build(Body[] bodies,int count)
        {
            if (count > candidates.Length)
            {
                int capacity = Math.Max(count, checked(candidates.Length * 2));
                Array.Resize(ref candidates, capacity);
                Array.Resize(ref stamp, capacity);
                Array.Resize(ref largeBodies, capacity);
            }
            heads.Clear();
            entries=0;
            largeCount=0;
            minIndexedCell = new int3(int.MaxValue);
            maxIndexedCell = new int3(int.MinValue);
            for (int i=0;i<count;i++)
            {
                int3 lo=Cell(bodies[i].Min), hi=Cell(bodies[i].Max);
                var extent = (double3)hi - lo + 1;
                // Large swept bounds cost more to fill than to test directly on each query.
                if (bodies[i].IsArmedBase || extent.x * extent.y * extent.z > MaxIndexedCellsPerBody)
                {
                    largeBodies[largeCount++]=i;
                    continue;
                }
                minIndexedCell = math.min(minIndexedCell, lo);
                maxIndexedCell = math.max(maxIndexedCell, hi);
                for (int x=lo.x;x<=hi.x;x++)
                for (int y=lo.y;y<=hi.y;y++)
                for (int z=lo.z;z<=hi.z;z++)
                {
                    var cell=new int3(x,y,z);
                    heads.TryGetValue(cell,out int head);
                    if (entries==next.Length)
                    {
                        Array.Resize(ref next,checked(entries*2));
                        Array.Resize(ref bodyIndex,next.Length);
                    }
                    next[entries]=head;
                    bodyIndex[entries]=i;
                    heads[cell]=++entries;
                }
            }
        }

        public int[] Candidates => candidates;
        public int Query(double3 start,double3 end,ref long raw)
        {
            int count = BeginQuery(ref raw);
            var cell=Cell(start);
            double3 delta=end-start;
            int3 step=(int3)math.sign(delta);
            double3 crossing=default, stride=default;
            int stationaryPlanes=0, startPlanes=0;
            for (int k=0;k<3;k++)
            {
                bool onPlane=start[k]==cell[k]*(double)size;
                if (onPlane)
                {
                    startPlanes|=1<<k;
                    if (step[k]==0) stationaryPlanes|=1<<k;
                }
                if (step[k]==0) { crossing[k]=stride[k]=double.PositiveInfinity; continue; }
                double plane=(cell[k]+(step[k]>0?1:0))*(double)size;
                crossing[k]=(plane-start[k])/delta[k];
                stride[k]=size/Math.Abs(delta[k]);
            }
            VisitPlanes(cell,startPlanes,ref count,ref raw);
            while (true)
            {
                double t=math.cmin(crossing);
                if (t>1) break;
                int mask=0;
                for (int k=0;k<3;k++) if (crossing[k]==t) mask|=1<<k;
                for (int subset=mask;subset>0;subset=(subset-1)&mask)
                {
                    var neighbor=cell;
                    for (int k=0;k<3;k++) if ((subset&(1<<k))!=0) neighbor[k]+=step[k];
                    VisitPlanes(neighbor,stationaryPlanes,ref count,ref raw);
                }
                for (int k=0;k<3;k++) if ((mask&(1<<k))!=0)
                {
                    cell[k]+=step[k];
                    crossing[k]+=stride[k];
                }
            }
            // Include the closed endpoint even if repeated additions rounded past t=1.
            var last=Cell(end);
            int planes=0;
            for(int k=0;k<3;k++) if(end[k]==last[k]*(double)size) planes|=1<<k;
            VisitPlanes(last,planes,ref count,ref raw);
            return count;
        }

        internal int QueryBounds(double3 min, double3 max, ref long raw)
        {
            int count = BeginQuery(ref raw);
            var lo = math.max(math.floor(min / size), minIndexedCell);
            var hi = math.min(math.floor(max / size), maxIndexedCell);
            if (math.any(lo > hi))
                return count;

            var span = hi - lo + 1;
            if (span.x * span.y * span.z > heads.Count)
            {
                foreach (var cell in heads)
                    if (math.all(cell.Key >= lo) && math.all(cell.Key <= hi))
                        Collect(cell.Value, ref count, ref raw);
                return count;
            }

            var first = (int3)lo;
            var last = (int3)hi;
            for (int x = first.x; x <= last.x; x++)
            for (int y = first.y; y <= last.y; y++)
            for (int z = first.z; z <= last.z; z++)
                if (heads.TryGetValue(new int3(x, y, z), out int head))
                    Collect(head, ref count, ref raw);

            return count;
        }

        private int BeginQuery(ref long raw)
        {
            if (generation == int.MaxValue)
            {
                Array.Clear(stamp, 0, stamp.Length);
                generation = 0;
            }
            generation++;
            Array.Copy(largeBodies, candidates, largeCount);
            raw += largeCount;
            return largeCount;
        }

        private void Collect(int item, ref int count, ref long raw)
        {
            for (; item != 0; item = next[item - 1])
            {
                raw++;
                int i = bodyIndex[item - 1];
                if (stamp[i] == generation)
                    continue;
                stamp[i] = generation;
                candidates[count++] = i;
            }
        }

        void VisitPlanes(int3 cell,int mask,ref int count,ref long raw)
        {
            int subset=mask;
            while(true)
            {
                var key=cell;
                for(int k=0;k<3;k++) if((subset&(1<<k))!=0) key[k]--;
                if(heads.TryGetValue(key,out int item))
                    Collect(item, ref count, ref raw);
                if(subset==0) break;
                subset=(subset-1)&mask;
            }
        }
    }
}
