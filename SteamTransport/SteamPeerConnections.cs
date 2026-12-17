using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Steamworks;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed class SteamPeerConnections : IDisposable
    {
        private const int VirtualPort = 4333;
        private readonly Callback<SteamNetConnectionStatusChangedCallback_t> changes;
        private readonly Dictionary<HSteamNetConnection, CSteamID> peers = new Dictionary<HSteamNetConnection, CSteamID>();
        private readonly HashSet<HSteamNetConnection> connected = new HashSet<HSteamNetConnection>();
        private readonly SteamNetworkingConfigValue_t[] defaultOptions = new SteamNetworkingConfigValue_t[0];
        private readonly Dictionary<HSteamNetConnection, float> nextChat = new Dictionary<HSteamNetConnection, float>();
        private readonly IntPtr[] received = new IntPtr[32];
        private readonly Queue<string> chat = new Queue<string>();
        private HSteamListenSocket listener = HSteamListenSocket.Invalid;
        private CSteamID lobby = CSteamID.Nil;

        internal const ushort LoopbackPort = 4333;
        private const ulong LoopbackHost = 1;
        internal bool IsLoopback { get; private set; }
        internal ulong LocalPlayerId { get { return IsLoopback ? (IsListening ? LoopbackHost : 0) : SteamUser.GetSteamID().m_SteamID; } }
        internal int ConnectedCount { get { return connected.Count; } }

        internal string PlayerName(ulong id)
        {
            if (IsLoopback) return id == LoopbackHost ? "Host / Хост" : "Guest / Гость";
            return SteamFriends.GetFriendPersonaName(new CSteamID(id));
        }

        private static SteamNetworkingIPAddr LoopbackAddress()
        {
            var address = new SteamNetworkingIPAddr();
            address.SetIPv4(0x7f000001, LoopbackPort);
            return address;
        }

        private static SteamNetworkingConfigValue_t[] LoopbackOptions()
        {
            var option = new SteamNetworkingConfigValue_t();
            option.m_eValue = ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_IP_AllowWithoutAuth;
            option.m_eDataType = ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int32;
            option.m_val.m_int32 = 2;
            return new[] { option };
        }

        private static void SetConnectionInt(HSteamNetConnection handle, ESteamNetworkingConfigValue key, int value)
        {
            var pin = GCHandle.Alloc(value, GCHandleType.Pinned);
            try
            {
                SteamNetworkingUtils.SetConfigValue(key, ESteamNetworkingConfigScope.k_ESteamNetworkingConfig_Connection,
                    (IntPtr)handle.m_HSteamNetConnection, ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int32, pin.AddrOfPinnedObject());
            }
            finally { pin.Free(); }
        }

        private static void ConfigureConnection(HSteamNetConnection handle)
        {
            SetConnectionInt(handle, ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_SendRateMin, 512 * 1024);
            SetConnectionInt(handle, ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_SendRateMax, 2 * 1024 * 1024);
            SetConnectionInt(handle, ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_SendBufferSize, 1024 * 1024);
        }

        internal bool ListenLoopback()
        {
            var address = LoopbackAddress();
            var options = LoopbackOptions();
            listener = SteamNetworkingSockets.CreateListenSocketIP(ref address, options.Length, options);
            IsLoopback = IsListening;
            NoteState(IsLoopback ? "IP хост ждёт гостя" : "Не удалось открыть порт 4333");
            return IsLoopback;
        }

        internal bool ConnectLoopback()
        {
            var address = LoopbackAddress();
            var options = LoopbackOptions();
            var handle = SteamNetworkingSockets.ConnectByIPAddress(ref address, options.Length, options);
            if (handle == HSteamNetConnection.Invalid)
            {
                NoteState("Не удалось подключиться к 127.0.0.1:4333");
                return false;
            }
            IsLoopback = true;
            ConfigureConnection(handle);
            peers.Add(handle, new CSteamID(LoopbackHost));
            NoteState("Подключаемся к 127.0.0.1:4333");
            return true;
        }

        internal ulong OwnerId
        {
            get
            {
                if(!IsListening)foreach(var pair in peers)if(connected.Contains(pair.Key))return pair.Value.m_SteamID;
                return 0;
            }
        }
        internal bool IsListening { get { return listener != HSteamListenSocket.Invalid; } }
        internal bool HasPeers { get { return peers.Count != 0; } }
        internal bool HasConnectedPeers { get { return connected.Count != 0; } }
        internal string LastState { get; private set; }
        internal IEnumerable<string> Chat { get { return chat; } }
        internal uint ChatRevision { get; private set; }
        internal event Action<ulong, WorldFrame> WorldReceived;
        internal event Action<EntityFrame> EntitiesReceived;
        internal event Action<PlotFrame> PlotReceived;
        internal event Action<DoorFrame> DoorReceived;

        internal event Action<ulong, TeamFrame> TeamReceived;
        internal event Action<ulong, WorldSyncFrame> WorldSyncReceived;
        internal void SendTeam(TeamFrame frame, ulong to = 0)
        {
            if (to != 0) SendTo(to, frame.Encode(), true);
            else Broadcast(frame.Encode());
        }

        internal void SendWorldSync(byte[] packet) { Broadcast(packet); }

        internal void SendWorldSyncTo(ulong steamId, byte[] packet) { SendTo(steamId, packet, true); }

        internal void SendPlot(byte[] packet) { Broadcast(packet); }

        internal void SendPlotTo(ulong steamId, byte[] packet) { SendTo(steamId, packet, true); }

        internal void SendDoor(byte[] packet) { Broadcast(packet); }

        internal void SendDoorTo(ulong steamId, byte[] packet) { SendTo(steamId, packet, true); }

        internal void SendEntities(ulong player, byte[] snapshot, bool reliable)
        {
            SendTo(player, snapshot, reliable);
        }

        private void SendTo(ulong steamId, byte[] packet, bool reliable)
        {
            foreach (var peer in peers)
            {
                if (peer.Value.m_SteamID != steamId || !connected.Contains(peer.Key)) continue;
                TrySend(peer.Key, packet, reliable);
                return;
            }
        }

        internal void SendWorld(WorldFrame frame)
        {
            byte[] data = WorldFrame.Encode(frame);
            foreach (var peer in peers)
                if (connected.Contains(peer.Key) && peer.Value.m_SteamID != frame.Player)
                    TrySend(peer.Key, data, frame.Kind != WorldMessage.Pose && frame.Kind != WorldMessage.Pull);
        }

        internal bool SendWorldTo(ulong steamId, WorldFrame frame)
        {
            foreach (var peer in peers)
            {
                if (peer.Value.m_SteamID != steamId || !connected.Contains(peer.Key)) continue;
                return TrySend(peer.Key, WorldFrame.Encode(frame));
            }
            return false;
        }

        internal SteamPeerConnections()
        {
            changes = Callback<SteamNetConnectionStatusChangedCallback_t>.Create(OnConnectionChanged);
        }

        internal void Listen(CSteamID steamLobby)
        {
            lobby = steamLobby;
            listener = SteamNetworkingSockets.CreateListenSocketP2P(VirtualPort, 0, defaultOptions);
            NoteState(IsListening ? "P2P listener ready / P2P ожидает игроков" : "P2P listener failed / P2P недоступен");
        }

        internal void Connect(CSteamID owner)
        {
            var identity = new SteamNetworkingIdentity();
            identity.SetSteamID(owner);
            var handle = SteamNetworkingSockets.ConnectP2P(ref identity, VirtualPort, 0, defaultOptions);
            if (handle == HSteamNetConnection.Invalid)
            {
                NoteState("P2P connect failed / Ошибка подключения P2P");
                return;
            }
            ConfigureConnection(handle);
            peers.Add(handle, owner);
            NoteState("P2P connecting / Подключение P2P");
        }

        internal int? GetPing(CSteamID steamId)
        {
            foreach (var peer in peers)
            {
                if (peer.Value != steamId || !connected.Contains(peer.Key)) continue;
                SteamNetworkingQuickConnectionStatus status;
                if (!SteamNetworkingSockets.GetQuickConnectionStatus(peer.Key, out status)) continue;
                if (status.m_eState != ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected) continue;
                return status.m_nPing < 0 ? (int?)null : status.m_nPing;
            }
            return null;
        }

        internal int PacketErrors { get; private set; }
        private bool TrySend(HSteamNetConnection peer, byte[] payload, bool reliable=true)
        {
            if(SteamMessages.Send(peer,payload,reliable)) return true;
            PacketErrors++;
            return false;
        }
        internal string Traffic(bool ru)
        {
            int ping=-1;
            float upload=0,download=0;
            foreach(var peer in connected)
            {
                SteamNetworkingQuickConnectionStatus status;
                if(!SteamNetworkingSockets.GetQuickConnectionStatus(peer,out status))continue;
                ping=Math.Max(ping,status.m_nPing);
                upload+=status.m_flOutBytesPerSec;
                download+=status.m_flInBytesPerSec;
            }
            return (ping<0?"—":ping.ToString()) + (ru?" мс    Вход ":" ms    In ") +
                (download/1024).ToString("0.0") + (ru?"    Выход ":"    Out ") +
                (upload/1024).ToString("0.0") + (ru?" КБ/с":" KB/s");
        }

        internal bool SendChat(string text)
        {
            ulong sender = IsListening ? LocalPlayerId : 0;
            byte[] message = ChatFrame.Encode(sender, text);
            if (message == null) return false;
            if (IsListening)
            {
                Broadcast(message);
                AddChat(sender, text);
                return true;
            }
            foreach (var peer in peers)
                if (connected.Contains(peer.Key)) return TrySend(peer.Key, message);
            return false;
        }

        internal void Poll()
        {
            foreach (var peer in peers)
            {
                // Check membership once per connection and frame, not for each pose.
                bool allowed=IsLoopback || !IsListening || IsMember(peer.Value);
                int drained = 0;
                while (drained < 256)
                {
                    int count = SteamNetworkingSockets.ReceiveMessagesOnConnection(peer.Key, received, received.Length);
                    if (count <= 0) break;
                    drained += count;
                    for (int i = 0; i < count; i++)
                    {
                        byte[] message = SteamMessages.ReadAndRelease(received[i]);
                        if (!allowed || message == null || message.Length == 0) { PacketErrors++; continue; }
                        if (message[0] == WorldSyncFrame.Kind)
                        {
                            WorldSyncFrame sync;
                            if (WorldSyncReceived != null && WorldSyncFrame.TryDecode(message, IsListening, out sync))
                                WorldSyncReceived(peer.Value.m_SteamID, sync);
                            else PacketErrors++;
                            continue;
                        }
                        if(message[0]==TeamFrame.Kind)
                        {
                            TeamFrame frameTeam;
                            if(TeamReceived!=null && TeamFrame.TryDecode(message,IsListening,out frameTeam))
                                TeamReceived(peer.Value.m_SteamID,frameTeam);
                            else PacketErrors++;
                            continue;
                        }
                        if (message[0] == PlotFrame.Kind)
                        {
                            PlotFrame plot;
                            if (!IsListening && PlotReceived != null && PlotFrame.TryDecode(message, out plot)) PlotReceived(plot);
                            else PacketErrors++;
                            continue;
                        }
                        if (message[0] == DoorFrame.Kind || message[0] == DoorFrame.GordoKind || message[0] == DoorFrame.FeedKind)
                        {
                            DoorFrame door;
                            if (!IsListening && DoorReceived != null && DoorFrame.TryDecode(message, out door)) DoorReceived(door);
                            else PacketErrors++;
                            continue;
                        }
                        if (message[0] == EntityFrame.Kind)
                        {
                            EntityFrame entities;
                            if (!IsListening && EntitiesReceived != null && EntityFrame.TryDecode(message, out entities)) EntitiesReceived(entities);
                            else PacketErrors++;
                            continue;
                        }
                        WorldFrame frame;
                        if (WorldFrame.TryDecode(message, out frame))
                        {
                            if (WorldReceived != null) WorldReceived(peer.Value.m_SteamID, frame);
                            continue;
                        }
                        ulong author;
                        string text;
                        if (!ChatFrame.TryDecode(message, out author, out text)) { PacketErrors++; continue; }
                        if (IsListening)
                        {
                            if (author != 0 || !AllowChat(peer.Key)) continue;
                            author = peer.Value.m_SteamID;
                            Broadcast(ChatFrame.Encode(author, text));
                        }
                        if (author != 0) AddChat(author, text);
                    }
                    if (count < received.Length) break;
                }
            }
        }

        private bool AllowChat(HSteamNetConnection connection)
        {
            float now = Time.realtimeSinceStartup;
            float allowedAt;
            if (nextChat.TryGetValue(connection, out allowedAt) && now < allowedAt) return false;
            nextChat[connection] = now + 0.3f;
            return true;
        }

        private void Broadcast(byte[] message)
        {
            foreach (var peer in peers)
                if (connected.Contains(peer.Key)) TrySend(peer.Key, message);
        }

        private void AddChat(ulong author, string text)
        {
            if (chat.Count == 40) chat.Dequeue();
            var name = PlayerName(author);
            chat.Enqueue(name + ": " + text);
            ChatRevision++;
        }

        private void OnConnectionChanged(SteamNetConnectionStatusChangedCallback_t change)
        {
            var handle = change.m_hConn;
            var state = change.m_info.m_eState;
            if (IsListening && change.m_info.m_hListenSocket == listener
                && state == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting && !peers.ContainsKey(handle))
            {
                CSteamID peer = IsLoopback ? new CSteamID(2) : change.m_info.m_identityRemote.GetSteamID();
                bool permitted = IsLoopback ? peers.Count == 0 : IsMember(peer);
                if (!permitted || peers.ContainsValue(peer) || SteamNetworkingSockets.AcceptConnection(handle) != EResult.k_EResultOK)
                {
                    SteamNetworkingSockets.CloseConnection(handle, 1000, "Connection declined", false);
                    return;
                }
                ConfigureConnection(handle);
                peers.Add(handle, peer);
            }

            if (!peers.ContainsKey(handle)) return;
            if (state == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected)
            {
                connected.Add(handle);
                NoteState("P2P connected / P2P подключён");
            }
            if (state == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer
                || state == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally)
            {
                Close(handle);
                NoteState("P2P disconnected / P2P отключён (" + change.m_info.m_eEndReason + ")");
            }
        }

        private bool IsMember(CSteamID peer)
        {
            if (!peer.IsValid()) return false;
            int count = SteamMatchmaking.GetNumLobbyMembers(lobby);
            for (int i = 0; i < count; i++)
                if (SteamMatchmaking.GetLobbyMemberByIndex(lobby, i) == peer) return true;
            return false;
        }

        internal void RemovePeer(ulong steamId)
        {
            foreach (var peer in peers)
            {
                if (peer.Value.m_SteamID != steamId) continue;
                Close(peer.Key);
                return;
            }
        }

        internal event Action<ulong> PeerClosed;

        private void Close(HSteamNetConnection handle)
        {
            CSteamID peer;
            ulong id = peers.TryGetValue(handle, out peer) && IsListening ? peer.m_SteamID : 0;
            connected.Remove(handle);
            peers.Remove(handle);
            nextChat.Remove(handle);
            SteamNetworkingSockets.CloseConnection(handle, 0, "Session closed", false);
            if (id != 0 && PeerClosed != null) PeerClosed(id);
        }

        internal void Reset()
        {
            foreach (var handle in new List<HSteamNetConnection>(peers.Keys)) Close(handle);
            connected.Clear();
            if (IsListening) SteamNetworkingSockets.CloseListenSocket(listener);
            listener = HSteamListenSocket.Invalid;
            lobby = CSteamID.Nil;
            IsLoopback = false;
            PacketErrors=0;
            LastState = null;
            chat.Clear();
            ChatRevision++;
        }

        private void NoteState(string state)
        {
            LastState = state;
            Debug.Log("[SRMP P2P] " + state);
        }

        public void Dispose()
        {
            changes.Dispose();
            Reset();
        }
    }
}
