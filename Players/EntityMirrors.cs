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
            internal readonly MotionTrack Track = new MotionTrack(.112f);
            internal float PulledUntil;
            internal uint Sequence;
            internal bool Slime, Bird;
            internal float Step, Activity, Bounce, LastVertical;
            internal Vector3 LastPoint;

            internal void Render(float now, float dt)
            {
                if (Root==null) return;
                Vector3 point;
                Quaternion facing;
                Track.Sample(now,out point,out facing);
                var delta = point - LastPoint;
                LastPoint = point;
                if ((Slime || Bird) && dt>.0001f && delta.sqrMagnitude < 1f)
                {
                    float vertical = delta.y/dt;
                    float travel = new Vector2(delta.x,delta.z).magnitude;
                    float ease = 1f - Mathf.Exp(-17f*dt);
                    if (Slime)
                    {
                        // Deform the visual only. Keep the network point and aim independent.
                        if (LastVertical < -1f && vertical > LastVertical*.4f)
                            Bounce = Mathf.Min(.115f, -LastVertical*.018f);
                        LastVertical = vertical;
                        Bounce = Mathf.MoveTowards(Bounce,0f,dt*.73f);
                        Activity = Mathf.Lerp(Activity,Mathf.Min(.095f,Mathf.Abs(vertical)*.019f)-Bounce,ease);
                        float width = 1f / Mathf.Sqrt(1f+Activity);
                        Root.transform.localScale = new Vector3(width,1f+Activity,width);
                    }
                    else
                    {
                        Step = Mathf.Repeat(Step + Mathf.Min(travel*7.7f,dt*21f), 2f*Mathf.PI);
                        Activity = Mathf.Lerp(Activity, Mathf.Clamp01(travel/dt)*Mathf.Clamp01(1f-Mathf.Abs(vertical)*.55f), ease);
                        point.y += Mathf.Abs(Mathf.Sin(Step)) * Activity * .036f;
                        facing *= Quaternion.Euler(0,0,Mathf.Sin(Step)*Activity*5.5f);
                    }
                }
                Root.transform.SetPositionAndRotation(point,facing);
                if(Hull!=null)Hull.Move();
            }
        }

        private static readonly System.Reflection.FieldInfo ActorTransform = AccessTools.Field(typeof(ActorModel), "transform");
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

        internal static bool Supports(Identifiable.Id id)
        {
            return Identifiable.IsAnimal(id) || Identifiable.IsSlime(id) || Identifiable.IsPlort(id)
                || Identifiable.IsFood(id) || Identifiable.IsToy(id) || Identifiable.IsCraft(id);
        }

        internal long FindPullTarget(Ammo ammo, Ray aim)
        {
            long target = 0;
            float best = float.MaxValue;
            foreach (var pair in mirrors)
            {
                Mirror mirror = pair.Value;
                if (mirror.Root == null) continue;
                float score = AimScore(aim, mirror.Root.transform.position + Vector3.up * .12f);
                if (score >= best || !ammo.CouldAddToSlot((Identifiable.Id)mirror.Species)) continue;
                target = pair.Key;
                best = score;
            }
            return target;
        }

        internal static float AimScore(Ray aim, Vector3 point)
        {
            Vector3 offset = point - aim.origin;
            float depth = Vector3.Dot(offset, aim.direction);
            if (depth <= .05f || depth > 8f) return float.PositiveInfinity;
            float cone = .42f + depth * .10f;
            float lateral = (offset - aim.direction * depth).sqrMagnitude;
            if (lateral > cone * cone) return float.PositiveInfinity;
            return lateral / (cone * cone) + depth * .035f;
        }

        internal static bool ApplyPull(SceneContext scene, long target, Vector3 start)
        {
            return Pull(scene, target, start, null);
        }

        internal static bool Pull(SceneContext scene, long target, Vector3 start, GuestBag bag)
        {
            ActorModel model;
            if (!scene.GameModel.AllActors().TryGetValue(target, out model) || !Supports(model.ident)) return false;
            var actor = (Transform)ActorTransform.GetValue(model);
            if (actor == null || !actor.gameObject.activeInHierarchy) return false;
            var vacuumable = actor.GetComponent<Vacuumable>();
            var body = actor.GetComponent<Rigidbody>();
            if (vacuumable == null || vacuumable.size != Vacuumable.Size.NORMAL || body == null || body.isKinematic) return false;
            Vector3 from = start + Vector3.up * 1.1f;
            Vector3 movement = from - actor.position;
            if (movement.sqrMagnitude > 81 || !vacuumable.enabled || !vacuumable.canCapture() || vacuumable.isHeld()
                || vacuumable.isCaptive() || (bag != null && !bag.CanTake(model.ident))) return false;
            foreach(var contact in Physics.RaycastAll(from,-movement.normalized,movement.magnitude,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
            {
                if(contact.transform.IsChildOf(actor) || contact.transform.GetComponent<RemoteBody>()!=null || contact.transform.GetComponent<ReplicaResources>()!=null)continue;
                return false;
            }
            if (movement.sqrMagnitude <= 4f && bag != null)
            {
                if (!captures.Reserve(target, Time.frameCount) || !bag.Claim(target, model.ident)) return false;
                Destroyer.DestroyActor(actor.gameObject, "SRMP guest capture");
                return true;
            }
            body.velocity = movement.normalized * Mathf.Min(12f, movement.magnitude * 4f) + Vector3.up * 0.75f;
            return true;
        }

        internal void BuildSnapshot(SceneContext scene, ulong session, ulong recipient, Vector3 around, Action<byte[]> send, bool reliable=false)
        {
            FindNearby(scene, around);
            nearby.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            int count = 0;
            foreach (Candidate candidate in nearby)
            {
                Vector3 position = candidate.Transform.position;
                var angles = candidate.Transform.eulerAngles;
                var body = candidate.Transform.GetComponent<Rigidbody>();
                Vector3 speed = body == null || body.isKinematic ? Vector3.zero : body.velocity;
                var entry = new EntityState { Id = candidate.Actor.actorId, Species = (short)candidate.Actor.ident,
                    X = position.x, Y = position.y, Z = position.z, Yaw = angles.y, Pitch = angles.x, Roll = angles.z, VX = speed.x, VY = speed.y, VZ = speed.z };
                if(Identifiable.IsSlime(candidate.Actor.ident))
                {
                    var app=candidate.Transform.GetComponentInChildren<SlimeAppearanceApplicator>();
                    if(app!=null && (int)app.SlimeExpression<=20)entry.Expression=(byte)app.SlimeExpression;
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
                        Slime=Identifiable.IsSlime(type), Bird=Identifiable.IsAnimal(type) };
                    if(mirror.Hull!=null)mirror.Hull.Move();
                    mirrors.Add(entry.Id, mirror);
                }
                if(mirror.Slime)mirror.Visual.SetExpression(entry.Expression);
                mirror.Sequence = frame.Sequence;
                mirror.Track.Push(frame.Stamp,now,position,rotation,new Vector3(entry.VX,entry.VY,entry.VZ));
            }

            if (snapshot == null) return false;
            removed.Clear();
            foreach (var pair in mirrors)
            {
                Mirror mirror = pair.Value;
                bool absent = WorldFrame.IsNewer(frame.Sequence, mirror.Sequence);
                if (absent && now >= mirror.PulledUntil) removed.Add(pair.Key);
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
            Contact.Animal(root,prefab,species);
            var assets = root.AddComponent<ReplicaResources>();
            int visible = !Application.isBatchMode ? CopyRenderers(prefab,root,assets) : 0;
            if(visible==0 && !Application.isBatchMode && Identifiable.IsSlime(species))
            {
                var lookup=GameContext.Instance.LookupDirector;
                var source=lookup.GetPrefab(species);
                if(source!=null && source.GetComponentInChildren<SlimeAppearanceApplicator>(true)!=null)
                {
                    var staging=new GameObject("SRMP appearance staging");
                    staging.SetActive(false);
                    try
                    {
                        var preview=UnityEngine.Object.Instantiate(source,staging.transform,false);
                        foreach(var script in preview.GetComponentsInChildren<MonoBehaviour>(true))
                            if(!(script is SlimeAppearanceApplicator) && !(script is RubberBoneEffect))
                                UnityEngine.Object.DestroyImmediate(script);
                        foreach(var collider in preview.GetComponentsInChildren<Collider>(true))collider.enabled=false;
                        foreach(var rb in preview.GetComponentsInChildren<Rigidbody>(true))
                        {rb.isKinematic=true;rb.detectCollisions=false;}
                        foreach(var audio in preview.GetComponentsInChildren<AudioSource>(true))
                        {audio.playOnAwake=false;audio.enabled=false;}
                        preview.SetActive(true);
                        staging.SetActive(true);
                        visible=CopyRenderers(preview,root,assets);
                    }
                    catch(System.Exception error)
                    {
                        if(missingVisuals.Add(species))Debug.LogWarning("[SRMP] Slime model unavailable for "+species+": "+error.Message);
                    }
                    finally{staging.SetActive(false);UnityEngine.Object.Destroy(staging);}
                }
            }
            if(visible==0 && !Application.isBatchMode)
            {
                var shape=GameObject.CreatePrimitive(Identifiable.IsPlort(species)?PrimitiveType.Cube:PrimitiveType.Sphere);
                shape.name="SRMP 3D placeholder";
                shape.GetComponent<Collider>().enabled=false;
                UnityEngine.Object.Destroy(shape.GetComponent<Collider>());
                shape.transform.SetParent(root.transform,false);
                shape.transform.localScale=Identifiable.IsSlime(species)?new Vector3(.86f,.69f,.86f):Vector3.one*.36f;
                var material=new Material(shape.GetComponent<MeshRenderer>().sharedMaterial);
                material.color=Identifiable.IsSlime(species)?new Color(.83f,.44f,.56f):new Color(.85f,.66f,.38f);
                shape.GetComponent<MeshRenderer>().sharedMaterial=material;
                assets.Materials.Add(material);
            }
            return root;
        }

        private static readonly HashSet<Identifiable.Id> missingVisuals=new HashSet<Identifiable.Id>();

        private static int CopyRenderers(GameObject prefab,GameObject root,ReplicaResources assets)
        {
            int visible=0;
            if (prefab != null)
            {
                var app=prefab.GetComponentInChildren<SlimeAppearanceApplicator>(true);
                var face=app==null || app.Appearance==null ? null : app.Appearance.Face;
                foreach (Renderer source in prefab.GetComponentsInChildren<Renderer>(!prefab.activeInHierarchy))
                {
                    var node = source.transform;
                    while(node != prefab.transform && node.gameObject.activeSelf)node=node.parent;
                    if(node!=prefab.transform)continue;
                    if (!source.enabled || source.sharedMaterial == null || source.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly) continue;
                    Mesh mesh;
                    bool baked = false;
                    var skin = source as SkinnedMeshRenderer;
                    if (skin != null && skin.sharedMesh != null)
                    {
                        if (prefab.scene.IsValid())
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
                    var target = CopyMeshTransform(root.transform,prefab.transform,source.transform);
                    target.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var renderer = target.gameObject.AddComponent<MeshRenderer>();
                    var materials=source.sharedMaterials;
                    renderer.sharedMaterials = materials;
                    if(face!=null)assets.BindFace(renderer,face,materials);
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
            return visible;
        }

        private static Transform CopyMeshTransform(Transform parent, Transform prefab, Transform source)
        {
            var child = new GameObject(source.name).transform;
            child.SetParent(parent, false);
            child.localPosition = prefab.InverseTransformPoint(source.position);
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
            foreach (Mirror mirror in mirrors.Values) mirror.Render(now,Time.unscaledDeltaTime);
        }

        internal void MarkPull(long id,float now)
        {
            Mirror mirror;
            if (mirrors.TryGetValue(id,out mirror)) mirror.PulledUntil=now+.22f;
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
            float t=(Time.realtimeSinceStartup-began)/.145f;
            if (nozzle==null || t>=1) { Destroy(gameObject); return; }
            transform.position=Vector3.Lerp(start,nozzle.position,t*(.65f+.35f*t));
            transform.localScale=size*(1f-t*t);
        }
    }

    public sealed class ReplicaResources : MonoBehaviour
    {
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
            if(faceMesh==null || face==null || code==lastExpression)return false;
            lastExpression=code;
            var state=face.GetExpressionFace((SlimeFace.SlimeExpression)code);
            if(state.Eyes==null || state.Mouth==null)return false;
            slots[slots.Length-2]=state.Eyes;
            slots[slots.Length-1]=state.Mouth;
            faceMesh.sharedMaterials=slots;
            return true;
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
