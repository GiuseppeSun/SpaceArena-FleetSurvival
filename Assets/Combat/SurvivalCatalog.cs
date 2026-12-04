using System;
using System.Collections.Generic;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using UnityEngine;
using Object = UnityEngine.Object;
using static FleetSurvival.Combat.CatalogDocument;

namespace FleetSurvival.Combat
{
    internal sealed class SurvivalCatalog
    {
        private static readonly Lazy<SurvivalCatalog> stock = new(LoadResources);

        internal static SurvivalCatalog LoadResources() =>
            Load(name => Resources.Load<TextAsset>(name)?.text, path => Resources.Load<Object>(path) != null);

        internal static SurvivalCatalog Stock => stock.Value;

        private const string WeaponCatalog = "SurvivalWeapons", HullCatalog = "SurvivalHulls",
            ResearchCatalog = "SurvivalResearch";

        [Serializable] private sealed class WeaponsData { public WeaponData[] weapons; }
        [Serializable] private sealed class HullsData { public HullData[] hulls; }

        [Serializable] private sealed class WeaponData
        {
            public string id, style;
            public int tier;
            public float speed, range, costJoules, shieldDamageMegajoules, hullDamage;
            public double roundsPerMinute;
        }

        [Serializable] private sealed class HullData
        {
            public string id, profileId, name, contactClass;
            public float maxHull, shieldMegajoules, shieldRecoveryPerSecond, shieldDelaySeconds,
                energyJoules, generatorWatts;
            public float[] boxSize;
            public MotionData motion;
            public MountData[] mounts;
        }

        [Serializable] private sealed class MotionData
        {
            public float mass, length, radius, speed, forward, reverse, lateral, vertical, brakeRatio,
                coastRate, angularSpeed, angularAcceleration;
        }

        [Serializable] private sealed class MountData
        {
            public string weaponProfile, traverse;
            public float[] pivot;
            public float yawDegrees, barrelLength;
            public bool additionalBarrel, flipped, fullElevation;
        }

        [Serializable] private sealed class ResearchData
        {
            public ResearchEntry[] research;
            public ResourceEntry[] resources;
        }

        [Serializable] private sealed class ResearchEntry
        {
            public string id;
            public string[] prerequisites, resourceIds;
        }

        [Serializable] private sealed class ResourceEntry { public string id, path; }

        private readonly Dictionary<DefinitionId, FixedGun> weapons;
        private readonly Dictionary<DefinitionId, MixedShipProfile> hulls;
        internal readonly IReadOnlyList<EquipmentLayout> Layouts;
        internal readonly (IReadOnlyList<EquipmentItemDefinition> Items, DefinitionId Starter, EquipmentPlacement Placement) Equipment;
        internal readonly BattleRatingCalculator Rating;
        internal readonly WaveGenerator Waves;
        internal readonly IReadOnlyList<FleetRights.Offer> Rights;
        internal readonly RunEconomy.Settings Economy;
        internal readonly Shipyard.Settings Yard;
        internal FleetHullCatalog FleetHulls { get; }
        internal P3DiagnosticWeaponCatalog DiagnosticWeapons { get; }
        internal P3GuidedWeaponCatalog GuidedWeapons { get; }
        internal P3FireCatalog P3Weapons { get; }
        internal P3ModuleCatalog DiagnosticModules { get; }
        internal P3EquipmentCatalog EquipmentModules { get; }
        internal P3AiCatalog AiProfiles { get; }

