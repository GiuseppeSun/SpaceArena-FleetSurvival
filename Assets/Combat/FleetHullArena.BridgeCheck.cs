using System;
using System.IO;
using System.Linq;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private static void Expect(bool ok, string step)
        {
            if (!ok) throw new InvalidOperationException("G234 " + step);
        }

        private void CheckLoadout()
        {
            var support = Yard.Plans.First(p => p.Hull == (int)FleetHullClass.U);
            foreach (var key in new[] { "module.b7.test.pd.1x1", "module.b7.test.repair" })
            {
                var module = SurvivalCatalog.Stock.EquipmentModules.Models.First(m => m.Id.Value == key);
                outfitting.RegisterReviewModule(module);
                Expect(Yard.Research(key), "support recipe");
                var item = Yard.Make(key);
                var location = outfitting.Positions(support, item).First(f =>
                    outfitting.Preview(support with { Parts = support.Parts.Append(f).ToArray() }) != null);
                support = Yard.Confirm(support, support.Parts.Append(location).ToArray(), p => outfitting.Preview(p) != null);
                Expect(support != null, "support fit");
            }
            string model = "module.b9.test.drive";
            Expect(Yard.Research(model), "research");
            var parts = Enumerable.Range(0, 5).Select(i => Yard.Make(model)).ToArray();
            Expect(Yard.Upgrade(parts[0].Id), "upgrade");
            var merged = Yard.Merge(parts.Take(3).Select(p => p.Id).ToArray());
            Expect(merged is { Rarity: 1, Level: 1, Invested: > 0 }, "merge");
            var before = Yard.Balance;
            Expect(Yard.Recycle(merged.Id) && Yard.Balance - before == P3Workshop.Refund(merged), "refund");
            var fit = outfitting.Positions(editing, parts[3]).First(f =>
                outfitting.Preview(editing with { Parts = editing.Parts.Append(f).ToArray() }) != null);
            var candidate = editing.Parts.Append(fit).ToArray();
            Expect(outfitting.Preview(editing with { Parts = candidate.Append(fit with { Item = parts[4].Id }).ToArray() }) == null, "overlap");
            var saved = Yard.Confirm(editing, candidate, p => outfitting.Preview(p) != null);
            var id = Number(ships[0]);
            Expect(saved != null && !Yard.Recycle(parts[3].Id) && Yard.Refit(id, saved, outfitting.Apply), "refit");
            EditPlan(saved);
            TrackPlan(id, saved, false);
            var rating = outfitting.Preview(saved);
            Expect(rating.ShieldDps + rating.HullDps > 0 && Math.Abs(rating.Total -
                weaponRun.Ratings.Read(new InstanceId(id)).Total) < .001, "rating");
            Debug.Log($"G3-PASS BR={rating.Total:F2} DPS={rating.ShieldDps:F2}/{rating.HullDps:F2}");
        }

        private void VerifyBridge()
        {
            var id = Teams.Create(ShipSide.Player, "Alpha", Color.cyan);
            var leader = ships[0].Motor.Snapshot.Id;
            var wing = ships[1].Motor.Snapshot.Id;
            Expect(Teams.Add(id, leader) && Teams.Add(id, wing) && Teams.AssignFlagship(id, leader), "membership");
            var above = new P3OrderRequest(P3OrderKind.MoveTo, point: new Vector3(1300, 200, 400));
            var below = new P3OrderRequest(P3OrderKind.MoveTo, point: new Vector3(-1300, -200, 400));
            Expect(Teams.IssueGroup(id, above, P3OrderMode.Replace) && Teams.IssueGroup(id, below, P3OrderMode.Append)
                && Teams.IssueFleet(ShipSide.Player, new P3OrderRequest(P3OrderKind.AttackEnemies), P3OrderMode.Replace),
                "queues");
            Expect(!Yard.Refit(leader.Value, editing, outfitting.Apply), "battle refit");
            var group = Teams.Capture(id);
            var path = SnapshotPath;
            Expect(weaponRun.Modules.Count == 2, "support installed");
            Expect(ledger.History.Any(n => n.Key == "built" && n.Count == 6) && pilot.Paused, "notice");
            Expect(SaveBeforeExit(), "write");
            progress = P3Progress.Read(profilePath);
            LoadLiveBattle(path);
            var restored = Teams.Capture(id);
            Expect(weaponRun.Modules.Count == 2 && weaponRun.Modules.SnapshotAt(0).Active &&
                weaponRun.Modules.SnapshotAt(1).Active, "restored support");
            Expect(pilot.Paused && restored.Flagship == leader && restored.Leader == group.Leader &&
                restored.Slots.Select(s => s.Id).SequenceEqual(group.Slots.Select(s => s.Id)) &&
                restored.Orders.Length == 2 && restored.Orders[1].Point.y < 0 &&
                restored.Orders[0].Id == group.Orders[0].Id && Teams.CaptureFleetQueue(ShipSide.Player).Length == 1, "resume");
            Expect(ledger.History.Any(n => n.Key == "built" && n.Count == 6) && ledger.Rows.Sum(r => r.Issued) == 6, "ledger");
            pilot.SetFocus(true);
            pilot.SetPaused(false);
            for (int i = 0; i < 10; i++) run.AdvanceStep();
            Expect(Teams.GroupOf(wing) == id && ledger.Rows.Sum(r => r.Ticks) >= 70, "continue");
            Debug.Log("G2-PASS groups, leader, slots, fleet and group queues, continuation");
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-settle") >= 0)
            {
                for (int tick = 0; waves.Phase == P3RunPhase.Battle && tick < 1800; tick++) run.AdvanceStep();
                Expect(waves.CompletedWaves == 1 && ledger.Kills == 2 && ledger.Rows.Sum(r => r.Damage) > 0,
                    "live attribution");
                Debug.Log($"G4 wave tick={run.Movement.StepNumber} kills={ledger.Kills} BR={waves.DestroyedBr} " +
                    $"shield={ledger.Rows.Sum(r => r.Shield)} hull={ledger.Rows.Sum(r => r.Damage)}");
                var existing = Yard.Plans.First(p => p.Id == Yard.Assigned(leader.Value));
                var before = ships.First(e => Number(e) == leader.Value).Motor.Snapshot;
                long slot = Teams.Capture(id).Slots.Single(s => s.Carrier == leader).Id;
                var approved = Yard.Confirm(existing, existing.Parts, p => outfitting.Preview(p) != null);
                Expect(approved != null && Yard.Refit(leader.Value, approved, outfitting.Apply), "post-wave refit");
                TrackPlan(leader.Value, approved, false);
                var after = ships.First(e => Number(e) == leader.Value).Motor.Snapshot;
                Expect(before.Kinematics.Position == after.Kinematics.Position &&
                    before.Resources.Hull == after.Resources.Hull && before.Resources.Shield == after.Resources.Shield &&
                    before.P3WeaponEnergyMJ == after.P3WeaponEnergyMJ && Teams.GroupOf(leader) == id &&
                    Teams.Capture(id).Slots.Single(s => s.Carrier == leader).Id == slot, "identity and resources");
                Debug.Log($"G3 refit ship={leader.Value} slot={slot} revision={approved.Revision}");
                FinishWaveDemo();
                var disk = P3Progress.Read(profilePath);
                Expect(disk.Closed(runId) && disk.BestCampaign == 1 && disk.LastReward > 0 &&
                    !string.IsNullOrEmpty(disk.LastSummary) && disk.Begin(difficulty) &&
                    !disk.Finish(runId, difficulty, waves) && disk.Balance == progress.Balance, "settlement");
                Debug.Log($"G4-PASS closed={runId} reward={disk.LastReward} record={disk.BestCampaign}");
            }
            else Debug.Log("G4-PASS participation, grouped notifications and saved counters");
        }
    }
}
