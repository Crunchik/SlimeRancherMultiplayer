using HarmonyLib;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed class GuestTutorialShot : MonoBehaviour
    {
        internal ulong Shooter, Session;
    }

    internal sealed partial class RanchSession
    {
        internal static void InstallGuestTutorial(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(VacDelaunchTrigger), "Delaunch"),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(RanchSession), "RouteGuestDelaunch")));
        }

        private static bool RouteGuestDelaunch(VacDelaunchTrigger __instance)
        {
            var owner = active;
            if (owner == null || !owner.transport.IsListening) return true;
            var vacuumable = __instance.GetComponentInParent<Vacuumable>();
            var shot = vacuumable == null ? null : vacuumable.GetComponent<GuestTutorialShot>();
            if (shot == null || shot.Session != owner.session) return true;

            // This is the game's corral trigger. Route its tutorial credit to the player who fired.
            if (vacuumable.delaunch())
                owner.transport.SendWorldTo(shot.Shooter, new WorldFrame
                {
                    Kind = WorldMessage.TutorialCorral, Session = shot.Session
                });
            UnityEngine.Object.Destroy(shot);
            return false;
        }

        internal static void ApplyGuestTutorial(SceneContext scene, WorldFrame frame)
        {
            var tutorial = scene.TutorialDirector;
            if (tutorial == null) return;
            if (frame.Kind == WorldMessage.TutorialCorral) tutorial.OnDelaunchedSlime();
            else tutorial.OnShoot((Identifiable.Id)frame.Species);
        }
    }
}
