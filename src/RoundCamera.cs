using System;
using System.Collections.Generic;
using Corvostudio.Weapons;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using CameraEvent = Il2CppSystem.Action<UnityEngine.Rendering.ScriptableRenderContext, UnityEngine.Camera>;

namespace ER2Artillery
{
    // A confirmed hit is useful even when the player never enters the flight
    // view. Keep only launch identities and positions, never pooled bullets.
    internal static class ImpactHistory
    {
        internal sealed class Group
        {
            internal readonly long Order;
            internal readonly Vector3 Origin;
            internal readonly int Salvo;
            internal readonly List<Vector3> Hits;
            internal Vector3 Center { get; private set; }
            internal float Radius { get; private set; }

            internal Group(long order, Vector3 origin, int salvo)
            {
                Order = order;
                Origin = origin;
                Salvo = salvo;
                Hits = new List<Vector3>(salvo == 0 ? 1 : 16);
            }

            internal void Add(Vector3 p)
            {
                Hits.Add(p);
                Center += (p - Center) / Hits.Count;
                // Measure the footprint only on a hit, never in the render loop.
                float r2 = 0;
                for (int i = 0; i < Hits.Count; ++i)
                    r2 = Math.Max(r2, (Hits[i] - Center).sqrMagnitude);
                Radius = MathF.Sqrt(r2);
            }
        }

        private static Group visible, latest;
        private static long order;
        private static Soldier member;
        private static IntPtr seatId, gunId, slotId;
        private static readonly Dictionary<IntPtr, (float time, Group group)> pending = new();
        private static readonly Dictionary<IntPtr, Group> carried = new();

        internal static int Count => visible?.Hits.Count ?? 0;
        internal static Vector3 Point(int index) => visible.Hits[index];
        internal static Vector3 Center => visible?.Center ?? default;
        internal static Vector3 Origin => visible?.Origin ?? default;
        internal static bool IsSalvo => visible != null && visible.Salvo != 0;

        internal static void Reset()
        {
            member = null;
            seatId = gunId = slotId = IntPtr.Zero;
            latest = visible = null;
            pending.Clear();
            carried.Clear();
        }

        // Changes of player, gun or weapon must invalidate pending shots too.
        // Temporary loss of loaded ammo during a reload is not a weapon change.
        private static bool SameStation(Soldier user, Seats seat, TurretGun gun)
        {
            if (member != user || seatId != (seat?.Pointer ?? IntPtr.Zero)) return false;
            if (seat == null) return user.GetHeldGun(0)?.TryCast<KneeMortar>()?.Pointer == gunId;
            return seat.unitSet == user && gun && gun.Pointer == gunId &&
                (gun.selectedWeapon == null || gun.selectedWeapon.Pointer == slotId);
        }

        internal static void Tick()
        {
            if (member is null) return;
            if (!Plugin.InBattle || !RoundCamera.IsLocal(member)) { Reset(); return; }
            var seat = member.GetCurrentVehicleSeat();
            if (!SameStation(member, seat, seat?.connectedTurret?.TryCast<TurretGun>())) Reset();
        }

        private static Group Begin(Soldier user, Seats seat, TurretGun gun, Vector3 origin, int salvo)
        {
            if (!SameStation(user, seat, gun)) Reset();
            member = user;
            seatId = seat?.Pointer ?? IntPtr.Zero;
            gunId = gun ? gun.Pointer : user.GetHeldGun(0)?.Pointer ?? IntPtr.Zero;
            slotId = gun?.selectedWeapon?.Pointer ?? IntPtr.Zero;
            latest = new Group(++order, origin, salvo);
            return latest;
        }

        internal static Group Launch(BulletInstance bullet, Soldier user, Seats seat, TurretGun gun,
            int salvo, bool lead)
        {
            if (pending.TryGetValue(bullet.Pointer, out var old) && old.time == bullet.shootTime) return null;
            Group group;
            if (lead) group = Begin(user, seat, gun, bullet.startPosition, salvo);
            else
            {
                if (latest == null || salvo == 0 || latest.Salvo != salvo || !SameStation(user, seat, gun))
                    return null;
                group = latest;
            }
            // Missed engine callbacks (e.g. at sea) cannot grow the tables
            // indefinitely. Evict the oldest launch, leaving live salvos intact.
            if (pending.Count >= 128)
            {
                IntPtr key = IntPtr.Zero;
                long first = long.MaxValue;
                foreach (var item in pending)
                    if (item.Value.group.Order < first) { first = item.Value.group.Order; key = item.Key; }
                pending.Remove(key);
            }
            pending[bullet.Pointer] = (bullet.shootTime, group);
            return group;
        }

