using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal readonly struct P3PreviewOrder
    {
        internal readonly P3OrderKind Kind;
        internal readonly DefinitionId Target;
        internal readonly Vector3 Point;
        internal readonly bool IsSpecified;

        internal P3PreviewOrder(P3OrderKind kind, DefinitionId target = default, Vector3 point = default)
        {
            Kind = kind;
            Target = target;
            Point = point;
            IsSpecified = true;
        }
    }

    internal sealed class P3PreviewTemplate
    {
        internal readonly DefinitionId Id;
        internal readonly ShipSide Side;
        internal readonly FleetHull Hull;
        internal readonly P3WeaponModel[][] Weapons;
        internal readonly List<P3EquipmentPlacement> Equipment = new();
        internal P3AiProfile Profile;
        internal P3PreviewOrder Order;
        internal int Group, Count;
        internal string Name;
        internal double PreliminaryRating => Hull.Class switch
        {
            FleetHullClass.F => 400, FleetHullClass.D => 700, FleetHullClass.C => 1000, FleetHullClass.U => 1400,
            FleetHullClass.O => 2100, FleetHullClass.E => 3200, FleetHullClass.A => 4600, _ => 400
        };

        internal P3PreviewTemplate(DefinitionId id, ShipSide side, FleetHull hull, int count)
        {
            Id = id;
            Side = side;
            Hull = hull;
            Name = hull.Configuration.Hull.DisplayName;
            Count = count;
            var stock = SurvivalCatalog.Stock;
            Profile = stock.AiProfiles.DefaultFor(hull.Class);
            Weapons = hull.Installations.Select(mount => Enumerable.Repeat(
                stock.DiagnosticWeapons.Models[(int)mount.Calibre], mount.Barrels).ToArray()).ToArray();
        }

        internal void CopyKit(P3PreviewTemplate source)
        {
            Name = source.Name + " — вариант";
            Profile = source.Profile;
            Group = source.Group;
            Order = source.Order;
            Equipment.AddRange(source.Equipment);
            for (int i = 0; i < Weapons.Length; i++)
                Array.Copy(source.Weapons[i], Weapons[i], Weapons[i].Length);
        }

        internal bool CanEquip(int installation, int slot, P3WeaponModel model)
        {
            if ((uint)installation >= (uint)Weapons.Length || (uint)slot >= (uint)Weapons[installation].Length)
                return false;
            if (model == null)
                return true;
            return P3WeaponModel.Fits(model.Calibre, Hull.Installations[installation].Calibre) &&
                !Weapons[installation].Where((_, index) => index != slot).Any(other => other != null && other.Id != model.Id);
        }

        internal bool TryGrid(IReadOnlyList<P3EquipmentPlacement> draft, out P3EquipmentGrid grid, out string error)
        {
            var instances = draft.Select((item, index) => new P3EquipmentPlacement(new InstanceId(index + 1),
                item.Model, item.Anchor, item.Rotation)).ToArray();
            return P3EquipmentGrid.TryBuild(Hull.Grid, (P3ModuleCarrier)Hull.Class, instances, out grid, out error);
        }

        internal bool TryStats(out ShipStats stats, out P3EquipmentGrid grid, out string error)
        {
            stats = default;
            if (!TryGrid(Equipment, out grid, out error))
                return false;
            try
            {
                stats = P3EquipmentStats.Ship(ShipStats.Calculate(Hull.Configuration), grid.Permanent);
                for (int mount = 0; mount < Weapons.Length; mount++)
                    for (int slot = 0; slot < Weapons[mount].Length; slot++)
                        if (Weapons[mount][slot] is { } model)
                        {
                            if (!CanEquip(mount, slot, model))
                            {
                                error = $"Несовместимое вооружение в установке {Hull.Installations[mount].Id}.";
                                return false;
                            }
                            P3EquipmentStats.Weapon(model, Hull.Installations[mount].Kind, model.BaseStats, grid.Permanent);
                        }
                return true;
            }
            catch (Exception exception) when (exception is ArithmeticException or ArgumentException)
            {
                error = exception.Message;
                return false;
            }
        }
    }

    internal sealed class P3PreviewGroup
    {
        internal readonly int Id;
        internal readonly ShipSide Side;
        internal readonly Dictionary<DefinitionId, int> Demand = new();
        internal string Name;
        internal Color Color;
        internal DefinitionId Flagship;
        internal P3PreviewOrder Order;

        internal P3PreviewGroup(int id, ShipSide side, string name, Color color)
        {
            Id = id;
            Side = side;
            Name = name;
            Color = color;
        }
    }

    internal sealed class P3PreviewDraft
    {
        internal const int MaximumFixtureShips = 200;
        internal readonly List<P3PreviewTemplate> Templates = new();
        internal readonly List<P3PreviewGroup> Groups = new();
        internal int Seed = 41;
        internal float Separation = 2600, PlayerYaw, EnemyYaw = 180, SpeedFraction;
        internal P3PreviewOrder PlayerOrder, EnemyOrder;
        private int nextTemplate, nextGroup;

        internal static readonly string[] ScenarioNames =
            { "Истребительный бой", "Смешанный бой", "Крупные корабли", "Флот поддержки", "Свободное сражение", "Нагрузочный бой" };

        internal P3PreviewTemplate Add(ShipSide side, FleetHullClass hull, int count = 1)
        {
            var item = new P3PreviewTemplate(new DefinitionId($"preview.template.{++nextTemplate}"), side,
                SurvivalCatalog.Stock.FleetHulls.Ships[(int)hull], count);
            Templates.Add(item);
            return item;
        }

        internal P3PreviewGroup AddGroup(ShipSide side, string name, Color color)
        {
            var item = new P3PreviewGroup(++nextGroup, side, name, color);
            Groups.Add(item);
            return item;
        }

        internal void Remove(P3PreviewTemplate template)
        {
            Templates.Remove(template);
            foreach (var group in Groups)
            {
                group.Demand.Remove(template.Id);
                if (group.Flagship == template.Id)
                    group.Flagship = default;
            }
        }

        internal static P3PreviewDraft Scenario(int index, int loadCount = 100)
        {
            var draft = new P3PreviewDraft();
            switch (index)
            {
                case 0:
                    draft.Add(ShipSide.Player, FleetHullClass.F, 4);
                    draft.Add(ShipSide.Player, FleetHullClass.D, 2);
                    draft.Add(ShipSide.Enemy, FleetHullClass.F, 4);
                    draft.Add(ShipSide.Enemy, FleetHullClass.D, 2);
                    break;
                case 2:
                    foreach (var side in new[] { ShipSide.Player, ShipSide.Enemy })
                        for (int hull = 3; hull < 7; hull++)
                            draft.Add(side, (FleetHullClass)hull);
                    draft.Separation = 3300;
                    break;
                case 3:
                    draft.Add(ShipSide.Player, FleetHullClass.F, 3);
                    Install(draft.Add(ShipSide.Player, FleetHullClass.D, 2), "module.b7.test.pd.1x1");
                    Install(draft.Add(ShipSide.Player, FleetHullClass.U, 2), "module.b7.test.repair");
                    Arm(draft.Add(ShipSide.Enemy, FleetHullClass.C, 3), "weapon.b6.test.missile");
                    Arm(draft.Add(ShipSide.Enemy, FleetHullClass.O, 2), "weapon.b6.test.torpedo");
                    draft.SetScenarioGroups();
                    break;
                case 4:
                    draft.Add(ShipSide.Player, FleetHullClass.F);
                    draft.Add(ShipSide.Enemy, FleetHullClass.F);
                    break;
                case 5:
                    foreach (var side in new[] { ShipSide.Player, ShipSide.Enemy })
                    {
                        int count = side == ShipSide.Player ? (loadCount + 1) / 2 : loadCount / 2;
                        if (count < 4)
                            draft.Add(side, FleetHullClass.F, count);
                        else
                        {
                            draft.Add(side, FleetHullClass.F, count - 2 * (count / 4));
                            Arm(draft.Add(side, FleetHullClass.D, count / 4), "weapon.b6.test.missile");
                            Arm(draft.Add(side, FleetHullClass.U, count / 4), "weapon.b8.test.beam.pulse");
                        }
                    }
                    draft.SetScenarioGroups();
                    break;
                default:
                    Arm(draft.Add(ShipSide.Player, FleetHullClass.F, 2), "weapon.b8.test.energy");
                    Arm(draft.Add(ShipSide.Player, FleetHullClass.D, 2), "weapon.b6.test.missile");
                    Arm(Install(draft.Add(ShipSide.Player, FleetHullClass.C), "module.b7.test.pd.1x1"), "weapon.b8.test.beam.continuous");
                    Arm(Install(draft.Add(ShipSide.Player, FleetHullClass.U), "module.b7.test.repair"), "weapon.b8.test.beam.pulse");
                    draft.Add(ShipSide.Enemy, FleetHullClass.F, 2);
                    Arm(draft.Add(ShipSide.Enemy, FleetHullClass.O), "weapon.b6.test.torpedo");
                    Arm(draft.Add(ShipSide.Enemy, FleetHullClass.E), "weapon.b8.test.sequential");
                    draft.Add(ShipSide.Enemy, FleetHullClass.A);
                    draft.SetScenarioGroups();
                    break;
            }
            return draft;
        }

        private void SetScenarioGroups()
        {
            foreach (var side in new[] { ShipSide.Player, ShipSide.Enemy })
            {
                var roster = Templates.Where(item => item.Side == side).ToArray();
                for (int i = 0; i < roster.Length; i += 2)
                {
                    var group = AddGroup(side, $"{(side == ShipSide.Player ? "Звено" : "Эскадра")} {i / 2 + 1}",
                        side == ShipSide.Player ? new Color32(101, 220, 201, 255) : new Color32(243, 145, 105, 255));
                    group.Flagship = roster[i].Id;
                    foreach (var template in roster.Skip(i).Take(2))
                    {
                        template.Group = group.Id;
                        group.Demand[template.Id] = template.Count;
                    }
                }
            }
        }

        private static P3PreviewTemplate Install(P3PreviewTemplate item, string id)
        {
            var model = SurvivalCatalog.Stock.EquipmentModules.Find(new DefinitionId(id));
            item.Equipment.Add(new P3EquipmentPlacement(default, model, Vector2Int.zero, 0));
            return item;
        }

        private static void Arm(P3PreviewTemplate item, string id)
        {
            var model = SurvivalCatalog.Stock.P3Weapons.Models.Single(weapon => weapon.Id.Value == id);
            for (int mount = 0; mount < item.Weapons.Length; mount++)
                if (P3WeaponModel.Fits(model.Calibre, item.Hull.Installations[mount].Calibre))
                {
                    Array.Fill(item.Weapons[mount], model);
                    return;
                }
        }
    }

    internal readonly struct P3PreviewSpawn
    {
        internal readonly P3PreviewTemplate Template;
        internal readonly ShipKinematics Pose;
        internal P3PreviewSpawn(P3PreviewTemplate template, in ShipKinematics pose)
        {
            Template = template;
            Pose = pose;
        }
    }

    internal static class P3PreviewPlacement
    {
        internal static bool TryPlan(P3PreviewDraft draft, float arena, out List<P3PreviewSpawn> result, out string error)
        {
            result = null;
            error = null;
            if (!float.IsFinite(draft.Separation) || draft.Separation < 0 || !float.IsFinite(draft.PlayerYaw) ||
                !float.IsFinite(draft.EnemyYaw) || !float.IsFinite(draft.SpeedFraction) || draft.SpeedFraction is < 0 or > 1 || draft.Seed < 0)
            {
                error = "Проверьте дистанцию, ориентации, долю скорости и seed.";
                return false;
            }
            if (draft.Templates.Any(item => item.Count is < 1 or > P3PreviewDraft.MaximumFixtureShips) ||
                draft.Templates.Sum(item => (long)item.Count) > P3PreviewDraft.MaximumFixtureShips ||
                !draft.Templates.Any(item => item.Side == ShipSide.Player) || !draft.Templates.Any(item => item.Side == ShipSide.Enemy))
            {
                error = $"Требуется по одному кораблю каждой стороны и до {P3PreviewDraft.MaximumFixtureShips} в испытании.";
                return false;
            }

            var stats = new Dictionary<DefinitionId, ShipStats>();
            foreach (var template in draft.Templates)
            {
                if (string.IsNullOrWhiteSpace(template.Name) || template.Profile == null || !template.Profile.Allows(template.Hull.Class))
                {
                    error = $"Проверьте название и профиль шаблона {template.Id}.";
                    return false;
                }
                if (!template.TryStats(out var effective, out _, out error))
                {
                    error = $"{template.Name} — {error}";
                    return false;
                }
                stats.Add(template.Id, effective);
            }
            var placements = new List<P3PreviewSpawn>();
            var random = new System.Random(draft.Seed);
            const float gap = P3FleetGroups.HullGap;
            foreach (var side in new[] { ShipSide.Player, ShipSide.Enemy })
            {
                float sign = side == ShipSide.Player ? -1 : 1;
                var rotation = Quaternion.Euler(0, side == ShipSide.Player ? draft.PlayerYaw : draft.EnemyYaw, 0);
                var roster = draft.Templates.Where(item => item.Side == side).OrderBy(item => item.Group)
                    .SelectMany(item => Enumerable.Repeat(item, item.Count)).ToArray();
                var row = new List<(P3PreviewTemplate Template, Vector3 Half, float X, float Z)>();
                float width = 0, depth = 0, edge = draft.Separation * 0.5f + gap * 0.5f;
                foreach (var template in roster)
                {
                    var half = template.Hull.Flight.Size * 0.5f;
                    var right = rotation * Vector3.right;
                    var forward = rotation * Vector3.forward;
                    float x = Mathf.Abs(right.x) * half.x + Mathf.Abs(forward.x) * half.z;
                    float z = Mathf.Abs(right.z) * half.x + Mathf.Abs(forward.z) * half.z;
                    if (row.Count > 0 && width + x * 2 > arena * 0.76f && !FlushRow())
                    {
                        error = "Шеренга не помещается внутри арены. Уменьшите состав или дистанцию.";
                        return false;
                    }
                    row.Add((template, half, x, z));
                    width += x * 2 + gap;
                    depth = Mathf.Max(depth, z * 2);
                }
                if (!FlushRow())
                {
                    error = "Флот не помещается внутри арены. Уменьшите состав или дистанцию.";
                    return false;
                }

                bool FlushRow()
                {
                    float cursor = -(width - gap) * 0.5f;
                    foreach (var entry in row)
                    {
                        var position = new Vector3(cursor + entry.X + random.Next(-18, 19), 0, sign * (edge + entry.Z));
                        if (position.magnitude + entry.Half.magnitude >= arena)
                            return false;
                        var velocity = rotation * Vector3.forward * (stats[entry.Template.Id].Motion.Flight.ForwardSpeed * draft.SpeedFraction);
                        placements.Add(new P3PreviewSpawn(entry.Template, new ShipKinematics(position, rotation, velocity, Vector3.zero)));
                        cursor += entry.X * 2 + gap;
                    }
                    edge += depth + gap;
                    row.Clear();
                    width = depth = 0;
                    return true;
                }
            }
            result = placements;
            return true;
        }
    }
}
