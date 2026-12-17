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
        static readonly Color Paper=Color.FromArgb(179,228,234), Ink=Color.FromArgb(44,55,66),
            Secondary=Color.FromArgb(52,85,98), Pine=Color.FromArgb(224,74,130), Sand=Color.FromArgb(211,240,236),
            Rule=Color.FromArgb(140,207,218), White=Color.FromArgb(232,249,245), Ocean=Color.FromArgb(239,244,154);
        static readonly Color Rim=Color.FromArgb(52,179,213);
        readonly Library library;
        readonly Meadow body=new Meadow();
        readonly Panel content=new Panel { BackColor=Paper };
        readonly Button[] navigation=new Button[5];
        readonly Button withMods, withoutMods, play, help, close, minimize;
        readonly Button quickUpdate;
        readonly Label status;
        bool busy, installedOnly;
        int page;
        internal Dashboard(string cache)
        {
            library=new Library(cache);
            cloud=new CloudUpdate(cache);
            AutoScaleMode=AutoScaleMode.None;
            ClientSize=new Size(928,696);
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            FormBorderStyle=FormBorderStyle.None;
            KeyPreview=true;
            MaximizeBox=false;
            StartPosition=FormStartPosition.CenterScreen;
            Text="Slime Rancher Multiplayer "+CloudUpdate.Current;
            BackColor=Paper;
            DoubleBuffered=true;
            body.Size=ClientSize;
            Controls.Add(body);
            body.MouseDown+=(s,e)=>{if(e.Button==MouseButtons.Left && e.Y<77) DragWindow();};
            KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape && !busy){e.Handled=true;Close();}};
            close=Add(body,"×",854,12,44,44,Close,true);
            minimize=Add(body,"−",802,12,44,44,()=>WindowState=FormWindowState.Minimized,false);
            close.AccessibleName="Закрыть лаунчер";
            minimize.AccessibleName="Свернуть лаунчер";
            ((Key)close).Chrome=true;
            close.ForeColor=Ink;
            ((Key)minimize).Chrome=true;
            play=Add(body,"Играть",0,0,290,66,()=>Work(()=>Run(library.Cache,"launch",Report),"Игра запущена",true),true);
            help=Add(body,"Как играть вдвоём",374,582,500,49,ShowPlayHelp,false);
            withMods=Add(body,"Включить",374,300,246,49,()=>SetMods(true));
            withoutMods=Add(body,"Отключить",628,300,246,49,()=>SetMods(false));
            string[] pages={"Ранчо","Моды","Настройки","Сохранения","Обновления"};
            for(int i=0;i<pages.Length;i++)
            {
                int target=i;
                navigation[i]=Add(body,pages[i],0,0,228,48,()=>Render(target),false,true);
            }
            content.SetBounds(347,104,550,483);
            body.Controls.Add(content);
            status=LabelAt(body,"",363,594,526,38,15,false,Secondary);
            status.BackColor=Paper;
            status.Font=new Font("Segoe UI Semibold",18,GraphicsUnit.Pixel);
            quickUpdate=Add(body,"Обновить",704,591,185,44,InstallCloud,true);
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
            content.Top=104+(int)Math.Round(11*remaining*remaining*remaining);
            if(remaining==0){transition.Stop();transitionClock.Reset();}
        }
        void UpdateMotion()
        {
            if(!CanAnimate)StepPage();
            if(library!=null)body.Animate(!library.Still && Visible && WindowState!=FormWindowState.Minimized);
        }

        [DllImport("user32.dll")]
        static extern bool ReleaseCapture();
        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam);

        void DragWindow()
        {
            ReleaseCapture();
            SendMessage(Handle,0xA1,new IntPtr(2),IntPtr.Zero);
        }

        void ShowPlayHelp()
        {
            ShowNotice(this,"Как играть вдвоём",
                "1. Запустите Steam и игру из лаунчера на обоих ПК.\r\n" +
                "2. Хост открывает F8, создаёт лобби и загружает ранчо.\r\n" +
                "3. Гость принимает приглашение и выбирает «Войти на ранчо» в F8.",
                false);
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Use one clip so the painted background reaches the curve.
            if (Environment.OSVersion.Version.Major >= 6)
            {
                const int cornerPreference = 33;
                int round = 1;
                DwmSetWindowAttribute(Handle, cornerPreference, ref round, sizeof(int));
            }
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (ClientSize.Width < 24 || ClientSize.Height < 24) return;
            using (var shape = Round(ClientSize.Width, ClientSize.Height, 12))
            {
                var old = Region;
                Region = new Region(shape);
                if (old != null) old.Dispose();
            }
        }

        static Label LabelAt(Control c,string text,int x,int y,int w,int h,int size,bool semibold,Color color)
        {
            var label = new Label {Text=text,ForeColor=color,BackColor=Color.Transparent,
                Font=new Font("Segoe UI",size,semibold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel),
                AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false};
            label.SetBounds(x,y,w,h);
            c.Controls.Add(label);
            return label;
        }

        sealed class Key : Button
        {
            internal Color Normal, Over, Down;
            internal bool Chrome;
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

                bool nav=scene!=null && !Chrome && IsSection(Text);
                Color ink=Enabled?ForeColor:Color.FromArgb(86,114,126);

                Color baseColor=Normal;
                Color face=!Enabled?Color.FromArgb(201,222,224):down?Down:Color.FromArgb(
                    (int)(baseColor.R+(Over.R-baseColor.R)*amount),
                    (int)(baseColor.G+(Over.G-baseColor.G)*amount),
                    (int)(baseColor.B+(Over.B-baseColor.B)*amount));
                using(var fill=new SolidBrush(face))
                using(var shape=Round(Width-(Chrome?4:5),Height-(Chrome?4:5),Chrome?(Height-4)/2:Math.Min(21,(Height-5)/2)))
                {
                    g.TranslateTransform(2,2);
                    if(!Chrome && !nav && Normal==Pine && !down)
                    {
                        using(var shadow=new SolidBrush(Color.FromArgb(192,60,106)))g.FillPath(shadow,shape);
                        g.ScaleTransform(1f,1f-5f/(Height-5));
                    }
                    g.FillPath(fill,shape);
                    if(!Chrome && !nav && Normal==White)
                        using(var border=new Pen(Rule,1.6f))g.DrawPath(border,shape);
                    if(Focused && ShowFocusCues)
                        using(var pen=new Pen(Ink,2))g.DrawPath(pen,shape);
                    g.ResetTransform();
                }

                var rect=new Rectangle(0,down?1:0,Width,Height);
                if(nav)
                {
                    GameIcon(g,Text=="Ранчо"?1:Text=="Моды"?2:Text=="Настройки"?3:Text=="Сохранения"?4:5,39,Height/2,48);
                    int inset=GameIcons.Get(1)==null?22:70; rect.X+=inset; rect.Width-=inset;
                }
                if(Chrome)
                {
                    float x=Width/2f, y=Height/2f;
                    using(var stroke=new Pen(ink,2.2f){StartCap=LineCap.Round,EndCap=LineCap.Round})
                    {
                        if(Text=="×")
                        {
                            g.DrawLine(stroke,x-5,y-5,x+5,y+5);
                            g.DrawLine(stroke,x-5,y+5,x+5,y-5);
                        }
                        else g.DrawLine(stroke,x-5,y,x+5,y);
                    }
                    return;
                }
                TextRenderer.DrawText(g,Text,Font,rect,ink,(nav?TextFormatFlags.Left:TextFormatFlags.HorizontalCenter)|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
            }
        }

        static bool IsSection(string text)
        {
            return text=="Ранчо" || text=="Моды" || text=="Настройки" || text=="Сохранения" || text=="Обновления";
        }

        Button Add(Control c,string title,int x,int y,int w,int h,Action action,bool primary=false,bool bare=false)
        {
            var button = MakeButton(c,title,x,y,w,h,primary,bare);
            button.Click += delegate { try {action();}catch(Exception ex){Error(ex);} };
            return button;
        }

        static Button MakeButton(Control c,string title,int x,int y,int w,int h,bool primary,bool bare)
        {
            var button=new Key{Text=title,Normal=primary?Pine:bare?Sand:White,ForeColor=primary?White:Ink,
                Over=primary?Color.FromArgb(229,68,124):Rule,Down=primary?Color.FromArgb(169,40,90):Rule,
                Font=new Font("Segoe UI",h>50?19:18,FontStyle.Bold,GraphicsUnit.Pixel),Cursor=Cursors.Hand};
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
                dialog.FormBorderStyle = FormBorderStyle.None;
                dialog.ShowInTaskbar = false;
                dialog.StartPosition = owner==null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
                dialog.BackColor = Rim;
                dialog.ClientSize = new Size(548,296);
                using(var shape=Round(dialog.ClientSize.Width,dialog.ClientSize.Height,21))
                    dialog.Region=new Region(shape);
                LabelAt(dialog,title,24,13,500,43,25,true,Ink);
                var sheet=Card(dialog,14,64,520,215);
                var detail = new TextBox { Multiline=true,ReadOnly=true,BorderStyle=BorderStyle.None,
                    BackColor=White,ForeColor=Ink,WordWrap=true,ScrollBars=ScrollBars.Vertical,
                    Font=new Font("Segoe UI",17,GraphicsUnit.Pixel),Text=message,TabStop=false };
                detail.SetBounds(18,16,484,128);
                sheet.Controls.Add(detail);
                var dismiss=MakeButton(sheet,confirm?"Отмена":"Закрыть",18,152,confirm?232:484,48,!confirm,false);
                dismiss.DialogResult = confirm?DialogResult.Cancel:DialogResult.OK;
                dialog.CancelButton=dismiss;
                dialog.ActiveControl=dismiss;
                if(confirm)
                {
                    var proceed=MakeButton(sheet,"Импортировать",269,152,233,48,true,false);
                    proceed.DialogResult=DialogResult.OK;
                }
                else dialog.AcceptButton=dismiss;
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

        void SetMods(bool enabled)
        {
            bool old=library.Safe;
            library.Safe=!enabled;
            try {library.Save();}
            catch {library.Safe=old;throw;}
            Render(0);
        }

        void Render(int section)
        {
            content.SuspendLayout();
            while(content.Controls.Count>0)content.Controls[0].Dispose();
            bool animateChange=section!=page && section!=0 && CanAnimate;
            page=section;
            bool home=page==0;
            content.Visible=!home;
            play.Visible=home;
            play.SetBounds(374,520,500,51);
            help.Visible=withMods.Visible=withoutMods.Visible=home;
            ((Key)withMods).Normal=library.Safe?White:Ocean;
            ((Key)withoutMods).Normal=library.Safe?Ocean:White;
            withMods.Invalidate();withoutMods.Invalidate();
            status.Left=home?375:363;
            status.Height=home?65:44;
            status.Top=home?379:604;
            quickUpdate.Top=home?449:602;
            status.BringToFront();
            quickUpdate.BringToFront();
            for (int i=0;i<navigation.Length;i++)
            {
                var tab=(Key)navigation[i];
                tab.SetBounds(30,161+i*65,276,55);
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
                    Environment.NewLine+(library.Safe?"Только мультиплеер":"Включено модов   "+count);
            }
            else if(page==1) Mods();
            else if(page==2) Settings();
            else if(page==3) Saves();
            else Updates();
            bool offer=available!=null && page!=4;
            quickUpdate.Visible=offer;
            status.Width=home?500:offer?324:526;
            if(offer)status.Text="Доступна версия "+available.Version;
            if(available!=null && page!=4)
            {
                navigation[4].ForeColor=Pine;
                navigation[4].Invalidate();
            }
            content.ResumeLayout();
            transition.Stop();
            if(animateChange){transitionClock.Restart();StepPage();transition.Start();}
            else content.Top=104;
            if(home)play.Select();else navigation[section].Select();
        }

        void Saves()
        {
            Heading("Сохранения");
            DateTime? last=library.LastWorldSave();
            var ranch=Card(content,14,76,528,164);
            LabelAt(ranch,"Сетевое ранчо",18,11,490,34,22,true,Ink);
            LabelAt(ranch,last.HasValue
                ?"Последнее сохранение   "+last.Value.ToString("dd.MM.yyyy  HH:mm")
                :"Сетевых сохранений пока нет",18,49,492,35,17,false,Secondary);
            Add(ranch,"Открыть папку",18,98,220,45,()=>Open(library.Profile));

            var backups=Card(content,14,253,528,178);
            LabelAt(backups,"Резервные копии",18,13,490,36,22,true,Ink);
            LabelAt(backups,"Закройте игру перед созданием копии.",18,54,492,35,17,false,Secondary);
            var backup=Add(backups,"Создать копию",18,109,230,46,()=>Work(library.Backup,"Копия сохранена",false),true);
            backup.Enabled=last.HasValue;
            Add(backups,"Открыть копии",264,109,245,46,()=>Open(library.Backups));
        }

        void Heading(string title)
        {
            LabelAt(content,title,14,4,510,52,32,true,Ink);
        }

        static RoundedCard Card(Control parent,int x,int y,int width,int height)
        {
            var card=new RoundedCard();
            card.SetBounds(x,y,width,height);
            parent.Controls.Add(card);
            return card;
        }

        void ModCard(Control list,int y,string title,string hint,string action,Action invoke)
        {
            var card=Card(list,0,y,505,70);
            LabelAt(card,title,16,6,327,26,17,true,Ink);
            LabelAt(card,hint,16,31,327,28,14,false,Secondary);
            Add(card,action,351,14,137,42,invoke,action=="Скачать");
        }

        void Mods()
        {
            Heading("Моды");
            Add(content,"Импорт DLL или ZIP",333,9,209,46,Import,false);
            var list=new Panel{AutoScroll=true,BackColor=Paper};
            Add(content,installedOnly?"Показать весь каталог":"Только установленные",
                14,67,252,42,()=>{installedOnly=!installedOnly;Render(1);});
            list.SetBounds(14,122,528,347);
            content.Controls.Add(list);
            int y=0;
            foreach(var mod in Catalog)
            {
                string path=Path.Combine(library.Shelf,mod.Name+".dll");
                bool installed=File.Exists(path);
                if (installedOnly && !installed) continue;
                ModCard(list,y,mod.Name,mod.About,
                    !installed?"Скачать":Library.Enabled(path)?"Отключить":"Включить",
                    ()=>{if(installed){Library.Toggle(path);Render(1);}else Work(()=>library.Download(mod),mod.Name+" установлен и включён",false);});
                y+=76;
            }
            foreach(string path in library.Files)
            {
                string name=Path.GetFileNameWithoutExtension(path);
                if(Catalog.Any(m=>m.Name.Equals(name,StringComparison.OrdinalIgnoreCase)))continue;
                bool active=Library.Enabled(path);
                ModCard(list,y,name,active?"Установлен и включён":"Отключён",active?"Отключить":"Включить",
                    ()=>{Library.Toggle(path);Render(1);});
                y+=76;
            }
            if (installedOnly)
            {
                if (y==0)
                    LabelAt(list,"Дополнительные моды ещё не установлены.",1,5,505,44,17,false,Secondary);
            }
            else
            {
                LabelAt(list,"На Nexus Mods",4,y,488,35,18,true,Ink);
                ModCard(list,y+36,"Extra Vac Slots","Больше ячеек инвентаря","На Nexus ↗",()=>Process.Start("https://www.nexusmods.com/slimerancher/mods/219"));
                ModCard(list,y+112,"More Vaccables","Больше предметов для вакпака","На Nexus ↗",()=>Process.Start("https://www.nexusmods.com/slimerancher/mods/4"));
            }
            status.Text=library.Safe?"Запуск без дополнительных модов.":"Для игры вдвоём включите одинаковые моды.";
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
                using(var shape=Round(Width-1,Height-1,15))
                using(var fill=new SolidBrush(White))g.FillPath(fill,shape);
                TextRenderer.DrawText(g,Text,Font,new Rectangle(15,4,Width-90,28),Ink,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
                using(var hint=new Font("Segoe UI",14,GraphicsUnit.Pixel))
                    TextRenderer.DrawText(g,Hint,hint,new Rectangle(15,31,Width-90,24),Secondary,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
                g.TranslateTransform(Width-68,16);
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
            var check=new Toggle{Text=title,Hint=hint,Checked=initial,ForeColor=Ink,Font=new Font("Segoe UI Semibold",17,GraphicsUnit.Pixel)};
            check.SetBounds(14,y,528,60);
            check.CheckedChanged+=delegate{try{update(check.Checked);library.Save();status.Text="Настройки сохранены";}catch(Exception e){Error(e);}};
            content.Controls.Add(check);
        }
        void Settings()
        {
            Heading("Настройки");
            Option("Оконный режим","Запросить разрешение 1280 × 720",58,library.Windowed,b=>library.Windowed=b);
            Option("Без дополнительных модов","Оставить включённым только мультиплеер",126,library.Safe,b=>library.Safe=b);
            Option("Закрывать лаунчер","После запуска игры",194,library.CloseOnPlay,b=>library.CloseOnPlay=b);
            Option("Анимация интерфейса","Переходы между разделами и анимация слайма",262,!library.Still,b=>{ library.Still=!b; UpdateMotion(); });
            Option("Морковь как картошка","Переименовать морковь в картошку (без смены иконки)",330,library.Potato,b=>library.Potato=b);
            Add(content,"Открыть резервные копии",14,406,257,48,()=>Open(library.Backups));
            Add(content,"Открыть папку модов",282,406,260,48,()=>Open(library.Shelf));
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
