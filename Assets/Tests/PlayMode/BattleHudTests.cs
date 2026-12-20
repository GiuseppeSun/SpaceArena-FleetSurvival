using System;
using System.IO;
using FleetSurvival.Combat;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FleetSurvival.PlayMode.Tests
{
    public sealed class BattleHudTests
    {
        [TestCase(0, 25)]
        [TestCase(1, 50)]
        [TestCase(2, 100)]
        [TestCase(3, 200)]
        [TestCase(4, 400)]
        public void TwoSecondsAtSixtyFrames(int index, int expected)
        {
            var clock = new G1Clock { Index = index };
            int sum = 0;
            for (int i = 0; i < 120; i++) sum += clock.Budget(1d / 60, false);
            Assert.AreEqual(expected, sum);
            Assert.IsFalse(clock.Limited);
            Assert.AreEqual(0, clock.Budget(5, true));
        }

        [Test]
        public void OverloadDropsWholeTicksWithoutReplayingBacklog()
        {
            var clock = new G1Clock { Index = 4 };
            clock.Measure(.5, 25, 250);
            Assert.AreEqual(1, clock.Budget(2, false));
            Assert.IsTrue(clock.Limited);
            Assert.AreEqual(0, clock.Budget(.001, false));
            Assert.AreEqual(1, clock.Actual);
            Assert.AreEqual(10, clock.TickMs);
            clock.Budget(1, true);
            Assert.IsFalse(clock.Limited);
        }

        [Test]
        public void MarkerThresholdUsesHysteresisAndExplicitOverrides()
        {
            Assert.True(FleetHullArena.MarkerAt(0, 11, false));
            Assert.True(FleetHullArena.MarkerAt(0, 14, true));
            Assert.False(FleetHullArena.MarkerAt(0, 17, true));
            Assert.False(FleetHullArena.MarkerAt(0, 14, false));
            Assert.True(FleetHullArena.MarkerAt(2, 500, false));
            Assert.False(FleetHullArena.MarkerAt(1, 1, true));
        }

        [Test]
        public void SeparatePreferencesSurviveReplacementAndRejectDuplicateKeys()
        {
            string path = Path.Combine(Application.temporaryCachePath, Guid.NewGuid() + ".json");
            try
            {
                var settings = new G1Options();
                settings.Save(path);
                Assert.AreEqual((int)Helm.Next, settings.Conflict(Helm.Pause, Key.Tab));
                settings.scale = 1.3f;
                settings.language = "demo";
                settings.keys[(int)Helm.Pause] = Key.P;
                settings.Save(path);
                var restored = G1Options.Read(path);
                Assert.AreEqual(Key.P, restored[Helm.Pause]);
                Assert.AreEqual("demo", restored.language);
                Assert.AreEqual(1.3f, restored.scale);
                restored.keys[0] = Key.Tab;
                restored.Save(path);
                Assert.AreEqual(Key.Space, G1Options.Read(path)[Helm.Pause]);
            }
            finally { File.Delete(path); }
        }

        [Test]
        public void DemoUsesRussianFallbackForMissingParameterizedEntry()
        {
            var catalog = new G1Catalog(Path.Combine(Application.streamingAssetsPath, "Languages")) { Language = "demo" };
            Assert.AreEqual("Resume", catalog.Text("resume"));
            Assert.AreEqual("База   8 HP", catalog.Text("base", 8));
        }
    }
}
