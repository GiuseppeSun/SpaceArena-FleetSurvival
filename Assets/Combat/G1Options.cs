using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FleetSurvival.Combat
{
    internal enum Helm
    {
        Pause, Next, Follow, Pilot, View, Overview, Hide, Layer, Tech, Options, Yard, Slower, Faster,
        Forward, Reverse, Left, Right, Down, Up, Boost, Slow, Dive, Rise, Brake, Fire
    }

    [Serializable]
    internal sealed class G1Options
    {
        public float scale = 1, sensitivity = 1, fov = 90;
        public bool resources = true, hints = true, damage = true, reticle = true, invert;
        public bool muteProduction, muteCombat;
        public int quality = 1;
        public float gunsVolume = 1, shieldVolume = .9f, driveVolume = .8f, impactVolume = 1;
        public float battleVolume = .85f, musicVolume = .55f, uiVolume = .8f;
        public int palette, groupColor, layer;
        public string language = "ru";
        public Key[] keys = Defaults();

        internal static Key[] Defaults() => new[]
        {
            Key.Space, Key.Tab, Key.F, Key.H, Key.V, Key.Escape, Key.F2, Key.M, Key.F3,
            Key.F1, Key.B, Key.Minus, Key.Equals, Key.W, Key.S, Key.A, Key.D, Key.Q, Key.E,
            Key.LeftShift, Key.LeftCtrl, Key.F, Key.R, Key.X, Key.None
        };

        // F is shared only by mutually exclusive camera and pilot actions.
        internal int Conflict(Helm action, Key key)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                if (i == (int)action || keys[i] != key) continue;
                if ((action == Helm.Follow && i == (int)Helm.Dive) ||
                    (action == Helm.Dive && i == (int)Helm.Follow)) continue;
                return i;
            }
            return -1;
        }

        internal Key this[Helm action] => keys[(int)action];
        internal bool Press(Helm action) => Keyboard.current?[this[action]].wasPressedThisFrame == true;
        internal bool Held(Helm action) => Keyboard.current?[this[action]].isPressed == true;
        internal Vector3 Motion() => new(
            Axis(Helm.Right, Helm.Left), Axis(Helm.Up, Helm.Down), Axis(Helm.Forward, Helm.Reverse));
        private int Axis(Helm plus, Helm minus) => (Held(plus) ? 1 : 0) - (Held(minus) ? 1 : 0);

        internal string PathFor(PilotButtons button)
        {
            var action = button switch
            {
                PilotButtons.Down => Helm.Dive, PilotButtons.Up => Helm.Rise,
                PilotButtons.RollLeft => Helm.Down, PilotButtons.RollRight => Helm.Up,
                _ => Enum.Parse<Helm>(button.ToString())
            };
            var key = this[action];
            return key == Key.None ? "<Mouse>/leftButton" : "<Keyboard>/" +
                (Keyboard.current != null ? Keyboard.current[key].name : key.ToString());
        }

        internal static G1Options Read(string path)
        {
            var settings = new G1Options();
            try
            {
                if (File.Exists(path)) JsonUtility.FromJsonOverwrite(File.ReadAllText(path), settings);
                static bool Volume(float v) => v >= 0 && v <= 1;
                if (!Volume(settings.gunsVolume) || !Volume(settings.shieldVolume) ||
                    !Volume(settings.driveVolume) || !Volume(settings.impactVolume)) throw new InvalidDataException();
                if ((uint)settings.quality > 2 || !(settings.musicVolume >= 0 && settings.musicVolume <= 1 &&
                    settings.uiVolume >= 0 && settings.uiVolume <= 1 && settings.battleVolume >= 0 && settings.battleVolume <= 1))
                    throw new InvalidDataException();
                if (settings.keys == null || settings.keys.Length != Defaults().Length ||
                    !(settings.scale >= .75f && settings.scale <= 1.5f && settings.sensitivity >= .25f &&
                      settings.sensitivity <= 3 && settings.fov >= 60 && settings.fov <= 115) ||
                    (uint)settings.layer > 2 || (uint)settings.palette > 2 || (uint)settings.groupColor > 2)
                    throw new InvalidDataException();
                for (int i = 0; i < settings.keys.Length; i++)
                {
                    var key = settings.keys[i];
                    if (key == Key.None && i == (int)Helm.Fire) continue;
                    if (key == Key.None || !Enum.IsDefined(typeof(Key), key) || settings.Conflict((Helm)i, key) >= 0)
                        throw new InvalidDataException();
                }
                return settings;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
            {
                Debug.LogWarning("G1 settings reset: " + ex.Message);
                return new G1Options();
            }
        }

        internal void Save(string path)
        {
            File.WriteAllText(path + ".tmp", JsonUtility.ToJson(this, true));
            if (File.Exists(path)) File.Replace(path + ".tmp", path, null);
            else File.Move(path + ".tmp", path);
        }
    }

    internal sealed class G1Catalog
    {
        private readonly Dictionary<string, Dictionary<string, string>> languages = new();
        private readonly HashSet<string> reported = new();
        internal IEnumerable<string> Languages => languages.Keys;
        internal string Language = "ru";

        internal G1Catalog(string folder)
        {
            foreach (var file in Directory.GetFiles(folder, "*.txt"))
            {
                var entries = new Dictionary<string, string>();
                foreach (var line in File.ReadLines(file))
                {
                    int split = line.IndexOf('=');
                    if (split > 0) entries[line.Substring(0, split)] = line.Substring(split + 1);
                }
                languages[Path.GetFileNameWithoutExtension(file)] = entries;
            }
        }

        internal string Text(string key, params object[] args)
        {
            if (languages.TryGetValue(Language, out var catalog) && catalog.TryGetValue(key, out string value))
            {
                try { return string.Format(value, args); }
                catch (FormatException) { }
            }
            if (reported.Add(Language + "/" + key)) Debug.LogWarning($"G1 fallback {Language}/{key}");
            return languages["ru"].TryGetValue(key, out var ru) ? string.Format(ru, args) : key;
        }
    }

    internal sealed class G1Clock
    {
        internal static readonly double[] Rates = { .25, .5, 1, 2, 4 };
        internal int Index = 2;
        internal double Rate => Rates[Index];
        internal double Actual, Fps, TickMs;
        internal bool Limited => limitTime > 0;
        private double remainder, interval, limitTime, cost;
        private int frames, ticks;

        internal void Throttle() => limitTime = .65;

        internal int Budget(double elapsed, bool paused)
        {
            if (paused)
            {
                remainder = limitTime = 0;
                return 0;
            }
            // Only a fraction of a tick carries over. Leave headroom for rendering and input.
            double requested = remainder + elapsed * Rate;
            int due = (int)Math.Floor((requested + 1e-10) / .02);
            remainder = Math.Max(0, requested - due * .02);
            int budget = (int)Math.Max(1, Math.Min(8, 14 / Math.Max(.01, TickMs)));
            limitTime = due > budget ? .65 : Math.Max(0, limitTime - elapsed);
            return Math.Min(due, budget);
        }

        internal void Measure(double elapsed, int steps, double milliseconds)
        {
            frames++;
            interval += elapsed;
            ticks += steps;
            cost += milliseconds;
            if (interval < .5) return;
            Actual = ticks * .02 / interval;
            Fps = frames / interval;
            TickMs = ticks > 0 ? cost / ticks : 0;
            frames = ticks = 0;
            interval = cost = 0;
        }
    }
}
