using System;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private P3PilotRun pilot;
        private MixedPilotInput pilotInput;
        private P3PilotCamera pilotCamera;
        private string currentPilotDemo;
        private bool showPilotPanel, pilotInterface, discardPilotDelta, blockPilotPause, blockPilotPointer;
        private Vector3 lastCarrierPosition;
        private int lastCarrierIndex = -1;
        private string pilotHudText;
        private int pilotHudTick = -5;
        private P3CameraMode pilotHudMode;
        private bool pilotHudPaused, pilotHudTrigger;

        private void EnablePilot()
        {
            if (pilot != null)
                return;
            var ai = weaponRun.Ai;
            if (ai == null)
            {
                aiRating = weaponRun.Ratings;
                ai = weaponRun.EnableAi(aiRating);
            }
            foreach (var entry in ships)
            {
                entry.Motor.Command = default;
                ConfigureGroupPilot(ai, entry);
            }
            weaponRun.EnableManeuvers((int)diagnosticSeed);
            ai.EnableFleetGroups();
            fireHeld = false;
            weaponRun.CancelManual(loseControl: true);
            AttachPilot();
        }

        private void AttachPilot()
        {
            pilot = new P3PilotRun(run, weaponRun.Ai, weaponRun.Maneuvers);
            pilotInput = new MixedPilotInput(options);
            pilotCamera = new P3PilotCamera(view);
            pilot.Changed += PilotChanged;
            if (ships.Count > 0) pilot.Select(ships[selected].Motor.Snapshot.Id);
            pilot.SetFocus(Application.isFocused);
            blockPilotPointer = Mouse.current?.leftButton.isPressed == true;
            RestoreTacticalCamera(ships.Count == 0 ? Vector3.zero : ships[selected].Motor.Snapshot.Kinematics.Position);
        }

        private void DisposePilot()
        {
            if (pilot == null)
                return;
            pilot.Changed -= PilotChanged;
            pilot.Dispose();
            pilot = null;
            pilotInput.Dispose();
            pilotInput = null;
            pilotCamera = null;
            observer.BlockPointer = null;
            showPilotPanel = pilotInterface = false;
            lastCarrierIndex = -1;
            SetPilotCursor(false);
            currentPilotDemo = null;
        }

        private void PilotChanged(P3PilotEvent change)
        {
            if (change.Kind is P3PilotEventKind.ManualControlEntered or P3PilotEventKind.ManualControlTransferred ||
                change.Kind == P3PilotEventKind.CameraModeChanged && change.Mode == P3CameraMode.ShipFollow)
            {
                lastCarrierIndex = PilotEntryIndex(change.Mode == P3CameraMode.ShipFollow
                    ? pilot.ObservedCarrier : change.Current);
                if (lastCarrierIndex >= 0)
                    lastCarrierPosition = ships[lastCarrierIndex].Motor.Snapshot.Kinematics.Position;
                pilotCamera.Detach();
                pilotInput.Disable();
                pilotHudTick = -5;
            }
            if (change.Kind == P3PilotEventKind.CameraModeChanged)
            {
                if (change.Mode == P3CameraMode.TacticalObserver)
                {
                    RestoreTacticalCamera(lastCarrierPosition);
                    lastCarrierIndex = -1;
                }
                else if (change.Mode == P3CameraMode.ShipFollow)
                    FocusObservedCarrier();
                else
                    observer.enabled = false;
            }
            if (change.Kind is P3PilotEventKind.ManualControlExited or P3PilotEventKind.ControlledCarrierDestroyed)
                pilotInterface = false;
            if (change.Kind is P3PilotEventKind.FocusLost or P3PilotEventKind.FocusRestored)
            {
                blockPilotPause = true;
                blockPilotPointer = true;
            }
            SynchronizePilotInput();
            if (currentPilotDemo != null && showPilotEvents)
                Debug.Log($"FS-P3-C5 event={change.Kind}, reason={change.Reason}, tick={change.Tick}, " +
                    $"before={change.Previous.Value}, after={change.Current.Value}, target={change.Requested.Value}, " +
                    $"camera={change.PreviousMode}->{change.Mode}, paused={change.Paused}, trigger={pilot.Trigger}, " +
                    $"centered={pilot.VirtualStick == Vector2.zero}, manualVolleys={focusManualVolleys}.");
        }

        private int PilotEntryIndex(InstanceId id)
        {
            if (id.IsValid)
                for (int i = 0; i < ships.Count; i++)
                    if (ships[i].Motor.Snapshot.Id == id)
                        return i;
            return -1;
        }

        private void FocusObservedCarrier()
        {
            int index = PilotEntryIndex(pilot.ObservedCarrier);
            if (index < 0)
                return;
            view.orthographic = false;
            observer.enabled = pilot.Focused;
            observer.SetTarget(ships[index].View);
            observer.FocusSelected();
        }

        private void RestoreTacticalCamera(Vector3 position)
        {
            overview = false;
            observer.enabled = false;
            observer.StopFollowing();
            observer.SetTarget(null);
            observer.BlockPointer = options == null ? PointerOverPilotPanel : OverHud;
            view.orthographic = false;
            var offset = options == null ? new Vector3(0, 1700, -2350) : new Vector3(0, 4200, -3400);
            view.transform.SetPositionAndRotation(position + offset, Quaternion.LookRotation(-offset));
            observer.enabled = pilot.Focused;
        }

        private void UpdatePilotInput(Keyboard keyboard)
        {
            var mouse = Mouse.current;
            if (blockPilotPause && keyboard?.spaceKey.isPressed != true && keyboard?.spaceKey.wasPressedThisFrame != true)
                blockPilotPause = false;
            if (blockPilotPointer && mouse?.leftButton.isPressed != true && mouse?.leftButton.wasPressedThisFrame != true)
                blockPilotPointer = false;

            bool typing = GUIUtility.keyboardControl != 0;
            bool manual = pilot.PilotedCarrier.IsValid;
            if (typing && mouse?.leftButton.wasPressedThisFrame == true && !PointerOverPilotPanel(mouse.position.ReadValue()))
            {
                GUIUtility.keyboardControl = 0;
                typing = false;
            }
            if (keyboard != null && pilot.Focused)
            {
                if (keyboard.f3Key.wasPressedThisFrame && manual)
                {
                    pilotInterface = !pilotInterface;
                    if (!pilotInterface)
                        GUIUtility.keyboardControl = 0;
                    typing = false;
                }
                if (!typing)
                {
                    if (!blockPilotPause && keyboard.spaceKey.wasPressedThisFrame)
                        TogglePause();
                    if (keyboard.hKey.wasPressedThisFrame)
                        TogglePilot(ships[selected]);
                    if (keyboard.vKey.wasPressedThisFrame)
                        pilot.ToggleManualView();
                    if (keyboard.escapeKey.wasPressedThisFrame)
                        pilot.Tactical();
                    if (!manual)
                    {
                        if (keyboard.rKey.wasPressedThisFrame)
                        {
                            ResetDiagnosticScenario();
                            return;
                        }
                        if (keyboard.tabKey.wasPressedThisFrame)
                            SelectNextPilotCarrier();
                        if (keyboard.fKey.wasPressedThisFrame)
                            FollowPilotSelection();
                    }
                }
            }
            pilot.SetInterfaceCapture(typing || pilotInterface);
            SynchronizePilotInput();
            observer.enabled = !manual && pilot.Focused && !typing;
            if (manual && pilotInput.Enabled)
            {
                using var measurement = pilot.Measurements?.Begin(P3PilotMetric.Input) ?? default;
                var (held, edges, look) = pilotInput.Read();
                if (blockPilotPointer)
                {
                    held &= ~PilotButtons.Fire;
                    edges &= ~PilotButtons.Fire;
                }
                pilot.Sample(held, edges, discardPilotDelta ? Vector2.zero : look, Screen.height);
                discardPilotDelta = false;
            }
            else if (!manual && pilot.Focused && !blockPilotPointer && mouse?.leftButton.wasPressedThisFrame == true)
            {
                var point = mouse.position.ReadValue();
                if (!PointerOverPilotPanel(point))
                {
                    PickCarrier(point);
                }
            }
        }

        private void PickCarrier(Vector2 point)
        {
            var target = observer.Pick(point);
            int nearest = -1;
            float nearestDistance = 13f * 13f;
            for (int i = 0; i < ships.Count; i++)
            {
                if (ships[i].View == target)
                {
                    nearest = i;
                    break;
                }
                if (!ships[i].View.isActiveAndEnabled)
                    continue;
                var screen = view.WorldToScreenPoint(ships[i].View.Center);
                float distance = (point - (Vector2)screen).sqrMagnitude;
                if (screen.z > 0 && distance < nearestDistance)
                {
                    nearestDistance = distance;
                    nearest = i;
                }
            }
            if (nearest >= 0)
                Select(nearest);
            if (nearest >= 0 && pilot.Mode == P3CameraMode.ShipFollow)
                FollowPilotSelection();
        }

        private void DrawPilotSelectionMarkers()
        {
            if (Event.current.type != EventType.Repaint)
                return;
            nameStyle ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter };
            foreach (var entry in ships)
            {
                if (!entry.View.isActiveAndEnabled)
                    continue;
                var point = view.WorldToScreenPoint(entry.View.Center);
                if (point.z <= 0 || PointerOverPilotPanel(point))
                    continue;
                var colour = entry.Motor.Snapshot.Side == ShipSide.Player ? Colours[(int)entry.Hull.Class] : new Color(1f, 0.6f, 0.5f);
                GUI.color = colour;
                GUI.Label(new Rect(point.x - 56, Screen.height - point.y + 8, 112, 22), entry.View.Identifier, nameStyle);
            }
            GUI.color = Color.white;
        }

        private void SelectNextPilotCarrier()
        {
            for (int offset = 1; offset <= ships.Count; offset++)
            {
                int index = (selected + offset) % ships.Count;
                if (ships[index].Motor.Snapshot.Resources.LifeStatus != ShipLifeStatus.Alive)
                    continue;
                Select(index);
                return;
            }
        }

        private void FollowPilotSelection()
        {
            if (orbit) ToggleOrbit();
            if (pilot.Follow(pilot.SelectedCarrier))
            {
                lastCarrierIndex = PilotEntryIndex(pilot.ObservedCarrier);
                FocusObservedCarrier();
            }
        }

        private void SynchronizePilotInput()
        {
            if (pilot.InputActive == pilotInput.Enabled)
                return;
            if (pilot.InputActive)
            {
                GUIUtility.keyboardControl = 0;
                pilotInput.Enable();
                discardPilotDelta = true;
                SetPilotCursor(true);
            }
            else
            {
                pilotInput.Disable();
                SetPilotCursor(false);
            }
        }

        private static void SetPilotCursor(bool captured)
        {
            Cursor.lockState = captured ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !captured;
        }

        private void RenderPilotCamera()
        {
            if (lastCarrierIndex < 0)
                return;
            var entry = ships[lastCarrierIndex];
            var ship = entry.Motor.Snapshot;
            lastCarrierPosition = ship.Kinematics.Position;
            if (!pilot.PilotedCarrier.IsValid)
                return;
            using var measurement = pilot.Measurements?.Begin(P3PilotMetric.Camera) ?? default;
            var box = (BoxCollider)entry.Motor.HullCollider;
            pilotCamera.Render(pilot.Mode, ship, new Bounds(box.center, box.size), Time.unscaledDeltaTime);
        }

        private void TogglePilot(Entry entry)
        {
            if (orbit) ToggleOrbit();
            var id = entry.Motor.Snapshot.Id;
            if (pilot.PilotedCarrier == id)
                pilot.RequestRelease();
            else
                pilot.RequestPilot(id);
        }

        private void OpenPilotPanel()
        {
            EnablePilot();
            showPilotPanel = !showPilotPanel;
        }

        private void PauseDiagnostics()
        {
            if (pilot != null)
                pilot.SetPaused(true);
            else
                run.Movement.Paused = true;
        }

        private Rect PilotPanelRect => new(Mathf.Max(16, Screen.width - 440), 82, 424, 276);

        private bool PointerOverPilotPanel(Vector2 pointer)
        {
            var point = new Vector2(pointer.x, Screen.height - pointer.y);
            if (point.y <= 72 || showPilotPanel && PilotPanelRect.Contains(point))
                return true;
            if (showGroups || showOrders || showManeuvers || showAi || showEquipment || showFire || showModules ||
                showGuided || showBallistics || showWeapons)
                return point.x < Mathf.Min(930, Screen.width - 16);
            return point.x < 666 && point.y >= Mathf.Max(82, Screen.height - 312) && point.y < Screen.height - 76;
        }

        private void DrawPilotPanel()
        {
            if (!showPilotPanel)
                return;
            Rect area = PilotPanelRect;
            GUI.BeginGroup(area, GUI.skin.box);
            GUI.Label(new Rect(10, 4, 404, 23), $"Пилотирование · {pilot.Mode} · тик {run.Movement.StepNumber}");
            if (GUI.Button(new Rect(10, 30, 124, 24), "Наблюдать"))
                FollowPilotSelection();
            if (GUI.Button(new Rect(146, 30, 132, 24), pilot.PilotedCarrier == pilot.SelectedCarrier ? "Освободить" : "Перехватить"))
                TogglePilot(ships[selected]);
            if (GUI.Button(new Rect(290, 30, 124, 24), "Камера V"))
                pilot.ToggleManualView();
            var selectedShip = ships[selected].Motor.Snapshot;
            var active = pilot.PilotedCarrier.IsValid ? ships[lastCarrierIndex].Motor.Snapshot : selectedShip;
            var ai = weaponRun.Ai;
            ai.TryGetIntent(active.Id, out var intent);
            var groups = ai.FleetGroups;
            var group = groups.Capture(groups.GroupOf(active.Id));
            GUI.Label(new Rect(10, 62, 404, 21), $"Выбран #{pilot.SelectedCarrier.Value} · камера #{pilot.ObservedCarrier.Value} · пилот #{pilot.PilotedCarrier.Value}");
            GUI.Label(new Rect(10, 84, 404, 21), $"Мотор · {(pilot.PilotedCarrier.IsValid ? "Ручной" : "ИИ")} · {intent.Mode}");
            GUI.Label(new Rect(10, 106, 404, 21), $"Приказ {intent.Order.Source} {intent.Order.Kind} #{intent.Order.Id}");
            if (group != null)
                GUI.Label(new Rect(10, 128, 404, 21), $"{group.Name} · флагман #{group.Flagship.Value} · руководитель #{group.Leader.Value}");
            if (GUI.Button(new Rect(10, 154, 194, 24), "Снизить щит до 10%"))
                run.TrySetDiagnosticP3Shield(selectedShip.Id, selectedShip.Stats.MaxShield * 0.1f);
            if (GUI.Button(new Rect(220, 154, 194, 24), "Диагностическая потеря"))
                DiagnosticLoss(selectedShip);
            if (GUI.Button(new Rect(10, 183, 194, 24), "Усилитель двигателя"))
                TogglePilotDrive(selectedShip.Id);
            GUI.Label(new Rect(210, 183, 204, 24), pilotEquipmentNote);
            GUI.Label(new Rect(10, 217, 404, 46), "H перехват/выход · F наблюдать · V вид · Space пауза\nF3 освобождает курсор для панелей при пилотировании");
            GUI.EndGroup();
            if (pilot.PilotedCarrier.IsValid)
                DrawPilotHud();
        }

        private void DrawPilotHud()
        {
            if (Event.current.type != EventType.Repaint || lastCarrierIndex < 0 || !pilot.PilotedCarrier.IsValid)
                return;
            using var measurement = pilot.Measurements?.Begin(P3PilotMetric.Hud) ?? default;
            int tick = run.Movement.StepNumber;
            if (tick >= pilotHudTick + WeaponBattery.UpdateTicks || pilotHudMode != pilot.Mode ||
                pilotHudPaused != pilot.Paused || pilotHudTrigger != pilot.Trigger)
            {
                pilotHudText = FormatPilotHud(tick);
                pilotHudTick = tick;
                pilotHudMode = pilot.Mode;
                pilotHudPaused = pilot.Paused;
                pilotHudTrigger = pilot.Trigger;
            }

            float left = pilot.InputActive ? 16 : Mathf.Max(16, Screen.width - 676);
            var rect = new Rect(left, Screen.height - 185, 660, 169);
            GUI.Box(rect, GUIContent.none);
            GUI.Label(new Rect(rect.x + 10, rect.y + 4, 640, 158), pilotHudText);
            var center = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            var stick = center + new Vector2(pilot.VirtualStick.x, -pilot.VirtualStick.y) * 82f;
            GUI.DrawTexture(new Rect(center.x - 7, center.y - 1, 14, 2), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(center.x - 1, center.y - 7, 2, 14), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(stick.x - 3, stick.y - 3, 6, 6), Texture2D.whiteTexture);
        }

        private string FormatPilotHud(int tick)
        {
            var entry = ships[lastCarrierIndex];
            var ship = entry.Motor.Snapshot;
            var pose = ship.Kinematics;
            var local = Quaternion.Inverse(pose.Orientation) * pose.LinearVelocity;
            var limits = ship.Stats.Motion.Flight;
            weaponRun.Ai.TryGetIntent(ship.Id, out var intent);
            string target = run.TryGetLivingP3Target(intent.Target, out var enemy)
                ? $"#{intent.Target.Value} · {Vector3.Distance(pose.Position, enemy.Kinematics.Position):F0} м" : "—";
            int manual = 0, ready = 0, automatic = 0, automaticReady = 0;
            P3Mount manualMount = null;
            for (int i = 0; i < entry.Battery.Mounts.Count; i++)
            {
                var mount = entry.Battery.Mounts[i];
                if (entry.Battery.AllowedOrigin(mount) == ShotOrigin.Manual)
                {
                    manual++;
                    manualMount ??= mount;
                    if (mount.Ready(tick)) ready++;
                }
                else if (mount.EquippedCount > 0)
                {
                    automatic++;
                    if (mount.Ready(tick)) automaticReady++;
                }
            }

            var fov = pose.Orientation.eulerAngles;
            string trigger = manual == 0 ? "Вооружение автоматически" :
                $"Носовые готовы {ready}/{manual} · {Status(manualMount.AimStatus)} · цель #{manualMount.LockedTarget.Value} · ЛКМ {(pilot.Trigger ? "нажата" : "свободна")}";
            return $"{entry.View.Identifier} · {entry.Hull.Class} · #{ship.Id.Value} · {pilot.Mode} · {(pilot.Paused ? "Пауза" : "Ручной мотор")}\n" +
                $"Скорость {pose.LinearVelocity.magnitude:F1} м/с · задание {pilot.Setpoint:F1} · предел +{limits.ForwardSpeed:F1}/−{limits.ReverseSpeed:F1}\n" +
                $"Локально X {local.x:F1}  Y {local.y:F1}  Z {local.z:F1} · курс {fov.y:F0}° · крен {fov.z:F0}°\n" +
                $"Щит {ship.Resources.Shield:F0}/{ship.Stats.MaxShield:F0} Ф · корпус {ship.Resources.Hull:F0}/{ship.Stats.MaxHull:F0} HP · энергия {ship.P3WeaponEnergyMJ:F0}/{ship.Stats.P3Resources.MaxWeaponEnergyMJ:F0} МДж\n" +
                $"Цель {target} · рабочая дальность {intent.WorkingRange:F0} м · автоматические готовы {automaticReady}/{automatic}\n" +
                $"{trigger}\n" +
                "W/S скорость · A/D боком · R/F вверх/вниз · Q/E крен · X тормоз · V вид · F3 панели";
        }
    }
}