        internal static Group LaunchMortar(ItemGrenade grenade, Soldier user, Vector3 origin)
        {
            if (carried.ContainsKey(grenade.Pointer)) return null;
            if (carried.Count >= 16)
            {
                using var keys = carried.Keys.GetEnumerator();
                if (keys.MoveNext()) carried.Remove(keys.Current);
            }
            return carried[grenade.Pointer] = Begin(user, null, null, origin, 0);
        }

        private static Group Confirm(Group group, Vector3 p)
        {
            Tick();
            if (member is null || (visible != null && group.Order < visible.Order)) return null;
            group.Add(p);
            visible = group;
            return group;
        }

        internal static Group Hit(BulletInstance shot, Vector3 p)
        {
            if (pending.Count == 0 || !pending.TryGetValue(shot.Pointer, out var tracked) ||
                tracked.time != shot.shootTime || shot.shooter != member) return null;
            pending.Remove(shot.Pointer);
            return Confirm(tracked.group, p);
        }

        internal static Group Collision(ItemGrenade grenade)
        {
            if (carried.Count == 0 || grenade.activator != member ||
                !carried.Remove(grenade.Pointer, out var group)) return null;
            var position = grenade.transform.position;
            return RoundCamera.Finite(position) ? Confirm(group, position) : null;
        }
    }

    // One local, presentation-only view. Never write to the projectile, shooter,
    // simulation clock, health, ammunition or the game's cinematic controller.
    internal sealed class RoundCamera
    {
        // Vehicle database keys observed in shipped 2.1.2 missions and Conquest.
        // Exact membership is intentional. AA, AT, dual-purpose, unknown modded
        // weapons and tanks cannot qualify by their projectile size or trajectory.
        private static readonly HashSet<string> Artillery = new(StringComparer.OrdinalIgnoreCase)
        {
            "Ger 105 Gun", "M101A1 105mm", "QF 25-Pounder", "QF 25-Pounder LW",
            "Type92 10cm", "M1A1 75mm", "Type38_75mm", "Type92 BG", "I5cm Sig33",
            "15mm GPF"
        };
        private static readonly HashSet<string> SelfPropelled = new(StringComparer.OrdinalIgnoreCase)
        {
            "M7 Priest", "Wespe", "Zrinyi II", "Zrinyi II Skirts",
            "ISU-152", "ISU-152 DSHK", "Sturmpanzer I Bison"
        };
        private static readonly HashSet<string> Mortars = new(StringComparer.OrdinalIgnoreCase)
        {
            "Mortar GER", "Mortar USA", "Mortar JAP", "SpigotMortar"
        };
        internal static bool IsSpgId(string id) => id != null && SelfPropelled.Contains(id.Trim());
        internal static bool IsArtilleryId(string id) => id != null && (Artillery.Contains(id.Trim()) || IsSpgId(id));
        internal static bool IsMortarId(string id) => id != null && Mortars.Contains(id.Trim());

        private const float ObserveSeconds = SalvoObserveSeconds - 1f;
        private const float SalvoObserveSeconds = 4f, MaxHoldSeconds = 30f;
        private static RoundCamera instance;
        internal static bool Active => instance?.tracking == true;
        internal static Camera ListeningLens => Active ? instance.view.ListeningLens : null;
        internal static Canvas FlightCanvas => Active ? instance.view.Overlay : null;
        internal static bool Following(Soldier user, Seats seat) =>
            Active && user && instance.shooter == user && instance.firingSeat?.Pointer == seat?.Pointer;
        private bool tracking, impacted, poseReady, reportedError, launchSound, navalSalvo;
        private Soldier shooter;
        private Seats firingSeat;
        private BulletInstance shell;
        private ItemGrenade bomb;
        private Rigidbody body;
        private readonly List<(Rigidbody body, int frame, Vector3 origin, bool follow)> pendingMortars = new();
        private const int OwnerWaitFrames = 2;
        private int expiredFrame;
        private float born, lastMove, returnAt, shotTime;
        private float observeFor, impactAt, firingSpan;
        private ImpactHistory.Group flightGroup;
        private Vector3 point, viewPosition, soundVelocity;
        private float soundSampleTime;
        private FlightMotion motion;
        private Quaternion viewRotation;
        private Camera camera;
        private readonly FlightView view = new();
        private CameraEvent beforeRender, afterRender;
        private TracerBehaviour expectedTracer, drawnTracer;
        private float poolTime, drawTick;
        private Vector3 originalPosition, tracerFocus;
        private int attachedFrame;
        private bool listening, renderSeen, reportedTracer;

