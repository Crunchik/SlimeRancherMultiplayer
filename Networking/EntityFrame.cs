using System;
using System.IO;

namespace SlimeRancherMultiplayer
{
    internal struct EntityState
    {
        internal long Id;
        internal short Species;
        internal byte Expression, ContactDamage;
        internal byte[] RigPose;
        internal bool PullBlocked;
        internal float X, Y, Z, Yaw, Pitch, Roll, VX, VY, VZ;
    }

    internal sealed class EntityFrame
    {
        internal const byte Kind = 5;
        internal const int BatchSize = 12;
        internal const int MaxParts = 16;
        internal const int RigsPerPacket = 6;

        // A short packet can leave up to six slots unused. Reserve that space
        // before capture so even the densest snapshot fits the four-bit part index.
        internal static int RigBudget(int actorCount)
        {
            int spare = Math.Max(0, Capacity - actorCount);
            return RigsPerPacket * (1 + Math.Min(2, spare / (BatchSize - RigsPerPacket)));
        }

        internal static int Split(EntityState[] records, int count, int[] offsets)
        {
            int parts = 1;
            int rigs = 0;
            offsets[0] = 0;
            for (int i = 0; i < count; i++)
            {
                bool hasRig = records[i].RigPose != null;
                if (i - offsets[parts - 1] == BatchSize || (hasRig && rigs == RigsPerPacket))
                {
                    offsets[parts++] = i;
                    rigs = 0;
                }
                if (hasRig) rigs++;
            }
            offsets[parts] = count;
            return parts;
        }
        internal const int Capacity = BatchSize * MaxParts;
        private const int HeaderSize = 20;
        private const int RecordSize = 32;
        internal const int RigBoneCount = 12;
        internal const int RigPoseSize = 3 + RigBoneCount * 9;
        internal const int MaximumSize = HeaderSize + BatchSize * (RecordSize + RigPoseSize);
        private static sbyte Speed(float v) { return (sbyte)Math.Round(Math.Max(-127, Math.Min(127, v * 4))); }

        internal ulong Session;
        internal uint Sequence, Stamp;
        internal int Part, Parts;
        internal byte Region;
        internal bool Reliable, Delta;
        internal EntityState[] Records;

        internal static byte[] Encode(ulong session, uint sequence, int part, int parts, EntityState[] records, int first, int count, uint stamp = 0, bool reliable = false, byte region=0, bool delta=false)
        {
            using (var buffer = new MemoryStream(HeaderSize + count * RecordSize))
            using (var writer = new BinaryWriter(buffer))
            {
                writer.Write(Kind);
                writer.Write(session);
                writer.Write(sequence);
                writer.Write(stamp);
                // Low nibble is the chunk index (0..15). High nibble identifies the world.
                writer.Write((byte)(part | (region<<4)));
                writer.Write((byte)(parts | (delta ? 64 : 0) | (reliable ? 128 : 0)));
                writer.Write((byte)count);
                for (int i = first; i < first + count; i++)
                {
                    EntityState entry = records[i];
                    writer.Write(entry.Id);
                    writer.Write(entry.Species);
                    writer.Write(entry.X);
                    writer.Write(entry.Y);
                    writer.Write(entry.Z);
                    writer.Write((ushort)Math.Round(((entry.Yaw+360f)%360f)*65535.0/360.0));
                    writer.Write((byte)(entry.Expression | (entry.PullBlocked ? 128 : 0)));
                    writer.Write(entry.ContactDamage);
                    writer.Write((byte)(entry.Pitch * 255 / 360));
                    writer.Write((byte)(entry.Roll * 255 / 360));
                    writer.Write(Speed(entry.VX));
                    writer.Write(Speed(entry.VY));
                    writer.Write(Speed(entry.VZ));
                    bool hasRig = entry.RigPose != null && entry.RigPose.Length == RigPoseSize;
                    writer.Write(hasRig);
                    if (hasRig) writer.Write(entry.RigPose);
                }
                return buffer.ToArray();
            }
        }

