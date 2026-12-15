using System;
using System.Runtime.InteropServices;
using Steamworks;

namespace SlimeRancherMultiplayer
{
    internal static class SteamMessages
    {
        [DllImport("steam_api64", CallingConvention = CallingConvention.Cdecl)]
        private static extern void SteamAPI_SteamNetworkingMessage_t_Release(IntPtr message);

        internal static bool Send(HSteamNetConnection connection, byte[] payload, bool reliable = true)
        {
            var handle = GCHandle.Alloc(payload, GCHandleType.Pinned);
            try
            {
                long messageNumber;
                int flags = reliable ? Constants.k_nSteamNetworkingSend_Reliable : Constants.k_nSteamNetworkingSend_UnreliableNoDelay;
                return SteamNetworkingSockets.SendMessageToConnection(connection, handle.AddrOfPinnedObject(),
                    (uint)payload.Length, flags, out messageNumber) == EResult.k_EResultOK;
            }
            finally { handle.Free(); }
        }

        internal static byte[] ReadAndRelease(IntPtr pointer)
        {
            try
            {
                var message = (SteamNetworkingMessage_t)Marshal.PtrToStructure(pointer, typeof(SteamNetworkingMessage_t));
                if (message.m_cbSize <= 0 || message.m_cbSize > System.Math.Max(ChatFrame.MaximumSize, EntityFrame.MaximumSize) || message.m_pData == IntPtr.Zero) return null;
                var payload = new byte[message.m_cbSize];
                Marshal.Copy(message.m_pData, payload, 0, payload.Length);
                return payload;
            }
            finally { SteamAPI_SteamNetworkingMessage_t_Release(pointer); }
        }
    }
}
