using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Diagnostics;

internal static partial class Launcher
{
    internal sealed partial class Dashboard
    {
        static void GameIcon(Graphics g,int index,int x,int y,int size)
        {
            var image=GameIcons.Get(index);
            if(image==null)return;
            var state=g.Save();
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            g.DrawImage(image,new Rectangle(x-size/2,y-size/2,size,size));
            g.Restore(state);
        }

        sealed class Meadow : Panel
        {
            private readonly Bitmap landscape=new Bitmap(928,696);
            private readonly Timer timer=new Timer{Interval=33};
            private readonly Stopwatch clock=new Stopwatch();
            private static readonly Rectangle MascotArea=new Rectangle(106,517,132,143);
            private bool home, motion;

            internal Meadow()
            {
                DoubleBuffered=true;
                timer.Tick+=(sender,eventArgs)=>
                {
                    if(clock.ElapsedMilliseconds>=1050)timer.Stop();
                    Invalidate(MascotArea);
                };
            }

            internal void Animate(bool enabled)
            {
                motion=enabled;
                timer.Stop();
                clock.Reset();
                if (motion && home) { clock.Start(); timer.Start(); }
                Invalidate();
            }

            internal void Page(int index)
            {
                home=index==0;
                using(var g=Graphics.FromImage(landscape))
                {
                    g.Clear(DeepRim);
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    Fill(g,new Rectangle(2,2,924,687),24,Rim);
                    Fill(g,new Rectangle(18,89,310,579),20,Paper);
                    Fill(g,new Rectangle(338,89,572,579),20,Paper);
                    GameIcon(g,0,64,44,73);
                    Write(g,"Игра с друзьями",GameIcons.Get(0)==null?36:111,15,37,Ink,true);
                    using(var dot=new SolidBrush(Color.FromArgb(23,126,104)))g.FillEllipse(dot,46,124,13,13);
                    Write(g,"Slime Rancher",71,112,20,Secondary,false);
                    Write(g,"v"+CloudUpdate.Current,725,22,20,Ink,true);
                    GameIcon(g,6,173,592,111);
                    if (home)
                    {
                        Write(g,"Сетевое ранчо",379,114,32,Ink,true);
                        Write(g,"Откройте F8 в игре, чтобы создать лобби",379,169,20,Secondary,false);
                        Write(g,"или присоединиться к другу.",379,196,20,Secondary,false);
                        Write(g,"Дополнительные моды",379,254,22,Ink,true);
                    }
                }
                Animate(motion);
            }

            private static void Write(Graphics g,string text,int x,int y,int size,Color color,bool title)
            {
                using(var font=new Font(title?"Segoe UI":"Segoe UI Semibold",size,title?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
                using(var fill=new SolidBrush(color))
                    g.DrawString(text,font,fill,x,y,StringFormat.GenericTypographic);
            }

            private static void Fill(Graphics g,Rectangle bounds,int radius,Color color)
            {
                GraphicsState saved=g.Save();
                g.TranslateTransform(bounds.Left,bounds.Top);
                using(var shape=Round(bounds.Width,bounds.Height,radius))
                using(var brush=new SolidBrush(color))g.FillPath(brush,shape);
                g.Restore(saved);
            }

            internal void PaintSlice(Graphics g,Rectangle bounds)
            {
                g.DrawImage(landscape,new Rectangle(0,0,bounds.Width,bounds.Height),bounds,GraphicsUnit.Pixel);
            }

            protected override void Dispose(bool disposing)
            {
                if(disposing){timer.Dispose();landscape.Dispose();}
                base.Dispose(disposing);
            }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                var g=e.Graphics;
                g.DrawImageUnscaled(landscape,0,0);
                if(!home || !timer.Enabled)return;
                float t=Math.Min(1,clock.ElapsedMilliseconds/1050f);
                var state=g.Save();
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.SetClip(MascotArea,CombineMode.Intersect);
                using(var backdrop=new SolidBrush(Paper))g.FillRectangle(backdrop,MascotArea);
                float y=592-(float)(Math.Abs(Math.Sin(t*Math.PI*2))*(1-t)*15);
                GameIcon(g,6,173,(int)y,111);
                g.Restore(state);
            }
        }
    }
}
