using System;
using System.Collections.Generic;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed class EntityMirrors
    {
        private struct Candidate
        {
            internal ActorModel Actor;
            internal Transform Transform;
            internal float Distance;
        }

        private sealed class Mirror
        {
            internal GameObject Root;
            internal SlimeHull Hull;
            internal ReplicaResources Visual;
            internal short Species;
            internal readonly MotionTrack Track = new MotionTrack(.075f);
            internal float PulledUntil;
            internal Vector3 PullNozzle;
            internal bool HasPullNozzle;
            internal bool HeldLock;
            private float pullLead;
            private float holdBlend;
            private Vector3 pullVisualOffset;
            internal Vector3 LaunchPos, LaunchVel;
            internal float LaunchStarted, LaunchUntil;
            internal float LaunchCooldownUntil, NoCollideUntil;
            internal uint Sequence;
            internal bool Slime, Bird, Large, PullBlocked;
            internal SlimeSounds Sounds;
            internal byte Expression;
            internal float NextSound;
            internal float LastUpdate;
            internal bool HasUpdate;
            internal DamagePlayerOnTouch Touch;
            internal float Step, Activity, JellyHeight, JellySpeed, LastVertical, FallSpeed;
            internal Vector3 JellyLean;
            internal bool HasRendered;
            internal Vector3 LastPoint;

            private static Vector3 ClampHoldAnchor(Vector3 eye, Vector3 dir, float distance)
            {
                float clear = distance;
                foreach (var hit in Physics.RaycastAll(eye, dir, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    if (hit.transform.GetComponentInParent<ReplicaResources>() != null ||
                        hit.transform.GetComponentInParent<RemoteBody>() != null) continue;
                    var scene = SceneContext.Instance;
                    if (scene != null && scene.Player != null && hit.transform.IsChildOf(scene.Player.transform)) continue;
                    if (hit.transform.GetComponentInParent<Identifiable>() != null) continue;
                    clear = Mathf.Min(clear, Mathf.Max(0.65f, hit.distance - 0.45f));
                }
                return eye + dir * clear;
            }

            internal void Render(float now, float dt, Vector3 listener, Transform cam, long activeHeldId)
            {
                if (Root==null) return;
                Vector3 point;
                Quaternion facing;
                Vector3 velocity;
                // Reduce the interpolation buffer for locally targeted objects (including slimes and largoes).
                // Ease back slower than real time so the playhead never runs backwards.
                bool pulling = now < PulledUntil && !PullBlocked;
                pullLead = Mathf.MoveTowards(pullLead, pulling ? .055f : 0f, .85f * dt);
                Track.Sample(now + pullLead, out point, out facing, out velocity);
                bool isLockedHold = Large && HeldLock && pulling && cam != null && activeHeldId != 0;
                if (now < LaunchUntil && dt > 0f && dt < .1f)
                {
                    float elapsed = now - LaunchStarted;
                    Vector3 predicted = LaunchPos + LaunchVel * elapsed + Physics.gravity * (0.5f * elapsed * elapsed);
                    float handoff = Mathf.Clamp01(elapsed / Mathf.Max(0.05f, LaunchUntil - LaunchStarted));
                    // Blend smoothly from immediate local launch into the authoritative server trajectory.
                    point = Vector3.Lerp(predicted, point, handoff * handoff);
                    pullVisualOffset = Vector3.zero;
                    holdBlend = 0f;
                }
                else if (isLockedHold && dt > 0f && dt < .1f)
                {
                    var kind = (Identifiable.Id)Species;
                    float holdDist = Identifiable.IsLargo(kind) ? 1.85f : (IsCrate(kind) ? 1.65f : 1.45f);
                    Vector3 anchor = ClampHoldAnchor(cam.position, cam.forward, holdDist);
                    float snapDist = (point - anchor).magnitude;
                    if (snapDist <= 3.2f || holdBlend > 0.1f)
                    {
                        holdBlend = Mathf.Lerp(holdBlend, 1f, 1f - Mathf.Exp(-20f * dt));
                        point = Vector3.Lerp(point, anchor, holdBlend);
                        pullVisualOffset = Vector3.zero;
                        if (Slime)
                        {
                            Vector3 lookDir = cam.position - point;
                            lookDir.y *= 0.35f;
                            if (lookDir.sqrMagnitude > 0.01f)
                                facing = Quaternion.Slerp(Root.transform.rotation, Quaternion.LookRotation(lookDir.normalized, Vector3.up), 1f - Mathf.Exp(-16f * dt));
                        }
                    }
                    else
                    {
                        // Still flying in from far away: apply smooth local suction lead.
                        Vector3 toAnchor = anchor - (point + pullVisualOffset);
                        float dist = toAnchor.magnitude;
                        float serverPull = dist > .01f ? Vector3.Dot(velocity, toAnchor / dist) : 0f;
                        if (serverPull < 10f && dist > .5f)
                        {
                            float step = (10f - Mathf.Max(0f, serverPull)) * .65f * dt;
                            pullVisualOffset += (toAnchor / dist) * Mathf.Min(step, dist - .35f);
                            float maxLead = Mathf.Min(1.4f, Mathf.Max(0f, dist - .35f));
                            if (pullVisualOffset.sqrMagnitude > maxLead * maxLead)
                                pullVisualOffset = pullVisualOffset.normalized * maxLead;
                        }
                        else
                        {
                            pullVisualOffset = Vector3.Lerp(pullVisualOffset, Vector3.zero, 1f - Mathf.Exp(-14f * dt));
                        }
                        point += pullVisualOffset;
                    }
                }
                else
                {
                    if (holdBlend > 0.001f)
                    {
                        holdBlend = dt > 0f && dt < .1f ? Mathf.MoveTowards(holdBlend, 0f, 8f * dt) : 0f;
                        if (HasRendered && holdBlend > 0.001f)
                            point = Vector3.Lerp(point, LastPoint, holdBlend * 0.5f);
                    }
                    if (pulling && HasPullNozzle && dt > 0f && dt < .1f)
                    {
                        Vector3 toNozzle = PullNozzle - (point + pullVisualOffset);
                        float dist = toNozzle.magnitude;
                        float serverPull = dist > .01f ? Vector3.Dot(velocity, toNozzle / dist) : 0f;
                        if (serverPull < 8f && dist > .45f)
                        {
                            float step = (8f - Mathf.Max(0f, serverPull)) * .55f * dt;
                            pullVisualOffset += (toNozzle / dist) * Mathf.Min(step, dist - .35f);
                            float maxLead = Mathf.Min(1.1f, Mathf.Max(0f, dist - .35f));
                            if (pullVisualOffset.sqrMagnitude > maxLead * maxLead)
                                pullVisualOffset = pullVisualOffset.normalized * maxLead;
                        }
                        else
                        {
                            pullVisualOffset = Vector3.Lerp(pullVisualOffset, Vector3.zero, 1f - Mathf.Exp(-14f * dt));
                        }
                    }
                    else if (pullVisualOffset.sqrMagnitude > 1e-6f)
                    {
                        pullVisualOffset = dt > 0f && dt < .1f
                            ? Vector3.Lerp(pullVisualOffset, Vector3.zero, 1f - Mathf.Exp(-14f * dt))
                            : Vector3.zero;
                    }
                    point += pullVisualOffset;
                }
                var delta = point - LastPoint;
                bool continuous = HasRendered && delta.sqrMagnitude < 1f && dt > 0f && dt < .1f;
                HasRendered = true;
                LastPoint = point;
                if (Slime)
                {
                    if (continuous && holdBlend < 0.5f) AnimateSlime(now, dt, listener, point, facing, velocity);
                    if (Visual.Rig != null) Visual.Rig.Render(continuous ? dt : 0f);
                    if (!continuous || holdBlend >= 0.5f)
                    {
                        JellyHeight = JellySpeed = FallSpeed = 0f;
                        JellyLean = Vector3.zero;
                        LastVertical = velocity.y;
                        Visual.DeformSlime(Vector3.one, Quaternion.identity);
                    }
                }
                else if (Bird && continuous)
                {
                    float travel = new Vector2(delta.x, delta.z).magnitude;
                    Step = Mathf.Repeat(Step + Mathf.Min(travel * 7.7f, dt * 21f), 2f * Mathf.PI);
                    float ease = 1f - Mathf.Exp(-17f * dt);
                    Activity = Mathf.Lerp(Activity, Mathf.Clamp01(travel / dt) *
                        Mathf.Clamp01(1f - Mathf.Abs(velocity.y) * .55f), ease);
                    if (Visual.BirdAnimator != null && Expression == 0)
                    {
                        bool grounded = Mathf.Abs(velocity.y) < .65f;
                        Visual.BirdAnimator.SetBool("grounded",grounded);
                        Visual.BirdAnimator.SetBool("walk",grounded && Activity > .16f);
                        Visual.BirdAnimator.SetBool("peck",grounded && Activity < .1f && Mathf.Repeat(now + Root.GetInstanceID()%7,5f)<.55f);
                    }
                    point.y += Mathf.Abs(Mathf.Sin(Step)) * Activity * .036f;
                    facing *= Quaternion.Euler(0, 0, Mathf.Sin(Step) * Activity * 5.5f);
                }
                Root.transform.SetPositionAndRotation(point, facing);
                bool suppressCollision = isLockedHold || (Large && pulling) || now < NoCollideUntil;
                if (isLockedHold || (Large && pulling))
                    NoCollideUntil = Mathf.Max(NoCollideUntil, now + .35f);
                if (Hull != null)
                {
                    Hull.Move();
                    if (Hull.Shape != null && Hull.Shape.enabled == suppressCollision)
                        Hull.Shape.enabled = !suppressCollision;
                }
                if (Touch != null && (now - LastUpdate > .8f || suppressCollision)) Touch.SetBlocked(true);
            }

            private void AnimateSlime(float now, float dt, Vector3 listener, Vector3 point,
                Quaternion facing, Vector3 velocity)
            {
                if (velocity.y < -.65f) FallSpeed = Mathf.Max(FallSpeed, -velocity.y);
                else if (FallSpeed > 0f)
                {
                    float impact = FallSpeed;
                    FallSpeed = 0f;
                    if (impact > 1.5f)
                    {
                        JellySpeed = Mathf.Min(JellySpeed, -Mathf.Clamp(impact * 1.6f, 4f, 12f));
                        if (Sounds != null) PlaySound(Sounds.bounceCue, now, listener, point);
                    }
                }
                if (LastVertical < 1.6f && velocity.y >= 1.6f)
                {
                    JellySpeed = Mathf.Max(JellySpeed, 3f);
                    if (Sounds != null)
                        PlaySound(Sounds.jumpCue != null ? Sounds.jumpCue : Sounds.voiceJumpCue, now, listener, point);
                }
                LastVertical = velocity.y;

                float stretch = Mathf.Min(.17f, Mathf.Abs(velocity.y) * .023f);
                int steps = Mathf.CeilToInt(dt * 120f);
                float step = dt / steps;
                for (int i = 0; i < steps; i++)
                {
                    JellySpeed += ((stretch - JellyHeight) * 420f - JellySpeed * 10f) * step;
                    JellyHeight = Mathf.Clamp(JellyHeight + JellySpeed * step, -.30f, .29f);
                }
                Vector3 local = Quaternion.Inverse(facing) * new Vector3(velocity.x, 0f, velocity.z);
                Vector3 lean = Vector3.ClampMagnitude(new Vector3(local.z, 0f, -local.x) * 2f, 12f);
                JellyLean = Vector3.Lerp(JellyLean, lean, 1f - Mathf.Exp(-10f * dt));
                float height = 1f + JellyHeight;
                float width = 1f / Mathf.Sqrt(height);
                Visual.DeformSlime(new Vector3(width, height, width), Quaternion.Euler(JellyLean));
            }

            internal void PlaySound(SECTR_AudioCue cue, float now, Vector3 listener, Vector3 point)
            {
                if (cue == null || Application.isBatchMode || now < NextSound || (point-listener).sqrMagnitude > 400f) return;
                NextSound = now + .22f;
                SECTR_AudioSystem.Play(cue, point, false);
            }
        }

        private static readonly System.Reflection.FieldInfo ActorTransform = AccessTools.Field(typeof(ActorModel), "transform");
        private static readonly System.Reflection.FieldInfo SlimeCues = AccessTools.Field(typeof(SlimeAudio), "slimeSounds");
        private static readonly System.Reflection.FieldInfo DamageAmount = AccessTools.Field(typeof(DamagePlayerOnTouch), "damagePerTouch");
        private static readonly System.Reflection.FieldInfo DamageRepeat = AccessTools.Field(typeof(DamagePlayerOnTouch), "repeatTime");
        private static readonly System.Reflection.FieldInfo DamageBlocked = AccessTools.Field(typeof(DamagePlayerOnTouch), "blocked");
        private readonly Dictionary<Vacuumable, float> harvestRequests = new Dictionary<Vacuumable, float>();
        private readonly List<Vacuumable> expiredHarvests = new List<Vacuumable>();

        // The native garden setup waits for Vacuumable.Pending before ejecting ripe produce.
        internal void ExpireHarvests(float now)
        {
            expiredHarvests.Clear();
            // Pending expires after one Unity frame. Bridge the gaps between
            // validated pulls, but never clear a simultaneous local vacuum.
            foreach (var request in harvestRequests)
            {
                var vac = request.Key;
                if (vac == null || now >= request.Value || !vac.gameObject.activeInHierarchy ||
                    vac.isHeld() || vac.isCaptive() || vac.GetComponent<Rigidbody>() == null || !vac.GetComponent<Rigidbody>().isKinematic)
                    expiredHarvests.Add(vac);
                else vac.Pending = true;
            }
            foreach (var harvest in expiredHarvests) harvestRequests.Remove(harvest);
        }

        private struct VacuumPull
        {
            internal float Expires;
            internal Vector3 Nozzle;
        }

        private readonly Dictionary<Rigidbody, VacuumPull> vacuumPulls = new Dictionary<Rigidbody, VacuumPull>();
        private readonly List<Rigidbody> expiredPulls = new List<Rigidbody>();
        private float lastPullUpdate;

        internal void UpdateVacuumPulls(float now)
        {
            float elapsed = Mathf.Clamp(now - lastPullUpdate, 0f, .05f);
            lastPullUpdate = now;
            expiredPulls.Clear();
            foreach (var request in vacuumPulls)
            {
                Rigidbody body = request.Key;
                if (body == null || !body.gameObject.activeInHierarchy || body.isKinematic ||
                    now >= request.Value.Expires)
                {
                    expiredPulls.Add(body);
                    continue;
                }
                var vacuumable = body.GetComponent<Vacuumable>();
                if (vacuumable == null || !vacuumable.canCapture() || vacuumable.isHeld() || vacuumable.isCaptive())
                {
                    expiredPulls.Add(body);
                    continue;
                }
                SteerTowardNozzle(body, request.Value.Nozzle, elapsed);
            }
            foreach (var body in expiredPulls) vacuumPulls.Remove(body);
        }

        private static void SteerTowardNozzle(Rigidbody body, Vector3 nozzle, float elapsed)
        {
            Vector3 offset = nozzle - body.worldCenterOfMass;
            Vector3 desired = Vector3.ClampMagnitude(offset * 10f, 24f);
            body.velocity = Vector3.MoveTowards(body.velocity, desired, 135f * elapsed);
        }

        private static bool CanHarvest(Transform actor, ActorModel model)
        {
            var crop = actor.GetComponent<ResourceCycle>();
            var produce = model as ProduceModel;
            return crop != null && crop.vacuumableWhenRipe && produce != null && produce.state == ResourceCycle.State.RIPE;
        }

        private static bool CanBePulled(Transform actor, ActorModel model, Vacuumable vacuum, Rigidbody body, RemoteAvatar requester = null)
        {
            if (vacuum == null || body == null || vacuum.isCaptive()) return false;
            bool large = IsHoldableLarge(model.ident) || vacuum.size != Vacuumable.Size.NORMAL;
            if (vacuum.size != Vacuumable.Size.NORMAL && !IsHoldableLarge(model.ident)) return false;
            if (vacuum.isHeld())
            {
                if (!large || requester == null) return false;
                var grip = actor.GetComponent<GuestLargoGrip>();
                return grip != null && grip.IsOwnedBy(requester);
            }
            if (body.isKinematic) return CanHarvest(actor, model);
            return vacuum.enabled && vacuum.canCapture();
        }

        private const float InterestDistanceSquared = 2500f;
        private readonly List<Candidate> nearby = new List<Candidate>();
        private readonly EntityState[] records = new EntityState[EntityFrame.Capacity];
        private readonly Dictionary<Identifiable.Id, GameObject> examples = new Dictionary<Identifiable.Id, GameObject>();
        private readonly Dictionary<long, Mirror> mirrors = new Dictionary<long, Mirror>();
        private readonly Dictionary<ulong, ReplicationWindow> windows = new Dictionary<ulong, ReplicationWindow>();
        private static readonly CaptureGate captures = new CaptureGate();
        internal void Forget(ulong player) { windows.Remove(player); }
        // A reliable pickup can overtake older unreliable snapshots.
        private readonly Dictionary<long,float> captured = new Dictionary<long,float>();
        private readonly List<long> removed = new List<long>();
        private readonly HashSet<GameObject> suppressed=new HashSet<GameObject>();
        private readonly List<GameObject> restore=new List<GameObject>();
        private EntityAssembly assembler = new EntityAssembly();
        private float lastSnapshot;
        private float nextVisibilityRefresh;
        internal bool TestHostScene;
#if SRMP_PAIR_TEST
        internal bool HasActor(long id)
        {
            Mirror actor;
            return mirrors.TryGetValue(id,out actor) && actor.Root!=null && actor.Root.activeInHierarchy;
        }
#endif
        internal bool HasSnapshot { get { return lastSnapshot > 0; } }

        internal static bool IsCrate(Identifiable.Id id)
        {
            return Identifiable.STANDARD_CRATE_CLASS.Contains(id)
                || id == Identifiable.Id.DAILY_EXCHANGE_CRATE
                || id == Identifiable.Id.SPECIAL_EXCHANGE_CRATE
                || id == Identifiable.Id.CRATE_PARTY_01;
        }

        internal static bool IsHoldableLarge(Identifiable.Id id)
        {
            return Identifiable.IsLargo(id) || Identifiable.IsToy(id) || Identifiable.IsTarr(id)
                || IsCrate(id) || id == Identifiable.Id.KOOKADOBA_BALL;
        }

        internal static bool Supports(Identifiable.Id id)
        {
            return Identifiable.IsAnimal(id) || Identifiable.IsSlime(id) || Identifiable.IsPlort(id)
                || Identifiable.IsFood(id) || Identifiable.IsToy(id) || Identifiable.IsCraft(id)
                || IsCrate(id) || id == Identifiable.Id.KOOKADOBA_BALL
                || Identifiable.IsEcho(id) || Identifiable.IsEchoNote(id)
                || Identifiable.IsOrnament(id) || Identifiable.IsFashion(id);
        }

        internal const int PullLimit = 3;
        private readonly float[] pullScores = new float[PullLimit];
        internal long ActiveHeldLarge { get; private set; }
        internal float ActiveHeldUntil { get; private set; }

        internal int FindPullTargets(Ammo ammo, Ray aim, long[] targets)
        {
            int count=0;
            float now=Time.realtimeSinceStartup;
            // Stay locked onto an already-held Largo / Crate / Toy until released or launched.
            if (ActiveHeldLarge != 0)
            {
                Mirror held;
                if (mirrors.TryGetValue(ActiveHeldLarge, out held) && held.Root != null && !held.PullBlocked
                    && held.Large && (held.Root.transform.position - aim.origin).sqrMagnitude < 25f)
                {
                    targets[0] = ActiveHeldLarge;
                    return 1;
                }
                ActiveHeldLarge = 0;
            }
            foreach (var pair in mirrors)
            {
                Mirror mirror = pair.Value;
                if (mirror.Root == null || mirror.PullBlocked || now < mirror.LaunchCooldownUntil) continue;
                var kind = (Identifiable.Id)mirror.Species;
                if (Identifiable.IsLiquid(kind)) continue;
                bool large = mirror.Large;
                var position = mirror.Root.transform.position;
                bool pulling = mirror.PulledUntil > now;
                if (pulling && large && (position-aim.origin).sqrMagnitude < 9f)
                {
                    targets[0]=pair.Key;
                    return 1;
                }
                float score = AimScore(aim,position,pulling,large);
                if (float.IsInfinity(score) || (!large && !ammo.CouldAddToSlot(kind))) continue;
                if (pulling) score *= .7f;
                int index=count;
                while (index>0 && score<pullScores[index-1]) index--;
                if (index>=PullLimit) continue;
                count=Math.Min(count+1,PullLimit);
                for (int j=count-1;j>index;j--)
                {
                    targets[j]=targets[j-1];
                    pullScores[j]=pullScores[j-1];
                }
                targets[index]=pair.Key;
                pullScores[index]=score;
            }
            // If a large holdable (Largo, Crate, Toy, Tarr) is in the cone, allow pulling it cleanly
            // without a stray plort or carrot cancelling it.
            int kept=0;
            long bestLarge = 0;
            for(int j=0;j<count;j++)
            {
                bool large = mirrors[targets[j]].Large;
                if (large)
                {
                    if (bestLarge == 0) bestLarge = targets[j];
                    if (j == 0) { targets[0] = bestLarge; return 1; }
                }
                else targets[kept++]=targets[j];
            }
            if (kept == 0 && bestLarge != 0)
            {
                targets[0] = bestLarge;
                return 1;
            }
            // If a large object is right in front of the nozzle (< 4m), prioritize grabbing it.
            if (bestLarge != 0 && (mirrors[bestLarge].Root.transform.position - aim.origin).sqrMagnitude < 16f)
            {
                targets[0] = bestLarge;
                return 1;
            }
            return kept;
        }

        internal static float AimScore(Ray aim, Vector3 point, bool pulling=false, bool large=false)
        {
            Vector3 offset = point - aim.origin;
            float depth = Vector3.Dot(offset, aim.direction);
            if (pulling && offset.sqrMagnitude < (large ? 9f : 3.24f)) return 0f;
            float maxDepth = large ? 12f : 9.5f;
            if (depth <= .05f || depth > maxDepth) return float.PositiveInfinity;
            float cone = (large ? .85f : .66f) + depth * .21f;
            // Keep a tugged vegetable in the cone as the native ejection impulse lifts it.
            if (pulling) cone += .85f;
            float lateral = (offset - aim.direction * depth).sqrMagnitude;
            if (lateral > cone * cone) return float.PositiveInfinity;
            return lateral / (cone * cone) + depth * .035f;
        }

        internal static bool ApplyPull(SceneContext scene, long target, Vector3 start)
        {
            return new EntityMirrors().Pull(scene, target, start, null);
        }

        internal bool Pull(SceneContext scene, long target, Vector3 start, GuestBag bag, RemoteAvatar requester = null)
        {
            ActorModel model;
            if (!scene.GameModel.AllActors().TryGetValue(target, out model) || !Supports(model.ident) || Identifiable.IsLiquid(model.ident)) return false;
            var actor = (Transform)ActorTransform.GetValue(model);
            if (actor == null || !actor.gameObject.activeInHierarchy) return false;
            var vacuumable = actor.GetComponent<Vacuumable>();
            var body = actor.GetComponent<Rigidbody>();
            bool large = IsHoldableLarge(model.ident) || (vacuumable != null && vacuumable.size != Vacuumable.Size.NORMAL);
            if (!CanBePulled(actor, model, vacuumable, body, requester) || (!large && bag != null && !bag.CanTake(model.ident))) return false;
            if (large && (requester == null || body.isKinematic)) return false;
            Vector3 from = start + Vector3.up * (requester == null ? 1.1f : 1.55f);
            Vector3 point = actor.position;
            var collider = actor.GetComponent<Collider>();
            if (collider == null || collider.isTrigger || !collider.enabled)
                collider = actor.GetComponentInChildren<Collider>();
            if (collider != null && collider.enabled)
            {
                var bounds=collider.bounds;
                point=bounds.center;
                // Aim at the exposed face rather than tracing through the bed or canopy.
                if (body.isKinematic)
                    point=Vector3.Lerp(bounds.center,bounds.ClosestPoint(from),.85f);
            }
            Vector3 movement = from - point;
            float maxDistSq = large ? 196f : 110f;
            if (movement.sqrMagnitude > maxDistSq) return false;
            foreach (var contact in Physics.RaycastAll(from, -movement.normalized, movement.magnitude,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (contact.transform.IsChildOf(actor) || contact.transform.GetComponent<RemoteBody>() != null ||
                    contact.transform.GetComponent<ReplicaResources>() != null ||
                    (scene.Player != null && contact.transform.IsChildOf(scene.Player.transform))) continue;
                var other = contact.transform.GetComponentInParent<Identifiable>();
                if (other != null && Supports(other.id)) continue;
                return false;
            }
            if (large)
            {
                var grip = actor.GetComponent<GuestLargoGrip>();
                if (grip == null) grip = actor.gameObject.AddComponent<GuestLargoGrip>();
                return grip.TryPull(requester,body,vacuumable);
            }
            if (body.isKinematic)
            {
                vacuumable.Pending = true;
                harvestRequests[vacuumable] = Time.realtimeSinceStartup + .25f;
                return true;
            }
            if (movement.sqrMagnitude <= 5.29f && bag != null)
            {
                if (!captures.Reserve(target, Time.frameCount) || !bag.Claim(target, model.ident)) return false;
                vacuumPulls.Remove(body);
                Destroyer.DestroyActor(actor.gameObject, "SRMP guest capture");
                return true;
            }
            if (bag == null)
                SteerTowardNozzle(body, from, .02f);
            else
            {
                bool fresh = !vacuumPulls.ContainsKey(body);
                vacuumPulls[body] = new VacuumPull { Nozzle = from, Expires = Time.realtimeSinceStartup + .14f };
                if (fresh) SteerTowardNozzle(body, from, .02f);
            }
            return true;
        }

        internal bool LaunchHeld(SceneContext scene, long target, RemoteAvatar requester, Vector3 direction)
        {
            ActorModel model;
            if (requester == null || !scene.GameModel.AllActors().TryGetValue(target, out model) || !Supports(model.ident)) return false;
            var actor = (Transform)ActorTransform.GetValue(model);
            if (actor == null || !actor.gameObject.activeInHierarchy) return false;
            var grip = actor.GetComponent<GuestLargoGrip>();
            float speed = 24f;
            var hostVac = scene.Player == null ? null : scene.Player.GetComponentInChildren<WeaponVacuum>();
            if (hostVac != null && hostVac.ejectSpeed > 1f) speed = hostVac.ejectSpeed;
            if (grip != null) return grip.Launch(requester, direction, speed);
            // Fallback if the guest launched within the first frame before grip attached.
            var body = actor.GetComponent<Rigidbody>();
            var vac = actor.GetComponent<Vacuumable>();
            if (body == null || vac == null || body.isKinematic || vac.isHeld() || vac.isCaptive()) return false;
            Vector3 eye = requester.Position + Vector3.up * 1.55f;
            if ((actor.position - eye).sqrMagnitude > 30.25f) return false;
            vac.PreventCaptureFor(.45f);
            vac.Launch(Vacuumable.LaunchSource.PLAYER);
            body.WakeUp();
            body.velocity = direction.normalized * Mathf.Clamp(speed, 22f, 35f);
            return true;
        }

        internal void DropHeld(SceneContext scene, long target, RemoteAvatar requester)
        {
            ActorModel model;
            if (requester == null || !scene.GameModel.AllActors().TryGetValue(target, out model)) return;
            var actor = (Transform)ActorTransform.GetValue(model);
            if (actor == null) return;
            var grip = actor.GetComponent<GuestLargoGrip>();
            if (grip != null) grip.Drop(requester);
        }

        internal void ApplyAirBurst(SceneContext scene, RemoteAvatar requester, Vector3 aim)
        {
            if (scene == null || requester == null || !requester.Here) return;
            Vector3 forward = aim.sqrMagnitude > 0.01f ? aim.normalized : (requester.Aim.sqrMagnitude > 0.01f ? requester.Aim.normalized : Vector3.forward);
            Vector3 origin = requester.Position + Vector3.up * 1.45f + forward * 0.55f;
            float radius = 10f;
            float power = 600f;
            var hostVac = scene.Player == null ? null : scene.Player.GetComponentInChildren<WeaponVacuum>();
            if (hostVac != null)
            {
                if (hostVac.airBurstRadius > 0.5f) radius = hostVac.airBurstRadius;
                if (hostVac.airBurstPower > 0.5f) power = hostVac.airBurstPower;
                if (hostVac.airBurstFX != null)
                    SRBehaviour.SpawnAndPlayFX(hostVac.airBurstFX, origin, Quaternion.LookRotation(forward));
                if (hostVac.vacBurstCue != null)
                    SECTR_AudioSystem.Play(hostVac.vacBurstCue, origin, false);
            }
            float radiusSq = radius * radius;
            foreach (var pair in scene.GameModel.AllActors())
            {
                if (!Supports(pair.Value.ident)) continue;
                var actor = (Transform)ActorTransform.GetValue(pair.Value);
                if (actor == null || !actor.gameObject.activeInHierarchy) continue;
                Vector3 delta = actor.position - origin;
                float distSq = delta.sqrMagnitude;
                if (distSq < 0.01f || distSq > radiusSq) continue;
                if (Vector3.Dot(forward, delta / Mathf.Sqrt(distSq)) < -0.25f) continue;
                var body = actor.GetComponent<Rigidbody>();
                if (body == null || body.isKinematic) continue;
                var vac = actor.GetComponent<Vacuumable>();
                if (vac != null && (vac.isHeld() || vac.isCaptive())) continue;
                PhysicsUtil.SoftExplosionForce(power * body.mass, origin, radius, body);
            }
        }

        internal void BuildSnapshot(SceneContext scene, ulong session, ulong recipient, Vector3 around, Action<byte[]> send, bool reliable=false, RemoteAvatar recipientAvatar=null)
        {
            FindNearby(scene, around);
            nearby.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            int count = 0;
            int rigCount = 0;
            foreach (Candidate candidate in nearby)
            {
                Vector3 position = candidate.Transform.position;
                var angles = candidate.Transform.eulerAngles;
                var body = candidate.Transform.GetComponent<Rigidbody>();
                Vector3 speed = body == null || body.isKinematic ? Vector3.zero : body.velocity;
                var entry = new EntityState { Id = candidate.Actor.actorId, Species = (short)candidate.Actor.ident,
                    X = position.x, Y = position.y, Z = position.z, Yaw = angles.y, Pitch = angles.x, Roll = angles.z, VX = speed.x, VY = speed.y, VZ = speed.z };
                entry.PullBlocked = !CanBePulled(candidate.Transform, candidate.Actor, candidate.Transform.GetComponent<Vacuumable>(), body, recipientAvatar);
                if(Identifiable.IsSlime(candidate.Actor.ident))
                {
                    var app=candidate.Transform.GetComponentInChildren<SlimeAppearanceApplicator>();
                    if(app!=null && (int)app.SlimeExpression<=20)entry.Expression=(byte)app.SlimeExpression;
                    // Keep every unreliable batch strictly below SteamNetworkingSockets' MTU (~1100-1200 bytes):
                    // at most 4 rig poses (20 + 12*32 + 4*111 = 848 bytes max per packet).
                    if (app != null && rigCount < 4 && candidate.Distance <= 256f)
                    {
                        entry.RigPose = SlimeReplicaRig.Capture(candidate.Transform, app);
                        if (entry.RigPose != null) rigCount++;
                    }
                    var contact = candidate.Transform.GetComponent<DamagePlayerOnTouch>();
                    if (contact != null && contact.enabled && !(bool)DamageBlocked.GetValue(contact))
                        entry.ContactDamage = (byte)Mathf.Clamp((int)DamageAmount.GetValue(contact), 0, byte.MaxValue);
                }
                else if (Identifiable.IsAnimal(candidate.Actor.ident))
                {
                    var bird = candidate.Transform.GetComponentInChildren<Animator>();
                    if (bird != null && bird.isActiveAndEnabled && bird.runtimeAnimatorController != null)
                        entry.Expression = (byte)(8 | (bird.GetBool("grounded") ? 1 : 0) |
                            (bird.GetBool("walk") ? 2 : 0) | (bird.GetBool("peck") ? 4 : 0));
                }
                if (!EntityFrame.IsValid(entry)) continue;
                records[count++] = entry;
                if (count >= records.Length) break;
            }
            ReplicationWindow window;
            if (!windows.TryGetValue(recipient,out window)) windows.Add(recipient,window=new ReplicationWindow());
            float now = Time.realtimeSinceStartup;
            byte region = (byte)scene.RegionRegistry.GetCurrentRegionSetId();
            count = window.Select(records,count,now,region,reliable);
            if (window.Delta && count==0) return;
            uint id=++window.Sequence;
            uint stamp=(uint)(now*1000f);
            int parts = Mathf.Max(1, (count + EntityFrame.BatchSize - 1) / EntityFrame.BatchSize);
            for (int part = 0; part < parts; part++)
            {
                int first = part * EntityFrame.BatchSize;
                var packet = EntityFrame.Encode(session, id, part, parts, records, first, Mathf.Min(count - first, EntityFrame.BatchSize),stamp,reliable,region,window.Delta);
                send(packet);
            }
        }

        internal bool Receive(EntityFrame frame, SceneContext scene)
        {
            bool accepted;
            var snapshot = assembler.Accept(frame, out accepted);
            if (!accepted) return false;
            float now = Time.realtimeSinceStartup;
            bool searched = false;
            removed.Clear();
            foreach (var item in captured) if (now>=item.Value) removed.Add(item.Key);
            foreach (var id in removed) captured.Remove(id);
            // Positions are independent. Require a complete snapshot before declaring any actor absent.
            foreach (EntityState entry in frame.Records)
            {
                var type = (Identifiable.Id)entry.Species;
                if (captured.ContainsKey(entry.Id) || !Supports(type)) continue;
                var position = new Vector3(entry.X, entry.Y, entry.Z);
                var rotation = Quaternion.Euler(entry.Pitch, entry.Yaw, entry.Roll);
                Mirror mirror;
                mirrors.TryGetValue(entry.Id, out mirror);
                if (mirror != null && !WorldFrame.IsNewer(frame.Sequence, mirror.Sequence)) continue;
                if (mirror != null && (mirror.Root == null || mirror.Species != entry.Species))
                {
                    if (mirror.Root != null) UnityEngine.Object.Destroy(mirror.Root);
                    mirrors.Remove(entry.Id);
                    mirror = null;
                }
                if (mirror == null)
                {
                    // Only scan for live appearance samples when a new replica is required.
                    GameObject example;
                    if (!searched)
                    {
                        examples.Clear();
                        foreach (var pair in scene.GameModel.AllActors())
                        {
                            var model = pair.Value;
                            if (examples.ContainsKey(model.ident) || !Supports(model.ident)) continue;
                            var live = (Transform)ActorTransform.GetValue(model);
                            if (live != null && (live.gameObject.activeInHierarchy || suppressed.Contains(live.gameObject))) examples.Add(model.ident,live.gameObject);
                        }
                        searched = true;
                    }
                    if (!examples.TryGetValue(type, out example) && GameContext.Instance != null && GameContext.Instance.LookupDirector != null)
                        example = GameContext.Instance.LookupDirector.GetPrefab(type);
                    var root = CreateVisual(example, type);
                    root.transform.SetPositionAndRotation(position, rotation);
                    mirror = new Mirror { Root = root, Visual=root.GetComponent<ReplicaResources>(), Hull=root.GetComponent<SlimeHull>(), Species = entry.Species, LastPoint=position,
                        Slime=Identifiable.IsSlime(type), Bird=Identifiable.IsAnimal(type), Large=IsHoldableLarge(type) };
                    if(mirror.Hull!=null)mirror.Hull.Move();
                    if (mirror.Slime && example != null)
                    {
                        var audio = example.GetComponentInChildren<SlimeAudio>(true);
                        if (audio != null) mirror.Sounds = (SlimeSounds)SlimeCues.GetValue(audio);
                    }
                    mirrors.Add(entry.Id, mirror);
                }
                mirror.PullBlocked = entry.PullBlocked;
                if (mirror.Bird && mirror.Expression != entry.Expression)
                {
                    mirror.Expression = entry.Expression;
                    mirror.Visual.SetBirdState(entry.Expression);
                }
                if (mirror.Slime)
                {
                    mirror.Visual.SetExpression(entry.Expression);
                    if (mirror.Visual.Rig != null) mirror.Visual.Rig.SetPose(entry.RigPose);
                    if (mirror.Sounds != null && mirror.HasUpdate && mirror.Expression != entry.Expression)
                    {
                        var expression = (SlimeFace.SlimeExpression)entry.Expression;
                        if (expression == SlimeFace.SlimeExpression.ChompOpen)
                            mirror.PlaySound(mirror.Sounds.chompCue, now, scene.Player.transform.position, position);
                        if (expression == SlimeFace.SlimeExpression.AttackTelegraph)
                            mirror.PlaySound(mirror.Sounds.attackCue, now, scene.Player.transform.position, position);
                    }
                    mirror.Expression = entry.Expression;
                    if (mirror.Hull != null && (mirror.Touch != null || entry.ContactDamage != 0))
                    {
                        if (mirror.Touch == null)
                        {
                            mirror.Touch = mirror.Hull.Shape.gameObject.AddComponent<DamagePlayerOnTouch>();
                            DamageRepeat.SetValue(mirror.Touch, .8f);
                        }
                        DamageAmount.SetValue(mirror.Touch, (int)entry.ContactDamage);
                        mirror.Touch.SetBlocked(entry.ContactDamage == 0);
                    }
                }
                mirror.HasUpdate = true;
                mirror.LastUpdate = now;
                mirror.Sequence = frame.Sequence;
                mirror.Track.Push(frame.Stamp,now,position,rotation,new Vector3(entry.VX,entry.VY,entry.VZ));
            }

            // Partial batches still prove that the stream is alive.
            if (HasSnapshot) lastSnapshot = now;
            if (snapshot == null) return false;
            removed.Clear();
            foreach (var pair in mirrors)
            {
                Mirror mirror = pair.Value;
                bool absent = WorldFrame.IsNewer(frame.Sequence, mirror.Sequence);
                if (!absent) continue;
                // Keep a short visual grace period for the reliable inventory reply.
                // A missing actor must not renew its own grace period by winning aim again.
                mirror.PullBlocked = true;
                if (now >= mirror.PulledUntil) removed.Add(pair.Key);
            }
            foreach (long id in removed) { UnityEngine.Object.Destroy(mirrors[id].Root); mirrors.Remove(id); }
            lastSnapshot = now;
            if (now >= nextVisibilityRefresh)
            {
                nextVisibilityRefresh=now+.16f;
                RefreshLocalVisibility(scene);
            }
            return true;
        }

        private void FindNearby(SceneContext scene, Vector3 around)
        {
            nearby.Clear();
            foreach (var pair in scene.GameModel.AllActors())
            {
                ActorModel model = pair.Value;
                if (!Supports(model.ident)) continue;
                var actor = (Transform)ActorTransform.GetValue(model);
                if (actor == null || !actor.gameObject.activeInHierarchy) continue;
                float distance = (actor.position - around).sqrMagnitude;
                if (distance > InterestDistanceSquared || model.currRegionSetId!=scene.RegionRegistry.GetCurrentRegionSetId()) continue;
                nearby.Add(new Candidate { Actor = model, Transform = actor, Distance = distance });
            }
        }

        private void RefreshLocalVisibility(SceneContext scene)
        {
            if(TestHostScene)return;
            Vector3 center=scene.Player.transform.position;
            restore.Clear();
            foreach(var obj in suppressed)
            {
                if(obj==null){restore.Add(obj);continue;}
                if((obj.transform.position-center).sqrMagnitude>InterestDistanceSquared)
                    restore.Add(obj);
                else if(obj.activeSelf)obj.SetActive(false);
            }
            foreach(var obj in restore){suppressed.Remove(obj);Restore(obj);}
            // Stop the guest's duplicate physics, calls and audio together. Capture
            // visuals first, then suppress only active actors in the covered area.
            FindNearby(scene,center);
            foreach(var item in nearby)
            {
                if(item.Transform==null)continue;
                GameObject obj=item.Transform.gameObject;
                if(!obj.activeSelf)continue;
                suppressed.Add(obj);
                obj.SetActive(false);
            }
        }

        private static void Restore(GameObject obj)
        {
            if(obj==null || obj.activeSelf)return;
            if(SceneContext.Instance==null || Levels.isMainMenu())return;
            var member=obj.GetComponent<MonomiPark.SlimeRancher.Regions.RegionMember>();
            if(member!=null && member.canHibernate)
            {
                if(!SceneContext.Instance.RegionRegistry.IsCurrRegionSet(member.setId))return;
                bool asleep=member.regions.Count!=0;
                foreach(var region in member.regions)
                {
                    if(region==null || region.Proxied)return;
                    if(!region.Hibernated)asleep=false;
                }
                if(asleep)return;
            }
            obj.SetActive(true);
        }

        internal static GameObject CreateVisual(GameObject prefab, Identifiable.Id species)
        {
            var root = new GameObject("SRMP " + species);
            bool slime = Identifiable.IsSlime(species);
            var lookup = GameContext.Instance == null ? null : GameContext.Instance.LookupDirector;
            var bird = Identifiable.IsAnimal(species) && !slime;
            var canonical = (slime || bird) && lookup != null ? lookup.GetPrefab(species) : null;
            Contact.Animal(root, canonical != null ? canonical : prefab, species);
            var assets = root.AddComponent<ReplicaResources>();
            var visualRoot = new GameObject("SRMP model");
            visualRoot.transform.SetParent(root.transform, false);
            int visible = 0;
            if (!Application.isBatchMode && canonical != null)
            {
                if (canonical.GetComponentInChildren<SlimeAppearanceApplicator>(true) != null)
                {
                    var staging=new GameObject("SRMP appearance staging");
                    staging.SetActive(false);
                    try
                    {
                        var preview=UnityEngine.Object.Instantiate(canonical,staging.transform,false);
                        foreach(var script in preview.GetComponentsInChildren<MonoBehaviour>(true))
                            if (!(script is SlimeAppearanceApplicator) && !(script is RubberBoneEffect))
                                UnityEngine.Object.DestroyImmediate(script);
                        foreach (var animator in preview.GetComponentsInChildren<Animator>(true))
                            animator.enabled = false;
                        foreach(var collider in preview.GetComponentsInChildren<Collider>(true))collider.enabled=false;
                        foreach(var rb in preview.GetComponentsInChildren<Rigidbody>(true))
                        {rb.isKinematic=true;rb.detectCollisions=false;}
                        foreach(var audio in preview.GetComponentsInChildren<AudioSource>(true))
                        {audio.playOnAwake=false;audio.enabled=false;}
                        preview.SetActive(true);
                        staging.SetActive(true);
                        foreach (var rubber in preview.GetComponentsInChildren<RubberBoneEffect>(true))
                            rubber.enabled = false;
                        var app = preview.GetComponentInChildren<SlimeAppearanceApplicator>();
                        if (app != null && app.Bones != null && preview.GetComponentInChildren<SkinnedMeshRenderer>() != null)
                        {
                            preview.transform.SetParent(visualRoot.transform, false);
                            assets.Rig = new SlimeReplicaRig(preview.transform, app);
                            visible = 1;
                        }
                    }
                    catch(System.Exception error)
                    {
                        if(missingVisuals.Add(species))Debug.LogWarning("[SRMP] Slime model unavailable for "+species+": "+error.Message);
                    }
                    finally{staging.SetActive(false);UnityEngine.Object.Destroy(staging);}
                }
            }
            if (visible == 0 && !Application.isBatchMode)
                visible = CopyRenderers(canonical != null ? canonical : prefab, visualRoot, assets, bird);
            if(visible==0 && !Application.isBatchMode)
            {
                var shape=GameObject.CreatePrimitive(Identifiable.IsPlort(species)?PrimitiveType.Cube:PrimitiveType.Sphere);
                shape.name="SRMP 3D placeholder";
                shape.GetComponent<Collider>().enabled=false;
                UnityEngine.Object.Destroy(shape.GetComponent<Collider>());
                shape.transform.SetParent(visualRoot.transform,false);
                shape.transform.localScale=Identifiable.IsSlime(species)?new Vector3(.86f,.69f,.86f):Vector3.one*.36f;
                var material=new Material(shape.GetComponent<MeshRenderer>().sharedMaterial);
                material.color=Identifiable.IsSlime(species)?new Color(.83f,.44f,.56f):new Color(.85f,.66f,.38f);
                shape.GetComponent<MeshRenderer>().sharedMaterial=material;
                assets.Materials.Add(material);
            }
            if (slime) assets.BindSlimeBody(visualRoot.transform);
            return root;
        }

        private static readonly HashSet<Identifiable.Id> missingVisuals=new HashSet<Identifiable.Id>();

        // Preserve shared bones for the body, eyes and beak without cloning AI or physics.
        private static Transform BirdNode(Transform node, Transform prefab, Transform root, Dictionary<Transform,Transform> nodes)
        {
            if (node == null) return null;
            Transform copy;
            if (nodes.TryGetValue(node, out copy)) return copy;
            var parent = node == prefab ? root : BirdNode(node.parent, prefab, root, nodes);
            copy = new GameObject(node.name).transform;
            copy.SetParent(parent, false);
            copy.localPosition = node == prefab ? Vector3.zero : node.localPosition;
            copy.localRotation = node == prefab ? Quaternion.identity : node.localRotation;
            copy.localScale = node.localScale;
            nodes.Add(node, copy);
            return copy;
        }

        private static int CopyRenderers(GameObject prefab,GameObject root,ReplicaResources assets, bool bird = false)
        {
            int visible=0;
            var nodes = bird ? new Dictionary<Transform,Transform>() : null;
            if (prefab != null)
            {
                var app=prefab.GetComponentInChildren<SlimeAppearanceApplicator>(true);
                var face=app==null || app.Appearance==null ? null : app.Appearance.Face;
                // A flat replica has no LODGroup, so copying every tier draws overlapping bodies.

                var lowerLods = new HashSet<Renderer>();
                foreach (var group in prefab.GetComponentsInChildren<LODGroup>(true))
                {
                    if (!group.enabled) continue;
                    var levels = group.GetLODs();
                    var primary = new HashSet<Renderer>();
                    if (levels.Length > 0) primary.UnionWith(levels[0].renderers);
                    for (int i = 1; i < levels.Length; i++)
                        foreach (var renderer in levels[i].renderers)
                            if (!primary.Contains(renderer)) lowerLods.Add(renderer);
                }

                foreach (Renderer source in prefab.GetComponentsInChildren<Renderer>(!prefab.activeInHierarchy))
                {
                    if (lowerLods.Contains(source)) continue;
                    var node = source.transform;
                    while(node != prefab.transform && node.gameObject.activeSelf)node=node.parent;
                    if(node!=prefab.transform)continue;
                    if (!source.enabled || source.sharedMaterial == null || source.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly) continue;
                    Mesh mesh;
                    bool baked = false;
                    var skin = source as SkinnedMeshRenderer;
                    if (skin != null && skin.sharedMesh != null)
                    {
                        if (!bird && prefab.scene.IsValid())
                        {
                            mesh = new Mesh();
                            skin.BakeMesh(mesh);
                            baked = true;
                        }
                        else mesh = skin.sharedMesh;
                    }
                    else
                    {
                        var filter = source.GetComponent<MeshFilter>();
                        if (!(source is MeshRenderer) || filter == null || filter.sharedMesh == null) continue;
                        mesh = filter.sharedMesh;
                    }
                    if (mesh == null || mesh.vertexCount == 0 || mesh.subMeshCount == 0)
                    {
                        if (baked && mesh != null) UnityEngine.Object.Destroy(mesh);
                        continue;
                    }
                    if (baked) assets.Meshes.Add(mesh);
                    var target = bird ? BirdNode(source.transform,prefab.transform,root.transform,nodes)
                                      : CopyMeshTransform(root.transform,prefab.transform,source.transform);
                    Renderer renderer;
                    if (bird && skin != null)
                    {
                        var body = target.gameObject.AddComponent<SkinnedMeshRenderer>();
                        body.sharedMesh = mesh;
                        body.bones = Array.ConvertAll(skin.bones, bone => BirdNode(bone,prefab.transform,root.transform,nodes));
                        body.rootBone = BirdNode(skin.rootBone,prefab.transform,root.transform,nodes);
                        body.localBounds = skin.localBounds;
                        for (int i=0; i<mesh.blendShapeCount; ++i) body.SetBlendShapeWeight(i,skin.GetBlendShapeWeight(i));
                        renderer = body;
                    }
                    else
                    {
                        target.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                        renderer = target.gameObject.AddComponent<MeshRenderer>();
                    }
                    var materials=source.sharedMaterials;
                    renderer.sharedMaterials = materials;
                    if(face!=null && renderer is MeshRenderer)assets.BindFace((MeshRenderer)renderer,face,materials);
                    var properties = new MaterialPropertyBlock();
                    source.GetPropertyBlock(properties);
                    renderer.SetPropertyBlock(properties);
                    for(int i=0;i<materials.Length;i++)
                    {
                        source.GetPropertyBlock(properties,i);
                        if (!properties.isEmpty) renderer.SetPropertyBlock(properties,i);
                    }
                    visible++;
                }
            }
            if (bird && prefab != null)
            {
                foreach (var original in prefab.GetComponentsInChildren<Animator>(true))
                {
                    Transform anchor;
                    if (original.runtimeAnimatorController == null || !nodes.TryGetValue(original.transform,out anchor)) continue;
                    var animator = anchor.gameObject.AddComponent<Animator>();
                    animator.avatar = original.avatar;
                    animator.applyRootMotion = false;
                    animator.runtimeAnimatorController = original.runtimeAnimatorController;
                    animator.Rebind();
                    animator.SetBool("grounded",true);
                    assets.BirdAnimator = animator;
                }
            }
            return visible;
        }

        private static Transform CopyMeshTransform(Transform parent, Transform prefab, Transform source)
        {
            var child = new GameObject(source.name).transform;
            child.SetParent(parent, false);
            // The replica root is unscaled. Keep the model's scale in both the
            // renderer offset and its size so larger variants stay aligned.
            child.localPosition = Quaternion.Inverse(prefab.rotation) * (source.position - prefab.position);
            child.localRotation = Quaternion.Inverse(prefab.rotation) * source.rotation;
            child.localScale = source.lossyScale;
            return child;
        }

        internal void Tick(SceneContext scene)
        {
            float now = Time.realtimeSinceStartup;
            if (lastSnapshot > 0 && now - lastSnapshot > 4f) { Clear(); return; }
            if (lastSnapshot > 0 && scene != null && scene.Player != null && now >= nextVisibilityRefresh)
            {
                nextVisibilityRefresh = now + 0.16f;
                RefreshLocalVisibility(scene);
            }
            if (scene == null || scene.Player == null) return;
            Vector3 listener = scene.Player.transform.position;
            Transform cam = Camera.main == null ? null : Camera.main.transform;
            if (ActiveHeldLarge != 0 && now >= ActiveHeldUntil)
            {
                EndLocalHold(ActiveHeldLarge);
            }
            foreach (var pair in mirrors)
                pair.Value.Render(now, Time.unscaledDeltaTime, listener, cam, pair.Key == ActiveHeldLarge ? ActiveHeldLarge : 0);
        }

        internal Animator ProbeBird(long id)
        {
            Mirror mirror;
            return mirrors.TryGetValue(id,out mirror) ? mirror.Visual.BirdAnimator : null;
        }

        internal bool ProbeSlimeContact(long id, SceneContext scene)
        {
            Mirror mirror;
            if (!mirrors.TryGetValue(id, out mirror) || mirror.Touch == null ||
                !(mirror.Touch is ControllerCollisionListener) || mirror.Sounds == null ||
                (mirror.Sounds.bounceCue == null && mirror.Sounds.jumpCue == null)) return false;
            var player = scene.GameModel.GetPlayerModel();
            var health = player.currHealth;
            var hit = typeof(DamagePlayerOnTouch).GetMethod("TryToDamage",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            hit.Invoke(mirror.Touch,new object[]{scene.Player});
            bool lostHealth = player.currHealth < health;
            player.SetHealth(health);
            mirror.PlaySound(mirror.Sounds.bounceCue ?? mirror.Sounds.jumpCue, Time.realtimeSinceStartup,
                scene.Player.transform.position, mirror.Root.transform.position);
            return lostHealth;
        }

        internal bool NearLargo(long id, Vector3 eye)
        {
            Mirror mirror;
            return mirrors.TryGetValue(id, out mirror) && mirror.Root != null &&
                mirror.Large && (mirror.Root.transform.position - eye).sqrMagnitude < 12.25f;
        }

        internal void MarkPull(long id, float now)
        {
            Mirror mirror;
            if (mirrors.TryGetValue(id, out mirror) && !mirror.PullBlocked) mirror.PulledUntil = now + .22f;
        }

        internal void MarkPull(long id, float now, Vector3 nozzle)
        {
            Mirror mirror;
            if (mirrors.TryGetValue(id, out mirror) && !mirror.PullBlocked)
            {
                mirror.PulledUntil = now + .22f;
                mirror.PullNozzle = nozzle;
                mirror.HasPullNozzle = true;
                if (mirror.Large)
                {
                    if (ActiveHeldLarge != 0 && ActiveHeldLarge != id) EndLocalHold(ActiveHeldLarge);
                    ActiveHeldLarge = id;
                    ActiveHeldUntil = now + .26f;
                    mirror.HeldLock = true;
                }
            }
        }

        internal void EndLocalHold(long id)
        {
            Mirror mirror;
            if (id != 0 && mirrors.TryGetValue(id, out mirror))
            {
                mirror.HeldLock = false;
                mirror.PulledUntil = 0f;
                mirror.NoCollideUntil = Mathf.Max(mirror.NoCollideUntil, Time.realtimeSinceStartup + .45f);
            }
            if (ActiveHeldLarge == id)
            {
                ActiveHeldLarge = 0;
                ActiveHeldUntil = 0f;
            }
        }

        internal void BeginLocalLaunch(long id, Vector3 direction, float speed, float now)
        {
            Mirror mirror;
            if (mirrors.TryGetValue(id, out mirror) && mirror.Root != null)
            {
                mirror.HeldLock = false;
                mirror.PulledUntil = 0f;
                mirror.LaunchPos = mirror.Root.transform.position;
                mirror.LaunchVel = direction.normalized * speed;
                mirror.LaunchStarted = now;
                mirror.LaunchUntil = now + .22f;
                mirror.LaunchCooldownUntil = now + .55f;
                mirror.NoCollideUntil = Mathf.Max(mirror.NoCollideUntil, now + .55f);
            }
            if (ActiveHeldLarge == id)
            {
                ActiveHeldLarge = 0;
                ActiveHeldUntil = 0f;
            }
        }

        internal void Collect(long id, SceneContext scene)
        {
            captured[id]=Time.realtimeSinceStartup+2f;
            var vac=scene.Player.GetComponentInChildren<WeaponVacuum>();
            Mirror mirror;
            if (mirrors.TryGetValue(id,out mirror))
            {
                mirrors.Remove(id);
                if (mirror.Root != null)
                {
                    foreach(var solid in mirror.Root.GetComponents<Collider>())solid.enabled=false;
                    var hull=mirror.Root.GetComponent<SlimeHull>();
                    if(hull!=null)hull.enabled=false;
                    if (vac != null && vac.vacOrigin != null)
                        mirror.Root.AddComponent<PickupFlight>().Begin(vac.vacOrigin.transform);
                    else UnityEngine.Object.Destroy(mirror.Root);
                }
            }
            if (vac!=null && vac.captureFX!=null && vac.vacOrigin!=null)
                SRBehaviour.SpawnAndPlayFX(vac.captureFX,vac.vacOrigin,Vector3.zero,Quaternion.identity);
        }

        internal void Clear()
        {
            foreach (Mirror mirror in mirrors.Values) if (mirror.Root != null) UnityEngine.Object.Destroy(mirror.Root);
            mirrors.Clear();
            ActiveHeldLarge = 0;
            ActiveHeldUntil = 0f;
            ExpireHarvests(float.PositiveInfinity);
            vacuumPulls.Clear();
            lastPullUpdate = 0;
            examples.Clear();
            captured.Clear();
            windows.Clear();
            foreach(var obj in suppressed)Restore(obj);
            suppressed.Clear();
            assembler = new EntityAssembly();
            lastSnapshot = 0;
            nextVisibilityRefresh = 0;
        }
    }

    public sealed class PickupFlight : MonoBehaviour
    {
        private Transform nozzle;
        private Vector3 start, size;
        private float began;
        internal void Begin(Transform target)
        {
            nozzle=target; start=transform.position; size=transform.localScale;
            began=Time.realtimeSinceStartup;
        }
        private void LateUpdate()
        {
            float t=(Time.realtimeSinceStartup-began)/.085f;
            if (nozzle==null || t>=1) { Destroy(gameObject); return; }
            transform.position=Vector3.Lerp(start,nozzle.position,t*(.65f+.35f*t));
            transform.localScale=size*(1f-t*t);
        }
    }

    public sealed class ReplicaResources : MonoBehaviour
    {
        private Transform slimeBody;
        private Vector3 footPivot;
        internal SlimeReplicaRig Rig;

        internal void BindSlimeBody(Transform body)
        {
            slimeBody = body;
            var renderers = body.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return;
            float minY = renderers[0].bounds.min.y;
            foreach (var renderer in renderers) minY = Mathf.Min(minY, renderer.bounds.min.y);
            footPivot = new Vector3(0f, minY - body.position.y, 0f);
        }

        internal Animator BirdAnimator;
        internal void SetBirdState(byte state)
        {
            if (BirdAnimator == null || (state & 8)==0) return;
            BirdAnimator.SetBool("grounded",(state & 1)!=0);
            BirdAnimator.SetBool("walk",(state & 2)!=0);
            BirdAnimator.SetBool("peck",(state & 4)!=0);
        }
        internal void DeformSlime(Vector3 scale, Quaternion lean)
        {
            if (slimeBody == null || (Rig != null && Rig.HasPose)) return;
            slimeBody.localScale = scale;
            slimeBody.localRotation = lean;
            slimeBody.localPosition = footPivot - lean * Vector3.Scale(footPivot, scale);
        }

        private SlimeFace face;
        private MeshRenderer faceMesh;
        private Material[] slots;
        private int lastExpression=-1;
        internal void BindFace(MeshRenderer mesh,SlimeFace source,Material[] materials)
        {
            int n=materials.Length;
            if(n<2 || source.ExpressionFaces==null)return;
            foreach(var expression in source.ExpressionFaces)
            {
                if(expression.Eyes==null || expression.Eyes!=materials[n-2] || expression.Mouth!=materials[n-1])continue;
                face=source;
                faceMesh=mesh;
                slots=materials;
                break;
            }
        }
        internal bool SetExpression(byte code)
        {
            if (Rig != null) return Rig.SetExpression(code);
            if(faceMesh==null || face==null || code==lastExpression)return false;
            lastExpression=code;
            foreach (var state in face.ExpressionFaces)
            {
                if ((byte)state.SlimeExpression != code || state.Eyes == null || state.Mouth == null) continue;
                slots[slots.Length-2] = state.Eyes;
                slots[slots.Length-1] = state.Mouth;
                faceMesh.sharedMaterials = slots;
                return true;
            }
            return false;
        }
        internal readonly List<Mesh> Meshes = new List<Mesh>();
        internal readonly List<Material> Materials = new List<Material>();
        private void OnDestroy()
        {
            foreach (var mesh in Meshes) Destroy(mesh);
            foreach (var mat in Materials) Destroy(mat);
        }
    }
}
