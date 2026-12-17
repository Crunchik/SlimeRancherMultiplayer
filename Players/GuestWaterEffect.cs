using UnityEngine;

namespace SlimeRancherMultiplayer
{
    // Visual-only ballistic water droplet + real DestroyOnTouching splash FX for remote & guest water sprays.
    public sealed class GuestWaterEffect : MonoBehaviour
    {
        private static readonly System.Reflection.FieldInfo DestroyFxField =
            HarmonyLib.AccessTools.Field(typeof(DestroyOnTouching), "destroyFX");

        private Vector3 velocity;
        private float expiresAt;
        private GameObject splashPrefab;
        private Material ownedMaterial;
        private bool splashed;

        internal static void Spawn(Vector3 origin, Vector3 vel, Identifiable.Id liquidId)
        {
            if (Application.isBatchMode) return;
            var lookup = GameContext.Instance == null ? null : GameContext.Instance.LookupDirector;
            GameObject prefab = lookup == null ? null : lookup.GetPrefab(liquidId);
            if (prefab == null && lookup != null) prefab = lookup.GetPrefab(Identifiable.Id.WATER_LIQUID);

            var root = new GameObject("SRMP WaterDrop");
            root.transform.position = origin;
            if (vel.sqrMagnitude > 0.01f) root.transform.rotation = Quaternion.LookRotation(vel.normalized);

            GameObject splash = null;
            bool copiedVisual = false;
            if (prefab != null)
            {
                var dot = prefab.GetComponentInChildren<DestroyOnTouching>(true);
                if (dot != null && DestroyFxField != null)
                    splash = DestroyFxField.GetValue(dot) as GameObject;

                var staging = new GameObject("SRMP water staging");
                staging.SetActive(false);
                try
                {
                    var clone = Instantiate(prefab, staging.transform, false);
                    foreach (var mb in clone.GetComponentsInChildren<MonoBehaviour>(true)) DestroyImmediate(mb);
                    foreach (var col in clone.GetComponentsInChildren<Collider>(true)) DestroyImmediate(col);
                    foreach (var rb in clone.GetComponentsInChildren<Rigidbody>(true)) DestroyImmediate(rb);
                    foreach (var au in clone.GetComponentsInChildren<AudioSource>(true)) { au.playOnAwake = false; au.enabled = false; }
                    clone.transform.SetParent(root.transform, false);
                    clone.transform.localPosition = Vector3.zero;
                    clone.transform.localRotation = Quaternion.identity;
                    clone.SetActive(true);
                    foreach (var ps in clone.GetComponentsInChildren<ParticleSystem>(true))
                    {
                        var main = ps.main;
                        main.simulationSpace = ParticleSystemSimulationSpace.World;
                        ps.Play(true);
                        copiedVisual = true;
                    }
                    if (clone.GetComponentInChildren<Renderer>(true) != null) copiedVisual = true;
                }
                catch { }
                finally { Destroy(staging); }
            }

            Material createdMat = null;
            if (!copiedVisual)
            {
                var drop = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Destroy(drop.GetComponent<Collider>());
                drop.transform.SetParent(root.transform, false);
                drop.transform.localScale = Vector3.one * 0.24f;
                createdMat = new Material(drop.GetComponent<MeshRenderer>().sharedMaterial);
                createdMat.color = liquidId == Identifiable.Id.MAGIC_WATER_LIQUID
                    ? new Color(0.52f, 0.94f, 1f, 0.9f)
                    : new Color(0.22f, 0.72f, 0.98f, 0.85f);
                drop.GetComponent<MeshRenderer>().sharedMaterial = createdMat;
            }

            var fx = root.AddComponent<GuestWaterEffect>();
            fx.velocity = vel;
            fx.expiresAt = Time.realtimeSinceStartup + 2.2f;
            fx.splashPrefab = splash;
            fx.ownedMaterial = createdMat;
        }

        private void OnDestroy()
        {
            if (ownedMaterial != null) Destroy(ownedMaterial);
        }

        private void Update()
        {
            float now = Time.realtimeSinceStartup;
            if (splashed || now >= expiresAt) { Destroy(gameObject); return; }
            float dt = Mathf.Clamp(Time.deltaTime, 0f, 0.05f);
            if (dt <= 0f) return;
            Vector3 nextVel = velocity + Physics.gravity * dt;
            Vector3 step = (velocity + nextVel) * (0.5f * dt);
            float dist = step.magnitude;
            if (dist > 0.001f)
            {
                RaycastHit hit;
                if (Physics.Raycast(transform.position, step / dist, out hit, dist + 0.12f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    if (hit.transform.GetComponentInParent<RemoteBody>() == null &&
                        (SceneContext.Instance == null || SceneContext.Instance.Player == null ||
                         !hit.transform.IsChildOf(SceneContext.Instance.Player.transform)))
                    {
                        SplashAt(hit.point, Quaternion.LookRotation(hit.normal));
                        return;
                    }
                }
            }
            transform.position += step;
            velocity = nextVel;
            if (velocity.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(velocity.normalized);
        }

        private void SplashAt(Vector3 point, Quaternion rot)
        {
            splashed = true;
            if (splashPrefab != null) SRBehaviour.SpawnAndPlayFX(splashPrefab, point, rot);
            Destroy(gameObject);
        }
    }
}
