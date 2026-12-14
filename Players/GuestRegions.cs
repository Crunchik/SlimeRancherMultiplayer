using System.Collections.Generic;
using MonomiPark.SlimeRancher.Regions;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    // One extra reference per region for the union of guest footprints. The game's
    // own RegionLoader continues to manage the host, including the shared cells.
    internal sealed class GuestRegions
    {
        private readonly HashSet<Region> held=new HashSet<Region>();
        private readonly HashSet<Region> wanted=new HashSet<Region>();
        private List<Region> hits=new List<Region>(32);
        private readonly List<Region> release=new List<Region>();
        private int current=-1;
        internal void Begin(SceneContext scene)
        {
            int id=(int)scene.RegionRegistry.GetCurrentRegionSetId();
            // The game zeros both counters on a region-set switch.
            if(id!=current){held.Clear(); current=id;}
            wanted.Clear();
        }
        internal void Include(SceneContext scene,Vector3 position)
        {
            scene.RegionRegistry.GetContaining(ref hits,new Bounds(position,new Vector3(112,100,112)));
            foreach(var region in hits) if(region!=null && region.root!=null)wanted.Add(region);
        }
        internal void Commit()
        {
            foreach(var region in wanted)
                if(held.Add(region)){region.AddNonProxiedReference();region.AddNonHibernateReference();}
            release.Clear();
            foreach(var region in held)
                if(region==null || !wanted.Contains(region))release.Add(region);
            foreach(var region in release)
            {
                held.Remove(region);
                if(region==null || region.root==null || (int)region.setId!=current)continue;
                if(!region.Hibernated)region.RemoveNonHibernateReference();
                if(!region.Proxied)region.RemoveNonProxiedReference();
            }
        }
        internal void Clear()
        {
            wanted.Clear();
            if(SceneContext.Instance!=null && SceneContext.Instance.RegionRegistry!=null && !Levels.isMainMenu())
            { Begin(SceneContext.Instance);Commit(); }
            held.Clear();
        }
    }

    public sealed class SlimeHull : MonoBehaviour
    {
        private GameObject hull;
        private Vector3 offset;
        internal void Bind(GameObject body,Vector3 center){hull=body;offset=center;Move();}
        internal void Move(){if(hull!=null)hull.transform.position=transform.TransformPoint(offset);}
        private void LateUpdate(){Move();}
        private void OnDisable(){if(hull!=null)hull.SetActive(false);}
        private void OnDestroy(){if(hull!=null)Destroy(hull);}
        internal Collider Shape {get{return hull.GetComponent<Collider>();}}
    }

    public sealed class RemoteBody : MonoBehaviour {}

    internal static class Contact
    {
        internal static CapsuleCollider Rancher(GameObject root)
        {
            root.AddComponent<RemoteBody>();
            var c=root.AddComponent<CapsuleCollider>();
            var scene=SceneContext.Instance;
            var local=scene==null || scene.Player==null?null:scene.Player.GetComponent<CharacterController>();
            c.radius=local==null?.36f:Mathf.Clamp(local.radius,.31f,.55f);
            c.height=local==null?1.8f:Mathf.Clamp(local.height,1.4f,2.1f);
            c.center=local==null?Vector3.up*.90f:local.center;
            Solid(root);
            return c;
        }
        internal static void Animal(GameObject root,GameObject original,Identifiable.Id id)
        {
            if(!Identifiable.IsSlime(id) && !Identifiable.IsAnimal(id))return;
            var src=original==null?null:original.GetComponent<SphereCollider>();
            float radius=Identifiable.IsLargo(id)?.83f:Identifiable.IsSlime(id)?.46f:.29f;
            Vector3 center=Vector3.zero;
            if(src!=null && !src.isTrigger)
            {
                radius=Mathf.Clamp(src.radius*Mathf.Abs(src.transform.lossyScale.x),.16f,1.65f);
                center=Vector3.Scale(src.center,src.transform.lossyScale);
            }
            if(Identifiable.IsSlime(id))
            {
                // A round top acts as a ramp for the stock 0.75-m step offset.
                // Keep vertical sides irrespective of the slime's rolling pose.
                var hull=new GameObject("SRMP slime contact");
                var box=hull.AddComponent<BoxCollider>();
                box.size=new Vector3(radius*1.72f,Mathf.Max(1.05f,radius*2f),radius*1.72f);
                var follow=root.AddComponent<SlimeHull>();
                follow.Bind(hull,center);
                Solid(hull);
                return;
            }
            var sphere=root.AddComponent<SphereCollider>();
            sphere.radius=radius;
            sphere.center=center;
            Solid(root);
        }
        private static void Solid(GameObject root)
        {
            root.layer=0;
            var rb=root.AddComponent<Rigidbody>();
            rb.isKinematic=true;
            rb.useGravity=false;
            rb.collisionDetectionMode=CollisionDetectionMode.ContinuousSpeculative;
        }
    }
}
