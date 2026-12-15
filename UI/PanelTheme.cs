using System.Collections.Generic;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed class PanelTheme
    {
        private static readonly Color32 Linen = new Color32(52,179,213,255);
        private static readonly Color32 Paper = new Color32(232,249,245,255);
        private static readonly Color32 Border = new Color32(140,207,218,255);
        private static readonly Color32 Action = new Color32(224,74,130,255);
        private static readonly Color32 Mint = new Color32(239,244,154,255);
        private static readonly Color32 Shade = new Color32(179,228,234,255);
        internal static readonly Color32 Ink = new Color32(44,55,66,255);
        internal static readonly Color32 Muted = new Color32(52,85,98,255);
        internal static readonly Color32 Ready = new Color32(23,126,104,255);
        internal static readonly Color32 Waiting = new Color32(179,87,19,255);
        private readonly Dictionary<string,Sprite> art=new Dictionary<string,Sprite>();
        private Font regular, bold;
        private readonly List<Texture2D> textures = new List<Texture2D>();
        internal readonly GUIStyle Shell, Sheet, Card, Title, HeroTitle, RailTitle, StatusText, Tool, Close;
        internal readonly GUIStyle Body, Small, Section, Primary, Secondary, RailButton, RailActive, Field;
        internal readonly Texture2D Dot;

        internal PanelTheme()
        {
            foreach (var font in Resources.FindObjectsOfTypeAll<Font>())
            {
                if(font.name=="OpenSans-Semibold")regular=font;
                if(font.name=="OpenSans-Bold")bold=font;
            }
            foreach (var sprite in Resources.FindObjectsOfTypeAll<Sprite>())
                switch(sprite.name)
                {
                    case "iconSlimePink": case "iconSlimeTabby": case "iconSlimeRock":
                    case "iconZoneRanch": case "iconMailPedia": case "iconDrone":
                    case "iconPartnerPedia": art[sprite.name]=sprite; break;
                }
            Shell = Box(Linen,new Color32(27,143,177,255),0,24);
            Sheet = Box(Shade,Shade,0,17);
            Card = Box(Paper,Paper,10,14);
            Title = Label(23,Ink,FontStyle.Bold);
            HeroTitle = Label(23,Ink,FontStyle.Bold);
            RailTitle = Label(27,Ink,FontStyle.Bold);
            StatusText = Label(14,Muted,FontStyle.Normal);
            Body = Label(16,Ink,FontStyle.Normal);
            Small = Label(14,Muted,FontStyle.Normal);
            Section = Label(16,Ink,FontStyle.Bold);
            Primary = Button(Action,Color.white,new Color32(243,100,148,255),Action,Ink);
            Secondary = Button(Paper,Ink,Color.white,Border,Action);
            RailButton = Button(new Color32(211,240,236,255),Ink,Paper,Shade,Action);
            RailActive = Button(Mint,Ink,Mint,Mint,Action);
            Tool = Button(Shade,Muted,Paper,Shade,Action);
            Tool.fontSize=14;
            Close=Button(Action,Ink,new Color32(249,120,164,255),Action,Ink);
            Close.fontSize=28;
            Close.padding=new RectOffset(0,0,0,4);
            Close.border=new RectOffset(21,21,21,21);
            Configure(Close.normal,Rounded(Action,Action,21),Ink);
            Configure(Close.hover,Rounded(new Color32(249,120,164,255),Action,21),Ink);
            Configure(Close.focused,Close.normal.background,Ink);
            Configure(Close.active,Rounded(Action,Ink,21),Ink);
            Field = new GUIStyle(GUI.skin.textField) { fontSize = 17, margin = new RectOffset(0,0,3,3), padding = new RectOffset(12, 12, 10, 10), border = new RectOffset(20, 20, 20, 20) };
            if(regular!=null)Field.font=regular;
            Configure(Field.normal, Rounded(Paper, Border), Ink);
            Configure(Field.hover, Field.normal.background, Ink);
            Configure(Field.active, Field.normal.background, Ink);
            Configure(Field.focused, Rounded(Paper, Action), Ink);
            Dot = CreateCircle();
        }

        private GUIStyle Label(int size, Color text, FontStyle weight)
        {
            var style = new GUIStyle(GUI.skin.label) { fontSize = size, fontStyle = weight, wordWrap = true, richText = false };
            Font font=weight==FontStyle.Bold?bold:regular;
            if(font!=null){style.font=font;style.fontStyle=FontStyle.Normal;}
            style.normal.textColor = text;
            return style;
        }

        private GUIStyle Box(Color32 fill, Color32 stroke, int padding, float radius)
        {
            var style = new GUIStyle { border = new RectOffset(28, 28, 28, 28), padding = new RectOffset(padding, padding, padding, padding) };
            style.normal.background = Rounded(fill, stroke, radius);
            return style;
        }

        private GUIStyle Button(Color32 fill, Color32 text, Color32 hover, Color32 border, Color32 focus)
        {
            var style = new GUIStyle(GUI.skin.button) { fontSize = 15, fontStyle = FontStyle.Bold, wordWrap = false,
                padding = new RectOffset(6, 6, 6, 6), border = new RectOffset(18, 18, 18, 18),
                margin = new RectOffset(0, 0, 3, 3) };
            if (bold!=null){style.font=bold;style.fontStyle=FontStyle.Normal;}
            Configure(style.normal, Rounded(fill, border,17), text);
            Configure(style.hover, Rounded(hover, border,17), text);
            Configure(style.active, Rounded(Color.Lerp(fill, Ink, 0.14f), border,17), text);
            Configure(style.focused, Rounded(fill, focus,17,2f), text);
            return style;
        }

        internal void Icon(Rect r,string id)
        {
            Sprite sprite;
            if(!art.TryGetValue(id,out sprite) || sprite==null || sprite.texture==null)return;
            var t=sprite.texture;
            var src=sprite.rect;
            float k=Mathf.Min(r.width/src.width,r.height/src.height);
            var dest=new Rect(r.center.x-src.width*k*.5f,r.center.y-src.height*k*.5f,src.width*k,src.height*k);
            GUI.DrawTextureWithTexCoords(dest,t,new Rect(src.x/t.width,src.y/t.height,src.width/t.width,src.height/t.height));
        }

        private Texture2D CreateCircle()
        {
            const int size = 28;
            const float center = size * 0.5f;
            const float radius = center - 1.5f;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = x + 0.5f - center;
                float dy = y + 0.5f - center;
                float alpha = Mathf.Clamp01(radius + 0.6f - Mathf.Sqrt(dx * dx + dy * dy));
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(255f * alpha));
            }
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            textures.Add(texture);
            return texture;
        }

        private static void Configure(GUIStyleState state, Texture2D texture, Color color)
        {
            state.background = texture;
            state.textColor = color;
        }

        private Texture2D Rounded(Color32 fill, Color32 stroke, float radius = 11f, float edge=1.2f)
        {
            const int size = 60;
            if(radius>25)edge=3f;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Abs(x + .5f - size * .5f) - (size * .5f - radius);
                float dy = Mathf.Abs(y + .5f - size * .5f) - (size * .5f - radius);
                float distance = new Vector2(Mathf.Max(dx,0),Mathf.Max(dy,0)).magnitude
                    + Mathf.Min(Mathf.Max(dx,dy),0) - radius;
                Color32 pixel = Color.Lerp(fill,stroke,Mathf.Clamp01(distance+edge+.5f));
                if(y<4 && fill.Equals(Action))pixel=Color.Lerp(pixel,Ink,.15f);
                if(y<6 && fill.Equals(Linen))pixel=Color.Lerp(pixel,Ink,.12f);
                pixel.a = (byte)(pixel.a * Mathf.Clamp01(.5f - distance));
                pixels[y * size + x] = pixel;
            }
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            textures.Add(texture);
            return texture;
        }

        internal void Dispose()
        {
            foreach (Texture2D texture in textures) Object.Destroy(texture);
            textures.Clear();
        }
    }
}
