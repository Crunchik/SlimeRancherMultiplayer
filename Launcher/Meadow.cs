using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Diagnostics;

internal static partial class Launcher
{
    internal sealed partial class Dashboard
    {
        static void Symbol(Graphics g,string name,int x,int y,Color ink)
        {
            var state=g.Save();
            g.TranslateTransform(x,y);
            using(var p=new Pen(ink,2.4f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round})
            using(var b=new SolidBrush(ink))
            {
                if(name=="Играть")g.FillPolygon(b,new[]{new Point(-6,-10),new Point(10,0),new Point(-6,10)});
                else if(name=="Настройки")
                {
                    for(int i=-1;i<=1;i++)
                    {
                        int k=i==0?-4:4;
                        g.DrawLine(p,-10,i*7,k-3,i*7);g.DrawLine(p,k+3,i*7,10,i*7);
                        g.DrawEllipse(p,k-2.5f,i*7-2.5f,5,5);
                    }
                }
                else if(name=="Ранчо")
                {
                    g.DrawLines(p,new[]{new Point(-10,0),new Point(0,-9),new Point(10,0)});
                    g.DrawLines(p,new[]{new Point(-7,-2),new Point(-7,8),new Point(7,8),new Point(7,-2)});
                    g.DrawLine(p,0,4,0,7);
                }
                else if(name=="Моды")
                {
                    g.DrawPolygon(p,new[]{new Point(-9,-5),new Point(0,-10),new Point(9,-5),new Point(9,5),new Point(0,10),new Point(-9,5)});
                    g.DrawLine(p,-9,-5,0,0);g.DrawLine(p,0,0,9,-5);g.DrawLine(p,0,0,0,10);
                }
                else if(name=="Обновления")
                {
                    g.DrawArc(p,-9,-9,18,18,38,295);
                    g.DrawLines(p,new[]{new Point(9,-9),new Point(9,-3),new Point(3,-3)});
                }
                else
                {
                    g.DrawRectangle(p,-9,-8,18,16);g.DrawRectangle(p,-5,1,10,7);g.DrawLine(p,-4,-4,3,-4);
                }
            }
            g.Restore(state);
        }

        sealed class Meadow : Panel
        {
            readonly Bitmap landscape=new Bitmap(1060,610);
            readonly Bitmap painting;
            readonly Timer timer=new Timer{Interval=33};
            readonly Stopwatch clock=new Stopwatch();
            bool home,on;
            internal Meadow()
            {
                DoubleBuffered=true;
                using(var stream=typeof(Launcher).Assembly.GetManifestResourceStream("Meadow.png"))
                using(var art=Image.FromStream(stream))painting=new Bitmap(art);
                timer.Tick+=(s,e)=>{
                    if(clock.ElapsedMilliseconds>1800){timer.Stop();clock.Stop();}
                    Invalidate(new Rectangle(484,111,507,219));
                };
            }
            internal void Animate(bool enabled)
            {
                on=enabled;
                timer.Stop();clock.Reset();
                if(on && home){clock.Start();timer.Start();}
                Invalidate();
            }
            static void Write(Graphics g,string text,int x,int y,int size,Color color,string family="Segoe UI")
            {
                using(var font=new Font(family,size,GraphicsUnit.Pixel))
                using(var fill=new SolidBrush(color))
                    g.DrawString(text,font,fill,x,y,StringFormat.GenericTypographic);
            }

            internal void Page(int index)
            {
                home=index==0;
                using(var g=Graphics.FromImage(landscape))
                {
                    g.Clear(DeepRim);
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    Fill(g,new Rectangle(6,5,1048,593),26,Rim);
                    Fill(g,new Rectangle(19,81,235,454),21,Paper);
                    Fill(g,new Rectangle(264,81,776,454),21,Paper);
                    Fill(g,new Rectangle(264,548,776,49),18,Sand);
                    DrawBadge(g);
                    Write(g,"Slime Rancher",86,21,29,Ink,"Segoe UI Semibold");
                    Write(g,"Multiplayer",295,27,21,Ink,"Segoe UI Semibold");
                    Write(g,"v"+CloudUpdate.Current,966,564,15,Secondary);
                    Write(g,"F8",93,456,24,Ink,"Segoe UI Semibold");
                    Write(g,"Меню в игре",67,485,15,Secondary);
                    if (home)
                    {
                        DrawRanch(g,288,104,729,237);
                        Fill(g,new Rectangle(292,355,720,159),20,Sand);
                        Write(g,"Сетевое ранчо",320,375,27,Ink,"Segoe UI Semibold");
                        Write(g,"Создайте лобби или войдите к другу через F8.",320,414,17,Secondary);
                    }
                }
                Animate(on);
            }
            private static void Fill(Graphics g,Rectangle bounds,int radius,Color color)
            {
                GraphicsState saved=g.Save();
                g.TranslateTransform(bounds.Left,bounds.Top);
                using(var shape=Round(bounds.Width,bounds.Height,radius))
                using(var brush=new SolidBrush(color))g.FillPath(brush,shape);
                g.Restore(saved);
            }

            private static void DrawBadge(Graphics g)
            {
                using(var outline=new SolidBrush(White))
                using(var pink=new SolidBrush(Pine))
                using(var eyes=new SolidBrush(Ink))
                {
                    g.FillEllipse(outline,27,16,45,43);
                    g.FillEllipse(pink,31,20,37,35);
                    g.FillEllipse(eyes,40,34,4,5);
                    g.FillEllipse(eyes,55,34,4,5);
                    using(var smile=new Pen(Ink,2))g.DrawArc(smile,45,35,10,9,12,155);
                }
            }

            private void DrawRanch(Graphics g,int x,int y,int width,int height)
            {
                using(var panel=new Bitmap(width,height))
                {
                    using(var art=Graphics.FromImage(panel))
                    {
                        art.InterpolationMode=InterpolationMode.HighQualityBicubic;
                        float h=Math.Min(painting.Height,painting.Width*height/(float)width);
                        float w=h*width/height;
                        art.DrawImage(painting,new Rectangle(0,0,width,height),(painting.Width-w)*.55f,
                            (painting.Height-h)*.51f,w,h,GraphicsUnit.Pixel);
                    }
                    GraphicsState saved=g.Save();
                    g.TranslateTransform(x,y);
                    using(var brush=new TextureBrush(panel,WrapMode.Clamp))
                    using(var shape=Round(width,height,21))g.FillPath(brush,shape);
                    g.Restore(saved);
                }
            }

            internal void PaintSlice(Graphics g,Rectangle bounds)
            {
                g.DrawImage(landscape,new Rectangle(0,0,bounds.Width,bounds.Height),bounds,GraphicsUnit.Pixel);
            }
            protected override void Dispose(bool disposing)
            {
                if(disposing){timer.Dispose();landscape.Dispose();painting.Dispose();}
                base.Dispose(disposing);
            }
            protected override void OnPaintBackground(PaintEventArgs e)
            {
                var g=e.Graphics;
                g.DrawImageUnscaled(landscape,0,0);
                if(!home || !timer.Enabled)return;
                float t=Math.Min(1,clock.ElapsedMilliseconds/1800f);
                float rise=1-(1-t)*(1-t)*(1-t);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var seed=new SolidBrush(Color.FromArgb((int)(210*Math.Sin(t*Math.PI)),White)))
                    for(int i=0;i<22;i++)
                    {
                        float x=486+(i*183)%477+22*rise;
                        float y=319-(i*47)%85-(35+i%4*18)*rise;
                        g.FillEllipse(seed,x,y,3+i%4,3);
                    }
            }
        }
    }
}
