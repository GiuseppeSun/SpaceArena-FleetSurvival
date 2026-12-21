using System;
using System.IO;
using FleetSurvival.Combat;
using NUnit.Framework;

namespace FleetSurvival.EditMode.Tests
{
    public sealed class FleetMediaTests
    {
        [TestCase(1,0)]
        [TestCase(.75001,0)]
        [TestCase(.75,1)]
        [TestCase(.5,2)]
        [TestCase(.25,2)]
        [TestCase(.24999,3)]
        [TestCase(0,4)]
        public void DamageThresholds(double fraction, int expected)
        {
            Assert.That(FleetMedia.Damage(fraction), Is.EqualTo(expected));
        }

        [Test]
        public void DistantHeavyFireSurvivesNearSmallFire()
        {
            Assert.That(FleetMedia.Score(2,50000),Is.GreaterThan(FleetMedia.Score(1,0)));
            Assert.That(FleetMedia.Score(3,50000,true),Is.GreaterThan(FleetMedia.Score(3,0)));
        }

        [Test]
        public void AudioAndGraphicsAreIndependentOfBindings()
        {
            string path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
            try
            {
                File.WriteAllText(path,"{\"scale\":1.1}");
                var settings=G1Options.Read(path);
                Assert.That(settings.quality,Is.EqualTo(1));
                Assert.That(settings.musicVolume,Is.Positive);
                settings.musicVolume=0;
                settings.quality=2;
                settings.Save(path);
                var disk=G1Options.Read(path);
                Assert.That(disk.musicVolume,Is.Zero);
                Assert.That(disk.battleVolume,Is.Positive);
                Assert.That(disk.uiVolume,Is.Positive);
                Assert.That(disk.quality,Is.EqualTo(2));
                Assert.That(disk.scale,Is.EqualTo(1.1f));
                StringAssert.Contains("\"keys\"",File.ReadAllText(path));
            }
            finally { File.Delete(path); }
        }

        [Test]
        public void PresentationCatalogSupportsAllFamilies()
        {
            var data=FleetMedia.Read(true);
            Assert.That(data.colors.Length,Is.EqualTo(Enum.GetValues(typeof(P3WeaponFamily)).Length));
            Assert.That(data.limits,Is.Ordered.Ascending);
        }
    }
}
