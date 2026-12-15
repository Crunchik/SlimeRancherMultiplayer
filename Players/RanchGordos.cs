using System.Collections.Generic;
using HarmonyLib;
using MonomiPark.SlimeRancher.DataModel;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed partial class RanchSession
    {
        private static readonly System.Reflection.FieldInfo GordoModelField =
            AccessTools.Field(typeof(GordoEat), "gordoModel");
        private static readonly System.Reflection.FieldInfo GordoObjectField =
            AccessTools.Field(typeof(GordoModel), "gameObj");
        private readonly HashSet<string> burstGordos = new HashSet<string>();
        private readonly HashSet<string> sentGordos = new HashSet<string>();

        internal static void InstallGordoSync(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(GordoEat), "SetEatenCount"),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "RecordGordoBurst")));
        }

        // Capture the model before the game's destruction callback can unregister it.
        private static void RecordGordoBurst(GordoEat __instance, int __0)
        {
            var owner = active;
            var scene = SceneContext.Instance;
            if (__0 != -1 || owner == null || !owner.transport.IsListening || scene == null) return;
            var model = (GordoModel)GordoModelField.GetValue(__instance);
            if (model == null) return;
            foreach (var entry in scene.GameModel.AllGordos())
            {
                if (entry.Value != model) continue;
                owner.burstGordos.Add(entry.Key);
                break;
            }
        }

        private void SendGordoBursts(SceneContext scene, ulong target, bool refresh)
        {
            foreach (var entry in scene.GameModel.AllGordos())
                if (entry.Value != null && entry.Value.HasPopped()) burstGordos.Add(entry.Key);

            foreach (string id in burstGordos)
            {
                if (target == 0 && !refresh && sentGordos.Contains(id)) continue;
                byte[] packet = new DoorFrame { Session = session, Location = id, GordoBurst = true }.Encode();
                if (packet == null) continue;
                if (target != 0) transport.SendDoorTo(target, packet);
                else
                {
                    transport.SendDoor(packet);
                    sentGordos.Add(id);
                }
            }
        }

        private void ApplyGordoBursts(SceneContext scene)
        {
            foreach (string id in burstGordos) HideGordo(scene, id);
        }

        private static void HideGordo(SceneContext scene, string id)
        {
            GordoModel model;
            if (!scene.GameModel.AllGordos().TryGetValue(id, out model) || model == null) return;
            model.gordoEatenCount = -1;
            var root = (GameObject)GordoObjectField.GetValue(model);
            // The host produces the rewards. The guest only updates the model and visibility.
            if (root != null && root.activeSelf) root.SetActive(false);
        }
    }
}