        internal bool Install(Harmony harmony)
        {
            instance = this;
            bool Hook(Type type, string method, string callback, bool prefix = false)
            {
                try
                {
                    var target = AccessTools.Method(type, method);
                    if (target == null) throw new MissingMethodException(type.Name, method);
                    var h = new HarmonyMethod(AccessTools.Method(typeof(RoundCamera), callback));
                    harmony.Patch(target, prefix: prefix ? h : null, postfix: prefix ? null : h);
                    return true;
                }
                catch (Exception ex)
                {
                    Plugin.Warn($"Round camera: {type.Name}.{method} unavailable. {ex.Message}");
                    return false;
                }
            }
            bool shells = Hook(typeof(ProjectilesManager), "OnNewBulletCreated", nameof(BulletCreated));
            bool hits = Hook(typeof(BulletInstance), "OnHit", nameof(BulletHit), true);
            // A carried knee mortar launches an ItemGrenade with a physical body.
            // This exclusive callback prevents ordinary hand grenades from qualifying.
            bool carried = Hook(typeof(KneeMortar), "NoseForward", nameof(MortarLaunched));
            bool collisions = Hook(typeof(ItemGrenade), "OnCollisionEnter", nameof(MortarCollision), true);
            ImpactAudio.Install(harmony);
            Plugin.Info($"Round camera hooks: shells={shells}, hits={hits}, knee mortar={carried}, collisions={collisions}. Independent flight view.");
            return shells && hits && carried && collisions;
        }

        private static bool CanObserve => instance != null && Plugin.InBattle && !Plugin.Paused &&
            (Plugin.FollowEnabled || (Plugin.MapMarkerEnabled &&
                (Plugin.ImpactMarkers || Plugin.CursorCorrection || Plugin.DirectionalCorrection)));
        internal static bool IsLocal(Soldier unit) => unit && unit == Soldier.CurrentControlledSoldierOrNull()
            && unit.IsAlive && !unit.HasSurrended();

        private static void BulletCreated(BulletInstance __0)
        {
            try
            {
                if (!CanObserve || __0 == null || !__0.canDamage) return;
                var user = __0.shooter;
                if (!IsLocal(user)) return;
                var seat = user.GetCurrentVehicleSeat();
                var data = __0.bulletData;
                if (!WeaponSupport.IsShell(data)) return;
                TurretGun station = null;
                string id;
                if (seat == null)
                {
                    // Some carried ammunition can use the normal bullet path.
                    if (!__0.isMortar || !user.GetHeldGun(0)?.TryCast<KneeMortar>()) return;
                    id = "Knee mortar";
                }
                else
                {
                    station = seat.connectedTurret?.TryCast<TurretGun>();
                    if (!station || seat.unitSet != user) return;
                    var vehicle = seat.GetSeatVehicle();
                    if (!vehicle) return;
                    id = vehicle.name_id;
                    if (!WeaponSupport.IsLocalRound(id, station, data)) return;
                }
                // A reloaded gun can fire before the previous shell lands. Only
                // a new launch can take over, never a repeated/older callback.
                float time = __0.shootTime;
                if (!float.IsFinite(time) || !Finite(__0.startPosition) ||
                    (instance.shell != null && time < instance.shotTime)) return;
                bool lead = true;
                int salvo = 0;
                if (station && WeaponSupport.IsSalvo(id))
                {
                    if (!FireGuard.TakeTube(station, user, out lead)) return;
                    salvo = FireGuard.SalvoSequence;
                }
                if (lead && instance.shell != null && time == instance.shotTime &&
                    (salvo == 0 || __0.Pointer == instance.shell.Pointer)) return;
                var group = ImpactHistory.Launch(__0, user, seat, station, salvo, lead);
                if (group == null || !Plugin.FollowEnabled) return;
                if (!lead)
                {
                    if (Following(user, seat) && instance.flightGroup == group)
                        instance.RegisterTrailingRound(time);
                    return;
                }
                if (!instance.Start(user, seat, __0.startPosition, __0.startVelocity, id, group)) return;
                instance.pendingMortars.Clear();
                instance.shell = __0;
                instance.shotTime = time;
            }
            catch (Exception e) { instance?.Fault(e); }
        }

        private static void BulletHit(BulletInstance __instance, RaycastHit __3)
        {
            try
            {
                if (!Plugin.InBattle || __instance == null || !Finite(__3.point)) return;
                var group = ImpactHistory.Hit(__instance, __3.point);
                if (group == null || !Active || group != instance.flightGroup || instance.shell == null) return;
                ImpactAudio.Confirm(__3.point);
                if (!instance.impacted && instance.shell.Pointer == __instance.Pointer &&
                    instance.shotTime == __instance.shootTime)
                    instance.Impact(__3.point);
                else if (instance.impacted) instance.ExtendHold(Time.time);
            }
            catch (Exception e) { instance?.Fault(e); }
        }

