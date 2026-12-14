using System;
using UnityEngine;
using Object=UnityEngine.Object;

namespace SlimeRancherMultiplayer
{
    internal sealed class OutfitPreview : IDisposable
    {
        private const int Layer=30;
        private readonly GameObject stage;
        private readonly RemoteAvatar avatar;
        private readonly Camera camera;
        private readonly RenderTexture texture;
        private readonly Vector3 center;
        private float angle=337;
        private bool dirty=true;
        private byte last=255;

        internal bool Ready { get { return avatar.HasOutfitModel; } }

        internal OutfitPreview()
        {
            stage=new GameObject("SRMP wardrobe preview");
            stage.transform.position=new Vector3(0,-1536,0);
            avatar=new RemoteAvatar("",true);
            avatar.PreviewRoot.transform.SetParent(stage.transform,false);
            if(!Ready)return;

            avatar.PreviewOutfit(0,Layer);
            // The held vacuum obscures the front of the outfit.
            foreach(var renderer in avatar.PreviewRoot.GetComponentsInChildren<Renderer>(true))
            {
                string name=renderer.name.ToLowerInvariant();
                if(name.Contains("gun") || name.Contains("barrel") || name.Contains("nozzle"))
                    renderer.enabled=false;
            }
            Bounds bounds=new Bounds(stage.transform.position+Vector3.up,Vector3.zero);
            bool found=false;
            foreach(var renderer in avatar.PreviewRoot.GetComponentsInChildren<Renderer>(false))
            {
                if(!(renderer is SkinnedMeshRenderer) && !(renderer is MeshRenderer))continue;
                if(renderer.bounds.size.y>.1f && renderer.bounds.size.y<4)
                {
                    if(!found){bounds=renderer.bounds;found=true;}
                    else bounds.Encapsulate(renderer.bounds);
                }
            }
            center=new Vector3(stage.transform.position.x,bounds.center.y,stage.transform.position.z);
            var view=new GameObject("Wardrobe camera");
            view.transform.SetParent(stage.transform,false);
            camera=view.AddComponent<Camera>();
            camera.enabled=false;
            camera.orthographic=true;
            camera.orthographicSize=Mathf.Clamp(bounds.size.y*.61f,.93f,1.65f);
            camera.nearClipPlane=.1f;
            camera.farClipPlane=9;
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=new Color32(54,41,54,255);
            camera.cullingMask=1<<Layer;
            camera.allowHDR=false;
            texture=new RenderTexture(384,480,24,RenderTextureFormat.ARGB32){antiAliasing=2};
            camera.targetTexture=texture;
            LightAt(new Vector3(-2,3,3),new Color32(255,230,207,255),4f);
            LightAt(new Vector3(2,2,-2),new Color32(182,219,255,255),3.7f);
        }

        private void LightAt(Vector3 offset,Color color,float intensity)
        {
            var lamp=new GameObject("Wardrobe light");
            lamp.transform.SetParent(stage.transform,false);
            lamp.transform.position=center+offset;
            var light=lamp.AddComponent<Light>();
            light.type=LightType.Point;
            light.range=9;
            light.intensity=intensity;
            light.cullingMask=1<<Layer;
            light.color=color;
        }

        internal void Turn(float delta)
        {
            angle=Mathf.Repeat(angle+delta,360);
            dirty=true;
        }

        internal void Draw(Rect rect,byte outfit)
        {
            if(!Ready || Event.current.type!=EventType.Repaint)return;
            if(dirty || last!=outfit)
            {
                avatar.PreviewOutfit(outfit,Layer);
                Vector3 ray=Quaternion.Euler(0,angle,0)*Vector3.forward;
                camera.transform.position=center+ray*4.3f+Vector3.up*.08f;
                camera.transform.LookAt(center);
                camera.Render();
                last=outfit;
                dirty=false;
            }
            GUI.DrawTexture(rect,texture,ScaleMode.ScaleToFit,false);
        }

        public void Dispose()
        {
            if(camera!=null)camera.targetTexture=null;
            if(texture!=null){texture.Release();Object.Destroy(texture);}
            stage.SetActive(false);
            Object.Destroy(stage);
        }
    }
}
