namespace SlimeRancherMultiplayer
{
    internal sealed class RanchLink
    {
        private const float OfferLifetime = 7f;
        private ulong offered;
        private float expiresAt;
        private bool acknowledged;
        private bool snapshotReceived;
        private float lastComplete, retryAt;
        private const float RefreshDelay = 1.25f;

        internal bool IsSynchronized { get { return acknowledged && snapshotReceived; } }
        internal ulong CurrentOffer(float now) { return now < expiresAt ? offered : 0; }

        internal void Offer(ulong session, float now)
        {
            if (offered != session) LoseBaseline();
            offered = session;
            expiresAt = now + OfferLifetime;
        }

        internal void Stop(ulong session)
        {
            if (offered == session) Reset();
        }

        internal void Acknowledge() { acknowledged = true; }
        // Partial updates move individual actors but cannot confirm which actors are gone.
        internal void SetSnapshot(float now)
        {
            snapshotReceived = true;
            lastComplete = now;
            retryAt = now + RefreshDelay;
        }

        internal bool Refreshing(float now)
        {
            return IsSynchronized && now - lastComplete >= RefreshDelay;
        }

        internal bool RequestRefresh(float now)
        {
            if (!Refreshing(now) || now < retryAt) return false;
            retryAt = now + RefreshDelay;
            return true;
        }

        internal void LoseBaseline()
        {
            acknowledged = false;
            snapshotReceived = false;
        }

        internal void Reset()
        {
            offered = 0;
            expiresAt = 0;
            LoseBaseline();
        }
    }
}