        private static void MortarLaunched(Rigidbody __0)
        {
            try
            {
                if (!CanObserve || !__0 || __0 == instance.body) return;
                // The launch coroutine may orient the round immediately before
                // assigning its owner. An AI launch must not overwrite our retry.
                var pending = instance.pendingMortars;
                for (int i = 0; i < pending.Count; i++)
                    if (pending[i].body == __0) return;
                pending.Add((__0, Time.frameCount, __0.position, Plugin.FollowEnabled));
                instance.TryPendingMortar();
            }
            catch (Exception e) { instance?.Fault(e); }
        }

        private void TryPendingMortar()
        {
            if (!CanObserve) { pendingMortars.Clear(); return; }
            for (int i = pendingMortars.Count - 1; i >= 0; i--)
            {
                var (rb, frame, origin, follow) = pendingMortars[i];
                if (!rb || Time.frameCount - frame > OwnerWaitFrames)
                { pendingMortars.RemoveAt(i); continue; }
                var grenade = rb.GetComponent<ItemGrenade>() ?? rb.GetComponentInParent<ItemGrenade>();
                if (!grenade || !grenade.activator) continue;
                pendingMortars.RemoveAt(i);
                var user = grenade.activator;
                if (grenade.exploded || !IsLocal(user) || user.GetCurrentVehicleSeat() != null ||
                    !user.GetHeldGun(0)?.TryCast<KneeMortar>() || !Finite(origin)) continue;
                var group = ImpactHistory.LaunchMortar(grenade, user, origin);
                if (group == null || !follow || !Plugin.FollowEnabled ||
                    !Start(user, null, rb.position, rb.velocity, "Knee mortar", group)) continue;
                body = rb;
                bomb = grenade;
                // Discard only older launches. A newer one may still need its owner.
                pendingMortars.RemoveRange(0, i);
                return;
            }
        }

        private static void MortarCollision(ItemGrenade __instance)
        {
            try
            {
                if (!Plugin.InBattle || !__instance) return;
                var group = ImpactHistory.Collision(__instance);
                if (group != null && Active && group == instance.flightGroup &&
                    !instance.impacted && instance.bomb && instance.bomb == __instance)
                {
                    ImpactAudio.Confirm(__instance.transform.position);
                    instance.Impact(__instance.transform.position);
                }
            }
            catch (Exception e) { instance?.Fault(e); }
        }

        private bool Start(Soldier unit, Seats seat, Vector3 origin, Vector3 velocity, string source,
            ImpactHistory.Group group)
        {
            var sourceCamera = ResourcesManager.mainCamera;
            if (!sourceCamera || !Finite(origin) || !Finite(velocity)) return false;
            // Replace the tracked projectile in place. The live camera and
            // texture remain on screen even during the old impact hold.
            bool switching = tracking;
            ImpactAudio.Reset();
            view.StopFlight();
            launchSound = true;
            // A single coastal cannon must not sound like a three-gun turret.
            bool salvo = WeaponSupport.IsSalvo(source);
            navalSalvo = salvo && WeaponSupport.IsNaval(source);
            RestoreTracer();
            shell = null;
            body = null;
            bomb = null;
            impacted = false;
            returnAt = 0f;
            observeFor = salvo ? SalvoObserveSeconds : ObserveSeconds;
            flightGroup = group;
            float observationDistance = !Plugin.PostImpactZoom ? 0f :
                WeaponSupport.IsRocket(source) ? 22f : WeaponSupport.IsNaval(source) ? 20f :
                IsMortarId(source) || source == "Knee mortar" ? 13f : 16f;
            firingSpan = 0f;
            shooter = unit;
            firingSeat = seat;
            camera = sourceCamera;
            point = origin;
            soundVelocity = velocity;
            soundSampleTime = float.NaN;
            born = lastMove = Time.time;
            var direction = velocity.sqrMagnitude > .01f ? velocity.normalized : camera.transform.forward;
            motion = new FlightMotion(origin, direction, camera.transform.right, born,
                observationDistance, salvo);
            tracking = true;
            Plugin.Info((switching ? "Switched to new local round: " : "Following local round: ") + source);
            return true;
        }

        internal static bool Finite(Vector3 v) =>
            float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

        private void RegisterTrailingRound(float launched)
        {
            // Estimate the final arrival from the measured launch spacing.
            // This also covers missed hit callbacks, including shots at sea.
            firingSpan = Math.Max(firingSpan, launched - shotTime);
            if (impacted) ExtendHold(impactAt + firingSpan);
        }

        private void ExtendHold(float arrival)
        {
            returnAt = Math.Min(impactAt + MaxHoldSeconds, Math.Max(returnAt, arrival + observeFor));
        }