        private SurvivalCatalog(Func<string, string> source, Func<string, bool> resourceExists)
        {
            CatalogDocument Read(string name) => new(name, source(name));

            weapons = LoadWeapons(Read(WeaponCatalog));
            hulls = LoadHulls(Read(HullCatalog), weapons);
            FleetHulls = new FleetHullCatalog(Read(FleetHullCatalog.ResourceName));
            DiagnosticWeapons = new P3DiagnosticWeaponCatalog(Read(P3DiagnosticWeaponCatalog.ResourceName));
            GuidedWeapons = new P3GuidedWeaponCatalog(Read(P3GuidedWeaponCatalog.ResourceName));
            P3Weapons = new P3FireCatalog(Read(P3FireCatalog.ResourceName), DiagnosticWeapons.Models, GuidedWeapons.Models);
            DiagnosticModules = new P3ModuleCatalog(Read(P3ModuleCatalog.ResourceName));
            EquipmentModules = new P3EquipmentCatalog(Read(P3EquipmentCatalog.ResourceName), DiagnosticModules, P3Weapons);
            AiProfiles = new P3AiCatalog(Read(P3AiCatalog.ResourceName));
            Layouts = EquipmentLayout.Load(Read(EquipmentLayout.CatalogName), hulls);
            Equipment = EquipmentStock.LoadCatalog(Read(EquipmentStock.CatalogName), weapons, Layouts);
            Rating = new BattleRatingCalculator(Read(BattleRatingCalculator.CatalogName));
            Rights = FleetRights.Load(Read(FleetRights.CatalogName), Layouts);
            Economy = RunEconomy.Load(Read(RunEconomy.CatalogName));
            Yard = Shipyard.Load(Read(Shipyard.CatalogName), Layouts,
                hulls[new DefinitionId("hull.survival.dreadnought")].BoxSize.z);
            Waves = WaveGenerator.Load(Read(WaveGenerator.CatalogName), Equipment.Items, Layouts, Rating, Economy);
            ValidateResearch(Read(ResearchCatalog), resourceExists);
        }

        internal static SurvivalCatalog Load(Func<string, string> source, Func<string, bool> resourceExists) =>
            new(source, resourceExists);

        internal FixedGun Weapon(string id) => weapons[new DefinitionId(id)];
        internal MixedShipProfile Hull(string id) => hulls[new DefinitionId(id)];

        private static Dictionary<DefinitionId, FixedGun> LoadWeapons(CatalogDocument document)
        {
            var result = new Dictionary<DefinitionId, FixedGun>();
            foreach (var entry in document.Read<WeaponsData>().weapons)
            {
                string key = entry.id;
                var id = Id(WeaponCatalog, key, "id", key);
                var style = EnumValue<ProjectileStyle>(WeaponCatalog, key, "style", entry.style);
                Require(WeaponCatalog, key, "tier", entry.tier > 0, "expected positive tier");
                Require(WeaponCatalog, key, "speed", entry.speed > 0, "expected positive speed");
                double lifetime = entry.range / (double)entry.speed;
                Require(WeaponCatalog, key, "range", entry.range > 0 && (float)lifetime > 0 &&
                    float.IsFinite((float)lifetime), "range or flight lifetime is unrepresentable");
                double interval = 60_000d / entry.roundsPerMinute;
                Require(WeaponCatalog, key, "roundsPerMinute", double.IsFinite(interval) && interval > 0 &&
                    lifetime * 1000 / interval < int.MaxValue - 1 &&
                    double.IsFinite(entry.roundsPerMinute / 60d * Math.Max(1f, Math.Max(entry.costJoules,
                        Math.Max(entry.hullDamage, entry.shieldDamageMegajoules)))),
                    "cadence yields unrepresentable interval, projectile capacity or per-second values");
                foreach (var (field, value) in new[] { ("costJoules", entry.costJoules),
                    ("shieldDamageMegajoules", entry.shieldDamageMegajoules), ("hullDamage", entry.hullDamage) })
                    Require(WeaponCatalog, key, field, value >= 0, "expected nonnegative value");
                Require(WeaponCatalog, key, "id", result.TryAdd(id, new FixedGun(entry.tier, entry.speed,
                    lifetime, interval, entry.costJoules, entry.shieldDamageMegajoules,
                    entry.hullDamage, style)), "duplicate weapon ID");
            }
            foreach (string key in new[] { "laser", "autocannon", "cannon", "cannon-dreadnought" })
                Require(WeaponCatalog, key, "id", result.ContainsKey(new DefinitionId(key)), "required stock model missing");
            return result;
        }

