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
        private static readonly System.Reflection.FieldInfo SiloCatcherStorageField = AccessTools.Field(typeof(SiloCatcher), "storageSilo");
        private static readonly System.Reflection.FieldInfo SiloStorageModelField = AccessTools.Field(typeof(SiloStorage), "model");
        private static readonly System.Reflection.FieldInfo FeederModelField = AccessTools.Field(typeof(SlimeFeeder), "model");
        private static readonly System.Reflection.FieldInfo DoorUiDoor = AccessTools.Field(typeof(AccessDoorUI), "door");
        private static readonly System.Reflection.FieldInfo PlotUiActivator = AccessTools.Field(typeof(LandPlotUI), "activator");
        private static readonly System.Reflection.FieldInfo DoorPurchaseField = AccessTools.Field(typeof(AccessDoor), "doorPurchase");
        private static readonly System.Reflection.FieldInfo DoorLinkedField = AccessTools.Field(typeof(AccessDoor), "linkedDoors");
        private static readonly System.Reflection.FieldInfo GateDoorField = AccessTools.Field(typeof(SlimeGateActivator), "gateDoor");

        private readonly Dictionary<string, byte> sentPods = new Dictionary<string, byte>();
        private readonly Dictionary<string, byte> sentSwitches = new Dictionary<string, byte>();
        private readonly Dictionary<string, byte> sentSlots = new Dictionary<string, byte>();
        private readonly Dictionary<string, byte> sentOases = new Dictionary<string, byte>();
        private readonly HashSet<string> sentMail = new HashSet<string>();
        private readonly HashSet<int> sentPedia = new HashSet<int>();
        private readonly Dictionary<int, int> sentProgress = new Dictionary<int, int>();
        private readonly Dictionary<string, ulong> sentPlotSlots = new Dictionary<string, ulong>();
        private readonly Dictionary<string, byte> sentFeederSpeed = new Dictionary<string, byte>();
        private readonly Dictionary<string, int> sentGadgets = new Dictionary<string, int>();

        private readonly Dictionary<string, byte> pendingPods = new Dictionary<string, byte>();
        private readonly Dictionary<string, byte> pendingSwitches = new Dictionary<string, byte>();
        private readonly Dictionary<string, byte> pendingSlots = new Dictionary<string, byte>();
        private readonly Dictionary<string, byte> pendingOases = new Dictionary<string, byte>();
        private readonly Dictionary<string, WorldSyncFrame> pendingPlotSlots = new Dictionary<string, WorldSyncFrame>();
        private readonly Dictionary<string, byte> pendingFeederSpeed = new Dictionary<string, byte>();
        private readonly Dictionary<string, int> pendingGadgets = new Dictionary<string, int>();
        private readonly List<string> applied = new List<string>();

        internal void Reset()
        {
            sentPods.Clear();
            sentSwitches.Clear();
            sentSlots.Clear();
            sentOases.Clear();
            sentPedia.Clear();
            sentMail.Clear();
            sentProgress.Clear();
            sentPlotSlots.Clear();
            sentFeederSpeed.Clear();
            sentGadgets.Clear();
            pendingPods.Clear();
            pendingSwitches.Clear();
            pendingSlots.Clear();
            pendingOases.Clear();
            pendingPlotSlots.Clear();
            pendingFeederSpeed.Clear();
            pendingGadgets.Clear();
            applied.Clear();
        }

        private static bool IsActive(System.Reflection.FieldInfo field, object model)
        {
            if (field == null || model == null) return false;
            var obj = field.GetValue(model) as GameObject;
            return obj != null && obj.activeInHierarchy;
        }

        // A guest must read the final letter locally for MailUI to queue the credits.
        // Never copy the host's read flag or mark an existing letter unread again.
        internal void SendStoryMail(SceneContext scene, ulong session, bool refresh, bool unicast, Action<byte[]> send)
        {
            var mailbox = scene.GameModel.GetMailModel();
            if (mailbox == null || mailbox.allMail == null) return;
            foreach (var mail in mailbox.allMail)
            {
                if (!WorldSyncFrame.IsStoryMail(mail.key)) continue;
                if (!unicast && !refresh && sentMail.Contains(mail.key)) continue;
                var frame = new WorldSyncFrame { Session = session, Action = WorldSyncAction.StoryMail, Location = mail.key };
                send(frame.Encode());
                if (!unicast) sentMail.Add(mail.key);
            }
        }

        internal void SendChanged(SceneContext scene, SteamPeerConnections transport, ulong session, bool refresh)
        {
            if (scene == null || scene.GameModel == null) return;
            SendStoryMail(scene, session, refresh, false, transport.SendWorldSync);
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
            // Sync Plort Collectors, Silos, and Auto-Feeders (LandPlotModel.siloAmmo).
            foreach (var plot in scene.GameModel.AllLandPlots())
            {
                if (plot.Value == null || plot.Value.siloAmmo == null) continue;
                foreach (var storage in plot.Value.siloAmmo)
                {
                    int st = (int)storage.Key;
                    if (st < 0 || st > 15 || storage.Value == null || storage.Value.slots == null) continue;
                    var slots = storage.Value.slots;
                    int max = Mathf.Min(slots.Length, 16);
                    for (int i = 0; i < max; i++)
                    {
                        var slot = slots[i];
                        int id = slot == null ? 0 : (int)slot.id;
                        int count = slot == null ? 0 : Mathf.Clamp(slot.count, 0, 1000);
                        byte packed = (byte)((st << 4) | (i & 15));
                        string cacheKey = plot.Key + ":" + packed;
                        ulong stamp = ((ulong)(uint)id << 32) | (uint)count;
                        ulong prev;
                        if (!refresh && sentPlotSlots.TryGetValue(cacheKey, out prev) && prev == stamp) continue;
                        sentPlotSlots[cacheKey] = stamp;
                        byte[] pkt = new WorldSyncFrame
                        {
                            Session = session,
                            Action = WorldSyncAction.PlotSlot,
                            Location = plot.Key,
                            State = packed,
                            Value = id,
                            Extra = count
                        }.Encode();
                        if (pkt != null) transport.SendWorldSync(pkt);
                    }
                }
                if (plot.Value.upgrades != null && plot.Value.upgrades.Contains(LandPlot.Upgrade.FEEDER))
                {
                    byte spd = (byte)Mathf.Clamp((int)plot.Value.feederCycleSpeed, 0, 2);
                    byte prevSpd;
                    if (refresh || !sentFeederSpeed.TryGetValue(plot.Key, out prevSpd) || prevSpd != spd)
                    {
                        sentFeederSpeed[plot.Key] = spd;
                        byte[] pkt = new WorldSyncFrame { Session = session, Action = WorldSyncAction.PlotFeederSpeed, Location = plot.Key, State = spd }.Encode();
                        if (pkt != null) transport.SendWorldSync(pkt);
                    }
                }
            }
            // Sync placed Slime Science Gadgets (Teleporters, Extractors, Warp Depots, Hydro Turrets, etc.).
            foreach (var entry in scene.GameModel.AllGadgetSites())
            {
                if (entry.Value == null) continue;
                int gid = entry.Value.attached == null ? 0 : (int)entry.Value.attached.ident;
                int prev;
                if (!refresh && sentGadgets.TryGetValue(entry.Key, out prev) && prev == gid) continue;
                sentGadgets[entry.Key] = gid;
                byte[] pkt = new WorldSyncFrame { Session = session, Action = WorldSyncAction.GadgetSite, Location = entry.Key, Value = gid }.Encode();
                if (pkt != null) transport.SendWorldSync(pkt);
            }
        }

        internal void SendAllTo(SceneContext scene, SteamPeerConnections transport, ulong steamId, ulong session)
        {
            if (scene == null || scene.GameModel == null) return;
            SendStoryMail(scene, session, true, true, packet => transport.SendWorldSyncTo(steamId, packet));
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
            byte[] dupePkt = new WorldSyncFrame { Session = session, Action = WorldSyncAction.DupeSetting, State = (byte)(RanchSession.AllowDupe ? 1 : 0) }.Encode();
            if (dupePkt != null) transport.SendWorldSyncTo(steamId, dupePkt);
            foreach (var plot in scene.GameModel.AllLandPlots())
            {
                if (plot.Value == null || plot.Value.siloAmmo == null) continue;
                foreach (var storage in plot.Value.siloAmmo)
                {
                    int st = (int)storage.Key;
                    if (st < 0 || st > 15 || storage.Value == null || storage.Value.slots == null) continue;
                    var slots = storage.Value.slots;
                    int max = Mathf.Min(slots.Length, 16);
                    for (int i = 0; i < max; i++)
                    {
                        var slot = slots[i];
                        if (slot == null || slot.count <= 0) continue;
                        byte packed = (byte)((st << 4) | (i & 15));
                        byte[] pkt = new WorldSyncFrame
                        {
                            Session = session,
                            Action = WorldSyncAction.PlotSlot,
                            Location = plot.Key,
                            State = packed,
                            Value = (int)slot.id,
                            Extra = Mathf.Clamp(slot.count, 0, 1000)
                        }.Encode();
                        if (pkt != null) transport.SendWorldSyncTo(steamId, pkt);
                    }
                }
                if (plot.Value.upgrades != null && plot.Value.upgrades.Contains(LandPlot.Upgrade.FEEDER))
                {
                    byte spd = (byte)Mathf.Clamp((int)plot.Value.feederCycleSpeed, 0, 2);
                    byte[] pkt = new WorldSyncFrame { Session = session, Action = WorldSyncAction.PlotFeederSpeed, Location = plot.Key, State = spd }.Encode();
                    if (pkt != null) transport.SendWorldSyncTo(steamId, pkt);
                }
            }
            foreach (var entry in scene.GameModel.AllGadgetSites())
            {
                if (entry.Value == null || entry.Value.attached == null) continue;
                byte[] pkt = new WorldSyncFrame { Session = session, Action = WorldSyncAction.GadgetSite, Location = entry.Key, Value = (int)entry.Value.attached.ident }.Encode();
                if (pkt != null) transport.SendWorldSyncTo(steamId, pkt);
            }
        }

        internal void ReceiveHostState(SceneContext scene, WorldSyncFrame frame)
        {
            if (scene == null || scene.GameModel == null) return;
            switch (frame.Action)
            {
                case WorldSyncAction.StoryMail:
                    if (scene.MailDirector != null && WorldSyncFrame.IsStoryMail(frame.Location))
                        scene.MailDirector.SendMailIfExists(MailDirector.Type.PERSONAL, frame.Location);
                    break;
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
                case WorldSyncAction.PlotSlot:
                {
                    string key = frame.Location + ":" + frame.State;
                    if (!ApplyPlotSlot(scene, frame)) pendingPlotSlots[key] = frame;
                    else pendingPlotSlots.Remove(key);
                    break;
                }
                case WorldSyncAction.DupeSetting:
                    RanchSession.ApplyRemoteDupeSetting(frame.State == 1);
                    break;
                case WorldSyncAction.PlotFeederSpeed:
                    if (!ApplyFeederSpeed(scene, frame.Location, frame.State)) pendingFeederSpeed[frame.Location] = frame.State;
                    else pendingFeederSpeed.Remove(frame.Location);
                    break;
                case WorldSyncAction.GadgetSite:
                    if (!ApplyGadgetSite(scene, frame.Location, frame.Value)) pendingGadgets[frame.Location] = frame.Value;
                    else pendingGadgets.Remove(frame.Location);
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
            FlushMap(pendingFeederSpeed, (k, v) => ApplyFeederSpeed(scene, k, v));
            if (pendingPlotSlots.Count > 0)
            {
                applied.Clear();
                foreach (var entry in pendingPlotSlots)
                    if (ApplyPlotSlot(scene, entry.Value)) applied.Add(entry.Key);
                foreach (string key in applied) pendingPlotSlots.Remove(key);
            }
            if (pendingGadgets.Count > 0)
            {
                applied.Clear();
                foreach (var entry in pendingGadgets)
                    if (ApplyGadgetSite(scene, entry.Key, entry.Value)) applied.Add(entry.Key);
                foreach (string key in applied) pendingGadgets.Remove(key);
            }
        }

        private static bool ApplyFeederSpeed(SceneContext scene, string location, byte speed)
        {
            LandPlotModel plot = scene.GameModel.GetLandPlotModel(location);
            if (!RanchPlots.IsLoaded(plot)) return false;
            var desired = (SlimeFeeder.FeedSpeed)Mathf.Clamp(speed, 0, 2);
            if (plot.feederCycleSpeed == desired) return true;
            plot.feederCycleSpeed = desired;
            var root = AccessTools.Field(typeof(LandPlotModel), "gameObj").GetValue(plot) as GameObject;
            var feeder = root == null ? null : root.GetComponentInChildren<SlimeFeeder>();
            if (feeder != null) feeder.SetFeederSpeed(desired);
            return true;
        }

        private static bool ApplyGadgetSite(SceneContext scene, string siteId, int gadgetCode)
        {
            GadgetSiteModel site;
            if (!scene.GameModel.AllGadgetSites().TryGetValue(siteId, out site) || site == null) return false;
            if (site.transform == null || !site.transform.gameObject.activeInHierarchy) return false;
            var desired = gadgetCode <= 0 ? Gadget.Id.NONE : (Gadget.Id)gadgetCode;
            var current = site.attached == null ? Gadget.Id.NONE : site.attached.ident;
            if (current == desired) return true;
            var siteComp = site.transform.GetComponent<GadgetSite>();
            if (current != Gadget.Id.NONE)
            {
                if (siteComp != null) siteComp.DestroyAttached();
                else if (site.attached != null && site.attached.transform != null)
                    scene.GameModel.DestroyGadgetModel(siteId, site.attached.transform.gameObject);
            }
            if (desired == Gadget.Id.NONE) return true;
            var lookup = GameContext.Instance == null ? null : GameContext.Instance.LookupDirector;
            if (lookup == null || !lookup.HasGadgetDefinition(desired)) return false;
            var def = lookup.GetGadgetDefinition(desired);
            if (def == null || def.prefab == null) return false;
            scene.GameModel.InstantiateGadget(def.prefab, site);
            return true;
        }

        private static bool ApplyPlotSlot(SceneContext scene, WorldSyncFrame frame)
        {
            LandPlotModel plot = scene.GameModel.GetLandPlotModel(frame.Location);
            if (!RanchPlots.IsLoaded(plot) || plot.siloAmmo == null) return false;
            var storageType = (SiloStorage.StorageType)(frame.State >> 4);
            int slotIdx = frame.State & 15;
            AmmoModel ammo;
            if (!plot.siloAmmo.TryGetValue(storageType, out ammo) || ammo == null || ammo.slots == null || slotIdx >= ammo.slots.Length)
                return false;
            if (frame.Extra <= 0 || frame.Value <= 0)
                ammo.slots[slotIdx] = null;
            else
                ammo.slots[slotIdx] = new Ammo.Slot((Identifiable.Id)frame.Value, frame.Extra);
            return true;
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
                    int cost = 0;
                    var purchase = DoorPurchaseField == null ? null : DoorPurchaseField.GetValue(door);
                    if (purchase != null)
                    {
                        var costField = AccessTools.Field(purchase.GetType(), "cost");
                        if (costField != null) cost = (int)costField.GetValue(purchase);
                    }
                    if (cost > 0)
                    {
                        if (scene.PlayerState.GetCurrency() < cost) return false;
                        scene.PlayerState.SpendCurrency(cost);
                    }
                    else
                    {
                        if (scene.PlayerState.GetKeys() <= 0) return false;
                        if (!RanchSession.AllowDupe) scene.PlayerState.SpendKey();
                    }
                    door.CurrState = AccessDoor.State.OPEN;
                    var linked = DoorLinkedField == null ? null : DoorLinkedField.GetValue(door) as AccessDoor[];
                    if (linked != null)
                    {
                        foreach (var other in linked)
                            if (other != null && other.CurrState != AccessDoor.State.OPEN)
                                other.CurrState = AccessDoor.State.OPEN;
                    }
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
                case WorldSyncAction.RequestMapUnlock:
                {
                    if (!Enum.IsDefined(typeof(ZoneDirector.Zone), frame.Value)) return false;
                    var zone = (ZoneDirector.Zone)frame.Value;
                    if (scene.PlayerState.HasUnlockedMap(zone)) return false;
                    scene.PlayerState.UnlockMap(zone);
                    return true;
                }
                case WorldSyncAction.RequestFeederSpeed:
                {
                    LandPlotModel plot = scene.GameModel.GetLandPlotModel(frame.Location);
                    if (!RanchPlots.IsLoaded(plot)) return false;
                    var root = AccessTools.Field(typeof(LandPlotModel), "gameObj").GetValue(plot) as GameObject;
                    var feeder = root == null ? null : root.GetComponentInChildren<SlimeFeeder>();
                    if (feeder == null) return false;
                    feeder.StepFeederSpeed();
                    return true;
                }
            }
            return false;
        }

        internal static string FindFeederPlotKey(SceneContext scene, SlimeFeeder feeder)
        {
            if (scene == null || scene.GameModel == null || feeder == null || FeederModelField == null) return null;
            var model = FeederModelField.GetValue(feeder) as LandPlotModel;
            if (model == null) return null;
            foreach (var entry in scene.GameModel.AllLandPlots())
                if (entry.Value == model) return entry.Key;
            return null;
        }

        internal bool HandleGuestPlotTake(SceneContext scene, WorldSyncFrame frame, GuestBag bag)
        {
            if (scene == null || scene.GameModel == null || bag == null) return false;
            LandPlotModel plot = scene.GameModel.GetLandPlotModel(frame.Location);
            if (!RanchPlots.IsLoaded(plot) || plot.siloAmmo == null) return false;
            var storageType = (SiloStorage.StorageType)(frame.State >> 4);
            int slotIdx = frame.State & 15;
            AmmoModel ammo;
            if (!plot.siloAmmo.TryGetValue(storageType, out ammo) || ammo == null || ammo.slots == null || slotIdx >= ammo.slots.Length)
                return false;
            var slot = ammo.slots[slotIdx];
            if (slot == null || slot.count <= 0 || slot.id == Identifiable.Id.NONE) return false;
            if (!bag.CanTake(slot.id)) return false;
            if (!bag.Claim(2, slot.id)) return false;
            if (!RanchSession.AllowDupe)
            {
                slot.count--;
                if (slot.count <= 0) ammo.slots[slotIdx] = null;
            }
            return true;
        }

        internal static bool TryDescribeCatcher(SceneContext scene, SiloCatcher catcher, out string plotKey, out byte packedSlot, out Identifiable.Id itemId)
        {
            plotKey = null;
            packedSlot = 0;
            itemId = Identifiable.Id.NONE;
            if (scene == null || scene.GameModel == null || catcher == null || SiloCatcherStorageField == null || SiloStorageModelField == null)
                return false;
            var storage = SiloCatcherStorageField.GetValue(catcher) as SiloStorage;
            if (storage == null) return false;
            var model = SiloStorageModelField.GetValue(storage) as LandPlotModel;
            if (model == null || model.siloAmmo == null) return false;
            int st = (int)storage.type;
            if (st < 0 || st > 15 || catcher.slotIdx < 0 || catcher.slotIdx >= 16) return false;
            AmmoModel ammo;
            if (!model.siloAmmo.TryGetValue(storage.type, out ammo) || ammo == null || ammo.slots == null || catcher.slotIdx >= ammo.slots.Length)
                return false;
            var slot = ammo.slots[catcher.slotIdx];
            if (slot == null || slot.count <= 0 || slot.id == Identifiable.Id.NONE) return false;
            foreach (var entry in scene.GameModel.AllLandPlots())
            {
                if (entry.Value != model) continue;
                plotKey = entry.Key;
                packedSlot = (byte)((st << 4) | (catcher.slotIdx & 15));
                itemId = slot.id;
                return true;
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

        internal static AccessDoor GetGateDoor(SlimeGateActivator gate)
        {
            return gate == null || GateDoorField == null ? null : GateDoorField.GetValue(gate) as AccessDoor;
        }

        internal static LandPlot GetPlot(LandPlotUI ui)
        {
            return ui == null || PlotUiActivator == null ? null : PlotUiActivator.GetValue(ui) as LandPlot;
        }
    }
}
