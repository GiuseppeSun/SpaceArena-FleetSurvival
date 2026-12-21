using System;
using System.Collections.Generic;
using System.Linq;

namespace FleetSurvival.Combat
{
    internal sealed partial class P3Workshop
    {
        internal IReadOnlyList<Line> Lines => lines.AsReadOnly();
        internal int SpeedLevel { get; private set; }
        internal int Occupied(long id) => live.Values.Count(x => x == id) + lines.Count(l => l.Order == id);

        private static decimal Price(decimal first, decimal factor, int level)
        {
            for (int i = 0; i < level; i++)
            {
                if (first > decimal.MaxValue / factor) return 0;
                first *= factor;
            }
            return decimal.Round(first, 0, MidpointRounding.AwayFromZero);
        }

        internal bool BuyLine(int hull)
        {
            if ((uint)hull >= rights.Length || !Pay(Price(Offers[hull].SecondLine, 1.5m,
                    lines.Count(l => l.Hull == hull) - 1))) return false;
            lines.Add(new Line(hull));
            return true;
        }

        internal decimal SpeedPrice => Price(10000, 2, SpeedLevel);
        internal decimal LinePrice(int hull) => Price(Offers[hull].SecondLine, 1.5m, lines.Count(l => l.Hull == hull) - 1);
        internal bool Accelerate()
        {
            if (!Pay(Price(10000, 2, SpeedLevel))) return false;
            SpeedLevel++;
            return true;
        }

        private Plan NextOrder(int hull)
        {
            var candidates = plans.Values.Where(p => p.Hull == hull)
                .Select(p => (Plan: p, Count: Occupied(p.Id))).ToList();
            if (candidates.Sum(c => c.Count) >= rights[hull]) return null;
            return candidates.Where(c => c.Count < c.Plan.Desired)
                .OrderByDescending(c => c.Plan.Priority)
                .ThenBy(c => (decimal)c.Count / c.Plan.Desired)
                .ThenBy(c => c.Plan.Id).Select(c => c.Plan).FirstOrDefault();
        }

        internal void Advance(double seconds, int capacity, Func<Plan, double> ratingRatio, Func<Plan, long> launch)
        {
            if (Ended || !double.IsFinite(seconds) || seconds <= 0 || capacity < 0) return;
            double speed = LineSpeed;
            foreach (var line in lines)
            {
                if (line.Paused) continue;
                var plan = line.Order == 0 ? NextOrder(line.Hull) : plans[line.Order];
                if (plan == null) continue;
                double ratio = ratingRatio(plan);
                double required = RequiredWork(plan, ratio);
                if (!double.IsFinite(required) || ratio <= 0) continue;
                line.Order = plan.Id;
                if (line.Work < required) line.Work = Math.Min(required, line.Work + seconds * speed);
                line.Ready = line.Work >= required;
                if (!line.Ready || live.Count >= capacity) continue;
                long ship = launch(plan);
                if (ship <= 0 || live.ContainsKey(ship)) continue;
                live.Add(ship, plan.Id);
                line.Order = 0;
                line.Work = 0;
                line.Ready = false;
            }
        }

        internal bool Retire(long ship, Func<long, bool> remove)
        {
            if (Active || Ended || !live.TryGetValue(ship, out long id) || !remove(ship)) return false;
            live.Remove(ship);
            var p = plans[id];
            Schedule(p, Math.Max(0, p.Desired - 1), p.Priority);
            return true;
        }
    }
}
