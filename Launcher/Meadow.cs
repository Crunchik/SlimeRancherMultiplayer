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
                    Invalidate(new Rectangle(522,100,490,420));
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
                    g.Clear(Paper);
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    using(var pen=new Pen(Rule))
                    {
                        g.DrawLine(pen,32,76,1028,76);
                        g.DrawLine(pen,32,548,1028,548);
                    }
                    Write(g,CloudUpdate.Current,958,568,16,Secondary);
                    var state=g.Save();
                    int w=home?996:207;
                    g.TranslateTransform(32,96);
                    using(var artPanel=new Bitmap(w,428))
                    using(var artGraphics=Graphics.FromImage(artPanel))
                    {
                        artGraphics.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                        artGraphics.InterpolationMode=InterpolationMode.HighQualityBicubic;
                        float sourceHeight=Math.Min(painting.Height,painting.Width*428f/w);
                        float sourceWidth=sourceHeight*w/428f;
                        float left=Math.Min(painting.Width-sourceWidth,painting.Width*.695f-sourceWidth*.5f);
                        artGraphics.DrawImage(painting,new Rectangle(0,0,w,428),left,(painting.Height-sourceHeight)*.50f,sourceWidth,sourceHeight,GraphicsUnit.Pixel);
                        if(home)
                        {
                            using(var shade=new LinearGradientBrush(new Rectangle(0,0,996,429),
                                Color.FromArgb(248,17,51,70),Color.FromArgb(0,17,51,70),0f))
                            {
                                shade.Blend=new Blend {Positions=new[]{0f,.42f,.75f,1f},Factors=new[]{0f,.26f,1f,1f}};
                                artGraphics.FillRectangle(shade,0,0,996,429);
                            }
                            Write(artGraphics,"Slime Rancher",28,100,64,White,"Trebuchet MS");
                            Write(artGraphics,"Multiplayer",29,169,58,Ocean,"Trebuchet MS");
                            Write(artGraphics,"Создайте лобби или найдите друга",33,255,19,White);
                            Write(artGraphics,"в игровом меню F8",33,282,19,White);
                        }
                        using(var brush=new TextureBrush(artPanel,WrapMode.Clamp))
                        using(var shape=Round(w,428,24))
                            g.FillPath(brush,shape);
                    }
                    g.Restore(state);
                }
                Animate(on);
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
                        float x=537+(i*183)%443+22*rise;
                        float y=474-(i*47)%120-(48+i%4*24)*rise;
                        g.FillEllipse(seed,x,y,3+i%4,3);
                    }
            }
        }
    }
}
