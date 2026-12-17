using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

internal static class CloudUpdateChecks
{
    static void Check(bool success,string label)
    {
        if(!success)throw new Exception(label);
    }
    static void Reject(Action action)
    {
        try{action();}catch(InvalidDataException){return;}
        throw new Exception("Invalid update was accepted");
    }
    static void Main(string[] args)
    {
        string manifest=File.ReadAllText(args[0],Encoding.UTF8);
        var release=Launcher.CloudUpdate.Parse(manifest);
        Check(release.Version.ToString()==Launcher.CloudUpdate.Current,"Wrong current version");
        Check(release.Name==Path.GetFileName(args[1]),"Incorrect EXE name");
        Launcher.CloudUpdate.Verify(args[1],release);
        Reject(()=>Launcher.CloudUpdate.Parse(manifest.Replace("version=","version=../../")));
        Reject(()=>Launcher.CloudUpdate.Parse(Regex.Replace(manifest,@"bytes=\d+","bytes=33554433")));
        var wrongSize=Launcher.CloudUpdate.Parse(Regex.Replace(manifest,@"bytes=\d+","bytes=1024"));
        Reject(()=>Launcher.CloudUpdate.Verify(args[1],wrongSize));
        Reject(()=>Launcher.CloudUpdate.Parse(manifest+"url=https://bad.example"));
        release.Hash=new string('0',64);
        Reject(()=>Launcher.CloudUpdate.Verify(args[1],release));
        var original=Launcher.CloudUpdate.Parse(manifest);
        Check(!Launcher.CloudUpdate.MatchesPublished(release,original),"Untrusted marker accepted");
        Check(!Launcher.CloudUpdate.MatchesPublished(wrongSize,original),"Altered length accepted");
        Check(Launcher.CloudUpdate.MatchesPublished(Launcher.CloudUpdate.Parse(manifest),original),"Valid marker refused");
        var profile=new Launcher.CloudUpdate(args[2]);
        Directory.CreateDirectory(args[2]);
        Directory.CreateDirectory(Path.Combine(args[2],"updates"));
        profile.Remember(original);
        profile.Remember(original);
        var stored=Launcher.CloudUpdate.Parse(File.ReadAllText(Path.Combine(args[2],"updates","installed.txt")));
        Check(stored.Hash==original.Hash && stored.Bytes==original.Bytes,"Remembered manifest mismatch");
        Check(!Launcher.CloudUpdate.OpenNewer(args[2]),"Current version should not relaunch itself");
        Console.WriteLine("PASS manifest, EXE, tamper rejection, remembered version");
    }
}
