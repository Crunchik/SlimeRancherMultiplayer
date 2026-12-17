using System;
using System.IO;
using System.IO.Compression;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Text;
using System.Security.Cryptography;
using System.Reflection;

internal static partial class Launcher
{
    internal sealed class Release
    {
        internal string Name, About, Url, Digest;
        internal Release(string name, string about, string link, string hash)
        {
            Name = name; About = about; Digest = hash; Url = "https://github.com/" + link;
        }
    }

    internal static readonly Release[] Catalog = {
        new Release("InfiniDrone", "Дронам больше не нужна вода   ·   1.0", "LexNastin/InfiniDrone/releases/download/1.0/InfiniDrone.zip",
            "C28A503B86790DFA03C62E3B8A8644F5588848B7DD665237D66FA4C0A6A88440"),
        new Release("Steam Input Fix", "Подсказки кнопок геймпада   ·   2.0", "jds691/SlimeRancherInputMod/releases/download/v2.0.0/SteamInputFixMod.dll",
            "92960BB5EE669B61FA69A6DD4D05A83FE1A707DDB678822A0038C0BCD91DB2A2")
    };

    internal sealed class Library
    {
        internal readonly string Cache, Shelf, Profile, Backups;
        internal bool Windowed, Safe, CloseOnPlay, Still, Potato;
        private string Options { get { return Path.Combine(Cache, "preferences.txt"); } }
        internal Library(string cache)
        {
            Cache = cache;
            Shelf = Path.Combine(cache, "library");
            Directory.CreateDirectory(Shelf);
            Profile = Path.Combine(Directory.GetParent(cache).FullName, "multiplayer-profile");
            Backups = Path.Combine(cache, "backups");
            string flags = File.Exists(Options) ? File.ReadAllText(Options) : "";
            Still = flags.Contains("still"); Windowed = flags.Contains("window"); Safe = flags.Contains("safe"); CloseOnPlay = flags.Contains("close"); Potato = flags.Contains("potato");
        }
        internal void Save()
        {
            File.WriteAllText(Options, (Windowed ? "window " : "") + (Safe ? "safe " : "") + (CloseOnPlay ? "close " : "") + (Still ? "still " : "") + (Potato ? "potato" : ""));
        }
        internal string[] Files { get { return Directory.GetFiles(Shelf, "*.dll").OrderBy(f => f,StringComparer.OrdinalIgnoreCase).ToArray(); } }
        internal static bool Enabled(string f) { return !File.Exists(f+".off"); }
        internal static void Toggle(string f)
        {
            if (Enabled(f)) File.WriteAllText(f+".off", "");
            else File.Delete(f+".off");
        }
        internal void Download(Release item)
        {
            string temp = Path.Combine(Cache, Guid.NewGuid().ToString("N"));
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                using (var client = new WebClient())
                {
                    client.Headers[HttpRequestHeader.UserAgent] = "SRMP/0.6";
                    client.DownloadFile(item.Url, temp);
                }
                Install(temp, item.Name, item.Url.EndsWith(".zip"), item.Digest);
            }
            finally { File.Delete(temp); }
        }
        internal void Install(string source, string name, bool zip, string digest)
        {
            string target = Path.Combine(Shelf, Path.GetFileName(name) + ".dll");
            string pending = Path.Combine(Cache, Guid.NewGuid().ToString("N") + ".dll");
            try
            {
                const int limit = 64 * 1024 * 1024;
                if (zip)
                {
                    using (var archive = ZipFile.OpenRead(source))
                    {
                        var files = archive.Entries.Where(e => e.Name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)).ToArray();
                        if (files.Length != 1 || files[0].Length > limit) throw new IOException("Нужен архив с одной DLL до 64 МБ");
                        files[0].ExtractToFile(pending);
                    }
                }
                else
                {
                    if (new FileInfo(source).Length > limit) throw new IOException("Размер мода больше 64 МБ");
                    File.Copy(source, pending);
                }
                string hash = Hash(pending);
                if (digest != null && digest != hash) throw new IOException("Контрольная сумма мода не совпала");
                string id = AssemblyName.GetAssemblyName(pending).Name;
                string metadata = Encoding.ASCII.GetString(File.ReadAllBytes(pending));
                if (!metadata.Contains("modinfo.json") || !metadata.Contains("SRML") || id == "SlimeRancherMultiplayer")
                    throw new IOException("Нужен автономный мод SRML со встроенным modinfo.json");
                if (Files.Any(f => AssemblyName.GetAssemblyName(f).Name == id))
                    throw new IOException("Этот мод уже есть в библиотеке");
                File.Move(pending, target);
            }
            finally { File.Delete(pending); }
        }

        internal static void CheckIdle()
        {
            if (Process.GetProcessesByName("SlimeRancher").Length != 0) throw new IOException("Сначала закройте Slime Rancher");
        }
        internal string Apply(string game)
        {
            CheckIdle();
            string folder = Path.Combine(game, "SRML", "Mods", "Launcher");
            Directory.CreateDirectory(folder);
            foreach (string old in Directory.GetFiles(folder, "srmp-*.dll")) File.Delete(old);
            if (!Safe)
                foreach (string f in Files.Where(Enabled))
                    File.Copy(f, Path.Combine(folder, "srmp-"+Hash(f)+".dll"));
            var mods = Directory.GetFiles(Path.Combine(game,"SRML","Mods"), "*.dll", SearchOption.AllDirectories)
                .Select(Hash).OrderBy(h => h, StringComparer.Ordinal);
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.ASCII.GetBytes(string.Join("", mods)))).Replace("-", "").Substring(0,16);
        }
        internal DateTime? LastWorldSave()
        {
            if (!Directory.Exists(Profile)) return null;
            return new DirectoryInfo(Profile).EnumerateFiles("*.sav", SearchOption.TopDirectoryOnly)
                .Select(file => (DateTime?)file.LastWriteTime)
                .DefaultIfEmpty().Max();
        }

        internal void Backup()
        {
            CheckIdle();
            if (!Directory.Exists(Profile)) throw new IOException("Сначала создайте сетевое ранчо");
            Directory.CreateDirectory(Backups);
            string file = Path.Combine(Backups, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff")+".zip");
            string pending = Path.Combine(Backups, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                ZipFile.CreateFromDirectory(Profile, pending);
                File.Move(pending, file);
            }
            finally
            {
                if (File.Exists(pending)) File.Delete(pending);
            }
        }
    }
}
