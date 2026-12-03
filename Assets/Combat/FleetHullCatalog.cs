using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using FleetSurvival.Core;
using UnityEngine;
using static FleetSurvival.Combat.CatalogDocument;
using static FleetSurvival.Combat.SurvivalCatalog;

namespace FleetSurvival.Combat
{
    internal enum FleetHullClass { F, D, C, U, O, E, A }
    internal enum InstallationKind { Gimbal, Turret }
    internal enum InstallationCalibre { S, M, L, XL }

    internal readonly struct HullInstallation
    {
        internal readonly DefinitionId Id;
        internal readonly InstallationKind Kind;
        internal readonly InstallationCalibre Calibre;
        internal readonly Vector3 Position;
        internal readonly Quaternion Orientation;
        internal readonly int Barrels;
        internal readonly float DegreesPerSecond, ConeHalfAngle, AzimuthLimit, MinimumElevation, MaximumElevation;

        internal (DefinitionId Installation, int Slot) SlotId(int slot)
        {
            if ((uint)slot >= (uint)Barrels)
                throw new ArgumentOutOfRangeException(nameof(slot));
            return (Id, slot);
        }

        // Temporary diagnostic geometry in metres, relative to the accepted mount frame.
        internal Vector3 TraversePivot => Kind == InstallationKind.Turret ? Vector3.up * 0.25f : Vector3.zero;
        internal Vector3 BreechOffset(int slot)
        {
            SlotId(slot);
            return Vector3.right * (slot - (Barrels - 1) * 0.5f) * 1.5f;
        }
        internal Vector3 MuzzleOffset(int slot) => BreechOffset(slot) + Vector3.forward * (2f + (int)Calibre);

        internal HullInstallation(DefinitionId id, InstallationKind kind, InstallationCalibre calibre,
            Vector3 position, Quaternion orientation, int barrels, float degreesPerSecond, float coneHalfAngle,
            float azimuthLimit, float minimumElevation, float maximumElevation)
        {
            Id = id;
            Kind = kind;
            Calibre = calibre;
            Position = position;
            Orientation = orientation;
            Barrels = barrels;
            DegreesPerSecond = degreesPerSecond;
            ConeHalfAngle = coneHalfAngle;
            AzimuthLimit = azimuthLimit;
            MinimumElevation = minimumElevation;
            MaximumElevation = maximumElevation;
        }
    }

    internal sealed class FleetHull
    {
        internal FleetHullClass Class { get; }
        internal ShipConfiguration Configuration { get; }
        internal Vector2Int Grid { get; }
        internal IReadOnlyList<HullInstallation> Installations { get; }
        internal HullFlightProfile Flight => Configuration.Hull.Motion.Flight;

        internal FleetHull(FleetHullClass hullClass, ShipConfiguration configuration, Vector2Int grid,
            IReadOnlyList<HullInstallation> installations)
        {
            Class = hullClass;
            Configuration = configuration;
            Grid = grid;
            Installations = installations;
        }

        internal Movement.ShipMotor Spawn(CombatRun run, ShipKinematics pose, ShipSide side = ShipSide.Player) =>
            run.AddShip(Configuration, pose, side, fleetClass: Class);
    }

    internal readonly struct BaseInstallationPlan
    {
        internal readonly InstallationCalibre Calibre;
        internal readonly int Count, BarrelsPerInstallation;

        internal BaseInstallationPlan(InstallationCalibre calibre, int count, int barrelsPerInstallation)
        {
            Calibre = calibre;
            Count = count;
            BarrelsPerInstallation = barrelsPerInstallation;
        }
    }

    internal sealed class StationaryBaseGeometry
    {
        internal DefinitionId Id { get; }
        internal Vector2Int Grid { get; }
        internal IReadOnlyList<BaseInstallationPlan> ProvisionalInstallations { get; }

        internal StationaryBaseGeometry(DefinitionId id, Vector2Int grid,
            IReadOnlyList<BaseInstallationPlan> provisionalInstallations)
        {
            Id = id;
            Grid = grid;
            ProvisionalInstallations = provisionalInstallations;
        }
    }

    internal sealed class FleetHullCatalog
    {
        internal const string ResourceName = "FleetHulls";
        internal IReadOnlyList<FleetHull> Ships { get; }
        internal StationaryBaseGeometry Base { get; }
        private readonly Dictionary<DefinitionId, FleetHull> byId = new();

        [Serializable] private sealed class Document { public HullData[] ships; public BaseData stationaryBase; }