        private static Dictionary<DefinitionId, MixedShipProfile> LoadHulls(CatalogDocument document,
            IReadOnlyDictionary<DefinitionId, FixedGun> guns)
        {
            var result = new Dictionary<DefinitionId, MixedShipProfile>();
            var profiles = new HashSet<DefinitionId>();
            foreach (var entry in document.Read<HullsData>().hulls)
            {
                string key = entry.id;
                var id = Id(HullCatalog, key, "id", key);
                var profile = Id(HullCatalog, key, "profileId", entry.profileId);
                Require(HullCatalog, key, "profileId", profiles.Add(profile), "duplicate profile ID");
                Require(HullCatalog, key, "name", !string.IsNullOrWhiteSpace(entry.name), "display name is empty");
                Require(HullCatalog, key, "maxHull", entry.maxHull > 0, "expected positive hull capacity");
                foreach (var (field, value) in new[] { ("shieldMegajoules", entry.shieldMegajoules),
                    ("shieldRecoveryPerSecond", entry.shieldRecoveryPerSecond), ("shieldDelaySeconds", entry.shieldDelaySeconds),
                    ("energyJoules", entry.energyJoules), ("generatorWatts", entry.generatorWatts) })
                    Require(HullCatalog, key, field, value >= 0, "expected nonnegative value");
                var contact = EnumValue<ShipContactClass>(HullCatalog, key, "contactClass", entry.contactClass);
                var m = entry.motion;
                HullMotion motion;
                try
                {
                    motion = new HullMotion(m.mass, m.length, m.radius, m.speed, m.forward, m.reverse, m.lateral,
                        m.vertical, m.brakeRatio, m.coastRate, m.angularSpeed, m.angularAcceleration);
                }
                catch (ArgumentOutOfRangeException error)
                {
                    throw Error(HullCatalog, key, "motion." + error.ParamName, "outside the HullMotion contract");
                }
                Require(HullCatalog, key, "motion.mass", float.IsFinite(Math.Max(m.forward, Math.Max(m.reverse,
                    Math.Max(m.lateral, m.vertical))) / m.mass), "thrust divided by mass overflows");
                Require(HullCatalog, key, "boxSize", entry.boxSize.Length == 0 ||
                    entry.boxSize.Length == 3 && Array.TrueForAll(entry.boxSize, size => size > 0),
                    "expected an empty array for a capsule or three positive box extents");
                var size = entry.boxSize.Length == 0 ? Vector3.zero : Vector(entry.boxSize);
                var mounts = new WeaponMountSpec[entry.mounts.Length];
                long flightSlots = 0;
                for (int i = 0; i < mounts.Length; i++)
                {
                    var item = entry.mounts[i];
                    string path = $"mounts[{i}]";
                    var gunId = Id(HullCatalog, key, path + ".weaponProfile", item.weaponProfile);
                    Require(HullCatalog, key, path + ".weaponProfile", guns.TryGetValue(gunId, out var gun),
                        $"missing weapon '{gunId}'");
                    Require(HullCatalog, key, path + ".pivot", item.pivot.Length == 3 &&
                        float.IsFinite(Vector(item.pivot).sqrMagnitude), "expected three coordinates with representable magnitude");
                    Require(HullCatalog, key, path + ".barrelLength", item.barrelLength > 0 &&
                        float.IsFinite(item.barrelLength * item.barrelLength), "expected a positive and representable length");
                    var traverse = EnumValue<WeaponTraverse>(HullCatalog, key, path + ".traverse", item.traverse);
                    mounts[i] = new WeaponMountSpec(traverse, Vector(item.pivot), item.yawDegrees, item.barrelLength,
                        gun, additionalBarrel: item.additionalBarrel,
                        frame: item.flipped ? Quaternion.Euler(0, item.yawDegrees, 180) : null,
                        fullElevation: item.fullElevation);
                    flightSlots += MixedGun.SlotsPerMount(gun.FlightLifetime, gun.IntervalMilliseconds);
                }
                Require(HullCatalog, key, "mounts", flightSlots <= int.MaxValue, "projectile capacity overflows");
                var definitions = new DefinitionCatalog();
                definitions.Register(new HullDefinition(id, entry.name, entry.maxHull, motion));
                definitions.Register(new EquipmentDefinition(profile, entry.name + " resource module", entry.shieldMegajoules,
                    entry.energyJoules, entry.shieldRecoveryPerSecond, entry.shieldDelaySeconds, entry.generatorWatts));
                var hull = new MixedShipProfile(new ShipConfiguration(definitions, id, profile), contact, mounts, size);
                Require(HullCatalog, key, "id", result.TryAdd(id, hull), "duplicate hull ID");
            }
            foreach (string key in new[] { "hull.test.laser.fighter", "hull.test.laser.frigate", "hull.survival.dreadnought" })
                Require(HullCatalog, key, "id", result.ContainsKey(new DefinitionId(key)), "required stock hull missing");
            Require(HullCatalog, "hull.survival.dreadnought", "boxSize",
                result[new DefinitionId("hull.survival.dreadnought")].BoxSize != Vector3.zero, "base requires a box collider");
            return result;
        }

