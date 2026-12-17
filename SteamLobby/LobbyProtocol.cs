using System;
using System.Globalization;

namespace SlimeRancherMultiplayer
{
    internal static class LobbyProtocol
    {
        internal const string MarkerKey = "srmp_protocol";
        internal const string Protocol = "srmp/19";
        internal static string Marker = Protocol;
        internal const string HostKey = "srmp_host";

        internal static bool IsCompatible(string protocol, string host, ulong owner)
        {
            ulong expected;
            return protocol == Marker && owner != 0 && TryReadId(host, out expected) && expected == owner;
        }

        internal static bool TryReadLaunchLobby(string[] args, out ulong lobby)
        {
            lobby = 0;
            for (int i = 1; i < args.Length - 1; i++)
            {
                if (args[i] == "+connect_lobby")
                    return TryReadId(args[i + 1], out lobby);
            }
            return false;
        }

        internal static bool TryReadId(string input, out ulong value)
        {
            return ulong.TryParse(input, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value != 0;
        }

        internal static string FormatId(ulong value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
