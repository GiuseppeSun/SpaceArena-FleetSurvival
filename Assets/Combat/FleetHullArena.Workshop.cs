using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private P3Outfitting outfitting;
        private P3Workshop Yard => outfitting.Workshop;
        private Plan editing;
        private List<Fit> draft;
        private Vector2 workshopScroll;
        private int workshopHull, recipeIndex;
        private long demoWave;
        private string workshopMessage = "";
        private readonly Dictionary<long, (Plan plan, double ratio)> durations = new();

        private void StartWorkshop()
        {
            var id = ships[0].Motor.Snapshot.Id;
            outfitting = new P3Outfitting(run, weaponRun, id, survival: alphaGame);
            EditPlan(Yard.Plans.First());
            Result(Yard.Refit(id.Value, editing, outfitting.Apply));
            BindWorkshop();
        }

        private readonly HashSet<long> retired = new();

        private void RetireViews()
        {
            if (retired.Count == 0) return;
            for (int i = ships.Count - 1; i >= 0; i--)
            {
                var entry = ships[i];
                long id = Number(entry);
                if (!retired.Contains(id)) continue;
                run.RetireLoss(entry.Motor.Snapshot.Id);
                outfitting.ForgetLoss(id);
                chosen.Remove(id);
                if (i < selected) selected--;
                if (i == lastCarrierIndex) lastCarrierIndex = -1;
                else if (i < lastCarrierIndex) lastCarrierIndex--;
                // Only meshes allocated by the arena belong to this lifetime.
                foreach (var filter in entry.View.GetComponentsInChildren<MeshFilter>(true))
                    if (meshes.Remove(filter.sharedMesh)) Destroy(filter.sharedMesh);
                entry.View.gameObject.SetActive(false);
                Destroy(entry.View.gameObject);
                ships.RemoveAt(i);
            }
            selected = Mathf.Clamp(selected,0,Math.Max(0,ships.Count-1));
            retired.Clear();
        }

        private void BindWorkshop()
        {
            retired.Clear();
            run.Destroyed += loss =>
            {
                Yard.Lost(loss.After.Id.Value);
                if (options != null && loss.After.Id != run.ProtectedBase) retired.Add(loss.After.Id.Value);
            };
            run.StepCompleted += AdvanceWorkshop;
        }

        private const int WorkshopCapacity = 12;
        private void AdvanceWorkshop() => Yard.Advance(.02, WorkshopCapacity, DurationRatio, LaunchWorkshopShip);

        private void VerifyWorkshop()
        {
            try
            {
                foreach (string key in new[] { "targeting", "drive", "shield", "reactor" })
                {
                    string model = "module.b9.test." + key;
                    if (!Yard.Research(model) || Yard.Make(model) == null)
                        throw new System.InvalidOperationException(model);
                }
                var before = outfitting.Preview(editing);
                foreach (FitGoal goal in System.Enum.GetValues(typeof(FitGoal)))
                {
                    var times = new List<double>();
                    var clock = new System.Diagnostics.Stopwatch();
                    for (int i = 0; i < 53; i++)
                    {
                        clock.Restart();
                        draft = outfitting.Suggest(editing, goal);
                        clock.Stop();
                        if (i >= 3) times.Add(clock.Elapsed.TotalMilliseconds);
                    }
                    times.Sort();
                    double p95 = times[47];
                    var after = outfitting.Preview(editing with { Parts = draft });
                    double gain = P3Outfitting.Score(after, goal) / P3Outfitting.Score(before, goal) - 1;
                    Debug.Log($"D3 {goal} gain={gain:P3} p95={p95:F3} ms");
                    if (!double.IsFinite(gain) || gain < .01 || p95 > 250)
                        throw new System.InvalidOperationException(goal.ToString());
                }
                var saved = Yard.Confirm(editing, draft, p => outfitting.Preview(p) != null);
                var id = ships[0].Motor.Snapshot.Id;
                if (saved == null || !Yard.Refit(id.Value, saved, outfitting.Apply) ||
                    System.Math.Abs(weaponRun.Ratings.Read(id).Total - outfitting.Preview(saved).Total) > .001)
                    throw new System.InvalidOperationException("Refit BR");
                EditPlan(saved);
                Debug.Log("WORKSHOP-PASS");
                Application.Quit(0);
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"WORKSHOP-FAIL {ex}");
                Application.Quit(1);
            }
        }

        private void EditPlan(Plan plan)
        {
            ghost = null;
            editing = plan;
            draft = plan?.Parts.ToList();
        }

        private void Result(bool ok)
        {
            show?.Sound?.Signal(ok);
            workshopMessage = ok ? T("ui1") : T("ui2");
        }

        private double DurationRatio(Plan plan)
        {
            if (durations.TryGetValue(plan.Id, out var cached) && cached.plan.Revision == plan.Revision)
                return cached.ratio;
            var hull = SurvivalCatalog.Stock.FleetHulls.Ships[plan.Hull];
            double ratio = outfitting.Preview(plan).Total / weaponRun.Ratings.Reference(hull).Total;
            durations[plan.Id] = (plan, ratio);
            return ratio;
        }

        private long LaunchWorkshopShip(Plan plan)
        {
            var hull = SurvivalCatalog.Stock.FleetHulls.Ships[plan.Hull];
            // Reuse existing launch berths. A blocked order stays ready.
            int berth = 1;
            Vector3 position;
            do
            {
                if (berth > WorkshopCapacity) return 0;
                position = new Vector3(0, 0, 600 - berth++ * 1200);
            } while (!run.Movement.IsSpawnFree(position, Quaternion.identity, hull.Configuration.Hull.Motion, waveObstacles));
            var pose = new ShipKinematics(position, Quaternion.identity, Vector3.zero, Vector3.zero);
            var entry = SpawnDiagnosticHull(hull, pose, ShipSide.Player);
            long id = entry.Motor.Snapshot.Id.Value;
            if (!outfitting.EquipNew(id, plan)) throw new System.InvalidOperationException("Invalid shipyard loadout");
            if (waves != null) ConfigureWaveAi(entry);
            if (options != null)
            {
                TrackPlan(id, plan, true);
                WatchBattery(entry);
            }
            return id;
        }

        private void UpdateWorkshop()
        {
            if (waves?.Phase == P3RunPhase.Finished) return;
            if (options == null) run.AdvanceFrame(Time.unscaledDeltaTime);
            else { UpdateBattle(); RetireViews(); }
            weaponTrails?.Render();
            foreach (var entry in ships)
            {
                var pose = entry.Motor.Snapshot.Kinematics;
                entry.View.transform.SetPositionAndRotation(pose.Position, pose.Orientation);
                if (entry.Motor.Snapshot.Resources.LifeStatus == ShipLifeStatus.Destroyed)
                    entry.View.gameObject.SetActive(false);
            }
            if (options != null) RenderPilotCamera();
        }

        private void DrawWorkshop()
        {
            GUILayout.BeginArea(options == null ? new Rect(12, 12, Mathf.Min(700, Screen.width - 24), Screen.height - 24) : YardArea, GUI.skin.box);
            GUILayout.Label(T("header", Yard.Balance, T(Yard.Active ? "battle" : "prep"), workshopMessage));
            workshopScroll = GUILayout.BeginScrollView(workshopScroll);
            GUILayout.BeginHorizontal();
            if (waves?.Phase != P3RunPhase.Finished && GUILayout.Button(run.Movement.Paused ? T("ui3") : T("ui4"))) TogglePause();
            if (waves != null) DrawWaveActions();
            else if (GUILayout.Button(Yard.Active ? "Завершить тестовую волну" : "Вызвать тестовую волну"))
            {
                if (Yard.Active) Result(Yard.Kill(demoWave) && Yard.Complete());
                else
                {
                    var br = weaponRun.Ratings.Reference(SurvivalCatalog.Stock.FleetHulls.Ships[6]).Freeze();
                    demoWave++;
                    Result(Yard.Call(demoWave, new Dictionary<long, FrozenRating> { [demoWave] = br }, br.Units));
                }
            }
            if (GUILayout.Button(T("ui5"))) Result(Yard.Accelerate());
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label(T("ui6", Yard.MaxHull - Yard.Damage, Yard.MaxHull));
            if (options == null && GUILayout.Button("Урон 200 000")) Yard.HitBase(200000);
            if (GUILayout.Button(T("ui7"))) Result(Yard.Repair(100000));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            var upgrades = new[] { T("ui8"), T("ui9"), T("ui10"), T("ui11"), T("ui12") };
            for (int i = 0; i < upgrades.Length; i++)
                if (GUILayout.Button($"{upgrades[i]} ×{Yard.Multiplier(i):F2}")) Result(Yard.Improve(i));
            GUILayout.EndHorizontal();
            DrawYard();
            if (options == null)
            {
                if (editing != null) DrawWorkshopDraft();
                DrawWorkshopStock();
            }
            if (editing != null && !Yard.Available(editing, draft)) EditPlan(editing);
            if (waves != null) DrawProfile();
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawYard()
        {
            if (options != null) Section("Производственные линии");
            workshopHull = GUILayout.Toolbar(workshopHull, new[] { "F", "D", "C", "U", "O", "E", "A" });
            GUILayout.BeginHorizontal();
            int cost = P3Workshop.Offers[workshopHull].Price;
            if (ActionButton($"Право +1  ({Yard.Rights(workshopHull)})  /  {cost:N0} МЛ",CostReason(cost))) Result(Yard.BuyRight(workshopHull));
            if (ActionButton($"Линия +1   /   {Yard.LinePrice(workshopHull):N0} МЛ",CostReason(Yard.LinePrice(workshopHull)))) Result(Yard.BuyLine(workshopHull));
            if (GUILayout.Button(T("ui15"))) EditPlan(Yard.Create(workshopHull));
            GUILayout.EndHorizontal();
            DrawLines();
            foreach (var p in Yard.Plans.ToArray())
            {
                GUILayout.BeginHorizontal();
                int count = AlliesAlive.Count(e => Yard.Assigned(Number(e)) == p.Id);
                if (GUILayout.Button($"{(FleetHullClass)p.Hull} #{p.Id}   {count} / {p.Desired}   Δ {Math.Max(0, p.Desired - count)}"))
                {
                    EditPlan(p);
                    if (options != null) SwitchDeck(2);
                }
                if (GUILayout.Button("−")) ChangeSchedule(p, p.Desired - 1, p.Priority);
                if (ActionButton("+", Yard.Plans.Where(t=>t.Hull==p.Hull).Sum(t=>t.Desired)>=Yard.Rights(p.Hull) ? "Нужно ещё одно право на корпус" : null)) ChangeSchedule(p, p.Desired + 1, p.Priority);
                if (GUILayout.Button(T("ui20", p.Priority))) ChangeSchedule(p, p.Desired, p.Priority == 1 ? -1 : p.Priority + 1);
                if (ActionButton(T("ui21"), Yard.Active ? "Между волнами" : null))
                {
                    var copy = Yard.Copy(p, out var missing);
                    if (copy != null) EditPlan(copy);
                    workshopMessage = copy == null ? T("ui22") : T("ui23", missing.Count);
                }
                if (ActionButton(T("ui24"), Yard.Active || p.Desired>0 || Yard.Occupied(p.Id)>0 ? "Сначала обнулите заказ и освободите пресет" : null))
                {
                    Result(Yard.Delete(p));
                    if (!Yard.Current(editing)) EditPlan(Yard.Plans.FirstOrDefault());
                }
                GUILayout.EndHorizontal();
            }
            if (options != null && ActionButton($"Ускорить все линии    /    {Yard.SpeedPrice:N0} МЛ",CostReason(Yard.SpeedPrice))) Result(Yard.Accelerate());
        }

        private void DrawLines()
        {
            var plans = Yard.Plans.Where(p => p.Hull == workshopHull).ToList();
            int live = AlliesAlive.Count(e => (int)e.Hull.Class == workshopHull);
            int desired = plans.Sum(p => p.Desired);
            GUILayout.Label(T("workshop.1", live, desired, Math.Max(0, desired - live), Yard.LineSpeed, Yard.LiveCount));
            int index = 0;
            foreach (var line in Yard.Lines.Where(l => l.Hull == workshopHull))
            {
                var order = plans.Find(p => p.Id == line.Order);
                string status = line.Paused ? T("ui17") : line.Ready ? T("ui18") : T("ui19");
                GUILayout.BeginHorizontal();
                GUILayout.Label($"№{++index}", GUILayout.Width(42));
                if (order == null) GUILayout.Label(T("workshop.2"));
                else
                {
                    double total = Yard.RequiredWork(order, DurationRatio(order));
                    GUILayout.Label(T("workshop.3", line.Order, line.Work, total, line.Work / total, Math.Max(0, total - line.Work) / Yard.LineSpeed));
                }
                if (GUILayout.Button(status, GUILayout.Width(175))) line.Paused = !line.Paused;
                GUILayout.EndHorizontal();
            }
        }

        private void ChangeSchedule(Plan plan, int count, int priority)
        {
            var updated = Yard.Schedule(plan, count, priority);
            Result(updated != null);
            if (updated != null && editing == plan) editing = updated;
        }

        private void DrawWorkshopDraft()
        {
            var preview = outfitting.Preview(editing with { Parts = draft });
            GUILayout.Label(T("ui25", editing.Id, outfitting.Preview(editing).Total, preview?.Total));
            GUILayout.BeginHorizontal();
            var labels = new[] { T("ui26"), T("ui27"), T("ui28"), T("ui29") };
            for (int i = 0; i < labels.Length; i++)
                if (GUILayout.Button(labels[i])) draft = outfitting.Suggest(editing, (FitGoal)i);
            GUILayout.EndHorizontal();
            foreach (var fit in draft.ToArray())
                if (GUILayout.Button(T("ui30", Yard.Part(fit.Item).Model, fit.Item))) draft.Remove(fit);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(T("ui31"))) EditPlan(editing);
            if (GUILayout.Button(T("ui32")))
            {
                var saved = Yard.Confirm(editing, draft, p => outfitting.Preview(p) != null);
                Result(saved != null);
                if (saved != null) EditPlan(saved);
            }
            GUILayout.EndHorizontal();
            foreach (var entry in ships.Where(e => (int)e.Hull.Class == editing.Hull && Yard.Assigned(e.Motor.Snapshot.Id.Value) != 0))
            {
                long id = entry.Motor.Snapshot.Id.Value;
                if (GUILayout.Button(T("ui33", id)))
                    Result(Yard.Refit(id, editing, outfitting.Apply));
            }
        }

        private void DrawWorkshopStock()
        {
            string[] catalog = outfitting.Catalog.ToArray();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("‹")) recipeIndex = (recipeIndex + catalog.Length - 1) % catalog.Length;
            string model = catalog[recipeIndex];
            GUILayout.Label(model);
            if (GUILayout.Button("›")) recipeIndex = (recipeIndex + 1) % catalog.Length;
            if (Yard.Known(model))
            {
                if (GUILayout.Button(T("ui34"))) Result(Yard.Make(model) != null);
            }
            else if (GUILayout.Button(T("ui35"))) Result(Yard.Research(model));
            GUILayout.EndHorizontal();
            foreach (var part in Yard.Stock.ToArray())
            {
                GUILayout.BeginHorizontal();
                if (!Yard.Stock.Any(x => x.Id == part.Id))
                {
                    GUILayout.EndHorizontal();
                    continue;
                }
                GUILayout.Label($"#{part.Id} {part.Model} R{part.Rarity} L{part.Level}");
                if (editing != null && GUILayout.Button(T("ui36")))
                {
                    var fit = outfitting.Positions(editing, part).FirstOrDefault(f =>
                        draft.All(d => d.Item != part.Id) && outfitting.Preview(editing with { Parts = draft.Append(f).ToArray() }) != null);
                    Result(fit != null);
                    if (fit != null) draft.Add(fit);
                }
                if (part.Module && GUILayout.Button(T("ui37"))) Result(Yard.Upgrade(part.Id));
                if (part.Module && GUILayout.Button("3 → 1"))
                    Result(Yard.Merge(Yard.Stock.Where(x => x.Model == part.Model && x.Rarity == part.Rarity)
                        .OrderByDescending(x => x.Id == part.Id).Take(3).Select(x => x.Id).ToArray()) != null);
                if (GUILayout.Button(T("ui38"))) Result(Yard.Recycle(part.Id));
                GUILayout.EndHorizontal();
            }
        }
    }
}
