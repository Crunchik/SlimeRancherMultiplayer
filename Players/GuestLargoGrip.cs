using UnityEngine;

namespace SlimeRancherMultiplayer
{
    // Authoritative host-side nozzle grip for guest-held Largos, Crates, Toys, Tarr, and Kookadoba Balls.
    // Uses Vacuumable.hold() so slime AI, gravity, and biting pause cleanly just like the host's WeaponVacuum.
    internal sealed class GuestLargoGrip : MonoBehaviour
    {
        private RemoteAvatar owner;
        private Rigidbody body;
        private Vacuumable vac;
        private float until;
        private float holdDist = 1.75f;
        private bool holding;
        private bool faceOwner;

        internal bool IsOwnedBy(RemoteAvatar player)
        {
            return owner == player && Time.realtimeSinceStartup < until;
        }

        internal bool TryPull(RemoteAvatar player, Rigidbody target, Vacuumable vacuum)
        {
            if (owner != null && owner != player && Time.realtimeSinceStartup < until) return false;
            if (vacuum != null && vacuum.isHeld() && !holding) return false;
            owner = player;
            body = target;
            vac = vacuum;
            until = Time.realtimeSinceStartup + .30f;

            var ident = target != null ? target.GetComponent<Identifiable>() : null;
            faceOwner = ident != null && Identifiable.IsSlime(ident.id);
            float radius = 0.55f;
            var col = target != null ? target.GetComponent<Collider>() : null;
            if (col == null && target != null) col = target.GetComponentInChildren<Collider>();
            if (col != null && col.enabled)
                radius = Mathf.Clamp(Mathf.Max(col.bounds.extents.x, Mathf.Max(col.bounds.extents.y, col.bounds.extents.z)), 0.32f, 1.05f);
            holdDist = Mathf.Clamp(radius + 1.15f, 1.45f, 2.25f);

            // Immediate pull response on the frame the packet arrives.
            if (body != null && !body.isKinematic && owner != null)
            {
                Vector3 anchor = ComputeAnchor();
                Vector3 offset = anchor - body.worldCenterOfMass;
                if (!holding && offset.sqrMagnitude <= 6.25f) BeginHold();
                if (!holding)
                {
                    Vector3 desired = Vector3.ClampMagnitude(offset * 14f, 24f);
                    body.velocity = Vector3.MoveTowards(body.velocity, desired, 160f * .02f);
                }
            }
            return true;
        }

        internal bool Launch(RemoteAvatar player, Vector3 direction, float speed)
        {
            if (owner != player || body == null || vac == null || body.isKinematic) return false;
            if (direction.sqrMagnitude < 0.01f) direction = owner.Aim;
            direction.Normalize();
            EndHold();
            vac.PreventCaptureFor(.45f);
            vac.Launch(Vacuumable.LaunchSource.PLAYER);
            Vector3 eye = owner.Position + Vector3.up * 1.55f;
            Vector3 safePos = ClampToWorld(eye, direction, holdDist);
            if ((body.position - eye).sqrMagnitude < 16f)
                body.MovePosition(Vector3.Lerp(body.position, safePos, 0.5f));
            body.velocity = direction * Mathf.Clamp(speed, 18f, 35f);
            body.angularVelocity = Vector3.zero;
            Destroy(this);
            return true;
        }

        internal void Drop(RemoteAvatar player)
        {
            if (owner != player) return;
            EndHold();
            Destroy(this);
        }

        private void BeginHold()
        {
            if (holding || vac == null) return;
            holding = true;
            vac.hold();
        }

        private void EndHold()
        {
            if (!holding) return;
            holding = false;
            if (vac != null) vac.release();
        }

        private Vector3 ComputeAnchor()
        {
            Vector3 eye = owner.Position + Vector3.up * 1.55f;
            Vector3 dir = owner.Aim.sqrMagnitude > 0.01f ? owner.Aim.normalized : Vector3.forward;
            return ClampToWorld(eye, dir, holdDist);
        }

        private Vector3 ClampToWorld(Vector3 eye, Vector3 dir, float distance)
        {
            float clear = distance;
            foreach (var hit in Physics.RaycastAll(eye, dir, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (hit.transform.IsChildOf(transform) || hit.transform.GetComponentInParent<RemoteBody>() != null) continue;
                var other = hit.transform.GetComponentInParent<Identifiable>();
                if (other != null) continue;
                clear = Mathf.Min(clear, Mathf.Max(0.65f, hit.distance - 0.45f));
            }
            return eye + dir * clear;
        }

        private void FixedUpdate()
        {
            if (owner == null || body == null || vac == null || body.isKinematic ||
                Time.realtimeSinceStartup >= until || !owner.Here || vac.isCaptive() ||
                (!holding && vac.isHeld()))
            {
                Destroy(this);
                return;
            }
            Vector3 eye = owner.Position + Vector3.up * 1.55f;
            if ((eye - body.worldCenterOfMass).sqrMagnitude > 225f)
            {
                Destroy(this);
                return;
            }
            Vector3 anchor = ComputeAnchor();
            Vector3 offset = anchor - body.worldCenterOfMass;
            if (!holding && offset.sqrMagnitude <= 6.25f) BeginHold();
            if (holding)
            {
                // Tight, critically-damped tracking right on the nozzle with no gravity sag.
                body.velocity = Vector3.ClampMagnitude(offset * 22f, 28f);
                body.angularVelocity *= 0.65f;
                if (faceOwner)
                {
                    Vector3 toPlayer = eye - body.position;
                    toPlayer.y *= 0.35f;
                    if (toPlayer.sqrMagnitude > 0.01f)
                    {
                        Quaternion targetRot = Quaternion.LookRotation(toPlayer.normalized, Vector3.up);
                        body.MoveRotation(Quaternion.Slerp(body.rotation, targetRot, 1f - Mathf.Exp(-14f * Time.fixedDeltaTime)));
                    }
                }
            }
            else
            {
                vac.Pending = true;
                Vector3 desired = Vector3.ClampMagnitude(offset * 14f, 24f);
                body.velocity = Vector3.MoveTowards(body.velocity, desired, 160f * Time.fixedDeltaTime)
                    - Physics.gravity * Time.fixedDeltaTime * 0.65f;
            }
        }

        private void OnDestroy()
        {
            EndHold();
        }
    }
}
