using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Runtime.InteropServices;

internal static partial class Launcher
{
    internal sealed partial class Dashboard : Form
    {
        static readonly Color Paper=Color.FromArgb(183,231,236), Ink=Color.FromArgb(34,54,67),
            Secondary=Color.FromArgb(52,86,102), Pine=Color.FromArgb(200,45,103), Sand=Color.FromArgb(214,243,239),
            Rule=Color.FromArgb(130,202,214), White=Color.FromArgb(244,253,248), Ocean=Color.FromArgb(235,240,145);
        static readonly Color Rim=Color.FromArgb(52,179,213), DeepRim=Color.FromArgb(22,139,172);
        readonly Library library;
        readonly Meadow body=new Meadow();
        readonly Panel content=new Panel { BackColor=Paper };
        readonly Button[] navigation=new Button[5];
        readonly Button play;
        readonly Button quickUpdate;
        readonly Label status;
        bool busy, installedOnly;
        int page;
        internal Dashboard(string cache)
        {
            library=new Library(cache);
            cloud=new CloudUpdate(cache);
            AutoScaleMode=AutoScaleMode.None;
            ClientSize=new Size(1060,610);
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            FormBorderStyle=FormBorderStyle.FixedSingle;
            MaximizeBox=false;
            StartPosition=FormStartPosition.CenterScreen;
            Text="Slime Rancher Multiplayer "+CloudUpdate.Current;
            BackColor=Paper;
            DoubleBuffered=true;
            body.Size=ClientSize;
            Controls.Add(body);
            play=Add(body,"Играть",0,0,290,66,()=>Work(()=>Run(library.Cache,"launch",Report),"Игра запущена",true),true);
            string[] pages={"Ранчо","Моды","Настройки","Сохранения","Обновления"};
            for(int i=0;i<pages.Length;i++)
            {
                int target=i;
                navigation[i]=Add(body,pages[i],0,0,228,48,()=>Render(target),false,true);
            }
            content.SetBounds(276,92,752,442);
            body.Controls.Add(content);
            status=LabelAt(body,"",298,555,608,37,15,false,Secondary);
            status.BackColor=Sand;
            quickUpdate=Add(body,"Обновить",790,551,168,44,InstallCloud,true);
            quickUpdate.Visible=false;
            FormClosing+=(s,e)=>e.Cancel=busy && e.CloseReason==CloseReason.UserClosing;
            FormClosed+=(s,e)=>{if(Icon!=null)Icon.Dispose();};
            transition.Tick+=(s,e)=>StepPage();
            Disposed+=(s,e)=>transition.Dispose();
            Shown+=(s,e)=>{UpdateMotion(); if(Opacity>0)CheckCloud(true);};
            Resize+=(s,e)=>UpdateMotion();
            Render(0);
        }

