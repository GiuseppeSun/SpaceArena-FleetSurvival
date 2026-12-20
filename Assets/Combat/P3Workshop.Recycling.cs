using System;
using System.Linq;

namespace FleetSurvival.Combat
{
    internal sealed partial class P3Workshop
    {
        internal bool Upgrade(long id)
        {
            if (!items.TryGetValue(id, out var part) || !part.Module || !Free(id)) return false;
            decimal cost = Price(recipes[part.Model].Upgrade, 2, part.Level);
            if (cost > decimal.MaxValue - part.Invested || !Pay(cost)) return false;
            items[id] = part with { Level = part.Level + 1, Invested = part.Invested + cost };
            return true;
        }

        internal StockPart Merge(params long[] ids)
        {
            if (Ended || ids == null || ids.Length != 3 || ids.Distinct().Count() != 3 ||
                sequence == long.MaxValue || ids.Any(id => !items.ContainsKey(id) || !Free(id))) return null;
            var parts = ids.Select(id => items[id]).ToArray();
            var first = parts[0];
            if (!first.Module || first.Rarity >= 4 ||
                parts.Any(p => p.Model != first.Model || p.Rarity != first.Rarity)) return null;
            // Keep the paid material basis across merges, independent of combat quality.
            decimal materials, investment;
            try
            {
                materials = parts.Sum(p => p.Cost);
                investment = parts.Sum(p => p.Invested);
            }
            catch (OverflowException) { return null; }
            var merged = first with { Id = ++sequence, Rarity = first.Rarity + 1,
                Level = parts.Max(p => p.Level), Invested = investment, Cost = materials };
            foreach (long id in ids) items.Remove(id);
            items.Add(merged.Id, merged);
            return merged;
        }

        internal bool Recycle(long id)
        {
            if (!items.TryGetValue(id, out var part) || !Free(id)) return false;
            decimal refund = decimal.Floor(part.Cost / 2) + decimal.Floor(part.Invested / 2);
            return Credit(refund) && items.Remove(id);
        }
    }
}
