using SRML;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed class EntryPoint : ModEntryPoint
    {
        private GameObject root;

        public override void PreLoad()
        {
            MultiplayerProfile.Install(HarmonyInstance);
            if (MultiplayerProfile.Isolated || System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-srmp-profile") >= 0)
            {
                RanchSession.Install(HarmonyInstance);
                GameplayMenus.Install(HarmonyInstance);
                SRML.SR.SaveSystem.SaveRegistry.RegisterWorldDataSaveDelegate(data=>{GuestBag.Save(data);RanchSession.SaveProgress(data);});
                SRML.SR.SaveSystem.SaveRegistry.RegisterWorldDataLoadDelegate(data=>{GuestBag.Load(data);RanchSession.LoadProgress(data);});
            }
        }

        public override void PostLoad()
        {
            if (root != null) return;
            root = new GameObject("SRMP.LobbyPanel");
            Object.DontDestroyOnLoad(root);
            root.AddComponent<LobbyPanel>();
            Debug.Log("[SRMP] Loaded. Press F8 for the Steam lobby panel.");
        }

        public override void Unload()
        {
            if (root != null) Object.Destroy(root);
        }
    }
}
