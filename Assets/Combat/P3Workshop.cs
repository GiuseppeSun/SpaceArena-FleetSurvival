using System.Runtime.Serialization;
using System;
using System.Collections.Generic;
using System.Linq;

namespace FleetSurvival.Combat
{
    [DataContract]
    internal sealed record StockPart(
        [property: DataMember] long Id,
        [property: DataMember] string Model,
        [property: DataMember] decimal Cost,
        [property: DataMember] bool Module,
        [property: DataMember] int Rarity = 0,
        [property: DataMember] int Level = 0,
        [property: DataMember] decimal Invested = 0);

    // Guns use Mount and Barrel. Modules use grid coordinates and quarter turns.
    [DataContract]
    internal sealed record Fit(
        [property: DataMember] long Item,
        [property: DataMember] int Mount = -1,
        [property: DataMember] int Barrel = 0,
        [property: DataMember] int X = 0,
        [property: DataMember] int Y = 0,
        [property: DataMember] int Rotation = 0);
    internal sealed record Plan(long Id, int Hull, IReadOnlyList<Fit> Parts, int Desired = 0,
        int Priority = 0, long Revision = 0);
    internal sealed record HullOffer(int Price, int Seconds, int SecondLine);

    internal sealed partial class P3Workshop
    {
        internal static readonly IReadOnlyList<HullOffer> Offers = Array.AsReadOnly(new HullOffer[]
        {
            new(500, 10, 5000), new(2000, 25, 15000), new(7500, 60, 40000),
            new(25000, 120, 100000), new(75000, 240, 250000),
            new(200000, 480, 600000), new(500000, 900, 1500000)
        });

        private readonly int[] rights = { 1, 0, 0, 0, 0, 0, 0 };
        private readonly Dictionary<long, Plan> plans = new();
        private readonly Dictionary<long, StockPart> items = new();
        private readonly Dictionary<long, long> live = new();
        private readonly List<Line> lines = new();
        private long sequence;
        internal decimal Balance { get; private set; } = 1000;
        internal decimal Spent { get; private set; }
        internal decimal Earned { get; private set; }
        internal bool Active { get; private set; }
        internal bool Ended { get; private set; }
        internal IEnumerable<Plan> Plans => plans.Values.OrderBy(p => p.Id);
        internal IEnumerable<StockPart> Stock => items.Values.Where(i => Free(i.Id)).OrderBy(i => i.Id);
        internal StockPart Part(long id) => items[id];
        internal int Rights(int hull) => rights[hull];
        internal long Assigned(long ship) => live.TryGetValue(ship, out var id) ? id : 0;
        internal int LiveCount => live.Count;
        internal bool Current(Plan p) => p != null && plans.TryGetValue(p.Id, out var stored) && ReferenceEquals(stored, p);
        internal IEnumerable<StockPart> Inventory => items.Values.OrderBy(i => i.Id);
        internal Recipe RecipeFor(string model) => recipes.TryGetValue(model, out var r) ? r : null;
        internal decimal UpgradeQuote(StockPart part) => Price(recipes[part.Model].Upgrade, 2, part.Level);
        internal static decimal Refund(StockPart part) => decimal.Floor(part.Cost / 2) + decimal.Floor(part.Invested / 2);
        internal double LineSpeed => 1 + industryBonus + .5 * SpeedLevel;
        internal double RequiredWork(Plan plan, double ratio) => Math.Max(.02 * LineSpeed, Offers[plan.Hull].Seconds * ratio);
        internal Action StationChanged;
        internal long[] StationSlots = Array.Empty<long>();
        internal bool Free(long id) => Array.IndexOf(StationSlots, id) < 0 && !plans.Values.Any(p => p.Parts.Any(f => f.Item == id));

        internal sealed class Line
        {
            internal readonly int Hull;
            internal long Order;
            internal double Work;
            internal bool Ready, Paused;
            internal Line(int hull) => Hull = hull;
        }

        internal P3Workshop(string starter, long wasp, decimal baseHull = 1000000)
        {
            if (baseHull <= 0 || baseHull > decimal.MaxValue / 100 || wasp <= 0 || string.IsNullOrWhiteSpace(starter)) throw new ArgumentException();
            BaseHull = baseHull;
            for (int h = 0; h < rights.Length; h++) lines.Add(new Line(h));
            known.Add(starter);
            var gun = new StockPart(++sequence, starter, 0, false);
            items.Add(gun.Id, gun);
            var first = new Plan(++sequence, 0, Array.AsReadOnly(new[] { new Fit(gun.Id, 0) }), 1);
            plans.Add(first.Id, first);
            live.Add(wasp, first.Id);
        }

        private bool Pay(decimal cost)
        {
            if (Ended || cost <= 0 || cost > Balance || cost > decimal.MaxValue - Spent) return false;
            Balance -= cost;
            Spent += cost;
            return true;
        }

        internal bool BuyRight(int hull)
        {
            if ((uint)hull >= rights.Length || rights[hull] == int.MaxValue || !Pay(Offers[hull].Price)) return false;
            rights[hull]++;
            return true;
        }

        internal Plan Create(int hull)
        {
            if (Ended || (uint)hull >= rights.Length || sequence == long.MaxValue) return null;
            var plan = new Plan(++sequence, hull, Array.Empty<Fit>());
            return plans[plan.Id] = plan;
        }

        internal Plan Schedule(Plan plan, int desired, int priority = 0)
        {
            if (Ended || !Current(plan) || desired < 0 || priority < -1 || priority > 1) return null;
            long other = plans.Values.Where(p => p.Hull == plan.Hull && p.Id != plan.Id).Sum(p => (long)p.Desired);
            if (other + desired > rights[plan.Hull]) return null;
            return plans[plan.Id] = plan with { Desired = desired, Priority = priority };
        }

        internal Plan Copy(Plan source, out List<Fit> missing)
        {
            missing = new List<Fit>();
            if (!Current(source) || Ended || Active) return null;
            var available = Stock.ToList();
            var parts = new List<Fit>();
            foreach (var fit in source.Parts)
            {
                var old = items[fit.Item];
                var match = available.Find(i => i.Model == old.Model && i.Rarity == old.Rarity && i.Level == old.Level);
                if (match == null) missing.Add(fit);
                else
                {
                    parts.Add(fit with { Item = match.Id });
                    available.Remove(match);
                }
            }
            var copy = Create(source.Hull);
            if (copy == null) return null;
            return plans[copy.Id] = copy with { Parts = parts.AsReadOnly() };
        }

        internal bool Delete(Plan p) => !Ended && !Active && Current(p) && p.Desired == 0 &&
            !live.ContainsValue(p.Id) && !lines.Any(l => l.Order == p.Id) && plans.Remove(p.Id);

        internal bool Lost(long ship) => live.Remove(ship);

        internal bool PauseLine(int index, bool paused)
        {
            if (Ended || (uint)index >= lines.Count) return false;
            lines[index].Paused = paused;
            return true;
        }
    }
}
