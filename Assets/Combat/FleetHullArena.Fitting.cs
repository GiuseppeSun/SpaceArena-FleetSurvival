using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private Fit ghost;
        private string search = "";
        private readonly HashSet<long> lots = new();
        private string quote = "";
        private Action transaction;
        private bool formulas;
        private Vector2 gridScroll;

        private void DrawFitting()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(T("fitting.1"));
            int visiblePlans = 0;
            foreach (var p in Yard.Plans)
            {
                if (++visiblePlans % 9 == 0) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); }
                if (GUILayout.Button($"{(FleetHullClass)p.Hull} #{p.Id}")) EditPlan(p);
            }
            GUILayout.EndHorizontal();
            if (!Yard.Current(editing)) { GUILayout.Label(T("fitting.2")); return; }
            if (!Yard.Available(editing, draft)) EditPlan(editing);
            var hull = SurvivalCatalog.Stock.FleetHulls.Ships[editing.Hull];
            GUILayout.Label($"#{editing.Id}   r{editing.Revision}   •   {hull.Grid.x} × {hull.Grid.y}   •   {hull.Configuration.Hull.DisplayName}", titleStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(T("fitting.3"))) Suggest(FitGoal.Fire);
            if (GUILayout.Button(T("fitting.4"))) Suggest(FitGoal.Defense);
            if (GUILayout.Button(T("fitting.5"))) Suggest(FitGoal.Motion);
            if (GUILayout.Button(T("fitting.6"))) Suggest(FitGoal.Balance);
            if (GUILayout.Button(T("fitting.7"))) EditPlan(editing);
            if (ActionButton(T("fitting.8"),Yard.Active ? "Примените черновик между волнами" : null))
            {
                var saved = Yard.Confirm(editing, draft, p => outfitting.Preview(p) != null);
                feedback = saved != null ? T("fitting.9") : T("fitting.10");
                if (saved != null) EditPlan(saved);
            }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical(GUILayout.Width(440));
            if (ghost != null && (Yard.FindPart(ghost.Item) == null ||
                !Yard.Free(ghost.Item) && !draft.Any(f => f.Item == ghost.Item))) ghost = null;
            var part = ghost == null ? null : Yard.FindPart(ghost.Item);
            if (part != null)
            {
                GUILayout.Label($"#{part.Id}   {EquipmentName(part.Model)}   R{part.Rarity} L{part.Level}");
                GUILayout.BeginHorizontal();
                if (part.Module && GUILayout.Button(T("fitting.11", ghost.Rotation * 90)))
                    ghost = ghost with { Rotation = (ghost.Rotation + 1) % 4 };
                if (GUILayout.Button(T("fitting.12"))) { draft.RemoveAll(d => d.Item == part.Id); ghost = null; }
                if (GUILayout.Button(T("fitting.13"))) ghost = null;
                GUILayout.EndHorizontal();
            }
            var cells = new Dictionary<Vector2Int, Fit>();
            foreach (var f in draft.Where(f => f.Mount < 0 && f.Item != ghost?.Item))
                foreach (var offset in outfitting.Cells(f)) cells[new Vector2Int(f.X, f.Y) + offset] = f;
            var mask = ghost != null ? outfitting.Cells(ghost) : null;
            gridScroll = GUILayout.BeginScrollView(gridScroll, GUILayout.Width(432), GUILayout.Height(Math.Min(295, 35 * hull.Grid.y + 26)));
            for (int y = hull.Grid.y - 1; y >= 0; y--)
            {
                GUILayout.BeginHorizontal();
                for (int x = 0; x < hull.Grid.x; x++)
                {
                    cells.TryGetValue(new Vector2Int(x, y), out var slot);
                    bool previewCell = ghost != null && mask?.Contains(new Vector2Int(x - ghost.X, y - ghost.Y)) == true;
                    GUI.color = previewCell ? slot == null ? Aqua : Color.red : slot == null ? Color.gray : Amber;
                    if (GUILayout.Button(previewCell ? "+" : slot?.Item.ToString() ?? "·", GUILayout.Width(35), GUILayout.Height(30)))
                    {
                        if (part?.Module == true && ghost != null) ghost = ghost with { X = x, Y = y };
                        else if (slot != null) ghost = slot;
                    }
                    GUI.color = Color.white;
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            for (int i = 0; i < hull.Installations.Count; i++)
            {
                var mount = hull.Installations[i];
                GUILayout.BeginHorizontal();
                GUILayout.Label($"#{i + 1}  {mount.Calibre}  × {mount.Barrels}", GUILayout.Width(96));
                for (int b = 0; b < mount.Barrels; b++)
                {
                    var current = draft.Find(f => f.Mount == i && f.Barrel == b);
                    GUI.color = ghost?.Mount == i && ghost.Barrel == b ? Aqua : Color.white;
                    if (GUILayout.Button(current?.Item.ToString() ?? "+"))
                    {
                        if (part?.Module == false && ghost != null) ghost = new Fit(part.Id, i, b);
                        else if (current != null) ghost = current;
                    }
                    GUI.color = Color.white;
                }
                GUILayout.EndHorizontal();
            }
            if (ghost != null)
            {
                var proposal = draft.Where(f => f.Item != ghost.Item).Append(ghost).ToList();
                bool valid = Yard.Available(editing, proposal) && outfitting.Preview(editing with { Parts = proposal }) != null;
                if (!valid) GUILayout.Label(Yard.Part(ghost.Item).Module ? T("fitting.14") :
                    T("fitting.15"));
                if (GUILayout.Button(T("fitting.16")) && valid) { draft = proposal; ghost = null; }
            }
            GUILayout.Label(T("fitting.17"));
            foreach (var f in draft)
                if (GUILayout.Button($"#{f.Item}   {EquipmentName(Yard.Part(f.Item).Model)}")) ghost = f;
            GUILayout.Label(T("fitting.18"));
            foreach (var item in Yard.Stock.Where(p => !draft.Any(f => f.Item == p.Id)))
                if (GUILayout.Button($"#{item.Id}   {EquipmentName(item.Model)}   " + (item.Module ? "" : outfitting.Calibre(item).ToString())))
                    ghost = new Fit(item.Id, item.Module ? -1 : 0);
            GUILayout.EndVertical();
            GUILayout.BeginVertical();
            CompareBuild(editing, editing with { Parts = draft });
            foreach (var e in AlliesAlive.Where(e => (int)e.Hull.Class == editing.Hull))
            {
                long id = Number(e);
                GUI.enabled = !Yard.Active;
                if (GUILayout.Button(T("detail.2", id, editing.Revision)))
                {
                    bool ok = Yard.Refit(id, editing, outfitting.Apply);
                    feedback = ok ? T("fitting.19") : T("fitting.20");
                    if (ok) TrackPlan(id, editing, false);
                }
                GUI.enabled = true;
            }
            if (Yard.Active) GUILayout.Label(T("fitting.21"));
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();

            void Suggest(FitGoal goal) { draft = outfitting.Suggest(editing, goal); ghost = null; }
        }

        private void CompareBuild(Plan before, Plan after)
        {
            var a = outfitting.Preview(before, out _, out var oldStats);
            var b = outfitting.Preview(after, out var grid, out var stats);
            if (a == null || b == null) { GUILayout.Label(T("fitting.22")); return; }
            GUILayout.Label(T("fitting.23"), titleStyle);
            void Stat(string label, double x, double y) => GUILayout.Label($"{label}    {x:F2}   →   {y:F2}   ({y-x:+0.00;-0.00;0})");
            Stat("BR", a.Total, b.Total);
            Stat(T("fitting.24"), a.Fire, b.Fire);
            Stat(T("fitting.25"), a.Defense, b.Defense);
            Stat(T("fitting.26"), a.Motion, b.Motion);
            Stat(T("fitting.27"), oldStats.P3Resources.MaxHullHP, stats.P3Resources.MaxHullHP);
            Stat(T("fitting.28"), oldStats.P3Resources.MaxShieldF, stats.P3Resources.MaxShieldF);
            Stat(T("fitting.29"), oldStats.P3Resources.MaxWeaponEnergyMJ, stats.P3Resources.MaxWeaponEnergyMJ);
            Stat(T("fitting.30"), a.ShieldDps, b.ShieldDps);
            Stat(T("fitting.31"), a.HullDps, b.HullDps);
            var reference = weaponRun.Ratings.Reference(SurvivalCatalog.Stock.FleetHulls.Ships[before.Hull]).Total;
            double Seconds(double br) => Yard.RequiredWork(before, br / reference) / Yard.LineSpeed;
            Stat(T("fitting.32"), Seconds(a.Total), Seconds(b.Total));
            GUILayout.Label(b.Fire >= Math.Max(b.Defense, b.Motion) ? T("fitting.33") :
                b.Defense > b.Motion ? T("fitting.34") : T("fitting.35"));
            formulas = GUILayout.Toggle(formulas, T("fitting.36"));
            if (!formulas) return;
            GUILayout.Label(T("fitting.37"));
            GUILayout.Label(T("fitting.38"));
            GUILayout.Label(T("fitting.39", b.PowerDemand));
            GUILayout.Label(T("fitting.40", reference, Yard.LineSpeed));
            foreach (var n in grid.Neighbors) GUILayout.Label(T("fitting.41", n.First.Value, n.Second.Value, n.Sides, n.Corners));
            foreach (var effect in grid.Permanent)
                GUILayout.Label($"#{effect.Source.Value}   {effect.Original.Stat}   {effect.Original.Kind}   {effect.Value:F3}");
        }

        private void DrawInventory()
        {
            GUILayout.Label(T("detail.3", Yard.Balance, lots.Count), titleStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label(T("fitting.42"), GUILayout.Width(170));
            search = GUILayout.TextField(search, 80);
            if (GUILayout.Button(T("fitting.43"), GUILayout.Width(130))) { lots.Clear(); transaction = null; }
            GUILayout.EndHorizontal();
            bool Match(string name) => name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(T("fitting.44"))) QueueTrade(0);
            if (GUILayout.Button(T("fitting.45"))) QueueTrade(1);
            if (GUILayout.Button(T("fitting.46"))) QueueTrade(2);
            GUILayout.EndHorizontal();
            if (transaction != null)
            {
                GUILayout.Label(quote);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(T("fitting.47"))) { transaction(); transaction = null; lots.Clear(); }
                if (GUILayout.Button(T("fitting.48"))) transaction = null;
                GUILayout.EndHorizontal();
            }
            foreach (var stack in Yard.Inventory.Where(p => Match(p.Model) || Match(EquipmentName(p.Model)) || Match(p.Id.ToString()))
                .GroupBy(p => (p.Model, p.Rarity, p.Level)).ToList())
            {
                GUILayout.Label($"{EquipmentName(stack.Key.Model)}   R{stack.Key.Rarity} L{stack.Key.Level}   ×{stack.Count()}");
                foreach (var p in stack)
                {
                    bool marked = lots.Contains(p.Id);
                    bool toggle = GUILayout.Toggle(marked, T("detail.4", p.Id, p.Cost, p.Invested) +
                        (Yard.Free(p.Id) ? T("fitting.49") : station.StockIds.Contains(p.Id) ? "на базе" : T("fitting.50")));
                    if (toggle == marked) continue;
                    transaction = null;
                    if (toggle) lots.Add(p.Id); else lots.Remove(p.Id);
                }
            }
            if (GUILayout.Button("Исследования и изготовление")) SwitchDeck(7);
        }

        private string EquipmentName(string model)
        {
            var module = SurvivalCatalog.Stock.EquipmentModules.Models.FirstOrDefault(x=>x.Id.Value==model);
            if (module != null) return module.Name.Replace("B7 Test PD","ПРО").Replace("B7 Test Repair","Ремонтный комплекс");
            return model switch
            {
                "weapon.b8.test.energy" => "Плазма",
                "weapon.b8.test.ballistic" => "Корабельная пушка",
                "weapon.b8.test.beam.pulse" => "Импульсный лазер",
                "weapon.b8.test.beam.continuous" => "Непрерывный лазер",
                "weapon.b8.test.beam.charged" => "Зарядный лазер",
                "weapon.b8.test.burst" => "Орудие серийного огня",
                "weapon.b8.test.sequential" => "Последовательный залп",
                "weapon.b6.test.missile" => "Ракетная установка",
                "weapon.b6.test.torpedo" => "Торпедный аппарат",
                _ => model.Replace("weapon.b4.test.","Учебная установка ").ToUpperInvariant()
            };
        }

        private void DrawCatalog()
        {
            catalogType = GUILayout.Toolbar(catalogType,new[]{"Оружие","Модули","ПРО и ремонт"});
            GUILayout.BeginHorizontal();
            GUILayout.Label("Поиск", GUILayout.Width(90));
            search = GUILayout.TextField(search,80);
            if (GUILayout.Button("Сброс",GUILayout.Width(100))) search = "";
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Технология",titleStyle,GUILayout.Width(245),GUILayout.Height(32));
            GUILayout.Label("Совместимость и характеристики",titleStyle,GUILayout.Height(32));
            GUILayout.EndHorizontal();
            foreach (var key in outfitting.Catalog)
            {
                var recipe = Yard.RecipeFor(key);
                if (recipe == null) continue;
                var module = SurvivalCatalog.Stock.EquipmentModules.Models.FirstOrDefault(m=>m.Id.Value==key);
                if ((module == null ? 0 : module.Functional == null ? 1 : 2) != catalogType) continue;
                string name = EquipmentName(key);
                if ((name+" "+key).IndexOf(search,StringComparison.OrdinalIgnoreCase)<0) continue;
                bool known = Yard.Known(key);
                GUILayout.BeginHorizontal();
                GUILayout.Label(name,GUILayout.Width(245));
                if (module == null)
                {
                    var g = SurvivalCatalog.Stock.P3Weapons.Models.Single(m=>m.Id.Value==key);
                    GUILayout.Label($"{g.Calibre}   /   Щит {g.BaseStats.ShieldDamageF:N0}   ·   Корпус {g.BaseStats.HullDamageHP:N0}   ·   {g.BaseStats.ShotCostMJ:0} МДж");
                }
                else
                {
                    string allowed = string.Join("  ",Enum.GetValues(typeof(FleetHullClass)).Cast<FleetHullClass>()
                        .Where(c=>module.Allows((P3ModuleCarrier)c)));
                    GUILayout.Label($"{module.Mask(0).Count} кл.    /    {allowed}");
                }
                decimal cost = known ? recipe.Cost : recipe.Research;
                string reason = !known && recipe.Parent != null && !Yard.Known(recipe.Parent)
                    ? "Сначала изучите "+EquipmentName(recipe.Parent) : CostReason(cost);
                if (ActionButton((known ? "Изготовить" : "Изучить")+$"    {cost:N0} МЛ",reason,GUILayout.Width(195)))
                {
                    bool ok = known ? Yard.Make(key) != null : Yard.Research(key);
                    feedback = ok ? (known ? "На складе  /  " : "Изучено  /  ") + name : T("ui2");
                    show?.Sound?.Signal(ok);
                }
                GUILayout.EndHorizontal();
            }
        }

        private void TradeResult(bool success) => feedback = success ? T("fitting.56") : T("fitting.57");

        private void QueueTrade(int action)
        {
            transaction = null;
            var items = Yard.Inventory.Where(p => lots.Contains(p.Id)).ToArray();
            if (items.Length == 0 || items.Length != lots.Count || items.Any(p => !Yard.Free(p.Id)) ||
                action == 0 && (items.Length != 1 || !items[0].Module) ||
                action == 1 && (items.Length != 3 || !items[0].Module || items[0].Rarity >= 4 ||
                    items.Any(p => p.Model != items[0].Model || p.Rarity != items[0].Rarity)))
            { feedback = T("fitting.58"); return; }
            if (action is 0 or 1 && !SurvivalCatalog.Stock.EquipmentModules.Models
                .Single(m=>m.Id.Value==items[0].Model).Permanent.Any(e=>e.Value>0))
            {
                feedback="У модуля нет постоянных бонусов для усиления";
                return;
            }
            quote = string.Join(", ", items.Select(p => "#" + p.Id)) + "   " +
                (action == 0 ? T("fitting.59", Yard.UpgradeQuote(items[0])) : action == 1 ?
                T("fitting.60", items[0].Rarity + 1, items.Max(p => p.Level)) : T("fitting.61", items.Sum(P3Workshop.Refund)));
            transaction = () =>
            {
                if (items.Any(p => Yard.FindPart(p.Id) != p || !Yard.Free(p.Id))) { TradeResult(false); return; }
                if (action == 0) TradeResult(Yard.Upgrade(items[0].Id));
                else if (action == 1) TradeResult(Yard.Merge(items.Select(p => p.Id).ToArray()) != null);
                else
                {
                    var skipped = items.Where(p => !Yard.Recycle(p.Id)).Select(p => p.Id).ToArray();
                    feedback = T("fitting.62", items.Length - skipped.Length, items.Length);
                    if (skipped.Length > 0) feedback += T("fitting.63") + string.Join(", ", skipped);
                }
                if (editing != null && !Yard.Available(editing, draft)) EditPlan(editing);
            };
        }
    }
}