        private void Impact(Vector3 position)
        {
            view.StopFlight();
            RestoreTracer();
            if (Finite(position)) point = position;
            impacted = true;
            motion.Hit(point, Time.time);
            expiredFrame = -1;
            impactAt = Time.time;
            ExtendHold(impactAt + firingSpan);
            Plugin.Info($"Round camera impact after {Time.time - born:F2}s at {point.x:F1}, {point.y:F1}, {point.z:F1}");
        }

        private void Sample()
        {
            Vector3 position, velocity;
            float sampleTime;
            if (shell != null)
            {
                // The game's projectile list contains data objects, not scene transforms.
                if (shell.shooter != shooter || shell.shootTime != shotTime) { Reset(); return; }
                position = shell.GetCurrentPosition();
                velocity = shell.curVelocity;
                // ProcessFrame supplies the endpoint of the upcoming segment.
                // curVelocity has launch-speed magnitude, even at the apex.
                sampleTime = shell.nextUpdate;
                if (!float.IsFinite(sampleTime) || sampleTime <= 0f) sampleTime = Time.fixedTime;
            }
            else
            {
                if (!body || !bomb || bomb.exploded || !body.gameObject.activeInHierarchy)
                { Impact(point); return; }
                if (bomb.activator != shooter) { Reset(); return; }
                position = body.position;
                velocity = body.velocity;
                sampleTime = Time.fixedTime;
            }
            if (!Finite(position) || !Finite(velocity)) { Reset(); return; }
            if ((position - point).sqrMagnitude > .000001f)
            {
                // ER2 normalizes curVelocity to the muzzle speed. Use the
                // measured motion between distinct physics samples instead.
                float dt = sampleTime - soundSampleTime;
                soundVelocity = shell != null && dt > .0001f && dt < .5f
                    ? (position - point) / dt : velocity;
                soundSampleTime = sampleTime;
                lastMove = Time.time;
                point = position;
                motion.Push(position, velocity, sampleTime, shell != null);
            }
            // A lost hit callback cannot leave a player stuck. No fixed flight
            // duration applies while the actual round is moving.
            if (Time.time - lastMove > 1.5f)
            {
                Plugin.Warn("Round stopped updating. Releasing the view.");
                Reset();
            }
        }

        // Render between confirmed simulation samples. A one-physics-tick
        // buffer covers the gap between nextUpdate and the next FixedUpdate.
        // Keep the preceding segment too, in case the new one arrives early.
        private struct FlightMotion
        {
            private const float ChaseDistance = 5.6f, ImpactDistance = 10f;
            private const float MaxOverviewDistance = 38f, PullSpeed = 14f, PanSpeed = 7f;
            private readonly float baseDistance;
            private readonly bool salvo;
            private readonly struct SamplePoint
            {
                internal readonly Vector3 Position;
                internal readonly float Time, Pitch;
                internal SamplePoint(Vector3 position, float time, float pitch)
                { Position = position; Time = time; Pitch = pitch; }
            }

            private SamplePoint older, previous, current;
            private Vector3 right, targetRight, focus, approachFrom;
            private Vector3 overviewCenter;
            private float framingDistance;
            private float pitch, lastFrame, hitTime, approachTime, approachDuration, arrivalPitch;
            private float extendAfter, previousTilt;
            internal float Clearance { get; private set; }

            // Look slightly down along the trajectory. Keep a level horizon
            // even on near-vertical trajectories with noisy lateral velocity.
            private static float Tilt(Vector3 v) =>
                Math.Clamp(MathF.Atan2(v.y, MathF.Sqrt(v.x * v.x + v.z * v.z)) - .16f, -1.48f, 1.4f);

            internal FlightMotion(Vector3 origin, Vector3 direction, Vector3 cameraRight, float time,
                float observationDistance, bool salvo)
            {
                this = default;
                baseDistance = observationDistance;
                this.salvo = salvo;
                focus = origin;
                lastFrame = time;
                pitch = previousTilt = Tilt(direction);
                current = previous = older = new SamplePoint(origin, time, pitch);
                var side = Vector3.Cross(Vector3.up, direction);
                cameraRight.y = 0f;
                if (side.sqrMagnitude < .0001f) side = cameraRight;
                right = targetRight = side.sqrMagnitude > .000001f ? side.normalized : new Vector3(1, 0, 0);
                Clearance = ChaseDistance;
            }

