using System.Linq;
using FleetSurvival.Core;
using UnityEngine;
using UnityEngine.Profiling;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private static readonly Color Ink = new(.046f,.064f,.083f,.98f);
        private static readonly Color Aqua = new(.36f,.81f,.86f);
        private static readonly Color Amber = new(1, .72f, .31f);
        private static readonly Color[] Allies = { Aqua, new(.44f,.83f,.63f), new(.7f, .75f, 1) };
        private static readonly Color[] Enemies = { new(1, .4f, .37f), Amber, new(1, .49f, .8f) };
        private static readonly Color[] Groups = { new(.76f, .54f, 1), Amber, new(.6f, 1, .32f) };
        private GUIStyle caption, titleStyle;
        private Vector2 settingsScroll;
        private float UiScale => Mathf.Min(options.scale, Screen.width / 1070f, Screen.height / 540f);
        private float Width => Screen.width / UiScale;
        private float Height => Screen.height / UiScale;
        private Rect YardArea => Deck;

        private bool OverHud(Vector2 point)
        {
            if (hidden) return false;
            float y = (Screen.height - point.y) / UiScale;
            if (FleetOpen) return y < 112 || point.x / UiScale < Deck.xMax;
            return Modal || y < 110 || y > Height - 150 ||
                diagnostics && point.x / UiScale > Width - 315 && y < 350 ||
                !progress.Active && resumePath != null && y < 120 && point.x / UiScale < 370;
        }

        private static void Fill(float x, float y, float w, float h, Color color)
        {
            if (Event.current.type != EventType.Repaint || w <= 0) return;
            GUI.color = color;
            GUI.DrawTexture(new Rect(x, y, w, h), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        private void Label(float x, float y, float w, string value, Color color, bool bold = false)
        {
            GUI.contentColor = color;
            GUI.Label(new Rect(x, y, w, 24), value, bold ? titleStyle : caption);
            GUI.contentColor = Color.white;
        }

        private bool Chip(float x, float y, float w, string text, bool active = false)
        {
            Fill(x, y, w, 30, active ? new Color(.085f,.23f,.27f) : Surface);
            if (active) Fill(x,y+28,w,2,Aqua);
            return GUI.Button(new Rect(x, y, w, 30), text,tabButton);
        }

        private string Hot(Helm action) => options[action] == UnityEngine.InputSystem.Key.None ?
            T("mouse") : options[action].ToString();

        private void DrawBattle()
        {
            if (hidden && waves.Phase != P3RunPhase.Finished) return;
            var old = GUI.skin;
            Theme();
            var matrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(UiScale,UiScale,1));
            sectionHint = "";
            try
            {
                if (Event.current.type == EventType.MouseUp && Event.current.button == 0 && GUIUtility.hotControl != 0)
                    show?.Sound?.Signal(true);
                if (menu) { DrawHome(); return; }
                if (!settings && (!yardOpen || FleetOpen)) DrawMarkers();
                if (settings) { DrawSettings(); return; }
                TopBar();
                DrawNavigation();
                if (yardOpen) DrawDeck();
                else
                {
                    if (savePending || snapshotPending || dirty || resumePath != null && workshopMessage != T("ui1"))
                        Label(16,150,Width-32,workshopMessage,Amber);
                    if (waves.Phase != P3RunPhase.Finished) DrawShipCard();
                }
                if (Time.unscaledTime < untilNotice && (!yardOpen || FleetOpen) && !settings && !diagnostics)
                {
                    Fill(Width-268,118,256,32,Ink);
                    Fill(Width-268,118,3,32,criticalNotice ? Enemies[0] : Amber);
                    Label(Width-256,122,238,notification,Amber);
                }
                if (!string.IsNullOrEmpty(sectionHint))
                {
                    var p = Event.current.mousePosition;
                    float left = Mathf.Min(p.x+12,Width-426), top = Mathf.Min(p.y+20,Height-40);
                    Fill(left,top,410,34,Surface);
                    Label(left+10,top+5,400,sectionHint,Amber);
                }
                if (pilot.PilotedCarrier.IsValid && run.TryGetLivingP3Target(pilot.PilotedCarrier,out var own) &&
                    own.Kinematics.Position.magnitude > weaponRun.Flights.ArenaRadius * .94)
                    Label(Width*.5f-115,117,250,T("sectorEdge"),Amber,true);
                if (diagnostics && !Modal) DrawTech();
            }
            finally
            {
                GUI.matrix = matrix;
                GUI.skin = old;
            }
        }

        private void DrawTech()
        {
            float x = Width - 310;
            GUI.BeginGroup(new Rect(0, 38, Width, Height - 38));
            Fill(x, 76, 294, 232, Ink);
            if (show != null)
            {
                Label(x + 13, 244, 280, show.Metrics, Aqua);
                Label(x + 13, 270, 280, show.Mix, Aqua);
            }
            Label(x + 13, 84, 265, T("tech", run.Movement.StepNumber), Aqua, true);
            Label(x + 13, 112, 265, T("actual", tempo.Fps, tempo.Actual), Color.white);
            Label(x + 13, 138, 265, T("tick", tempo.TickMs), Color.white);
            Label(x + 13, 164, 265, T("count", ships.Count(e => e.View.isActiveAndEnabled), weaponRun.Flights.Count), Color.white);
            Label(x + 13, 190, 265, T("memory", Profiler.GetTotalAllocatedMemoryLong() / 1048576), Color.white);
            Label(x + 13, 216, 268, T("input", pilot.Focused && !waitingForRelease && !Modal &&
                GUIUtility.keyboardControl == 0 ? T("enabled") : T("disabled")), Color.white);
            GUI.EndGroup();
        }

        private void DrawShipCard()
        {
            bool manual = pilot.PilotedCarrier.IsValid;
            if (manual && options.reticle)
            {
                float x = Width / 2, y = Height / 2;
                Fill(x - 11, y, 22, 1, Aqua);
                Fill(x, y - 11, 1, 22, Aqua);
                Fill(x + pilot.VirtualStick.x * 80 - 3, y - pilot.VirtualStick.y * 80 - 3, 6, 6, Amber);
            }
            float top = Height - 104;
            if (pilot.SelectedCarrier.IsValid && options.resources)
            {
                var entry = ships[selected];
                var ship = entry.Motor.Snapshot;
                var max = ship.Stats.P3Resources;
                Fill(12, top, 460, 92, Ink);
                Label(24, top + 5, 436, T("ship", entry.Hull.Class, ship.Id.Value,
                    T(manual ? "pilot" : ship.Side == ShipSide.Player ? "auto" : "enemy"),
                    ship.Kinematics.LinearVelocity.magnitude), Aqua, true);
                Gauge(24, "hull", ship.Resources.Hull, max.MaxHullHP, Allies[1]);
                Gauge(172, "shield", ship.Resources.Shield, max.MaxShieldF, Aqua);
                Gauge(320, "energy", ship.P3WeaponEnergyMJ, max.MaxWeaponEnergyMJ, Amber);
            }
            if (!options.hints && manual) return;
            if (!pilot.InputActive && waves.Phase != P3RunPhase.Finished)
            {
                if (!manual && Chip(12, top - 36, 104, T("nextShip")))
                {
                    SelectNextPilotCarrier();
                    if (observer.IsFollowing) FollowPilotSelection();
                }
                if (!manual && pilot.SelectedCarrier.IsValid && Chip(120, top - 36, 106, T("follow")))
                    FollowPilotSelection();
                if (manual && Chip(120, top - 36, 106, T("switchView"))) pilot.ToggleManualView();
                if (!manual && pilot.SelectedCarrier.IsValid && ships[selected].Motor.Snapshot.Side == ShipSide.Player &&
                    Chip(230, top - 36, 126, T(pilot.Paused && pilot.PendingPilot == pilot.SelectedCarrier ? "pending" : "take")))
                    TogglePilot(ships[selected]);
                if (Chip(360, top - 36, 112, T("overview")))
                {
                    if (orbit) ToggleOrbit();
                    pilot.Tactical();
                    if (!manual && pilot.SelectedCarrier.IsValid)
                        RestoreTacticalCamera(ships[selected].View.Center);
                }
            }
            if (!manual)
            {
                float x = Width - 466;
                Fill(x,top,454,92,Ink);
                Label(x+14,top+7,424,orbit ? $"ОРБИТА   /   {distanceToBase/1000:0.0} км     ·     ПКМ и колесо" :
                    (pilot.Mode==P3CameraMode.ShipFollow ? T("ShipFollow") : "Свободная камера") + "    /    " + Hot(Helm.Next) + "   Выбор",Aqua,true);
                if (Chip(x+12,top+44,140,"T   Тактика",orbit)) ToggleOrbit();
                if (Chip(x+158,top+44,134,"Приказы")) SwitchDeck(1);
                if (Chip(x+298,top+44,144,Hot(Helm.Layer) + "   " + T("layer"+options.layer))) CycleLayer();
                return;
            }
            Fill(482, top, Width - 494, 92, Ink);
            bool bow = manual && ships[selected].Hull.Class is FleetHullClass.F or FleetHullClass.D or FleetHullClass.C or FleetHullClass.U;
            Label(496, top + 5, Width - 520, manual ?
                T(bow ? "bow" : "turrets", Hot(Helm.Fire), pilot.Setpoint) :
                T("observe", Hot(Helm.Next), Hot(Helm.Follow), Hot(Helm.Pilot), Hot(Helm.Overview)), Color.white);
            Label(496, top + 32, Width - 520, manual ?
                T("fly", Hot(Helm.View), Hot(Helm.Brake), Hot(Helm.Dive), Hot(Helm.Rise), Hot(Helm.Overview)) :
                T("look", Hot(Helm.Layer), Hot(Helm.Hide)), Color.white);
            Label(496, top + 59, Width - 520, T("panels", Hot(Helm.Yard), Hot(Helm.Options), Hot(Helm.Tech)), Aqua);

            void Gauge(float x, string key, double value, double maximum, Color color)
            {
                Label(x, top + 30, 144, T(key), color);
                Fill(x, top + 55, 132, 4, Color.gray);
                if (maximum > 0) Fill(x, top + 55, 132 * Mathf.Clamp01((float)(value / maximum)), 4, color);
                Label(x, top + 62, 144, $"{value:0} / {maximum:0}", Color.white);
            }
        }

        private readonly System.Collections.Generic.List<Vector2> markerLabels = new();

        private void DrawMarkers()
        {
            if (Event.current.type != EventType.Repaint) return;
            markerLabels.Clear();
            if (!pilot.PilotedCarrier.IsValid && !waves.Defeated)
            {
                var center = view.WorldToScreenPoint(Vector3.zero);
                if (center.z>0)
                {
                    float x0 = center.x/UiScale, y0 = (Screen.height-center.y)/UiScale;
                    Label(x0+18,y0-40,102,"БАЗА",Amber,true);
                    Fill(x0-8,y0,16,2,Amber);
                    Fill(x0,y0-8,2,16,Amber);
                }
            }
            foreach (var e in ships)
            {
                if (!e.View.isActiveAndEnabled) continue;
                var ship = e.Motor.Snapshot;
                if (ship.Id == pilot.PilotedCarrier) continue;
                var p = view.WorldToScreenPoint(e.View.Center);
                if (p.z <= 0) continue;
                float x = p.x / UiScale, y = (Screen.height - p.y) / UiScale;
                bool ally = ship.Side == ShipSide.Player;
                var color = ally ? Allies[options.palette] : Enemies[options.palette];
                if (!e.Marker && !pilot.PilotedCarrier.IsValid)
                {
                    float scale = Mathf.Clamp(e.View.Radius*Height/(2*p.z*Mathf.Tan(view.fieldOfView*Mathf.Deg2Rad*.5f)),10,90);
                    Fill(x-8,y-scale-8,16,2,color);
                    if (!ally) Fill(x-4,y-scale-12,8,2,color);
                }
                if (e.Marker)
                {
                    // Solid square for allies, diamond for hostiles, independent of the model paint.
                    if (ally) Fill(x - 6, y - 6, 12, 12, color);
                    else for (int i = -8; i <= 8; i++)
                    {
                        int half = 8 - Mathf.Abs(i);
                        Fill(x - half, y + i, 2 * half + 1, 1, color);
                    }
                    if (ships.Count > 18 && ship.Id != pilot.SelectedCarrier && ship.Id.Value != targetId) continue;
                    float baseline = y;
                    // Keep the label clear of neighbours as well as previous labels.
                    if (ships.Count <= 18)
                    {
                        foreach (var other in ships)
                        {
                            if (other == e || !other.View.isActiveAndEnabled) continue;
                            var pos = view.WorldToScreenPoint(other.View.Center);
                            float dx = pos.x/UiScale - x, dy = (Screen.height-pos.y)/UiScale-y;
                            if (pos.z>0 && dx>0 && dx<78 && Mathf.Abs(dy)<20) { baseline = y-32; break; }
                        }
                    }
                    for (int i = 0; i < markerLabels.Count; i++)
                    {
                        var other = markerLabels[i];
                        if (Mathf.Abs(other.x - x) >= 70 || Mathf.Abs(other.y - baseline) >= 21) continue;
                        baseline = other.y - 22;
                        i = -1;
                    }
                    markerLabels.Add(new Vector2(x, baseline));
                    if (baseline != y) Fill(x + 10, baseline, 1, y - baseline, color);
                    Label(x + 12, baseline - 12, 110, $"{e.Hull.Class}  {ship.Id.Value}", color);
                }
                if (ship.Id == pilot.SelectedCarrier && !observer.IsFollowing)
                {
                    Fill(x - 12, y - 12, 24, 2, Color.white);
                    Fill(x - 12, y + 10, 24, 2, Color.white);
                }
                var group = weaponRun.Ai.FleetGroups?.GroupOf(ship.Id) ?? default;
                if (group.IsValid) Fill(x - 12, y - 17, 24, 3, Groups[(int)((group.Value - 1 + options.groupColor) % 3)]);
                var max = ship.Stats.P3Resources;
                if (!options.damage || ship.Id == pilot.SelectedCarrier ||
                    ship.Resources.Hull >= max.MaxHullHP && ship.Resources.Shield >= max.MaxShieldF) continue;
                Fill(x - 22, y + 16, 44, 8, Ink);
                Fill(x - 22, y + 16, 44 * (float)(ship.Resources.Hull / max.MaxHullHP), 3, Allies[1]);
                if (max.MaxShieldF > 0) Fill(x - 22, y + 21, 44 * (float)(ship.Resources.Shield / max.MaxShieldF), 3, Aqua);
            }
        }
    }
}
