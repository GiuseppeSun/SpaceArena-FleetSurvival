using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal enum P3PreviewResult { Running, Victory, Defeat, Draw, Stopped }

    internal sealed class P3PreviewShip
    {
        internal readonly P3PreviewTemplate Template;
        internal readonly ShipMotor Motor;
        internal readonly P3Battery Battery;
        internal readonly string Label;
        internal InstanceId Id => Motor.Snapshot.Id;

        internal P3PreviewShip(P3PreviewTemplate template, ShipMotor motor, P3Battery battery)
        {
            Template = template;
            Motor = motor;
            Battery = battery;
            string side = template.Side == ShipSide.Player ? "Союзник" : "Противник";
            Label = $"{side} · {template.Name} #{Id.Value}";
        }
    }

    internal sealed class P3PreviewBattle : IDisposable
    {
        internal readonly CombatRun Combat = new();
        internal readonly P3WeaponRun Weapons;
        internal readonly P3AiDiagnosticRating Rating = new();
        internal readonly P3PilotRun Pilot;
        internal readonly P3FleetGroups Groups;
        internal readonly List<P3PreviewShip> Ships = new();
        internal readonly List<string> Interventions = new();
        internal readonly int[] Initial = new int[2];
        internal readonly int[] Live = new int[2];
        internal readonly int[] Reinforcements = new int[2];
        internal readonly int[,] Losses = new int[2, 7];
        internal readonly int[] DiagnosticLosses = new int[2];
        internal readonly Dictionary<string, int>[] GroupLosses = { new(), new() };
        internal readonly double[] ShieldLost = new double[2], HullLost = new double[2];
        internal readonly double[] ShieldDealt = new double[2], HullDealt = new double[2];
        internal readonly int[] Volleys = new int[2], Hits = new int[2], Retreats = new int[2];
        internal readonly int Seed;
        internal P3PreviewResult Result { get; private set; }
        internal int EndTick { get; private set; }
        internal long Intercepted { get; private set; }
        internal double Repaired { get; private set; }
        internal P3AiRun Ai => Weapons.Ai;
        private readonly Dictionary<InstanceId, P3PreviewShip> roster = new();
        private readonly Dictionary<int, P3GroupId> roles = new();
        private readonly Collider[] spawnOverlap = new Collider[1];
        private readonly HashSet<P3PreviewTemplate> templates;
        private InstanceId lostSelection;
        private bool disposed;

        private P3PreviewBattle(P3PreviewDraft draft)
        {
            Seed = draft.Seed;
            templates = new HashSet<P3PreviewTemplate>(draft.Templates);
            Weapons = new P3WeaponRun(Combat, seed: (ulong)Seed);
            Weapons.EnableAi(Rating);
            var maneuvers = Weapons.EnableManeuvers(Seed);
            Groups = Ai.EnableFleetGroups();
            Pilot = new P3PilotRun(Combat, Ai, maneuvers);
            Pilot.SetPaused(true);
        }

        internal static bool TryCreate(P3PreviewDraft draft, out P3PreviewBattle battle, out string error)
        {
            battle = null;
            if (!P3PreviewPlacement.TryPlan(draft, (float)ContinuousContact.Arena, out var placements, out error))
                return false;

            var candidate = new P3PreviewBattle(draft);
            try
            {
                foreach (var group in draft.Groups)
                {
                    var id = candidate.Groups.Create(group.Side, group.Name, group.Color);
                    if (!id.IsValid)
                        throw new InvalidOperationException($"Проверьте название и цвет группы {group.Id}.");
                    candidate.roles.Add(group.Id, id);
                }
                foreach (var placement in placements)
                {
                    var template = placement.Template;
                    var ship = candidate.Spawn(template, placement.Pose);
                    var role = template.Group == 0 ? default : candidate.roles[template.Group];
                    if (!candidate.Groups.AcceptReady(ship.Id, template.Side, template.Id, out _, role))
                        throw new InvalidOperationException($"Шаблон {template.Name} несовместим с выбранной группой.");
                    candidate.Initial[Side(template.Side)]++;
                }
                foreach (var group in draft.Groups)
                    candidate.ApplyGroup(group, draft);
                foreach (var ship in candidate.Ships)
                    if (ship.Template.Order.IsSpecified &&
                        !candidate.Ai.IssueOrder(ship.Id, candidate.Resolve(ship.Template.Order), P3OrderMode.Replace))
                        throw new InvalidOperationException($"Неприменим начальный приказ шаблона {ship.Template.Name}.");
                if (!candidate.ApplyFleet(ShipSide.Player, draft.PlayerOrder) || !candidate.ApplyFleet(ShipSide.Enemy, draft.EnemyOrder))
                    throw new InvalidOperationException("Проверьте начальные флотовые приказы.");

                candidate.Combat.Damaged += candidate.RecordDamage;
                candidate.Combat.Destroyed += candidate.RecordLoss;
                candidate.Combat.StepCompleted += candidate.CheckResult;
                candidate.Ai.ResourceChanged += candidate.RecordRetreat;
                candidate.Weapons.Modules.Interception += candidate.RecordInterception;
                candidate.Weapons.Modules.RepairApplied += candidate.RecordRepair;
                candidate.Pilot.Select(candidate.Ships.First(ship => ship.Template.Side == ShipSide.Player).Id);
                battle = candidate;
                return true;
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException)
            {
                error = exception.Message;
                candidate.Dispose();
                return false;
            }
        }

        private bool ApplyFleet(ShipSide side, in P3PreviewOrder order) =>
            !order.IsSpecified || Groups.IssueFleet(side, Resolve(order), P3OrderMode.Replace);

        private void ApplyGroup(P3PreviewGroup group, P3PreviewDraft draft)
        {
            var id = roles[group.Id];
            if (group.Flagship.IsValid)
            {
                var flagship = Ships.FirstOrDefault(ship => ship.Template.Id == group.Flagship);
                if (flagship == null || !Groups.AssignFlagship(id, flagship.Id))
                    throw new InvalidOperationException($"Выберите флагмана из участников группы {group.Name}.");
            }
            foreach (var (template, count) in group.Demand)
                if (!draft.Templates.Any(item => item.Id == template && item.Side == group.Side) ||
                    count > P3PreviewDraft.MaximumFixtureShips || !Groups.SetDesired(id, template, count))
                    throw new InvalidOperationException($"Проверьте потребность группы {group.Name}.");
            if (group.Order.IsSpecified && !Groups.IssueGroup(id, Resolve(group.Order), P3OrderMode.Replace))
                throw new InvalidOperationException($"Неприменим начальный приказ группы {group.Name}.");
        }

        private P3OrderRequest Resolve(in P3PreviewOrder order)
        {
            var template = order.Target;
            var target = template.IsValid ? Ships.FirstOrDefault(ship => ship.Template.Id == template)?.Id ?? default : default;
            return new P3OrderRequest(order.Kind, target, order.Point);
        }

        private P3PreviewShip Spawn(P3PreviewTemplate template, in ShipKinematics pose)
        {
            var motor = template.Hull.Spawn(Combat, pose, template.Side);
            var id = motor.Snapshot.Id;
            var battery = Weapons.Attach(motor, template.Hull.Class, template.Hull.Installations);
            for (int mount = 0; mount < template.Weapons.Length; mount++)
                for (int slot = 0; slot < template.Weapons[mount].Length; slot++)
                    if (template.Weapons[mount][slot] is { } model && !Weapons.Equip(battery.Mounts[mount], slot, model))
                        throw new InvalidOperationException($"Не удалось установить {model.Name} на {template.Name}.");
            if (!Weapons.Equipment.TryApplyDiagnostic(id, template.Equipment, out var issue))
                throw new InvalidOperationException(issue);
            if (!Combat.CompleteP3Spawn(id) || !Ai.Configure(battery, template.Profile))
                throw new InvalidOperationException($"Не удалось подготовить {template.Name}.");
            Rating.Set(id, template.PreliminaryRating);
            var ship = new P3PreviewShip(template, motor, battery);
            Ships.Add(ship);
            roster.Add(id, ship);
            Live[Side(template.Side)]++;
            battery.VolleyFired += RecordVolley;
            return ship;
        }

        internal bool TryReinforce(P3PreviewTemplate template, out P3PreviewShip ship, out P3GroupId group, out string error)
        {
            ship = null;
            group = default;
            error = "Нет свободной позиции для готового корабля.";
            if (Result != P3PreviewResult.Running || !templates.Contains(template) || Live.Sum() >= P3PreviewDraft.MaximumFixtureShips)
            {
                error = "Поступление доступно во время боя при свободном месте в испытательном составе.";
                return false;
            }
            var side = template.Side;
            float sign = side == ShipSide.Player ? -1 : 1;
            var orientation = Quaternion.Euler(0, side == ShipSide.Player ? 0 : 180, 0);
            float radius = template.Hull.Flight.Size.magnitude * 0.5f;
            float back = Mathf.Max(3500, Ships.Where(item => item.Template.Side == side &&
                item.Motor.Snapshot.Resources.LifeStatus == ShipLifeStatus.Alive).Select(item =>
                sign * item.Motor.Snapshot.Kinematics.Position.z + item.Template.Hull.Flight.Size.magnitude * 0.5f)
                .DefaultIfEmpty(3500).Max());
            float arena = (float)Weapons.Flights.ArenaRadius;
            for (int lane = 0; lane < 31; lane++)
            {
                float x = lane == 0 ? 0 : ((lane & 1) == 1 ? -1 : 1) * ((lane + 1) / 2) * (radius * 2 + P3FleetGroups.HullGap);
                var position = new Vector3(x, 0, sign * Mathf.Min(arena * 0.79f, back + radius + P3FleetGroups.HullGap));
                if (position.magnitude + radius >= arena ||
                    !Combat.Movement.IsSpawnFree(position, orientation, template.Hull.Configuration.Hull.Motion, spawnOverlap))
                    continue;
                ship = Spawn(template, new ShipKinematics(position, orientation, Vector3.zero, Vector3.zero));
                if (!Groups.AcceptReady(ship.Id, side, template.Id, out group))
                    throw new InvalidOperationException("Не удалось передать созданное пополнение в C4.");
                Reinforcements[Side(side)]++;
                RecordIntervention($"Поступление {template.Name}, #{ship.Id.Value}, группа #{group.Value}");
                error = null;
                return true;
            }
            return false;
        }

        internal void RecordIntervention(string description) => Interventions.Add($"Тик {Combat.Movement.StepNumber} · {description}");

        private void RecordVolley(P3Volley volley)
        {
            if (roster.TryGetValue(volley.Source, out var ship))
                Volleys[Side(ship.Template.Side)]++;
        }

        private void RecordDamage(CombatDamage damage)
        {
            int side = Side(damage.After.Side);
            if (damage.Destroyed)
            {
                if (Pilot.SelectedCarrier == damage.After.Id)
                    lostSelection = damage.After.Id;
                var group = Groups.Capture(Groups.GroupOf(damage.After.Id));
                if (group != null)
                {
                    string key = $"#{group.Id.Value} {group.Name}";
                    GroupLosses[side][key] = GroupLosses[side].GetValueOrDefault(key) + 1;
                }
                if (damage.Cause == DamageCause.Diagnostic)
                    DiagnosticLosses[side]++;
            }
            if (damage.Cause == DamageCause.Diagnostic)
                return;
            if (damage.Cause != DamageCause.Ram)
                Hits[side]++;
            ShieldLost[side] += damage.ShieldLost;
            HullLost[side] += damage.HullLost;
            if (damage.Source is { } source && roster.TryGetValue(source, out var attacker) && attacker.Template.Side != damage.After.Side)
            {
                int attackingSide = Side(attacker.Template.Side);
                ShieldDealt[attackingSide] += damage.ShieldLost;
                HullDealt[attackingSide] += damage.HullLost;
            }
        }

        private void RecordLoss(CombatDamage loss)
        {
            var ship = roster[loss.After.Id];
            int side = Side(ship.Template.Side);
            Live[side]--;
            Losses[side, (int)ship.Template.Hull.Class]++;
        }

        private void RecordRetreat(P3AiResourceEvent change)
        {
            if (change.Current == P3AiMode.Retreat && roster.TryGetValue(change.Carrier, out var ship))
                Retreats[Side(ship.Template.Side)]++;
        }

        private void RecordInterception(P3PointDefenseEvent action)
        {
            if (action.Destroyed) Intercepted++;
        }

        private void RecordRepair(P3RepairEvent action) => Repaired += action.Actual;

        private void CheckResult()
        {
            if (Live[0] == 0 || Live[1] == 0)
                Finish(Live[0] == 0 && Live[1] == 0 ? P3PreviewResult.Draw :
                    Live[0] == 0 ? P3PreviewResult.Defeat : P3PreviewResult.Victory);
            if (lostSelection.IsValid && !Pilot.SelectedCarrier.IsValid)
            {
                // Damage and C5 camera transitions have settled for every loss in this tick.
                var next = Result == P3PreviewResult.Running ? NextCarrier(lostSelection, alliesOnly: true) : default;
                if (next.IsValid)
                    Pilot.Select(next);
            }
            lostSelection = default;
        }

        internal InstanceId NextCarrier(InstanceId after, bool alliesOnly = false)
        {
            InstanceId first = default;
            InstanceId next = default;
            foreach (var entry in Ships)
            {
                var ship = entry.Motor.Snapshot;
                if (ship.Resources.LifeStatus != ShipLifeStatus.Alive || (alliesOnly && ship.Side != ShipSide.Player))
                    continue;
                if (!first.IsValid || ship.Id.Value < first.Value)
                    first = ship.Id;
                if (ship.Id.Value > after.Value && (!next.IsValid || ship.Id.Value < next.Value))
                    next = ship.Id;
            }
            return next.IsValid ? next : first;
        }

        internal string CarrierName(InstanceId id)
        {
            if (!roster.TryGetValue(id, out var entry) ||
                entry.Motor.Snapshot.Resources.LifeStatus != ShipLifeStatus.Alive)
                return "Нет цели";
            return entry.Label;
        }

        internal void Stop() => Finish(P3PreviewResult.Stopped);

        private void Finish(P3PreviewResult result)
        {
            if (Result != P3PreviewResult.Running)
                return;
            Result = result;
            EndTick = Combat.Movement.StepNumber;
            Pilot.SetPaused(true);
        }

        internal static int Side(ShipSide side) => side == ShipSide.Player ? 0 : 1;

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            Combat.Damaged -= RecordDamage;
            Combat.Destroyed -= RecordLoss;
            Combat.StepCompleted -= CheckResult;
            Ai.ResourceChanged -= RecordRetreat;
            Weapons.Modules.Interception -= RecordInterception;
            Weapons.Modules.RepairApplied -= RecordRepair;
            foreach (var ship in Ships)
                ship.Battery.VolleyFired -= RecordVolley;
            Pilot.Dispose();
            Weapons.Dispose();
            Combat.Dispose();
        }
    }
}
