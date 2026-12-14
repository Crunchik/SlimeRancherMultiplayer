using System;
using Steamworks;

namespace SlimeRancherMultiplayer
{
    internal sealed class SteamLoopbackProbe : IDisposable
    {
        private const string Expected = "Проверка P2P";
        private HSteamNetConnection sender = HSteamNetConnection.Invalid;
        private HSteamNetConnection receiver = HSteamNetConnection.Invalid;
        private readonly IntPtr[] messages = new IntPtr[1];
        private int stage;
        private readonly EntityAssembly assembly = new EntityAssembly();
        private readonly RanchLink link = new RanchLink();

        internal bool Start()
        {
            var first = new SteamNetworkingIdentity();
            var second = new SteamNetworkingIdentity();
            first.SetLocalHost();
            second.SetLocalHost();
            if (!SteamNetworkingSockets.CreateSocketPair(out sender, out receiver, false, ref first, ref second)) return false;
            return SteamMessages.Send(sender, ChatFrame.Encode(1, Expected))
                && SteamMessages.Send(sender, WorldFrame.Encode(new WorldFrame { Kind = WorldMessage.Offer, Session = 31 }))
                && SteamMessages.Send(receiver, WorldFrame.Encode(new WorldFrame { Kind = WorldMessage.Ready, Session = 31 }));
        }

        internal bool Poll(out bool valid)
        {
            valid = false;
            int count = SteamNetworkingSockets.ReceiveMessagesOnConnection(stage == 2 || stage == 7 || stage == 8 || stage==10 || stage==11 ? sender : receiver, messages, messages.Length);
            if (count < 0) return true;
            if (count == 0) return false;
            byte[] data = SteamMessages.ReadAndRelease(messages[0]);
            WorldFrame message;
            if (stage == 0)
            {
                ulong author;
                string text;
                if (!ChatFrame.TryDecode(data, out author, out text) || author != 1 || text != Expected) return true;
            }
            else if (stage == 1 || stage == 2)
            {
                if (!WorldFrame.TryDecode(data, out message) || message.Session != 31) return true;
                if (stage == 1)
                {
                    if (message.Kind != WorldMessage.Offer) return true;
                    link.Offer(message.Session, 0);
                }
                else
                {
                    if (message.Kind != WorldMessage.Ready) return true;
                    var entries = new EntityState[EntityFrame.BatchSize + 1];
                    for (int i = 0; i < entries.Length; i++)
                        entries[i] = new EntityState { Id = 42 + i, Species = 16 };
                    if (!SteamMessages.Send(sender, EntityFrame.Encode(31, 1, 0, 2, entries, 0, EntityFrame.BatchSize, 100, true))
                        || !SteamMessages.Send(sender, EntityFrame.Encode(31, 1, 1, 2, entries, EntityFrame.BatchSize, 1, 100, true))
                        || !SteamMessages.Send(sender, WorldFrame.Encode(new WorldFrame { Kind = WorldMessage.Baseline, Session = 31 }))
                        || !SteamMessages.Send(sender, WorldFrame.Encode(new WorldFrame
                            { Kind = WorldMessage.Inventory, Session=31, Species=3, Count=1, Sequence=1 }))) return true;
                }
            }
            else if (stage == 3 || stage == 4)
            {
                EntityFrame frame;
                if (!EntityFrame.TryDecode(data, out frame) || !frame.Reliable || frame.Session != 31 || frame.Part != stage - 3) return true;
                bool accepted;
                var snapshot = assembly.Accept(frame, out accepted);
                if (!accepted || link.IsSynchronized) return true;
                if (stage == 3 && snapshot != null) return true;
                if (stage == 4)
                {
                    if (snapshot == null || snapshot[0][0].Id != 42 || snapshot[1][0].Id != 54) return true;
                    link.SetSnapshot(0f);
                }
            }
            else if (stage == 5)
            {
                if (!WorldFrame.TryDecode(data, out message) || message.Session != 31
                    || message.Kind != WorldMessage.Baseline || link.IsSynchronized) return true;
                link.Acknowledge();
                if (!link.IsSynchronized) return true;
            }
            else if (stage == 6)
            {
                if (!WorldFrame.TryDecode(data,out message) || message.Kind!=WorldMessage.Inventory || message.Count!=1 || message.Species!=3) return true;
                if (!SteamMessages.Send(receiver,WorldFrame.Encode(new WorldFrame{Kind=WorldMessage.Release,Session=31,Species=3,Sequence=1,Z=1}))) return true;
            }
            else if (stage == 7)
            {
                if (!WorldFrame.TryDecode(data,out message) || message.Kind!=WorldMessage.Release || message.Species!=3 || message.Z!=1) return true;
                if (!link.RequestRefresh(2f) || !SteamMessages.Send(receiver,WorldFrame.Encode(
                    new WorldFrame {Kind=WorldMessage.Refresh, Session=31}))) return true;
            }
            else if (stage == 8)
            {
                if (!WorldFrame.TryDecode(data,out message) || message.Session!=31 || message.Kind!=WorldMessage.Refresh) return true;
                var entry=new[]{new EntityState{Id=54,Species=16}};
                if (!SteamMessages.Send(sender, EntityFrame.Encode(31, 2, 0, 1, entry, 0, 1, 2200, true))) return true;
            }
            else if(stage==9)
            {
                EntityFrame frame;
                bool accepted;
                if(!EntityFrame.TryDecode(data,out frame) || !frame.Reliable || frame.Session!=31 ||
                    assembly.Accept(frame,out accepted)==null || frame.Records[0].Id!=54) return true;
                link.SetSnapshot(2.2f);
                if(!SteamMessages.Send(receiver,new TeamFrame{Session=31,Action=TeamAction.Purchase,Item=6}.Encode()) ||
                    !SteamMessages.Send(receiver,new TeamFrame{Session=31,Action=TeamAction.Earned,Item=18}.Encode()))return true;
            }
            else if(stage==10 || stage==11)
            {
                TeamFrame team;
                if(!TeamFrame.TryDecode(data,true,out team) || team.Session!=31)return true;
                if(stage==10 && (team.Action!=TeamAction.Purchase || team.Item!=6))return true;
                if(stage==11 && (team.Action!=TeamAction.Earned || team.Item!=18 || !SteamMessages.Send(sender,
                    new TeamFrame{Session=31,Action=TeamAction.State,Owned=64,Awards=1ul<<18,Balance=200}.Encode())))return true;
            }
            else
            {
                TeamFrame result;
                if(!TeamFrame.TryDecode(data,false,out result) || result.Session!=31 || result.Owned!=64 || result.Awards!=(1ul<<18) || result.Balance!=200)return true;
                valid = link.CurrentOffer(2.3f) == 31 && link.IsSynchronized && !link.Refreshing(2.3f);
                return true;
            }
            stage++;
            return false;
        }

        public void Dispose()
        {
            if (sender != HSteamNetConnection.Invalid) SteamNetworkingSockets.CloseConnection(sender, 0, "Test complete", false);
            if (receiver != HSteamNetConnection.Invalid) SteamNetworkingSockets.CloseConnection(receiver, 0, "Test complete", false);
            sender = HSteamNetConnection.Invalid;
            receiver = HSteamNetConnection.Invalid;
        }
    }
}
