using System;
using System.IO;
using System.Text;

namespace SlimeRancherMultiplayer
{
    internal static class ChatFrame
    {
        internal const byte MessageKind = 1;
        private const int HeaderSize = 9;
        internal const int MaximumSize = HeaderSize + 384;
        internal const int MaximumCharacters = 180;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        internal static byte[] Encode(ulong author, string text)
        {
            if (!IsValidText(text)) return null;
            byte[] content;
            try { content = Utf8.GetBytes(text); }
            catch (EncoderFallbackException) { return null; }
            if (content.Length > MaximumSize - HeaderSize) return null;

            using (var stream = new MemoryStream(HeaderSize + content.Length))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(MessageKind);
                writer.Write(author);
                writer.Write(content);
                return stream.ToArray();
            }
        }

        internal static bool TryDecode(byte[] packet, out ulong author, out string text)
        {
            author = 0;
            text = null;
            if (packet == null || packet.Length <= HeaderSize || packet.Length > MaximumSize || packet[0] != MessageKind) return false;
            using (var stream = new MemoryStream(packet, false))
            using (var reader = new BinaryReader(stream))
            {
                reader.ReadByte();
                ulong claimedAuthor = reader.ReadUInt64();
                string decoded;
                try { decoded = Utf8.GetString(packet, HeaderSize, packet.Length - HeaderSize); }
                catch (DecoderFallbackException) { return false; }
                if (!IsValidText(decoded)) return false;
                author = claimedAuthor;
                text = decoded;
                return true;
            }
        }

        private static bool IsValidText(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > MaximumCharacters) return false;
            foreach (char character in text)
                if (char.IsControl(character)) return false;
            return true;
        }
    }
}
