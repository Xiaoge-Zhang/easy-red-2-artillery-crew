using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ER2Artillery
{
    // Keyboard steering owns only the seated local player's eligible gun.
    // The preference persists. A sight latch and a pending click belong to one seat.
    internal static class AimControls
    {
        private const float Fine = .05f, Coarse = .5f;
        private const float FirstRepeat = .32f, Repeat = .075f;

        private static Soldier operatorUnit;
        private static TurretGun gun;
        private static KneeMortar handMortar;
        private static Vehicle vehicle;
        private static PlayerController controller;
        private static bool keyboard, flight, sight, issuing, accepting, pendingReadout;
        private static bool navalHandoff, loggedHandoff;
        private static bool pauseHold, checkResume, loggedRestore;
        private static (IntPtr seat, IntPtr slot, Vector2 actual, Vector2 target)? lastAim;
        private static Vector2 cameraStep;
        private static TurretGun returningGun;
        private static PlayerController returningController;
        private static Soldier returningPlayer;
        private static int returnFrame;
        private static bool alignThirdPerson;
        private static float showAfter;
        private static RepeatKey traverse, elevation;
        // Game mode caches whole metres, terrain mode caches tenths.
        private static int lastReading;
        private static string rangeLabel;
        private static bool terrainLabel, hasContact;
        private static Vector3 contact, launch;
        private static bool adjustingMap, wasOnMap;
        internal static string MapRange { get; private set; }
        internal static string ScopeRange { get; private set; }
        private static Transform sightPivot;
        private static Vector3 sightOffset;
        private static bool checkedPivot;
        private static Vector2? settlingRack;
        private static Turret loggedSight;
        private static bool loggedKeyboardMode;
        private static float sightDepression;

        private struct RepeatKey
        {
            private int direction;
            private float next;
            internal int Read(int requested, bool tapped)
            {
                if (requested == 0) { direction = 0; return 0; }
                float now = Time.unscaledTime;
                if (requested != direction || tapped)
                {
                    direction = requested;
                    next = now + FirstRepeat;
                    return direction;
                }
                if (now < next) return 0;
                // Drop any missed repeats after a frame stall.
                next = now + Repeat;
                return direction;
            }
        }

        private static void ClearSteps()
        {
            cameraStep = Vector2.zero;
            pendingReadout = false;
            MapRange = ScopeRange = null;
            hasContact = false;
            traverse = elevation = default;
        }

        internal static void Reset()
        {
            ClearReturn();
            operatorUnit = null;
            gun = null;
            handMortar = null;
            vehicle = null;
            controller = null;
            keyboard = flight = sight = issuing = accepting = adjustingMap = wasOnMap = false;
            navalHandoff = loggedHandoff = false;
            pauseHold = checkResume = loggedRestore = false;
            lastAim = null;
            sightPivot = null;
            settlingRack = null;
            checkedPivot = false;
            loggedSight = null;
            sightDepression = 0f;
            showAfter = 0f;
            TerrainPrediction.Reset();
            rangeLabel = null;
            ClearSteps();
        }

        internal static bool Eligible(TurretGun weapon, Vehicle mount) =>
            mount && WeaponSupport.IsActive(mount.name_id, weapon);

        internal static void Tick()
        {
            if (returningGun is not null)
            {
                if (Plugin.KeyboardAim || !Plugin.InBattle || RoundCamera.Active || MiniMapGUI.MiniMapOpened ||
                    Time.frameCount - returnFrame > 1 || !SameOperator(returningPlayer, returningController, returningGun))
                    ClearReturn();
                else if (Plugin.Paused) returnFrame = Time.frameCount;
            }
            var keys = Keyboard.current;
            bool paused = Plugin.Paused || Pause.IsPaused();
            bool ready = !paused && !ArtillerySettings.Capturing && Application.isFocused && !MiniMapGUI.MiniMapOpened &&
                         !PlayerGUI.IsChatOpen && !ResourcesManager.UsingTextBoxGUI();
            bool toggle = ready && !RoundCamera.Active && Bindings.Down(BindAction.Mode);
            bool mapAim = !paused && MapControls.AimingOnMap && MiniMapGUI.MiniMapOpened;
            bool terrainMap = Plugin.TerrainRange && MapControls.CanAimOnMap && MiniMapGUI.MiniMapOpened;
            bool observe = terrainMap || (Plugin.TerrainRange && ready && !Plugin.KeyboardAim &&
                PlayerController.currentController && PlayerController.currentController.IsAiming);
            // Disabling keyboard aim from Gameplay must release a latched
            // sight just as F7 does, without lowering a held mouse sight.
            if (Plugin.InBattle && keyboard && !Plugin.KeyboardAim && !RoundCamera.Active)
                ReleaseKeyboardSight();
            if (!Plugin.InBattle || (!toggle && !mapAim && !observe && !Plugin.KeyboardAim && !RoundCamera.Active))
            { if (operatorUnit is not null) Reset(); return; }

            var player = Soldier.CurrentControlledSoldierOrNull();
            var pc = PlayerController.currentController;
            if (!player || !pc || !player.IsAlive || player.HasSurrended()) { Reset(); return; }
            var seat = player.GetCurrentVehicleSeat();
            var mount = seat?.GetSeatVehicle();
            var station = seat?.connectedTurret?.TryCast<TurretGun>();
            bool following = RoundCamera.Following(player, seat);
            bool eligible = (toggle || mapAim || observe || Plugin.KeyboardAim) && seat != null &&
                            seat.unitSet == player && Eligible(station, mount);
            if (!following && !eligible) { Reset(); return; }
            if (toggle && eligible)
            {
                Plugin.KeyboardAim = !Plugin.KeyboardAim;
                Plugin.Info("Keyboard aim = " + Plugin.KeyboardAim + " on " + mount.name_id);
                Plugin.Notify(Plugin.KeyboardAim ? "Keyboard aim ON" : "Mouse aim ON");
                if (!Plugin.KeyboardAim)
                {
                    ReleaseKeyboardSight();
                    return;
                }
            }
            if (operatorUnit != player || gun != station || vehicle != mount || controller != pc)
            {
                Reset();
                operatorUnit = player;
                controller = pc;
                gun = station;
                vehicle = mount;
                sight = pc.IsAiming;
            }
            bool wasSteering = keyboard && accepting;
            if (!keyboard && Plugin.KeyboardAim && eligible)
            {
                navalHandoff = WeaponSupport.IsNaval(mount.name_id);
                loggedHandoff = false;
            }
            keyboard = Plugin.KeyboardAim && eligible;
            wasOnMap = MiniMapGUI.MiniMapOpened;
            accepting = ready && keys != null;
            if (!wasSteering && keyboard && accepting && vehicle && vehicle.IsLocalPlayerDriving())
                vehicle.SetMoveDir(Vector2.zero);
            if (following && !flight)
            {
                if (!keyboard) sight = pc.IsAiming;
                if (vehicle && vehicle.IsLocalPlayerDriving()) vehicle.SetMoveDir(Vector2.zero);
            }
            handMortar = following && seat == null ? player.GetHeldGun(0)?.TryCast<KneeMortar>() : null;
            flight = following;
            if (adjustingMap != mapAim)
            {
                ClearSteps();
                adjustingMap = mapAim;
            }
            // Some menu transitions release pause before input focus returns.
            // Keep the previous command until gameplay or the map takes over.
            bool hold = keyboard && (paused || (pauseHold && !accepting && !wasOnMap && keys != null));
            if (hold && !pauseHold) loggedRestore = false;
            if (keyboard && (hold || pauseHold || checkResume))
                RestorePausedAim(seat, hold);
            checkResume = pauseHold && !hold && keyboard;
            pauseHold = hold;
            if (paused || hold) { ClearSteps(); return; }

            UpdateSteering(eligible, observe, terrainMap);
            if (keyboard) RememberAim(seat);
        }

        private static void UpdateSteering(bool eligible, bool observe, bool terrainMap)
        {
            var pc = controller;
            if (adjustingMap && !flight && eligible)
            {
                Steer();
                MapRange = RangeLabel();
                return;
            }
            if (flight || !accepting || !keyboard)
            {
                ClearSteps();
                // Passive range only. Mouse aiming and map browsing must never
                // acquire the keyboard sight latch, steering or fire bindings.
                if (observe && !flight && eligible)
                {
                    if (terrainMap) MapRange = RangeLabel();
                    else if (pc.IsAiming) ScopeRange = RangeLabel();
                }
                return;
            }
            if (Bindings.Down(BindAction.Sight))
            {
                sight = !sight;
                // A click may still be waiting for ER2's camera update.
                cameraStep = new Vector2(0f, cameraStep.y);
                pendingReadout = false;
                pc.SetAiming(sight, true);
            }
            if (!sight || !pc.IsAiming)
            {
                sightPivot = null;
                settlingRack = null;
                checkedPivot = false;
            }
            else if (!checkedPivot)
            {
                checkedPivot = true;
                // Some prefabs attach the scope to the elevating barrel. Keep
                // the eye point relative to the traversing base for this ADS.
                var scope = gun.scopePosition;
                var yaw = gun.yAxis ? gun.yAxis.transform : null;
                var pitch = gun.xAxis ? gun.xAxis.transform : null;
                if (scope && yaw && pitch && scope.IsChildOf(pitch) && !yaw.IsChildOf(pitch))
                {
                    sightOffset = yaw.InverseTransformPoint(scope.position);
                    sightPivot = yaw;
                }
            }

            Steer();
            Readout();
        }

        // ER2 mutates the two LookParameters in place. Keep values from before
        // the menu opens, including any travel left in the last keyboard click.
        private static void RememberAim(Seats seat)
        {
            lastAim = null;
            var slot = gun.selectedWeapon;
            var actual = gun.currentRotation;
            var target = gun.targetRotation;
            if (slot == null || actual == null || target == null) return;
            var a = new Vector2(actual.leftRight, actual.upDown);
            var t = new Vector2(target.leftRight, target.upDown);
            if (float.IsFinite(a.x) && float.IsFinite(a.y) && float.IsFinite(t.x) && float.IsFinite(t.y))
                lastAim = (seat.Pointer, slot.Pointer, a, t);
        }

        private static void RestorePausedAim(Seats seat, bool hold)
        {
            // Tick has already validated the operator, controller, gun and mount.
            // A different seat or selected weapon must never inherit these angles.
            if (lastAim is not { } saved || saved.seat != seat.Pointer ||
                gun.selectedWeapon?.Pointer != saved.slot)
            {
                lastAim = null;
                if (hold) RememberAim(seat);
                return;
            }
            var actual = gun.currentRotation;
            var target = gun.targetRotation;
            if (actual == null || target == null) return;
            bool retargeted = target.leftRight != saved.target.x || target.upDown != saved.target.y;
            // Check once more for a native write after the first resumed Update.
            // If the goal is unchanged, allow normal mechanical travel to continue.
            if (!retargeted)
            {
                if (actual.leftRight == saved.actual.x && actual.upDown == saved.actual.y) return;
                if (!hold && !pauseHold && !saved.actual.Equals(saved.target)) return;
            }
            actual.leftRight = saved.actual.x;
            actual.upDown = saved.actual.y;
            target.leftRight = saved.target.x;
            target.upDown = saved.target.y;
            if (!loggedRestore)
            {
                loggedRestore = true;
                Plugin.Info($"Restored keyboard aim after pause on {vehicle.name_id}: traverse {saved.actual.x:F2}, elevation {-saved.actual.y:F2}.");
            }
        }

        private static bool SameOperator(Soldier player, PlayerController pc, TurretGun station)
        {
            if (!player || !pc || !station || pc != PlayerController.currentController ||
                player != Soldier.CurrentControlledSoldierOrNull() || !player.IsAlive || player.HasSurrended()) return false;
            var seat = player.GetCurrentVehicleSeat();
            return seat != null && seat.unitSet == player && seat.connectedTurret == station;
        }

        private static void ClearReturn()
        {
            returningGun = null;
            returningController = null;
            returningPlayer = null;
            alignThirdPerson = false;
        }

        private static void ReleaseKeyboardSight()
        {
            var pc = controller;
            var station = gun;
            var player = operatorUnit;
            bool sameSeat = keyboard && SameOperator(player, pc, station) &&
                vehicle && player.GetCurrentVehicleSeat().GetSeatVehicle() == vehicle;
            bool lower = sameSeat && sight && pc.IsAiming;
            Reset();
            if (!sameSeat) return;
            if (lower)
            {
                var key = SavableData.Settings?.controls?.keyboardBinding?.aim ?? KeyCode.Mouse1;
                if ((key == KeyCode.None || !Input.GetKey(key)) && Gamepad.current?.leftTrigger.isPressed != true)
                    pc.SetAiming(false, true);
            }

            // Direct guns steer toward the camera even without mouse motion.
            // Return the view to the actual barrel once, accounting for the
            // part of ER2's third-person angle still pending during a view swap.
            if (station.IsUpIndirectFire()) return;
            var look = PlayerController.camLookRotation;
            var angle = station.GetLookRotation();
            if (look == null || angle == null) return;
            float pitch = angle.upDown - pc.vehTpsCameraAngleValue - pc.vehTpsCameraAngleDelta;
            if (!float.IsFinite(angle.leftRight) || !float.IsFinite(pitch)) return;
            look.leftRight = angle.leftRight;
            look.upDown = pitch;
            // Until ER2 renders the new view its cursor still points at the
            // previous frame. Don't steer the gun toward that stale cursor.
            returningGun = station;
            returningController = pc;
            returningPlayer = player;
            returnFrame = Time.frameCount;
            alignThirdPerson = !PlayerController.fpsCamera && !pc.IsAiming;
        }

        private static float Pitch(Vector3 v) =>
            -MathF.Atan2(v.y, MathF.Sqrt(v.x * v.x + v.z * v.z)) * Mathf.Rad2Deg;

        // Keep the sight and flat-ground map cue on the same leading tube
        // as the optional terrain estimate and the actual volley camera.
        private static Transform ReferenceMuzzle(TurretGun station, Vehicle mount)
        {
            var tips = station.selectedWeapon?.firePosMulti;
            if (tips == null || tips.Length == 0) return null;
            return tips[tips.Length > 1 && mount && WeaponSupport.IsSalvo(mount.name_id) ? tips.Length - 1 : 0];
        }

        private static void AlignView(PlayerController pc, ref Vector2 input)
        {
            // Third person integrates from the rendered camera, overwriting
            // camLookRotation. Supply the difference once in ER2's own axes.
            if (pc != returningController || Plugin.Paused) return;
            alignThirdPerson = false;
            if (Time.frameCount - returnFrame > 1 || PlayerController.fpsCamera || pc.IsAiming ||
                MiniMapGUI.MiniMapOpened || RoundCamera.Active || !Plugin.InBattle || Plugin.KeyboardAim ||
                !SameOperator(returningPlayer, pc, returningGun)) return;
            var camera = ResourcesManager.mainCamera;
            var muzzle = ReferenceMuzzle(returningGun, returningPlayer.GetCurrentVehicleSeat()?.GetSeatVehicle());
            if (!camera || !muzzle) return;
            var from = camera.transform.forward;
            var to = muzzle.forward;
            if (!HasBearing(from) || !HasBearing(to)) return;
            float pitch = Pitch(to) - Pitch(from) - pc.vehTpsCameraAngleValue - pc.vehTpsCameraAngleDelta;
            float yaw = Mathf.DeltaAngle(MathF.Atan2(from.x, from.z) * Mathf.Rad2Deg,
                                         MathF.Atan2(to.x, to.z) * Mathf.Rad2Deg);
            if (float.IsFinite(pitch)) input += new Vector2(pitch, yaw);
        }

        // Blocking new mouse/AI commands doesn't clear a turn already queued
        // on the mount. Seat setup can also deliver its target after the first
        // Update, as the sight opens. Hold the actual local axes until the
        // player gives the gun its first command. Never move the camera or
        // assign the mutable current rotation object to the target.
        private static bool HoldNavalHandoff()
        {
            var actual = gun.currentRotation;
            var target = gun.targetRotation;
            if (actual == null || target == null) return false;
            float yaw = actual.leftRight, pitch = actual.upDown;
            if (!float.IsFinite(yaw) || !float.IsFinite(pitch)) return false;
            if (target.leftRight == yaw && target.upDown == pitch) return true;
            if (!loggedHandoff)
            {
                loggedHandoff = true;
                Plugin.Info($"Naval keyboard handoff on {vehicle.name_id}: holding ({yaw:F2}, {pitch:F2}), discarded target ({target.leftRight:F2}, {target.upDown:F2}).");
            }
            target.leftRight = yaw;
            target.upDown = pitch;
            return true;
        }

        // With native aim recoil enabled, a shot can be the first intentional
        // change to the gun's target, even before any traverse or elevation.
        internal static void BeforeNativeRecoil(TurretGun station)
        {
            if (station != gun) return;
            navalHandoff = false;
            // A shot after Update can legitimately change both axes.
            lastAim = null;
        }

        private static void Steer()
        {
            if (keyboard && navalHandoff && !HoldNavalHandoff()) return;
            bool fine = Bindings.Held(BindAction.Fine);
            float click = fine ? Fine : Coarse;
            float right = click * ReadAxis(ref traverse, BindAction.Right, BindAction.Left);
            float up = click * ReadAxis(ref elevation, BindAction.Up, BindAction.Down);
            if (adjustingMap && Mouse.current != null)
            {
                // Mouse delta is already integrated over the input frame. Cap
                // large cursor jumps without altering ordinary small movements.
                var delta = Mouse.current.delta.ReadValue();
                float sensitivity = fine ? .004f : .04f;
                if (float.IsFinite(delta.x)) right += Math.Clamp(delta.x, -75f, 75f) * sensitivity;
                if (float.IsFinite(delta.y)) up += Math.Clamp(delta.y, -75f, 75f) * sensitivity;
            }
            if (right == 0f && up == 0f)
            {
                // A large click can take more than one frame to traverse.
                gun.ApplyRotation();
            }
            else Step(right, up);
        }

        internal static bool TurningOnMap(Turret station) => issuing && adjustingMap && gun == station;

        private static int ReadAxis(ref RepeatKey axis, BindAction positive, BindAction negative)
        {
            bool pos = Bindings.Down(positive), neg = Bindings.Down(negative);
            int direction = (pos || Bindings.Held(positive) ? 1 : 0) -
                            (neg || Bindings.Held(negative) ? 1 : 0);
            return axis.Read(direction, pos || neg);
        }

        // The BM-13 trucks pitch the rack around AxisY's local right.
        // On a cross slope this changes world bearing even with zero traverse.
        // Work from the real lead rail, including any travel still in progress.
        private static Vector3 RackDirection(Vector3 rail, Quaternion pivot, float yaw, float pitch) =>
            Quaternion.AngleAxis(yaw, pivot * Vector3.up) *
                (Quaternion.AngleAxis(pitch, pivot * Vector3.right) * rail);

        private static float RackCorrection(float yaw, float pitch, float right, float up, out bool steady)
        {
            steady = false;
            if (!keyboard || up == 0f || !vehicle || !WeaponSupport.IsKatyushaTruck(vehicle.name_id) ||
                !gun.yAxis || !gun.xAxis || gun.xAxis == gun.yAxis ||
                !gun.xAxis.transform.IsChildOf(gun.yAxis.transform)) return 0f;
            float min = -gun.xAxisBond, max = gun.xAxisBondDown;
            if (min > max || pitch < min || pitch > max) return 0f;
            float next = Math.Clamp(pitch - up, min, max);
            if (next == pitch) return 0f;
            var actual = gun.GetLookRotation();
            var muzzle = ReferenceMuzzle(gun, vehicle);
            if (actual == null || !muzzle) return 0f;
            var rail = muzzle.forward;
            if (!HasBearing(rail)) return 0f;
            var pivot = gun.yAxis.transform.rotation;
            var axis = pivot * Vector3.up;
            float turn = yaw + right - actual.leftRight;
            var requested = RackDirection(rail, pivot, turn, pitch - actual.upDown);
            var raised = RackDirection(rail, pivot, turn, next - actual.upDown);

            // Keep the raised rail in the vertical plane of the requested
            // bearing. Two small angular corrections handle diagonal inputs
            // and larger map steps without changing the game's travel limits.
            var normal = Vector3.Cross(Vector3.up, requested);
            float correction = 0f;
            for (int i = 0; i < 2; i++)
            {
                float rate = Vector3.Dot(normal, Vector3.Cross(axis, raised));
                if (rate < .25f) return 0f;
                float angle = -Vector3.Dot(normal, raised) / rate * Mathf.Rad2Deg;
                if (!float.IsFinite(angle)) return 0f;
                correction += angle;
                if (i == 0) raised = Quaternion.AngleAxis(angle, axis) * raised;
            }
            if (Math.Abs(correction) < .00001f || Math.Abs(correction) > Math.Abs(next - pitch)) return 0f;
            steady = right == 0f && sight && (Math.Abs(actual.leftRight - yaw) < .0001f ||
                (settlingRack is Vector2 previous && previous.x == yaw && previous.y == pitch));
            return correction;
        }

        private static void Step(float right, float up)
        {
            // ER2 integrates horizontal speed over dt and vertical speed at
            // half that rate, with negative pitch upward. ManualRotate enforces
            // the individual gun's stops, wrapping and native slew speed.
            float d = Time.deltaTime * gun.GetTurretRotationSpeed();
            if (!float.IsFinite(d) || d <= .000001f) return;
            var before = gun.GetLookTargetRotation();
            if (before == null) return;
            float yaw = before.leftRight, pitch = before.upDown;
            float correction = RackCorrection(yaw, pitch, right, up, out bool steady);
            issuing = true;
            try { gun.ManualRotate((right + correction) / d, -2f * up / d); }
            finally { issuing = false; }
            var after = gun.GetLookTargetRotation();
            if (after == null) return;
            float dx = Mathf.DeltaAngle(yaw, after.leftRight);
            float dy = after.upDown - pitch;
            if (dx != 0f || dy != 0f)
            {
                navalHandoff = false;
                settlingRack = null;
            }
            if (steady && dy != 0f && Math.Abs(dx - correction) < .0001f)
                settlingRack = new Vector2(after.leftRight, after.upDown);
            if (adjustingMap)
            {
                // The map locks native look input. Carry only the accepted
                // turn into the view that ER2 will restore when the map closes.
                var look = PlayerController.camLookRotation;
                if (look != null)
                {
                    look.leftRight += dx;
                    if (!gun.IsUpIndirectFire() && !(keyboard && sight))
                        look.upDown = MapControls.AdjustMapPitch(gun, look.upDown, dy);
                }
                return;
            }
            // Keep the underlying look input in step for leaving the scope.
            // AnchorSight aligns the rendered sight to the actual barrel.
            float lookPitch = sight || controller.IsAiming || gun.IsUpIndirectFire()
                ? 0f : cameraStep.x + dy;
            cameraStep = new Vector2(lookPitch, cameraStep.y + dx);
            if (Math.Abs(dx) + Math.Abs(dy) < .0001f)
            {
                if (Time.unscaledTime >= showAfter)
                {
                    Plugin.Notify("Travel limit");
                    showAfter = Time.unscaledTime + .4f;
                    pendingReadout = false;
                }
                return;
            }
            pendingReadout = true;
        }

        private static int GameRangeMetres()
        {
            try
            {
                var weapon = gun.selectedWeapon;
                var muzzle = ReferenceMuzzle(gun, vehicle);
                if (!muzzle) return 0;
                var round = gun.BulletData;
                if (round == null) return 0;
                // Same estimate as ER2's map circle. This uses the live barrel,
                // including any slew still in progress. It doesn't sample terrain.
                float range = gun.GetFireRangeAtCurrentRotation();
                if (range == 0f && !gun.IsLowFireRate(weapon))
                {
                    // The turret helper skips faster weapons. Use ER2's other
                    // range helper with the active round and world-space muzzle.
                    float speed = round.ActualSpeed;
                    float angle = 90f - Vector3.Angle(muzzle.forward, Vector3.up);
                    if (float.IsFinite(speed) && speed > 0f && float.IsFinite(angle) && angle > 0f)
                        range = Corvostudio.Weapons.BulletInstance.EsitimateRange(speed, Math.Min(89f, angle));
                }
                if (float.IsFinite(range) && range >= 1f && range < int.MaxValue)
                    return (int)Math.Round(range);
            }
            catch (Exception e) { Plugin.Report("Gun range display", e); }
            return 0;
        }

        internal static float MarkerMetres(Soldier player, Vector3 point, out bool adjusted)
        {
            adjusted = false;
            if (Plugin.TerrainRange)
            {
                var seat = player.GetCurrentVehicleSeat();
                var station = seat?.connectedTurret?.TryCast<TurretGun>();
                var mount = seat?.GetSeatVehicle();
                if (seat != null && seat.unitSet == player && Eligible(station, mount))
                {
                    // Use the very same sample as the sight, even if Unity
                    // finished another increment of turret slew before repaint.
                    if (hasContact && station == gun && operatorUnit == player && (Scoped || MapRange != null))
                    {
                        adjusted = true;
                        return TerrainPrediction.Horizontal(launch, point);
                    }
                    var tip = TerrainPrediction.Muzzle(station, mount.name_id);
                    if (tip)
                    {
                        adjusted = true;
                        return TerrainPrediction.Horizontal(tip.position, point);
                    }
                }
            }
            return Vector3.Distance(player.transform.position, point);
        }

        private static string RangeLabel()
        {
            bool terrain = Plugin.TerrainRange;
            hasContact = false;
            int reading = 0;
            if (terrain)
            {
                try
                {
                    hasContact = TerrainPrediction.TryRead(gun, out launch, out contact, vehicle.name_id);
                    if (hasContact) reading = (int)Math.Round(TerrainPrediction.Horizontal(launch, contact) * 10f);
                }
                catch (Exception e) { Plugin.Report("Terrain range", e); }
            }
            else reading = GameRangeMetres();
            if (rangeLabel == null || terrainLabel != terrain || reading != lastReading)
            {
                terrainLabel = terrain;
                lastReading = reading;
                rangeLabel = terrain
                    ? (reading > 0 ? $"Terrain   {reading / 10f:0.0} m" : "Terrain   --")
                    : (reading > 0 ? $"Est. range   {reading} m" : "Est. range   --");
            }
            return rangeLabel;
        }

        internal static bool TryMapImpact(out Vector3 point)
        {
            point = default;
            if (MapRange == null || lastReading <= 0 || !gun || terrainLabel != Plugin.TerrainRange) return false;
            if (terrainLabel)
            {
                if (!hasContact || !MapControls.CanAimOnMap || !MiniMapGUI.MiniMapOpened) return false;
                point = contact;
                return true;
            }
            if (!adjustingMap || !MapControls.AimingOnMap) return false;
            var muzzle = ReferenceMuzzle(gun, vehicle);
            if (!muzzle) return false;
            var direction = muzzle.forward;
            float length = MathF.Sqrt(direction.x * direction.x + direction.z * direction.z);
            if (!float.IsFinite(length) || length < .0001f) return false;
            point = muzzle.position;
            point.x += direction.x * lastReading / length;
            point.z += direction.z * lastReading / length;
            return float.IsFinite(point.x) && float.IsFinite(point.z);
        }

        private static void Readout()
        {
            if (sight && controller.IsAiming)
            {
                pendingReadout = false;
                ScopeRange = RangeLabel();
                return;
            }
            ScopeRange = null;
            if (!pendingReadout || Time.unscaledTime < showAfter) return;
            var angle = gun.GetLookRotation();
            var target = gun.GetLookTargetRotation();
            if (angle == null || target == null) return;
            // The unscoped click notification describes the settled position.
            if (Math.Abs(Mathf.DeltaAngle(angle.leftRight, target.leftRight)) > .001f ||
                Math.Abs(angle.upDown - target.upDown) > .001f) return;
            pendingReadout = false;
            showAfter = Time.unscaledTime + .25f;
            string label = $"Traverse {angle.leftRight:0.00}°     Elevation {-angle.upDown:0.00}°";
            if (Plugin.TerrainRange) label += "     " + RangeLabel();
            else
            {
                int estimate = GameRangeMetres();
                if (estimate > 0) label += $"     Range ~{estimate} m";
            }
            Plugin.Notify(label);
        }

        internal static bool InFlight => flight && RoundCamera.Active;
        internal static bool SightLatched(PlayerController pc, TurretGun station) =>
            keyboard && sight && controller == pc && gun == station;
        internal static bool Scoped => (keyboard ? accepting && sight : Plugin.TerrainRange && ScopeRange != null) &&
            !RoundCamera.Active &&
            !MiniMapGUI.MiniMapOpened && !Plugin.Paused && controller &&
            controller == PlayerController.currentController && controller.IsAiming && gun;

        private static TurretGun SightGun(Turret station)
        {
            if (!station || !Plugin.InBattle || Plugin.Paused || RoundCamera.Active ||
                !Application.isFocused || ArtillerySettings.Capturing ||
                PlayerGUI.IsChatOpen || ResourcesManager.UsingTextBoxGUI()) return null;
            // M covers only half the screen. Keep the sight behind the map
            // aligned without re-enabling the range HUD, fire or steering.
            bool onMap = MiniMapGUI.MiniMapOpened;
            if (onMap)
            {
                var map = MiniMapGUI.Instance;
                if (!map || map.mode != MiniMapGUI.MiniMapMode.Normal || map.overrideViewRect ||
                    MiniMapGUI.MiniMapOpenWithServerList) return null;
            }
            var pc = PlayerController.currentController;
            if (!pc || !pc.IsAiming) return null;
            var player = Soldier.CurrentControlledSoldierOrNull();
            if (!player || !player.IsAlive || player.HasSurrended()) return null;
            var seat = player.GetCurrentVehicleSeat();
            if (seat == null || seat.unitSet != player || seat.connectedTurret != station) return null;
            if (Plugin.KeyboardAim)
                return keyboard && sight && (onMap || accepting) && controller == pc &&
                    station == gun && player == operatorUnit && seat.GetSeatVehicle() == vehicle ? gun : null;

            // In mouse mode only indirect mortars aim independently of the
            // camera. Changing a direct-fire view would steer the weapon too.
            var mount = seat.GetSeatVehicle();
            if (!mount || !RoundCamera.IsMortarId(mount.name_id)) return null;
            var mortar = station.TryCast<TurretGun>();
            return Eligible(mortar, mount) && mortar.IsUpIndirectFire() ? mortar : null;
        }

        private static bool HasBearing(Vector3 v) =>
            float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z) &&
            v.x * v.x + v.z * v.z > .000001f;

        // An elevated emplacement can look entirely above a valley at zero
        // pitch. Frame the distant terrain once on entry. Never feed this
        // into turret rotation, the range estimate or the target marker.
        private static float InitialDepression(Vector3 eye, Vector3 bearing)
        {
            const float distance = 1000f;
            if (!float.IsFinite(eye.x) || !float.IsFinite(eye.y) || !float.IsFinite(eye.z))
                return 0f;
            try
            {
                float ground = ResourcesManager.GetTerrainHeight(eye, true);
                if (!float.IsFinite(ground) || Math.Abs(ground - eye.y) > 20f) return 0f;
                var far = eye;
                far.x += bearing.x * distance;
                far.z += bearing.z * distance;
                float valley = ResourcesManager.GetTerrainHeight(far, true);
                float drop = ground - valley;
                if (!float.IsFinite(drop) || drop <= 35f || drop > 1000f) return 0f;
                return Math.Min(14f, MathF.Atan2(drop, distance) * Mathf.Rad2Deg);
            }
            catch (Exception e) { Plugin.Report("Sight terrain", e); return 0f; }
        }

        internal static void AnchorSight(Turret station, ref Vector3 position, ref Quaternion rotation)
        {
            var weapon = SightGun(station);
            if (!weapon) return;
            if (sightPivot && station == gun && Plugin.KeyboardAim)
                position = sightPivot.TransformPoint(sightOffset);

            // Sample the selected muzzle after mechanical slew, in the same
            // world frame as the camera. The requested angle may still be far
            // ahead of the tube, and a seat can start with a yaw offset.
            var muzzle = ReferenceMuzzle(weapon, vehicle);
            if (!muzzle) return;
            var heading = muzzle.forward;
            // ER2 slews the two axes independently. The small correction can
            // finish a few frames before the pitch. Show the accepted bearing
            // during that interval only, and yield immediately to a new turn.
            if (settlingRack is Vector2 goal && weapon == gun && Plugin.KeyboardAim)
            {
                var target = weapon.GetLookTargetRotation();
                var actual = weapon.GetLookRotation();
                if (target == null || actual == null || !weapon.yAxis ||
                    target.leftRight != goal.x || target.upDown != goal.y ||
                    (actual.leftRight == goal.x && actual.upDown == goal.y))
                    settlingRack = null;
                else
                    heading = RackDirection(heading, weapon.yAxis.transform.rotation,
                        goal.x - actual.leftRight, goal.y - actual.upDown);
            }
            if (!HasBearing(heading))
            {
                // At the vertical pole the tube has no reliable horizontal
                // bearing. Use only a separate, valid traverse pivot.
                if (!float.IsFinite(heading.x) || !float.IsFinite(heading.y) ||
                    !float.IsFinite(heading.z) || Math.Abs(heading.y) < .999f || !weapon.yAxis) return;
                var baseAxis = weapon.yAxis.transform;
                if (!baseAxis || (weapon.xAxis && baseAxis.IsChildOf(weapon.xAxis.transform))) return;
                heading = baseAxis.forward;
                if (!HasBearing(heading)) return;
            }

            // Never carry the third-person camera's tilt into this sight.
            // A gun taken over from an AI can start looking at the ground
            // or sky. Elevation belongs to the barrel and range display.
            // SightGun leaves native mouse-steered direct fire alone.
            float barrelYaw = MathF.Atan2(heading.x, heading.z) * Mathf.Rad2Deg;
            var level = Quaternion.AngleAxis(barrelYaw, Vector3.up);
            if (loggedSight != station || loggedKeyboardMode != Plugin.KeyboardAim)
            {
                var look = rotation * Vector3.forward;
                float pitch = MathF.Atan2(look.y, MathF.Sqrt(look.x * look.x + look.z * look.z)) * Mathf.Rad2Deg;
                loggedSight = station;
                loggedKeyboardMode = Plugin.KeyboardAim;
                // Offshore turrets can be beyond ER2's terrain. Do not
                // pitch the view toward an arbitrary point on the seabed.
                sightDepression = vehicle && WeaponSupport.IsNaval(vehicle.name_id) && WeaponSupport.IsSalvo(vehicle.name_id)
                    ? 0f : InitialDepression(position, level * Vector3.forward);
                Plugin.Info($"Sight aligned (keyboard={loggedKeyboardMode}): bearing {barrelYaw:F2}, pitch {pitch:F2} to {-sightDepression:F2}, eye height {position.y:F2}.");
            }
            rotation = sightDepression > 0f
                ? level * Quaternion.AngleAxis(sightDepression, new Vector3(1f, 0f, 0f))
                : level;
        }

        internal static bool HoldsHandMortar => InFlight && handMortar;
        internal static bool HoldsDial(KneeMortar mortar) => InFlight && handMortar == mortar;
        // Opening the native map suspends keyboard sampling, but must not
        // briefly hand the barrel to ER2's mouse aim. Its camera can be at
        // a completely different angle after ADS or a shell flight.
        private static bool KeepKeyboardAim => keyboard && (accepting ||
            ((MiniMapGUI.MiniMapOpened || wasOnMap) && Plugin.InBattle && !Plugin.Paused &&
             Plugin.KeyboardAim && controller && controller == PlayerController.currentController &&
             operatorUnit && operatorUnit.IsAlive && operatorUnit == Soldier.CurrentControlledSoldierOrNull() &&
             operatorUnit.GetCurrentVehicleSeat()?.connectedTurret == gun));
        internal static bool HoldsSight(PlayerController pc) =>
            (InFlight || KeepKeyboardAim) && controller == pc;
        // Suspend input while the menu owns the controls, but never let its
        // cursor drive the barrel. Native updates can run before our Update on
        // both edges, so check the live and last sampled pause states.
        private static bool HoldsKeyboardGun
        {
            get
            {
                if (!keyboard) return false;
                if (!pauseHold && !Plugin.Paused && !Pause.IsPaused()) return KeepKeyboardAim;
                return Plugin.InBattle && Plugin.KeyboardAim && SameOperator(operatorUnit, controller, gun) &&
                    vehicle && operatorUnit.GetCurrentVehicleSeat().GetSeatVehicle() == vehicle &&
                    Eligible(gun, vehicle);
            }
        }
        internal static bool HoldsTurret(Turret station) =>
            !issuing && ((gun == station && (InFlight || HoldsKeyboardGun)) ||
                (returningGun && returningGun == station && Time.frameCount - returnFrame <= 1 &&
                 SameOperator(returningPlayer, returningController, returningGun)));
        internal static bool HoldsVehicle(Vehicle mount) =>
            (InFlight || KeepKeyboardAim) && vehicle == mount;

        // ER2 computes the look delta in both vehicle views, including the
        // player's sensitivity and inversion. ManualRotate and RotateToward
        // are guarded separately, so this mouse movement only turns the view.
        internal static void Rotation(PlayerController pc, ref Vector2 result)
        {
            if (alignThirdPerson) AlignView(pc, ref result);
            if (!HoldsSight(pc)) return;
            if (InFlight || RoundCamera.Active || MiniMapGUI.MiniMapOpened)
                result = Vector2.zero;
            else if (!accepting || sight || pc.IsAiming)
                result = cameraStep;
            else
                result += cameraStep;
            cameraStep = Vector2.zero;
        }

        // Return true to pass a query to ER2. Keep the normal firing path:
        // the game decides when the gun is loaded and a projectile is created.
        internal static bool Action(GameInput action, bool down, ref bool result)
        {
            if (!InFlight && !(keyboard && accepting)) return true;
            if (action == GameInput.Fire)
            {
                if (!keyboard || !accepting || !Application.isFocused || PlayerGUI.IsChatOpen ||
                    ResourcesManager.UsingTextBoxGUI() || MiniMapGUI.MiniMapOpened) return true;
                bool primary = down ? Bindings.Down(BindAction.Fire) : Bindings.Held(BindAction.Fire);
                bool alternate = down ? Bindings.Down(BindAction.AlternateFire) : Bindings.Held(BindAction.AlternateFire);
                if (primary || alternate) { result = true; return false; }
                // A custom primary replaces (rather than adds to) the old
                // keyboard binding. Leave native controller input available.
                if (Bindings.Custom(BindAction.Fire) && Gamepad.current?.rightTrigger.isPressed != true)
                { result = false; return false; }
                return true;
            }
            if (action == GameInput.Aim)
            {
                result = down ? controller && controller.IsAiming != sight : sight;
                return false;
            }
            if (action == GameInput.LookAroundInVehicle || action == GameInput.ZeroingUp ||
                action == GameInput.ZeroingDown || (keyboard && action == GameInput.Jump))
            { result = false; return false; }
            // Movement bindings steer the gun in an SPG gunner seat. Never
            // forward the same press to the hull, even in drive-from-any-seat.
            if (action is GameInput.MoveForward or GameInput.MoveBack or GameInput.MoveLeft or
                GameInput.MoveRight or GameInput.ControlVehicleFromAnySeat)
            { result = false; return false; }
            if (!InFlight) return true;
            switch (action)
            {
                case GameInput.ChangeSeatLeft: case GameInput.ChangeSeatRight:
                case GameInput.ChangeWeaponUp: case GameInput.ChangeWeaponDown:
                case GameInput.SwitchFireMode: case GameInput.SwitchWeapon:
                case GameInput.SwitchMeleeWeapon:
                case GameInput.ChangeCameraView: case GameInput.Reload:
                    result = false;
                    return false;
                default: return true;
            }
        }
    }
}
