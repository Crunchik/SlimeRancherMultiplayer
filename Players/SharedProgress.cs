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
        private static readonly System.Reflection.MethodInfo AwardPopup=AccessTools.Method(typeof(AchievementsDirector),"MaybeShowPopup");
        private static bool receivedAwards;
        private static void Earn(AchievementsDirector __instance,Achievement achievement,bool __result)
        {
            if(!Live || (uint)achievement>=TeamFrame.AwardCount)return;
            if(!__result)
            {
                // AwardAchievement may be called for a profile award the rancher already owns.
                var trackers=AccessTools.Field(typeof(AchievementsDirector),"trackers").GetValue(__instance) as System.Collections.IDictionary;
                object tracker=trackers==null?null:trackers[achievement];
                if(tracker==null || !(bool)AccessTools.Method(tracker.GetType(),"Reached").Invoke(tracker,null))return;
            }
            ulong bit=1UL<<(int)achievement;
            if((awards&bit)!=0)return;
            awards|=bit;
            if(GuestVacuumActive)unsent|=bit;
            RefreshAwardViews(bit,false);
        }
        // Only decorate the game's achievement list. The team ledger is stored in
        // the ranch, never assigned to another player's Steam or personal profile.
        private static void DrawAchievement(Achievement achievement,GameObject __result)
        {
            if(!Live || (uint)achievement>=TeamFrame.AwardCount || (awards&(1UL<<(int)achievement))==0)return;
            MarkAward(__result.transform);
        }
        private static void MarkAward(Transform t)
        {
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
            __instance.overallText.text=GameContext.Instance.MessageDirector.GetBundle("ui").Get("m.achieve_overall_progress",earned,total);
        }
        private static void RefreshAwardViews(ulong changed,bool showPopup)
        {
            if(changed==0 || SceneContext.Instance==null)return;
            var director=SceneContext.Instance.AchievementsDirector;
            foreach(var ui in UnityEngine.Object.FindObjectsOfType<AchievementsUI>())
            {
                var list=ui.achievementListPanel.transform;
                foreach(Achievement award in Enum.GetValues(typeof(Achievement)))
                    if((changed&(1UL<<(int)award))!=0 && (int)award<list.childCount)MarkAward(list.GetChild((int)award));
                DrawTotal(ui);
            }
            if(!showPopup || director==null)return;
            foreach(Achievement award in Enum.GetValues(typeof(Achievement)))
                if((changed&(1UL<<(int)award))!=0 && !director.HasAchievement(award))
                    AwardPopup.Invoke(director,new object[]{award});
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
            var world=s.GameModel.GetWorldModel();
            var player=s.GameModel.GetPlayerModel();
            var state=new TeamFrame{Action=TeamAction.State,Session=token,Awards=awards,Balance=s.PlayerState.GetCurrency(),
                Keys=player.keys,Weather=(byte)world.currWeather,WeatherUntil=world.weatherUntil,
                Fire=(byte)world.currFirestormMode,Ambiance=(byte)world.currFirestormAmbianceMode,
                FireAt=world.nextFirestormTime,FireUntil=world.endFirestormTime,ColumnsUntil=world.endFirecolumnsTime,Seed=world.econSeed};
            foreach(var zone in player.unlockedZoneMaps)
                if((int)zone>=0 && (int)zone<=14 && (int)zone!=6)state.Maps|=(ushort)(1<<(int)zone);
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
            if(before.Maps!=f.Maps)
            {
                var maps=new List<ZoneDirector.Zone>();
                for(int i=0;i<15;i++)if((f.Maps&(1<<i))!=0)maps.Add((ZoneDirector.Zone)i);
                model.SetUnlockedZoneMaps(maps);
            }
            var world=s.GameModel.GetWorldModel();
            world.currWeather=(AmbianceDirector.Weather)f.Weather;
            world.weatherUntil=f.WeatherUntil;
            world.currFirestormMode=(FirestormActivator.Mode)f.Fire;
            world.currFirestormAmbianceMode=(FirestormActivator.Mode)f.Ambiance;
            world.nextFirestormTime=f.FireAt;
            world.endFirestormTime=f.FireUntil;
            world.endFirecolumnsTime=f.ColumnsUntil;
            world.econSeed=f.Seed;
            ulong newAwards=f.Awards&~awards;
            awards=f.Awards|unsent;
            RefreshAwardViews(newAwards,receivedAwards);
            receivedAwards=true;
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
            if(s.PlayerState.HasUpgrade(Upgrade.AIR_BURST))model.hasAirBurst=true;
            // Enforce authoritative key count AFTER AddUpgrade so SPARE_KEY never adds a duplicate key.
            if(model.keys!=f.Keys)model.SetKeys(f.Keys);
            if(f.Owned!=before.Owned || f.Available!=before.Available)RebuildStore();
        }
        private void ReceiveTeam(ulong sender,TeamFrame f)
        {
            if(!IsRunning || f.Session!=session || Levels.isMainMenu())return;
            var s=SceneContext.Instance;
            if(s==null || s.PlayerState==null)return;
            if(!transport.IsListening){if(f.Action==TeamAction.State)ApplyTeam(s,f);return;}
            if(!bags.ContainsKey(sender))return;
            if(f.Action==TeamAction.Earned)
            {
                ulong bit=1UL<<f.Item;
                ulong changed=bit&~awards;
                awards|=bit;
                RefreshAwardViews(changed,true);
                return;
            }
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
                if(now>=repeatTeam || f.Owned!=lastTeam.Owned || f.Available!=lastTeam.Available || f.Awards!=lastTeam.Awards || !f.SameWorld(lastTeam))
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
        internal static void ProbeSharedAchievement(SceneContext scene)
        {
            if(Application.isBatchMode)return;
            liveTest=true;
            var oldAwards=awards;
            var oldReceived=receivedAwards;
            GameObject panel=null;
            try
            {
                var award=Achievement.FEED_SLIMES_CHICKENS;
                ulong bit=1UL<<(int)award;
                awards &= ~bit;
                var state=Team(scene,91);
                receivedAwards=true;
                panel=UnityEngine.Object.Instantiate(scene.AchievementsDirector.achievementsPanelPrefab);
                var view=panel.GetComponent<AchievementsUI>();
                var completion=view.achievementListPanel.transform.GetChild((int)award).Find("Complete").GetComponent<Image>();
                bool personal=scene.AchievementsDirector.HasAchievement(award);
                if(!personal && completion.enabled)throw new Exception("reward unexpectedly marked before snapshot");
                state.Awards|=bit;
                TeamFrame decoded;
                if(!TeamFrame.TryDecode(state.Encode(),false,out decoded))throw new Exception("reward snapshot rejected");
                ApplyTeam(scene,decoded);
                if(!completion.enabled || scene.AchievementsDirector.HasAchievement(award)!=personal)
                    throw new Exception("shared award UI did not apply independently of Steam");
                if(!personal && UnityEngine.Object.FindObjectOfType<AchievementAwardUI>()==null)
                    throw new Exception("no in-game achievement notification");
                Debug.Log("[SRMP SMOKE] incoming award updates the open list and displays an in-game toast");
            }
            finally
            {
                if(panel!=null)UnityEngine.Object.Destroy(panel);
                awards=oldAwards;
                receivedAwards=oldReceived;
                liveTest=false;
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
