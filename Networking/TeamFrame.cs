using System.IO;

namespace SlimeRancherMultiplayer
{
    internal enum TeamAction : byte { Purchase=1, Earned=2, State=3 }

    // Only the host sends State. Requests never include prices, balances or inventory.
    internal struct TeamFrame
    {
        internal const byte Kind=16;
        internal TeamAction Action;
        internal ulong Session, Awards;
        internal uint Owned, Available;
        internal byte Item;
        internal int Balance;
        internal const int AwardCount=57;
        internal const uint UpgradeMask=(1u<<23)-1;

        internal static int Index(int value)
        {
            if(value>=0 && value<=18)return value;
            return value>=100 && value<=103 ? value-81 : -1;
        }
        internal static int Id(int index){return index<19?index:index+81;}
        internal byte[] Encode()
        {
            using(var buf=new MemoryStream())
            using(var w=new BinaryWriter(buf))
            {
                w.Write(Kind); w.Write((byte)Action); w.Write(Session);
                if(Action==TeamAction.State){w.Write(Owned);w.Write(Available);w.Write(Awards);w.Write(Balance);}
                else w.Write(Item);
                return buf.ToArray();
            }
        }
        internal static bool TryDecode(byte[] bytes,bool receivingAtHost,out TeamFrame f)
        {
            f=new TeamFrame();
            if(bytes==null || bytes.Length!=(receivingAtHost?11:30) || bytes[0]!=Kind)return false;
            using(var r=new BinaryReader(new MemoryStream(bytes,false)))
            {
                r.ReadByte();
                f.Action=(TeamAction)r.ReadByte(); f.Session=r.ReadUInt64();
                if(f.Session==0)return false;
                if(receivingAtHost)
                {
                    f.Item=r.ReadByte();
                    return (f.Action==TeamAction.Purchase && Index(f.Item)>=0) ||
                        (f.Action==TeamAction.Earned && f.Item<AwardCount);
                }
                if(f.Action!=TeamAction.State)return false;
                f.Owned=r.ReadUInt32();f.Available=r.ReadUInt32();f.Awards=r.ReadUInt64();f.Balance=r.ReadInt32();
                return ((f.Owned|f.Available)&~UpgradeMask)==0 && (f.Owned&f.Available)==0 &&
                    (f.Awards>>AwardCount)==0 && f.Balance>=0 && f.Balance<=1000000000;
            }
        }
    }
}
