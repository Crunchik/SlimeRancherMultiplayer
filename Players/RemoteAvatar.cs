using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed class RemoteAvatar
    {
        private const float ModelScale = 0.8f;
        private static GameObject cachedTemplate;

        private readonly GameObject root;
        private readonly AvatarMotion motion;
        internal readonly string Name;
        internal readonly CapsuleCollider Hitbox;
        internal byte Region { get; private set; }
        internal bool Here
        {
            get { var s=SceneContext.Instance; return s!=null && s.RegionRegistry!=null && Region==(byte)s.RegionRegistry.GetCurrentRegionSetId(); }
        }
        internal void SetNearby(bool show)
        {
            if(root!=null && root.activeSelf!=show)root.SetActive(show);
        }
        private Vector3 destination;
        private readonly MotionTrack track = new MotionTrack(.085f);
        private bool placed;
        internal uint Sequence { get; private set; }
        internal float LastReceived { get; private set; }
        internal Vector3 Aim;
        internal byte InputFlags;
        internal Vector3 Position { get { return destination; } }

        internal RemoteAvatar(string name)
        {
            root = new GameObject("SRMP player");
            Name=name;
            motion = BuildRancher();
            Hitbox=Contact.Rancher(root);
            var tag = new GameObject("Steam name");
            tag.transform.SetParent(root.transform, false);
            tag.transform.localPosition = Vector3.up * 2.28f;
            TextMesh text = tag.AddComponent<TextMesh>();
            text.text = name;
            text.richText = false;
            text.anchor = TextAnchor.MiddleCenter;
            text.fontSize = 42;
            text.characterSize = 0.05f;
            tag.AddComponent<AvatarNameplate>();
        }

        private AvatarMotion BuildRancher()
        {
            GameObject template = FindBeatrixTemplate();
            if (template == null) return BuildFallback();

            GameObject model = Object.Instantiate(template, root.transform, false);
            model.name = "BeatrixModel";
            model.SetActive(true);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one * ModelScale;

            SetLayerRecursively(model.transform, 0);

            foreach (Camera cam in model.GetComponentsInChildren<Camera>(true)) Object.Destroy(cam);
            foreach (Light light in model.GetComponentsInChildren<Light>(true)) Object.Destroy(light);
            foreach (Collider collider in model.GetComponentsInChildren<Collider>(true))
            {
                collider.enabled = false;
                Object.Destroy(collider);
            }

            if (SceneContext.Instance == null || SceneContext.Instance.RanchDirector == null)
                foreach (Recolorizer recolorizer in model.GetComponentsInChildren<Recolorizer>(true)) Object.Destroy(recolorizer);

            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                renderer.enabled = true;
                renderer.forceRenderingOff = false;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }

            foreach (Animator animator in model.GetComponentsInChildren<Animator>(true))
            {
                animator.enabled = true;
                animator.applyRootMotion = false;
                animator.updateMode = AnimatorUpdateMode.Normal;
                animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            }

            AvatarMotion driver = model.AddComponent<AvatarMotion>();
            driver.Bind(root.transform, model.transform, CreateRemoteVacCone(root.transform));
            return driver;
        }

        private static Transform CreateRemoteVacCone(Transform avatarRoot)
        {
            if (Application.isBatchMode || SceneContext.Instance == null || SceneContext.Instance.Player == null) return null;
            WeaponVacuum vac = SceneContext.Instance.Player.GetComponentInChildren<WeaponVacuum>();
            if (vac == null || vac.vacFX == null) return null;

            var anchor = new GameObject("RemoteVacAnchor").transform;
            anchor.SetParent(avatarRoot, false);
            anchor.localPosition = new Vector3(0.52f, 1.50f, 0.42f);
            anchor.localRotation = Quaternion.identity;

            GameObject cone = Object.Instantiate(vac.vacFX, anchor, false);
            cone.name = "RemoteVacCone";
            cone.transform.localPosition = Vector3.zero;
            cone.transform.localRotation = Quaternion.Euler(90f, 0f, 0f) * Quaternion.Euler(0f, 90f, 0f);
            cone.transform.localScale = new Vector3(0.45f, 0.42f, 0.45f);
            SetLayerRecursively(cone.transform, 0);

            foreach (Collider c in cone.GetComponentsInChildren<Collider>(true)) Object.Destroy(c);
            foreach (Rigidbody rb in cone.GetComponentsInChildren<Rigidbody>(true)) Object.Destroy(rb);
            foreach (Joint j in cone.GetComponentsInChildren<Joint>(true)) Object.Destroy(j);
            foreach (TrackCollisions tc in cone.GetComponentsInChildren<TrackCollisions>(true)) Object.Destroy(tc);
            foreach (SiloActivator sa in cone.GetComponentsInChildren<SiloActivator>(true)) Object.Destroy(sa);
            foreach (Animator anim in cone.GetComponentsInChildren<Animator>(true))
            {
                anim.enabled = true;
                anim.applyRootMotion = false;
            }
            foreach (Renderer r in cone.GetComponentsInChildren<Renderer>(true))
            {
                r.enabled = true;
                r.forceRenderingOff = false;
            }

            cone.SetActive(false);
            return anchor;
        }

        private static GameObject FindBeatrixTemplate()
        {
            if (cachedTemplate != null) return cachedTemplate;
            foreach (RanchHouseUI ui in Resources.FindObjectsOfTypeAll<RanchHouseUI>())
            {
                if (ui == null || ui.beatrixPrefab == null) continue;
                Transform beatrix = ui.beatrixPrefab.transform.Find("Beatrix");
                if (beatrix != null)
                {
                    cachedTemplate = beatrix.gameObject;
                    return cachedTemplate;
                }
            }
            foreach (UIActivator activator in Object.FindObjectsOfType<UIActivator>())
            {
                if (activator == null || activator.uiPrefab == null) continue;
                RanchHouseUI ui = activator.uiPrefab.GetComponent<RanchHouseUI>();
                if (ui == null || ui.beatrixPrefab == null) continue;
                Transform beatrix = ui.beatrixPrefab.transform.Find("Beatrix");
                if (beatrix != null)
                {
                    cachedTemplate = beatrix.gameObject;
                    return cachedTemplate;
                }
            }
            GameObject menu = GameObject.Find("BeatrixMainMenu");
            if (menu != null) cachedTemplate = menu;
            return cachedTemplate;
        }

        private static void SetLayerRecursively(Transform node, int layer)
        {
            node.gameObject.layer = layer;
            for (int i = 0; i < node.childCount; i++)
                SetLayerRecursively(node.GetChild(i), layer);
        }

        private AvatarMotion BuildFallback()
        {
            var marker = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            Collider collider = marker.GetComponent<Collider>();
            if (collider != null)
            {
                collider.enabled = false;
                Object.Destroy(collider);
            }
            marker.transform.SetParent(root.transform, false);
            marker.transform.localPosition = Vector3.up * 0.9f;
            marker.transform.localScale = new Vector3(0.55f, 0.9f, 0.55f);
            return null;
        }

        internal void Apply(WorldFrame frame, float now)
        {
            if(Region!=frame.Region){track.Reset();placed=false;}
            Region=frame.Region;
            Aim = Quaternion.Euler(frame.Pitch,frame.Yaw,0)*Vector3.forward;
            InputFlags = frame.Flags;
            destination = new Vector3(frame.X, frame.Y, frame.Z);
            var rotation = Quaternion.Euler(0, frame.Yaw, 0);
            track.Push(frame.Stamp, now, destination, rotation, new Vector3(frame.VX, frame.VY, frame.VZ));
            if (!placed || (root.transform.position - destination).sqrMagnitude > 36f)
                root.transform.SetPositionAndRotation(destination, rotation);
            placed = true;
            Sequence = frame.Sequence;
            LastReceived = now;
            if (motion != null) motion.SetState(frame.Pitch, frame.Flags);
        }

        internal void Interpolate(float deltaTime, float now)
        {
            if (!placed || root == null) return;
            Vector3 position;
            Quaternion rotation;
            track.Sample(now, out position, out rotation);
            Vector3 travel = position - root.transform.position;
            root.transform.SetPositionAndRotation(position, rotation);
            if (motion == null) return;
            if (now - LastReceived > .35f) motion.SetState(0, PoseFlags.Grounded);
            motion.Step(deltaTime, deltaTime < .0001f || travel.sqrMagnitude > 4f ? Vector3.zero : travel / deltaTime);
        }

        internal void Remove() { if (root != null) { root.SetActive(false); Object.Destroy(root); } }
    }

    public sealed class AvatarMotion : MonoBehaviour
    {
        private Transform avatarRoot;
        private Transform modelRoot;
        private Transform pelvis, spine1, spine2, head;
        private Transform leftHip, rightHip, leftKnee, rightKnee, leftAnkle, rightAnkle;
        private Transform vacAnchor;
        private GameObject vacConeObj;
        private float stridePhase;
        private float smoothedSpeed;
        private float walkBlend;
        private float airBlend;
        private float smoothedPitch;
        private Vector3 strideDirection = Vector3.forward;
        private Transform wrist, barrel, spiral, shoulder, elbow, headTip;
        private Transform[] driven;
        private Quaternion[] original;
        private bool modified;
        private float aimBlend;
        private bool grounded = true, thrust;
        private float power;
        private Material exhaustMaterial;
        private readonly LineRenderer[] jets = new LineRenderer[2];

        private void UpdateExhaust()
        {
            if (power < .001f)
            {
                foreach (var jet in jets) if (jet != null) jet.enabled = false;
                return;
            }
            if (exhaustMaterial == null)
            {
                var shader = Shader.Find("Sprites/Default");
                if (shader == null) return;
                exhaustMaterial = new Material(shader);
            }
            for (int i=0;i<jets.Length;i++)
            {
                float side = i==0 ? -1f : 1f;
                var jet = jets[i];
                if (jet == null)
                {
                    jet = jets[i] = new GameObject("SRMP jet").AddComponent<LineRenderer>();
                    jet.transform.SetParent(avatarRoot,false);
                    jet.sharedMaterial = exhaustMaterial;
                    jet.useWorldSpace = false;
                    jet.positionCount = 3;
                    jet.numCapVertices = 5;
                    jet.startColor = new Color(.88f,1f,1f,.96f);
                    var gradient = new Gradient();
                    gradient.SetKeys(new[]{new GradientColorKey(Color.white,0f),new GradientColorKey(new Color(.2f,1f,1f),.32f),new GradientColorKey(new Color(.05f,.52f,1f),1f)},
                        new[]{new GradientAlphaKey(1f,0f),new GradientAlphaKey(.91f,.52f),new GradientAlphaKey(0f,1f)});
                    jet.colorGradient = gradient;
                    jet.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    jet.receiveShadows = false;
                }
                jet.enabled = true;
                var start = new Vector3(side*.135f,1.15f,-.51f);
                float pulse = Mathf.Sin(Time.time*34f+i*2f);
                var plume = new Vector3(side*.105f,-.94f-.08f*pulse,-.37f) * power;
                jet.startWidth = (.155f+.012f*pulse)*power;
                jet.endWidth = .018f*power;
                jet.SetPosition(0,start);
                jet.SetPosition(1,start+plume*.42f);
                jet.SetPosition(2,start+plume);
            }
        }

        private void OnDestroy()
        {
            if (exhaustMaterial != null) Object.Destroy(exhaustMaterial);
        }
        private bool vacuuming;
        private bool sprinting;
        private bool wasShooting;
        private float targetPitch;

        internal void Bind(Transform root, Transform model, Transform vacConeAnchor)
        {
            avatarRoot = root;
            modelRoot = model;
            pelvis = FindBone(model, "MainHipJ");
            spine1 = FindBone(model, "Spine01J");
            spine2 = FindBone(model, "Spine02J");
            head = FindBone(model, "HeadJ");
            leftHip = FindBone(model, "lHipJ");
            rightHip = FindBone(model, "rHipJ");
            leftKnee = FindBone(model, "lKneeJ");
            rightKnee = FindBone(model, "rKneeJ");
            leftAnkle = FindBone(model, "lAnkleJ");
            rightAnkle = FindBone(model, "rAnkleJ");
            headTip = FindBone(model,"HeadTipJ");
            wrist = FindBone(model, "rWristJ");
            shoulder = FindBone(model, "lShoulderJ");
            elbow = FindBone(model, "rElbowJ");
            barrel = FindBone(model, "bone_barrel");
            spiral = FindBone(model, "bone_spiral");
            driven = new[]{ pelvis, spine1, spine2, head, leftHip, rightHip, leftKnee, rightKnee,
                leftAnkle, rightAnkle, shoulder, elbow, wrist };
            original = new Quaternion[driven.Length];
            vacAnchor = vacConeAnchor;
            if (vacAnchor != null && vacAnchor.childCount > 0) vacConeObj = vacAnchor.GetChild(0).gameObject;
        }

        internal void SetState(float pitch, byte flags)
        {
            targetPitch = Mathf.Clamp(pitch, -75f, 75f);
            vacuuming = (flags & PoseFlags.Vacuuming) != 0;
            bool shooting = (flags & PoseFlags.Shooting) != 0;
            thrust = (flags & PoseFlags.Jetpack) != 0;
            grounded = !thrust && (flags & PoseFlags.Grounded) != 0;
            sprinting = (flags & PoseFlags.Sprinting) != 0;

            if (vacConeObj != null && vacConeObj.activeSelf != vacuuming)
            {
                vacConeObj.SetActive(vacuuming);
                if (vacuuming)
                    foreach (ParticleSystem fx in vacConeObj.GetComponentsInChildren<ParticleSystem>())
                        fx.Play(false);
            }

            if (shooting && !wasShooting && vacAnchor != null && SceneContext.Instance != null && SceneContext.Instance.Player != null)
            {
                WeaponVacuum vac = SceneContext.Instance.Player.GetComponentInChildren<WeaponVacuum>();
                if (vac != null && vac.shootFX != null)
                    SRBehaviour.SpawnAndPlayFX(vac.shootFX, vacAnchor.position, vacAnchor.rotation);
            }
            wasShooting = shooting;
        }

        internal void Step(float deltaTime, Vector3 worldVelocity)
        {
            var planar = avatarRoot.InverseTransformDirection(worldVelocity);
            planar.y = 0;
            float speed = Mathf.Min(planar.magnitude, 16f);
            float blend = 1f - Mathf.Exp(-16f * deltaTime);
            smoothedSpeed = Mathf.Lerp(smoothedSpeed, speed, blend);
            if (speed > .12f) strideDirection = Vector3.Lerp(strideDirection, planar.normalized, blend);
            walkBlend = Mathf.MoveTowards(walkBlend, grounded ? Mathf.InverseLerp(.12f, 1.5f, smoothedSpeed) : 0f, deltaTime * 7f);
            power = Mathf.MoveTowards(power, thrust ? 1f : 0f, deltaTime * (thrust ? 8f : 6f));
            UpdateExhaust();
            airBlend = Mathf.MoveTowards(airBlend, grounded ? 0f : 1f, deltaTime * 8f);
            smoothedPitch = Mathf.Lerp(smoothedPitch, targetPitch, blend);
            aimBlend = Mathf.MoveTowards(aimBlend, vacuuming || wasShooting ? 1f : 0f, deltaTime * 9f);
            if (grounded && speed > .12f)
            {
                float cycle = Mathf.Lerp(1.05f, 2.85f, Mathf.InverseLerp(1f, 7f, smoothedSpeed));
                stridePhase = Mathf.Repeat(stridePhase + Mathf.Min(3.2f, speed / cycle) * deltaTime, 1f);
            }
        }

        private static Transform FindBone(Transform current, string name)
        {
            if (current.name == name) return current;
            for (int i = 0; i < current.childCount; i++)
            {
                Transform found = FindBone(current.GetChild(i), name);
                if (found != null) return found;
            }
            return null;
        }

        // Undo only the procedural layer before Unity evaluates the original idle clip.
        private void Update()
        {
            if (!modified) return;
            for (int i=0; i<driven.Length; i++)
                if (driven[i] != null) driven[i].localRotation = original[i];
            modelRoot.localPosition = Vector3.zero;
            modified = false;
        }

        private void LateUpdate()
        {
            if (avatarRoot == null || driven == null) return;
            for (int i=0; i<driven.Length; i++)
                if (driven[i] != null) original[i] = driven[i].localRotation;
            modified = true;
            Vector3 right = avatarRoot.right;
            Vector3 up = avatarRoot.up;
            float sway = Mathf.Cos(stridePhase * Mathf.PI * 2f) * walkBlend;
            float lean = sprinting ? 9f : 5f;
            modelRoot.localPosition = new Vector3(-.022f * sway, -.046f * walkBlend - .043f * sway * sway, 0);
            if (pelvis != null) pelvis.Rotate(up, 5f * sway * strideDirection.z, Space.World);
            if (spine1 != null)
            {
                spine1.Rotate(up, -8f * sway * strideDirection.z, Space.World);
                spine1.Rotate(right, lean * walkBlend * strideDirection.z + 5f * airBlend + power*(10f+4f*strideDirection.z), Space.World);
                spine1.Rotate(avatarRoot.forward, -lean * walkBlend * strideDirection.x, Space.World);
            }
            if (shoulder != null)
            {
                shoulder.Rotate(right, sway * strideDirection.z * 26f + 18f*power, Space.World);
                shoulder.Rotate(avatarRoot.forward, -22f*power, Space.World);
            }
            float active = Mathf.Max(walkBlend,airBlend,aimBlend);
            if (spine1 != null && head != null)
            {
                // Level the side lean of the menu idle while walking or aiming.
                Vector3 axis = head.position - spine1.position;
                float roll = Mathf.Atan2(Vector3.Dot(axis,right),Vector3.Dot(axis,up))*Mathf.Rad2Deg;
                spine1.Rotate(avatarRoot.forward,Mathf.Clamp(roll,-15f,15f)*active*.8f,Space.World);
            }
            if (head != null)
            {
                if (headTip != null)
                {
                    Vector3 axis = headTip.position - head.position;
                    float roll = Mathf.Atan2(Vector3.Dot(axis,right),Vector3.Dot(axis,up))*Mathf.Rad2Deg;
                    head.Rotate(avatarRoot.forward,Mathf.Clamp(roll,-24f,24f)*active,Space.World);
                }
                head.Rotate(right, smoothedPitch * .42f, Space.World);
            }
            if (spine2 != null) spine2.Rotate(right, smoothedPitch * .2f, Space.World);
            PlaceFoot(leftHip, leftKnee, leftAnkle, -1, stridePhase);
            PlaceFoot(rightHip, rightKnee, rightAnkle, 1, Mathf.Repeat(stridePhase+.5f,1f));
            Aim();
        }

        private void PlaceFoot(Transform hip, Transform knee, Transform foot, int side, float phase)
        {
            if (hip == null || knee == null || foot == null || walkBlend + airBlend < .001f) return;
            // Flat support stroke, then a raised return with zero vertical speed at contact.
            float swing = Mathf.Clamp01(2f * phase - 1f);
            float offset = phase < .5f ? 1f - phase * 4f : -Mathf.Cos(swing * Mathf.PI);
            float lift = Mathf.Sin(swing * Mathf.PI);
            float reach = Mathf.Lerp(.145f, .38f, Mathf.InverseLerp(.5f, 6f, smoothedSpeed));
            var step = new Vector3(.035f + side*.145f, .115f + lift*lift*(sprinting ? .26f : .185f), -.025f)
                + new Vector3(strideDirection.x*.63f, 0, strideDirection.z) * offset * reach;
            var target = Vector3.Lerp(foot.position, avatarRoot.TransformPoint(step), walkBlend);
            target = Vector3.Lerp(target, avatarRoot.TransformPoint(new Vector3(side*.16f,.31f-side*.055f,-.09f-side*.18f)),airBlend);
            var flying = new Vector3(side*.205f,.39f + side*.065f + .024f*Mathf.Sin(Time.time*5f+side),-.33f + side*.09f);
            target = Vector3.Lerp(target, avatarRoot.TransformPoint(flying), power);
            float a = Vector3.Distance(knee.position, hip.position);
            float b = Vector3.Distance(foot.position, knee.position);
            Vector3 axis = (target - hip.position).normalized;
            float d = Mathf.Clamp((target-hip.position).magnitude, Mathf.Abs(a-b)+.001f, a+b-.001f);
            float along = (a*a+d*d-b*b)/(2f*d);
            var pole = Vector3.ProjectOnPlane(avatarRoot.forward + avatarRoot.right * (.18f * side), axis).normalized;
            Vector3 bend = axis * along + pole * Mathf.Sqrt(Mathf.Max(0,a*a-along*along));
            Quaternion shoe = foot.rotation;
            hip.rotation = Quaternion.FromToRotation(knee.position-hip.position, bend) * hip.rotation;
            knee.rotation = Quaternion.FromToRotation(foot.position-knee.position, axis*d-bend) * knee.rotation;
            foot.rotation = Quaternion.AngleAxis(airBlend*17f + lift*walkBlend*12f, avatarRoot.right) * shoe;
        }

        private void Aim()
        {
            if (vacAnchor == null) return;
            Vector3 aim = Quaternion.AngleAxis(smoothedPitch, avatarRoot.right) * avatarRoot.forward;
            if (barrel != null && spiral != null && wrist != null)
            {
                var correction = Quaternion.FromToRotation(barrel.position - spiral.position, aim);
                if (elbow != null) elbow.rotation = Quaternion.Slerp(Quaternion.identity, correction, aimBlend * .38f) * elbow.rotation;
                correction = Quaternion.FromToRotation(barrel.position - spiral.position, aim);
                wrist.rotation = Quaternion.Slerp(Quaternion.identity, correction, aimBlend) * wrist.rotation;
                aim = (barrel.position - spiral.position).normalized;
                vacAnchor.position = barrel.position + aim * .09f;
            }
            if (aim.sqrMagnitude > .001f) vacAnchor.rotation = Quaternion.LookRotation(aim,avatarRoot.up);
        }
    }

    public sealed class AvatarNameplate : MonoBehaviour
    {
        private void LateUpdate()
        {
            Camera camera = Camera.main;
            if (camera != null) transform.rotation = camera.transform.rotation;
        }
    }
}
