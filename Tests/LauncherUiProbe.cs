using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
internal class LauncherUiProbe
{
    static System.Collections.Generic.IEnumerable<Control> Walk(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (Control item in Walk(child)) yield return item;
        }
    }

    [STAThread] static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Type dashboard=Assembly.LoadFile(Path.GetFullPath(args[0])).GetType("Launcher+Dashboard");
        using (var form=(Form)Activator.CreateInstance(dashboard,BindingFlags.Instance|BindingFlags.NonPublic,null,new object[]{Path.GetFullPath(args[1])},null))
        {
            form.ShowInTaskbar=false;
            form.Opacity=0;
            form.Show();
            Action<string> click = name => Walk(form).OfType<Button>().Single(b=>b.Text==name).PerformClick();
            Func<string,bool> hasLabel = name => Walk(form).OfType<Label>().Any(l=>l.Text==name);
            click("Моды");
            if (!hasLabel("Extra Vac Slots")) return 1;
            click("Только установленные");
            if (hasLabel("Extra Vac Slots") || !hasLabel("InfiniDrone") || !hasLabel("Steam Input Fix")) return 2;
            click("Показать весь каталог");
            if (!hasLabel("Extra Vac Slots")) return 3;
            click("Сохранения");
            if (!Walk(form).OfType<Label>().Any(l=>l.Text.StartsWith("Последнее сохранение"))) return 4;
            if (!Walk(form).OfType<Button>().Single(b=>b.Text=="Создать копию").Enabled) return 5;
            click("Ранчо");
            var deck=form.Controls[0];
            Func<string> sample=delegate {
                using(var bitmap=new System.Drawing.Bitmap(deck.Width,deck.Height))
                using(var bytes=new MemoryStream())
                {
                    deck.DrawToBitmap(bitmap,deck.ClientRectangle);
                    bitmap.Save(bytes,System.Drawing.Imaging.ImageFormat.Png);
                    using(var digest=System.Security.Cryptography.SHA256.Create())
                        return BitConverter.ToString(digest.ComputeHash(bytes.ToArray()));
                }
            };
            Func<bool> changes=delegate{
                Application.DoEvents();
                var first=sample();
                System.Threading.Thread.Sleep(300);
                Application.DoEvents();
                return first!=sample();
            };
            if(!changes())return 6;
            click("Настройки");
            var motion=Walk(form).OfType<CheckBox>().Single(b=>b.Text=="Анимация интерфейса");
            motion.Checked=false;
            click("Ранчо");
            if(changes())return 7;
            click("Настройки");
            Walk(form).OfType<CheckBox>().Single(b=>b.Text=="Анимация интерфейса").Checked=true;
            click("Ранчо");
            if(!changes())return 8;
            Console.WriteLine("PASS filters, save date, animation on/off/on");
            return 0;
        }
    }
}
