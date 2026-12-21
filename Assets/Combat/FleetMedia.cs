using System;
using System.IO;
using UnityEngine;

namespace FleetSurvival.Combat
{
    [Serializable]
    internal sealed class FleetMedia
    {
        [Serializable] public sealed class Style
        {
            public string id, color;
            public float width = 1, gain = 1;
            public int tail = 5;
        }

        public int[] limits, tails, tones;
        public int voices;
        public float[] scale, marker, lod;
        public int[] layers, duration;

        internal static Vector2 Heading(Vector2 start,Vector2 end,Vector2 previous) =>
            (end-start).sqrMagnitude>.04f ? (end-start).normalized : previous;

        internal static int Detail(float pixels, int previous, float far, float near)
        {
            if (pixels < far * (previous == 0 ? 1.15f : .85f)) return 0;
            return pixels > near * (previous == 2 ? .85f : 1.15f) ? 2 : 1;
        }
        public float[] widths;
        public string[] colors, clips;
        public Style[] models;
        [NonSerialized] internal readonly Color[] Tint = new Color[5];
        [NonSerialized] internal readonly System.Collections.Generic.Dictionary<string, Style> Overrides = new();

        internal static FleetMedia Read(bool validate)
        {
            var data = Resources.Load<TextAsset>("FleetMedia");
            try
            {
                var m = JsonUtility.FromJson<FleetMedia>(data.text);
                if (m.voices < 6 || m.voices > 64 || m.limits.Length != 3 || m.colors.Length != 5 ||
                    m.widths.Length != 5 || m.tails.Length != 5 || m.tones.Length != 13 || m.clips.Length != 17)
                    throw new InvalidDataException("FleetMedia dimensions");
                if (m.scale?.Length != 4 || m.marker?.Length != 4 || m.layers?.Length != 4 ||
                    m.duration?.Length != 4 || m.lod?.Length != 2 || !(m.lod[0]>0 && m.lod[1]>2*m.lod[0] && m.lod[1]<100))
                    throw new InvalidDataException("FleetMedia calibre profiles");
                for (int i=0;i<4;i++)
                    if (!(m.scale[i]>0 && m.scale[i]<=12 && m.marker[i]>=3 && m.marker[i]<=16 &&
                        m.layers[i]>=1 && m.layers[i]<=24 && m.duration[i]>=4 && m.duration[i]<=150))
                        throw new InvalidDataException("FleetMedia calibre "+i);
                for (int i = 0; i < 5; i++)
                    if (!ColorUtility.TryParseHtmlString(m.colors[i], out m.Tint[i]) ||
                        !(m.widths[i] > 0 && m.widths[i] <= 8) || m.tails[i] < 1 || m.tails[i] > 50)
                        throw new InvalidDataException("FleetMedia family " + i);
                foreach (var style in m.models)
                {
                    if (string.IsNullOrEmpty(style.id) || !ColorUtility.TryParseHtmlString(style.color, out _) ||
                        !(style.width > 0 && style.width <= 8 && style.gain > 0 && style.gain <= 4) ||
                        style.tail < 1 || style.tail > 50 ||
                        !System.Linq.Enumerable.Any(SurvivalCatalog.Stock.P3Weapons.Models, x => x.Id.Value == style.id))
                        throw new InvalidDataException("FleetMedia model " + style.id);
                    m.Overrides.Add(style.id, style);
                }
                foreach (int n in m.limits) if (n < 16 || n > 8192) throw new InvalidDataException("FleetMedia limits");
                foreach (int hz in m.tones) if (hz < 20 || hz > 5000) throw new InvalidDataException("FleetMedia tones");
                if (validate)
                {
                    foreach (string key in m.clips)
                        if (!string.IsNullOrEmpty(key) && !Resources.Load<AudioClip>(key)) throw new InvalidDataException(key);
                    foreach (string shader in new[] { "FleetMetal", "FleetGlow", "FleetWarp", "FleetInk" })
                        if (!Resources.Load<Shader>(shader)) throw new InvalidDataException(shader);
                }
                return m;
            }
            catch (Exception ex) when (!validate)
            {
                Debug.LogWarning("FleetMedia fallback " + ex.Message);
                return null;
            }
        }

        internal static int Damage(double hp) => hp <= 0 ? 4 : hp < .25 ? 3 : hp <= .50 ? 2 : hp <= .75 ? 1 : 0;
        internal static int Score(int calibre, float distance, bool death = false) =>
            (death ? 600 : 0) + (calibre >= 2 ? 300 : 0) + 60 * calibre + Mathf.Clamp(150 - (int)(distance / 80), 0, 150);
    }
}
