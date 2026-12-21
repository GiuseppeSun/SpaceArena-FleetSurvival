using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using FleetSurvival.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private bool alphaGame, menu, orbit, confirmEnd;
        private static int launchMode;
        private float bearing = 18, inclination = 53, distanceToBase = 3800;
        private Vector3 previousPosition;
        private Quaternion previousRotation;
        private GUISkin theme;
        private GUIStyle mast, primary, tabButton;
        private readonly List<Texture2D> swatches = new();
        private static readonly Color Muted = new(.61f,.69f,.75f);
        private static readonly Color Surface = new(.081f,.108f,.136f,.98f);
        private static readonly Color Rule = new(.19f,.24f,.28f);
        private static readonly Color Pale = new(.91f,.94f,.95f);
        private int stationSlot, settingsSection, catalogType;
        private string sectionHint = "";
        private bool returnMenu;

        private void Theme()
        {
            if (theme) { GUI.skin = theme; return; }
            theme = Instantiate(GUI.skin);
            GUI.skin = theme;
            Texture2D Solid(Color c)
            {
                var t = new Texture2D(1,1,TextureFormat.RGBA32,false);
                t.SetPixel(0,0,c);
                t.Apply();
                swatches.Add(t);
                return t;
            }
            var plain = Solid(new Color(.132f,.17f,.207f));
            var hover = Solid(new Color(.2f,.31f,.37f));
            var focus = Solid(new Color(.09f,.32f,.37f));
            var lit = Solid(Aqua);
            var gold = Solid(Amber);
            var dark = Solid(Ink);
            void Style(GUIStyle style, Texture2D bg, Color text, bool interactive)
            {
                style.border = new RectOffset();
                style.fontSize = 14;
                style.padding = new RectOffset(9,9,6,6);
                style.margin = new RectOffset(3,3,3,3);
                style.normal.background = bg;
                style.normal.textColor = text;
                style.focused = style.normal;
                style.hover = style.normal;
                style.active = style.normal;
                if (!interactive) return;
                style.hover.background = hover;
                style.hover.textColor = Color.white;
                style.active.background = lit;
                style.active.textColor = Ink;
                style.onNormal = style.onHover = style.onActive = style.onFocused = style.hover;
                style.onNormal.background = focus;
            }
            Style(theme.label,null,Pale,false);
            Style(theme.box,dark,Pale,false);
            Style(theme.button,plain,Pale,true);
            Style(theme.textField,plain,Pale,true);
            theme.textField.focused.background = hover;
            theme.button.wordWrap = true;
            theme.label.wordWrap = true;
            theme.box.padding = new RectOffset(15,15,12,12);
            theme.toggle.fontSize = 14;
            theme.toggle.normal.textColor = theme.toggle.onNormal.textColor = Pale;
            theme.toggle.margin = new RectOffset(4,4,7,7);
            theme.horizontalSliderThumb.normal.background = lit;
            theme.horizontalSliderThumb.border = new RectOffset();
            theme.horizontalSlider.margin = new RectOffset(9,9,11,8);
            theme.verticalScrollbarThumb.normal.background = hover;
            theme.verticalScrollbarThumb.border = new RectOffset();
            theme.verticalScrollbar.normal.background = dark;
            caption = new GUIStyle(theme.label) { alignment = TextAnchor.MiddleLeft, wordWrap = false,
                padding = new RectOffset(), clipping = TextClipping.Clip };
            titleStyle = new GUIStyle(caption) { fontStyle = FontStyle.Bold, fontSize = 16 };
            mast = new GUIStyle(titleStyle) {fontSize = 52};
            tabButton = new GUIStyle(theme.button) {fontSize = 14,wordWrap = false, padding = new RectOffset()};
            tabButton.normal.background = null;
            primary = new GUIStyle(theme.button) {fontStyle = FontStyle.Bold, fontSize = 16};
            primary.normal.background = gold;
            primary.normal.textColor = Ink;
            primary.hover.background = lit;
            primary.hover.textColor = Ink;
        }

        private void ReleaseTheme()
        {
            foreach (var t in swatches) Destroy(t);
            if (theme) Destroy(theme);
        }

        private void ShowMenu()
        {
            ClosePanels();
            menu = true;
            hidden = orbit = false;
            pilot.SetPaused(true);
            pilot.SetInterfaceCapture(true);
            observer.enabled = false;
            var eye = new Vector3(235, 213, -345);
            var q = Quaternion.LookRotation(-eye);
            view.transform.SetPositionAndRotation(eye, q * Quaternion.Euler(0,-17,0));
            view.fieldOfView = 52;
        }

        private void LeaveMenu()
        {
            menu = false;
            ClosePanels();
            ApplyOptions();
            RestoreTacticalCamera(Vector3.zero);
            view.fieldOfView = options.fov;
            if (resumePath != null) pendingLoad = resumePath;
        }

        private void RestartScene(int mode, bool gui = true)
        {
            if (!range && !demoLive && !SaveBeforeExit()) return;
            launchMode = mode;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
            if (gui) GUIUtility.ExitGUI();
        }

        private void DrawHome()
        {
            float x = Mathf.Clamp(Width * .085f, 50, 180);
            float y = (Height - 454) / 2;
            Fill(0,0,x+416,Height,new Color(.029f,.046f,.064f,.94f));
            Fill(x,y,34,3,Amber);
            Label(x+46,y-10,300,"SPACE ARENA     /     FS-ALPHA-01",Aqua,true);
            GUI.Label(new Rect(x-3,y+22,424,70),"Fleet Survival",mast);
            Label(x,y+94,391,"Оборона дредноута    /    Кампания",Muted);
            float top = y+154;
            if (GUI.Button(new Rect(x,top,350,48),resumePath != null ? "Продолжить забег" : "Подготовить флот",primary))
                LeaveMenu();
            if (GUI.Button(new Rect(x,top+59,350,39),"Оружейный полигон")) RestartScene(1);
            if (GUI.Button(new Rect(x,top+105,350,39),"Массовый бой    30 × 30")) RestartScene(2);
            if (GUI.Button(new Rect(x,top+151,170,38),"Настройки"))
            {
                menu = false;
                OpenPanel(true);
                returnMenu = true;
            }
            if (GUI.Button(new Rect(x+180,top+151,170,38),"Выход")) Application.Quit();
            Fill(x,y+383,350,1,Rule);
            Label(x,y+397,350,$"Рекорд   {progress.BestCampaign} волн      /      Очки   {progress.Balance}",Pale);
            Label(x,y+424,385,resumePath == null ? "Новый забег   ·   1 000 МЛ   ·   Wasp" : "Доступно сохранение",Muted);
        }

        private void ToggleOrbit()
        {
            if (pilot.PilotedCarrier.IsValid) return;
            if (orbit)
            {
                orbit = false;
                view.transform.SetPositionAndRotation(previousPosition,previousRotation);
                observer.RebaseFollowPose();
                return;
            }
            pilot.Tactical();
            observer.StopFollowing();
            observer.SetTarget(null);
            previousRotation = view.transform.rotation;
            previousPosition = view.transform.position;
            orbit = true;
            observer.enabled = false;
            OrbitFrame();
        }

        private void OrbitFrame()
        {
            var mouse = Mouse.current;
            if (mouse != null && pilot.Focused && !waitingForRelease && (!Modal || FleetOpen)
                && !OverHud(mouse.position.ReadValue()))
            {
                if (mouse.rightButton.isPressed)
                {
                    Vector2 d = mouse.delta.ReadValue() * (.16f * options.sensitivity);
                    bearing += d.x;
                    inclination = Mathf.Clamp(inclination + (options.invert ? d.y : -d.y), -86, 86);
                }
                distanceToBase = Mathf.Clamp(distanceToBase * Mathf.Exp(-mouse.scroll.ReadValue().y*.00135f), 250, 40000);
            }
            var q = Quaternion.Euler(inclination,bearing,0);
            view.transform.SetPositionAndRotation(q * Vector3.back * distanceToBase,q);
        }

        private void WaveAction(float x,float y,float width)
        {
            if (demoLive || waves.Phase == P3RunPhase.Finished)
            {
                if (GUI.Button(new Rect(x,y,width,35),"В меню")) RestartScene(0);
                return;
            }
            if (waves.Phase == P3RunPhase.Battle)
            {
                if (GUI.Button(new Rect(x,y,width,35),pilot.Paused ? "Продолжить" : "Пауза",pilot.Paused ? primary : GUI.skin.button))
                    TogglePause();
                return;
            }
            if (waves.Phase == P3RunPhase.Preparation) preview ??= MakePreview();
            string text = resumePath != null ? "Продолжить забег" :
                waves.Won && waves.Phase == P3RunPhase.VictoryChoice ? "Бесконечный бой" : $"Вызвать волну {preview?.Number}";
            if (!GUI.Button(new Rect(x,y,width,35),text,primary)) return;
            if (resumePath != null) { pendingLoad = resumePath; return; }
            bool ok = waves.Phase == P3RunPhase.VictoryChoice ? waves.ContinueEndless() : CallPreview();
            Result(ok);
            if (ok && waves.Phase == P3RunPhase.Battle) { ClosePanels(); pilot.SetPaused(false); }
        }

        private void TopBar()
        {
            Fill(0,0,Width,64,Ink);
            Fill(0,63,Width,1,Rule);
            var s = station.Motor.Snapshot;
            Label(18,6,197,$"БАЗА   {s.Resources.Hull:N0}",Pale,true);
            Fill(18,36,184,5,Rule);
            Fill(18,36,184*Mathf.Clamp01(s.Resources.Hull / s.Stats.MaxHull),5,Allies[1]);
            Fill(18,45,184,4,Rule);
            Fill(18,45,184*Mathf.Clamp01(s.Resources.Shield / s.Stats.MaxShield),4,Aqua);
            int enemies = demoLive ? ships.Count(e => e.Motor.Snapshot.Side == ShipSide.Enemy && e.View.isActiveAndEnabled) : waves.Active;
            Label(226,6,182,$"СВОИ  {AlliesAlive.Count()}   ВРАГ  {enemies}",Aqua,true);
            Label(226,31,182,$"{Yard.Balance:N0} МЛ",Amber);
            Label(416,6,187,demoLive ? "ПОЛИГОН   30 × 30" : waves.Phase switch {
                P3RunPhase.Preparation => "ПОДГОТОВКА", P3RunPhase.Battle => $"ВОЛНА   {waves.Plan.Number:00}",
                P3RunPhase.VictoryChoice => "ПОБЕДА", _ => waves.Defeated ? "БАЗА ПОТЕРЯНА" : "ИТОГИ"
            },Pale,true);
            if (!demoLive && waves.Phase == P3RunPhase.Preparation) preview ??= MakePreview();
            Label(416,31,187,demoLive ? "Тренировка" : waves.Phase == P3RunPhase.Preparation ?
                $"{T(preview.Profile.ToString())}  ·  {preview.Budget} BR" : waves.Phase == P3RunPhase.Battle ? $"Резерв противника   {waves.Pending}" :
                $"Пройдено волн   {waves.CompletedWaves}",Muted);
            if (waves.Phase == P3RunPhase.Finished)
            {
                Label(Width-416,20,216,$"Награда   {progress.LastReward} очк.",Amber,true);
                WaveAction(Width-177,14,161);
                return;
            }
            float x = Width - 466;
            if (waves.Phase == P3RunPhase.Battle && !demoLive)
            {
                if (Chip(x,5,74,Hot(Helm.Tech)+"  FPS",diagnostics)) diagnostics = !diagnostics;
            }
            else if (Chip(x,5,74,pilot.Paused ? "Пуск" : "Пауза",pilot.Paused) && waves.Phase != P3RunPhase.Finished) TogglePause();
            for (int i=0;i<G1Clock.Rates.Length;i++)
                if (Chip(x+78+42*i,5,40,"×"+G1Clock.Rates[i],tempo.Index==i)) tempo.Index=i;
            Label(x+5,35,266,tempo.Limited ? T("limited",tempo.Actual) : pilot.Paused ? T("paused", Hot(Helm.Pause)) : T("rate",tempo.Rate), Muted);
            WaveAction(Width-177,14,161);
        }

        private void Section(string text)
        {
            GUILayout.Space(8);
            GUI.contentColor = Aqua;
            GUILayout.Label(text,titleStyle,GUILayout.Height(26));
            GUI.contentColor = Color.white;
        }

        private bool ActionButton(string text,string reason = null, params GUILayoutOption[] opts)
        {
            bool before = GUI.enabled;
            GUI.enabled = before && string.IsNullOrEmpty(reason);
            bool pressed = GUILayout.Button(new GUIContent(text,reason ?? ""),opts);
            GUI.enabled = before;
            if (!string.IsNullOrEmpty(reason) && GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition))
                sectionHint = reason;
            return pressed;
        }

        private string CostReason(decimal cost) => Yard.Ended ? "Забег окончен" :
            cost <= 0 ? "Улучшение недоступно" : Yard.Balance < cost ? $"Не хватает {cost-Yard.Balance:N0} МЛ" : null;

        private void DrawBase()
        {
            var s = station.Motor.Snapshot;
            var r = s.Stats.P3Resources;
            Section("Состояние дредноута");
            GUILayout.Label($"Корпус   {s.Resources.Hull:N0} / {s.Stats.MaxHull:N0} HP       Щит   {s.Resources.Shield:N0} / {r.MaxShieldF:N0} Ф       Энергия   {s.P3WeaponEnergyMJ:N0} / {r.MaxWeaponEnergyMJ:N0} МДж");
            GUILayout.Label($"Восстановление щита   {r.ShieldRecoveryFPerSecond:N0} Ф/с       Генератор   {r.GeneratorPowerMW:N0} МВт");
            decimal hp = Math.Min(100000,Yard.Damage);
            if (ActionButton($"Ремонт   +{hp:N0} HP     /     {decimal.Ceiling(hp/2000)} МЛ",
                Yard.Active ? "Ремонт доступен между волнами" : hp == 0 ? "Корпус цел" : CostReason(decimal.Ceiling(hp/2000)))) Result(Yard.Repair(hp));
            Section("Модернизация");
            GUILayout.BeginHorizontal();
            for (int i=0;i<5;i++)
            {
                decimal price = Yard.StationPrice(i);
                if (ActionButton($"{T("ui"+(8+i))}  ×{Yard.Multiplier(i):0.##}\n{price:N0} МЛ",CostReason(price))) Result(Yard.Improve(i));
            }
            GUILayout.EndHorizontal();
            Section("Батареи    /    3 × XL    ·    4 × L");
            GUILayout.Label("Выберите ствол и свободное орудие. В одной турели применяются одинаковые модели.");
            for (int row = 0; row<2; row++)
            {
                GUILayout.BeginHorizontal();
                for (int i = row==0 ? 0 : 9; i<(row==0 ? 9 : 17); i++)
                {
                    GUI.color = i == stationSlot ? Aqua : Color.white;
                    if (GUILayout.Button((i<9?"XL":"L")+" "+(i+1)+(station.StockIds[i]==0 ? "  –" : "  +"))) stationSlot=i;
                }
                GUI.color = Color.white;
                GUILayout.EndHorizontal();
            }
            var part = Yard.FindPart(station.StockIds[stationSlot]);
            string lockReason = Yard.Active || Yard.Ended ? "Оснащение меняется между волнами" : null;
            if (part != null && ActionButton("Снять   /   "+EquipmentName(part.Model),lockReason)) Result(station.FitGun(stationSlot,0));
            foreach (var gun in Yard.Stock.Where(i=>!i.Module).ToArray())
                if (ActionButton($"Установить    {EquipmentName(gun.Model)}   #{gun.Id}",lockReason))
                    Result(station.FitGun(stationSlot,gun.Id));
            if (!Yard.Stock.Any(i=>!i.Module)) GUILayout.Label("Свободных орудий нет. Изготовьте их в разделе «Исследования».");
        }
    }
}