            internal void Push(Vector3 position, Vector3 velocity, float time, bool segmentVelocity)
            {
                if (time <= current.Time) time = Time.time;
                older = previous;
                previous = current;
                // ER2's bullet velocity describes the chord between samples,
                // so its direction belongs at the midpoint. Align pitch with
                // the endpoint even when the fixed update intervals alternate.
                // Rigidbody velocity is already instantaneous.
                float tilt = velocity.sqrMagnitude > .0001f ? Tilt(velocity) : previous.Pitch;
                float endpoint = tilt, dt = time - previous.Time, span = time - older.Time;
                if (segmentVelocity && dt > 0f && span > dt && Math.Abs(tilt - previousTilt) < .18f)
                    endpoint = Math.Clamp(tilt + (tilt - previousTilt) * dt / span, -1.48f, 1.4f);
                previousTilt = tilt;
                current = new SamplePoint(position, time, endpoint);
                var side = Vector3.Cross(Vector3.up, velocity);
                if (side.sqrMagnitude > .0025f * velocity.sqrMagnitude && Vector3.Dot(side, right) > 0f)
                    targetRight = side.normalized;
            }

            internal void Hit(Vector3 impact, float now)
            {
                hitTime = now;
                overviewCenter = impact;
                framingDistance = ImpactDistance;
                arrivalPitch = pitch;
                approachFrom = focus;
                approachTime = lastFrame;
                // Finish the last short segment at its measured speed. The
                // collision callback can arrive ahead of the rendered shell.
                float travel = (current.Position - previous.Position).sqrMagnitude;
                approachDuration = travel > .000001f ? Math.Clamp((current.Time - previous.Time) *
                    MathF.Sqrt((impact - focus).sqrMagnitude / travel), 0f, .085f) : 0f;
            }

            private static float Ease(float fraction)
            {
                float t = Math.Clamp(fraction, 0f, 1f);
                return t * t * (3f - 2f * t);
            }

            // The lead blast gets a close-up. Later arrivals widen the same
            // move instead of snapping the camera from one rocket to another.
            private void Overview(float age, float closeUp, float dt, ImpactHistory.Group group, ref float distance)
            {
                if (baseDistance <= 0 || age <= closeUp) return;
                const float descentDuration = 1f;
                const float descentStart = ObserveSeconds - descentDuration - .1f;
                float pullDuration = salvo ? 3f : descentStart - closeUp;
                float ease = Ease((age - closeUp) / pullDuration);
                float goal = baseDistance;
                if (group != null && group.Hits.Count > 1)
                {
                    var offset = group.Center - overviewCenter;
                    float error = MathF.Sqrt(offset.sqrMagnitude);
                    if (error > .001f)
                        overviewCenter += offset * Math.Min(1f - MathF.Exp(-1.8f * dt), PanSpeed * dt * ease / error);
                    // Compress wide spreads. The map records outliers even when
                    // fitting them all in the lens would make the blasts tiny.
                    float aspect = Math.Clamp((float)Screen.width / Math.Max(Screen.height, 1), .5f, 1f);
                    float radius = group.Radius / aspect;
                    goal += (MaxOverviewDistance - baseDistance) * (radius / (radius + 18f));
                }
                // Ease into an oblique view. Limit even a late, distant rocket
                // and avoid zooming in and out as the salvo centre changes.
                focus = overviewCenter + Vector3.up * (.55f + .55f * ease);
                pitch += (Math.Clamp(pitch, -1f, -.82f) - pitch) * ease;
                // Lower the eye on an arc about the hit, keeping the blast
                // in frame. Leave the wider salvo view free to follow new hits.
                if (!salvo) pitch += .18f * Ease((age - descentStart) / descentDuration);
                float requested = ImpactDistance + (goal - ImpactDistance) * ease;
                if (requested > framingDistance)
                    framingDistance += Math.Min(PullSpeed * dt,
                        (requested - framingDistance) * (1f - MathF.Exp(-7f * dt)));
                distance = framingDistance;
            }

