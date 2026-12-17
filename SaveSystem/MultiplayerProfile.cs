using System;
using System.IO;
using HarmonyLib;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal static class MultiplayerProfile
    {
        private static string profile;
        private static string active;
        private static bool redirected;

        internal static bool Isolated { get { return redirected; } }
        internal static string ActiveDirectory { get { return active; } }

        internal static void Install(Harmony harmony)
        {
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-srmp-profile");
            if (index < 0 || index + 1 >= args.Length) return;
            profile = Path.GetFullPath(args[index + 1]);
            string stock = Path.GetFullPath(Application.persistentDataPath).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string selected = profile.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (selected.StartsWith(stock, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The multiplayer profile must not be the game's default profile.");
            Directory.CreateDirectory(profile);
            active = profile;
            harmony.Patch(AccessTools.Method(typeof(FileStorageProvider), "SavePath"),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(MultiplayerProfile), "UseIsolatedPath")));
            harmony.Patch(AccessTools.Method(typeof(WeaponVacuum), "UpdateVacModeForInputs"),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(MultiplayerProfile), "SyncGuestInput")));
            RanchSession.InstallGordoSync(harmony);
            RanchSession.InstallGuestTutorial(harmony);
            var vacArgs = new[] { typeof(System.Collections.Generic.HashSet<GameObject>) };
            harmony.Patch(AccessTools.Method(typeof(WeaponVacuum), "Consume", vacArgs),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AllowLocalConsume")));
            harmony.Patch(AccessTools.Method(typeof(WeaponVacuum), "Expel", vacArgs),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AllowLocalExpel")));
            harmony.Patch(AccessTools.Method(typeof(WeaponVacuum), "AirBurst"),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "OnAirBurstPrefix")));
            harmony.Patch(AccessTools.Method(typeof(WeaponVacuum), "UpdateVacAnimators"),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "KeepGuestHoldingAnim")));
            harmony.Patch(AccessTools.Method(typeof(WeaponVacuum), "Expel", new[] { typeof(GameObject), typeof(bool) }),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "OnHostExpelActor")));
            harmony.Patch(AccessTools.Method(typeof(SlimeKey), "OnTriggerEnter"),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AllowKeyTrigger")));
            harmony.Patch(AccessTools.Method(typeof(PlayerState), "SpendKey"),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "AllowSpendKey")));
            harmony.Patch(AccessTools.Method(typeof(PlayerState), "UnlockMap"),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "GuestUnlockMap")));
            harmony.Patch(AccessTools.Method(typeof(SlimeFeeder), "StepFeederSpeed"),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "GuestStepFeederSpeed")));
            harmony.Patch(AccessTools.Method(typeof(AccessDoorUI), "UnlockDoor"),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "GuestDoorUnlock")));
            harmony.Patch(AccessTools.Method(typeof(SlimeGateActivator), "Activate"),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "GuestGateActivate")));
            harmony.Patch(AccessTools.Method(typeof(TreasurePod), "Activate"),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "GuestPodActivate")));
            harmony.Patch(AccessTools.Method(typeof(WorldStateMasterSwitch), "Activate"),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "GuestSwitchActivate")));
            harmony.Patch(AccessTools.Method(typeof(LandPlotUI), "BuyPlot"),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "GuestBuyPlot")));
            harmony.Patch(AccessTools.Method(typeof(LandPlotUI), "Upgrade"),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "GuestUpgradePlot")));
            harmony.Patch(AccessTools.Method(typeof(LandPlotUI), "Replace"),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "GuestReplacePlot")));
            if (Array.IndexOf(args, "-srmp-potato") >= 0)
            {
                harmony.Patch(AccessTools.Method(typeof(Identifiable), "GetName", new[] { typeof(Identifiable.Id), typeof(bool) }),
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(MultiplayerProfile), "PotatoName")));
                harmony.Patch(AccessTools.Method(typeof(MessageBundle), "GetResourceString", new[] { typeof(string), typeof(bool) }),
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(MultiplayerProfile), "PotatoResource")));
            }
        }

        private static string PotatoWord()
        {
            var dir = GameContext.Instance == null ? null : GameContext.Instance.MessageDirector;
            return dir != null && dir.GetCultureLang() == MessageDirector.Lang.RU ? "Картошка" : "Potato";
        }

        private static void PotatoName(Identifiable.Id id, ref string __result)
        {
            if (id == Identifiable.Id.CARROT_VEGGIE) __result = PotatoWord();
        }

        private static void PotatoResource(string key, ref string __result)
        {
            if (key == "l.carrot_veggie" || key == "t.carrot_veggie") __result = PotatoWord();
        }

        private static readonly System.Reflection.FieldInfo mode = AccessTools.Field(typeof(WeaponVacuum), "vacMode");
        private static readonly object idle = Enum.Parse(mode.FieldType, "NONE");
        private static readonly object suction = Enum.Parse(mode.FieldType, "VAC");
        internal static bool? SmokeInput;

        // A held input can outlive a menu, a scene load, or the initial sync.
        // Leave sound, colour, particles and the first-person animation to the game's Update.
        private static void SyncGuestInput(WeaponVacuum __instance)
        {
            if (!RanchSession.GuestVacuumActive && !SmokeInput.HasValue) return;
            bool pressed = SmokeInput ?? (!RanchSession.MenuOpen && SRInput.Actions.vac.IsPressed);
            object current = mode.GetValue(__instance);
            if (pressed && current.Equals(idle)) mode.SetValue(__instance, suction);
            if (!pressed && current.Equals(suction)) mode.SetValue(__instance, idle);
        }

        internal static void SwitchToGuest()
        {
            active = Path.Combine(profile, "guest", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(active);
        }

        internal static void RestoreHost()
        {
            active = profile;
        }

        private static bool UseIsolatedPath(ref string __result)
        {
            redirected = true;
            __result = active;
            return false;
        }
    }
}