        readonly Timer transition=new Timer{Interval=16};
        readonly Stopwatch transitionClock=new Stopwatch();
        bool CanAnimate {get{return library!=null && !library.Still && Visible && WindowState!=FormWindowState.Minimized && Opacity>0;}}
        void StepPage()
        {
            double remaining=CanAnimate?Math.Max(0,1-transitionClock.Elapsed.TotalMilliseconds/175):0;
            content.Top=92+(int)Math.Round(11*remaining*remaining*remaining);
            if(remaining==0){transition.Stop();transitionClock.Reset();}
        }
        void UpdateMotion()
        {
            if(!CanAnimate)StepPage();
            if(library!=null)body.Animate(!library.Still && Visible && WindowState!=FormWindowState.Minimized);
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        static void SetWindowCorners(Form form)
        {
            // Desktop Window Manager draws and clips the outer corners on Windows 11.
            if (Environment.OSVersion.Platform != PlatformID.Win32NT || Environment.OSVersion.Version.Major < 6) return;
            const int cornerPreference = 33;
            int round = 2;
            DwmSetWindowAttribute(form.Handle, cornerPreference, ref round, sizeof(int));
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SetWindowCorners(this);
        }

        static Label LabelAt(Control c,string text,int x,int y,int w,int h,int size,bool semibold,Color color)
        {
            var label = new Label {Text=text,ForeColor=color,BackColor=Color.Transparent,
                Font=new Font(semibold?"Segoe UI Semibold":"Segoe UI",size,GraphicsUnit.Pixel),
                AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false};
            label.SetBounds(x,y,w,h);
            c.Controls.Add(label);
            return label;
        }

        sealed class Key : Button
        {
            internal Color Normal, Over, Down;
            internal Key()
            {
                timer.Tick+=StepHover;
                SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
                FlatStyle=FlatStyle.Flat;
                FlatAppearance.BorderSize=0;
                UseVisualStyleBackColor=false;
                BackColor=Paper;
            }
            bool hover,pressed;
            float amount, startAmount, target;
            readonly Stopwatch fade=new Stopwatch();
            readonly Timer timer=new Timer {Interval=16};
            void ChangeHover(bool over)
            {
                hover=over;
                target=over?1:0;
                var parent=FindForm() as Dashboard;
                timer.Stop();
                if(parent==null || !parent.CanAnimate)amount=target;
                else
                {
                    startAmount=amount;
                    fade.Restart();
                    timer.Start();
                }
                Invalidate();
            }
            void StepHover(object sender,EventArgs e)
            {
                float t=Math.Min(1f,(float)fade.Elapsed.TotalMilliseconds/125f);
                amount=target+(startAmount-target)*(1-t)*(1-t);
                if(t>=1){timer.Stop();fade.Reset();}
                Invalidate();
            }
            protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
            protected override void OnMouseEnter(EventArgs e){ChangeHover(true);base.OnMouseEnter(e);}
            protected override void OnMouseLeave(EventArgs e){ChangeHover(false);base.OnMouseLeave(e);}
            protected override void OnMouseDown(MouseEventArgs e){pressed=true;Invalidate();base.OnMouseDown(e);}
            protected override void OnMouseUp(MouseEventArgs e){pressed=false;Invalidate();base.OnMouseUp(e);}
            protected override void OnMouseCaptureChanged(EventArgs e){pressed=false;Invalidate();base.OnMouseCaptureChanged(e);}
            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;
                var scene=Parent as Meadow;
                if(scene!=null)scene.PaintSlice(g,Bounds);
                else g.Clear(Parent==null?Paper:Parent.BackColor);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                bool down=pressed && hover;
                bool start=Text=="Играть";
                bool nav=scene!=null && !start && Text!="Обновить";
                Color ink=Enabled?ForeColor:Secondary;

                Color baseColor=Normal;
                Color face=!Enabled?Sand:down?Down:Color.FromArgb(
                    (int)(baseColor.R+(Over.R-baseColor.R)*amount),
                    (int)(baseColor.G+(Over.G-baseColor.G)*amount),
                    (int)(baseColor.B+(Over.B-baseColor.B)*amount));
                using(var fill=new SolidBrush(face))
                using(var shape=Round(Width-5,Height-5,Math.Min(20,(Height-5)/2)))
                {
                    g.TranslateTransform(2,2);
                    g.FillPath(fill,shape);
                    if(Focused && ShowFocusCues)
                        using(var pen=new Pen(Ink,2))g.DrawPath(pen,shape);
                    g.ResetTransform();
                }

                var rect=new Rectangle(0,down?1:0,Width,Height);
                if(scene!=null && Text!="Обновить")
                {
                    Symbol(g,Text,start?Width/2-48:22,rect.Height/2,ink);
                    rect.X+=start?14:38;
                }
                TextRenderer.DrawText(g,Text,Font,rect,ink,(nav?TextFormatFlags.Left:TextFormatFlags.HorizontalCenter)|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
            }
        }

        Button Add(Control c,string title,int x,int y,int w,int h,Action action,bool primary=false,bool bare=false)
        {
            var button = MakeButton(c,title,x,y,w,h,primary,bare);
            button.Click += delegate { try {action();}catch(Exception ex){Error(ex);} };
            return button;
        }

        static Button MakeButton(Control c,string title,int x,int y,int w,int h,bool primary,bool bare)
        {
            var button=new Key{Text=title,Normal=primary?Pine:bare?White:Sand,ForeColor=primary?White:Ink,
                Over=primary?Color.FromArgb(229,68,124):Rule,Down=primary?Color.FromArgb(169,40,90):Rule,
                Font=new Font("Segoe UI Semibold",h>50?21:bare?17:16,GraphicsUnit.Pixel),Cursor=Cursors.Hand};
            button.SetBounds(x,y,w,h);
            c.Controls.Add(button);
            return button;
        }
        void Error(Exception ex)
        {
            status.Text = "Не удалось выполнить действие";
            ShowNotice(this,"Не удалось выполнить действие",ex.Message,false);
        }
        internal static bool ShowNotice(IWin32Window owner,string title,string message,bool confirm)
        {
            using (var dialog = new Form())
            {
                dialog.Text = title;
                dialog.HandleCreated += (s,e) => SetWindowCorners(dialog);
                dialog.FormBorderStyle = FormBorderStyle.FixedDialog;
                dialog.MaximizeBox = false;
                dialog.MinimizeBox = false;
                dialog.ShowInTaskbar = false;
                dialog.StartPosition = owner==null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
                dialog.BackColor = Paper;
                dialog.ClientSize = new Size(494,267);
                LabelAt(dialog,title,24,16,446,42,25,true,Ink);
                Line(dialog,24,66,446,1);
                var detail = new TextBox { Multiline=true,ReadOnly=true,BorderStyle=BorderStyle.None,
                    BackColor=Paper,ForeColor=Ink,WordWrap=true,ScrollBars=ScrollBars.Vertical,
                    Font=new Font("Segoe UI",16,GraphicsUnit.Pixel),Text=message,TabStop=false };
                detail.SetBounds(25,82,445,110);
                dialog.Controls.Add(detail);
                var dismiss = MakeButton(dialog,confirm?"Отмена":"Закрыть",24,209,211,37,false,false);
                dismiss.DialogResult = DialogResult.Cancel;
                dialog.CancelButton = dismiss;
                dialog.ActiveControl = dismiss;
                if (confirm)
                {
                    var proceed = MakeButton(dialog,"Импортировать",259,209,211,37,true,false);
                    proceed.DialogResult = DialogResult.OK;
                }
                else dialog.AcceptButton = dismiss;
                return (owner==null ? dialog.ShowDialog() : dialog.ShowDialog(owner)) == DialogResult.OK;
            }
        }

        static GraphicsPath Round(int w,int h,int radius)
        {
            var p=new GraphicsPath();
            int d=radius*2;
            p.AddArc(0,0,d,d,180,90);p.AddArc(w-d,0,d,d,270,90);
            p.AddArc(w-d,h-d,d,d,0,90);p.AddArc(0,h-d,d,d,90,90);p.CloseFigure();
            return p;
        }

        sealed class RoundedCard : Panel
        {
            internal RoundedCard()
            {
                DoubleBuffered = true;
                BackColor = White;
            }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                var graphics = e.Graphics;
                var scene=Parent as Meadow;
                if(scene!=null)scene.PaintSlice(graphics,Bounds);
                else graphics.Clear(Parent == null ? Paper : Parent.BackColor);
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.TranslateTransform(2,2);
                using (var shape = Round(Width-5,Height-5,16))
                using (var fill = new SolidBrush(BackColor))
                using (var edge = new Pen(scene==null?Rule:White,1f))
                {
                    graphics.FillPath(fill,shape);
                    graphics.DrawPath(edge,shape);
                }
                graphics.ResetTransform();
            }
        }

