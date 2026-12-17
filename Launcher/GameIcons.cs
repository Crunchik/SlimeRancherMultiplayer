using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

internal static partial class Launcher
{
    internal sealed partial class Dashboard
    {
        static class GameIcons
        {
            static readonly Bitmap[] icons=new Bitmap[7];
            [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
            static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
            [DllImport("kernel32.dll",ExactSpelling=true,CharSet=CharSet.Ansi)]
            static extern IntPtr GetProcAddress(IntPtr module,string name);
            [DllImport("kernel32.dll")]
            static extern bool FreeLibrary(IntPtr module);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            delegate int Decode(byte[] source,int length,IntPtr output);

            static GameIcons()
            {
                IntPtr module=IntPtr.Zero;
                string path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".dll");
                try
                {
                    string folder=Path.Combine(FindGame(FindSteam()),"SlimeRancher_Data");
                    using(var stream=typeof(Dashboard).Assembly.GetManifestResourceStream("reader"))
                    {
                        using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                            stream.CopyTo(file);
                        using(var check=File.OpenRead(path))
                        using(var hash=SHA256.Create())
                        {
                            stream.Position=0;
                            if(!Convert.ToBase64String(hash.ComputeHash(stream)).Equals(Convert.ToBase64String(hash.ComputeHash(check))))return;
                            module=LoadLibraryEx(path,IntPtr.Zero,0x800);
                        }
                    }
                    if(module==IntPtr.Zero)return;
                    var decode=(Decode)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module,"readIcon"),typeof(Decode));
                    Load(0, decode, folder, "resources.assets.resS", 56947744, 23975, "023e81625330053fbc94e1714341928993070339a24ba27f6da6f128df49c855"); // iconSlimePink
                    Load(1, decode, folder, "sharedassets2.assets.resS", 160817548, 64448, "76c9d3ed2289d486e88ed78fed74d9912c6a7bcbf0f9f79489b04fcdc1ec0c76"); // iconZoneRanch
                    Load(2, decode, folder, "sharedassets2.assets.resS", 75123212, 68238, "edcd0335ca27e71df428e2b25f1a7dc7bf1594075fe3fdfc2b6e49c5011f86a9"); // iconPartnerPedia
                    Load(3, decode, folder, "sharedassets2.assets.resS", 132167628, 39381, "c3812779d2b4a10ce467eb8e8f50592f2c757f26369c9268d1baf718ae42db40"); // iconDrone
                    Load(4, decode, folder, "sharedassets2.assets.resS", 144512600, 56784, "629403f40bb76ba055382bc44b994822cf9e2e964ade518a21300173e1719fb0"); // iconMailPedia
                    Load(5, decode, folder, "resources.assets.resS", 65190732, 29805, "db70cb70c24321d02571522c0913f582309f80567b659ea26c58594af8917254"); // iconSlimeRock
                    Load(6, decode, folder, "resources.assets.resS", 41103908, 30853, "088274e331b79b12ae9cc6391349243cf211302e08b4166bb6a2f23632b51284"); // iconSlimeTabby
                }
                catch(Exception e){System.Diagnostics.Trace.WriteLine(e);}
                finally
                {
                    if(module!=IntPtr.Zero)FreeLibrary(module);
                    try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
                }
            }

            // Only decode exact known game resources. Other builds keep text navigation.
            static void Load(int index,Decode decode,string folder,string name,int offset,int size,string digest)
            {
                byte[] bytes;
                using(var reader=new BinaryReader(File.OpenRead(Path.Combine(folder,name))))
                {
                    reader.BaseStream.Position=offset;
                    bytes=reader.ReadBytes(size);
                }
                using(var sha=SHA256.Create())
                    if(!String.Equals(BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-",""),digest,StringComparison.OrdinalIgnoreCase))return;
                var bitmap=new Bitmap(256,256,PixelFormat.Format32bppArgb);
                var pixels=bitmap.LockBits(new Rectangle(0,0,256,256),ImageLockMode.WriteOnly,bitmap.PixelFormat);
                int ok;
                try{ok=decode(bytes,bytes.Length,pixels.Scan0);}
                finally{bitmap.UnlockBits(pixels);}
                if(ok==0){bitmap.Dispose();return;}
                bitmap.RotateFlip(RotateFlipType.RotateNoneFlipY);
                icons[index]=bitmap;
            }
            internal static Bitmap Get(int index){return icons[index];}
        }
    }
}
