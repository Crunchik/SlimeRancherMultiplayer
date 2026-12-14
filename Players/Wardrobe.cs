using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal static class Wardrobe
    {
        private const string Preference="SRMP.outfit";
        private static byte selected=Sanitize((byte)PlayerPrefs.GetInt(Preference,0));
        internal static byte Selected { get { return selected; } }
        internal static int Choice(byte outfit,int slot){return (outfit>>(slot*2))&3;}
        private static byte Sanitize(byte outfit)
        {
            for(int i=0;i<4;i++)if(Choice(outfit,i)>2)outfit=(byte)(outfit&~(3<<(i*2)));
            return outfit;
        }
        internal static void Change(int slot,int direction)
        {
            int shift=slot*2;
            selected=(byte)((selected&~(3<<shift))|(((Choice(selected,slot)+direction+3)%3)<<shift));
            PlayerPrefs.SetInt(Preference,selected);
            PlayerPrefs.Save();
        }
    }

    public sealed class OutfitVisual : MonoBehaviour
    {
        private readonly GameObject[] groups=new GameObject[4];
        private readonly Material[] fabrics=new Material[4];
        private Transform rig;
        private byte applied=255;

        internal void Bind(Transform model){rig=model;}
        private Transform Bone(string name)
        {
            foreach(var joint in rig.GetComponentsInChildren<Transform>(true))
                if(joint.name==name)return joint;
            return null;
        }
        internal void Wear(byte outfit)
        {
            if(outfit==applied || rig==null)return;
            applied=outfit;
            for(int slot=0;slot<4;slot++)
            {
                if(groups[slot]!=null)
                {
                    groups[slot].SetActive(false);
                    foreach(var piece in rig.GetComponentsInChildren<ClothSegment>(true))
                        piece.RemoveIfOwnedBy(groups[slot]);
                    Destroy(groups[slot]);
                }
                if(fabrics[slot]!=null)Destroy(fabrics[slot]);
                int choice=Wardrobe.Choice(outfit,slot);
                if(choice==0)continue;
                groups[slot]=new GameObject("SRMP outfit "+slot);
                groups[slot].transform.SetParent(rig,false);
                var color=Colors[slot,choice-1];
                var shader=Shader.Find("Standard");
                if(shader==null)continue;
                var material=new Material(shader){color=color};
                material.SetFloat("_Glossiness",.18f);
                fabrics[slot]=material;
                switch(slot)
                {
                    case 0:
                        foreach(string side in new[]{"l","r"})
                            Segment(slot,side+"AnkleJ",side+"KneeJ",.05f,choice==1?.31f:.49f,.142f);
                        break;
                    case 1:
                        Segment(slot,"Spine01J","Spine02J",-.18f,1.49f,.224f);
                        foreach(string side in new[]{"l","r"})
                            Segment(slot,side+"ShoulderJ",side+"ElbowJ",.22f,choice==1?1.18f:.86f,.116f);
                        break;
                    case 2:
                        Segment(slot,"MainHipJ","Spine02J",.42f,1.29f,.186f);
                        break;
                    case 3:
                        foreach(string side in new[]{"l","r"})
                        {
                            Segment(slot,side+"HipJ",side+"KneeJ",.04f,choice==1?1f:.65f,.144f);
                            if(choice==1)Segment(slot,side+"KneeJ",side+"AnkleJ",.04f,.84f,.109f);
                        }
                        break;
                }
            }
        }

        internal static Color32 Swatch(int slot,int choice){return Colors[slot,choice-1];}

        private static readonly Color32[,] Colors={
            {new Color32(97,50,37,255),new Color32(35,51,67,255)},
            {new Color32(58,105,82,255),new Color32(169,79,49,255)},
            {new Color32(236,212,159,255),new Color32(95,164,188,255)},
            {new Color32(53,78,104,255),new Color32(135,99,68,255)}
        };

        private void Segment(int slot,string fromJoint,string toJoint,float start,float end,float radius)
        {
            var from=Bone(fromJoint);
            var to=Bone(toJoint);
            if(from==null || to==null)return;
            Vector3 chord=to.position-from.position;
            if(chord.sqrMagnitude<.0005f)return;
            var piece=GameObject.CreatePrimitive(PrimitiveType.Capsule);
            piece.name="Cloth over "+fromJoint;
            var hitbox=piece.GetComponent<Collider>();
            hitbox.enabled=false;
            Destroy(hitbox);
            piece.layer=rig.gameObject.layer;
            piece.GetComponent<MeshRenderer>().sharedMaterial=fabrics[slot];
            piece.transform.SetParent(from,false);
            var link=piece.AddComponent<ClothSegment>();
            link.Set(from,to,groups[slot],start,end,radius);
        }

        private void OnDestroy()
        {
            foreach(var fabric in fabrics)if(fabric!=null)Destroy(fabric);
        }
    }

    public sealed class ClothSegment : MonoBehaviour
    {
        private Transform first,last;
        private GameObject visibility;
        private float start,end,radius;
        internal void Set(Transform from,Transform to,GameObject group,float fromFraction,float toFraction,float width)
        {
            first=from;last=to;visibility=group;start=fromFraction;end=toFraction;radius=width;
            LateUpdate();
        }
        internal void RemoveIfOwnedBy(GameObject owner)
        {
            if(visibility==owner){gameObject.SetActive(false);Destroy(gameObject);}
        }
        private void LateUpdate()
        {
            if(!visibility || !visibility.activeSelf || first==null || last==null){Destroy(gameObject);return;}
            Vector3 chord=first.InverseTransformPoint(last.position);
            transform.localPosition=chord*((start+end)*.5f);
            transform.localRotation=chord.sqrMagnitude>.00001f?Quaternion.FromToRotation(Vector3.up,chord.normalized):Quaternion.identity;
            transform.localScale=new Vector3(radius*2,Mathf.Max(radius,chord.magnitude*(end-start)*.55f+radius*.24f),radius*2);
        }
    }
}
