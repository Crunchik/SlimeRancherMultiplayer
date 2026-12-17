using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

internal static partial class Launcher
{
    private const string AppId = "433340";
    private const string LoaderUrl = "https://github.com/SlimeRancherModding/SRML/releases/download/v0.2.1/SRMLInstaller_0.2.1c.zip";
    private const string LoaderZipHash = "E3A832397920A03A682E554E9ACE3631A558894D1ACE32CB7942CD05FBBD308E";
    private const string LoaderExeHash = "1FBFD4D0B365396FD3283647B56C8CF7C5AE40F6958978428176CA3088C74677";
    private const string Managed = "SlimeRancher_Data/Managed";
    private const string GameAssembly = Managed + "/Assembly-CSharp.dll";
    private const string OriginalAssembly = Managed + "/Assembly-CSharp_old.dll";
    private const string Mod = "SRML/Mods/SlimeRancherMultiplayer";

    [STAThread]
    private static int Main(string[] args)
    {
        string cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SlimeRancherMultiplayer", "launcher");
        if (args.Length == 2 && (args[0] == "--prepare-only" || args[0] == "--smoke"))
        {
            try { return Run(Path.GetFullPath(args[1]), args[0], Console.WriteLine); }
            catch (Exception error)
            {
                try { File.WriteAllText(Path.Combine(args[1], "launcher-error.log"), error.ToString()); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                Console.Error.WriteLine(error.Message);
                return 1;
            }
        }

        if(args.Length==0 && CloudUpdate.OpenNewer(cache))return 0;
        Application.EnableVisualStyles();
        try
        {
            if (args.Length == 2 && args[0] == "--preview")
            {
                using (var window = new Dashboard(Path.GetFullPath(args[1]))) window.Export();
            }
            else Application.Run(new Dashboard(cache));
        }
        catch (Exception error)
        {
            Dashboard.ShowNotice(null,"Не удалось открыть лаунчер",error.Message,false);
            return 1;
        }
        return 0;
    }

    private static int Run(string cache, string mode, Action<string> status)
    {
        using (var mutex = new Mutex(false, "Local\\SlimeRancherMultiplayerLauncher"))
        {
            try
            {
                if (!mutex.WaitOne(0)) throw new InvalidOperationException("Лаунчер уже запущен.");
            }
            catch (AbandonedMutexException) { }
            try
            {
                Library.CheckIdle();
                string steam = FindSteam();
                string original = FindGame(steam);
                string originalManaged = GetStockAssembly(original);
                string gameHash = Hash(originalManaged);
                string sourceStamp = gameHash + Hash(Path.Combine(original, Managed, "Assembly-CSharp-firstpass.dll"))
                    + Hash(Path.Combine(original, "UnityPlayer.dll"));
                string destination = Path.Combine(cache, "game-0.5.0-" + sourceStamp.Substring(0, 10)
                    + "-" + sourceStamp.Substring(64, 10) + "-" + sourceStamp.Substring(128, 10));
                Directory.CreateDirectory(cache);

                if (!File.Exists(Path.Combine(destination, "srmp-ready")))
                    Prepare(cache, original, originalManaged, gameHash, destination, status);
                else if (!File.Exists(Path.Combine(destination, Managed, "SRML.dll"))
                    || !File.Exists(Path.Combine(destination, "SlimeRancher.exe")))
                    throw new IOException("Тестовая копия повреждена. Папка: " + destination);
                else
                {
                    string mod = Path.Combine(destination, Mod);
                    ExtractModBundle(mod);
                }

                var library = new Library(cache);
                string pack = library.Apply(destination);
                if (mode == "--prepare-only") return 0;
                EnsureSteam(steam, status);
                status("Запуск игры. В главном меню нажмите F8.");
                string profile = Path.Combine(Directory.GetParent(cache).FullName, "multiplayer-profile");
                if (mode == "--smoke") profile = Path.Combine(cache, "smoke-profile");
                var launch = new ProcessStartInfo(Path.Combine(destination, "SlimeRancher.exe"))
                {
                    WorkingDirectory = destination,
                    Arguments = "-srmp-profile \"" + profile + "\"",
                    UseShellExecute = false
                };
                launch.Arguments += " -srmp-pack " + pack;
                if (library.Windowed) launch.Arguments += " -screen-fullscreen 0 -screen-width 1280 -screen-height 720";
                if (library.Potato) launch.Arguments += " -srmp-potato";
                if (mode == "--smoke")
                {
                    launch.Arguments += " -batchmode -nographics -srmp-smoke-lobbies -srmp-smoke-world -logFile \"" + Path.Combine(cache, "launcher-smoke.log") + "\"";
                    launch.CreateNoWindow = true;
                    launch.WindowStyle = ProcessWindowStyle.Hidden;
                }
                using (Process game = Process.Start(launch))
                {
                    if (mode != "--smoke") return 0;
                    if (game.WaitForExit(105000)) return game.ExitCode;
                    game.Kill();
                    throw new TimeoutException("Игра не завершила тест Steam.");
                }
            }
            finally { mutex.ReleaseMutex(); }
        }
    }

    private static string FindSteam()
    {
        string path = ReadSteamString(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath");
        if (string.IsNullOrEmpty(path))
            path = ReadSteamString(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath");
        if (string.IsNullOrEmpty(path) || !File.Exists(Path.Combine(path, "steam.exe")))
            throw new InvalidOperationException("Установите Steam и войдите в свой аккаунт.");
        return Path.GetFullPath(path);
    }

    private static string ReadSteamString(RegistryKey hive, string path, string name)
    {
        using (RegistryKey key = hive.OpenSubKey(path)) return key == null ? null : key.GetValue(name) as string;
    }

    private static string FindGame(string steam)
    {
        var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { steam };
        string folders = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(folders))
        {
            foreach (string line in File.ReadLines(folders))
            {
                Match entry = Regex.Match(line, "^\\s*\"path\"\\s+\"([^\"]+)\"");
                if (entry.Success) libraries.Add(entry.Groups[1].Value.Replace(@"\\", @"\"));
            }
        }

        foreach (string library in libraries)
        {
            string apps = Path.Combine(library, "steamapps");
            string manifest = Path.Combine(apps, "appmanifest_" + AppId + ".acf");
            if (!File.Exists(manifest)) continue;
            string common = Path.Combine(apps, "common");
            Match match = Regex.Match(File.ReadAllText(manifest), "\"installdir\"\\s+\"([^\"]+)\"");
            string name = match.Success ? match.Groups[1].Value : "Slime Rancher";
            if (name != Path.GetFileName(name) || name == "." || name == "..") continue;
            string candidate = Path.Combine(common, name);
            if (File.Exists(Path.Combine(candidate, "SlimeRancher.exe")) && File.Exists(Path.Combine(candidate, GameAssembly)))
                return candidate;
        }
        throw new InvalidOperationException("Установите оригинальную Slime Rancher из Steam. Slime Rancher 2 не подходит.");
    }

    private static string GetStockAssembly(string source)
    {
        if (!File.Exists(Path.Combine(source, Managed, "SRML.dll"))) return Path.Combine(source, GameAssembly);
        string original = Path.Combine(source, OriginalAssembly);
        if (File.Exists(original)) return original;
        throw new IOException("В установленной игре найден SRML без исходной Assembly-CSharp_old.dll. Проверьте целостность файлов через Steam.");
    }

    private static void Prepare(string cache, string source, string originalManaged, string gameHash, string destination, Action<string> status)
    {
        string scratch = Path.Combine(cache, "prepare-" + Guid.NewGuid().ToString("N"));
        string staging = Path.Combine(scratch, "game");
        Directory.CreateDirectory(staging);
        try
        {
            status("Загрузка SRML с GitHub…");
            string installer = FetchLoader(cache, scratch);
            status("Подготовка отдельной копии игры. Это может занять несколько минут…");
            CopyGame(source, staging, true);
            File.Copy(originalManaged, Path.Combine(staging, GameAssembly), true);
            if (Hash(Path.Combine(staging, GameAssembly)) != gameHash)
                throw new IOException("Steam обновил игру во время копирования. Запустите лаунчер ещё раз после обновления.");

            status("Установка SRML и мода в тестовую копию…");
            var parameters = new ProcessStartInfo(installer, "-v \"" + staging + "\"")
            {
                WorkingDirectory = scratch, CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true
            };
            string output;
            using (Process patcher = Process.Start(parameters))
            {
                output = patcher.StandardOutput.ReadToEnd();
                patcher.WaitForExit();
                if (patcher.ExitCode != 0) throw new IOException("Не удалось установить SRML.\n" + output);
            }
            if (!File.Exists(Path.Combine(staging, Managed, "SRML.dll"))
                || !File.Exists(Path.Combine(staging, OriginalAssembly))
                || Hash(Path.Combine(staging, OriginalAssembly)) != gameHash
                || Hash(Path.Combine(staging, GameAssembly)) == gameHash
                || !Directory.Exists(Path.Combine(staging, "SRML", "Mods")))
                throw new IOException("SRML не смог подготовить тестовую копию.\n" + output);

            string mod = Path.Combine(staging, Mod);
            ExtractModBundle(mod);
            File.WriteAllText(Path.Combine(staging, "steam_appid.txt"), AppId + "\n", Encoding.ASCII);
            File.WriteAllText(Path.Combine(staging, "srmp-ready"), "0.5.0");
            Directory.Move(staging, destination);
        }
        finally
        {
            // The GUID directory was created here and CopyGame omits reparse points.
            try { Directory.Delete(scratch, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static string FetchLoader(string cache, string scratch)
    {
        string saved = Path.Combine(cache, "srml-0.2.1c.zip");
        if (!File.Exists(saved) || Hash(saved) != LoaderZipHash)
        {
            string temporary = Path.Combine(scratch, "download.zip");
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            using (var client = new WebClient())
            {
                client.Headers[HttpRequestHeader.UserAgent] = "SlimeRancherMultiplayer/" + CloudUpdate.Current;
                client.DownloadFile(LoaderUrl, temporary);
            }
            if (Hash(temporary) != LoaderZipHash) throw new IOException("Загруженный архив SRML не прошёл проверку SHA-256.");
            File.Copy(temporary, saved, true);
        }

        string installer = Path.Combine(scratch, "SRMLInstaller.exe");
        using (var zip = ZipFile.OpenRead(saved))
        {
            ZipArchiveEntry entry = zip.GetEntry("SRMLInstaller.exe");
            if (entry == null || entry.Length != 4315648) throw new IOException("Некорректный архив SRML.");
            entry.ExtractToFile(installer);
        }
        if (Hash(installer) != LoaderExeHash) throw new IOException("Файл установщика SRML не прошёл проверку SHA-256.");
        return installer;
    }

    private static void CopyGame(string from, string to, bool atRoot)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.EnumerateFiles(from))
        {
            string name = Path.GetFileName(file);
            if (name == "steam_appid.txt" || name == "Assembly-CSharp.dll" || name == "Assembly-CSharp_old.dll"
                || name == "SRML.dll" || name == "SRML.Editor.dll") continue;
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) continue;
            File.Copy(file, Path.Combine(to, name));
        }
        foreach (string directory in Directory.EnumerateDirectories(from))
        {
            string name = Path.GetFileName(directory);
            if (atRoot && (name.Equals("SRML", StringComparison.OrdinalIgnoreCase)
                || name.Equals("uModFramework", StringComparison.OrdinalIgnoreCase))) continue;
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) continue;
            CopyGame(directory, Path.Combine(to, name), false);
        }
    }

    private static void EnsureSteam(string steam, Action<string> status)
    {
        if (HasSteamUser()) return;
        status("Открывается Steam. Войдите в свой аккаунт…");
        using (Process.Start(Path.Combine(steam, "steam.exe"))) { }
        for (int attempt = 0; attempt < 75; attempt++)
        {
            if (HasSteamUser()) return;
            Thread.Sleep(1000);
        }
        throw new InvalidOperationException("Войдите в Steam, затем запустите лаунчер снова.");
    }

    private static bool HasSteamUser()
    {
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess"))
        {
            if (key == null) return false;
            object user = key.GetValue("ActiveUser");
            object pid = key.GetValue("pid");
            if (!(user is int) || (int)user == 0 || !(pid is int) || (int)pid == 0) return false;
            try
            {
                using (Process process = Process.GetProcessById((int)pid))
                    return process.ProcessName.Equals("steam", StringComparison.OrdinalIgnoreCase);
            }
            catch (ArgumentException) { return false; }
        }
    }

    private static string Hash(string path)
    {
        using (var algorithm = SHA256.Create())
        using (var stream = File.OpenRead(path))
            return BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-", "");
    }

    private static void ExtractModBundle(string modDirectory)
    {
        Directory.CreateDirectory(modDirectory);
        using (Stream input = Assembly.GetExecutingAssembly().GetManifestResourceStream("modpack.zip"))
        using (var archive = new ZipArchive(input, ZipArchiveMode.Read))
        {
            foreach (string name in new[] { "SlimeRancherMultiplayer.dll", "modinfo.json" })
            {
                ZipArchiveEntry entry = archive.GetEntry(name);
                if (entry == null) throw new IOException("Пакет мода повреждён: отсутствует " + name);
                using (Stream source = entry.Open())
                using (FileStream target = File.Create(Path.Combine(modDirectory, name)))
                    source.CopyTo(target);
            }
        }
    }
}
