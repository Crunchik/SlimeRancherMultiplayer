using System.Collections.Generic;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed class RanchDoors
    {
        private static readonly System.Reflection.FieldInfo DoorObject = AccessTools.Field(typeof(AccessDoorModel), "gameObj");
        private readonly Dictionary<string, byte> sent = new Dictionary<string, byte>();
        private readonly Dictionary<string, DoorFrame> pending = new Dictionary<string, DoorFrame>();
        private readonly List<string> applied = new List<string>();

        internal static bool IsLoaded(AccessDoorModel door)
        {
            if (door == null) return false;
            var root = (GameObject)DoorObject.GetValue(door);
            return root != null && root.activeInHierarchy;
        }

        internal void Reset()
        {
            sent.Clear();
            pending.Clear();
            applied.Clear();
        }

        internal void SendChanged(SceneContext scene, SteamPeerConnections transport, ulong session)
        {
            foreach (var entry in scene.GameModel.AllDoors())
            {
                byte state = (byte)entry.Value.state;
                if (state > 2) continue;
                byte previous;
                if (sent.TryGetValue(entry.Key, out previous) && previous == state) continue;
                sent[entry.Key] = state;
                var frame = new DoorFrame { Session = session, State = state, Location = entry.Key };
                byte[] packet = frame.Encode();
                if (packet != null) transport.SendDoor(packet);
            }
        }

        internal void SendAllTo(SceneContext scene, SteamPeerConnections transport, ulong steamId, ulong session)
        {
            foreach (var entry in scene.GameModel.AllDoors())
            {
                byte state = (byte)entry.Value.state;
                if (state > 2) continue;
                sent[entry.Key] = state;
                if (state == (byte)AccessDoor.State.LOCKED) continue;
                var frame = new DoorFrame { Session = session, State = state, Location = entry.Key };
                byte[] packet = frame.Encode();
                if (packet != null) transport.SendDoorTo(steamId, packet);
            }
        }

        internal bool Receive(SceneContext scene, DoorFrame frame)
        {
            if (Apply(scene, frame))
            {
                pending.Remove(frame.Location);
                return true;
            }
            pending[frame.Location] = frame;
            return false;
        }

        internal void FlushPending(SceneContext scene)
        {
            if (pending.Count == 0) return;
            applied.Clear();
            foreach (var entry in pending)
                if (Apply(scene, entry.Value)) applied.Add(entry.Key);
            foreach (string key in applied) pending.Remove(key);
        }

        internal static bool Apply(SceneContext scene, DoorFrame frame)
        {
            AccessDoorModel model;
            if (!scene.GameModel.AllDoors().TryGetValue(frame.Location, out model) || model == null) return false;
            var desired = (AccessDoor.State)frame.State;
            if (!IsLoaded(model))
            {
                model.state = desired;
                return false;
            }
            if (model.state == desired) return true;
            model.state = desired;
            model.NotifyParticipants();
            return model.state == desired;
        }
    }
}
