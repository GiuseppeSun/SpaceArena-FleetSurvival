using System;
using System.Collections.Generic;
using System.Linq;

namespace FleetSurvival.Combat
{
    internal sealed partial class P3Workshop
    {
        private readonly Dictionary<long, FrozenRating> pending = new();
        private readonly int[] levels = new int[5];
        private static readonly int[] InitialCosts = { 50000, 35000, 25000, 30000, 20000 };
        private static readonly decimal[] Gains = { .20m, .20m, .10m, .15m, .20m };
        private decimal completion;
        private long wave;
        internal decimal BaseHull { get; }
        internal decimal MaxHull => BaseHull * Multiplier(0);
        internal decimal Damage { get; private set; }
        internal decimal Multiplier(int stat) => 1 + levels[stat] * Gains[stat];

        internal decimal StationPrice(int stat) => Price(InitialCosts[stat], 1.5m, levels[stat]);
        internal bool Improve(int stat)
        {
            if ((uint)stat >= levels.Length || !Pay(Price(InitialCosts[stat], 1.5m, levels[stat]))) return false;
            if (stat == 0) Damage += BaseHull * Gains[0];
            levels[stat]++;
            StationChanged?.Invoke();
            return true;
        }

        internal void HitBase(decimal hp)
        {
            if (Ended || hp <= 0) return;
            decimal max = MaxHull;
            Damage += Math.Min(hp, max - Damage);
            if (Damage >= max) Ended = true;
        }

        internal bool Repair(decimal hp)
        {
            decimal restored = Math.Min(Damage, hp);
            if (Active || restored <= 0 || !Pay(decimal.Ceiling(restored / 2000))) return false;
            Damage -= restored;
            StationChanged?.Invoke();
            return true;
        }

        private bool Credit(decimal amount)
        {
            if (Ended || amount < 0 || amount > decimal.MaxValue - Earned ||
                amount > decimal.MaxValue - Balance) return false;
            Earned += amount;
            Balance += amount;
            return true;
        }

        internal bool Call(long number, IReadOnlyDictionary<long, FrozenRating> manifest, decimal budget)
        {
            if (Ended || Active || number <= wave || manifest == null || manifest.Count == 0 ||
                manifest.Any(e => e.Key <= 0 || e.Value == null)) return false;
            try { completion = FrozenRating.Settle(budget, manifest.Values).completion; }
            catch (Exception ex) when (ex is ArithmeticException or InvalidOperationException or ArgumentException)
            { return false; }
            foreach (var enemy in manifest) pending.Add(enemy.Key, enemy.Value);
            wave = number;
            Active = true;
            return true;
        }

        internal bool Kill(long id)
        {
            if (!pending.TryGetValue(id, out var rating) || !Credit(rating.Units)) return false;
            pending.Remove(id);
            return true;
        }

        private bool startApplied;
        private double industryBonus;

        internal bool ApplyStartBonus(int economy, int industry)
        {
            if (startApplied || wave != 0 || economy < 0 || industry < 0 || !Credit(100m * economy))
                return false;
            industryBonus = .1 * industry;
            startApplied = true;
            return true;
        }

        internal void CloseRun()
        {
            Ended = true;
            Active = false;
            pending.Clear();
        }

        internal bool Complete()
        {
            if (!Active || pending.Count != 0 || !Credit(completion)) return false;
            Active = false;
            return true;
        }
    }
}
