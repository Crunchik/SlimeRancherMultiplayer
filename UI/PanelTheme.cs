using System.Collections.Generic;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed class PanelTheme
    {
        private static readonly Color32 Linen = new Color32(251,249,241,255);
        private static readonly Color32 Paper = new Color32(255,254,249,255);
        private static readonly Color32 Border = new Color32(212,214,203,255);
        private static readonly Color32 Ocean = new Color32(15,76,64,255);
        private static readonly Color32 Action = new Color32(21,101,83,255);
        private static readonly Color32 Mint = new Color32(224,235,225,255);
        private static readonly Color32 Shade = new Color32(239,237,226,255);
        internal static readonly Color32 Ink = new Color32(39,45,41,255);
        internal static readonly Color32 Muted = new Color32(88,97,89,255);
        internal static readonly Color32 Ready = Action;
        internal static readonly Color32 Waiting = new Color32(171,93,26,255);
        private readonly List<Texture2D> textures = new List<Texture2D>();
        internal readonly GUIStyle Shell, Sheet, Card, Title, HeroTitle, RailTitle, StatusText, Tool;
        internal readonly GUIStyle Body, Small, Section, Primary, Secondary, RailButton, RailActive, Field;
        internal readonly Texture2D Dot;

        internal PanelTheme()
        {
            Shell = Box(Linen,Linen,0,20);
            Sheet = Box(Shade,Shade,0,15);
            Card = Box(Paper,Border,12,12);
            Title = Label(25,Ink,FontStyle.Bold);
            HeroTitle = Label(25,Ink,FontStyle.Bold);
            RailTitle = Label(19,Ink,FontStyle.Bold);
            StatusText = Label(14,Muted,FontStyle.Normal);
            Body = Label(16,Ink,FontStyle.Normal);
            Small = Label(15,Muted,FontStyle.Normal);
            Section = Label(17,Ink,FontStyle.Bold);
            Primary = Button(Action,Paper,Ocean,Action,Ocean);
            Secondary = Button(Paper,Ink,Shade,Border,Action);
            RailButton = Button(Shade,Ink,Paper,Shade,Action);
            RailActive = Button(Mint,Ocean,Mint,Action,Ocean);
            Tool = Button(Shade,Muted,Paper,Shade,Action);
            Tool.fontSize=14;
            Tool.fontStyle=Secondary.fontStyle=RailButton.fontStyle=FontStyle.Normal;
            Field = new GUIStyle(GUI.skin.textField) { fontSize = 17, margin = new RectOffset(0,0,3,3), padding = new RectOffset(12, 12, 10, 10), border = new RectOffset(20, 20, 20, 20) };
            Configure(Field.normal, Rounded(Paper, Border), Ink);
            Configure(Field.hover, Field.normal.background, Ink);
            Configure(Field.active, Field.normal.background, Ink);
            Configure(Field.focused, Rounded(Paper, Action), Ink);
            Dot = CreateCircle();
        }

        private static GUIStyle Label(int size, Color text, FontStyle weight)
        {
            var style = new GUIStyle(GUI.skin.label) { fontSize = size, fontStyle = weight, wordWrap = true, richText = false };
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
            Configure(style.normal, Rounded(fill, border,11), text);
            Configure(style.hover, Rounded(hover, border,11), text);
            Configure(style.active, Rounded(Color.Lerp(fill, border, 0.2f), border,11), text);
            Configure(style.focused, Rounded(fill, focus,11,2f), text);
            return style;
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
