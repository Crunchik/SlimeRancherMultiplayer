using UnityEngine;

namespace SlimeRancherMultiplayer
{
    // Playback follows the sender's cadence even when Steam delivers several updates at once.
    internal sealed class MotionTrack
    {
        private struct Key
        {
            internal float At;
            internal Vector3 Point, Velocity;
            internal Quaternion Rotation;
        }
        private readonly Key[] keys = new Key[10];
        private int count;
        private uint stamp;
        private float clock;
        private readonly float delay;
        internal MotionTrack(float seconds) { delay = seconds; }

        internal void Reset(){count=0;}

        internal void Push(uint millis, float now, Vector3 position, Quaternion rotation, Vector3 velocity)
        {
            float step = unchecked((int)(millis - stamp)) * .001f;
            if (count == 0 || step > .5f || step < 0 || now - clock > .6f ||
                (position - keys[count-1].Point).sqrMagnitude > 36f)
            {
                count = 0;
                clock = now;
            }
            else if (step == 0) count--;
            else
            {
                clock += step;
                // Slow phase correction, never run the playhead backwards on a packet burst.
                clock += Mathf.Clamp(now-clock, -step*.08f, step*.025f);
                if (Mathf.Abs(now-clock) > .27f) { clock = now; count = 0; }
            }
            stamp = millis;
            if (count == keys.Length) { System.Array.Copy(keys,1,keys,0,count-1); count--; }
            keys[count++] = new Key { At=clock, Point=position, Rotation=rotation, Velocity=velocity };
        }

        internal void Sample(float now, out Vector3 position, out Quaternion rotation)
        {
            Vector3 velocity;
            Sample(now, out position, out rotation, out velocity);
        }

        internal void Sample(float now, out Vector3 position, out Quaternion rotation, out Vector3 velocity)
        {
            velocity = Vector3.zero;
            if (count == 0)
            {
                position = Vector3.zero;
                rotation = Quaternion.identity;
                return;
            }
            float t = now - delay;
            Key a = keys[0];
            position = a.Point;
            rotation = a.Rotation;
            if (t <= a.At) return;
            for (int i=1;i<count;i++)
            {
                Key b=keys[i];
                if (t > b.At) { a=b; continue; }
                float dt = Mathf.Max(.0001f,b.At-a.At);
                float u = Mathf.Clamp01((t-a.At)/dt);
                Vector3 chord = b.Point-a.Point;
                float length = chord.magnitude;
                Vector3 v0 = Tangent(a.Velocity*dt,chord,length);
                Vector3 v1 = Tangent(b.Velocity*dt,chord,length);
                position = a.Point + chord*(u*u*(3-2*u)) + u*(1-u)*((1-u)*v0-u*v1);
                rotation = Quaternion.Slerp(a.Rotation,b.Rotation,u);
                velocity = Vector3.Lerp(a.Velocity, b.Velocity, u);
                return;
            }
            // Only coast briefly on missing samples, and brake to a stop.
            float drift=Mathf.Clamp(t-a.At,0,.06f);
            Vector3 coast = count < 2 ? Vector3.zero : Tangent(a.Velocity, a.Point-keys[count-2].Point,
                (a.Point-keys[count-2].Point).magnitude / Mathf.Max(.001f,a.At-keys[count-2].At));
            position=a.Point+coast*(drift*(1-drift/.12f));
            rotation=a.Rotation;
            velocity = a.Velocity * (1f - drift / .06f);
        }

        private static Vector3 Tangent(Vector3 v,Vector3 direction,float length)
        {
            return Vector3.Dot(v,direction)<=0 ? Vector3.zero : Vector3.ClampMagnitude(v,length*1.35f);
        }
    }
}
