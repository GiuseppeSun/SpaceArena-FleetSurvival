using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FleetSurvival.Core;
using UnityEngine;
using Random = System.Random;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private IEnumerator SoakPreview(string scenario, string directory)
        {
            Directory.CreateDirectory(directory);
            previewTraceUnattended = scenario != "interactive";
            Application.runInBackground = true;
            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 0;
            using var events = File.CreateText(Path.Combine(directory, "events.txt"));
            using var telemetry = File.CreateText(Path.Combine(directory, "telemetry.csv"));
            using var survivors = File.CreateText(Path.Combine(directory, "ship-samples.csv"));
            telemetry.WriteLine("round,wallS,tick,player,enemy,ordinary,guided,volleys,hits,shieldLoss,hullLoss,intercepts,repair,retreats,frameMaxMs,tickMaxMs,tempo,queuedMs,unadmittedS,gc,managedBytes");
            survivors.WriteLine("round,tick,ship,side,class,shield,hull,energy,retreat,target,range,targetDistance,blocked,armed,weaponIds");
            var oldRuns = new List<WeakReference>();
            int rounds = scenario == "repeat" ? 10 : 1;
            for (int round = 1; round <= rounds; round++)
            {
                previewDraft = scenario switch
                {
                    "historical" => RandomSoakDraft(new Random(524183), 524183),
                    "heavy" or "interactive" => HeavySoakDraft(),
                    _ => P3PreviewDraft.Scenario(1)
                };
                if (!LaunchPreview())
                {
                    events.WriteLine($"FAIL launch {previewMessage}");
                    Application.Quit(1);
                    yield break;
                }
                var location = Path.Combine(directory, $"round-{round:00}");
                Directory.CreateDirectory(location);
                WriteTraceRoster(location);
                var battle = previewBattle;
                var deaths = new HashSet<InstanceId>();
                int duplicateDeaths = 0;
                battle.Combat.Destroyed += loss =>
                {
                    if (!deaths.Add(loss.After.Id))
                        duplicateDeaths++;
                };
                events.WriteLine($"START {scenario} round={round} seed={battle.Seed} ships={battle.Live[0]}:{battle.Live[1]} " +
                    $"gap={previewDraft.Separation:R} yaw={previewDraft.PlayerYaw:R},{previewDraft.EnemyYaw:R} speed={previewDraft.SpeedFraction:R}");
                if (round == 1)
                    yield return CaptureAiScreenshot(Path.Combine(location, "start.bmp"));
                double focusDeadline = Time.realtimeSinceStartupAsDouble + 15;
                while (!previewTraceUnattended && !pilot.Focused && Time.realtimeSinceStartupAsDouble < focusDeadline)
                    yield return null;
                if (previewTraceUnattended)
                    pilot.SetFocus(true);
                if (!pilot.Focused)
                {
                    events.WriteLine("FAIL no foreground focus");
                    Application.Quit(1);
                    yield break;
                }
                var movement = run.Movement;
                double maxTick = 0, maxFrame = 0;
                var measure = movement.MeasureStep;
                movement.MeasureStep = elapsed =>
                {
                    measure?.Invoke(elapsed);
                    maxTick = Math.Max(maxTick, elapsed * 1000.0 / Clock.Frequency);
                };
                double began = Time.realtimeSinceStartupAsDouble, notedAt = began, lastFrame = began;
                int notedTick = 0, interventions = 0;
                double duration = scenario == "repeat" ? 3 : scenario == "interactive" ? 35 : 600;
                bool passed = true;
                pilot.SetPaused(false);
                while (Time.realtimeSinceStartupAsDouble - began < duration && battle.Result == P3PreviewResult.Running)
                {
                    yield return null;
                    double now = Time.realtimeSinceStartupAsDouble;
                    maxFrame = Math.Max(maxFrame, (now - lastFrame) * 1000);
                    lastFrame = now;
                    int tick = movement.StepNumber;
                    if (scenario == "interactive")
                        AdvanceInteractiveSoak(events, tick, ref interventions);
                    if (now - notedAt < (scenario == "repeat" ? 1 : 5))
                        continue;
                    double tempo = (tick - notedTick) * 0.02 / (now - notedAt);
                    telemetry.WriteLine(FormattableString.Invariant(
                        $"{round},{now - began:F3},{tick},{battle.Live[0]},{battle.Live[1]},{weaponRun.Flights.Count - weaponRun.Flights.GuidedCount},{weaponRun.Flights.GuidedCount},{battle.Volleys.Sum()},{battle.Hits.Sum()},{battle.ShieldLost.Sum():F3},{battle.HullLost.Sum():F3},{battle.Intercepted},{battle.Repaired:F3},{battle.Retreats.Sum()},{maxFrame:F3},{maxTick:F3},{tempo:F5},{movement.QueuedSeconds * 1000:F3},{previewUnadmittedSeconds:F5},{GC.CollectionCount(0)},{GC.GetTotalMemory(false)}"));
                    passed &= CheckSoakInvariants(battle, deaths, survivors, round);
                    telemetry.Flush();
                    survivors.Flush();
                    maxTick = maxFrame = 0;
                    notedAt = now;
                    notedTick = tick;
                }
                if (battle.Result == P3PreviewResult.Running)
                    battle.Stop();
                passed &= CheckSoakInvariants(battle, deaths, survivors, round) && duplicateDeaths == 0;
                events.WriteLine(FormattableString.Invariant(
                    $"END result={battle.Result} realS={Time.realtimeSinceStartupAsDouble - began:F3} tick={battle.EndTick} living={battle.Live[0]}:{battle.Live[1]} deaths={deaths.Count} unadmittedS={previewUnadmittedSeconds:F5} invariantPass={passed} interactions={interventions}"));
                if (round == rounds)
                    yield return CaptureAiScreenshot(Path.Combine(location, "result.bmp"));
                oldRuns.Add(new WeakReference(battle.Combat));
                battle = null;
                measure = null;
                movement = null;
                ClearPreviewBattle();
                yield return null;
                if (scenario == "repeat")
                {
                    GC.Collect();
                    events.WriteLine($"GC round={round} managedBytes={GC.GetTotalMemory(false)} retainedRuns={oldRuns.Count(item => item.IsAlive)}");
                }
                events.Flush();
                if (!passed)
                {
                    Application.Quit(1);
                    yield break;
                }
            }
            File.WriteAllText(Path.Combine(directory, "done.txt"), $"PASS {scenario} rounds={rounds}\n");
            Application.Quit(0);
        }

        private void AdvanceInteractiveSoak(TextWriter events, int tick, ref int stage)
        {
            if (stage == 0 && tick >= 20)
            {
                SelectNextPilotCarrier();
                FollowPilotSelection();
                events.WriteLine($"follow tick={tick} carrier={pilot.ObservedCarrier.Value}");
                stage++;
            }
            else if (stage == 1 && tick >= 45)
            {
                pilot.Tactical();
                TogglePilotSelection();
                events.WriteLine($"pilot requested tick={tick}");
                stage++;
            }
            else if (stage == 2 && tick >= 60)
            {
                pilot.ToggleManualView();
                events.WriteLine($"manual mode tick={tick} mode={pilot.Mode}");
                pilot.RequestRelease();
                stage++;
            }
            else if (stage == 3 && tick >= 95)
            {
                var entry = PreviewSelection;
                if (entry == null) return;
                var ship = entry.Motor.Snapshot;
                var order = new P3OrderRequest(P3OrderKind.MoveTo, point: Vector3.zero);
                bool issued = previewBattle.Ai.IssueOrder(ship.Id, order, P3OrderMode.Replace);
                var group = previewBattle.Groups.Create(ship.Side, "Проверка отклика", Color.cyan);
                bool assigned = group.IsValid && previewBattle.Groups.Transfer(group, ship.Id);
                bool loss = run.QueueP3DiagnosticHit(ship.Id, ship.Stats.MaxShield * 2, ship.Stats.MaxHull * 2);
                events.WriteLine($"order={issued} group={assigned} selectedLoss={loss} tick={tick} ship={ship.Id.Value}");
                stage++;
            }
            else if (stage == 4 && tick >= 120)
            {
                bool reinforced = previewBattle.TryReinforce(previewDraft.Templates[0], out var ready, out _, out _);
                if (reinforced)
                    DisplayPreviewShip(ready);
                previewDiagnostics = true;
                events.WriteLine($"reinforcement={reinforced} tick={tick} selected={pilot.SelectedCarrier.Value}");
                stage++;
            }
        }

        private static bool CheckSoakInvariants(P3PreviewBattle battle, HashSet<InstanceId> deaths, TextWriter output, int round)
        {
            int player = 0, enemy = 0, manual = 0;
            bool valid = true;
            var ids = new HashSet<InstanceId>();
            var grouped = new HashSet<InstanceId>();
            foreach (var group in battle.Groups.CaptureRun().Groups)
            {
                valid &= !group.Flagship.IsValid || battle.Combat.TryGetLivingP3Target(group.Flagship, out _);
                foreach (var slot in group.Slots)
                    if (slot.Carrier.IsValid)
                        valid &= !slot.Reserved && grouped.Add(slot.Carrier);
            }
            foreach (var entry in battle.Ships)
            {
                var ship = entry.Motor.Snapshot;
                bool alive = ship.Resources.LifeStatus == ShipLifeStatus.Alive;
                valid &= ids.Add(ship.Id) && deaths.Contains(ship.Id) != alive;
                if (!alive) continue;
                if (ship.Side == ShipSide.Player) player++;
                else enemy++;
                if (entry.Battery.Piloted) manual++;
                valid &= InSoakBounds(ship.Resources.Shield, ship.Stats.MaxShield) &&
                    InSoakBounds(ship.Resources.Hull, ship.Stats.MaxHull) &&
                    InSoakBounds(ship.P3WeaponEnergyMJ, ship.Stats.P3Resources.MaxWeaponEnergyMJ) &&
                    float.IsFinite(ship.Kinematics.Position.sqrMagnitude) && float.IsFinite(ship.Kinematics.Orientation.w) &&
                    float.IsFinite(ship.Kinematics.LinearVelocity.sqrMagnitude) && float.IsFinite(ship.Kinematics.AngularVelocity.sqrMagnitude);
                battle.Ai.TryGetIntent(ship.Id, out var intent);
                double distance = battle.Combat.TryGetLivingP3Target(intent.Target, out var target)
                    ? Vector3.Distance(ship.Kinematics.Position, target.Kinematics.Position) : -1;
                string weapons = string.Join("|", entry.Template.Weapons.SelectMany(mount => mount).Where(model => model != null)
                    .Select(model => model.Id.Value));
                string status = string.Join("|", entry.Battery.Mounts.Where(mount => mount.EquippedCount > 0)
                    .Select(mount => mount.AimStatus.ToString()));
                output.WriteLine(FormattableString.Invariant(
                    $"{round},{battle.Combat.Movement.StepNumber},{ship.Id.Value},{ship.Side},{entry.Template.Hull.Class},{ship.Resources.Shield:F3},{ship.Resources.Hull:F3},{ship.P3WeaponEnergyMJ:F3},{intent.Mode},{intent.Target.Value},{intent.WorkingRange:F2},{distance:F2},{status},{entry.Battery.Mounts.Count(mount => mount.EquippedCount > 0)},{weapons}"));
            }
            return valid && manual <= 1 && player == battle.Live[0] && enemy == battle.Live[1] &&
                player + enemy == battle.Combat.Movement.ShipCount &&
                deaths.Count + player + enemy == battle.Initial.Sum() + battle.Reinforcements.Sum() &&
                (!battle.Pilot.SelectedCarrier.IsValid || battle.Combat.TryGetLivingP3Target(battle.Pilot.SelectedCarrier, out _));
        }

        private static bool InSoakBounds(double value, double maximum) =>
            double.IsFinite(value) && value >= 0 && value <= maximum + Math.Max(0.01, maximum * 1e-6);

        private static P3PreviewDraft HeavySoakDraft()
        {
            var draft = new P3PreviewDraft { Seed = 41, Separation = 3600 };
            draft.Add(ShipSide.Player, FleetHullClass.F, 25);
            Arm(draft.Add(ShipSide.Player, FleetHullClass.D, 22), "weapon.b6.test.missile");
            draft.Add(ShipSide.Player, FleetHullClass.U, 16);
            Arm(draft.Add(ShipSide.Enemy, FleetHullClass.O), "weapon.b6.test.torpedo");
            Arm(draft.Add(ShipSide.Enemy, FleetHullClass.E), "weapon.b6.test.torpedo");
            Arm(draft.Add(ShipSide.Enemy, FleetHullClass.A), "weapon.b6.test.torpedo");
            return draft;

            static void Arm(P3PreviewTemplate template, string id)
            {
                var model = SurvivalCatalog.Stock.P3Weapons.Models.Single(item => item.Id.Value == id);
                for (int mount = 0; mount < template.Weapons.Length; mount++)
                    if (P3WeaponModel.Fits(model.Calibre, template.Hull.Installations[mount].Calibre))
                    {
                        Array.Fill(template.Weapons[mount], model);
                        return;
                    }
            }
        }

        private static P3PreviewDraft RandomSoakDraft(Random random, int seed)
        {
            var draft = new P3PreviewDraft
            {
                Seed = seed, Separation = random.Next(2150, 3400), SpeedFraction = random.Next(3, 21) / 100f,
                PlayerYaw = random.Next(-10, 11), EnemyYaw = 180 + random.Next(-10, 11)
            };
            var stock = SurvivalCatalog.Stock;
            foreach (var side in new[] { ShipSide.Player, ShipSide.Enemy })
            {
                var group = draft.AddGroup(side, side == ShipSide.Player ? "Случайное звено" : "Случайная эскадра",
                    side == ShipSide.Player ? Color.cyan : new Color(1f, 0.5f, 0.2f));
                foreach (FleetHullClass hull in Enum.GetValues(typeof(FleetHullClass)))
                {
                    var template = draft.Add(side, hull, hull is FleetHullClass.F or FleetHullClass.D ? random.Next(1, 3) : 1);
                    if (hull == FleetHullClass.U || hull == FleetHullClass.C || hull == FleetHullClass.D)
                    {
                        template.Group = group.Id;
                        group.Demand.Add(template.Id, template.Count);
                    }
                    if (hull == FleetHullClass.U) group.Flagship = template.Id;
                    for (int i = 0; i < template.Weapons.Length; i++)
                    {
                        var calibre = template.Hull.Installations[i].Calibre;
                        var matches = stock.P3Weapons.Models.Where(weapon => P3WeaponModel.Fits(weapon.Calibre, calibre))
                            .Where(weapon => !weapon.Id.Value.StartsWith("weapon.b4.", StringComparison.Ordinal) || random.NextDouble() < 0.20).ToArray();
                        Array.Fill(template.Weapons[i], matches[random.Next(matches.Length)]);
                    }
                    var modules = stock.EquipmentModules.Models;
                    int want = random.Next(2, 5);
                    for (int attempt = 0; attempt < 120 && template.Equipment.Count < want; attempt++)
                    {
                        var candidate = modules[random.Next(modules.Count)];
                        var anchor = new Vector2Int(random.Next(template.Hull.Grid.x), random.Next(template.Hull.Grid.y));
                        template.Equipment.Add(new P3EquipmentPlacement(default, candidate, anchor, random.Next(4)));
                        if (!template.TryStats(out _, out _, out _))
                            template.Equipment.RemoveAt(template.Equipment.Count - 1);
                    }
                }
            }
            return draft;
        }
    }
}
