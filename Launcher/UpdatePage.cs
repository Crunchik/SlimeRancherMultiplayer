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
        private bool accessUnavailable;

        private void Updates()
        {
            Heading("Обновления");
            LabelAt(content,"Установлена версия "+CloudUpdate.Current,27,64,670,34,17,false,Secondary);
            Line(content,24,112,708,1);
            string title=available!=null?"Доступна версия "+available.Version :
                checking?"Проверяем обновления":accessUnavailable?"Сборки в приватном репозитории":"Обновления лаунчера";
            LabelAt(content,title,27,130,674,48,25,true,Ink);
            var detail=LabelAt(content,cloudStatus ?? "Лаунчер проверяет обновления при запуске.",
                27,180,672,66,16,false,Secondary);
            detail.AutoEllipsis=false;
            detail.TextAlign=ContentAlignment.TopLeft;
            if(available!=null)
                Add(content,"Установить и открыть",24,268,248,48,InstallCloud,true).Enabled=!checking;
            else if(accessUnavailable)
                Add(content,"Открыть загрузки",24,268,220,48,OpenDownloads,true);
            Add(content,"Проверить обновления",available!=null?284:accessUnavailable?260:24,268,230,48,
                ()=>CheckCloud(false),available==null && !accessUnavailable).Enabled=!checking;
            if(!accessUnavailable)
                Add(content,"Открыть загрузки",24,374,220,44,OpenDownloads);
        }

        private static void OpenDownloads(){Process.Start(CloudUpdate.Repository+"/blob/main/README.md");}

        private async void CheckCloud(bool quiet)
        {
            await CheckCloud(quiet,cloud.Check);
        }

        internal async Task CheckCloud(bool quiet,Func<CloudUpdate.ReleaseInfo> getRelease)
        {
            if(checking || busy)return;
            checking=true;
            if(page==4){cloudStatus="Проверяем доступ и версию на GitHub…";Render(4);}
            try
            {
                var found=await Task.Run(getRelease);
                accessUnavailable=false;
                available=found.Version>new Version(CloudUpdate.Current)?found:null;
                cloudStatus=available==null?"Установлена актуальная версия.":"Можно скачать и сразу открыть новую версию.";
            }
            catch(Exception error)
            {
                available=null;
                accessUnavailable=error is CloudUpdate.AccessUnavailable;
                cloudStatus=error is IOException || error is InvalidDataException
                    ? error.Message : "Не удалось проверить обновления. Повторите попытку.";
            }
            finally
            {
                checking=false;
                if(!IsDisposed && !busy)
                {
                    if(page==4)Render(4);
                    else if(available!=null || quickUpdate.Visible)Render(page);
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
                Render(page);
                if(page!=4) status.Text=cloudStatus;
            }
            finally
            {
                busy=false;
                if(!IsDisposed)body.Enabled=true;
            }
        }
    }
}
