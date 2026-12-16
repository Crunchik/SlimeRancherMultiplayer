using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

internal static partial class Launcher
{
    internal sealed class CloudUpdate
    {
        internal const string Current = "0.9.16";
        internal const string Repository = "https://github.com/Crunchik/SlimeRancherMultiplayer";
        private const string Api = "https://api.github.com/repos/Crunchik/SlimeRancherMultiplayer/contents/";
        private const int Limit = 32 * 1024 * 1024;
        private readonly string cache;
        internal CloudUpdate(string cache){ this.cache = cache; }

        internal sealed class ReleaseInfo
        {
            internal Version Version;
            internal string Hash;
            internal int Bytes;
            internal string Name { get { return "SlimeRancherMultiplayer-" + Version + ".exe"; } }
        }

        internal static ReleaseInfo Parse(string body)
        {
            var fields = Regex.Match(body ?? "", @"\Aversion=([0-9]{1,4}\.[0-9]{1,4}\.[0-9]{1,4})\r?\nsha256=([0-9a-fA-F]{64})\r?\nbytes=([0-9]{1,8})\r?\n?\z");
            Version version;
            int bytes;
            if (!fields.Success || !Version.TryParse(fields.Groups[1].Value, out version)
                || version.ToString() != fields.Groups[1].Value
                || !int.TryParse(fields.Groups[3].Value,out bytes) || bytes < 1024 || bytes > Limit)
                throw new InvalidDataException("GitHub вернул некорректный список обновлений.");
            return new ReleaseInfo { Version=version, Hash=fields.Groups[2].Value, Bytes=bytes };
        }

        internal void Remember(ReleaseInfo release)
        {
            string marker=Path.Combine(cache,"updates","installed.txt");
            string staging=marker+"."+Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(staging,"version="+release.Version+"\nsha256="+release.Hash+"\nbytes="+release.Bytes+"\n",new UTF8Encoding(false));
                if(File.Exists(marker))File.Replace(staging,marker,null);
                else File.Move(staging,marker);
            }
            finally { File.Delete(staging); }
        }

        internal static bool OpenNewer(string cache)
        {
            string dir=Path.Combine(cache,"updates");
            string marker=Path.Combine(dir,"installed.txt");
            try
            {
                var info=new FileInfo(marker);
                if(!info.Exists || info.Length>1024)return false;
                var release=Parse(File.ReadAllText(marker,Encoding.UTF8));
                if(release.Version<=new Version(Current))return false;
                string file=Path.Combine(dir,release.Name);
                Verify(file,release);
                using(var opened=Process.Start(new ProcessStartInfo(file){WorkingDirectory=dir,UseShellExecute=false}))
                    return opened!=null;
            }
            catch(IOException){return false;}
            catch(UnauthorizedAccessException){return false;}
            catch(InvalidDataException){return false;}
            catch(System.ComponentModel.Win32Exception){return false;}
        }

        internal sealed class AccessUnavailable : IOException
        {
            internal AccessUnavailable() : base("GitHub недоступен для фоновой проверки. Откройте страницу сборки в браузере.") {}
        }

        static string ReadToken()
        {
            string programFiles=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string gh=Path.Combine(programFiles,"GitHub CLI","gh.exe");
            string token=ReadSession(gh,"auth token --hostname github.com",null);
            if(IsToken(token))return token;
            string git=Path.Combine(programFiles,"Git","cmd","git.exe");
            string credentials=ReadSession(git,"credential-manager get","protocol=https\nhost=github.com\npath=Crunchik/SlimeRancherMultiplayer.git\n\n");
            if(credentials!=null)
                foreach(string line in credentials.Split('\n'))
                    if(line.StartsWith("password=",StringComparison.Ordinal) && IsToken(token=line.Substring(9).Trim()))
                        return token;
            throw new AccessUnavailable();
        }

        private static bool IsToken(string value)
        {
            return value!=null && Regex.IsMatch(value,@"\A[A-Za-z0-9_]{20,300}\z");
        }

        private static string ReadSession(string executable,string arguments,string input)
        {
            if(!File.Exists(executable))return null;
            var options=new ProcessStartInfo(executable,arguments)
            {
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
                RedirectStandardOutput=true,RedirectStandardError=true,
                WorkingDirectory=Path.GetDirectoryName(executable)
            };
            options.EnvironmentVariables["GH_PROMPT_DISABLED"]="1";
            options.EnvironmentVariables["GCM_INTERACTIVE"]="Never";
            options.EnvironmentVariables["GIT_TERMINAL_PROMPT"]="0";
            options.EnvironmentVariables.Remove("GH_DEBUG");
            options.EnvironmentVariables.Remove("GCM_TRACE");
            try
            {
                using(var process=Process.Start(options))
                {
                    if(process==null)return null;
                    var output=process.StandardOutput.ReadToEndAsync();
                    var errors=process.StandardError.ReadToEndAsync();
                    if(input!=null)process.StandardInput.Write(input);
                    process.StandardInput.Close();
                    if(!process.WaitForExit(3500)){process.Kill();return null;}
                    if(process.ExitCode!=0 || !output.Wait(500) || !errors.Wait(500))return null;
                    string result=output.Result.Trim();
                    return result.Length<=4096?result:null;
                }
            }
            catch(IOException){return null;}
            catch(System.ComponentModel.Win32Exception){return null;}
            catch(InvalidOperationException){return null;}
        }

