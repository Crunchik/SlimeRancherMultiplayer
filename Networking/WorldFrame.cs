using System;
using System.IO;

namespace SlimeRancherMultiplayer
{
    internal enum WorldMessage : byte { Offer = 2, Stop = 3, Pose = 4, Clock = 6, Pull = 7, Ready = 9, Baseline = 10, Inventory = 11, Release = 12, Currency = 14, Refresh = 15, TutorialShot = 18, TutorialCorral = 19, LaunchHeld = 25, DropHeld = 21, AirBurst = 22, TakeLiquid = 23, WaterSpray = 26 }

    internal static class PoseFlags
    {
        internal const byte Vacuuming = 1;
        internal const byte Shooting = 2;
        internal const byte Grounded = 4;
        internal const byte Sprinting = 8;
        internal const byte Jetpack = 16;
        internal const byte All = 31;
    }

    internal struct WorldFrame
    {
        internal WorldMessage Kind;
        internal ulong Session;
        internal ulong Player;
        internal uint Sequence, Stamp;
        internal float X, Y, Z, Yaw, VX, VY, VZ;
        internal sbyte Pitch;
        internal byte Flags, Region;
        internal double WorldTime;
        internal long Actor;
        internal short Species;
        internal byte Count;
        internal static bool SamePose(WorldFrame a, WorldFrame b)
        {
            return a.Session==b.Session && a.Region==b.Region && a.Flags==b.Flags && a.Pitch==b.Pitch
                && Math.Abs(a.X-b.X)<.002f && Math.Abs(a.Y-b.Y)<.002f && Math.Abs(a.Z-b.Z)<.002f
                && Math.Abs(a.Yaw-b.Yaw)<.1f && Math.Abs(a.VX-b.VX)<.03f
                && Math.Abs(a.VY-b.VY)<.03f && Math.Abs(a.VZ-b.VZ)<.03f;
        }
        internal int Currency;
        internal short[] Plorts;
        internal float[] Prices, Previous;

        internal static byte[] Encode(WorldFrame frame)
        {
            using (var buffer = new MemoryStream(55))
            using (var writer = new BinaryWriter(buffer))
            {
                writer.Write((byte)frame.Kind);
                writer.Write(frame.Session);
                if (frame.Kind == WorldMessage.Pose)
                {
                    writer.Write(frame.Player);
                    writer.Write(frame.Sequence);
                    writer.Write(frame.X);
                    writer.Write(frame.Y);
                    writer.Write(frame.Z);
                    writer.Write(frame.Yaw);
                    writer.Write(frame.VX);
                    writer.Write(frame.VY);
                    writer.Write(frame.VZ);
                    writer.Write(frame.Pitch);
                    writer.Write(frame.Flags);
                    writer.Write(frame.Stamp);
                    writer.Write(frame.Region);
                    writer.Write((byte)0); // Reserved.
                }
                if (frame.Kind == WorldMessage.Clock) writer.Write(frame.WorldTime);
                if (frame.Kind == WorldMessage.Pull || frame.Kind == WorldMessage.DropHeld) writer.Write(frame.Actor);
                if (frame.Kind == WorldMessage.LaunchHeld)
                {
                    writer.Write(frame.Actor);
                    writer.Write(frame.X);
                    writer.Write(frame.Y);
                    writer.Write(frame.Z);
                }
                if (frame.Kind == WorldMessage.AirBurst)
                {
                    writer.Write(frame.X);
                    writer.Write(frame.Y);
                    writer.Write(frame.Z);
                }
                if (frame.Kind == WorldMessage.WaterSpray)
                {
                    writer.Write(frame.Species);
                    writer.Write(frame.X);
                    writer.Write(frame.Y);
                    writer.Write(frame.Z);
                    writer.Write(frame.VX);
                    writer.Write(frame.VY);
                    writer.Write(frame.VZ);
                }
                if (frame.Kind == WorldMessage.Currency)
                {
                    writer.Write(frame.Currency);
                    if (frame.Plorts != null)
                        for (int i=0;i<frame.Plorts.Length;i++)
                        {
                            writer.Write(frame.Plorts[i]);
                            writer.Write(frame.Prices[i]);
                            writer.Write(frame.Previous[i]);
                        }
                }
                if (frame.Kind == WorldMessage.TutorialShot || frame.Kind == WorldMessage.TakeLiquid) writer.Write(frame.Species);
                if (frame.Kind == WorldMessage.Inventory || frame.Kind == WorldMessage.Release)
                {
                    writer.Write(frame.Sequence);
                    writer.Write(frame.Species);
                    if (frame.Kind == WorldMessage.Inventory) { writer.Write(frame.Count); writer.Write(frame.Actor); }
                    else { writer.Write(frame.X); writer.Write(frame.Y); writer.Write(frame.Z); }
                }
                return buffer.ToArray();
            }
        }