        internal static bool TryDecode(byte[] bytes, out EntityFrame frame)
        {
            frame = null;
            if (bytes == null || bytes.Length < HeaderSize || bytes[0] != Kind) return false;
            using (var reader = new BinaryReader(new MemoryStream(bytes, false)))
            {
                reader.ReadByte();
                ulong session = reader.ReadUInt64();
                uint sequence = reader.ReadUInt32(), stamp = reader.ReadUInt32();
                int part = reader.ReadByte(), parts = reader.ReadByte(), count = reader.ReadByte();
                byte region=(byte)(part>>4);
                part &= 15;
                if(region>4)return false;
                bool reliable = (parts & 128) != 0;
                bool delta = (parts & 64) != 0;
                if (delta && (reliable || count == 0)) return false;
                parts &= 63;
                if (session == 0 || parts < 1 || parts > MaxParts || part >= parts || count > BatchSize
                    || bytes.Length < HeaderSize + count * RecordSize || bytes.Length > MaximumSize) return false;
                int rigs = 0;
                var records = new EntityState[count];
                for (int i = 0; i < count; i++)
                {
                    if (reader.BaseStream.Position + RecordSize > reader.BaseStream.Length) return false;
                    var state = new EntityState { Id = reader.ReadInt64(), Species = reader.ReadInt16(),
                        X = reader.ReadSingle(), Y = reader.ReadSingle(), Z = reader.ReadSingle(), Yaw = reader.ReadUInt16()*(360f/65535), Expression=reader.ReadByte(),
                        ContactDamage=reader.ReadByte(), Pitch = reader.ReadByte() * (360f / 255), Roll = reader.ReadByte() * (360f / 255),
                        VX = reader.ReadSByte() / 4f, VY = reader.ReadSByte() / 4f, VZ = reader.ReadSByte() / 4f };
                    byte rig = reader.ReadByte();
                    if (rig > 1 || (rig == 1 && reader.BaseStream.Position + RigPoseSize > reader.BaseStream.Length)) return false;
                    if (rig == 1)
                    {
                        rigs++;
                        state.RigPose = reader.ReadBytes(RigPoseSize);
                    }
                    state.PullBlocked=(state.Expression&128)!=0;
                    state.Expression&=127;
                    if (!IsValid(state)) return false;
                    records[i] = state;
                }
                if (part < parts - 1 && count != BatchSize && rigs != RigsPerPacket) return false;
                if (reader.BaseStream.Position != reader.BaseStream.Length) return false;
                frame = new EntityFrame { Session = session, Sequence = sequence, Stamp = stamp, Part = part, Parts = parts, Reliable = reliable, Delta = delta, Region=region, Records = records };
                return true;
            }
        }

        internal static bool IsValid(EntityState state)
        {
            return state.Id >= 2 && state.Expression<=20 && state.Species > 0 && Valid(state.X, 20000) && Valid(state.Y, 20000)
                && Valid(state.Z, 20000) && Valid(state.Yaw, 360) && Valid(state.Pitch, 360) && Valid(state.Roll, 360)
                && Valid(state.VX, 1000) && Valid(state.VY, 1000) && Valid(state.VZ, 1000);
        }

        private static bool Valid(float value, float limit) { return value >= -limit && value <= limit; }
    }

    internal sealed class EntityAssembly
    {
        private sealed class Pending
        {
            internal uint Sequence, Stamp;
            internal int Parts, Count;
            internal readonly EntityState[][] Slots = new EntityState[EntityFrame.MaxParts][];
        }

        private Pending latest, previous, older, repair;
        private uint applied;
        private bool hasApplied;

        internal EntityState[][] Accept(EntityFrame frame, out bool accepted)
        {
            accepted = false;
            if (hasApplied && !WorldFrame.IsNewer(frame.Sequence, applied)) return null;
            // Independent absolute movements never complete or displace a baseline.
            if (frame.Delta) { accepted = true; return null; }
            // The reliable stream can trail several incomplete movement frames.
            // Retain one independent assembly until it finishes or a fresher snapshot wins.
            if (frame.Reliable)
            {
                if (repair == null || WorldFrame.IsNewer(frame.Sequence, repair.Sequence))
                    repair = new Pending { Sequence = frame.Sequence, Stamp = frame.Stamp, Parts = frame.Parts };
            }
            else if (latest == null || WorldFrame.IsNewer(frame.Sequence, latest.Sequence))
            {
                older = previous;
                previous = latest;
                latest = new Pending { Sequence = frame.Sequence, Stamp = frame.Stamp, Parts = frame.Parts };
            }
            else if (frame.Sequence != latest.Sequence)
            {
                if (previous == null || WorldFrame.IsNewer(frame.Sequence, previous.Sequence))
                {
                    older = previous;
                    previous = new Pending { Sequence = frame.Sequence, Stamp = frame.Stamp, Parts = frame.Parts };
                }
                else if (frame.Sequence != previous.Sequence && (older == null || WorldFrame.IsNewer(frame.Sequence, older.Sequence)))
                    older = new Pending { Sequence = frame.Sequence, Stamp = frame.Stamp, Parts = frame.Parts };
            }
            Pending slot = frame.Reliable ? repair : latest.Sequence == frame.Sequence ? latest
                : previous != null && previous.Sequence == frame.Sequence ? previous
                : older;
            if (slot == null || slot.Sequence != frame.Sequence || slot.Stamp != frame.Stamp || slot.Parts != frame.Parts || slot.Slots[frame.Part] != null) return null;
            accepted = true;
            slot.Slots[frame.Part] = frame.Records;
            if (++slot.Count != slot.Parts) return null;
            applied = frame.Sequence;
            hasApplied = true;
            if (repair != null && !WorldFrame.IsNewer(repair.Sequence, applied)) repair=null;
            if (slot == latest) { previous = null; older = null; }
            else if (slot == previous) { older = null; }
            return slot.Slots;
        }
    }
}
