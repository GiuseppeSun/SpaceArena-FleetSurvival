using System;
using System.Linq;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using NUnit.Framework;
using UnityEngine;

namespace FleetSurvival.PlayMode.Tests
{
    public sealed class AlphaSurvivalTests
    {
        private static ShipKinematics At(float z) =>
            new(new Vector3(0,0,z), Quaternion.identity, Vector3.zero, Vector3.zero);

        [Test]
        public void CommissionFittedShipOnceAndKeepDamageOnRestore()
        {
            using var run = new CombatRun();
            using var weapons = new P3WeaponRun(run);
            var hull = SurvivalCatalog.Stock.FleetHulls.Ships[0];
            var first = hull.Spawn(run,At(500));
            weapons.Attach(first,hull.Class,hull.Installations);
            var fit = new P3Outfitting(run,weapons,first.Snapshot.Id);
            var yard = fit.Workshop;
            var plan = yard.Plans.Single();
            var parts = plan.Parts.ToList();
            foreach (string key in new[]{"module.b9.test.brace","module.b9.test.regenerator"})
            {
                Assert.True(yard.Research(key));
                var item = yard.Make(key);
                parts.Add(fit.Positions(plan,item).First(x=>fit.Preview(plan with {Parts=parts.Append(x).ToArray()})!=null));
            }
            plan = yard.Confirm(plan,parts,p=>fit.Preview(p)!=null);
            Assert.True(yard.BuyRight(0));
            plan = yard.Schedule(plan,2);
            var ship = hull.Spawn(run,At(-500));
            weapons.Attach(ship,hull.Class,hull.Installations);
            var id = ship.Snapshot.Id;
            yard.Advance(100,2,_=>1,p=>fit.EquipNew(id.Value,p)?id.Value:0);
            var full = ship.Snapshot;
            Assert.AreEqual(1800,full.Resources.Hull);
            Assert.AreEqual(3600,full.Resources.Shield);
            Assert.AreEqual(full.Stats.MaxShield,full.Resources.Shield);
            Assert.AreEqual(full.Stats.MaxHull,full.Resources.Hull);
            var damaged=run.CaptureResources(id);
            damaged.Shield=7;
            damaged.Hull=322;
            run.RestoreResources(id,damaged);
            Assert.False(fit.EquipNew(id.Value,plan));
            Assert.AreEqual(322,ship.Snapshot.Resources.Hull);
            Assert.AreEqual(7,ship.Snapshot.Resources.Shield);
        }

        [Test]
        public void StationUsesFiveUpgradesWithoutFreeRepair()
        {
            using var run = new CombatRun();
            using var weapons = new P3WeaponRun(run);
            var yard = new P3Workshop("starter",99);
            Assert.True(yard.ApplyStartBonus(2000,0));
            var station = new P3Station(run,weapons,yard);
            Assert.True(run.TryGetModuleCarrier(station.Id,out _,out var category));
            Assert.AreEqual(P3ModuleCarrier.Base,category);
            for (int i=0;i<5;i++) Assert.True(yard.Improve(i));
            var s=station.Motor.Snapshot;
            Assert.AreEqual(1200000,s.Stats.MaxHull);
            Assert.AreEqual(1000000,s.Resources.Hull);
            Assert.AreEqual(7200,s.Stats.MaxShield);
            Assert.AreEqual(6000,s.Resources.Shield);
            Assert.AreEqual(66,s.Stats.ShieldRecoveryPerSecond);
            Assert.AreEqual(172.5,s.Stats.P3Resources.GeneratorPowerMW);
            Assert.AreEqual(3600,s.Stats.P3Resources.MaxWeaponEnergyMJ);
            Assert.AreEqual(3000,s.P3WeaponEnergyMJ);
            Assert.True(yard.Repair(100000));
            Assert.AreEqual(1100000,station.Motor.Snapshot.Resources.Hull);
        }

        [Test]
        public void StationFallsToOrdinaryEnemyFire()
        {
            using var run = new CombatRun();
            using var weapons = new P3WeaponRun(run);
            var yard = new P3Workshop("starter",99,1200);
            var station = new P3Station(run,weapons,yard);
            var waves = new P3WaveRun(yard);
            var hull=SurvivalCatalog.Stock.FleetHulls.Ships[0];
            var enemy=hull.Spawn(run,At(-900),ShipSide.Enemy);
            var gun=weapons.Attach(enemy,hull.Class,hull.Installations).Mounts[0];
            Assert.True(weapons.Equip(gun,0,SurvivalCatalog.Stock.P3Weapons.B8Models[1]));
            gun.LockedTarget=station.Id;
            gun.TrackAiTarget=gun.RepeatAutomatic=true;
            run.Movement.Paused=false;
            for(int i=0;i<4000 && !yard.Ended;i++) run.AdvanceStep();
            Assert.True(yard.Ended);
            Assert.False(waves.CloseStep());
            Assert.True(waves.Defeated);
            Assert.AreEqual(P3RunPhase.Finished,waves.Phase);
        }

        [Test]
        public void StationGunsConsumeEnergyAndReserveStock()
        {
            using var run = new CombatRun();
            using var weapons = new P3WeaponRun(run);
            var hull=SurvivalCatalog.Stock.FleetHulls.Ships[0];
            var player=hull.Spawn(run,At(850));
            var fit=new P3Outfitting(run,weapons,player.Snapshot.Id,survival:true);
            var yard=fit.Workshop;
            var station=new P3Station(run,weapons,yard);
            var spare=yard.Make("weapon.b8.test.beam.pulse");
            Assert.True(station.FitGun(1,spare.Id));
            Assert.False(yard.Free(spare.Id));
            Assert.False(station.FitGun(2,spare.Id));
            var enemy=hull.Spawn(run,At(1400),ShipSide.Enemy);
            station.Track(new[]{enemy.Snapshot.Id});
            run.Movement.Paused=false;
            for (int i=0;i<300 && station.Motor.Snapshot.P3WeaponEnergyMJ==3000;i++) run.AdvanceStep();
            Assert.Less(station.Motor.Snapshot.P3WeaponEnergyMJ,3000);
            Assert.True(station.FitGun(1,0));
            Assert.True(yard.Free(spare.Id));
        }

        [Test]
        public void ResearchFunctionalEquipmentAndRespectClassLimits()
        {
            using var run = new CombatRun();
            using var weapons = new P3WeaponRun(run);
            var fit=new P3Outfitting(run,weapons,new InstanceId(1));
            var yard=fit.Workshop;
            var heavy=yard.Create(3);
            foreach(string model in new[]{"module.b7.test.pd.1x1","module.b7.test.repair","module.b9.test.reserve"})
            {
                Assert.True(yard.Research(model));
                var part=yard.Make(model);
                Assert.NotNull(part);
                var shape=fit.Positions(heavy,part).First();
                Assert.NotNull(fit.Preview(heavy with {Parts=new[]{shape}}));
                if (model.Contains("b7")) Assert.False(fit.Positions(yard.Plans.First(),part).Any());
            }
        }
    }
}
