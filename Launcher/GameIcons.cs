using System;
using System.Drawing;
using System.Drawing.Drawing2D;

internal static partial class Launcher
{
    internal sealed partial class Dashboard
    {
        // Pure managed GDI+ vector icons (no native DLL extraction or LoadLibrary).
        static class GameIcons
        {
            static readonly Bitmap[] icons = new Bitmap[7];

            static GameIcons()
            {
                icons[0] = DrawSlime(Color.FromArgb(245, 118, 168), Color.FromArgb(255, 168, 204), Color.FromArgb(204, 72, 126), false);
                icons[1] = DrawRanch();
                icons[2] = DrawMods();
                icons[3] = DrawSettings();
                icons[4] = DrawSaves();
                icons[5] = DrawUpdates();
                icons[6] = DrawSlime(Color.FromArgb(148, 160, 178), Color.FromArgb(196, 206, 220), Color.FromArgb(100, 112, 130), true);
            }

            static Bitmap Canvas(Action<Graphics> paint)
            {
                var bmp = new Bitmap(128, 128);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Transparent);
                    paint(g);
                }
                return bmp;
            }

            static Bitmap DrawSlime(Color main, Color highlight, Color shade, bool tabby)
            {
                return Canvas(g =>
                {
                    if (tabby)
                    {
                        using (var ear = new SolidBrush(main))
                        using (var earPen = new Pen(shade, 4))
                        {
                            var left = new[] { new Point(22, 48), new Point(28, 16), new Point(54, 34) };
                            var right = new[] { new Point(106, 48), new Point(100, 16), new Point(74, 34) };
                            g.FillPolygon(ear, left);
                            g.DrawPolygon(earPen, left);
                            g.FillPolygon(ear, right);
                            g.DrawPolygon(earPen, right);
                        }
                    }
                    using (var body = new GraphicsPath())
                    {
                        body.AddEllipse(14, 24, 100, 88);
                        using (var brush = new LinearGradientBrush(new Rectangle(14, 24, 100, 88), highlight, main, 75f))
                            g.FillPath(brush, body);
                        using (var outline = new Pen(shade, 5))
                            g.DrawPath(outline, body);
                    }
                    if (tabby)
                    {
                        using (var stripe = new Pen(shade, 6) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        {
                            g.DrawLine(stripe, 56, 30, 56, 44);
                            g.DrawLine(stripe, 64, 27, 64, 46);
                            g.DrawLine(stripe, 72, 30, 72, 44);
                        }
                    }
                    using (var gloss = new SolidBrush(Color.FromArgb(120, 255, 255, 255)))
                        g.FillEllipse(gloss, 28, 36, 26, 14);
                    using (var dark = new SolidBrush(Color.FromArgb(44, 55, 66)))
                    {
                        g.FillEllipse(dark, 40, 56, 13, 16);
                        g.FillEllipse(dark, 75, 56, 13, 16);
                    }
                    using (var eyeSpark = new SolidBrush(Color.White))
                    {
                        g.FillEllipse(eyeSpark, 43, 59, 5, 5);
                        g.FillEllipse(eyeSpark, 78, 59, 5, 5);
                    }
                    using (var smile = new Pen(Color.FromArgb(44, 55, 66), 5) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        if (tabby)
                        {
                            g.DrawArc(smile, 49, 70, 15, 12, 10, 160);
                            g.DrawArc(smile, 64, 70, 15, 12, 10, 160);
                        }
                        else
                        {
                            g.DrawArc(smile, 48, 66, 32, 22, 15, 150);
                        }
                    }
                });
            }

            static Bitmap DrawRanch()
            {
                return Canvas(g =>
                {
                    using (var wall = new SolidBrush(Color.FromArgb(245, 230, 200)))
                    using (var pen = new Pen(Color.FromArgb(52, 85, 98), 5))
                    {
                        g.FillRectangle(wall, 28, 56, 72, 52);
                        g.DrawRectangle(pen, 28, 56, 72, 52);
                    }
                    using (var roof = new SolidBrush(Color.FromArgb(224, 74, 130)))
                    using (var pen = new Pen(Color.FromArgb(148, 42, 86), 5))
                    {
                        var pts = new[] { new Point(16, 62), new Point(64, 20), new Point(112, 62) };
                        g.FillPolygon(roof, pts);
                        g.DrawPolygon(pen, pts);
                    }
                    using (var door = new SolidBrush(Color.FromArgb(52, 179, 213)))
                        g.FillRectangle(door, 52, 74, 24, 34);
                });
            }

            static Bitmap DrawMods()
            {
                return Canvas(g =>
                {
                    using (var fill = new SolidBrush(Color.FromArgb(88, 196, 178)))
                    using (var pen = new Pen(Color.FromArgb(36, 118, 108), 5))
                    {
                        g.FillRectangle(fill, 26, 38, 76, 64);
                        g.DrawRectangle(pen, 26, 38, 76, 64);
                        g.FillEllipse(fill, 50, 22, 28, 28);
                        g.DrawEllipse(pen, 50, 22, 28, 28);
                        g.FillEllipse(fill, 90, 56, 24, 28);
                        g.DrawEllipse(pen, 90, 56, 24, 28);
                    }
                });
            }

            static Bitmap DrawSettings()
            {
                return Canvas(g =>
                {
                    using (var gear = new Pen(Color.FromArgb(52, 85, 98), 14))
                        g.DrawEllipse(gear, 34, 34, 60, 60);
                    using (var tooth = new SolidBrush(Color.FromArgb(52, 85, 98)))
                    {
                        for (int i = 0; i < 8; i++)
                        {
                            double a = i * Math.PI / 4.0;
                            float cx = 64 + (float)(Math.Cos(a) * 42);
                            float cy = 64 + (float)(Math.Sin(a) * 42);
                            g.FillEllipse(tooth, cx - 10, cy - 10, 20, 20);
                        }
                    }
                    using (var core = new SolidBrush(Color.FromArgb(232, 249, 245)))
                        g.FillEllipse(core, 48, 48, 32, 32);
                });
            }

            static Bitmap DrawSaves()
            {
                return Canvas(g =>
                {
                    using (var body = new SolidBrush(Color.FromArgb(239, 186, 84)))
                    using (var pen = new Pen(Color.FromArgb(148, 104, 34), 5))
                    {
                        g.FillRectangle(body, 22, 38, 84, 66);
                        g.DrawRectangle(pen, 22, 38, 84, 66);
                        g.FillRectangle(body, 22, 24, 36, 18);
                        g.DrawRectangle(pen, 22, 24, 36, 18);
                    }
                    using (var label = new SolidBrush(Color.White))
                        g.FillRectangle(label, 38, 56, 52, 34);
                });
            }

            static Bitmap DrawUpdates()
            {
                return Canvas(g =>
                {
                    using (var ring = new Pen(Color.FromArgb(52, 179, 213), 12) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        g.DrawArc(ring, 24, 24, 80, 80, 210, 280);
                    }
                    using (var arrow = new SolidBrush(Color.FromArgb(52, 179, 213)))
                    {
                        g.FillPolygon(arrow, new[] { new Point(92, 22), new Point(112, 46), new Point(78, 48) });
                    }
                });
            }

            internal static Bitmap Get(int index)
            {
                return index >= 0 && index < icons.Length ? icons[index] : null;
            }
        }
    }
}
