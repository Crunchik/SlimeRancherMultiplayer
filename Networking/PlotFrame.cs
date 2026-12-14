using System;
using System.IO;
using System.Text;

namespace SlimeRancherMultiplayer
{
    internal struct PlotFrame
    {
        internal const byte Kind = 8;
        internal const uint SupportedUpgrades = 0x3fffe;
        private const int Header = 16;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        internal ulong Session;
        internal byte Type;
        internal byte Crop;
        internal uint Upgrades;
        internal string Location;

        internal byte[] Encode()
        {
            byte[] name = Utf8.GetBytes(Location);
            if (name.Length == 0 || name.Length > 96) return null;
            using (var buffer = new MemoryStream(Header + name.Length))
            using (var writer = new BinaryWriter(buffer))
            {
                writer.Write(Kind);
                writer.Write(Session);
                writer.Write(Type);
                writer.Write(Crop);
                writer.Write(Upgrades);
                writer.Write((byte)name.Length);
                writer.Write(name);
                return buffer.ToArray();
            }
        }

        internal static bool TryDecode(byte[] bytes, out PlotFrame frame)
        {
            frame = new PlotFrame();
            if (bytes == null || bytes.Length <= Header || bytes.Length > Header + 96 || bytes[0] != Kind) return false;
            using (var reader = new BinaryReader(new MemoryStream(bytes, false)))
            {
                reader.ReadByte();
                frame.Session = reader.ReadUInt64();
                frame.Type = reader.ReadByte();
                frame.Crop = reader.ReadByte();
                frame.Upgrades = reader.ReadUInt32();
                int length = reader.ReadByte();
                if (frame.Session == 0 || frame.Type < 1 || frame.Type > 7 || (frame.Upgrades & ~SupportedUpgrades) != 0
                    || frame.Crop > 22 || (frame.Type != 4 && frame.Crop != 0)
                    || length != bytes.Length - Header) return false;
                try { frame.Location = Utf8.GetString(bytes, Header, length); }
                catch (DecoderFallbackException) { return false; }
                foreach (char character in frame.Location) if (char.IsControl(character)) return false;
                return true;
            }
        }
    }
}