        [Serializable] private sealed class HullData
        {
            public string id, name, hullClass;
            public float[] size;
            public int gridWidth, gridHeight;
            public float massKilograms, forwardSpeed, lateralSpeed, reverseSpeed, accelerationTime, turnTime,
                angularRiseTime, lateralRatio, reverseRatio, brakeRatio;
            public ResourceData resources;
            public InstallationData[] installations;
        }

        [Serializable] private sealed class ResourceData
        {
            public float maxHullHP, maxShieldF, shieldRecoveryFPerSecond, shieldRecoveryDelaySeconds,
                maxWeaponEnergyMJ, generatorPowerMW;
        }

        [Serializable] private sealed class InstallationData
        {
            public string id, kind, calibre;
            public float[] position, euler;
            public int barrels;
            public float degreesPerSecond, coneHalfAngle, azimuthLimit, minimumElevation, maximumElevation;
        }

        [Serializable] private sealed class BaseData
        {
            public string id;
            public int gridWidth, gridHeight;
            public BasePlanData[] provisionalInstallations;
        }

        [Serializable] private sealed class BasePlanData { public string calibre; public int count, barrelsPerInstallation; }

        internal FleetHull Get(DefinitionId id) => byId[id];

        internal FleetHullCatalog(CatalogDocument document)
        {
            var data = document.Read<Document>("coneHalfAngle", "azimuthLimit", "minimumElevation", "maximumElevation");
            var definitions = new DefinitionCatalog();
            var classes = new HashSet<FleetHullClass>();
            var ships = new List<FleetHull>();
            foreach (var hull in data.ships)
            {
                var id = Id(ResourceName, hull.id, "id", hull.id);
                var hullClass = EnumValue<FleetHullClass>(ResourceName, hull.id, "hullClass", hull.hullClass);
                Require(ResourceName, hull.id, "hullClass", classes.Add(hullClass), "duplicate ship class");
                Require(ResourceName, hull.id, "id", !byId.ContainsKey(id), "duplicate hull ID");
                Require(ResourceName, hull.id, "name", !string.IsNullOrWhiteSpace(hull.name), "display name is empty");
                var size = Vector(hull.id, "size", hull.size);
                Require(ResourceName, hull.id, "size", size.x > 0 && size.y > 0 && size.z > 0, "expected positive dimensions");
                var grid = Grid(hull.id, hull.gridWidth, hull.gridHeight);
                int approvedGrid = hullClass switch
                {
                    FleetHullClass.F => 3, FleetHullClass.D => 4, FleetHullClass.C => 5, FleetHullClass.U => 6,
                    FleetHullClass.O => 8, FleetHullClass.E => 10, _ => 12
                };
                Require(ResourceName, hull.id, "grid", grid.x == approvedGrid && grid.y == approvedGrid,
                    $"approved grid is {approvedGrid}×{approvedGrid}");
                Require(ResourceName, hull.id, "massKilograms", hull.massKilograms > 0, "expected positive mass");
                Require(ResourceName, hull.id, "speeds", hull.forwardSpeed > 0 && hull.lateralSpeed > 0 &&
                    hull.lateralSpeed <= hull.forwardSpeed && hull.reverseSpeed > 0 && hull.reverseSpeed <= hull.forwardSpeed,
                    "expected positive lateral and reverse limits within forward speed");
                Require(ResourceName, hull.id, "timing", hull.accelerationTime > 0 && hull.angularRiseTime > 0 &&
                    hull.turnTime > 2 * hull.angularRiseTime, "invalid acceleration time or trapezoidal turn");
                Require(ResourceName, hull.id, "ratios", hull.lateralRatio > 0 && hull.reverseRatio > 0 &&
                    hull.brakeRatio > 0, "expected positive acceleration ratios");
                var motion = new HullMotion(new HullFlightProfile(size, hull.massKilograms, hull.forwardSpeed,
                    hull.lateralSpeed, hull.reverseSpeed, hull.accelerationTime, hull.turnTime, hull.angularRiseTime,
                    hull.lateralRatio, hull.reverseRatio, hull.brakeRatio));
                Require(ResourceName, hull.id, "motion", float.IsFinite(motion.BrakeThrust) &&
                    float.IsFinite(motion.AngularAcceleration) && motion.BrakeThrust > 0, "motion exceeds numeric range");

                definitions.Register(new HullDefinition(id, hull.name, Resources(hull), motion));
                var ship = new FleetHull(hullClass, new ShipConfiguration(definitions, id), grid, Installations(hull, size));
                byId.Add(id, ship);
                ships.Add(ship);
            }
            Require(ResourceName, "ships", "hullClass", classes.Count == Enum.GetValues(typeof(FleetHullClass)).Length,
                "catalog requires one definition per ship class");
            ships.Sort((a, b) => a.Class.CompareTo(b.Class));
            Ships = ships.AsReadOnly();
            Base = LoadBase(data.stationaryBase);
        }

