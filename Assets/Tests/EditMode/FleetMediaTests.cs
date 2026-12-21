using System;
using System.IO;
using System.Linq;
using UnityEngine;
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

        [Test]
        public void ProfilesCoverEveryEquippableModel()
        {
            var data=FleetMedia.Read(true);
            foreach(var model in SurvivalCatalog.Stock.P3Weapons.Models)
            {
                int c=(int)model.Calibre, f=(int)model.Family;
                Assert.Positive(data.scale[c]*data.widths[f],model.Name);
                Assert.Positive(data.duration[c]);
                Assert.Positive(data.layers[c]);
                Assert.That(data.tails[f],Is.InRange(1,50));
            }
            Assert.That(data.marker,Is.Ordered.Ascending);
        }

        [TestCase(720)]
        [TestCase(1080)]
        [TestCase(2160)]
        public void StrategicZoomHoldsBothSidesOfEachThreshold(int height)
        {
            var data=FleetMedia.Read(true);
            float far=data.lod[0],near=data.lod[1];
            foreach(float width in data.widths)
            foreach(float scale in data.scale)
            {
                int detail=2;
                for(float d=1;d<100000;d*=1.08f)
                {
                    int next=FleetMedia.Detail(height*width*scale/d,detail,far,near);
                    Assert.That(next,Is.InRange(0,detail));
                    detail=next;
                }
                Assert.Zero(detail);
            }
            Assert.Zero(FleetMedia.Detail(far,0,far,near));
            Assert.AreEqual(1,FleetMedia.Detail(far,1,far,near));
            Assert.AreEqual(1,FleetMedia.Detail(near,1,far,near));
            Assert.AreEqual(2,FleetMedia.Detail(near,2,far,near));
        }

        [Test]
        public void MarkerUsesProjectedVelocityAndKeepsLastHeadingEndOn()
        {
            var prev=FleetMedia.Heading(Vector2.one,Vector2.one+Vector2.left*4,Vector2.up);
            Assert.AreEqual(Vector2.left,prev);
            Assert.AreEqual(prev,FleetMedia.Heading(Vector2.zero,Vector2.zero,prev));
        }

        [Test]
        public void SynthPatchesAreFiniteAudibleAndBounded()
        {
            var data=FleetMedia.Read(true);
            for(int id=0;id<22;id++)
            {
                var clip=FleetSound.Samples(id,id<data.tones.Length?data.tones[id]:0);
                Assert.IsTrue(clip.All(x=>float.IsFinite(x) && Mathf.Abs(x)<=1),id.ToString());
                Assert.IsTrue(clip.Any(x=>Mathf.Abs(x)>.01f),id.ToString());
            }
        }
    }
}
