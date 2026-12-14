using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Data=SRML.SR.SaveSystem.Data.CompoundDataPiece;
using Upgrade=PlayerState.Upgrade;
using Achievement=AchievementsDirector.Achievement;

namespace SlimeRancherMultiplayer
{
    internal sealed partial class RanchSession
    {
        private static RanchSession active;
        private static ulong awards;
        private static ulong unsent;
        private readonly PartyMap map=new PartyMap();
        private readonly GuestRegions regions=new GuestRegions();
        private readonly Dictionary<ulong,float> purchaseAt=new Dictionary<ulong,float>();
        private TeamFrame lastTeam;
        private float nextTeam,repeatTeam;
        private static bool liveTest;
        internal static void SaveProgress(Data data)
        {
            data.SetValue("coop_awards_v1",awards.ToString("X"));
        }
        internal static void LoadProgress(Data data)
        {
            awards=0;
            if(data.HasPiece("coop_awards_v1"))
                ulong.TryParse(data.GetValue<string>("coop_awards_v1"),System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture,out awards);
            awards &= (1UL<<TeamFrame.AwardCount)-1;
        }
        private static void Hook(Harmony h,Type target,string method,string handler,bool prefix=false)
        {
            var patch=new HarmonyMethod(AccessTools.Method(typeof(RanchSession),handler));
            h.Patch(AccessTools.Method(target,method),prefix?patch:null,prefix?null:patch);
        }
        internal static void Install(Harmony h)
        {
            Hook(h,typeof(TimeDirector),"Pause","KeepTime");
            Hook(h,typeof(PersonalUpgradeUI),"Upgrade","Buy",true);
            Hook(h,typeof(MapUI),"Update","MapUpdated");
            Hook(h,typeof(AchievementsDirector),"AwardAchievement","Earn");
            Hook(h,typeof(AchievementsUI),"CreateAchievement","DrawAchievement");
            Hook(h,typeof(AchievementsUI),"Awake","DrawTotal");
        }
        private static bool Live { get{return liveTest || (active!=null && active.IsRunning); } }
        private static void KeepTime(TimeDirector __instance,bool pauseSpecialScenes,float ___savedTimeScale)
        {
            // Preserve the pauser stack and input/cursor handling. Only restore the prior time rate.
            if(Live && !pauseSpecialScenes && !Levels.isSpecial() && !Levels.isMainMenu() && __instance.HasPauser()
                && Time.timeScale==0 && ___savedTimeScale>0)Time.timeScale=___savedTimeScale;
        }
        private static void MapUpdated(MapUI __instance)
        {
            if(active!=null && Live)active.map.Draw(__instance,active.avatars);
        }
        private static void Earn(Achievement achievement,bool __result)
        {
            if(!Live || !__result || (uint)achievement>=TeamFrame.AwardCount)return;
            ulong bit=1UL<<(int)achievement;
            if((awards&bit)!=0)return;
            awards|=bit;
            if(GuestVacuumActive)unsent|=bit;
        }
        // Only decorate the game's achievement list. The team ledger is stored in
        // the ranch, never assigned to another player's Steam or personal profile.
        private static void DrawAchievement(Achievement achievement,GameObject __result)
        {
            if(!Live || (uint)achievement>=TeamFrame.AwardCount || (awards&(1UL<<(int)achievement))==0)return;
            var t=__result.transform;
            t.Find("Complete").GetComponent<Image>().enabled=true;
            t.Find("Icon").GetComponent<Image>().color=Color.white;
            t.Find("InfoPanel/Progress").gameObject.SetActive(false);
        }
        private static void DrawTotal(AchievementsUI __instance)
        {
            if(!Live)return;
            int earned=0,total=0;
            foreach(Achievement a in Enum.GetValues(typeof(Achievement)))
            {
                total++;
                if(SceneContext.Instance.AchievementsDirector.HasAchievement(a) || ((awards>>(int)a)&1)!=0)earned++;
            }
            __instance.overallText.text=earned+" / "+total;
        }
        private static bool Buy(PersonalUpgradeUI __instance,Upgrade upgrade)
        {
            if(!GuestVacuumActive)return true;
            if(active==null || !active.IsSynchronized || TeamFrame.Index((int)upgrade)<0){__instance.PlayErrorCue();return false;}
            if(!SceneContext.Instance.PlayerState.CanGetUpgrade(upgrade)){__instance.PlayErrorCue();return false;}
            var def=GameContext.Instance.LookupDirector.GetUpgradeDefinition(upgrade);
            if(def==null || def.Cost>SceneContext.Instance.PlayerState.GetCurrency())
            {__instance.PlayErrorCue();__instance.Error("e.insuf_coins");return false;}
            active.transport.SendTeam(new TeamFrame{Action=TeamAction.Purchase,Session=active.session,Item=(byte)upgrade});
            return false;
        }
        internal static bool Purchase(PlayerState player,Upgrade upgrade)
        {
            if(TeamFrame.Index((int)upgrade)<0 || !player.CanGetUpgrade(upgrade))return false;
            var item=GameContext.Instance.LookupDirector.GetUpgradeDefinition(upgrade);
            if(item==null || item.Cost<0 || player.GetCurrency()<item.Cost)return false;
            player.SpendCurrency(item.Cost);
            player.AddUpgrade(upgrade,true);
            return true;
        }
        internal static TeamFrame Team(SceneContext s,ulong token)
        {
            var state=new TeamFrame{Action=TeamAction.State,Session=token,Awards=awards,Balance=s.PlayerState.GetCurrency()};
            for(int i=0;i<23;i++)
            {
                Upgrade id=(Upgrade)TeamFrame.Id(i);
                if(s.PlayerState.HasUpgrade(id))state.Owned|=1u<<i;
                else if(s.PlayerState.CanGetUpgrade(id))state.Available|=1u<<i;
            }
            return state;
        }
        private static void RebuildStore()
        {
            var store=UnityEngine.Object.FindObjectOfType<PersonalUpgradeUI>();
            if(store!=null)store.RebuildUI();
        }
        internal static void ApplyTeam(SceneContext s,TeamFrame f)
        {
            var before=Team(s,f.Session);
            var model=s.GameModel.GetPlayerModel();
            model.currency=f.Balance;
            awards=f.Awards|unsent;
            unsent&=~f.Awards;
            for(int i=0;i<23;i++)
            {
                Upgrade id=(Upgrade)TeamFrame.Id(i);
                uint mask=1u<<i;
                if((f.Owned&mask)!=0 && !s.PlayerState.HasUpgrade(id))s.PlayerState.AddUpgrade(id,true);
                if((f.Available&mask)!=0)
                {
                    if(!model.availUpgrades.Contains(id))model.availUpgrades.Add(id);
                }
                else model.availUpgrades.Remove(id);
            }
            if(f.Owned!=before.Owned || f.Available!=before.Available)RebuildStore();
        }
        private void ReceiveTeam(ulong sender,TeamFrame f)
        {
            if(!IsRunning || f.Session!=session || Levels.isMainMenu())return;
            var s=SceneContext.Instance;
            if(s==null || s.PlayerState==null)return;
            if(!transport.IsListening){if(f.Action==TeamAction.State)ApplyTeam(s,f);return;}
            if(!bags.ContainsKey(sender))return;
            if(f.Action==TeamAction.Earned){awards|=1UL<<f.Item;return;}
            RemoteAvatar buyer;
            float next,now=Time.realtimeSinceStartup;
            if(f.Action!=TeamAction.Purchase || !avatars.TryGetValue(sender,out buyer) || !buyer.Here ||
                now-buyer.LastReceived>.8f || (purchaseAt.TryGetValue(sender,out next) && now<next))return;
            purchaseAt[sender]=now+.16f;
            if(Purchase(s.PlayerState,(Upgrade)f.Item))RebuildStore();
            lastTeam=Team(s,session);
            transport.SendTeam(lastTeam);
        }
        private void TickTeam(SceneContext s,float now,bool host)
        {
            if(now<nextTeam || !transport.HasConnectedPeers)return;
            nextTeam=now+.25f;
            if(host)
            {
                var f=Team(s,session);
                if(now>=repeatTeam || f.Owned!=lastTeam.Owned || f.Available!=lastTeam.Available || f.Awards!=lastTeam.Awards)
                {
                    lastTeam=f;
                    transport.SendTeam(f);
                    repeatTeam=now+5;
                }
            }
            else if(unsent!=0 && IsSynchronized && now>=repeatTeam)
            {
                for(byte i=0;i<TeamFrame.AwardCount;i++)
                    if((unsent&(1UL<<i))!=0)transport.SendTeam(new TeamFrame{Session=session,Action=TeamAction.Earned,Item=i});
                repeatTeam=now+2;
            }
        }
        internal static void MapTest(bool enabled){liveTest=enabled;}
        internal static void ProbeTime(TimeDirector director)
        {
            if(director.HasPauser() || Time.timeScale<=0)return;
            liveTest=true;
            try
            {
                float before=Time.timeScale;
                director.Pause();
                try{if(Time.timeScale!=before || !director.HasPauser())throw new Exception("menu stopped simulation");}
                finally{director.Unpause();}
                Debug.Log("[SRMP SMOKE] menu kept time and cursor stack");
                if(!Application.isBatchMode)
                {
                    PauseMenu.Instance.PauseGame();
                    if(Time.timeScale<=0)throw new Exception("pause UI stopped time");
                    PauseMenu.Instance.UnPauseGame();
                    foreach(var terminal in UnityEngine.Object.FindObjectsOfType<UIActivator>())
                    {
                        if(terminal.uiPrefab==null || terminal.uiPrefab.GetComponent<PersonalUpgradeUI>()==null)continue;
                        var shop=terminal.Activate().GetComponent<PersonalUpgradeUI>();
                        if(shop==null || Time.timeScale<=0)throw new Exception("shop stopped time");
                        Debug.Log("[SRMP SMOKE] upgrade shop and pause overlay kept simulation running");
                        shop.Close();
                        break;
                    }
                }
            }
            finally{liveTest=false;}
        }
    }
}
