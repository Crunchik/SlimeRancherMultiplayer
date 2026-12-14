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
                    Invalidate(new Rectangle(436,96,584,432));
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
                        g.DrawLine(pen,40,76,1020,76);
                        g.DrawLine(pen,40,548,1020,548);
                    }
                    Write(g,"0.8.0",964,568,16,Secondary);
                    if(home)
                    {
                        Write(g,"Slime Rancher",48,168,50,Ink,"Georgia");
                        Write(g,"Multiplayer",48,224,50,Pine,"Georgia");
                        Write(g,"Откройте F8 в игре, чтобы создать",48,320,18,Secondary);
                        Write(g,"лобби или присоединиться к другу",48,348,18,Secondary);
                    }
                    var state=g.Save();
                    int w=home?584:208;
                    g.TranslateTransform(home?436:40,100);
                    using(var shape=Round(w,424,24))
                    {
                        g.SetClip(shape);
                        float sw=painting.Height*w/424f;
                        float left=Math.Min(painting.Width-sw,painting.Width*.695f-sw*.5f);
                        g.DrawImage(painting,new Rectangle(0,0,w,424),left,0,sw,painting.Height,GraphicsUnit.Pixel);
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
                        float x=456+(i*183)%498+22*rise;
                        float y=474-(i*47)%120-(48+i%4*24)*rise;
                        g.FillEllipse(seed,x,y,3+i%4,3);
                    }
            }
        }
    }
}
