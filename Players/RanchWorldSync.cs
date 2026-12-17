using System;
using System.Collections.Generic;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed class RanchWorldSync
    {
        private static readonly System.Reflection.FieldInfo PodObject = AccessTools.Field(typeof(TreasurePodModel), "gameObj");
        private static readonly System.Reflection.FieldInfo SwitchObject = AccessTools.Field(typeof(MasterSwitchModel), "gameObj");
        private static readonly System.Reflection.FieldInfo SlotObject = AccessTools.Field(typeof(PuzzleSlotModel), "gameObj");
        private static readonly System.Reflection.FieldInfo OasisObject = AccessTools.Field(typeof(OasisModel), "gameObj");
        private static readonly System.Reflection.FieldInfo PlotModelField = AccessTools.Field(typeof(LandPlot), "model");
        private static readonly System.Reflection.FieldInfo DoorUiDoor = AccessTools.Field(typeof(AccessDoorUI), "door");
        private static readonly System.Reflection.FieldInfo PlotUiActivator = AccessTools.Field(typeof(LandPlotUI), "activator");
        private static readonly System.Reflection.FieldInfo DoorPurchaseField = AccessTools.Field(typeof(AccessDoor), "doorPurchase");

        private readonly Dictionary<string, byte> sentPods = new Dictionary<string, byte>();
        private readonly Dictionary<string, byte> sentSwitches = new Dictionary<string, byte>();
        private readonly Dictionary<string, byte> sentSlots = new Dictionary<string, byte>();
        private readonly Dictionary<string, byte> sentOases = new Dictionary<string, byte>();
        private readonly HashSet<int> sentPedia = new HashSet<int>();
        private readonly Dictionary<int, int> sentProgress = new Dictionary<int, int>();

        private readonly Dictionary<string, byte> pendingPods = new Dictionary<string, byte>();
        private readonly Dictionary<string, byte> pendingSwitches = new Dictionary<string, byte>();
        private readonly Dictionary<string, byte> pendingSlots = new Dictionary<string, byte>();
        private readonly Dictionary<string, byte> pendingOases = new Dictionary<string, byte>();
        private readonly List<string> applied = new List<string>();

        internal void Reset()
        {
            sentPods.Clear();
            sentSwitches.Clear();
            sentSlots.Clear();
            sentOases.Clear();
            sentPedia.Clear();
            sentProgress.Clear();
            pendingPods.Clear();
            pendingSwitches.Clear();
            pendingSlots.Clear();
            pendingOases.Clear();
            applied.Clear();
        }

        private static bool IsActive(System.Reflection.FieldInfo field, object model)
        {
            if (field == null || model == null) return false;
            var obj = field.GetValue(model) as GameObject;
            return obj != null && obj.activeInHierarchy;
        }

        internal void SendChanged(SceneContext scene, SteamPeerConnections transport, ulong session, bool refresh)
        {
            if (scene == null || scene.GameModel == null) return;
            foreach (var entry in scene.GameModel.AllPods())
            {
                if (entry.Value == null) continue;
                byte state = (byte)(entry.Value.state == TreasurePod.State.OPEN ? 1 : 0);
                byte prev;
                if (!refresh && sentPods.TryGetValue(entry.Key, out prev) && prev == state) continue;
                sentPods[entry.Key] = state;
                byte[] pkt = new WorldSyncFrame { Session = session, Action = WorldSyncAction.PodState, Location = entry.Key, State = state }.Encode();
                if (pkt != null) transport.SendWorldSync(pkt);
            }
            foreach (var entry in scene.GameModel.AllSwitches())
            {
                if (entry.Value == null) continue;
                byte state = (byte)(entry.Value.state == SwitchHandler.State.DOWN ? 1 : 0);
                byte prev;
                if (!refresh && sentSwitches.TryGetValue(entry.Key, out prev) && prev == state) continue;
                sentSwitches[entry.Key] = state;
                byte[] pkt = new WorldSyncFrame { Session = session, Action = WorldSyncAction.SwitchState, Location = entry.Key, State = state }.Encode();
                if (pkt != null) transport.SendWorldSync(pkt);
            }
            foreach (var entry in scene.GameModel.AllSlots())
            {
                if (entry.Value == null) continue;
                byte state = (byte)(entry.Value.filled ? 1 : 0);
                byte prev;
                if (!refresh && sentSlots.TryGetValue(entry.Key, out prev) && prev == state) continue;
                sentSlots[entry.Key] = state;
                byte[] pkt = new WorldSyncFrame { Session = session, Action = WorldSyncAction.PuzzleSlot, Location = entry.Key, State = state }.Encode();
                if (pkt != null) transport.SendWorldSync(pkt);
            }
            foreach (var entry in scene.GameModel.AllOases())
            {
                if (entry.Value == null) continue;
                byte state = (byte)(entry.Value.isLive ? 1 : 0);
                byte prev;
                if (!refresh && sentOases.TryGetValue(entry.Key, out prev) && prev == state) continue;
                sentOases[entry.Key] = state;
                byte[] pkt = new WorldSyncFrame { Session = session, Action = WorldSyncAction.OasisState, Location = entry.Key, State = state }.Encode();
                if (pkt != null) transport.SendWorldSync(pkt);
            }
            var pedia = scene.GameModel.GetPediaModel();
            if (pedia != null && pedia.unlocked != null)
            {
                foreach (var id in pedia.unlocked)
                {
                    int code = (int)id;
                    if (!refresh && sentPedia.Contains(code)) continue;
                    sentPedia.Add(code);
                    byte[] pkt = new WorldSyncFrame { Session = session, Action = WorldSyncAction.PediaUnlock, Value = code }.Encode();
                    if (pkt != null) transport.SendWorldSync(pkt);
                }
            }
            var progress = scene.GameModel.GetProgressModel();
            if (progress != null && progress.progressDict != null)
            {
                foreach (var entry in progress.progressDict)
                {
                    int key = (int)entry.Key;
                    int val = entry.Value;
                    int prev;
                    if (!refresh && sentProgress.TryGetValue(key, out prev) && prev == val) continue;
                    sentProgress[key] = val;
                    byte[] pkt = new WorldSyncFrame { Session = session, Action = WorldSyncAction.ProgressSet, Value = key, Extra = val }.Encode();
                    if (pkt != null) transport.SendWorldSync(pkt);
                }
            }
        }

        internal void SendAllTo(SceneContext scene, SteamPeerConnections transport, ulong steamId, ulong session)
        {
            if (scene == null || scene.GameModel == null) return;
            foreach (var entry in scene.GameModel.AllPods())
            {
                if (entry.Value == null || entry.Value.state != TreasurePod.State.OPEN) continue;
                byte[] pkt = new WorldSyncFrame { Session = session, Action = WorldSyncAction.PodState, Location = entry.Key, State = 1 }.Encode();
                if (pkt != null) transport.SendWorldSyncTo(steamId, pkt);
            }
            foreach (var entry in scene.GameModel.AllSwitches())
            {
                if (entry.Value == null) continue;
                byte state = (byte)(entry.Value.state == SwitchHandler.State.DOWN ? 1 : 0);
                byte[] pkt = new WorldSyncFrame { Session = session, Action = WorldSyncAction.SwitchState, Location = entry.Key, State = state }.Encode();
                if (pkt != null) transport.SendWorldSyncTo(steamId, pkt);
            }
            foreach (var entry in scene.GameModel.AllSlots())
            {
                if (entry.Value == null || !entry.Value.filled) continue;
                byte[] pkt = new WorldSyncFrame { Session = session, Action = WorldSyncAction.PuzzleSlot, Location = entry.Key, State = 1 }.Encode();
                if (pkt != null) transport.SendWorldSyncTo(steamId, pkt);
            }
            foreach (var entry in scene.GameModel.AllOases())
            {
                if (entry.Value == null || !entry.Value.isLive) continue;
                byte[] pkt = new WorldSyncFrame { Session = session, Action = WorldSyncAction.OasisState, Location = entry.Key, State = 1 }.Encode();
                if (pkt != null) transport.SendWorldSyncTo(steamId, pkt);
            }
            var pedia = scene.GameModel.GetPediaModel();
            if (pedia != null && pedia.unlocked != null)
            {
                foreach (var id in pedia.unlocked)
                {
                    byte[] pkt = new WorldSyncFrame { Session = session, Action = WorldSyncAction.PediaUnlock, Value = (int)id }.Encode();
                    if (pkt != null) transport.SendWorldSyncTo(steamId, pkt);
                }
            }
            var progress = scene.GameModel.GetProgressModel();
            if (progress != null && progress.progressDict != null)
            {
                foreach (var entry in progress.progressDict)
                {
                    byte[] pkt = new WorldSyncFrame { Session = session, Action = WorldSyncAction.ProgressSet, Value = (int)entry.Key, Extra = entry.Value }.Encode();
                    if (pkt != null) transport.SendWorldSyncTo(steamId, pkt);
                }
            }
        }

        internal void ReceiveHostState(SceneContext scene, WorldSyncFrame frame)
        {
            if (scene == null || scene.GameModel == null) return;
            switch (frame.Action)
            {
                case WorldSyncAction.PodState:
                    if (!ApplyPod(scene, frame.Location, frame.State)) pendingPods[frame.Location] = frame.State;
                    else pendingPods.Remove(frame.Location);
                    break;
                case WorldSyncAction.SwitchState:
                    if (!ApplySwitch(scene, frame.Location, frame.State)) pendingSwitches[frame.Location] = frame.State;
                    else pendingSwitches.Remove(frame.Location);
                    break;
                case WorldSyncAction.PuzzleSlot:
                    if (!ApplySlot(scene, frame.Location, frame.State)) pendingSlots[frame.Location] = frame.State;
                    else pendingSlots.Remove(frame.Location);
                    break;
                case WorldSyncAction.OasisState:
                    if (!ApplyOasis(scene, frame.Location, frame.State)) pendingOases[frame.Location] = frame.State;
                    else pendingOases.Remove(frame.Location);
                    break;
                case WorldSyncAction.PediaUnlock:
                    if (scene.PediaDirector != null && Enum.IsDefined(typeof(PediaDirector.Id), frame.Value))
                    {
                        var id = (PediaDirector.Id)frame.Value;
                        if (!scene.PediaDirector.IsUnlocked(id)) scene.PediaDirector.UnlockWithoutPopup(id);
                    }
                    break;
                case WorldSyncAction.ProgressSet:
                    if (scene.ProgressDirector != null && Enum.IsDefined(typeof(ProgressDirector.ProgressType), frame.Value))
                    {
                        var kind = (ProgressDirector.ProgressType)frame.Value;
                        if (scene.ProgressDirector.GetProgress(kind) < frame.Extra)
                            scene.ProgressDirector.SetProgress(kind, frame.Extra);
                    }
                    break;
            }
        }

        internal void FlushPending(SceneContext scene)
        {
            if (scene == null || scene.GameModel == null) return;
            FlushMap(pendingPods, (k, v) => ApplyPod(scene, k, v));
            FlushMap(pendingSwitches, (k, v) => ApplySwitch(scene, k, v));
            FlushMap(pendingSlots, (k, v) => ApplySlot(scene, k, v));
            FlushMap(pendingOases, (k, v) => ApplyOasis(scene, k, v));
        }

        private void FlushMap(Dictionary<string, byte> map, Func<string, byte, bool> apply)
        {
            if (map.Count == 0) return;
            applied.Clear();
            foreach (var entry in map)
                if (apply(entry.Key, entry.Value)) applied.Add(entry.Key);
            foreach (string key in applied) map.Remove(key);
        }

        private static bool ApplyPod(SceneContext scene, string id, byte state)
        {
            TreasurePodModel model;
            if (!scene.GameModel.AllPods().TryGetValue(id, out model) || model == null) return false;
            var desired = state == 1 ? TreasurePod.State.OPEN : TreasurePod.State.LOCKED;
            if (!IsActive(PodObject, model))
            {
                model.state = desired;
                return false;
            }
            if (model.state == desired) return true;
            model.state = desired;
            model.NotifyParticipants();
            return true;
        }

        private static bool ApplySwitch(SceneContext scene, string id, byte state)
        {
            MasterSwitchModel model;
            if (!scene.GameModel.AllSwitches().TryGetValue(id, out model) || model == null) return false;
            var desired = state == 1 ? SwitchHandler.State.DOWN : SwitchHandler.State.UP;
            if (!IsActive(SwitchObject, model))
            {
                model.state = desired;
                return false;
            }
            if (model.state == desired) return true;
            model.state = desired;
            model.NotifyParticipants();
            return true;
        }

        private static bool ApplySlot(SceneContext scene, string id, byte state)
        {
            PuzzleSlotModel model;
            if (!scene.GameModel.AllSlots().TryGetValue(id, out model) || model == null) return false;
            bool desired = state == 1;
            if (!IsActive(SlotObject, model))
            {
                model.filled = desired;
                return false;
            }
            if (model.filled == desired) return true;
            model.filled = desired;
            model.NotifyParticipants();
            return true;
        }

        private static bool ApplyOasis(SceneContext scene, string id, byte state)
        {
            OasisModel model;
            if (!scene.GameModel.AllOases().TryGetValue(id, out model) || model == null) return false;
            bool desired = state == 1;
            if (!IsActive(OasisObject, model))
            {
                model.isLive = desired;
                return false;
            }
            if (model.isLive == desired) return true;
            model.isLive = desired;
            model.NotifyParticipants();
            return true;
        }

        internal bool HandleGuestRequest(SceneContext scene, WorldSyncFrame frame)
        {
            if (scene == null || scene.GameModel == null || scene.PlayerState == null) return false;
            switch (frame.Action)
            {
                case WorldSyncAction.RequestDoorUnlock:
                {
                    AccessDoorModel doorModel;
                    if (!scene.GameModel.AllDoors().TryGetValue(frame.Location, out doorModel) || doorModel == null || doorModel.state == AccessDoor.State.OPEN)
                        return false;
                    var doorObj = AccessTools.Field(typeof(AccessDoorModel), "gameObj").GetValue(doorModel) as GameObject;
                    var door = doorObj == null ? null : doorObj.GetComponent<AccessDoor>();
                    if (door == null) return false;
                    var purchase = DoorPurchaseField == null ? null : DoorPurchaseField.GetValue(door);
                    if (purchase != null)
                    {
                        var costField = AccessTools.Field(purchase.GetType(), "cost");
                        int cost = costField == null ? 0 : (int)costField.GetValue(purchase);
                        if (cost > 0)
                        {
                            if (scene.PlayerState.GetCurrency() < cost) return false;
                            scene.PlayerState.SpendCurrency(cost);
                        }
                    }
                    else
                    {
                        if (scene.PlayerState.GetKeys() <= 0) return false;
                        scene.PlayerState.SpendKey();
                    }
                    door.CurrState = AccessDoor.State.OPEN;
                    return true;
                }
                case WorldSyncAction.RequestPodOpen:
                {
                    TreasurePodModel podModel;
                    if (!scene.GameModel.AllPods().TryGetValue(frame.Location, out podModel) || podModel == null || podModel.state == TreasurePod.State.OPEN)
                        return false;
                    var podObj = PodObject.GetValue(podModel) as GameObject;
                    var pod = podObj == null ? null : podObj.GetComponent<TreasurePod>();
                    if (pod == null) return false;
                    if (pod.needsUpgrade && !scene.PlayerState.HasUpgrade(pod.requiredUpgrade)) return false;
                    pod.Activate();
                    return podModel.state == TreasurePod.State.OPEN;
                }
                case WorldSyncAction.RequestSwitchToggle:
                {
                    MasterSwitchModel swModel;
                    if (!scene.GameModel.AllSwitches().TryGetValue(frame.Location, out swModel) || swModel == null)
                        return false;
                    var swObj = SwitchObject.GetValue(swModel) as GameObject;
                    var sw = swObj == null ? null : swObj.GetComponent<WorldStateMasterSwitch>();
                    if (sw == null) return false;
                    sw.Activate();
                    return true;
                }
                case WorldSyncAction.RequestPlotBuy:
                {
                    LandPlotModel plot = scene.GameModel.GetLandPlotModel(frame.Location);
                    if (!RanchPlots.IsLoaded(plot) || plot.typeId != LandPlot.Id.EMPTY) return false;
                    var kind = (LandPlot.Id)frame.State;
                    if (kind <= LandPlot.Id.EMPTY || kind > LandPlot.Id.INCINERATOR) return false;
                    if (frame.Extra > scene.PlayerState.GetCurrency()) return false;
                    GameObject prefab = GameContext.Instance.LookupDirector.GetPlotPrefab(kind);
                    if (prefab == null) return false;
                    if (frame.Extra > 0) scene.PlayerState.SpendCurrency(frame.Extra);
                    plot.InstantiatePlot(prefab, expectingPush: true);
                    plot.Init();
                    plot.NotifyParticipants();
                    return true;
                }
                case WorldSyncAction.RequestPlotUpgrade:
                {
                    LandPlotModel plot = scene.GameModel.GetLandPlotModel(frame.Location);
                    if (!RanchPlots.IsLoaded(plot)) return false;
                    var upgrade = (LandPlot.Upgrade)frame.State;
                    if (upgrade <= LandPlot.Upgrade.NONE || upgrade > LandPlot.Upgrade.DELUXE_COOP || plot.upgrades.Contains(upgrade))
                        return false;
                    if (frame.Extra > scene.PlayerState.GetCurrency()) return false;
                    if (frame.Extra > 0) scene.PlayerState.SpendCurrency(frame.Extra);
                    plot.upgrades.Add(upgrade);
                    plot.NotifyParticipants();
                    return true;
                }
                case WorldSyncAction.RequestPlotClear:
                {
                    LandPlotModel plot = scene.GameModel.GetLandPlotModel(frame.Location);
                    if (!RanchPlots.IsLoaded(plot) || plot.typeId == LandPlot.Id.EMPTY) return false;
                    GameObject prefab = GameContext.Instance.LookupDirector.GetPlotPrefab(LandPlot.Id.EMPTY);
                    if (prefab == null) return false;
                    plot.InstantiatePlot(prefab, expectingPush: true);
                    plot.Init();
                    plot.NotifyParticipants();
                    return true;
                }
            }
            return false;
        }

        internal static string FindPlotKey(SceneContext scene, LandPlot plot)
        {
            if (scene == null || scene.GameModel == null || plot == null || PlotModelField == null) return null;
            var model = PlotModelField.GetValue(plot) as LandPlotModel;
            if (model == null) return null;
            foreach (var entry in scene.GameModel.AllLandPlots())
                if (entry.Value == model) return entry.Key;
            return null;
        }

        internal static AccessDoor GetDoor(AccessDoorUI ui)
        {
            return ui == null || DoorUiDoor == null ? null : DoorUiDoor.GetValue(ui) as AccessDoor;
        }

        internal static LandPlot GetPlot(LandPlotUI ui)
        {
            return ui == null || PlotUiActivator == null ? null : PlotUiActivator.GetValue(ui) as LandPlot;
        }
    }
}