        internal ReleaseInfo Check()
        {
            try { return FetchManifest(null); }
            catch (AccessUnavailable) { return FetchManifest(ReadToken()); }
        }
        static ReleaseInfo FetchManifest(string key)
        {
            using(var buffer=new MemoryStream())
            {
                Read("builds/latest.txt",key,1024,buffer);
                return Parse(Encoding.UTF8.GetString(buffer.ToArray()));
            }
        }

        internal string Download(ReleaseInfo release)
        {
            if(release.Version <= new Version(Current))throw new IOException("Эта версия уже установлена или устарела.");
            var targetDir=Path.Combine(cache,"updates");
            Directory.CreateDirectory(targetDir);
            string file=Path.Combine(targetDir,release.Name), pending=file+"."+Guid.NewGuid().ToString("N")+".download";
            try
            {
                using(var output=File.Open(pending,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    string path="builds/"+release.Name;
                    try { Read(path,null,release.Bytes,output); }
                    catch (AccessUnavailable)
                    {
                        output.SetLength(0);
                        Read(path,ReadToken(),release.Bytes,output);
                    }
                }
                Verify(pending,release);
                if(File.Exists(file))File.Replace(pending,file,null);
                else File.Move(pending,file);
                return file;
            }
            finally { File.Delete(pending); }
        }
        internal static void Verify(string file,ReleaseInfo release)
        {
            using(var input=File.OpenRead(file))
            using(var sha=SHA256.Create())
            {
                if(input.Length!=release.Bytes || input.ReadByte()!=77 || input.ReadByte()!=90)
                    throw new InvalidDataException("Файл обновления неполный или не является EXE.");
                input.Position=0;
                string hash=BitConverter.ToString(sha.ComputeHash(input)).Replace("-","");
                if(!hash.Equals(release.Hash,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Контрольная сумма обновления не совпала. Файл не будет запущен.");
            }
        }
        static void Read(string path,string key,int max,Stream output)
        {
            // The .NET Framework launcher can inherit an older system TLS default.
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var url = new Uri(Api+path+"?ref=main");
            try
            {
                for(int redirects=0;redirects<2;redirects++)
                {
                    var request=(HttpWebRequest)WebRequest.Create(url);
                    request.Method="GET";
                    request.UserAgent="SlimeRancherMultiplayer/"+Current;
                    request.Accept="application/vnd.github.raw+json";
                    request.AllowAutoRedirect=false;
                    request.Timeout=12000;
                    request.ReadWriteTimeout=12000;
                    if(redirects==0)
                    {
                        if (key != null) request.Headers[HttpRequestHeader.Authorization]="Bearer "+key;
                        request.Headers["X-GitHub-Api-Version"]="2022-11-28";
                    }
                    using(var response=(HttpWebResponse)request.GetResponse())
                    {
                        if(response.StatusCode==HttpStatusCode.Found || response.StatusCode==HttpStatusCode.TemporaryRedirect)
                        {
                            Uri signedUrl;
                            if(redirects!=0 || !Uri.TryCreate(response.Headers["Location"],UriKind.Absolute,out signedUrl)
                                || signedUrl.Scheme!=Uri.UriSchemeHttps || !signedUrl.IsDefaultPort
                                || signedUrl.UserInfo.Length!=0 || signedUrl.Host!="raw.githubusercontent.com")
                                throw new IOException("GitHub перенаправил загрузку на неожиданный адрес.");
                            url=signedUrl;
                            continue;
                        }
                        if(response.StatusCode!=HttpStatusCode.OK || response.ContentLength>max)
                            throw new IOException("GitHub вернул неожиданный ответ или слишком большой файл.");
                        var clock=Stopwatch.StartNew();
                        using(var source=response.GetResponseStream())
                        {
                            var buffer=new byte[32768];
                            int length,total=0;
                            while((length=source.Read(buffer,0,buffer.Length))>0)
                            {
                                if((total+=length)>max || clock.Elapsed.TotalSeconds>45)
                                    throw new IOException("Загрузка обновления была прервана.");
                                output.Write(buffer,0,length);
                            }
                        }
                        return;
                    }
                }
            }
            catch(WebException error)
            {
                using(var response=error.Response as HttpWebResponse)
                {
                    if(response!=null)
                    {
                        var status=(int)response.StatusCode;
                        if(status==401 || status==403 || status==404)
                            throw new AccessUnavailable();
                    }
                }
                throw new IOException("Не удалось связаться с GitHub. Проверьте подключение и повторите.");
            }
            throw new IOException("Не удалось получить обновление из GitHub.");
        }
    }
}