        internal static bool TryDecode(byte[] bytes, out WorldFrame frame)
        {
            frame = new WorldFrame();
            if (bytes == null || bytes.Length < 9) return false;
            var kind = (WorldMessage)bytes[0];
            if (kind != WorldMessage.Offer && kind != WorldMessage.Stop && kind != WorldMessage.Pose
                && kind != WorldMessage.Clock && kind != WorldMessage.Pull && kind != WorldMessage.Ready
                && kind != WorldMessage.Baseline && kind != WorldMessage.Inventory && kind != WorldMessage.Release
                && kind != WorldMessage.Currency && kind != WorldMessage.Refresh
                && kind != WorldMessage.TutorialShot && kind != WorldMessage.TutorialCorral
                && kind != WorldMessage.LaunchHeld && kind != WorldMessage.DropHeld
                && kind != WorldMessage.AirBurst && kind != WorldMessage.TakeLiquid
                && kind != WorldMessage.WaterSpray) return false;
            int expected = kind == WorldMessage.Inventory ? 24
                : kind == WorldMessage.Release ? 27
                : kind == WorldMessage.LaunchHeld ? 29
                : kind == WorldMessage.AirBurst ? 21
                : kind == WorldMessage.WaterSpray ? 35
                : kind == WorldMessage.Pose ? 57
                : kind == WorldMessage.Currency ? 13
                : (kind == WorldMessage.TutorialShot || kind == WorldMessage.TakeLiquid) ? 11
                : (kind == WorldMessage.Clock || kind == WorldMessage.Pull || kind == WorldMessage.DropHeld) ? 17 : 9;
            if (kind == WorldMessage.Currency && bytes.Length > expected && bytes.Length <= 653 &&
                (bytes.Length-expected)%10 == 0) expected=bytes.Length;
            if (bytes.Length != expected) return false;
            using (var buffer = new MemoryStream(bytes, false))
            using (var reader = new BinaryReader(buffer))
            {
                frame.Kind = (WorldMessage)reader.ReadByte();
                frame.Session = reader.ReadUInt64();
                if (frame.Session == 0) return false;
                if (kind == WorldMessage.TutorialShot || kind == WorldMessage.TakeLiquid)
                {
                    frame.Species = reader.ReadInt16();
                    return frame.Species > 0;
                }
                if (kind == WorldMessage.Clock)
                {
                    frame.WorldTime = reader.ReadDouble();
                    return frame.WorldTime >= 0 && frame.WorldTime <= 86400d * 100000;
                }
                if (kind == WorldMessage.Pull || kind == WorldMessage.DropHeld)
                {
                    frame.Actor = reader.ReadInt64();
                    return frame.Actor >= 2;
                }
                if (kind == WorldMessage.LaunchHeld)
                {
                    frame.Actor = reader.ReadInt64();
                    frame.X = reader.ReadSingle();
                    frame.Y = reader.ReadSingle();
                    frame.Z = reader.ReadSingle();
                    float len = frame.X * frame.X + frame.Y * frame.Y + frame.Z * frame.Z;
                    return frame.Actor >= 2 && len > 0.98f && len < 1.02f;
                }
                if (kind == WorldMessage.AirBurst)
                {
                    frame.X = reader.ReadSingle();
                    frame.Y = reader.ReadSingle();
                    frame.Z = reader.ReadSingle();
                    return WithinBounds(frame.X, 20000) && WithinBounds(frame.Y, 20000) && WithinBounds(frame.Z, 20000);
                }
                if (kind == WorldMessage.WaterSpray)
                {
                    frame.Species = reader.ReadInt16();
                    frame.X = reader.ReadSingle();
                    frame.Y = reader.ReadSingle();
                    frame.Z = reader.ReadSingle();
                    frame.VX = reader.ReadSingle();
                    frame.VY = reader.ReadSingle();
                    frame.VZ = reader.ReadSingle();
                    return frame.Species > 0 && WithinBounds(frame.X, 20000) && WithinBounds(frame.Y, 20000) && WithinBounds(frame.Z, 20000)
                        && WithinBounds(frame.VX, 1000) && WithinBounds(frame.VY, 1000) && WithinBounds(frame.VZ, 1000);
                }
                if (kind == WorldMessage.Currency)
                {
                    frame.Currency = reader.ReadInt32();
                    if (frame.Currency < 0 || frame.Currency > 1000000000) return false;
                    int n=(expected-13)/10;
                    if(n==0) return true;
                    frame.Plorts=new short[n];
                    frame.Prices=new float[n];
                    frame.Previous=new float[n];
                    for(int i=0;i<n;i++)
                    {
                        frame.Plorts[i]=reader.ReadInt16();
                        float a=frame.Prices[i]=reader.ReadSingle();
                        float b=frame.Previous[i]=reader.ReadSingle();
                        if(frame.Plorts[i]<=0 || !(a>=0 && a<=1000000 && b>=-1 && b<=1000000)) return false;
                    }
                    return true;
                }
                if (kind == WorldMessage.Inventory || kind == WorldMessage.Release)
                {
                    frame.Sequence = reader.ReadUInt32();
                    frame.Species = reader.ReadInt16();
                    if (frame.Species <= 0) return false;
                    if (kind == WorldMessage.Inventory) { frame.Count = reader.ReadByte(); frame.Actor = reader.ReadInt64(); return frame.Count <= 100 && (frame.Actor==0 || frame.Actor>=2); }
                    frame.X = reader.ReadSingle(); frame.Y = reader.ReadSingle(); frame.Z = reader.ReadSingle();
                    float length = frame.X * frame.X + frame.Y * frame.Y + frame.Z * frame.Z;
                    return length > 0.98f && length < 1.02f;
                }
                if (kind != WorldMessage.Pose) return true;
                frame.Player = reader.ReadUInt64();
                frame.Sequence = reader.ReadUInt32();
                frame.X = reader.ReadSingle();
                frame.Y = reader.ReadSingle();
                frame.Z = reader.ReadSingle();
                frame.Yaw = reader.ReadSingle();
                frame.VX = reader.ReadSingle();
                frame.VY = reader.ReadSingle();
                frame.VZ = reader.ReadSingle();
                frame.Pitch = reader.ReadSByte();
                frame.Flags = reader.ReadByte();
                frame.Stamp = reader.ReadUInt32();
                frame.Region = reader.ReadByte();
                reader.ReadByte(); // Reserved.
                if(frame.Region>4)return false;
                return WithinBounds(frame.X, 20000) && WithinBounds(frame.Y, 20000) && WithinBounds(frame.Z, 20000)
                    && WithinBounds(frame.Yaw, 360)
                    && WithinBounds(frame.VX, 1000) && WithinBounds(frame.VY, 1000) && WithinBounds(frame.VZ, 1000)
                    && frame.Pitch >= -90 && frame.Pitch <= 90 && (frame.Flags & ~PoseFlags.All) == 0;
            }
        }

        internal static bool IsNewer(uint next, uint previous)
        {
            return unchecked((int)(next - previous)) > 0;
        }

        private static bool WithinBounds(float value, float maximum)
        {
            return value >= -maximum && value <= maximum;
        }
    }
}
