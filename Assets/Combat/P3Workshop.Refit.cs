using System;
using System.Collections.Generic;
using System.Linq;

namespace FleetSurvival.Combat
{
    internal sealed partial class P3Workshop
    {
        internal bool Available(Plan plan, IReadOnlyList<Fit> draft)
        {
            if (!Current(plan) || draft == null) return false;
            var seen = new HashSet<long>();
            foreach (var fit in draft)
                if (fit == null || !seen.Add(fit.Item) || !items.ContainsKey(fit.Item) ||
                    (!Free(fit.Item) && !plan.Parts.Any(f => f.Item == fit.Item))) return false;
            return true;
        }

        internal Plan Confirm(Plan plan, IReadOnlyList<Fit> draft, Func<Plan, bool> validate)
        {
            if (Ended || Active || !Available(plan, draft) || plan.Revision == long.MaxValue) return null;
            var candidate = plan with { Parts = Array.AsReadOnly(draft.ToArray()), Revision = plan.Revision + 1 };
            if (!validate(candidate)) return null;
            return plans[plan.Id] = candidate;
        }

        internal bool Refit(long ship, Plan plan, Func<long, Plan, bool> apply)
        {
            if (Ended || Active || !Current(plan) || !live.TryGetValue(ship, out var previous) ||
                plans[previous].Hull != plan.Hull || !apply(ship, plan)) return false;
            live[ship] = plan.Id;
            return true;
        }

        // Greedy pass with stable tie breaking. Only the draft changes.
        internal List<Fit> Suggest(Plan plan, Func<StockPart, IEnumerable<Fit>> positions,
            Func<IReadOnlyList<Fit>, double> score)
        {
            if (!Current(plan)) return null;
            var draft = plan.Parts.ToList();
            double best = score(draft);
            foreach (var part in Stock)
            {
                List<Fit> winner = null;
                foreach (var fit in positions(part))
                {
                    var trial = new List<Fit>(draft);
                    if (fit.Mount >= 0)
                        trial.RemoveAll(f => f.Mount == fit.Mount && f.Barrel == fit.Barrel);
                    trial.Add(fit);
                    double value = score(trial);
                    if (double.IsFinite(value) && value > best)
                    {
                        winner = trial;
                        best = value;
                    }
                    // First legal anchor per orientation for ordinary modules.
                    if (part.Module && double.IsFinite(value)) break;
                }
                if (winner != null) draft = winner;
            }
            return draft;
        }
    }
}
