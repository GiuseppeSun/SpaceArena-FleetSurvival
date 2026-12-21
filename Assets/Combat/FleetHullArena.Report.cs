using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        [Serializable] internal sealed class PlanTotals
        {
            public long Plan, Revision, Ticks;
            public int Hull, Issued, Lost, Intercepts;
            public double Shield, Damage, Repair;
        }

        [Serializable] internal sealed class Notice
        {
            public string Key;
            public int Tick, Count;
        }

        [Serializable] internal sealed class Ledger
        {
            public List<PlanTotals> Rows = new();
            public List<Notice> History = new();
            public List<long> Projectiles = new();
            public List<int> Owners = new();
            public double ReceivedShield, ReceivedHull;
            public int Kills;

            internal void Add(string key, int tick)
            {
                var previous = History.LastOrDefault();
                if (previous != null && previous.Key == key && tick - previous.Tick <= 250)
                {
                    previous.Count++;
                    previous.Tick = tick;
                    return;
                }
                History.Add(new Notice { Key = key, Tick = tick, Count = 1 });
                if (History.Count > 150) History.RemoveAt(0);
            }
        }

        private Ledger ledger = new();
        private readonly Dictionary<long, PlanTotals> appliedPlans = new(), firedBy = new();
        private readonly List<long> expiredShots = new();
        private float untilNotice;
        private string notification = "", issue = "";
        private bool showLast, criticalNotice;

        private void BindLedger()
        {
            BindShow();
            appliedPlans.Clear();
            firedBy.Clear();
            expiredShots.Clear();
            showLast = false;
            notification = "";
            for (int i = 0; i < ledger.Projectiles.Count; i++)
                firedBy[ledger.Projectiles[i]] = ledger.Rows[ledger.Owners[i]];
            foreach (var e in AlliesAlive)
            {
                long id = Number(e);
                var plan = Yard.Plans.First(p => p.Id == Yard.Assigned(id));
                TrackPlan(id, plan with { Revision = outfitting.RevisionOf(id) }, false);
                WatchBattery(e);
            }
            run.Damaged += RegisterDamage;
            run.StepStarting += _ =>
            {
                if (waves.Phase == P3RunPhase.Battle)
                    foreach (var plan in appliedPlans.Values) plan.Ticks++;
            };
            weaponRun.FlightFinished += end => expiredShots.Add(end.Flight.Shot.Id.Value);
            weaponRun.GuidedFinished += end => expiredShots.Add(end.Shot.Id.Value);
            run.StepCompleted += () =>
            {
                foreach (long id in expiredShots) firedBy.Remove(id);
                expiredShots.Clear();
            };
            weaponRun.Modules.Interception += hit =>
            {
                if (hit.Destroyed && appliedPlans.TryGetValue(hit.Carrier.Value, out var plan)) plan.Intercepts++;
            };
            weaponRun.Modules.RepairApplied += repair =>
            {
                if (appliedPlans.TryGetValue(repair.Carrier.Value, out var plan)) plan.Repair += repair.Actual;
            };
        }

        private Ledger CaptureLedger()
        {
            if (options == null) return null;
            ledger.Projectiles.Clear();
            ledger.Owners.Clear();
            foreach (var pair in firedBy)
            {
                ledger.Projectiles.Add(pair.Key);
                ledger.Owners.Add(ledger.Rows.IndexOf(pair.Value));
            }
            return ledger;
        }

        private void WatchBattery(Entry entry)
        {
            entry.Battery.VolleyFired += volley =>
            {
                if (appliedPlans.TryGetValue(volley.Source.Value, out var owner))
                    foreach (var projectile in volley.Projectiles)
                        if (projectile.IsValid) firedBy[projectile.Value] = owner;
            };
        }

        private void TrackPlan(long ship, Plan plan, bool built)
        {
            var row = ledger.Rows.Find(r => r.Plan == plan.Id && r.Revision == plan.Revision);
            if (row == null)
            {
                row = new PlanTotals { Plan = plan.Id, Revision = plan.Revision, Hull = plan.Hull };
                ledger.Rows.Add(row);
            }
            appliedPlans[ship] = row;
            if (built) { row.Issued++; Notify("built"); }
        }

        private void RegisterDamage(CombatDamage damage)
        {
            if (damage.Cause == DamageCause.Diagnostic) return;
            if (damage.After.Side == ShipSide.Player)
            {
                ledger.ReceivedShield += damage.ShieldLost;
                ledger.ReceivedHull += damage.HullLost;
                if (damage.Destroyed && appliedPlans.TryGetValue(damage.After.Id.Value, out var victim))
                {
                    victim.Lost++;
                    appliedPlans.Remove(damage.After.Id.Value);
                    Notify("lost");
                }
                return;
            }
            if (damage.Destroyed) { ledger.Kills++; Notify("kill"); }
            if (firedBy.TryGetValue(damage.Projectile?.Id.Value ?? 0, out var source) ||
                appliedPlans.TryGetValue(damage.Source?.Value ?? 0, out source))
            {
                source.Shield += damage.ShieldLost;
                source.Damage += damage.HullLost;
            }
        }

        private void Notify(string key)
        {
            if (options == null) return;
            ledger.Add(key, run.Movement.StepNumber);
            if (key == "built" && options.muteProduction || key == "kill" && options.muteCombat) return;
            if (Time.unscaledTime < untilNotice && criticalNotice && key is "kill" or "built") return;
            criticalNotice = key is "lost" or "finished";
            if (criticalNotice) show?.Sound?.Alert();
            int repeat = ledger.History.Last().Count;
            notification = repeat>1 ? T(key)+"   ×"+repeat : T(key);
            untilNotice = Time.unscaledTime + 4;
        }

        private void DrawReport()
        {
            if (!progress.Active && waves.Phase == P3RunPhase.Preparation && !string.IsNullOrEmpty(progress.LastSummary))
                showLast = GUILayout.Toggle(showLast, T("report.1"));
            GUILayout.Label(T("detail.5", progress.BestCampaign, progress.BestEndless, progress.BestBr), titleStyle);
            if (showLast && !progress.Active && !string.IsNullOrEmpty(progress.LastSummary))
            {
                GUILayout.Label(progress.LastSummary);
                return;
            }
            Section(waves.Defeated ? "База уничтожена" : waves.Won ? "Победа" : "Результаты забега");
            if (waves.Phase == P3RunPhase.VictoryChoice)
                GUILayout.Label("Кампания пройдена. Завершите забег здесь или продолжите бой кнопкой в верхней панели.");
            GUILayout.Label(ReportText());
            if (!demoLive && progress.Active &&
                GUILayout.Button(confirmEnd ? "Подтвердить завершение забега" : "Завершить забег"))
            {
                if (confirmEnd) FinishWaveDemo();
                else confirmEnd = true;
            }
            if (snapshotPending && GUILayout.Button(T("ui47"))) SaveSnapshot();
            if (savePending && GUILayout.Button(T("ui54"))) SaveProfile();
            GUILayout.Label(T("report.2"), titleStyle);
            bool combat = GUILayout.Toggle(!options.muteCombat, T("report.3"));
            bool production = GUILayout.Toggle(!options.muteProduction, T("report.4"));
            if (combat == options.muteCombat || production == options.muteProduction)
            {
                options.muteCombat = !combat;
                options.muteProduction = !production;
                SaveOptions();
            }
            for (int i = ledger.History.Count - 1; i >= 0; i--)
            {
                var notice = ledger.History[i];
                GUILayout.Label(T("report.5", notice.Tick * .02, T(notice.Key), notice.Count));
            }
        }

        private string ReportText()
        {
            var rows = ledger.Rows;
            string header = waves.Won ? T("report.6") : waves.Phase == P3RunPhase.Finished ? T("report.7") : T("report.8");
            if (waves.Defeated) header += T("detail.6");
            string reward = progress.Active || waves.Phase != P3RunPhase.Finished ? "—" : progress.LastReward.ToString();
            var lines = new List<string>
            {
                header,
                T("detail.7", waves.CompletedWaves, waves.EndlessWaves, waves.DestroyedBr, reward),
                T("detail.8", ledger.Kills, rows.Sum(r => r.Lost), rows.Sum(r => r.Issued)),
                T("report.9", rows.Sum(r => r.Shield), rows.Sum(r => r.Damage)),
                T("report.10", ledger.ReceivedShield, ledger.ReceivedHull),
                T("detail.9", rows.Sum(r => r.Intercepts), rows.Sum(r => r.Repair)),
                T("report.11", Yard.Earned, Yard.Spent, Yard.Balance),
                T("report.12")
            };
            foreach (var r in rows.Where(r => r.Ticks > 0 || r.Issued > 0 || r.Lost > 0 || r.Damage + r.Shield + r.Repair > 0 || r.Intercepts > 0))
                lines.Add(T("detail.10", (FleetHullClass)r.Hull, r.Plan, r.Revision, r.Ticks * .02, r.Issued, r.Lost, r.Shield, r.Damage, r.Intercepts, r.Repair));
            return string.Join("\n", lines);
        }

        private void DrawGuide()
        {
            Section("Тактический обзор");
            GUILayout.Label("T — орбита базы. Вращение правой кнопкой мыши, масштаб колёсиком. Откройте «Флот», выделите союзников рамкой, укажите цель и отдайте приказ. Shift добавляет приказ в очередь.");
            GUILayout.Label("Жёлтая точка — баллистика, зелёный крест — плазма, оранжевый треугольник — ракета, синий с точкой — торпеда, линия — лазер.");
            foreach (var topic in new[] { "flight", "commands", "plans", "industry", "rating", "campaign", "reward", "persistence" })
            {
                GUILayout.Label(T("help." + topic), titleStyle);
                GUILayout.Label(T("help." + topic + ".text"));
            }
            bool hints = GUILayout.Toggle(options.hints, T("hints"));
            if (hints != options.hints) { options.hints = hints; SaveOptions(); }
            GUILayout.Label(T("report.13"));
            issue = GUILayout.TextArea(issue, 1000, GUILayout.Height(56));
            if (GUILayout.Button(T("report.14")))
            {
                try
                {
                    string path = Path.Combine(Path.GetDirectoryName(profilePath), "FS-" + DateTime.UtcNow.Ticks + ".txt");
                    File.WriteAllText(path, $"Fleet Survival {Application.version}  {Application.buildGUID}  Unity {Application.unityVersion}\n" +
                        $"P3 D/E/F/G  {waves.Phase}  tick {run.Movement.StepNumber}  {pilot.Mode}\n" +
                        issue + "\n" + workshopMessage + "\n" + ReportText());
                    feedback = path;
                }
                catch (Exception ex) when (SaveFailure(ex)) { feedback = ex.Message; }
            }
        }
    }
}
