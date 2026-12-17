using UnityEngine;

namespace SlimeRancherMultiplayer
{
    // A fast shot can land on the solid body before the mouth trigger fires.
    // The host game checks diet, favorite foods and already-consumed actors.
    internal sealed class GuestMeal : MonoBehaviour
    {
        private Rigidbody body;
        private CollisionDetectionMode previous;
        private void Awake()
        {
            body = GetComponent<Rigidbody>();
            previous = body.collisionDetectionMode;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            Destroy(this, 2f);
        }

        private void OnDestroy()
        {
            if (body != null && body.collisionDetectionMode == CollisionDetectionMode.ContinuousDynamic)
                body.collisionDetectionMode = previous;
        }

        private void OnCollisionEnter(Collision hit)
        {
            var eat = hit.collider.GetComponentInParent<GordoEat>();
            if (eat == null || !eat.isActiveAndEnabled) return;
            var food = GetComponent<Collider>();
            if (food != null && eat.MaybeEat(food)) Destroy(this);
        }
    }
}
