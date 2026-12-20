using System;
using System.Collections.Generic;
using System.Linq;

namespace FleetSurvival.Combat
{
    internal enum P3RunPhase { Preparation, Battle, VictoryChoice, Finished }

    internal sealed class P3WaveRun
    {
        private readonly P3Workshop workshop;
        private readonly Queue<P3WaveEntry> waiting = new();
        private readonly HashSet<int> active = new();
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
            if (Phase != P3RunPhase.Preparation || plan == null || plan.Entries.Count == 0 ||
                plan.Number != CompletedWaves + 1 || (Endless && plan.Final) ||
                plan.Entries.Any(e => e.Id <= 0 || e.Design?.Rating == null) ||
                plan.Entries.Select(e => e.Id).Distinct().Count() != plan.Entries.Count)
                return false;
            if (!workshop.Call(plan.Number, plan.Entries.ToDictionary(e => (long)e.Id, e => e.Design.Rating),
                    plan.Budget)) return false;
            Plan = plan;
            foreach (var e in plan.Entries) waiting.Enqueue(e);
            Phase = P3RunPhase.Battle;
            return true;
        }

        internal int Release(int limit, int threshold, bool paused, Func<P3WaveEntry, bool> spawn)
        {
            if (Phase != P3RunPhase.Battle || workshop.Ended || paused ||
                limit <= 0 || (Active > 0 && Active > threshold)) return 0;
            int launched = 0;
            while (waiting.Count > 0 && Active < limit)
            {
                var e = waiting.Peek();
                if (!spawn(e)) break;
                active.Add(e.Id);
                waiting.Dequeue();
                launched++;
            }
            return launched;
        }

        internal bool Kill(int id)
        {
            if (Phase != P3RunPhase.Battle || !active.Contains(id) || !workshop.Kill(id)) return false;
            DestroyedBr += Plan.Entries.First(e => e.Id == id).Design.Rating.Units;
            active.Remove(id);
            return true;
        }

        internal bool CloseStep()
        {
            if (Phase == P3RunPhase.Finished) return false;
            if (workshop.Ended)
            {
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
            Defeated |= workshop.Ended;
            Phase = P3RunPhase.Finished;
            workshop.CloseRun();
        }
    }
}
