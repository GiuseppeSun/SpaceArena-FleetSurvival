using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Threading.Tasks;

namespace FleetSurvival.Combat
{
    internal sealed partial class P3WaveRun
    {
        [DataContract]
        private sealed class Enemy
        {
            [DataMember] internal int Id, Hull, FirstWave, Direction;
            [DataMember] internal string Key, Version, Preset;
            [DataMember] internal double Rating;
            [DataMember] internal bool Boss;
            [DataMember] internal string[] Modules;

            internal P3WaveEntry Build()
            {
                if ((uint)Hull >= 7 || string.IsNullOrEmpty(Key)) throw new SerializationException("Invalid design");
                return new P3WaveEntry(Id, new P3EnemyDesign(Key, Hull, FirstWave,
                    new FrozenRating(Version, Preset, Rating), Boss, Modules), Direction);
            }
        }

        [DataContract]
        private sealed class Snapshot
        {
            [DataMember] internal string ProfileId, RunId;
            [DataMember(EmitDefaultValue = false)] internal string Revision;
            [DataMember] internal uint Generator;
            [DataMember] internal int Seed, Difficulty, Completed, Extra, Phase, Profile, Released;
            [DataMember] internal bool Endless, Final;
            [DataMember] internal decimal Destroyed, Budget, Unspent;
            [DataMember] internal P3Workshop.YardData Yard;
            [DataMember] internal Enemy[] Entries;
            [DataMember] internal int[] Active;
            [DataMember(EmitDefaultValue = false)] internal string LiveBattle;
        }

        internal sealed record Loaded(string Id, int Seed, int Difficulty, P3Workshop Yard, P3WaveRun Run, string LiveBattle);

        private string slotRevision;
        private bool loadedFromSlot;
        internal void RecoverRevision(P3WaveRun rejected)
        {
            if (!loadedFromSlot || !rejected.loadedFromSlot) throw new InvalidOperationException();
            slotRevision = rejected.slotRevision;
        }

        internal Task SaveRun(string path, P3Progress profile, string id, int seed, int difficulty, uint generator,
            string liveBattle = null)
        {
            if (workshop.Ended || Phase == P3RunPhase.Finished || !profile.Active ||
                !Guid.TryParseExact(id, "N", out var guid) || profile.Closed(guid.ToString("N")) ||
                generator == 0 || difficulty <= 0 || difficulty > profile.Unlocked)
                throw new InvalidOperationException("Run is not open");
            var data = new Snapshot
            {
                Revision = Guid.NewGuid().ToString("N"), ProfileId = profile.ProfileId, RunId = guid.ToString("N"), Seed = seed, Difficulty = difficulty,
                Generator = generator, Completed = CompletedWaves, Extra = EndlessWaves, Phase = (int)Phase,
                Destroyed = DestroyedBr, Endless = Endless, Yard = workshop.CaptureYard(), LiveBattle = liveBattle
            };
            if (Phase == P3RunPhase.Battle)
            {
                data.Profile = (int)Plan.Profile;
                data.Final = Plan.Final;
                data.Budget = Plan.Budget;
                data.Unspent = Plan.Unspent;
                data.Released = Plan.Entries.Count - waiting.Count;
                data.Active = active.Keys.ToArray();
                // Keep the legacy released prefix even if a blocked ship was bypassed.
                var pendingIds = new HashSet<int>(waiting.Select(e => e.Id));
                data.Entries = Plan.Entries.Where(e => !pendingIds.Contains(e.Id)).Concat(waiting).Select(e => new Enemy
                {
                    Id = e.Id, Direction = e.Direction, Key = e.Design.Key, Hull = e.Design.Hull,
                    FirstWave = e.Design.FirstWave, Version = e.Design.Rating.Version,
                    Preset = e.Design.Rating.Preset, Rating = e.Design.Rating.Value,
                    Boss = e.Design.Boss, Modules = e.Design.Modules?.ToArray()
                }).ToArray();
            }
            string expected = slotRevision;
            return P3SaveFile.Write(path, "run", P3SaveFile.Encode(data),
                checkpoint: stage => { if (stage == 1) slotRevision = data.Revision; }, beforePublish: () =>
            {
                var old = P3SaveFile.Read(path, "run", P3SaveFile.Decode<Snapshot>);
                if (old != null && (old.RunId != data.RunId || old.ProfileId != data.ProfileId ||
                    old.Generator != generator || old.Seed != seed || old.Difficulty != difficulty))
                    throw new NotSupportedException("Incompatible run slot");
                if (old?.Revision != expected || old != null && expected == null && !loadedFromSlot)
                    throw new System.IO.IOException("Слот изменён в другой сессии");
            });
        }

