using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace FleetSurvival.Combat
{
    internal sealed partial class P3Workshop
    {
        [DataContract]
        internal sealed class OrderData
        {
            [DataMember] internal int Hull;
            [DataMember] internal long Order;
            [DataMember] internal double Work;
            [DataMember] internal bool Ready, Paused;
        }

        [DataContract]
        internal sealed class PlanData
        {
            [DataMember] internal long Id, Revision;
            [DataMember] internal int Hull, Desired, Priority;
            [DataMember] internal Fit[] Parts;
        }

        [DataContract]
        internal sealed class YardData
        {
            [DataMember] internal decimal BaseHull, Damage, Balance, Spent, Earned;
            [DataMember] internal int[] Rights, Levels;
            [DataMember] internal int Speed;
            [DataMember] internal long Sequence;
            [DataMember] internal bool Started;
            [DataMember] internal double Industry;
            [DataMember] internal Recipe[] Recipes;
            [DataMember] internal string[] Known;
            [DataMember] internal long[] Rewards;
            [DataMember] internal StockPart[] Items;
            [DataMember] internal PlanData[] Plans;
            [DataMember] internal OrderData[] Lines;
            [DataMember] internal Dictionary<long, long> Live;
        }

        internal YardData CaptureYard() => new()
        {
            BaseHull = BaseHull, Damage = Damage, Balance = Balance, Spent = Spent, Earned = Earned,
            Rights = rights.ToArray(), Levels = levels.ToArray(), Speed = SpeedLevel, Sequence = sequence,
            Started = startApplied, Industry = industryBonus, Recipes = recipes.Values.ToArray(),
            Known = known.ToArray(), Rewards = rewards.ToArray(), Items = items.Values.ToArray(),
            Plans = Plans.Select(p => new PlanData { Id = p.Id, Revision = p.Revision, Hull = p.Hull,
                Desired = p.Desired, Priority = p.Priority, Parts = p.Parts.ToArray() }).ToArray(),
            Lines = lines.Select(l => new OrderData { Hull = l.Hull, Order = l.Order, Work = l.Work,
                Ready = l.Ready, Paused = l.Paused }).ToArray(),
            Live = new Dictionary<long, long>(live)
        };

        internal P3Workshop(YardData data, int completed)
        {
            void Check(bool ok)
            {
                if (!ok) throw new SerializationException("Invalid workshop snapshot");
            }

            Check(data != null && data.BaseHull > 0 && data.BaseHull <= decimal.MaxValue / 100 &&
                data.Rights?.Length == rights.Length && data.Levels?.Length == levels.Length &&
                data.Rights.All(x => x >= 0) && data.Levels.All(x => (uint)x <= 200) &&
                data.Balance >= 0 && data.Earned >= 0 && data.Spent >= 0 &&
                data.Balance == 1000m - data.Spent + data.Earned && data.Sequence >= 2 &&
                data.Industry >= 0 && data.Industry <= .5 && (uint)data.Speed <= 100 &&
                data.Recipes != null && data.Known != null && data.Rewards != null && data.Items != null &&
                data.Plans != null && data.Lines?.Length >= rights.Length && data.Live != null);
            data.Rights.CopyTo(rights, 0);
            data.Levels.CopyTo(levels, 0);
            BaseHull = data.BaseHull;
            Check(data.Damage >= 0 && data.Damage < MaxHull);
            Damage = data.Damage;
            Balance = data.Balance;
            Earned = data.Earned;
            Spent = data.Spent;
            sequence = data.Sequence;
            SpeedLevel = data.Speed;
            startApplied = data.Started;
            industryBonus = data.Industry;
            wave = completed;
            foreach (var r in data.Recipes) Check(Register(r));
            foreach (var name in data.Known) Check(!string.IsNullOrWhiteSpace(name) && known.Add(name));
            foreach (var id in data.Rewards) Check(id > 0 && rewards.Add(id));
            foreach (var i in data.Items)
            {
                Check(i != null && i.Id > 0 && i.Id <= sequence && !items.ContainsKey(i.Id) &&
                    !string.IsNullOrWhiteSpace(i.Model) && i.Cost >= 0 && i.Invested >= 0 &&
                    (uint)i.Rarity <= 4 && i.Level >= 0);
                if (i.Id == 1)
                    Check(!i.Module && known.Contains(i.Model) && i.Cost == 0);
                else
                    Check(recipes.TryGetValue(i.Model, out var recipe) && recipe.Module == i.Module);
                Check(i.Module || i.Rarity == 0 && i.Level == 0 && i.Invested == 0);
                items.Add(i.Id, i);
            }
            var equipped = new HashSet<long>();
            foreach (var p in data.Plans)
            {
                Check(p != null && p.Id > 0 && p.Id <= sequence && !items.ContainsKey(p.Id) &&
                    !plans.ContainsKey(p.Id) && p.Revision >= 0 && (uint)p.Hull < rights.Length &&
                    p.Desired >= 0 && p.Priority >= -1 && p.Priority <= 1 && p.Parts != null);
                foreach (var fit in p.Parts)
                    Check(fit != null && items.ContainsKey(fit.Item) && equipped.Add(fit.Item) &&
                        (uint)fit.Rotation < 4 && fit.Barrel >= 0 && fit.Mount >= -1);
                plans.Add(p.Id, new Plan(p.Id, p.Hull, Array.AsReadOnly(p.Parts), p.Desired, p.Priority, p.Revision));
            }
            foreach (var pair in data.Live)
            {
                Check(pair.Key > 0 && plans.ContainsKey(pair.Value));
                live.Add(pair.Key, pair.Value);
            }
            foreach (var l in data.Lines)
            {
                Check(l != null && (uint)l.Hull < rights.Length && double.IsFinite(l.Work) && l.Work >= 0 &&
                    (lines.Count >= rights.Length || l.Hull == lines.Count) &&
                    (l.Order == 0 ? !l.Ready && l.Work == 0 :
                        plans.TryGetValue(l.Order, out var plan) && plan.Hull == l.Hull));
                lines.Add(new Line(l.Hull) { Order = l.Order, Work = l.Work, Ready = l.Ready, Paused = l.Paused });
            }
            for (int h = 0; h < rights.Length; h++)
            {
                var group = plans.Values.Where(p => p.Hull == h).ToArray();
                Check(group.Sum(p => (long)p.Desired) <= rights[h] &&
                    group.Sum(p => (long)Occupied(p.Id)) <= rights[h]);
            }
        }

        internal void RestoreKills(IEnumerable<long> killed)
        {
            foreach (long id in killed)
                if (!pending.Remove(id)) throw new SerializationException("Unknown casualty");
        }
    }
}