            internal Vector3 Frame(float now, bool hit, Vector3 impact, ImpactHistory.Group group,
                out Vector3 direction, out float distance)
            {
                float dt = Math.Clamp(now - lastFrame, 0f, .1f);
                lastFrame = now;
                distance = ChaseDistance;
                if (!hit)
                {
                    float t = now - Time.fixedDeltaTime;
                    var a = t < previous.Time ? older : previous;
                    var b = t < previous.Time ? previous : current;
                    float u = b.Time > a.Time ? Math.Clamp((t - a.Time) / (b.Time - a.Time), 0f, 1f) : 1f;
                    focus = a.Position + (b.Position - a.Position) * u;
                    float targetPitch = a.Pitch + (b.Pitch - a.Pitch) * u;
                    float blend = 1f - MathF.Exp(-14f * dt);
                    pitch += Math.Clamp((targetPitch - pitch) * blend, -3f * dt, 3f * dt);
                    right = (right + (targetRight - right) * blend).normalized;
                }
                else
                {
                    float u = approachDuration > 0f ? Math.Clamp((now - approachTime) / approachDuration, 0f, 1f) : 1f;
                    // Allow extra time for an ascending shot that hits overhead.
                    float turn = Math.Clamp(arrivalPitch - .18f, -1.48f, -.42f) - arrivalPitch;
                    float duration = Math.Max(.32f, .5f * Math.Abs(turn));
                    float pull = Ease((now - hitTime) / duration);
                    focus = approachFrom + (impact - approachFrom) * u + Vector3.up * (.55f * pull);
                    pitch = arrivalPitch + turn * pull;
                    distance += (ImpactDistance - ChaseDistance) * pull;
                    Overview(now - hitTime, Math.Max(.5f, duration), dt, group, ref distance);
                }
                direction = Vector3.Cross(right, Vector3.up) * MathF.Cos(pitch) + Vector3.up * MathF.Sin(pitch);
                if (now >= extendAfter) Clearance += (distance - Clearance) * (1f - MathF.Exp(-18f * dt));
                return focus;
            }

            internal void Retract(float distance, float now)
            {
                // Retract immediately, ease back out after a clear interval.
                if (distance > Clearance) return;
                Clearance = distance;
                extendAfter = now + .065f;
            }
        }

        private void FrameShot()
        {
            float now = Time.time;
            var focus = motion.Frame(now, impacted, point, flightGroup,
                out var direction, out float distance);
            tracerFocus = focus;
            int mask = ResourcesManager.tpsCameraMask.value;
            if (Physics.Linecast(focus, focus - direction * distance, out RaycastHit obstruction, mask != 0 ? mask : -5,
                                 QueryTriggerInteraction.Ignore) && obstruction.distance > .2f)
                motion.Retract(obstruction.distance - .14f, now);
            viewPosition = focus - direction * motion.Clearance;
            if (!Finite(viewPosition) || !Finite(direction)) { Reset(); return; }
            viewRotation = Quaternion.LookRotation(direction, Vector3.up);
            poseReady = true;
        }

        // AlignBulletEffect moves just the pooled visual on FixedUpdate. Match
        // it to the same interpolated point as the camera for this render only.
        // Never move a physics body or write to the game's bullet data.
        private void PrepareTracer()
        {
            expectedTracer = null;
            bool liveShell = !impacted && shell != null;
            var tracer = liveShell ? shell.tracerInstance : null;
            if (!tracer || !tracer.gameObject.activeInHierarchy || !tracer.rendering)
            {
                view.ShowMissingShell(liveShell ? shell.bulletData?.caliber ?? 0f : 0f);
                return;
            }
            view.ShowMissingShell(0f);
            expectedTracer = tracer;
            poolTime = tracer.GetPoolTime();
            if (!listening)
            {
                attachedFrame = Time.frameCount;
                renderSeen = false;
                try
                {
                    beforeRender ??= (Action<ScriptableRenderContext, Camera>)BeforeRender;
                    afterRender ??= (Action<ScriptableRenderContext, Camera>)AfterRender;
                    RenderPipelineManager.endCameraRendering += afterRender;
                    try { RenderPipelineManager.beginCameraRendering += beforeRender; }
                    catch { RenderPipelineManager.endCameraRendering -= afterRender; throw; }
                    listening = true;
                }
                catch (Exception e)
                {
                    Plugin.Warn("Using frame-based tracer alignment: " + e.Message);
                    beforeRender = afterRender = null;
                    listening = true;
                }
            }
            // Some pipelines omit camera events for render textures. In that
            // case bound the visual change to LateUpdate through repaint.
            if (beforeRender == null || (!renderSeen && Time.frameCount - attachedFrame >= 2))
                AlignTracer();
        }

        private void BeforeRender(ScriptableRenderContext _, Camera lens)
        {
            if (!tracking || !poseReady || impacted || shell == null || lens != view.RenderLens) return;
            renderSeen = true;
            AlignTracer();
        }

        private void AfterRender(ScriptableRenderContext _, Camera lens)
        {
            if (lens == view.RenderLens) RestoreTracer();
        }

        private void AlignTracer()
        {
            try
            {
                if (drawnTracer || shell.shootTime != shotTime || shell.shooter != shooter || !IsLocal(shooter) ||
                    shooter.GetCurrentVehicleSeat()?.Pointer != firingSeat?.Pointer) return;
                var tracer = expectedTracer;
                if (!tracer || tracer != shell.tracerInstance || tracer.GetPoolTime() != poolTime ||
                    !tracer.rendering || !tracer.gameObject.activeInHierarchy) return;
                var visual = tracer.transform;
                drawTick = Time.fixedTime;
                originalPosition = visual.position;
                drawnTracer = tracer;
                visual.position = tracerFocus;
                if (!reportedTracer)
                {
                    reportedTracer = true;
                    Plugin.Info("Flight tracer synchronized with " + (renderSeen ? "camera rendering." : "frame rendering."));
                }
            }
            catch (Exception e) { Plugin.Report("Flight tracer", e); }
        }

