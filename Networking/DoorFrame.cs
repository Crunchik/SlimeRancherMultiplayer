using System.IO;
using System.Text;

namespace SlimeRancherMultiplayer
{
    internal struct DoorFrame
    {
        internal const byte Kind = 13;
        private const int Header = 11;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        internal ulong Session;
        internal byte State;
        internal string Location;

        internal byte[] Encode()
        {
            if (string.IsNullOrEmpty(Location)) return null;
            byte[] name = Utf8.GetBytes(Location);
            if (name.Length == 0 || name.Length > 96) return null;
            using (var buffer = new MemoryStream(Header + name.Length))
            using (var writer = new BinaryWriter(buffer))
            {
                writer.Write(Kind);
                writer.Write(Session);
                writer.Write(State);
                writer.Write((byte)name.Length);
                writer.Write(name);
                return buffer.ToArray();
            }
        }

        internal static bool TryDecode(byte[] bytes, out DoorFrame frame)
        {
            frame = new DoorFrame();
            if (bytes == null || bytes.Length <= Header || bytes.Length > Header + 96 || bytes[0] != Kind) return false;
            using (var reader = new BinaryReader(new MemoryStream(bytes, false)))
            {
                reader.ReadByte();
                frame.Session = reader.ReadUInt64();
                frame.State = reader.ReadByte();
                int length = reader.ReadByte();
                if (frame.Session == 0 || frame.State > 2 || length != bytes.Length - Header) return false;
                try { frame.Location = Utf8.GetString(bytes, Header, length); }
                catch (DecoderFallbackException) { return false; }
                foreach (char character in frame.Location) if (char.IsControl(character)) return false;
                return true;
            }
        }
    }
}
