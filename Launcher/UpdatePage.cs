using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static partial class Launcher
{
    internal sealed partial class Dashboard
    {
        private readonly CloudUpdate cloud;
        private CloudUpdate.ReleaseInfo available;
        private string cloudStatus;
        private bool checking;
        private const string TokenSetup="https://github.com/settings/personal-access-tokens/new?name=SRMP%20Updates&contents=read";

        private void Updates()
        {
            Heading("Обновления");
            LabelAt(content,"Установлена версия "+CloudUpdate.Current,27,64,670,34,17,false,Secondary);
            Line(content,24,112,708,1);
            LabelAt(content,available==null ?
                (cloud.Connected?"Приватный GitHub подключён":"Подключите GitHub") :
                "Доступна версия "+available.Version,27,130,674,48,25,true,Ink);
            string note=cloudStatus ?? (available!=null
                ? "EXE будет проверен перед запуском. Профиль и моды подхватит новая версия."
                : cloud.Connected ? "Проверьте, вышла ли новая версия лаунчера и мода."
                : "Примите приглашение в репозиторий. Если GitHub разрешает выбрать его в настройках токена, подключите чтение.");
            var detail=LabelAt(content,note,27,180,672,66,16,false,Secondary);
            detail.AutoEllipsis=false;
            detail.TextAlign=ContentAlignment.TopLeft;

            if(cloud.Connected)
            {
                Add(content,"Проверить обновления",24,268,230,48,()=>CheckCloud(false),available==null).Enabled=!checking;
                if(available!=null)
                    Add(content,"Установить и открыть",270,268,248,48,InstallCloud,true).Enabled=!checking;
                Add(content,"Отключить GitHub",24,374,212,44,()=>
                {
                    if(checking)return;
                    cloud.Disconnect();
                    cloudStatus=null;
                    available=null;
                    Render(4);
                }).Enabled=!checking;
                Add(content,"Открыть репозиторий",252,374,222,44,()=>Process.Start(CloudUpdate.Repository+"/blob/main/README.md"));
            }
            else
            {
                Add(content,"Подключить GitHub",24,268,220,48,ConnectCloud,true).Enabled=!checking;
                Add(content,"Создать токен",260,268,186,48,()=>Process.Start(TokenSetup));
                Add(content,"Открыть загрузки",24,374,220,44,()=>Process.Start(CloudUpdate.Repository+"/blob/main/README.md"));
            }
            status.Text=checking?"Проверяем GitHub…":"Обновления хранятся в приватном репозитории GitHub";
        }

        private string AskToken()
        {
            using(var dialog=new Form())
            {
                dialog.Text="Подключить GitHub";
                dialog.BackColor=Paper;
                dialog.FormBorderStyle=FormBorderStyle.FixedDialog;
                dialog.StartPosition=FormStartPosition.CenterParent;
                dialog.ShowInTaskbar=false;
                dialog.MaximizeBox=dialog.MinimizeBox=false;
                dialog.ClientSize=new Size(540,244);
                LabelAt(dialog,"Доступ к обновлениям",24,18,492,40,25,true,Ink);
                LabelAt(dialog,"Выберите репозиторий SlimeRancherMultiplayer.",24,65,492,27,16,false,Secondary);
                LabelAt(dialog,"Разрешение GitHub — Contents: Read-only.",24,94,492,27,16,false,Secondary);
                var input=new TextBox{UseSystemPasswordChar=true,Font=new Font("Segoe UI",16,GraphicsUnit.Pixel)};
                input.SetBounds(24,132,492,32);
                dialog.Controls.Add(input);
                var cancel=MakeButton(dialog,"Отмена",24,178,180,44,false,false);
                var submit=MakeButton(dialog,"Подключить",328,178,188,44,true,false);
                cancel.DialogResult=DialogResult.Cancel;
                submit.DialogResult=DialogResult.OK;
                dialog.AcceptButton=submit;
                dialog.CancelButton=cancel;
                dialog.ActiveControl=input;
                return dialog.ShowDialog(this)==DialogResult.OK?input.Text:null;
            }
        }

        private void ConnectCloud()
        {
            if(checking || busy)return;
            string token=AskToken();
            if(token!=null)CheckCloud(false,()=>cloud.Connect(token));
        }

        private async void CheckCloud(bool quiet,Func<CloudUpdate.ReleaseInfo> check=null)
        {
            if(checking || busy || (check==null && !cloud.Connected))return;
            checking=true;
            if(page==4){cloudStatus="Проверяем доступ и версию на GitHub…";Render(4);}
            try
            {
                var found=await Task.Run(check ?? cloud.Check);
                available=found.Version>new Version(CloudUpdate.Current)?found:null;
                cloudStatus=available==null?"Установлена актуальная версия.":"Можно скачать и сразу открыть новую версию.";
            }
            catch(Exception error)
            {
                available=null;
                cloudStatus=error is IOException || error is InvalidDataException
                    ? error.Message : "Не удалось проверить обновления. Повторите попытку.";
            }
            finally
            {
                checking=false;
                if(!IsDisposed && !busy)
                {
                    if(page==4)Render(4);
                    else if(available!=null)status.Text="Доступна версия "+available.Version+"  ·  откройте «Обновления»";
                    else if(!quiet)status.Text=cloudStatus;
                }
            }
        }

        private async void InstallCloud()
        {
            if(busy || checking || available==null)return;
            busy=true;
            body.Enabled=false;
            status.Text="Скачиваем и проверяем EXE…";
            try
            {
                var release=available;
                var file=await Task.Run(()=>cloud.Download(release));
                CloudUpdate.Verify(file,release);
                cloud.Remember(release);
                using(var opened=Process.Start(new ProcessStartInfo(file){WorkingDirectory=Path.GetDirectoryName(file),UseShellExecute=false}))
                    if(opened==null)throw new IOException("Windows не запустила обновление.");
                busy=false;
                Close();
            }
            catch(Exception error)
            {
                cloudStatus=error is IOException || error is InvalidDataException
                    ?error.Message:"Не удалось открыть обновление.";
                Render(4);
            }
            finally
            {
                busy=false;
                if(!IsDisposed)body.Enabled=true;
            }
        }
    }
}
