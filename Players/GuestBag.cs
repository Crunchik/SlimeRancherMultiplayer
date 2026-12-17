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
        internal Vector3 LastSpawnPos, LastSpawnVel;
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
            if (Identifiable.IsLiquid(id))
            {
                var scene = SceneContext.Instance;
                if (scene == null || scene.PlayerState == null || !scene.PlayerState.HasUpgrade(PlayerState.Upgrade.LIQUID_SLOT))
                    return false;
                if (counts.TryGetValue(id, out count) && count > 0) return count < Capacity;
                // Magic water can replace normal water in the dedicated liquid tank.
                if (id == Identifiable.Id.MAGIC_WATER_LIQUID) return true;
                foreach (var item in counts)
                    if (item.Value > 0 && Identifiable.IsLiquid(item.Key) && item.Key != id) return false;
                return true;
            }
            if (!EntityMirrors.Supports(id) || EntityMirrors.IsHoldableLarge(id)) return false;
            if (counts.TryGetValue(id, out count) && count > 0) return count < Capacity;
            int occupied = 0;
            foreach (var item in counts) if (item.Value > 0 && !Identifiable.IsLiquid(item.Key)) occupied++;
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
        internal Identifiable.Id ReplacedLiquid;
        internal bool ClaimLiquid(Identifiable.Id id)
        {
            ReplacedLiquid = Identifiable.Id.NONE;
            if (!Identifiable.IsLiquid(id) || !CanTake(id)) return false;
            if (id == Identifiable.Id.MAGIC_WATER_LIQUID)
            {
                byte water;
                if (counts.TryGetValue(Identifiable.Id.WATER_LIQUID, out water) && water > 0)
                {
                    counts[Identifiable.Id.WATER_LIQUID] = 0;
                    ReplacedLiquid = Identifiable.Id.WATER_LIQUID;
                }
            }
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
            Vector3 from = feet + Vector3.up * 1.55f;
            // The shooter's remote collider must not block downward shots.
            // Still clip to the nearest solid obstacle, regardless of hit order.
            float clearance=1.15f;
            foreach(var hit in Physics.RaycastAll(from,direction,clearance,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
            {
                if(hit.transform.GetComponentInParent<RemoteBody>()!=null) continue;
                if(hit.distance<.45f) return false;
                clearance=Mathf.Min(clearance,hit.distance-.32f);
            }
            Vector3 point=from+direction*clearance;
            var prefab = GameContext.Instance.LookupDirector.GetPrefab(id);
            if (prefab == null || prefab.GetComponent<Rigidbody>() == null) return false;
            var actor = SRBehaviour.InstantiateActor(prefab,scene.RegionRegistry.GetCurrentRegionSetId(),point,Quaternion.identity);
            if (actor == null) return false;
            if (!RanchSession.AllowDupe)
            {
                counts[id] = (byte)(count - 1);
                Changed = id;
            }
            if (shooter != 0 && (Identifiable.IsSlime(id) || Identifiable.IsFood(id) || Identifiable.IsPlort(id)))
            {
                var vacuumable = actor.GetComponent<Vacuumable>();
                if (vacuumable != null)
                {
                    if (Identifiable.IsSlime(id))
                    {
                        var shot = actor.AddComponent<GuestTutorialShot>();
                        shot.Shooter = shooter;
                        shot.Session = request.Session;
                    }
                    else if (Identifiable.IsFood(id))
                    {
                        actor.AddComponent<GuestMeal>();
                    }
                    vacuumable.Launch(Vacuumable.LaunchSource.PLAYER);
                }
            }
            float speed = 18f;
            var hostVac = scene.Player == null ? null : scene.Player.GetComponentInChildren<WeaponVacuum>();
            if (hostVac != null && hostVac.ejectSpeed > 1f) speed = hostVac.ejectSpeed;
            if (Identifiable.IsLiquid(id)) speed *= 0.85f;
            Vector3 velocity = direction * speed;
            actor.GetComponent<Rigidbody>().velocity = velocity;
            LastSpawnPos = point;
            LastSpawnVel = velocity;
            return true;
        }
        internal static bool Apply(Ammo ammo, WorldFrame frame)
        {
            var id = (Identifiable.Id)frame.Species;
            if (!EntityMirrors.Supports(id) && !Identifiable.IsLiquid(id)) return false;
            int old = ammo.GetCount(id);
            if (old > frame.Count) ammo.Decrement(id, old-frame.Count);
            for (int i=old; i<frame.Count; i++)
                if (!ammo.MaybeAddToSlot(id,null)) return false;
            return ammo.GetCount(id) == frame.Count;
        }
    }
}