        internal static Loaded ReadRun(string path, P3Progress profile, uint generator) =>
            P3SaveFile.Read(path, "run", bytes =>
            {
                try { return Restore(P3SaveFile.Decode<Snapshot>(bytes), profile, generator); }
                catch (Exception ex) when (ex is ArithmeticException or ArgumentException)
                { throw new SerializationException("Invalid run data", ex); }
            });

        private static Loaded Restore(Snapshot data, P3Progress profile, uint generator)
        {
            if (data == null || !Guid.TryParseExact(data.RunId, "N", out var guid))
                throw new SerializationException("Missing run ID");
            string id = guid.ToString("N");
            if (data.Generator == 0 || data.Generator != generator || data.ProfileId != profile.ProfileId)
                throw new NotSupportedException("Incompatible generator or profile");
            if (profile.Closed(id)) throw new InvalidOperationException("Run already settled");
            if (data.Difficulty <= 0 || data.Difficulty > profile.Unlocked || data.Completed < 0 ||
                data.Destroyed < 0 || (uint)data.Phase > (uint)P3RunPhase.VictoryChoice ||
                data.Extra < 0 || (data.Endless ? data.Extra >= data.Completed : data.Extra != 0) ||
                (data.Phase == (int)P3RunPhase.VictoryChoice && (data.Endless || data.Completed == 0)))
                throw new SerializationException("Invalid wave counters");
            var yard = new P3Workshop(data.Yard, data.Completed);
            var run = new P3WaveRun(yard)
            {
                loadedFromSlot = true, slotRevision = data.Revision,
                CompletedWaves = data.Completed, DestroyedBr = data.Destroyed, EndlessWaves = data.Extra,
                Endless = data.Endless, Won = data.Endless || data.Phase == (int)P3RunPhase.VictoryChoice
            };
            if (data.Phase == (int)P3RunPhase.Battle) run.RestoreBattle(data);
            else run.Phase = (P3RunPhase)data.Phase;
            return new Loaded(id, data.Seed, data.Difficulty, yard, run, data.LiveBattle);
        }

        internal bool TryGetActive(int id, out P3WaveEntry entry) => active.TryGetValue(id, out entry);

        private void RestoreBattle(Snapshot data)
        {
            if (data.Entries == null || data.Entries.Any(e => e == null) || data.Active == null ||
                (uint)data.Released > data.Entries.Length || (uint)data.Profile > (uint)P3WaveProfile.BossGroup ||
                !Call(new P3WavePlan(checked(CompletedWaves + 1), (P3WaveProfile)data.Profile,
                    data.Budget, data.Unspent, data.Final, data.Entries.Select(e => e.Build()).ToArray())))
                throw new SerializationException("Invalid wave manifest");
            // Release order is a prefix. Remove casualties without paying their BR again.
            var alive = new HashSet<int>(data.Active);
            var killed = new List<long>();
            for (int i = 0; i < data.Released; i++)
            {
                var e = waiting.Dequeue();
                if (alive.Remove(e.Id)) active.Add(e.Id, e);
                else killed.Add(e.Id);
            }
            if (active.Count != data.Active.Length) throw new SerializationException("Invalid active roster");
            workshop.RestoreKills(killed);
        }
    }
}
