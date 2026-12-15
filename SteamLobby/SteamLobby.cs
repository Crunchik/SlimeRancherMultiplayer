using System;
using System.Collections.Generic;
using Steamworks;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal struct LobbyMember
    {
        internal CSteamID Id;
        internal string Name;
        internal bool IsHost, IsLocal;
        internal int? Ping;
    }

    internal sealed class SteamLobby : IDisposable
    {
        private readonly Callback<GameLobbyJoinRequested_t> invitation;
        private readonly Callback<LobbyChatUpdate_t> membership;
        private readonly CallResult<LobbyCreated_t> creation;
        private readonly CallResult<LobbyEnter_t> entry;
        internal SteamPeerConnections Transport { get; private set; }
        private CSteamID current = CSteamID.Nil;
        private CSteamID currentOwner = CSteamID.Nil;
        private bool creating;
        private bool joining;
        private bool publishing;
        private ELobbyType visibility;
        private float nextReconnect;

        internal string Status { get; private set; }
        internal bool InLobby { get { return Transport.IsLoopback || current.IsValid(); } }
        internal bool Busy { get { return creating || joining || publishing; } }
        internal string LobbyId { get { return LobbyProtocol.FormatId(current.m_SteamID); } }
        internal int MemberCount { get { return Transport.IsLoopback ? 1 + Transport.ConnectedCount : InLobby ? SteamMatchmaking.GetNumLobbyMembers(current) : 0; } }
        internal int Capacity { get { return Transport.IsLoopback ? 2 : InLobby ? SteamMatchmaking.GetLobbyMemberLimit(current) : 0; } }
        internal bool IsHost { get { return Transport.IsLoopback ? Transport.IsListening : InLobby && currentOwner == SteamUser.GetSteamID(); } }

        internal void StartLoopback(bool host)
        {
            if (Busy || InLobby) return;
            bool opened = host ? Transport.ListenLoopback() : Transport.ConnectLoopback();
            SetStatus(opened ? "Локальное подключение / Local IP" : Transport.LastState);
        }

        internal IEnumerable<LobbyMember> DescribeMembers()
        {
            if (!InLobby) yield break;
            if (Transport.IsLoopback)
            {
                ulong localId = IsHost ? 1UL : 2UL;
                yield return new LobbyMember { Id = new CSteamID(localId), Name = Transport.PlayerName(localId),
                    IsHost = IsHost, IsLocal = true };
                if (Transport.HasConnectedPeers)
                {
                    ulong remoteId = IsHost ? 2UL : 1UL;
                    var id = new CSteamID(remoteId);
                    yield return new LobbyMember { Id = id, Name = Transport.PlayerName(remoteId),
                        IsHost = !IsHost, Ping = Transport.GetPing(id) };
                }
                yield break;
            }
            CSteamID local = SteamUser.GetSteamID();
            int count = MemberCount;
            for (int i = 0; i < count; i++)
            {
                CSteamID member = SteamMatchmaking.GetLobbyMemberByIndex(current, i);
                if (!member.IsValid()) continue;
                yield return new LobbyMember { Id = member, Name = SteamFriends.GetFriendPersonaName(member),
                    IsHost = member == currentOwner, IsLocal = member == local, Ping = Transport.GetPing(member) };
            }
        }

        internal SteamLobby()
        {
            Transport = new SteamPeerConnections();
            creation = CallResult<LobbyCreated_t>.Create(OnCreated);
            entry = CallResult<LobbyEnter_t>.Create(OnEntered);
            invitation = Callback<GameLobbyJoinRequested_t>.Create(OnInvite);
            membership = Callback<LobbyChatUpdate_t>.Create(OnMembershipChanged);
            SetStatus("Steam ready / Steam готов");
        }

        internal void Create(ELobbyType type, int playerLimit)
        {
            if (Busy || InLobby) return;
            if (playerLimit < 2 || playerLimit > 8) throw new ArgumentOutOfRangeException("playerLimit");
            visibility = type;
            // Publish compatibility metadata before switching to the requested visibility.
            SteamAPICall_t call = SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypePrivate, playerLimit);
            if (call == SteamAPICall_t.Invalid)
            {
                SetStatus("Steam rejected lobby creation / Steam отклонил создание лобби");
                return;
            }

            creating = true;
            creation.Set(call);
            SetStatus("Creating lobby / Создание лобби");
        }

        internal void Join(CSteamID lobby)
        {
            if (Busy || lobby == current || !lobby.IsLobby()) return;
            if (InLobby)
            {
                SetStatus("Leave the current lobby before switching / Сначала выйдите из текущего лобби");
                return;
            }
            SteamAPICall_t call = SteamMatchmaking.JoinLobby(lobby);
            if (call == SteamAPICall_t.Invalid)
            {
                SetStatus("Steam rejected lobby join / Steam отклонил вход");
                return;
            }

            joining = true;
            entry.Set(call);
            SetStatus("Joining lobby / Подключение к лобби");
        }

        internal bool InviteFriend(CSteamID friend)
        {
            return InLobby && !Busy && friend.IsValid() && SteamMatchmaking.InviteUserToLobby(current,friend);
        }

        internal static Dictionary<CSteamID,string> OnlineFriends()
        {
            var friends=new Dictionary<CSteamID,string>();
            const EFriendFlags flags=EFriendFlags.k_EFriendFlagImmediate;
            int count=SteamFriends.GetFriendCount(flags);
            for (int i=0;i<count;i++)
            {
                var id=SteamFriends.GetFriendByIndex(i,flags);
                if (!id.IsValid() || SteamFriends.GetFriendPersonaState(id)==EPersonaState.k_EPersonaStateOffline) continue;
                friends[id]=SteamFriends.GetFriendPersonaName(id);
            }
            return friends;
        }

        internal void Invite()
        {
            if (InLobby && !Busy) SteamFriends.ActivateGameOverlayInviteDialog(current);
        }

        internal void ReconnectIfNeeded()
        {
            float now = Time.realtimeSinceStartup;
            if (Transport.IsLoopback || !InLobby || Busy || Transport.HasPeers || Transport.IsListening || now < nextReconnect
                || currentOwner == SteamUser.GetSteamID()) return;
            nextReconnect = now + 4f;
            Transport.Connect(currentOwner);
        }

        internal static Dictionary<CSteamID, LobbyMember> FindFriendsLobbies()
        {
            var lobbies = new Dictionary<CSteamID, LobbyMember>();
            const EFriendFlags flags = EFriendFlags.k_EFriendFlagImmediate;
            int count = SteamFriends.GetFriendCount(flags);
            for (int i = 0; i < count; i++)
            {
                CSteamID friend = SteamFriends.GetFriendByIndex(i, flags);
                FriendGameInfo_t game;
                if (!SteamFriends.GetFriendGamePlayed(friend, out game) || !game.m_steamIDLobby.IsLobby()) continue;
                if (game.m_gameID.AppID() != SteamUtils.GetAppID() || lobbies.ContainsKey(game.m_steamIDLobby)) continue;
                lobbies.Add(game.m_steamIDLobby, new LobbyMember{Id=friend,Name=SteamFriends.GetFriendPersonaName(friend)});
            }
            return lobbies;
        }

        internal void Leave()
        {
            if (Busy || !InLobby) return;
            LeaveCurrent();
            SetStatus("Left lobby / Выход из лобби");
        }

        private void LeaveCurrent()
        {
            Transport.Reset();
            if (current.IsValid()) SteamMatchmaking.LeaveLobby(current);
            current = CSteamID.Nil;
            currentOwner = CSteamID.Nil;
        }

        private void OnCreated(LobbyCreated_t result, bool ioFailure)
        {
            creating = false;
            if (ioFailure || result.m_eResult != EResult.k_EResultOK)
            {
                SetStatus("Create failed / Не удалось создать лобби (" + result.m_eResult + ")");
                return;
            }

            var lobby = new CSteamID(result.m_ulSteamIDLobby);
            if (!lobby.IsLobby())
            {
                SetStatus("Steam returned an invalid lobby / Steam вернул неверное лобби");
                return;
            }

            current = lobby;
            currentOwner = SteamUser.GetSteamID();
            Transport.Listen(lobby);
            if (!Transport.IsListening)
            {
                LeaveCurrent();
                SetStatus("Steam P2P is unavailable / Не удалось открыть сетевое соединение Steam");
                return;
            }
            publishing = true;
            bool configured = SteamMatchmaking.SetLobbyData(lobby, LobbyProtocol.MarkerKey, LobbyProtocol.Marker)
                && SteamMatchmaking.SetLobbyData(lobby, LobbyProtocol.HostKey, LobbyProtocol.FormatId(currentOwner.m_SteamID))
                && SteamMatchmaking.SetLobbyType(lobby, visibility);
            publishing = false;
            if (!configured)
            {
                LeaveCurrent();
                SetStatus("Lobby setup failed / Не удалось настроить лобби");
                return;
            }

            SetStatus("Lobby created / Лобби создано");
        }

        private void OnEntered(LobbyEnter_t result, bool ioFailure)
        {
            joining = false;
            var response = (EChatRoomEnterResponse)result.m_EChatRoomEnterResponse;
            if (ioFailure || response != EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
            {
                SetStatus("Join failed / Не удалось войти (" + response + ")");
                return;
            }

            var lobby = new CSteamID(result.m_ulSteamIDLobby);
            var owner = SteamMatchmaking.GetLobbyOwner(lobby);
            if (!LobbyProtocol.IsCompatible(SteamMatchmaking.GetLobbyData(lobby, LobbyProtocol.MarkerKey),
                SteamMatchmaking.GetLobbyData(lobby, LobbyProtocol.HostKey), owner.m_SteamID))
            {
                SteamMatchmaking.LeaveLobby(lobby);
                SetStatus("Check host, version and mods / Проверьте хоста, версию игры и набор модов");
                return;
            }

            LeaveCurrent();
            current = lobby;
            currentOwner = owner;
            nextReconnect = Time.realtimeSinceStartup + 4f;
            Transport.Connect(owner);
            SetStatus("Joined lobby / Вы в лобби");
        }

        private void OnInvite(GameLobbyJoinRequested_t request)
        {
            Join(request.m_steamIDLobby);
        }

        private void OnMembershipChanged(LobbyChatUpdate_t change)
        {
            if (change.m_ulSteamIDLobby != current.m_SteamID) return;
            var state = (EChatMemberStateChange)change.m_rgfChatMemberStateChange;
            var departures = EChatMemberStateChange.k_EChatMemberStateChangeLeft
                | EChatMemberStateChange.k_EChatMemberStateChangeDisconnected
                | EChatMemberStateChange.k_EChatMemberStateChangeKicked
                | EChatMemberStateChange.k_EChatMemberStateChangeBanned;
            if ((state & departures) == 0) return;
            Transport.RemovePeer(change.m_ulSteamIDUserChanged);
            if (change.m_ulSteamIDUserChanged != currentOwner.m_SteamID
                && change.m_ulSteamIDUserChanged != SteamUser.GetSteamID().m_SteamID) return;
            LeaveCurrent();
            SetStatus("Lobby closed / Лобби закрыто");
        }

        private void SetStatus(string value)
        {
            Status = value;
            Debug.Log("[SRMP] " + value);
        }

        public void Dispose()
        {
            invitation.Dispose();
            membership.Dispose();
            creation.Dispose();
            entry.Dispose();
            LeaveCurrent();
            Transport.Dispose();
        }
    }
}
