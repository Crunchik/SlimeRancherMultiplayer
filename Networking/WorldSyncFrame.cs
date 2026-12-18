using System;
using System.IO;
using System.Text;

namespace SlimeRancherMultiplayer
{
    internal enum WorldSyncAction : byte
    {
        PodState = 1,
        SwitchState = 2,
        PuzzleSlot = 3,
        OasisState = 4,
        PediaUnlock = 5,
        ProgressSet = 6,
        PlotSlot = 7,
        DupeSetting = 8,
        GadgetSite = 9,
        PlotFeederSpeed = 17,
        RequestDoorUnlock = 10,
        RequestPodOpen = 11,
        RequestSwitchToggle = 12,
        RequestPlotBuy = 13,
        RequestPlotUpgrade = 14,
        RequestPlotClear = 15,
        RequestPlotTake = 16,
        RequestMapUnlock = 18,
        RequestFeederSpeed = 19,
        StoryMail = 20
    }

    internal struct WorldSyncFrame
    {
        internal const byte Kind = 24;
        private const int MaxLocation = 96;

        internal ulong Session;
        internal WorldSyncAction Action;
        internal byte State;
        internal int Value;
        internal int Extra;
        internal string Location;

        internal static bool IsClientRequest(WorldSyncAction action)
        {
            return (action >= WorldSyncAction.RequestDoorUnlock && action <= WorldSyncAction.RequestPlotTake)
                || action == WorldSyncAction.RequestMapUnlock
                || action == WorldSyncAction.RequestFeederSpeed;
        }

        internal static bool IsHostState(WorldSyncAction action)
        {
            return (action >= WorldSyncAction.PodState && action <= WorldSyncAction.GadgetSite)
                || action == WorldSyncAction.PlotFeederSpeed
                || action == WorldSyncAction.StoryMail;
        }

        internal static bool IsStoryMail(string key)
        {
            if (key == "hobson_1" || key == "casey_10" || key == "casey_11") return true;
            return key != null && key.Length == 7 && key.StartsWith("casey_", StringComparison.Ordinal)
                && key[6] >= '1' && key[6] <= '9';
        }

        internal byte[] Encode()
        {
            if (Session == 0 || (!IsHostState(Action) && !IsClientRequest(Action))) return null;
            string loc = Location ?? "";
            byte[] text = Encoding.UTF8.GetBytes(loc);
            if (text.Length > MaxLocation) return null;
            for (int i = 0; i < text.Length; i++)
                if (text[i] < 32 || text[i] == 127) return null;
            using (var buffer = new MemoryStream(20 + text.Length))
            using (var writer = new BinaryWriter(buffer))
            {
                writer.Write(Kind);
                writer.Write(Session);
                writer.Write((byte)Action);
                writer.Write(State);
                writer.Write(Value);
                writer.Write(Extra);
                writer.Write((byte)text.Length);
                if (text.Length > 0) writer.Write(text);
                return buffer.ToArray();
            }
        }

        internal static bool TryDecode(byte[] bytes, bool fromClient, out WorldSyncFrame frame)
        {
            frame = new WorldSyncFrame();
            if (bytes == null || bytes.Length < 20 || bytes[0] != Kind) return false;
            using (var reader = new BinaryReader(new MemoryStream(bytes, false)))
            {
                reader.ReadByte();
                frame.Session = reader.ReadUInt64();
                frame.Action = (WorldSyncAction)reader.ReadByte();
                frame.State = reader.ReadByte();
                frame.Value = reader.ReadInt32();
                frame.Extra = reader.ReadInt32();
                int len = reader.ReadByte();
                if (frame.Session == 0 || len > MaxLocation || bytes.Length != 20 + len) return false;
                if (fromClient ? !IsClientRequest(frame.Action) : !IsHostState(frame.Action)) return false;
                byte[] text = len > 0 ? reader.ReadBytes(len) : new byte[0];
                for (int i = 0; i < text.Length; i++)
                    if (text[i] < 32 || text[i] == 127) return false;
                frame.Location = len > 0 ? Encoding.UTF8.GetString(text) : "";
                if (frame.Action == WorldSyncAction.StoryMail)
                    return IsStoryMail(frame.Location) && frame.State == 0 && frame.Value == 0 && frame.Extra == 0;
                if (frame.Action != WorldSyncAction.PediaUnlock && frame.Action != WorldSyncAction.ProgressSet &&
                    frame.Action != WorldSyncAction.DupeSetting && frame.Action != WorldSyncAction.RequestMapUnlock &&
                    frame.Location.Length == 0)
                    return false;
                if ((frame.Action == WorldSyncAction.PodState || frame.Action == WorldSyncAction.SwitchState ||
                     frame.Action == WorldSyncAction.PuzzleSlot || frame.Action == WorldSyncAction.OasisState ||
                     frame.Action == WorldSyncAction.DupeSetting) && frame.State > 1)
                    return false;
                if (frame.Action == WorldSyncAction.PlotFeederSpeed && frame.State > 2)
                    return false;
                if (frame.Action == WorldSyncAction.RequestMapUnlock && (frame.Value < 0 || frame.Value > 14 || frame.Value == 6))
                    return false;
                if (frame.Action == WorldSyncAction.PlotSlot && (frame.Extra < 0 || frame.Extra > 1000))
                    return false;
                if (frame.Action == WorldSyncAction.RequestPlotBuy && (frame.State < 1 || frame.State > 7 || frame.Extra < 0 || frame.Extra > 1000000))
                    return false;
                if (frame.Action == WorldSyncAction.RequestPlotUpgrade && (frame.State < 1 || frame.State > 17 || frame.Extra < 0 || frame.Extra > 1000000))
                    return false;
                return true;
            }
        }
    }
}
