using System.Runtime.Serialization;
using System;
using System.Collections.Generic;
using System.Linq;

namespace FleetSurvival.Combat
{
    [DataContract]
    internal sealed record Recipe(
        [property: DataMember] string Model,
        [property: DataMember] bool Module,
        [property: DataMember] decimal Research,
        [property: DataMember] decimal Cost,
        [property: DataMember] string Parent = null,
        [property: DataMember] decimal Upgrade = 100);

    internal sealed partial class P3Workshop
    {
        private readonly Dictionary<string, Recipe> recipes = new();
        private readonly HashSet<string> known = new();
        private readonly HashSet<long> rewards = new();

        internal bool Register(Recipe recipe)
        {
            if (recipe == null || string.IsNullOrWhiteSpace(recipe.Model) || recipe.Cost < 1 ||
                recipe.Research < 1 || recipe.Upgrade < 1 ||
                new[] { recipe.Cost, recipe.Research, recipe.Upgrade }.Any(v => v != decimal.Truncate(v)) ||
                (recipe.Parent != null && (recipe.Module || !recipes.TryGetValue(recipe.Parent, out var parent) ||
                    parent.Module)) || recipes.ContainsKey(recipe.Model)) return false;
            recipes.Add(recipe.Model, recipe);
            return true;
        }

        internal bool Known(string model) => model != null && known.Contains(model);

        internal bool Research(string model)
        {
            if (model == null || !recipes.TryGetValue(model, out var r) || Known(model) ||
                (r.Parent != null && !Known(r.Parent)) || !Pay(r.Research)) return false;
            return known.Add(model);
        }

        internal StockPart Make(string model)
        {
            if (!Known(model) || !recipes.TryGetValue(model, out var recipe) ||
                sequence == long.MaxValue || !Pay(recipe.Cost)) return null;
            return AddPart(recipe);
        }

        private StockPart AddPart(Recipe recipe)
        {
            var item = new StockPart(++sequence, recipe.Model, recipe.Cost, recipe.Module);
            items.Add(item.Id, item);
            return item;
        }

        internal StockPart FindPart(long id) => items.TryGetValue(id, out var item) ? item : null;

        internal bool ReceiveTrophy(long eventId, string model, int rarity)
        {
            if (Ended || eventId <= 0 || rarity < 0 || rarity > 4 || model == null ||
                !recipes.TryGetValue(model, out var recipe) || !recipe.Module ||
                rewards.Contains(eventId) || sequence == long.MaxValue) return false;
            var part = AddPart(recipe);
            items[part.Id] = part with { Rarity = rarity, Level = 1 };
            return rewards.Add(eventId);
        }

        internal bool Reward(long eventId, string model, bool blueprint)
        {
            if (Ended || eventId <= 0 || model == null || !recipes.TryGetValue(model, out var recipe) ||
                !recipe.Module || rewards.Contains(eventId) || sequence == long.MaxValue) return false;
            if (blueprint)
            {
                var choice = !Known(model) ? model : recipes.Values.Where(r => r.Module && !Known(r.Model))
                    .Select(r => r.Model).OrderBy(x => x, StringComparer.Ordinal).FirstOrDefault();
                if (choice != null) known.Add(choice);
                else AddPart(recipe);
            }
            else AddPart(recipe);
            return rewards.Add(eventId);
        }
    }
}
