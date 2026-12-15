using System.Collections.Generic;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed class RanchPlots
    {
        private static readonly System.Reflection.FieldInfo PlotObject = AccessTools.Field(typeof(LandPlotModel), "gameObj");
        private readonly Dictionary<string, ulong> sent = new Dictionary<string, ulong>();
        private readonly Dictionary<string, PlotFrame> pending = new Dictionary<string, PlotFrame>();
        private readonly List<string> applied = new List<string>();

        internal static bool IsLoaded(LandPlotModel plot)
        {
            if (plot == null) return false;
            var root = (GameObject)PlotObject.GetValue(plot);
            return root != null && root.activeInHierarchy;
        }

        internal void Reset()
        {
            sent.Clear();
            pending.Clear();
            applied.Clear();
        }

        internal void SendChanged(SceneContext scene, SteamPeerConnections transport, ulong session, bool forceAll)
        {
            foreach (var plot in scene.GameModel.AllLandPlots())
            {
                if (plot.Value.typeId < LandPlot.Id.EMPTY || plot.Value.typeId > LandPlot.Id.INCINERATOR) continue;
                byte type = (byte)plot.Value.typeId;
                byte crop = plot.Value.typeId == LandPlot.Id.GARDEN ? (byte)plot.Value.attachedId : (byte)0;
                uint upgrades = UpgradesOf(plot.Value);
                ulong stamp = Pack(type, crop, upgrades);
                ulong previous;
                if (!forceAll && sent.TryGetValue(plot.Key, out previous) && previous == stamp) continue;
                var frame = new PlotFrame { Session = session, Type = type, Crop = crop, Location = plot.Key, Upgrades = upgrades };
                byte[] packet = frame.Encode();
                if (packet == null) continue;
                sent[plot.Key] = stamp;
                transport.SendPlot(packet);
            }
        }

        internal void SendAllTo(SceneContext scene, SteamPeerConnections transport, ulong steamId, ulong session)
        {
            foreach (var plot in scene.GameModel.AllLandPlots())
            {
                if (plot.Value.typeId < LandPlot.Id.EMPTY || plot.Value.typeId > LandPlot.Id.INCINERATOR) continue;
                byte type = (byte)plot.Value.typeId;
                byte crop = plot.Value.typeId == LandPlot.Id.GARDEN ? (byte)plot.Value.attachedId : (byte)0;
                uint upgrades = UpgradesOf(plot.Value);
                // Do not suppress a simultaneous change for guests already in the world.
                var frame = new PlotFrame { Session = session, Type = type, Crop = crop, Location = plot.Key, Upgrades = upgrades };
                byte[] packet = frame.Encode();
                if (packet != null) transport.SendPlotTo(steamId, packet);
            }
        }

        internal bool Receive(SceneContext scene, PlotFrame frame)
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

        internal static bool Apply(SceneContext scene, PlotFrame frame)
        {
            LandPlotModel plot = scene.GameModel.GetLandPlotModel(frame.Location);
            // An inactive region defers plot Awake, including the garden's achievement director.
            if (!IsLoaded(plot)) return false;
            var kind = (LandPlot.Id)frame.Type;
            var crop = (SpawnResource.Id)frame.Crop;
            uint previous = UpgradesOf(plot);
            if (plot.typeId == kind && previous == frame.Upgrades && plot.attachedId == crop) return true;
            GameObject prefab = GameContext.Instance.LookupDirector.GetPlotPrefab(kind);
            if (prefab == null) return false;
            plot.InstantiatePlot(prefab, expectingPush: true);
            plot.Init();
            plot.attachedId = crop;
            for (int i = 1; i <= (int)LandPlot.Upgrade.DELUXE_COOP; i++)
                if ((frame.Upgrades & (1u << i)) != 0) plot.upgrades.Add((LandPlot.Upgrade)i);
            plot.NotifyParticipants();
            return plot.typeId == kind;
        }

        private static ulong Pack(byte type, byte crop, uint upgrades)
        {
            return ((ulong)type << 40) | ((ulong)crop << 32) | upgrades;
        }

        private static uint UpgradesOf(LandPlotModel plot)
        {
            uint mask = 0;
            foreach (LandPlot.Upgrade upgrade in plot.upgrades)
            {
                if (upgrade > LandPlot.Upgrade.NONE && upgrade <= LandPlot.Upgrade.DELUXE_COOP) mask |= 1u << (int)upgrade;
            }
            return mask;
        }
    }
}