        private static Vector3 Vector(float[] data) => new(data[0], data[1], data[2]);

        internal static void Require(string catalog, string id, string field, bool condition, string reason)
        {
            if (!condition)
                throw Error(catalog, id, field, reason);
        }

        internal static T EnumValue<T>(string catalog, string id, string field, string value) where T : struct, Enum
        {
            Require(catalog, id, field, Enum.TryParse<T>(value, out var parsed) && parsed.ToString() == value,
                $"unknown {typeof(T).Name} '{value}'");
            return parsed;
        }

        private static void ValidateResearch(CatalogDocument document, Func<string, bool> resourceExists)
        {
            var data = document.Read<ResearchData>();
            var resources = new HashSet<DefinitionId>();
            foreach (var entry in data.resources)
            {
                var id = Id(ResearchCatalog, entry.id, "id", entry.id);
                Require(ResearchCatalog, entry.id, "id", resources.Add(id), "duplicate resource ID");
                Require(ResearchCatalog, entry.id, "path", !string.IsNullOrWhiteSpace(entry.path) &&
                    resourceExists(entry.path), $"missing required resource '{entry.path}'");
            }

            var graph = new Dictionary<DefinitionId, ResearchEntry>();
            foreach (var entry in data.research)
            {
                var id = Id(ResearchCatalog, entry.id, "id", entry.id);
                Require(ResearchCatalog, entry.id, "id", graph.TryAdd(id, entry), "duplicate research ID");
                foreach (string reference in entry.resourceIds)
                    Require(ResearchCatalog, entry.id, "resourceIds", resources.Contains(
                        Id(ResearchCatalog, entry.id, "resourceIds", reference)), $"unknown resource '{reference}'");
            }

            var completed = new HashSet<DefinitionId>();
            var pending = new HashSet<DefinitionId>();
            foreach (var key in graph.Keys)
            {
                if (completed.Contains(key))
                    continue;
                var stack = new Stack<(DefinitionId Id, int Index)>();
                stack.Push((key, 0));
                pending.Add(key);
                while (stack.Count > 0)
                {
                    var (node, index) = stack.Pop();
                    var entry = graph[node];
                    if (index == entry.prerequisites.Length)
                    {
                        completed.Add(node);
                        pending.Remove(node);
                        continue;
                    }
                    var reference = Id(ResearchCatalog, entry.id, "prerequisites", entry.prerequisites[index]);
                    Require(ResearchCatalog, entry.id, "prerequisites", graph.ContainsKey(reference),
                        $"unknown research '{reference}'");
                    Require(ResearchCatalog, entry.id, "prerequisites", !pending.Contains(reference),
                        $"cyclic dependency on '{reference}'");
                    stack.Push((node, index + 1));
                    if (!completed.Contains(reference))
                    {
                        pending.Add(reference);
                        stack.Push((reference, 0));
                    }
                }
            }
        }
    }
}
