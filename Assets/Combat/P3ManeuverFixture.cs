using System;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal readonly struct P3ManeuverFixture
    {
        internal readonly FleetHullClass Class;
        internal readonly ShipSide Side;
        internal readonly ShipKinematics Pose;
        internal readonly bool Automatic;

        internal P3ManeuverFixture(FleetHullClass kind, Vector3 position, bool automatic = true,
            ShipSide side = ShipSide.Player, Vector3 speed = default, float yaw = 0)
        {
            Class = kind;
            Side = side;
            Automatic = automatic;
            Pose = new ShipKinematics(position, Quaternion.Euler(0, yaw, 0), speed, Vector3.zero);
        }

        internal static P3ManeuverFixture[] For(string scenario) => scenario switch
        {
            "attack-run" => new P3ManeuverFixture[]
            {
                new(FleetHullClass.F, new(-750, 0, -2950)), new(FleetHullClass.D, new(0, 900, -3100)),
                new(FleetHullClass.C, new(850, 0, -3400)),
                new(FleetHullClass.A, Vector3.zero, false, ShipSide.Enemy, new Vector3(12, 0, 0), 90)
            },
            "attack-edge" => new P3ManeuverFixture[]
            {
                new(FleetHullClass.F, new(0, 0, 20600), speed: new Vector3(0, 0, 250)),
                new(FleetHullClass.E, new(0, 0, 23700), false, ShipSide.Enemy)
            },
            "orbit" => new P3ManeuverFixture[]
            {
                new(FleetHullClass.O, new(-3000, 550, -4700), speed: new Vector3(20, 6, 0), yaw: -35),
                new(FleetHullClass.A, new(3400, -450, -4000), yaw: 80),
                new(FleetHullClass.E, Vector3.zero, false, ShipSide.Enemy, new Vector3(12, 0, 0), 90)
            },
            "retreat" => new P3ManeuverFixture[]
            {
                new(FleetHullClass.F, new(-600, 0, -1250)), new(FleetHullClass.U, new(450, 0, -800)),
                new(FleetHullClass.O, new(0, 0, 1250), false, ShipSide.Enemy)
            },
            "avoidance" => new P3ManeuverFixture[]
            {
                new(FleetHullClass.F, new(-1300, 0, -900), speed: new Vector3(0, 0, 420)),
                new(FleetHullClass.E, new(-1300, 0, 10), false),
                new(FleetHullClass.U, new(1100, 0, -260), speed: new Vector3(0, 0, 140)),
                new(FleetHullClass.U, new(1100, 0, 260), speed: new Vector3(0, 0, -140), yaw: 180),
                new(FleetHullClass.F, new(0, 0, 24600), speed: new Vector3(0, 0, 300)),
                new(FleetHullClass.E, new(-1300, 0, 3200), false, ShipSide.Enemy)
            },
            "guided" => new P3ManeuverFixture[]
            {
                new(FleetHullClass.U, Vector3.zero),
                new(FleetHullClass.E, new(700, 0, -3400), false, ShipSide.Enemy)
            },
            _ => new P3ManeuverFixture[]
            {
                new(FleetHullClass.U, Vector3.zero),
                new(FleetHullClass.E, new(700, 0, -3400), false)
            }
        };

        internal static InstanceId LaunchOrdinary(ProjectileRun flights, InstanceId source, ShipSide side,
            ShotOrigin origin, Vector3 position, Vector3 direction, InstallationCalibre calibre = InstallationCalibre.L,
            float speed = 900, float range = 3500)
        {
            var shot = new OrdinaryShot(source, side, origin, new DefinitionId("weapon.c2.diagnostic"),
                new DefinitionId("mount.c2.diagnostic"), source, 0, (int)calibre, (float3)position, (float3)direction,
                default, speed, range, 0, 0, 1500, 900, ProjectileStyle.Cannon);
            var shots = new[] { shot };
            Span<InstanceId> ids = stackalloc InstanceId[1];
            if (!flights.TryLaunchOrdinaryBatch(shots, ids, () => true))
                throw new InvalidOperationException("Could not launch the C2 ordinary fixture.");
            return ids[0];
        }

        internal static InstanceId LaunchGuided(ProjectileRun flights, InstanceId source, InstanceId target,
            ShipSide side, Vector3 position, GuidedFamily family)
        {
            var parameters = new GuidedParameters(family, family == GuidedFamily.Torpedo ? GuidedFuse.Proximity : GuidedFuse.Contact,
                300, 410, 30, 12, 12, 4200, 50, family == GuidedFamily.Torpedo ? 34 : 0, 120, 10, true);
            var launch = new GuidedLaunch(source, side, ShotOrigin.Manual, new DefinitionId("weapon.c2.guided"),
                new DefinitionId("mount.c2.diagnostic"), source, 0, (int)InstallationCalibre.L, target,
                (float3)position, new double3(0, 0, 1), default, 6500, 1500, 900, parameters, 1, 60);
            var launches = new[] { launch };
            Span<InstanceId> ids = stackalloc InstanceId[1];
            if (!flights.TryLaunchGuidedBatch(launches, ids, () => true))
                throw new InvalidOperationException("Could not launch the C2 guided fixture.");
            return ids[0];
        }
    }
}
