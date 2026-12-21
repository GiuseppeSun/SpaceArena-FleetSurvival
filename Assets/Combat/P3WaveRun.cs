using System;
using System.Collections.Generic;
using System.Linq;

namespace FleetSurvival.Combat
{
    internal enum P3RunPhase { Preparation, Battle, VictoryChoice, Finished }

    internal sealed partial class P3WaveRun
    {
        private readonly P3Workshop workshop;
        private readonly Queue<P3WaveEntry> waiting = new();
        private readonly Dictionary<int, P3WaveEntry> active = new();
        internal P3WavePlan Plan { get; private set; }
        internal P3RunPhase Phase { get; private set; }
        internal int CompletedWaves { get; private set; }
        internal int EndlessWaves { get; private set; }
        internal decimal DestroyedBr { get; private set; }
        internal bool Won { get; private set; }
        internal bool Endless { get; private set; }
        internal bool Defeated { get; private set; }
        internal int Pending => waiting.Count;
        internal int Active => active.Count;

        internal P3WaveRun(P3Workshop workshop) => this.workshop = workshop;

        internal bool Call(P3WavePlan plan)
        {
            if (Phase != P3RunPhase.Preparation || plan?.Entries == null || plan.Entries.Count == 0 ||
                plan.Unspent < 0 || plan.Unspent > plan.Budget ||
                plan.Number != CompletedWaves + 1 || (Endless && plan.Final) ||
                plan.Entries.Any(e => e == null || e.Id <= 0 || e.Design?.Rating == null || (uint)e.Direction >= 4) ||
                plan.Entries.Select(e => e.Id).Distinct().Count() != plan.Entries.Count)
                return false;
            decimal remaining = plan.Budget;
            var entries = plan.Entries.ToArray();
            foreach (var e in entries)
            {
                if (e.Design.Rating.Units > remaining) return false;
                remaining -= e.Design.Rating.Units;
            }
            if (remaining != plan.Unspent || !workshop.Call(plan.Number,
                    entries.ToDictionary(e => (long)e.Id, e => e.Design.Rating), plan.Budget)) return false;
            Plan = plan with { Entries = Array.AsReadOnly(entries) };
            foreach (var e in entries) waiting.Enqueue(e);
            Phase = P3RunPhase.Battle;
            return true;
        }

        internal int Release(int limit, int threshold, bool paused, Func<P3WaveEntry, bool> spawn)
        {
            if (Phase != P3RunPhase.Battle || workshop.Ended || paused ||
                limit <= 0 || (Active > 0 && Active > threshold)) return 0;
            int launched = 0;
            int attempts = waiting.Count;
            while (attempts-- > 0 && Active < limit)
            {
                var e = waiting.Peek();
                if (!spawn(e))
                {
                    waiting.Enqueue(waiting.Dequeue());
                    continue;
                }
                active.Add(e.Id, e);
                waiting.Dequeue();
                launched++;
            }
            return launched;
        }

        internal bool Kill(int id)
        {
            if (Phase != P3RunPhase.Battle || !active.TryGetValue(id, out var enemy) ||
                enemy.Design.Rating.Units > decimal.MaxValue - DestroyedBr || !workshop.Kill(id)) return false;
            DestroyedBr += enemy.Design.Rating.Units;
            active.Remove(id);
            return true;
        }

        internal bool CloseStep()
        {
            if (Phase == P3RunPhase.Finished) return false;
            if (workshop.Ended)
            {
                workshop.CloseRun();
                Defeated = true;
                Phase = P3RunPhase.Finished;
                return false;
            }
            if (Phase != P3RunPhase.Battle || Active + Pending != 0 || !workshop.Complete()) return false;
            CompletedWaves++;
            if (Endless) EndlessWaves++;
            if (Plan.Final)
            {
                Won = true;
                Phase = P3RunPhase.VictoryChoice;
            }
            else Phase = P3RunPhase.Preparation;
            return true;
        }

        internal bool ContinueEndless()
        {
            if (Phase != P3RunPhase.VictoryChoice || workshop.Ended) return false;
            Endless = true;
            Phase = P3RunPhase.Preparation;
            return true;
        }

        internal void End()
        {
            if (Phase == P3RunPhase.Finished) return;
            Defeated |= workshop.Ended;
            Phase = P3RunPhase.Finished;
            workshop.CloseRun();
        }
    }
}
