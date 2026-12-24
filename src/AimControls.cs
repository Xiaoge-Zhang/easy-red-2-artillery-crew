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
        private static Vector2 cameraStep;
        private static TurretGun returningGun;
        private static PlayerController returningController;
        private static Soldier returningPlayer;
        private static int returnFrame;
        private static bool alignThirdPerson;
        private static float showAfter;
        private static RepeatKey traverse, elevation;
        private static int lastMetres;
        private static string rangeLabel;
        private static bool adjustingMap, wasOnMap;
        internal static string MapRange { get; private set; }
        internal static string ScopeRange { get; private set; }
        private static Transform sightPivot;
        private static Vector3 sightOffset;
        private static bool checkedPivot;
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
            sightPivot = null;
            checkedPivot = false;
            loggedSight = null;
            sightDepression = 0f;
            showAfter = 0f;
            ClearSteps();
        }

        internal static bool Eligible(TurretGun weapon, Vehicle mount)
        {
            if (!weapon || weapon.isAA || !mount ||
                (!RoundCamera.IsArtilleryId(mount.name_id) && !RoundCamera.IsMortarId(mount.name_id))) return false;
            var round = weapon.BulletData;
            return round != null
                ? round.caliber >= 30f && !round.IsFlak() && !round.IsTimeFuseFlak()
                : weapon.GetCaliber() >= 30f;
        }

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
            bool ready = !Plugin.Paused && !ArtillerySettings.Capturing && Application.isFocused && !MiniMapGUI.MiniMapOpened &&
                         !PlayerGUI.IsChatOpen && !ResourcesManager.UsingTextBoxGUI();
            bool toggle = ready && !RoundCamera.Active && Bindings.Down(BindAction.Mode);
            bool mapAim = MapControls.AimingOnMap && MiniMapGUI.MiniMapOpened;
            // Disabling keyboard aim from Gameplay must release a latched
            // sight just as F7 does, without lowering a held mouse sight.
            if (Plugin.InBattle && keyboard && !Plugin.KeyboardAim && !RoundCamera.Active)
                ReleaseKeyboardSight();
            if (!Plugin.InBattle || (!toggle && !mapAim && !Plugin.KeyboardAim && !RoundCamera.Active))
            { if (operatorUnit is not null) Reset(); return; }

            var player = Soldier.CurrentControlledSoldierOrNull();
            var pc = PlayerController.currentController;
            if (!player || !pc || !player.IsAlive || player.HasSurrended()) { Reset(); return; }
            var seat = player.GetCurrentVehicleSeat();
            var mount = seat?.GetSeatVehicle();
            var station = seat?.connectedTurret?.TryCast<TurretGun>();
            bool following = RoundCamera.Following(player, seat);
            bool canSteer = (toggle || mapAim || Plugin.KeyboardAim) && seat != null &&
                            seat.unitSet == player && Eligible(station, mount);
            if (!following && !canSteer) { Reset(); return; }
            if (toggle && canSteer)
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
            keyboard = Plugin.KeyboardAim && canSteer;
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
            if (adjustingMap && !following && canSteer)
            {
                Steer();
                MapRange = RangeLabel();
                return;
            }
            if (following || !accepting || !keyboard) { ClearSteps(); return; }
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
            var muzzles = returningGun.selectedWeapon?.firePosMulti;
            if (!camera || muzzles == null || muzzles.Length == 0 || !muzzles[0]) return;
            var from = camera.transform.forward;
            var to = muzzles[0].forward;
            if (!HasBearing(from) || !HasBearing(to)) return;
            float pitch = Pitch(to) - Pitch(from) - pc.vehTpsCameraAngleValue - pc.vehTpsCameraAngleDelta;
            float yaw = Mathf.DeltaAngle(MathF.Atan2(from.x, from.z) * Mathf.Rad2Deg,
                                         MathF.Atan2(to.x, to.z) * Mathf.Rad2Deg);
            if (float.IsFinite(pitch)) input += new Vector2(pitch, yaw);
        }

        private static void Steer()
        {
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
            issuing = true;
            try { gun.ManualRotate(right / d, -2f * up / d); }
            finally { issuing = false; }
            var after = gun.GetLookTargetRotation();
            if (after == null) return;
            float dx = Mathf.DeltaAngle(yaw, after.leftRight);
            float dy = after.upDown - pitch;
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

        private static int RangeMetres()
        {
            try
            {
                var weapon = gun.selectedWeapon;
                var muzzles = weapon?.firePosMulti;
                if (muzzles == null || muzzles.Length == 0 || !muzzles[0]) return 0;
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
                    float angle = 90f - Vector3.Angle(muzzles[0].forward, Vector3.up);
                    if (float.IsFinite(speed) && speed > 0f && float.IsFinite(angle) && angle > 0f)
                        range = Corvostudio.Weapons.BulletInstance.EsitimateRange(speed, Math.Min(89f, angle));
                }
                if (float.IsFinite(range) && range >= 1f && range < int.MaxValue)
                    return (int)Math.Round(range);
            }
            catch (Exception e) { Plugin.Report("Gun range display", e); }
            return 0;
        }

        private static string RangeLabel()
        {
            int metres = RangeMetres();
            if (rangeLabel == null || metres != lastMetres)
            {
                lastMetres = metres;
                rangeLabel = metres > 0 ? $"Est. range   {metres} m" : "Est. range   --";
            }
            return rangeLabel;
        }

        internal static bool TryMapImpact(out Vector3 point)
        {
            point = default;
            if (!adjustingMap || !MapControls.AimingOnMap || MapRange == null || lastMetres <= 0 || !gun) return false;
            var muzzles = gun.selectedWeapon?.firePosMulti;
            if (muzzles == null || muzzles.Length == 0 || !muzzles[0]) return false;
            var muzzle = muzzles[0];
            var direction = muzzle.forward;
            float length = MathF.Sqrt(direction.x * direction.x + direction.z * direction.z);
            if (!float.IsFinite(length) || length < .0001f) return false;
            point = muzzle.position;
            point.x += direction.x * lastMetres / length;
            point.z += direction.z * lastMetres / length;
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
            int estimate = RangeMetres();
            if (estimate > 0) label += $"     Range ~{estimate} m";
            Plugin.Notify(label);
        }

        internal static bool InFlight => flight && RoundCamera.Active;
        internal static bool SightLatched(PlayerController pc, TurretGun station) =>
            keyboard && sight && controller == pc && gun == station;
        internal static bool Scoped => keyboard && accepting && sight && !RoundCamera.Active &&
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
            var muzzles = weapon.selectedWeapon?.firePosMulti;
            if (muzzles == null || muzzles.Length == 0 || !muzzles[0]) return;
            var heading = muzzles[0].forward;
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
                sightDepression = InitialDepression(position, level * Vector3.forward);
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
        internal static bool HoldsTurret(Turret station) =>
            !issuing && (((InFlight || KeepKeyboardAim) && gun == station) ||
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
