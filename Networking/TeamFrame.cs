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
        internal int Balance, Keys;
        internal ushort Maps;
        internal byte Weather, Fire, Ambiance;
        internal double WeatherUntil, FireAt, FireUntil, ColumnsUntil;
        internal float Seed;
        internal bool SameWorld(TeamFrame other)
        {
            return Keys==other.Keys && Maps==other.Maps && Weather==other.Weather && Fire==other.Fire
                && Ambiance==other.Ambiance && WeatherUntil==other.WeatherUntil && FireAt==other.FireAt
                && FireUntil==other.FireUntil && ColumnsUntil==other.ColumnsUntil && Seed==other.Seed;
        }
        private static double WireTime(double value)
        {
            // Inactive event timers in the game may use infinity as the deadline.
            return double.IsPositiveInfinity(value)?double.MaxValue:double.IsNegativeInfinity(value)?double.MinValue:value;
        }
        private static double Deadline(double value)
        {
            return value==double.MaxValue?double.PositiveInfinity:value==double.MinValue?double.NegativeInfinity:value;
        }
        private static bool ValidTime(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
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
                if(Action==TeamAction.State)
                {
                    w.Write(Owned);w.Write(Available);w.Write(Awards);w.Write(Balance);
                    w.Write(Keys);w.Write(Maps);w.Write(Weather);w.Write(Fire);w.Write(Ambiance);
                    w.Write(WireTime(WeatherUntil));w.Write(WireTime(FireAt));w.Write(WireTime(FireUntil));w.Write(WireTime(ColumnsUntil));w.Write(Seed);
                }
                else w.Write(Item);
                return buf.ToArray();
            }
        }
        internal static bool TryDecode(byte[] bytes,bool receivingAtHost,out TeamFrame f)
        {
            f=new TeamFrame();
            if(bytes==null || bytes.Length!=(receivingAtHost?11:75) || bytes[0]!=Kind)return false;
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
                f.Keys=r.ReadInt32();f.Maps=r.ReadUInt16();f.Weather=r.ReadByte();f.Fire=r.ReadByte();f.Ambiance=r.ReadByte();
                f.WeatherUntil=r.ReadDouble();f.FireAt=r.ReadDouble();f.FireUntil=r.ReadDouble();f.ColumnsUntil=r.ReadDouble();f.Seed=r.ReadSingle();
                if(f.Keys<0 || f.Keys>100000 || (f.Maps&0x8040)!=0 || f.Weather>1 || f.Fire>2 || f.Ambiance>2 ||
                    !ValidTime(f.WeatherUntil) || !ValidTime(f.FireAt) || !ValidTime(f.FireUntil) ||
                    !ValidTime(f.ColumnsUntil) || !ValidTime(f.Seed))return false;
                f.WeatherUntil=Deadline(f.WeatherUntil);f.FireAt=Deadline(f.FireAt);
                f.FireUntil=Deadline(f.FireUntil);f.ColumnsUntil=Deadline(f.ColumnsUntil);
                return ((f.Owned|f.Available)&~UpgradeMask)==0 && (f.Owned&f.Available)==0 &&
                    (f.Awards>>AwardCount)==0 && f.Balance>=0 && f.Balance<=1000000000;
            }
        }
    }
}