        static void Line(Control parent,int x,int y,int w,int h)
        {
            var line=new Panel {BackColor=Rule,TabStop=false};
            line.SetBounds(x,y,w,h);
            parent.Controls.Add(line);
        }

        void Render(int section)
        {
            content.SuspendLayout();
            while(content.Controls.Count>0)content.Controls[0].Dispose();
            bool animateChange=section!=page && section!=0 && CanAnimate;
            page=section;
            bool home=page==0;
            content.Visible=!home;
            play.SetBounds(home?320:859,home?448:22,home?662:154,home?58:42);
            for (int i=0;i<navigation.Length;i++)
            {
                var tab=(Key)navigation[i];
                tab.SetBounds(33,104+i*60,207,54);
                bool selected=i==section;
                tab.Normal=selected?Ocean:Sand;
                tab.Over=selected?Ocean:White;
                tab.Down=Rule;
                tab.ForeColor=Ink;
                tab.Invalidate();
            }
            body.Page(section);
            status.Text="";
            if(page==0)
            {
                int count=library.Files.Count(Library.Enabled);
                var last=library.LastWorldSave();
                status.Text=(last.HasValue?"Ранчо сохранено   "+last.Value.ToString("dd.MM.yyyy   HH:mm"):"Сетевых сохранений пока нет")+
                    (library.Safe?"       Без дополнительных модов":"       Включено модов   "+count);
            }
            else if(page==1) Mods();
            else if(page==2) Settings();
            else if(page==3) Saves();
            else Updates();
            bool offer=available!=null && page!=4;
            quickUpdate.Visible=offer;
            status.Width=offer?470:625;
            if(offer)status.Text="Доступна версия "+available.Version;
            if(available!=null && page!=4)
            {
                navigation[4].ForeColor=Pine;
                navigation[4].Invalidate();
            }
            content.ResumeLayout();
            transition.Stop();
            if(animateChange){transitionClock.Restart();StepPage();transition.Start();}
            else content.Top=92;
            if(home)play.Select();else navigation[section].Select();
        }

