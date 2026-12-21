using System.Linq;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private void DrawSettings()
        {
            var area = new Rect((Width - 670) / 2, 78, 670, Height - 92);
            Fill(area.x, area.y, area.width, area.height, Ink);
            GUILayout.BeginArea(area, GUI.skin.box);
            GUILayout.BeginHorizontal();
            GUILayout.Label(T("settingsTitle"), titleStyle);
            if (GUILayout.Button(T("reset"), GUILayout.Width(160)))
            {
                options.keys = G1Options.Defaults();
                binding = conflict = -1;
                dirty = true;
            }
            if (GUILayout.Button(T("done"), GUILayout.Width(120))) ClosePanels();
            GUILayout.EndHorizontal();
            if (binding >= 0)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(conflict >= 0 ? T("conflict", T("key" + conflict)) : T("press", T("key" + binding)));
                if (GUILayout.Button(T("cancel"), GUILayout.Width(120))) binding = conflict = -1;
                GUILayout.EndHorizontal();
            }
            settingsScroll = GUILayout.BeginScrollView(settingsScroll);
            bool before = GUI.changed;
            GUI.changed = false;
            GUILayout.Label(T("language"));
            var languages = catalog.Languages.OrderBy(s => s).ToArray();
            int index = System.Array.IndexOf(languages, options.language);
            int next = GUILayout.Toolbar(index, languages);
            if (next >= 0) catalog.Language = options.language = languages[next];
            Slider("scale", ref options.scale, .75f, 1.5f);
            Slider("sensitivity", ref options.sensitivity, .25f, 3f);
            Slider("fov", ref options.fov, 60, 115);
            options.invert = GUILayout.Toggle(options.invert, T("invert"));
            GUILayout.BeginHorizontal();
            options.resources = GUILayout.Toggle(options.resources, T("resources"));
            options.damage = GUILayout.Toggle(options.damage, T("damage"));
            options.reticle = GUILayout.Toggle(options.reticle, T("reticle"));
            options.hints = GUILayout.Toggle(options.hints, T("hints"));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(T("palette", options.palette + 1))) { options.palette = (options.palette + 1) % 3; dirty = true; }
            if (GUILayout.Button(T("groups", options.groupColor + 1))) { options.groupColor = (options.groupColor + 1) % 3; dirty = true; }
            GUILayout.EndHorizontal();
            GUILayout.Label(T("media"), titleStyle);
            options.quality = GUILayout.Toolbar(options.quality,new[] { T("low"), T("medium"), T("high") });
            Slider("combatVol",ref options.battleVolume,0,1);
            Slider("musicVol",ref options.musicVolume,0,1);
            Slider("uiVol",ref options.uiVolume,0,1);
            GUILayout.Label(T("keys"), titleStyle);
            for (int i = 0; i < options.keys.Length; i++)
            {
                if (i % 2 == 0) GUILayout.BeginHorizontal();
                GUILayout.Label(T("key" + i), GUILayout.Width(185));
                if (GUILayout.Button(binding == i ? "..." : Hot((Helm)i), GUILayout.Width(112)))
                {
                    binding = i;
                    conflict = -1;
                }
                if (i % 2 == 1 || i == options.keys.Length - 1) GUILayout.EndHorizontal();
            }
            dirty |= GUI.changed;
            GUI.changed |= before;
            GUILayout.EndScrollView();
            GUILayout.EndArea();

            void Slider(string key, ref float value, float min, float max)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(T(key, value), GUILayout.Width(265));
                value = GUILayout.HorizontalSlider(value, min, max);
                GUILayout.EndHorizontal();
            }
        }
    }
}
