using System;
using System.Linq;
using System.Text;
using UnityEngine;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private string ratingReport;
        private bool showRating = true;

        private void StartRatingDemo(string scenario, bool verify)
        {
            try
            {
                var catalog = SurvivalCatalog.Stock;
                var profile = RatingProfile.Default;
                var service = new P3Rating(profile);
                var report = new StringBuilder($"D1  {profile.Version}  /  {scenario}   F огонь   D защита   M движение   S поддержка   X условия\n");
                var inputs = catalog.FleetHulls.Ships.Select(P3Rating.Reference).ToArray();
                if (inputs.Length != 7) throw new InvalidOperationException("Reference count");
                foreach (var input in inputs)
                {
                    var r = service.Calculate(input);
                    if (r.Freeze().Units <= 0) throw new ArithmeticException();
                    string line = P3RatingTrial.Describe(r);
                    Debug.Log("D1-REF " + line);
                    report.AppendLine(line.Split(new[] { " PD=" }, StringSplitOptions.None)[0]);
                }
                string[] variants = scenario switch
                {
                    "reference" => new[] { "empty", "stock" },
                    "firepower" => new[] { "limited", "burst", "beam.continuous", "beam.charged", "beam.pulse" },
                    "defense" => new[] { "shield", "drive", "regenerator", "boost" },
                    "support" => new[] { "support" },
                    "snapshot" => new[] { "reserve", "boost" },
                    "mixed" => new[] { "stock", "reserve", "support", "limited" },
                    _ => throw new ArgumentException("Unknown D1 scenario")
                };
                foreach (var variant in variants)
                {
                    int index = variant switch { "support" or "reserve" => 3, "limited" => 1, _ => 0 };
                    string trial = P3RatingTrial.Battle(index, 41, variant);
                    Debug.Log(trial);
                    report.AppendLine(variant + "   " + trial.Substring(trial.IndexOf("ref=", StringComparison.Ordinal)).Split(new[] { " volleys=" }, StringSplitOptions.None)[0] +
                        trial.Substring(trial.IndexOf(" BR=", StringComparison.Ordinal)).Split(new[] { " peak=" }, StringSplitOptions.None)[0]);
                }
                if (scenario == "reference")
                {
                    var clock = Clock.StartNew();
                    double total = 0;
                    for (int i = 0; i < 10000; i++) total += service.Calculate(inputs[i % 7]).Total;
                    Debug.Log(FormattableString.Invariant($"D1-MASS n=10000 ms={clock.Elapsed.TotalMilliseconds:F3} sum={total:F4}"));
                }
                ratingReport = report.ToString();
                Debug.Log($"D1-PASS {scenario} {profile.Version}");
                if (verify) Application.Quit(0);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                Debug.LogError($"D1-FAIL {scenario}");
                if (verify) Application.Quit(2);
            }
        }

        private void OnRatingGUI()
        {
            if (ratingReport == null) return;
            if (GUI.Button(new Rect(Screen.width - 172, 74, 155, 28), showRating ? "Скрыть D1" : "Показать D1"))
                showRating = !showRating;
            if (!showRating) return;
            var rect = new Rect(16, 110, Screen.width - 32, 340);
            var saved = GUI.color;
            GUI.color = new Color(.025f,.045f,.085f,.96f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = saved;
            GUI.Label(new Rect(30, 120, rect.width - 24, 320), ratingReport,
                new GUIStyle(GUI.skin.label) { fontSize = 14 });
        }
    }
}