        void Saves()
        {
            Heading("Сохранения");
            Line(content,24,72,708,1);
            LabelAt(content,"Сетевое ранчо",24,100,680,36,26,true,Ink);
            DateTime? last = library.LastWorldSave();
            string progress = last.HasValue
                ? "Последнее сохранение   " + last.Value.ToString("dd.MM.yyyy  HH:mm")
                : "Сетевых сохранений пока нет";
            LabelAt(content,progress,24,140,688,32,17,false,Secondary);
            Add(content,"Открыть папку",24,184,220,44,()=>Open(library.Profile));
            Line(content,24,264,708,1);
            LabelAt(content,"Резервные копии",24,288,680,36,24,true,Ink);
            LabelAt(content,"Закройте игру перед созданием архива.",24,324,688,32,17,false,Secondary);
            var backup=Add(content,"Создать копию",24,376,220,44,()=>Work(library.Backup,"Копия сохранена",false),true);
            backup.Enabled=last.HasValue;
            Add(content,"Открыть копии",256,376,220,44,()=>Open(library.Backups));
            status.Text="Профиль мультиплеера хранится отдельно от одиночных сохранений.";
        }

        void Heading(string title)
        {
            LabelAt(content,title,24,4,448,52,32,true,Ink);
        }

        void ModCard(Control list,int x,int y,string title,string hint,string action,Action invoke)
        {
            var card=new RoundedCard();
            card.SetBounds(x,y,333,132);
            list.Controls.Add(card);
            LabelAt(card,title,15,11,302,30,19,true,Ink);
            LabelAt(card,hint,15,46,302,25,14,false,Secondary);
            Add(card,action,15,79,302,41,invoke);
        }

        void Mods()
        {
            Heading("Библиотека модов");
            Add(content,"Импорт DLL или ZIP",520,12,212,44,Import,false);
            var list=new Panel{AutoScroll=true,BackColor=Paper};
            Add(content,installedOnly?"Показать весь каталог":"Только установленные",
                24,68,248,40,()=>{installedOnly=!installedOnly;Render(1);});
            list.SetBounds(24,124,708,332);
            content.Controls.Add(list);
            int i=0;
            foreach(var mod in Catalog)
            {
                string path=Path.Combine(library.Shelf,mod.Name+".dll");
                bool installed=File.Exists(path);
                if (installedOnly && !installed) continue;
                ModCard(list,(i%2)*353,(i/2)*136,mod.Name,mod.About,
                    !installed?"Скачать":Library.Enabled(path)?"Отключить":"Включить",
                    ()=>{if(installed){Library.Toggle(path);Render(1);}else Work(()=>library.Download(mod),mod.Name+" установлен и включён",false);});
                i++;
            }
            foreach(string path in library.Files)
            {
                string name=Path.GetFileNameWithoutExtension(path);
                if(Catalog.Any(m=>m.Name.Equals(name,StringComparison.OrdinalIgnoreCase)))continue;
                bool active=Library.Enabled(path);
                ModCard(list,(i%2)*353,(i/2)*136,name,active?"Установлен и включён":"Отключён",active?"Отключить":"Включить",
                    ()=>{Library.Toggle(path);Render(1);});
                i++;
            }
            if (installedOnly)
            {
                if (i==0)
                    LabelAt(list,"Дополнительные моды ещё не установлены.",1,5,670,45,17,false,Secondary);
            }
            else
            {
                int y=((i+1)/2)*136;
                LabelAt(list,"На Nexus Mods",0,y,650,35,20,true,Ink);
                ModCard(list,0,y+42,"Extra Vac Slots","Больше ячеек инвентаря","На Nexus ↗",()=>Process.Start("https://www.nexusmods.com/slimerancher/mods/219"));
                ModCard(list,353,y+42,"More Vaccables","Больше предметов для вакпака","На Nexus ↗",()=>Process.Start("https://www.nexusmods.com/slimerancher/mods/4"));
            }
            status.Text=library.Safe?"Включён запуск без дополнительных модов.":"Для совместной игры включите одинаковые моды у обоих игроков.";
        }

