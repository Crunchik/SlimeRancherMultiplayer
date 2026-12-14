using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace SlimeRancherMultiplayer
{
    internal sealed class PartyMap
    {
        private readonly Dictionary<ulong,RectTransform> labels=new Dictionary<ulong,RectTransform>();
        private readonly List<ulong> gone=new List<ulong>();
        private MapUI view;
        private static readonly System.Reflection.FieldInfo home=AccessTools.Field(typeof(MapUI),"mainCoefficients");
        private static readonly System.Reflection.FieldInfo desert=AccessTools.Field(typeof(MapUI),"desertCoefficients");
        private static readonly System.Reflection.FieldInfo worldMin=AccessTools.Field(typeof(MapUI),"worldMarkerPositionMin");
        private static readonly System.Reflection.FieldInfo worldMax=AccessTools.Field(typeof(MapUI),"worldMarkerPositionMax");
        private static readonly System.Reflection.FieldInfo desertMin=AccessTools.Field(typeof(MapUI),"desertMarkerPositionMin");
        private static readonly System.Reflection.FieldInfo desertMax=AccessTools.Field(typeof(MapUI),"desertMarkerPositionMax");
        private static readonly System.Reflection.MethodInfo project=AccessTools.Method(typeof(MapUI),"GetMapPosClamped");

        internal static Vector2 Project(MapUI ui,Vector3 position,bool sand)
        {
            return (Vector2)project.Invoke(ui,new object[]{position,(sand?desert:home).GetValue(ui),
                (sand?desertMin:worldMin).GetValue(ui),(sand?desertMax:worldMax).GetValue(ui)});
        }
        internal static RectTransform Pin(Transform parent,string name)
        {
            var g=new GameObject("SRMP teammate",typeof(RectTransform),typeof(CanvasRenderer),typeof(Text));
            g.layer=parent.gameObject.layer;
            var rect=(RectTransform)g.transform;
            rect.SetParent(parent,false);
            var sample=parent.GetComponentInChildren<MapMarker>(true);
            var anchors=sample==null?null:sample.GetComponent<RectTransform>();
            rect.anchorMin=rect.anchorMax=anchors==null?new Vector2(0,1):anchors.anchorMin;
            rect.sizeDelta=new Vector2(230,68);
            rect.pivot=new Vector2(.5f,.19f);
            var label=g.GetComponent<Text>();
            label.raycastTarget=false;
            label.font=Resources.GetBuiltinResource<Font>("Arial.ttf");
            label.fontSize=23;
            label.fontStyle=FontStyle.Bold;
            label.supportRichText=false;
            label.alignment=TextAnchor.LowerCenter;
            label.horizontalOverflow=HorizontalWrapMode.Overflow;
            label.color=new Color32(255,244,147,255);
            string clean=(name??"").Replace("\n"," ").Replace("\r"," ");
            label.text=(clean.Length>18 ? clean.Substring(0,17)+"…" : clean)+"\n●";
            var edge=g.AddComponent<Outline>();
            edge.effectDistance=new Vector2(2,-2);
            edge.effectColor=new Color32(34,40,49,255);
            return rect;
        }

        internal void Draw(MapUI ui,Dictionary<ulong,RemoteAvatar> players)
        {
            if(ui==null || ui.mapMarkerSection==null)return;
            if(view!=ui){Clear();view=ui;}
            foreach(var pair in players)
            {
                RectTransform marker;
                if(!labels.TryGetValue(pair.Key,out marker) || marker==null)
                    labels[pair.Key]=marker=Pin(ui.mapMarkerSection.transform,pair.Value.Name);
                bool mappable=pair.Value.Region<=1;
                if(marker.gameObject.activeSelf!=mappable)marker.gameObject.SetActive(mappable);
                if(!mappable)continue;
                marker.anchoredPosition=Project(ui,pair.Value.Position,pair.Value.Region==1);
                float zoom=ui.scrollRect.GetCurrentZoom();
                marker.localScale=Vector3.one*Mathf.Clamp(1/Mathf.Max(.1f,zoom),.55f,1.8f);
            }
            gone.Clear();
            foreach(var pair in labels)if(!players.ContainsKey(pair.Key))gone.Add(pair.Key);
            foreach(var id in gone){if(labels[id]!=null)Object.Destroy(labels[id].gameObject);labels.Remove(id);}
        }
        internal void Clear()
        {
            foreach(var rect in labels.Values)if(rect!=null)Object.Destroy(rect.gameObject);
            labels.Clear();
            view=null;
        }
    }
}
