using HarmonyLib;
using InControl;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal static class GameplayMenus
    {
        private static bool mapWasHeld;

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(Map),"Update"),
                prefix:new HarmonyMethod(AccessTools.Method(typeof(GameplayMenus),"ToggleMap")));
            harmony.Patch(AccessTools.Method(typeof(ActivateUI),"Update"),
                prefix:new HarmonyMethod(AccessTools.Method(typeof(GameplayMenus),"HidePrompt")));
            harmony.Patch(AccessTools.Method(typeof(vp_SimpleHUD),"DrawText"),
                prefix:new HarmonyMethod(AccessTools.Method(typeof(GameplayMenus),"AllowWorldPrompt")));
        }

        private static bool ToggleMap(Map __instance)
        {
            if(SRInput.Instance==null || __instance.mapUI==null)return true;
            bool pressed=false;
            foreach(var binding in SRInput.Actions.openMap.Bindings)
            {
                if(binding is KeyBindingSource || binding is DeviceBindingSource)
                    pressed |= binding.GetState(InputManager.ActiveDevice);
            }
            return ToggleMapOnPress(__instance,pressed);
        }

        internal static bool ToggleMapOnPress(Map map,bool pressed)
        {
            bool edge=pressed && !mapWasHeld;
            mapWasHeld=pressed;
            if(RanchSession.MenuOpen)return false;
            if(!edge || !map.mapUI.gameObject.activeSelf)return true;
            map.mapUI.Close();
            return false;
        }

        private static bool AllowWorldPrompt()
        {
            return !RanchSession.MenuOpen &&
                (SRInput.Instance==null || SRInput.Instance.GetInputMode()==SRInput.InputMode.DEFAULT);
        }

        private static bool HidePrompt(ActivateUI __instance)
        {
            if(AllowWorldPrompt())return true;
            if(__instance.normalPrompt!=null)__instance.normalPrompt.SetActive(false);
            if(__instance.gamepadPrompt!=null)__instance.gamepadPrompt.SetActive(false);
            return false;
        }
    }
}