        void Import()
        {
            using(var dialog=new OpenFileDialog{Filter="Мод SRML|*.dll;*.zip"})
            {
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                string path=dialog.FileName;
                if (!ShowNotice(this,"Импорт мода",Path.GetFileName(path)+"\n\nМод запускает код на компьютере. Продолжайте, если доверяете источнику файла.",true)) return;
                string name=Path.GetFileNameWithoutExtension(path);
                if(Catalog.Any(m=>m.Name.Equals(name,StringComparison.OrdinalIgnoreCase)))name+=" (импорт)";
                Work(()=>library.Install(path,name,path.EndsWith(".zip",StringComparison.OrdinalIgnoreCase),null),"Мод добавлен",false);
            }
        }
        sealed class Toggle : CheckBox
        {
            internal string Hint;
            internal Toggle()
            {
                SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
                Cursor=Cursors.Hand;
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;
                g.Clear(Paper);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                TextRenderer.DrawText(g,Text,Font,new Rectangle(0,6,600,30),Ink,TextFormatFlags.Left|TextFormatFlags.VerticalCenter);
                using(var hint=new Font("Segoe UI",15,GraphicsUnit.Pixel))
                    TextRenderer.DrawText(g,Hint,hint,new Rectangle(0,37,600,26),Secondary,TextFormatFlags.Left|TextFormatFlags.VerticalCenter);
                g.TranslateTransform(Width-57,21);
                using(var path=Round(52,28,14))
                using(var brush=new SolidBrush(Checked?Pine:Secondary))
                {
                    g.FillPath(brush,path);
                    if(Focused && ShowFocusCues) using(var pen=new Pen(Ink,2))g.DrawPath(pen,path);
                }
                using(var thumb=new SolidBrush(White))g.FillEllipse(thumb,Checked?27:3,3,22,22);
            }
        }

        void Option(string title,string hint,int y,bool initial,Action<bool> update)
        {
            var check=new Toggle{Text=title,Hint=hint,Checked=initial,ForeColor=Ink,Font=new Font("Segoe UI Semibold",18,GraphicsUnit.Pixel)};
            check.SetBounds(24,y,708,68);
            check.CheckedChanged+=delegate{try{update(check.Checked);library.Save();status.Text="Настройки сохранены";}catch(Exception e){Error(e);}};
            content.Controls.Add(check);
        }
        void Settings()
        {
            Heading("Настройки");
            Option("Оконный режим","Запросить разрешение 1280 × 720",68,library.Windowed,b=>library.Windowed=b);
            Option("Без дополнительных модов","Оставить включённым только мультиплеер",144,library.Safe,b=>library.Safe=b);
            Option("Закрывать лаунчер","После запуска игры",220,library.CloseOnPlay,b=>library.CloseOnPlay=b);
            Option("Анимация интерфейса","Плавные переходы, подсветка кнопок и пыльца",296,!library.Still,b=>{ library.Still=!b; UpdateMotion(); });
            for(int i=0;i<4;i++)Line(content,24,62+i*75,708,1);
            Add(content,"Открыть резервные копии",24,392,344,44,()=>Open(library.Backups));
            Add(content,"Открыть папку модов",388,392,344,44,()=>Open(library.Shelf));
            status.Text="Настройки сохраняются автоматически.";
        }

        void Open(string path){ Directory.CreateDirectory(path);Process.Start("explorer.exe","\""+path+"\""); }
        void Report(string message){BeginInvoke(new Action(()=>status.Text=message));}
        async void Work(Action task,string done,bool play)
        {
            if(busy)return;
            busy=true;body.Enabled=false;status.Text=play?"Проверяем игру и моды…":"Подготовка файлов…";
            try
            {
                await Task.Run(task);
                Render(page);status.Text=done;
                if(play&&library.CloseOnPlay){busy=false;Close();}
            }
            catch(Exception e){Error(e);}
            finally{busy=false;if(!IsDisposed)body.Enabled=true;}
        }
        internal void Export()
        {
            ShowInTaskbar=false;
            StartPosition=FormStartPosition.Manual;
            Location=new Point(-8000,-8000);
            Opacity=0;
            Show();
            for(int i=0;i<5;i++)
            {
                Render(i);
                using(var bitmap=new Bitmap(body.Width,body.Height))
                {
                    CreateControl();body.CreateControl();
                    using(var g=Graphics.FromImage(bitmap))g.Clear(Paper);
                    body.DrawToBitmap(bitmap,body.Bounds);
                    bitmap.Save(Path.Combine(library.Cache,"screen"+i+".png"));
                }
            }
        }
    }
}
