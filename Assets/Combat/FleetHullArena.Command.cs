using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private int page, hierarchy, scope, classFilter, planFilter;
        private P3GroupId division;
        private readonly HashSet<long> chosen = new();
        private Vector2 panelScroll, boxStart;
        private bool dragging, planning, positioned, allQueues, ranges, cones, defense, repairs;
        private Vector3 destination;
        private float altitude;
        private long targetId, anchorId;
        private string feedback = "";
        private P3FleetGroups Teams => weaponRun.Ai.FleetGroups;
        private IEnumerable<Entry> AlliesAlive => ships.Where(e => e.Motor.Snapshot.Side == ShipSide.Player &&
            e.Motor.Snapshot.Resources.LifeStatus == ShipLifeStatus.Alive);
        private static long Number(Entry e) => e.Motor.Snapshot.Id.Value;
        private IEnumerable<Entry> Chosen => AlliesAlive.Where(e => chosen.Contains(Number(e)));
        private Entry Living(long id) => ships.Find(e => Number(e) == id &&
            e.Motor.Snapshot.Resources.LifeStatus == ShipLifeStatus.Alive);
        private bool FleetOpen => yardOpen && page == 1;
        private Rect Deck => new(page==1 ? 12 : (Width-1000)/2,112,page==1 ? 438 : 1000,Mathf.Min(Height-124,page switch {0 => 425, 3 => 480, 6 => 550, 7 => 610, 8 => 450, _ => 840}));
        private bool ShiftHeld => Keyboard.current?.shiftKey.isPressed == true;
        private bool CtrlHeld => Keyboard.current?.ctrlKey.isPressed == true;

        private void SwitchDeck(int next)
        {
            if (yardOpen && page == next) { ClosePanels(); return; }
            OpenPanel(false);
            feedback = workshopMessage = "";
            confirmEnd = false;
            transaction = null;
            page = next;
            panelScroll = default;
            if (page == 1 && !division.IsValid && pilot.SelectedCarrier.IsValid)
                division = Teams.GroupOf(pilot.SelectedCarrier);
            if (page == 1 && chosen.Count == 0 && pilot.SelectedCarrier.IsValid &&
                ships[selected].Motor.Snapshot.Side == ShipSide.Player)
                chosen.Add(pilot.SelectedCarrier.Value);
        }

        private static readonly string[] Pages = { "Верфь","Флот","Мастерская","Склад","Сводка","Справка","База","Исследования","Профиль" };
        private void DrawNavigation()
        {
            if (settings || pilot.InputActive) return;
            Fill(0,64,Width,43,Ink);
            int[] order = {6,0,2,3,7,1,4,8,5};
            float x=12;
            foreach (int i in order)
            {
                if (demoLive && i != 1 && i != 5) continue;
                float width = i==7 ? 129 : i==2 ? 110 : 84;
                if (Chip(x,70,width,Pages[i],yardOpen && page==i)) SwitchDeck(i);
                x+=width+3;
            }
            if (Chip(Width-204,70,100,"Настройки")) OpenPanel(true);
            if (!demoLive && waves.Phase != P3RunPhase.Finished && Chip(Width-100,70,88,"В меню")) RestartScene(0);
        }

        private void DrawDeck()
        {
            if (page == 1) DrawTactics();
            Fill(Deck.x, Deck.y, Deck.width, Deck.height, Ink);
            Fill(Deck.x,Deck.y,Deck.width,2,Aqua);
            GUILayout.BeginArea(Deck, GUI.skin.box);
            GUILayout.BeginHorizontal();
            GUILayout.Label(Pages[page].ToUpperInvariant(),titleStyle,GUILayout.Width(page==1 ? 80:210),GUILayout.Height(30));
            GUI.contentColor = Amber;
            GUILayout.Label(string.IsNullOrEmpty(feedback) ? workshopMessage : feedback,GUILayout.ExpandWidth(true));
            GUI.contentColor = Color.white;
            if (GUILayout.Button("Закрыть",GUILayout.Width(90))) ClosePanels();
            GUILayout.EndHorizontal();
            panelScroll = GUILayout.BeginScrollView(panelScroll);
            switch (page)
            {
                case 0: DrawYard(); break;
                case 1: DrawRoster(); break;
                case 2: DrawFitting(); break;
                case 3: DrawInventory(); break;
                case 4: DrawReport(); break;
                case 5: DrawGuide(); break;
                case 6: DrawBase(); break;
                case 7: DrawCatalog(); break;
                case 8:
                    Section("Развитие между забегами");
                    if (progress.Active || progress.HasOpenSlot) GUILayout.Label("Метаулучшения откроются после завершения забега.");
                    DrawProfile();
                    break;
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawRoster()
        {
            chosen.RemoveWhere(id => Living(id) == null);
            var team = Teams.Capture(division);
            var list = AlliesAlive.ToList();
            var plans = Yard.Plans.Select(p => p.Id).ToArray();
            hierarchy = GUILayout.Toolbar(hierarchy, new[] { T("command.2"), T("command.3"), T("command.4") });
            GUILayout.BeginHorizontal();
            classFilter = GUILayout.Toolbar(classFilter, new[] { "*", "F", "D", "C", "U", "O", "E", "A" });
            planFilter = Mathf.Clamp(planFilter, 0, plans.Length);
            if (GUILayout.Button(planFilter == 0 ? T("command.5") : $"#{plans[planFilter - 1]}"))
                planFilter = (planFilter + 1) % (plans.Length + 1);
            GUILayout.EndHorizontal();
            var visible = list.Where(e => (classFilter == 0 || (int)e.Hull.Class + 1 == classFilter) &&
                (planFilter == 0 || Yard.Assigned(Number(e)) == plans[planFilter - 1])).ToList();
            long KeyOf(Entry e) => hierarchy == 0 ? (int)e.Hull.Class : hierarchy == 1 ?
                Yard.Assigned(Number(e)) : Teams.GroupOf(e.Motor.Snapshot.Id).Value;
            var keys = hierarchy == 2 ? Teams.GroupIds().Select(id => id.Value).Prepend(0L) :
                visible.Select(KeyOf).Distinct().OrderBy(k => k);
            foreach (long key in keys.ToArray())
            {
                var bucket = visible.Where(e => KeyOf(e) == key).ToArray();
                var label = hierarchy == 0 ? ((FleetHullClass)key).ToString() : hierarchy == 1 ?
                    T("command.6", key) : key == 0 ? T("command.7") : Teams.Capture(new P3GroupId(key)).Name;
                if (GUILayout.Button($"{label}   ·   {bucket.Length}"))
                {
                    if (hierarchy == 2) { division = new P3GroupId(key); scope = key > 0 ? 1 : 0; }
                    Choose(bucket);
                }
                GUILayout.BeginHorizontal();
                for (int i = 0; i < bucket.Length; i++)
                {
                    if (i > 0 && i % 4 == 0) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); }
                    var e = bucket[i];
                    GUI.color = chosen.Contains(Number(e)) ? Aqua : Color.white;
                    if (GUILayout.Button($"{e.Hull.Class} #{Number(e)}")) Choose(new[] { e });
                    GUI.color = Color.white;
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.Label(T("command.8"));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(T("command.9")))
            {
                division = Teams.Create(ShipSide.Player, T("command.10", Teams.Count + 1), Groups[Teams.Count % 3]);
                Teams.SetMetadata(division, T("command.11", division.Value), Groups[Teams.Count % 3]);
                hierarchy = 2;
            }
            if (GUILayout.Button(team?.Name ?? T("command.12")))
            {
                var ids = Teams.GroupIds();
                if (ids.Length > 0) division = ids[(Array.IndexOf(ids, division) + 1) % ids.Length];
            }
            GUILayout.EndHorizontal();
            team = Teams.Capture(division);
            if (team != null)
            {
                GUI.color = Groups[(int)((team.Id.Value - 1 + options.groupColor) % 3)];
                GUILayout.Label(T("command.13", team.Flagship.Value, team.Leader.Value, team.Slots.Length));
                GUI.color = Color.white;
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(T("command.14"))) ApplyMembers(true);
                if (GUILayout.Button(T("command.15"))) ApplyMembers(false);
                if (GUILayout.Button(T("command.16"))) Reply(chosen.Count == 1 && Teams.AssignFlagship(division, new InstanceId(chosen.First())));
                if (GUILayout.Button(T("command.17"))) Choose(list.Where(e => Teams.GroupOf(e.Motor.Snapshot.Id) == division));
                GUILayout.EndHorizontal();
            }
            scope = GUILayout.Toolbar(scope, new[] { T("command.18", chosen.Count), team?.Name ?? T("command.19"), T("command.20") });
            GUILayout.Label(scope == 0 ? string.Join("  ", chosen.Select(id => "#" + id)) :
                scope == 1 ? team?.Name ?? T("command.21") : T("command.22"));
            GUILayout.Label(T("command.23"));
            if (GUILayout.Button(pickingTarget ? T("command.24") : T("command.25"))) pickingTarget = !pickingTarget;
            if (GUILayout.Button(T("detail.1", targetId)))
            {
                var ids = ships.Where(e => Living(Number(e)) != null).Select(Number).ToArray();
                if (ids.Length > 0) targetId = ids[(Array.IndexOf(ids, targetId) + 1) % ids.Length];
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(T("command.26"))) SendOrder(P3OrderKind.AttackEnemies);
            if (ActionButton(T("command.27"),Living(targetId)?.Motor.Snapshot.Side != ShipSide.Enemy ? "Укажите противника на карте" : null)) SendOrder(P3OrderKind.AttackTarget);
            if (ActionButton(T("command.28"),Living(targetId) == null ? "Укажите корабль на карте" : null)) SendOrder(P3OrderKind.Follow);
            if (ActionButton(T("command.29"),Living(targetId)?.Motor.Snapshot.Side != ShipSide.Player ? "Укажите союзника на карте" : null)) SendOrder(P3OrderKind.Protect);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(T("command.30")))
            {
                anchorId = scope == 1 ? team?.Leader.Value ?? 0 : (scope == 2 ? list : Chosen).Select(Number).FirstOrDefault();
                planning = anchorId != 0;
                positioned = false;
                altitude = 0;
                feedback = planning ? T("command.31") : T("command.32");
            }
            if (GUILayout.Button(T("command.33"))) Dispatch(default, true);
            GUILayout.EndHorizontal();
            if (planning)
            {
                GUILayout.Label(T("command.34", anchorId, altitude, destination));
                altitude = GUILayout.HorizontalSlider(altitude, -5000, 5000);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(T("command.35")))
                {
                    if (positioned) SendOrder(P3OrderKind.MoveTo);
                    else feedback = T("command.31");
                }
                if (GUILayout.Button(T("command.36"))) planning = false;
                GUILayout.EndHorizontal();
            }
            GUILayout.BeginHorizontal();
            ranges = GUILayout.Toggle(ranges, T("command.37"));
            cones = GUILayout.Toggle(cones, T("command.38"));
            defense = GUILayout.Toggle(defense, T("command.39"));
            repairs = GUILayout.Toggle(repairs, T("command.40"));
            GUILayout.EndHorizontal();
            allQueues = GUILayout.Toggle(allQueues, T("command.41"));
            foreach (var e in allQueues ? list : Chosen)
            {
                var orders = weaponRun.Ai.CaptureOrders(e.Motor.Snapshot.Id);
                if (orders.HasValue)
                {
                    var q = orders.Value;
                    var active = q.Active;
                    if (active.Id == 0 && q.Queue.Count == 0)
                    {
                        var group = Teams.Capture(Teams.GroupOf(e.Motor.Snapshot.Id));
                        active = group?.Active ?? default;
                        if (active.Id == 0) active = Teams.CaptureFleetQueue(ShipSide.Player).FirstOrDefault();
                    }
                    GUILayout.Label($"#{Number(e)}   {T(active.Source.ToString())}  " +
                        (active.Id == 0 ? "" : OrderText(active)) + "   " + T(q.Suppression.ToString()));
                    PrintQueue(q.Queue);
                }
            }
            foreach (var id in Teams.GroupIds())
            {
                if (!allQueues && id != division) continue;
                var group = Teams.Capture(id);
                GUILayout.Label(group.Name + "   " + OrderText(group.Active));
                PrintQueue(group.Orders);
            }
            GUILayout.Label(T("command.42"));
            PrintQueue(Teams.CaptureFleetQueue(ShipSide.Player));
        }

        private string OrderText(P3Order o) => o.Id == 0 ? T("Default") : T(o.Kind.ToString()) +
            (o.Kind == P3OrderKind.MoveTo ? " " + o.Point : o.Target.IsValid ? " #" + o.Target.Value : "");

        private void PrintQueue(IEnumerable<P3Order> queue)
        {
            int index = 0;
            foreach (var order in queue) GUILayout.Label($"    {++index}. {OrderText(order)}");
        }

        private void Choose(IEnumerable<Entry> entries)
        {
            var batch = entries.ToList();
            if (!ShiftHeld && !CtrlHeld) chosen.Clear();
            foreach (var e in batch)
                if (CtrlHeld) chosen.Remove(Number(e)); else chosen.Add(Number(e));
            if (batch.Count > 0 && !pilot.PilotedCarrier.IsValid && !CtrlHeld)
            {
                Select(ships.IndexOf(batch[0]));
                if (pilot.Mode == P3CameraMode.ShipFollow) FollowPilotSelection();
            }
            planning = false;
        }

        private void ApplyMembers(bool add)
        {
            int accepted = 0;
            foreach (var e in Chosen)
            {
                var id = e.Motor.Snapshot.Id;
                if (add ? Teams.GroupOf(id).IsValid ? Teams.Transfer(division, id) : Teams.Add(division, id)
                    : Teams.Remove(division, id)) accepted++;
            }
            feedback = T("command.43", accepted, chosen.Count);
        }

        private void Reply(bool ok)
        {
            show?.Sound?.Signal(ok);
            feedback = ok ? T("command.44") : T("command.45");
        }

        private void SendOrder(P3OrderKind kind)
        {
            bool target = kind is P3OrderKind.AttackTarget or P3OrderKind.Protect or P3OrderKind.Follow;
            if (target && Living(targetId) == null) { Reply(false); return; }
            Dispatch(new P3OrderRequest(kind, target ? new InstanceId(targetId) : default,
                kind == P3OrderKind.MoveTo ? destination : default), false);
        }

        private void Dispatch(P3OrderRequest request, bool cancel)
        {
            var mode = ShiftHeld ? P3OrderMode.Append : P3OrderMode.Replace;
            bool ok;
            if (scope == 2) ok = cancel ? Teams.CancelFleet(ShipSide.Player) : Teams.IssueFleet(ShipSide.Player, request, mode);
            else if (scope == 1) ok = cancel ? Teams.CancelGroup(division) : Teams.IssueGroup(division, request, mode);
            else
            {
                var ids = Chosen.Select(e => e.Motor.Snapshot.Id).ToArray();
                int count = ids.Count(id => cancel ? weaponRun.Ai.CancelOrders(id) : weaponRun.Ai.IssueOrder(id, request, mode));
                if (count > 0 && count < ids.Length) { feedback = T("command.46", count, ids.Length); return; }
                ok = count > 0;
            }
            Reply(ok);
            if (!ok && !cancel && request.Kind == P3OrderKind.MoveTo) feedback = T("outOfBounds");
            if (ok) planning = false;
        }
    }
}
