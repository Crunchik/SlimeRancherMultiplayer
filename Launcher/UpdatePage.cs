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
            var card=Card(content,14,76,528,174);
            LabelAt(card,"Установлена версия "+CloudUpdate.Current,18,11,490,37,20,true,Ink);
            string description=cloudStatus ?? "Лаунчер проверяет обновления при запуске.";
            if (available!=null) description="Доступна версия "+available.Version+". "+description;
            var detail=LabelAt(card,description,18,58,490,99,18,false,Secondary);
            detail.AutoEllipsis=false;
            detail.TextAlign=ContentAlignment.TopLeft;

            if(available!=null)
                Add(content,"Установить и открыть",14,359,528,58,InstallCloud,true).Enabled=!checking;
            else if(accessUnavailable)
                Add(content,"Релизы на GitHub",14,359,528,58,OpenDownloads,true);
            Add(content,"Проверить обновления",14,available!=null || accessUnavailable?424:359,528,52,
                ()=>CheckCloud(false),available==null && !accessUnavailable).Enabled=!checking;
        }

        private static void OpenDownloads(){Process.Start(CloudUpdate.Repository+"/releases/latest");}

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
