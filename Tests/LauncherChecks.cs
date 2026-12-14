using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
internal static partial class Launcher
{
    static void Check(bool ok){if(!ok)throw new Exception("Launcher check failed");}
    internal static void TestLibrary(string cache)
    {
        var lib = new Library(cache);
        foreach(var entry in Catalog)
        {
            if (!File.Exists(Path.Combine(lib.Shelf,entry.Name+".dll"))) lib.Download(entry);
            Check(Hash(Path.Combine(lib.Shelf,entry.Name+".dll"))==entry.Digest);
            Console.WriteLine(entry.Name+" OK");
        }
        var game=Path.Combine(cache,"sandbox");
        string both=lib.Apply(game);
        string file=lib.Files.First();
        Library.Toggle(file);
        Check(lib.Apply(game)!=both);
        Library.Toggle(file);
        Check(lib.Apply(game)==both);
        lib.Safe=true;lib.Windowed=true;lib.Still=true;lib.Save();
        Check(new Library(cache).Still && new Library(cache).Windowed && new Library(cache).Safe && lib.Apply(game)!=both);
        lib.Safe=false;lib.Windowed=false;lib.Still=false;lib.Save();
        Directory.CreateDirectory(lib.Profile);
        File.WriteAllText(Path.Combine(lib.Profile,"sample.txt"),"test");
        Check(!lib.LastWorldSave().HasValue);
        string save = Path.Combine(lib.Profile, "sample.sav");
        File.WriteAllText(save, "world");
        Check(lib.LastWorldSave() == File.GetLastWriteTime(save));
        lib.Backup();
        using(var z=ZipFile.OpenRead(Directory.GetFiles(lib.Backups,"*.zip").First()))Check(z.GetEntry("sample.txt")!=null && z.GetEntry("sample.sav")!=null);
        bool rejected=false;
        try{lib.Install(file,"invalid",false,"BAD");}catch(IOException){rejected=true;}
        Check(rejected);
        Console.WriteLine("PASS library, hash, toggles, settings, backup");
    }
}
internal class TestRunner
{
    static void Main(string[] args){Launcher.TestLibrary(Path.GetFullPath(args[0]));}
}