        private static P3ResourceProfile Resources(HullData hull)
        {
            var resources = hull.resources;
            try
            {
                return new P3ResourceProfile(resources.maxHullHP, resources.maxShieldF,
                    resources.shieldRecoveryFPerSecond, resources.shieldRecoveryDelaySeconds,
                    resources.maxWeaponEnergyMJ, resources.generatorPowerMW);
            }
            catch (ArgumentOutOfRangeException error)
            {
                throw Error(ResourceName, hull.id, $"resources.{error.ParamName}",
                    "expected a finite value within the supported resource range (positive for maxHullHP)");
            }
        }

        private static ReadOnlyCollection<HullInstallation> Installations(HullData hull, Vector3 size)
        {
            var ids = new HashSet<DefinitionId>();
            var result = new List<HullInstallation>();
            foreach (var mount in hull.installations)
            {
                var id = Id(ResourceName, hull.id, "installations.id", mount.id);
                Require(ResourceName, hull.id, mount.id, ids.Add(id), "duplicate installation ID");
                var kind = EnumValue<InstallationKind>(ResourceName, hull.id, mount.id + ".kind", mount.kind);
                var calibre = EnumValue<InstallationCalibre>(ResourceName, hull.id, mount.id + ".calibre", mount.calibre);
                var point = Vector(hull.id, mount.id + ".position", mount.position);
                var half = size * 0.5f;
                Require(ResourceName, hull.id, mount.id, Mathf.Abs(point.x) <= half.x && Mathf.Abs(point.y) <= half.y &&
                    Mathf.Abs(point.z) <= half.z, "installation outside hull envelope");
                var orientation = Quaternion.Euler(Vector(hull.id, mount.id + ".euler", mount.euler));
                bool turret = kind == InstallationKind.Turret;
                int barrels = turret ? (int)calibre : 1;
                Require(ResourceName, hull.id, mount.id, (turret ? calibre != InstallationCalibre.S :
                    calibre != InstallationCalibre.XL) && mount.barrels == barrels, "invalid calibre or barrel count");
                bool validSector = turret
                    ? mount.coneHalfAngle == 0 && mount.azimuthLimit is > 0 and <= 180 &&
                        mount.minimumElevation >= -90 && mount.maximumElevation <= 90 &&
                        mount.minimumElevation < mount.maximumElevation
                    : mount.coneHalfAngle is > 0 and <= 90 && mount.azimuthLimit == 0 &&
                        mount.minimumElevation == 0 && mount.maximumElevation == 0;
                Require(ResourceName, hull.id, mount.id, mount.degreesPerSecond > 0 && validSector, "invalid traverse limits");
                result.Add(new HullInstallation(id, kind, calibre, point, orientation, barrels, mount.degreesPerSecond,
                    mount.coneHalfAngle, mount.azimuthLimit, mount.minimumElevation, mount.maximumElevation));
            }
            return result.AsReadOnly();
        }

        private StationaryBaseGeometry LoadBase(BaseData data)
        {
            var id = Id(ResourceName, data.id, "id", data.id);
            Require(ResourceName, data.id, "id", !byId.ContainsKey(id), "base ID is also used by a ship");
            var grid = Grid(data.id, data.gridWidth, data.gridHeight);
            Require(ResourceName, data.id, "grid", grid.x == 16 && grid.y == 16, "approved base grid is 16×16");
            var plans = new List<BaseInstallationPlan>();
            var calibres = new HashSet<InstallationCalibre>();
            foreach (var item in data.provisionalInstallations)
            {
                var calibre = EnumValue<InstallationCalibre>(ResourceName, data.id, "calibre", item.calibre);
                Require(ResourceName, data.id, "provisionalInstallations", calibres.Add(calibre) && item.count > 0 &&
                    calibre != InstallationCalibre.S && item.barrelsPerInstallation == (int)calibre,
                    "invalid provisional turret group");
                plans.Add(new BaseInstallationPlan(calibre, item.count, item.barrelsPerInstallation));
            }
            return new StationaryBaseGeometry(id, grid, plans.AsReadOnly());
        }

        private static Vector2Int Grid(string id, int width, int height)
        {
            Require(ResourceName, id, "grid", width is > 0 and <= 16 && height is > 0 and <= 16,
                "grid dimensions must be in [1, 16]");
            return new Vector2Int(width, height);
        }

        private static Vector3 Vector(string id, string field, float[] value)
        {
            Require(ResourceName, id, field, value.Length == 3, "expected three components in X, Y, Z order");
            return new Vector3(value[0], value[1], value[2]);
        }

    }
}