        private void RestoreTracer()
        {
            var tracer = drawnTracer;
            drawnTracer = null;
            try
            {
                // Never overwrite a later physics tick or a pooled replacement.
                if (tracer && drawTick == Time.fixedTime && shell != null && shell.shootTime == shotTime &&
                    shell.shooter == shooter && shell.tracerInstance == tracer && tracer.rendering &&
                    tracer.GetPoolTime() == poolTime && tracer.gameObject.activeInHierarchy &&
                    (tracer.transform.position - tracerFocus).sqrMagnitude < .000001f)
                    tracer.transform.position = originalPosition;
            }
            catch (Exception e) { Plugin.Report("Flight tracer restore", e); }
        }

        internal void Tick()
        {
            if (Plugin.InBattle && !Plugin.Paused && Plugin.FollowEnabled && Plugin.SpatialAudio)
                FlightClips.Prepare();
            ImpactHistory.Tick();
            RestoreTracer();
            poseReady = false;
        }

        internal void LateTick()
        {
            try
            {
                if (pendingMortars.Count != 0) TryPendingMortar();
                if (!tracking) return;
                if (!Plugin.InBattle || !Plugin.FollowEnabled || Plugin.Paused || !IsLocal(shooter)
                    || !camera || !camera.isActiveAndEnabled || camera != ResourcesManager.mainCamera
                    || shooter.GetCurrentVehicleSeat()?.Pointer != firingSeat?.Pointer)
                { Reset(); return; }
                if (impacted && Time.time >= returnAt)
                {
                    // A new knee mortar can still be awaiting its activator on
                    // the last frame of the old blast. Bound the grace period
                    // even if a succession of AI mortars keeps arriving.
                    if (expiredFrame < 0) expiredFrame = Time.frameCount;
                    if (pendingMortars.Count == 0 || Time.frameCount - expiredFrame >= OwnerWaitFrames)
                    { Reset(); return; }
                }
                if (!impacted) Sample();
                if (!tracking) return;
                FrameShot();
                if (poseReady)
                {
                    view.Present(camera, viewPosition, viewRotation, impacted);
                if (!impacted) view.PlayFlight(soundVelocity, Time.deltaTime, launchSound, navalSalvo);
                    // A display resize can recreate the camera during this
                    // round. Only a new tracked launch gets another pass.
                    launchSound = false;
                    try { PrepareTracer(); }
                    catch (Exception e) { Plugin.Report("Flight tracer preparation", e); }
                }
            }
            catch (Exception e) { Fault(e); }
        }

        internal void Draw()
        {
            if (!tracking || !poseReady) return;
            try { view.Draw(); }
            catch (Exception e) { Fault(e); }
            finally { if (drawnTracer && Event.current.type == EventType.Repaint) RestoreTracer(); }
        }

        private void Fault(Exception e)
        {
            Reset();
            if (reportedError) return;
            reportedError = true;
            Plugin.Warn("Round camera released after an error: " + e);
        }

        internal void Reset()
        {
            ImpactAudio.Reset();
            tracking = impacted = poseReady = false;
            RestoreTracer();
            expectedTracer = null;
            if (listening && beforeRender != null)
            {
                try { RenderPipelineManager.beginCameraRendering -= beforeRender; }
                catch (Exception e) { Plugin.Report("Tracer render start cleanup", e); }
                try { RenderPipelineManager.endCameraRendering -= afterRender; }
                catch (Exception e) { Plugin.Report("Tracer render end cleanup", e); }
            }
            listening = false;
            try { view.Reset(); }
            catch (Exception e) { Plugin.Warn("Camera cleanup: " + e.Message); }
            shell = null;
            flightGroup = null;
            if (!Plugin.InBattle)
            {
                pendingMortars.Clear();
                ImpactHistory.Reset();
                FlightClips.Reset();
                NavalAudio.Reset();
            }
            else
            {
                // B or F8 can arrive between NoseForward and owner assignment.
                for (int i = 0; i < pendingMortars.Count; ++i)
                {
                    var p = pendingMortars[i];
                    pendingMortars[i] = (p.body, p.frame, p.origin, false);
                }
            }
            body = null;
            bomb = null;
            shooter = null;
            firingSeat = null;
            camera = null;
        }
    }
}
