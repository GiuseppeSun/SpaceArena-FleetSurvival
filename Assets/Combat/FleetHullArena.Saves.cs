using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        [Serializable]
        private sealed class BattleSave
        {
            public int Version, Step, FlightTick;
            public long LastId, Spread, LastOrder, Selected;
            public bool Overview, HasHud;
            public P3CameraMode CameraMode;
            public float Setpoint;
            public int Tempo;
            public Vector3 CameraPosition;
            public Quaternion CameraRotation;
            public float CameraSize;
            public SavedShip[] Ships;
            public P3Station.Save Station;
            public P3FleetGroups.Layout Formation;
            public Ledger Stats;
            public ProjectileRun.SavedFlight[] Flights;
        }

        [Serializable]
        private sealed class SavedShip
        {
            public long Id, AppliedRevision;
            public int Hull, ManifestId;
            public ShipSide Side;
            public Vector3 Position, Velocity, AngularVelocity;
            public Quaternion Rotation;
            public bool HasMotion;
            public CombatRun.ResourceState Resources;
            public P3Mount.SavedMount[] Mounts;
            public SavedModule[] Modules;
            public string AppliedFits;
            public P3AiRun.SavedAi Ai;
            public P3ManeuverRun.SavedMotion Motion;
        }

        [Serializable]
        private sealed class SavedModule
        {
            public long Id;
            public string Model;
            public Vector2Int Anchor;
            public int Rotation;
            public double Scale;
            public P3FunctionalModules.Timer Timer;
            public int[] Phases;
            public long[] Until;
        }

        private string resumePath, pendingLoad;

        private System.Collections.IEnumerator VerifyLiveBattle()
        {
            yield return null;
            int exit = 1;
            try
            {
                VerifyLiveBattleRoundTrip();
                Debug.Log("F3-PASS");
                exit = 0;
            }
            catch (Exception ex) { Debug.LogError($"F3-FAIL {ex}"); }
            Application.Quit(exit);
        }

        private void VerifyLiveBattleRoundTrip()
        {
            run.Movement.Paused = false;
            for (int wave = 1; waves.Pending == 0 && wave < WaveRules.FinalWave; wave++)
            {
                preview = MakePreview();
                if (!CallPreview()) throw new InvalidOperationException("F3 wave setup failed.");
                run.AdvanceStep();
                if (waves.Pending > 0) break;
                for (int tick = 0; waves.Phase == P3RunPhase.Battle && tick < 100; tick++)
                {
                    foreach (var id in waveShips.Keys) run.QueueP3DiagnosticHit(id, float.MaxValue, float.MaxValue);
                    run.AdvanceStep();
                }
            }
            if (waves.Pending == 0 || waveShips.Count == 0)
                throw new InvalidOperationException("F3 fixture has no pending and active enemies.");

            var player = ships.First(e => e.Motor.Snapshot.Side == ShipSide.Player);
            var shipId = player.Motor.Snapshot.Id;
            var enemyId = waveShips.Keys.First();
            var enemy = ships.Single(e => e.Motor.Snapshot.Id == enemyId);
            var order = new P3OrderRequest(P3OrderKind.MoveTo, point: new Vector3(700, 0, 900));
            if (!weaponRun.Ai.IssueOrder(shipId, order, P3OrderMode.Replace) ||
                !run.TrySetDiagnosticP3Shield(shipId, 0))
                throw new InvalidOperationException("F3 fixture could not issue an order and trigger retreat.");
            var mount = player.Battery.Mounts.First(m => m.EquippedCount > 0);
            var missile = SurvivalCatalog.Stock.GuidedWeapons.Models.First(m => m.Family == P3WeaponFamily.Missile);
            var s = missile.BaseStats;
            var source = player.Motor.Snapshot.Kinematics;
            double3 start = (float3)(source.Position + Vector3.up * 200);
            double3 direction = math.normalize((double3)(float3)enemy.Motor.Snapshot.Kinematics.Position - start);
            var launch = new GuidedLaunch(shipId, ShipSide.Player, ShotOrigin.Automatic, missile.Id, mount.Definition.Id,
                mount.EquippedWeapon.Id, 0, (int)missile.Calibre, enemyId, start, direction,
                (float3)source.LinearVelocity, s.RangeMetres, s.ShieldDamageF, s.HullDamageHP,
                s.Guided.Value, s.ShotCostMJ, s.RoundsPerMinute);
            var ids = new InstanceId[1];
            if (!weaponRun.Flights.TryLaunchGuidedBatch(new[] { launch }, ids, () => true))
                throw new InvalidOperationException("F3 missile launch failed.");
            for (int i = 0; i < 10; i++) run.AdvanceStep();
            var loadout = Enumerable.Range(0, mount.Definition.Barrels).Select(mount.At).ToArray();
            mount.RefitSlots(weaponRun, run.Movement.StepNumber, loadout);
            int step = run.Movement.StepNumber;
            int pending = waves.Pending;
            int active = waves.Active;
            var ship = player.Motor.Snapshot;
            var mountState = mount.Snapshot(shipId, step);
            var ai = weaponRun.Ai.Capture(shipId);
            if (!ai.Retreating || mountState.Phase != P3MountPhase.Cooldown ||
                !weaponRun.Flights.TryGetGuided(ids[0], out var flight))
                throw new InvalidOperationException("F3 fixture lacks retreat, cooldown or active missile.");

            string path = SnapshotPath;
            long lastId = run.Movement.RunIds.LastReserved;
            ulong spread = weaponRun.SpreadState;
            if (!SaveBeforeExit()) throw new InvalidOperationException("F3 exit snapshot was not written.");
            progress = P3Progress.Read(profilePath);
            if (FindResumePath() != path) throw new InvalidOperationException("F3 resume slot was not discovered.");
            LoadLiveBattle(path);

            var restored = ships.Single(e => e.Motor.Snapshot.Id == shipId);
            var after = restored.Motor.Snapshot;
            var afterMount = restored.Battery.Mounts.First(m => m.Definition.Id == mount.Definition.Id).Snapshot(shipId, step);
            var afterAi = weaponRun.Ai.Capture(shipId);
            var orders = weaponRun.Ai.CaptureOrders(shipId);
            if (!run.Movement.Paused || run.Movement.StepNumber != step || run.Movement.RunIds.LastReserved != lastId ||
                weaponRun.SpreadState != spread)
                throw new InvalidOperationException($"F3 clock or ID/RNG differs: {run.Movement.StepNumber}/{step}, " +
                    $"{run.Movement.RunIds.LastReserved}/{lastId}, {weaponRun.SpreadState}/{spread}");
            if (after.Kinematics.Position != ship.Kinematics.Position ||
                after.Kinematics.Orientation != ship.Kinematics.Orientation ||
                after.Kinematics.LinearVelocity != ship.Kinematics.LinearVelocity ||
                after.Kinematics.AngularVelocity != ship.Kinematics.AngularVelocity)
                throw new InvalidOperationException("F3 ship kinematics differ.");
            if (!SameNumber(after.Resources.ExactHull, ship.Resources.ExactHull) ||
                after.Resources.Shield != ship.Resources.Shield ||
                !SameNumber(after.Resources.EnergyJoules, ship.Resources.EnergyJoules))
                throw new InvalidOperationException("F3 ship resources differ.");
            if (waves.Active != active || waves.Pending != pending || !afterAi.Retreating ||
                afterAi.RetreatStarted != ai.RetreatStarted || orders == null ||
                orders.Value.Queue.Count != 1 || orders.Value.Queue[0].Point != order.Point)
                throw new InvalidOperationException("F3 reinforcement or AI state differs.");
            if (afterMount.Phase != P3MountPhase.Cooldown || !SameNumber(afterMount.NextStep, mountState.NextStep))
                throw new InvalidOperationException($"F3 cooldown differs: {afterMount.NextStep:R}/{mountState.NextStep:R}");
            if (!weaponRun.Flights.TryGetGuided(ids[0], out var afterFlight))
                throw new InvalidOperationException("F3 missile missing.");
            if (math.distance(afterFlight.Position, flight.Position) > 1e-9 ||
                math.distance(afterFlight.Velocity, flight.Velocity) > 1e-9 ||
                afterFlight.Target != flight.Target || !SameNumber(afterFlight.Lifetime, flight.Lifetime) ||
                afterFlight.HP != flight.HP)
                throw new InvalidOperationException($"F3 missile differs: pos {afterFlight.Position}/{flight.Position}, " +
                    $"vel {afterFlight.Velocity}/{flight.Velocity}, TTL {afterFlight.Lifetime:R}/{flight.Lifetime:R}, " +
                    $"target {afterFlight.Target.Value}/{flight.Target.Value}, HP {afterFlight.HP:R}/{flight.HP:R}");
            run.AdvanceFrame(.1);
            if (run.Movement.StepNumber != step) throw new InvalidOperationException("F3 load advanced while paused.");
            run.Movement.Paused = false;
            run.AdvanceStep();
            if (!weaponRun.Flights.TryGetGuided(ids[0], out var continued) || continued.Lifetime >= afterFlight.Lifetime)
                throw new InvalidOperationException("F3 missile did not continue after resume.");
            Debug.Log($"F3 tick={step} restored={ships.Count} pending={pending} retreat={afterAi.Retreating} " +
                $"cooldownUntil={afterMount.NextStep} missile={ids[0].Value} target={afterFlight.Target.Value}");
        }

        private static bool SameNumber(double actual, double expected) =>
            Math.Abs(actual - expected) <= 1e-13 * Math.Max(1, Math.Abs(expected));

        private static bool KeepFlight(ProjectileRun.SavedFlight flight)
        {
            if (flight.Guided) return true;
            foreach (var model in SurvivalCatalog.Stock.P3Weapons.Models)
                if (model.Id.Value == flight.Model) return model.SaveWhenActive;
            return true; // Legacy and diagnostic launches.
        }

        private string CaptureLiveBattle()
        {
            var active = ships.Where(s => s.Motor.Snapshot.Resources.LifeStatus == ShipLifeStatus.Alive);
            return JsonUtility.ToJson(new BattleSave
            {
                Version = 1, Step = run.Movement.StepNumber, LastId = run.Movement.RunIds.LastReserved,
                FlightTick = weaponRun.Flights.Tick, Spread = unchecked((long)weaponRun.SpreadState),
                LastOrder = weaponRun.Ai.OrderIdHighWaterMark, Overview = overview,
                HasHud = options != null, CameraMode = pilot?.Mode ?? default,
                Setpoint = pilot?.Setpoint ?? 0, Tempo = tempo.Index,
                Selected = selected < ships.Count ? ships[selected].Motor.Snapshot.Id.Value : 0,
                CameraPosition = view.transform.position, CameraRotation = view.transform.rotation,
                CameraSize = view.orthographicSize,
                Flights = weaponRun.Flights.CaptureActive().Where(KeepFlight).ToArray(),
                Stats = CaptureLedger(),
                Formation = weaponRun.Ai.FleetGroups?.SaveLayout(),
                Station = station.Capture(),
                Ships = active.Select(CaptureShip).ToArray()
            });
        }

        private SavedShip CaptureShip(Entry entry)
        {
            var ship = entry.Motor.Snapshot;
            var pose = ship.Kinematics;
            var motion = weaponRun.Maneuvers.CaptureForSave(ship.Id);
            var equipment = weaponRun.Equipment.Read(ship.Id);
            return new SavedShip
            {
                AppliedRevision = outfitting.RevisionOf(ship.Id.Value), Id = ship.Id.Value, Hull = (int)entry.Hull.Class, Side = ship.Side,
                ManifestId = waveShips.TryGetValue(ship.Id, out var enemy) ? enemy.Id : 0,
                Position = pose.Position, Rotation = pose.Orientation, Velocity = pose.LinearVelocity,
                AngularVelocity = pose.AngularVelocity, Resources = run.CaptureResources(ship.Id),
                Mounts = entry.Battery.Mounts.Select(mount => mount.CaptureForSave()).ToArray(),
                Modules = equipment.Grid.Placements.Select(p => new SavedModule
                {
                    Timer = weaponRun.Modules.SaveTimer(p.Id),
                    Phases = p.Model.Conditions.Select(c => (int)equipment.Conditions[(p.Id,c.Id)].Phase).ToArray(),
                    Until = p.Model.Conditions.Select(c => equipment.Conditions[(p.Id,c.Id)].Until).ToArray(),
                    Id = p.Id.Value, Model = p.Model.Id.Value, Scale = p.Model.Scale, Anchor = p.Anchor, Rotation = p.Rotation
                }).ToArray(),
                AppliedFits = Convert.ToBase64String(P3SaveFile.Encode(outfitting.CaptureInstalledFits(ship.Id.Value))),
                Ai = weaponRun.Ai.CaptureForSave(ship.Id), HasMotion = motion != null, Motion = motion
            };
        }

        private string FindResumePath()
        {
            string directory = Path.GetDirectoryName(profilePath);
            if (!Directory.Exists(directory)) return null;
            string prefix = Path.GetFileName(profilePath) + ".";
            foreach (var file in new DirectoryInfo(directory).EnumerateFiles(prefix + "*.run*")
                .OrderByDescending(f => f.LastWriteTimeUtc))
            {
                string[] segments = file.Name.Substring(prefix.Length).Split('.');
                if (segments.Length < 2 || segments[1] != "run" ||
                    segments.Length > 3 || segments.Length == 3 && segments[2] is not ("bak" or "commit") ||
                    !Guid.TryParseExact(segments[0], "N", out _) || progress.Closed(segments[0])) continue;
                return Path.Combine(directory, prefix + segments[0] + ".run");
            }
            return null;
        }

        private void LoadRequestedBattle()
        {
            string path = pendingLoad;
            pendingLoad = null;
            try
            {
                LoadLiveBattle(path);
                workshopMessage = T("ui62");
            }
            catch (Exception ex) when (SaveFailure(ex) || ex is ArgumentException or FormatException or InvalidOperationException)
            {
                workshopMessage = T("ui63", ex.Message);
            }
        }

        private void LoadLiveBattle(string path)
        {
            if (progress.Active) throw new InvalidOperationException(T("ui64"));
            bool publishing = false;
            P3WaveRun.Loaded loaded = null;
            try
            {
                loaded = P3WaveRun.ReadRun(path, progress, WaveRules.Version);
                StageBattle(path, loaded, ref publishing);
            }
            catch (Exception ex) when (!publishing && (ex is SerializationException or FormatException or ArgumentException)
                && File.Exists(path + ".bak"))
            {
                var backup = P3WaveRun.ReadRun(path + ".bak", progress, WaveRules.Version);
                // Compare any future write with the exact head that failed scene validation.
                // A concurrent replacement must still trip the normal revision check.
                if (loaded != null && loaded.Id == backup?.Id && loaded.Seed == backup.Seed &&
                    loaded.Difficulty == backup.Difficulty) backup.Run.RecoverRevision(loaded.Run);
                StageBattle(path, backup, ref publishing);
                Debug.LogWarning("Восстановлен резервный снимок боя");
            }
        }

        private void StageBattle(string path, P3WaveRun.Loaded loaded, ref bool publishing)
        {
            if (string.IsNullOrEmpty(loaded?.LiveBattle))
                throw new SerializationException(T("ui65"));
            if (loaded.Seed != WaveSeed ||
                !string.Equals(Path.GetFullPath(path), profilePath + "." + loaded.Id + ".run", StringComparison.OrdinalIgnoreCase))
                throw new SerializationException(T("ui66"));
            var saved = JsonUtility.FromJson<BattleSave>(loaded.LiveBattle);
            // JsonUtility creates a zero-valued nested object even if the old
            // document never contained this field. Do not forgive an explicit bad ID.
            if (saved != null && loaded.LiveBattle.IndexOf("\"Station\"",StringComparison.Ordinal)<0)
                saved.Station = null;
            if (saved != null && saved.Version > 1)
                throw new NotSupportedException("Более новая версия боя");
            if (saved == null || saved.Version != 1 || saved.Ships == null || saved.Flights == null ||
                saved.FlightTick < 0 || saved.FlightTick > saved.Step || !float.IsFinite(saved.CameraSize) ||
                saved.CameraSize <= 0)
                throw new SerializationException(T("ui67"));
            if (saved.Stats?.Rows != null && (saved.Stats.History == null || saved.Stats.Projectiles == null ||
                saved.Stats.Owners == null || saved.Stats.Projectiles.Count != saved.Stats.Owners.Count ||
                saved.Stats.Owners.Any(i => (uint)i >= saved.Stats.Rows.Count) ||
                saved.Stats.Rows.Any(row => row == null) || saved.Stats.History.Any(row => row == null)))
                throw new SerializationException(T("ui67"));
            new ShipKinematics(saved.CameraPosition, saved.CameraRotation, Vector3.zero, Vector3.zero)
                .RequireValid("camera");

            var stagedRun = new CombatRun();
            P3WeaponRun stagedWeapons = null;
            var stagedShips = new List<Entry>();
            var manifest = new Dictionary<InstanceId, P3WaveEntry>();
            var designs = new Dictionary<string, RatingInput>();
            int previousMeshCount = meshes.Count;
            P3Outfitting stagedYard;
            P3Station stagedStation;
            try
            {
                stagedRun.Movement.RestoreClock(saved.Step, saved.LastId);
                stagedWeapons = new P3WeaponRun(stagedRun, seed: diagnosticSeed);
                stagedWeapons.RestoreSpread(unchecked((ulong)saved.Spread));
                stagedWeapons.EnableAi(stagedWeapons.Ratings);
                stagedWeapons.EnableManeuvers(loaded.Seed);
                stagedWeapons.Ai.RestoreOrderSequence(saved.LastOrder);
                stagedYard = new P3Outfitting(stagedRun, stagedWeapons, default, loaded.Yard);
                if (loaded.Run.Plan != null)
                    foreach (var design in loaded.Run.Plan.Entries.Select(e => e.Design))
                        designs[design.Key] = EnemyInput(SurvivalCatalog.Stock.FleetHulls.Ships[design.Hull],
                            design.Boss, loaded.Difficulty);

                var ids = new HashSet<long>();
                var manifestIds = new HashSet<int>();
                var hulls = SurvivalCatalog.Stock.FleetHulls.Ships;
                int players = 0;
                foreach (var row in saved.Ships)
                {
                    if (row == null || row.Id <= 0 || row.Id > saved.LastId || !ids.Add(row.Id) ||
                        (uint)row.Hull >= hulls.Count || row.Side is not (ShipSide.Player or ShipSide.Enemy))
                        throw new SerializationException(T("ui68"));
                    var hull = hulls[row.Hull];
                    var id = new InstanceId(row.Id);
                    var pose = new ShipKinematics(row.Position, row.Rotation, row.Velocity, row.AngularVelocity);
                    ShipStats? stats = null;
                    if (row.Side == ShipSide.Enemy)
                    {
                        if (!manifestIds.Add(row.ManifestId) || !loaded.Run.TryGetActive(row.ManifestId, out var enemy) ||
                            enemy.Design.Hull != row.Hull)
                            throw new SerializationException(T("ui69"));
                        manifest.Add(id, enemy);
                        stats = designs[enemy.Design.Key].Ship;
                    }
                    else
                    {
                        var plan = loaded.Yard.Plans.FirstOrDefault(p => p.Id == loaded.Yard.Assigned(row.Id));
                        if (row.ManifestId != 0 || plan == null || plan.Hull != row.Hull)
                            throw new SerializationException(T("ui70"));
                        var applied = P3SaveFile.Decode<Fit[]>(Convert.FromBase64String(row.AppliedFits));
                        if (applied == null || applied.Any(fit => fit == null))
                            throw new SerializationException(T("ui71"));
                        stagedYard.RememberRestoredLoadout(row.Id, plan with { Parts = applied, Revision = row.AppliedRevision });
                        players++;
                    }
                    var entry = CreateHull(stagedRun, hull, pose, row.Side, stats, id);
                    stagedShips.Add(entry);
                    entry.Battery = stagedWeapons.Attach(entry.Motor, hull.Class, hull.Installations);
                }
                if (manifest.Count != loaded.Run.Active || players != loaded.Yard.LiveCount)
                    throw new SerializationException(T("ui72"));

                if (saved.Station != null && (saved.Station.Id <= 0 || saved.Station.Id > saved.LastId))
                    throw new SerializationException("Station ID");
                stagedStation = new P3Station(stagedRun, stagedWeapons, loaded.Yard,
                    saved.Station == null ? default : new InstanceId(saved.Station.Id));
                if (!ids.Add(stagedStation.Id.Value)) throw new SerializationException("Duplicate station");
                var livingIds = new HashSet<long>(ids);
                bool Living(long id) => livingIds.Contains(id);
                if (saved.Station != null) stagedStation.Restore(saved.Station, saved.LastId, ids, Living);
                var orderIds = new HashSet<long>();
                for (int i = 0; i < saved.Ships.Length; i++)
                {
                    var row = saved.Ships[i];
                    var entry = stagedShips[i];
                    var id = entry.Motor.Snapshot.Id;
                    RestoreModules(stagedWeapons.Equipment, id, row.Modules, ids, saved.LastId);
                    foreach (var module in row.Modules)
                        stagedWeapons.Modules.LoadTimer(new InstanceId(module.Id), module.Timer);
                    stagedRun.RestoreResources(id, row.Resources);
                    var mounts = entry.Battery.Mounts;
                    if (row.Mounts == null || row.Mounts.Length != mounts.Count)
                        throw new SerializationException(T("ui73"));
                    for (int m = 0; m < mounts.Count; m++)
                        mounts[m].RestoreFromSave(row.Mounts[m], stagedWeapons.Equipment, saved.LastId, ids, Living, saved.Step);
                    stagedWeapons.Ai.RestoreFromSave(entry.Battery, row.Ai, orderIds);
                }
                if (options != null || saved.Formation?.Groups != null)
                    stagedWeapons.Ai.EnableFleetGroups().RestoreLayout(saved.Formation?.Groups == null ? null : saved.Formation);
                stagedWeapons.Flights.RestoreActive(saved.Flights, saved.FlightTick, ids, Living);
                var projectileIds = new HashSet<long>(saved.Flights.Select(flight => flight.Id));
                for (int i = 0; i < stagedShips.Count; i++)
                    if (saved.Ships[i].HasMotion)
                        stagedWeapons.Maneuvers.RestoreFromSave(stagedShips[i].Motor.Snapshot.Id,
                            saved.Ships[i].Motion, Living, projectileIds);
            }
            catch
            {
                stagedWeapons?.Dispose();
                stagedRun.Dispose();
                ClearHullViews(stagedShips, previousMeshCount, meshes.Count - previousMeshCount);
                throw;
            }

            publishing = true;
            DisposePilot();
            DisposeWeapons();
            run.Dispose();
            ClearHullViews(ships, 0, previousMeshCount);
            ships.Clear();
            ships.AddRange(stagedShips);
            run = stagedRun;
            weaponRun = stagedWeapons;
            outfitting = stagedYard;
            waves = loaded.Run;
            station = stagedStation;
            difficulty = loaded.Difficulty;
            runId = loaded.Id;
            progress.HasOpenSlot = false;
            progress.Begin(difficulty);
            resumePath = null;
            waveShips.Clear();
            foreach (var pair in manifest) waveShips.Add(pair.Key, pair.Value);
            enemyInputs.Clear();
            foreach (var pair in designs) enemyInputs.Add(pair.Key, pair.Value);
            preview = null;
            durations.Clear();
            fireHeld = false;
            heading = null;
            GUIUtility.hotControl = GUIUtility.keyboardControl = 0;
            BindCombatView();
            BindWeaponView();
            weaponTrails?.Capture();
            BindWorkshop();
            transaction = null;
            lots.Clear();
            ledger = saved.Stats?.Rows != null ? saved.Stats : new Ledger();
            chosen.Clear();
            division = default;
            if (options != null) BindLedger();
            BindWaveRun();
            EditPlan(Yard.Plans.FirstOrDefault());
            selected = 0;
            int selection = ships.FindIndex(entry => entry.Motor.Snapshot.Id.Value == saved.Selected);
            if (options != null && selection < 0)
                selection = ships.FindIndex(entry => entry.Motor.Snapshot.Side == ShipSide.Player);
            if (ships.Count != 0) Select(Math.Max(0, selection));
            if (saved.Overview || ships.Count == 0) Overview();
            view.transform.SetPositionAndRotation(saved.CameraPosition, saved.CameraRotation);
            view.orthographicSize = saved.CameraSize;
            if (options != null) RestoreBattleHud(saved, selection);
            if (observer.enabled) observer.RebaseFollowPose();
            Debug.Log($"RUN-LOADED tick={saved.Step} phase={waves.Phase} active={waves.Active} pending={waves.Pending} paused={run.Movement.Paused}");
        }

        private void RestoreModules(P3EquipmentRun equipment, InstanceId carrier, SavedModule[] saved,
            HashSet<long> ids, long lastId)
        {
            if (saved == null) throw new SerializationException(T("ui74"));
            var draft = new List<P3EquipmentPlacement>(saved.Length);
            foreach (var row in saved)
            {
                if (row == null || row.Id <= 0 || row.Id > lastId || !ids.Add(row.Id) ||
                    !double.IsFinite(row.Scale) || row.Scale < 1)
                    throw new SerializationException(T("ui75"));
                var model = SurvivalCatalog.Stock.EquipmentModules.Models.FirstOrDefault(m => m.Id.Value == row.Model);
                if (model == null)
                    throw new SerializationException(T("ui76"));
                draft.Add(new P3EquipmentPlacement(new InstanceId(row.Id), model.Scaled(row.Scale), row.Anchor, row.Rotation));
            }
            if (!equipment.TryRestore(carrier, draft, out string error))
                throw new SerializationException(error);
            for (int i = 0; i < saved.Length; i++)
                if (draft[i].Model.Conditions.Count != 0)
                    equipment.RestoreTimers(carrier, draft[i], saved[i].Phases, saved[i].Until);
        }

        private void ClearHullViews(List<Entry> entries, int meshStart, int meshCount)
        {
            foreach (var entry in entries)
            {
                entry.View.gameObject.SetActive(false);
                Destroy(entry.View.gameObject);
            }
            for (int i = meshStart; i < meshStart + meshCount; i++) Destroy(meshes[i]);
            meshes.RemoveRange(meshStart, meshCount);
        }
    }
}
