using System.Collections.Generic;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    // One inventory per Steam member, retained across reconnects to this ranch session.
    internal sealed class GuestBag
    {
        internal static readonly Dictionary<ulong,GuestBag> All = new Dictionary<ulong,GuestBag>();
        internal static void Save(SRML.SR.SaveSystem.Data.CompoundDataPiece data)
        {
            var rows = new List<string>();
            foreach (var member in All)
                foreach (var item in member.Value.counts)
                    if (item.Value > 0) rows.Add(member.Key + "," + (short)item.Key + "," + item.Value);
            data.SetValue("guest_v1",string.Join(";",rows.ToArray()));
        }
        internal static void Load(SRML.SR.SaveSystem.Data.CompoundDataPiece data)
        {
            All.Clear();
            if (!data.HasPiece("guest_v1")) return;
            foreach (var row in data.GetValue<string>("guest_v1").Split(';'))
            {
                var fields=row.Split(',');
                ulong owner; short kind; byte count;
                if (fields.Length!=3 || !ulong.TryParse(fields[0],out owner) || owner==0 ||
                    !short.TryParse(fields[1],out kind) || kind<=0 || !byte.TryParse(fields[2],out count) || count==0 || count>100) continue;
                if (!All.ContainsKey(owner)) All.Add(owner,new GuestBag());
                var id=(Identifiable.Id)kind;
                if (All[owner].CanTake(id)) All[owner].counts[id]=count;
            }
        }
        internal void Reconnect() { lastRelease = 0; }
        private readonly Dictionary<Identifiable.Id, byte> counts = new Dictionary<Identifiable.Id, byte>();
        private uint revision, lastRelease;
        internal Identifiable.Id Changed;
        private static int Capacity
        {
            get
            {
                var scene=SceneContext.Instance;
                return scene==null || scene.GameModel==null ? 20 : Mathf.Clamp(scene.GameModel.GetPlayerModel().maxAmmo,20,100);
            }
        }
        internal bool CanTake(Identifiable.Id id)
        {
            byte count;
            if (!EntityMirrors.Supports(id) || Identifiable.IsLargo(id) || Identifiable.IsToy(id)) return false;
            if (counts.TryGetValue(id, out count) && count > 0) return count < Capacity;
            int occupied = 0;
            foreach (byte value in counts.Values) if (value > 0) occupied++;
            return occupied < 4;
        }
        internal bool Claim(long actor, Identifiable.Id id)
        {
            if (actor < 2 || !CanTake(id)) return false;
            byte count;
            counts.TryGetValue(id, out count);
            counts[id] = (byte)(count + 1);
            Changed = id;
            return true;
        }
        internal WorldFrame State(ulong session, Identifiable.Id id)
        {
            return new WorldFrame { Kind = WorldMessage.Inventory, Session = session, Sequence = ++revision,
                Species = (short)id, Count = counts[id] };
        }
        internal IEnumerable<WorldFrame> Snapshot(ulong session)
        {
            foreach (var item in counts) if (item.Value == 0) yield return State(session,item.Key);
            foreach (var item in counts) if (item.Value > 0) yield return State(session,item.Key);
        }
        internal bool Release(SceneContext scene, Vector3 feet, WorldFrame request, ulong shooter = 0)
        {
            var id = (Identifiable.Id)request.Species;
            byte count;
            if (!WorldFrame.IsNewer(request.Sequence,lastRelease) || !counts.TryGetValue(id,out count) || count == 0) return false;
            lastRelease = request.Sequence;
            Vector3 direction = new Vector3(request.X,request.Y,request.Z).normalized;
            Vector3 from = feet + Vector3.up * 1.35f;
            Vector3 point = from + direction * 1.15f;
            RaycastHit hit;
            if (Physics.Linecast(from,point,out hit,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
            {
                if (hit.distance < 0.45f) return false;
                point = from + direction * (hit.distance-0.32f);
            }
            var prefab = GameContext.Instance.LookupDirector.GetPrefab(id);
            if (prefab == null || prefab.GetComponent<Rigidbody>() == null) return false;
            var actor = SRBehaviour.InstantiateActor(prefab,scene.RegionRegistry.GetCurrentRegionSetId(),point,Quaternion.identity);
            if (actor == null) return false;
            counts[id] = (byte)(count - 1);
            Changed = id;
            if (shooter != 0 && Identifiable.IsSlime(id))
            {
                var vacuumable = actor.GetComponent<Vacuumable>();
                if (vacuumable != null)
                {
                    var shot = actor.AddComponent<GuestTutorialShot>();
                    shot.Shooter = shooter;
                    shot.Session = request.Session;
                    vacuumable.Launch(Vacuumable.LaunchSource.PLAYER);
                }
            }
            actor.GetComponent<Rigidbody>().velocity = direction * 15f;
            return true;
        }
        internal static bool Apply(Ammo ammo, WorldFrame frame)
        {
            var id = (Identifiable.Id)frame.Species;
            if (!EntityMirrors.Supports(id)) return false;
            int old = ammo.GetCount(id);
            if (old > frame.Count) ammo.Decrement(id, old-frame.Count);
            for (int i=old; i<frame.Count; i++)
                if (!ammo.MaybeAddToSlot(id,null)) return false;
            return ammo.GetCount(id) == frame.Count;
        }
    }
}
