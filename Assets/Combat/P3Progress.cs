using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;

namespace FleetSurvival.Combat
{
    [DataContract]
    internal sealed class P3Progress
    {
        [DataMember] private int version = 2;
        [DataMember] private string profileId = Guid.NewGuid().ToString("N");
        [DataMember] private string revision;
        private string persisted;
        internal string ProfileId => profileId;
        internal bool Closed(string id) => completedRuns.Contains(id);
        [DataMember] internal int BestCampaign, BestEndless;
        [DataMember] internal decimal BestBr, LastReward;
        [DataMember] internal string LastSummary;
        [DataMember] private int unlocked = 1;
        [DataMember] private decimal balance;
        [DataMember] private int economy;
        [DataMember] private int industry;
        private int activeDifficulty;
        internal int IndustryLevel => industry;
        [DataMember] private List<int> victories = new();
        [DataMember] private List<string> completedRuns = new();
        [DataMember] private List<P3Template> templates = new();
        internal decimal Balance => balance;
        internal int Unlocked => unlocked;
        internal int EconomyLevel => economy;
        internal IReadOnlyList<P3Template> Templates => templates.AsReadOnly();
        internal bool Active { get; private set; }
        internal bool HasOpenSlot { get; set; }

        internal bool Begin(int difficulty)
        {
            if (Active || difficulty < 1 || difficulty > unlocked) return false;
            activeDifficulty = difficulty;
            Active = true;
            return true;
        }

        internal void RecordVictory(int difficulty)
        {
            if (Active && difficulty == activeDifficulty && difficulty < int.MaxValue)
                unlocked = Math.Max(unlocked, difficulty + 1);
        }

        internal bool Finish(string runId, int difficulty, P3WaveRun run)
        {
            if (!Active || difficulty != activeDifficulty || run?.Phase != P3RunPhase.Finished ||
                !Guid.TryParseExact(runId, "N", out var id)) return false;
            runId = id.ToString("N");
            if (completedRuns.Contains(runId)) return false;
            bool first = run.Won && !victories.Contains(difficulty);
            decimal reward = (decimal.Floor(run.DestroyedBr / 100) + 2m * run.CompletedWaves) * difficulty;
            if (first) reward += 10m * difficulty;
            balance += reward;
            LastReward = reward;
            BestBr = Math.Max(BestBr, run.DestroyedBr);
            BestCampaign = Math.Max(BestCampaign, run.CompletedWaves - run.EndlessWaves);
            BestEndless = Math.Max(BestEndless, run.EndlessWaves);
            if (run.Won)
            {
                RecordVictory(difficulty);
                if (first) victories.Add(difficulty);
            }
            completedRuns.Add(runId);
            Active = false;
            return true;
        }

        internal bool BuyEconomy()
        {
            if (Active || HasOpenSlot || economy >= 5 || balance < 5) return false;
            balance -= 5;
            economy++;
            return true;
        }

        internal bool BuyIndustry()
        {
            if (Active || HasOpenSlot || industry >= 5 || balance < 8) return false;
            balance -= 8;
            industry++;
            return true;
        }

        internal bool Reset()
        {
            if (Active || HasOpenSlot) return false;
            balance += 5 * economy + 8 * industry;
            industry = 0;
            economy = 0;
            return true;
        }

        internal void Remember(P3Template template)
        {
            int index = templates.FindIndex(t => t.Name == template.Name);
            if (index >= 0) templates[index] = template;
            else templates.Add(template);
        }

        internal static P3Progress Read(string path) =>
            P3SaveFile.Read(path, "profile", Parse, legacy: true) ?? new P3Progress();

        private static P3Progress Parse(byte[] bytes)
        {
            var result = P3SaveFile.Decode<P3Progress>(bytes);
            if (result == null || result.version < 1) throw new SerializationException("Invalid profile");
            if (result.version > 2) throw new NotSupportedException("Newer profile version");
            if (result.version == 1)
            {
                result.version = 2;
                result.profileId = Guid.NewGuid().ToString("N");
            }
            if (!Guid.TryParseExact(result.profileId, "N", out _) ||
                result.unlocked < 1 || result.balance < 0 || result.industry < 0 || result.industry > 5 ||
                result.economy < 0 || result.economy > 5 || result.victories == null ||
                result.completedRuns == null || result.templates == null ||
                result.templates.Any(t => t == null || !t.Valid) ||
                result.victories.Any(d => d < 1 || d >= result.unlocked) ||
                result.completedRuns.Any(id => !Guid.TryParseExact(id, "N", out _)))
                throw new SerializationException("Damaged P3 profile");
            result.completedRuns = result.completedRuns.Select(id => Guid.Parse(id).ToString("N")).Distinct().ToList();
            result.persisted = result.revision;
            return result;
        }

        internal void Save(string path, Action<int> checkpoint = null)
        {
            // A previous attempt can have committed even if the caller observed an I/O failure.
            string attempt = revision;
            string expected = persisted;
            revision = Guid.NewGuid().ToString("N");
            P3SaveFile.Write(path, "profile", P3SaveFile.Encode(this), checkpoint, () =>
            {
                var disk = P3SaveFile.Read(path, "profile", Parse, legacy: true);
                if (disk == null) return;
                if (disk.revision != expected && disk.revision != attempt)
                    throw new IOException("Profile changed in another session");
                persisted = disk.revision;
            }).GetAwaiter().GetResult();
            persisted = revision;
        }
    }

    [DataContract]
    internal sealed class P3Template
    {
        [DataMember] internal string Name;
        [DataMember] internal int Hull, Priority;
        [DataMember] internal string Ai;
        [DataMember] internal bool Retreat;
        [DataMember] private P3TemplatePart[] parts;

        internal bool Valid => !string.IsNullOrEmpty(Name) && (uint)Hull < 7 && parts != null &&
            parts.All(p => p != null && !string.IsNullOrEmpty(p.Model) && (uint)p.Rarity <= 4 && p.Level >= 0);

        internal static P3Template Capture(string name, Plan plan, P3Workshop workshop, string ai, bool retreat) =>
            new()
            {
                Name = name, Hull = plan.Hull, Priority = plan.Priority, Ai = ai, Retreat = retreat,
                parts = plan.Parts.Select(f =>
                {
                    var item = workshop.Part(f.Item);
                    return new P3TemplatePart { Model = item.Model, Rarity = item.Rarity, Level = item.Level,
                        Mount = f.Mount, Barrel = f.Barrel, X = f.X, Y = f.Y, Rotation = f.Rotation };
                }).ToArray()
            };

        internal List<Fit> Resolve(P3Workshop workshop, out List<P3TemplatePart> missing)
        {
            var stock = workshop.Stock.ToList();
            var draft = new List<Fit>();
            missing = new List<P3TemplatePart>();
            foreach (var piece in parts)
            {
                int index = stock.FindIndex(i => i.Model == piece.Model && i.Rarity == piece.Rarity && i.Level == piece.Level);
                if (index < 0) missing.Add(piece);
                else
                {
                    draft.Add(new Fit(stock[index].Id, piece.Mount, piece.Barrel, piece.X, piece.Y, piece.Rotation));
                    stock.RemoveAt(index);
                }
            }
            return draft;
        }
    }

    [DataContract]
    internal sealed class P3TemplatePart
    {
        [DataMember] internal string Model;
        [DataMember] internal int Rarity, Level, Mount, Barrel, X, Y, Rotation;
    }
}
