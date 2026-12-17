using System;
using System.Collections.Generic;
using Steamworks;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private bool diagnostics;
        private string stats, notice, lastState, lastRanch, lastLobby;
        private float nextStats, noticeUntil;
        private readonly Dictionary<CSteamID,Texture2D> faces=new Dictionary<CSteamID,Texture2D>();
        private Dictionary<CSteamID,string> friends=new Dictionary<CSteamID,string>();
        private readonly HashSet<CSteamID> invited=new HashSet<CSteamID>();
        private Vector2 inviteScroll;
        private bool Loading { get { return ranch!=null && (ranch.IsLoading || (ranch.IsRunning && !ranch.IsSynchronized)); } }
        private bool HasFeedback { get { return Loading || diagnostics && service!=null && service.InLobby || Time.realtimeSinceStartup<noticeUntil; } }

        private void UpdateFeedback()
        {
            float now=Time.realtimeSinceStartup;
            var transport=service.Transport;
            if(diagnostics && service.InLobby && now>=nextStats)
            {
                nextStats=now+.5f;
                stats=transport.Traffic(russified)+"\n"+L("Потери позиций ","Pose loss ")+ranch.PacketLoss()
                    +L("    Ошибки пакетов ","    Packet errors ")+transport.PacketErrors+
                    L("    Сбои синхр. ","    Sync faults ")+ranch.SyncErrors;
            }
            if(lastLobby!=service.Status || lastState!=transport.LastState || lastRanch!=ranch.Status)
            {
                string message=lastRanch!=ranch.Status && ranch.Status!=null?ranch.Status:
                    lastLobby!=service.Status?service.Status:transport.LastState;
                if(!visible && !string.IsNullOrEmpty(message) && lastLobby!=null)
                {
                    notice=TranslateStatus(message);
                    noticeUntil=now+3.4f;
                }
                lastRanch=ranch.Status; lastState=transport.LastState; lastLobby=service.Status;
            }
        }

        private void DrawFeedback()
        {
            if(Event.current.type!=EventType.Repaint)return;
            GUI.depth=-1000;
            Matrix4x4 old=GUI.matrix;
            float k=Mathf.Clamp(Mathf.Min(Screen.width/1050f,Screen.height/650f),.75f,1.65f);
            float x=Screen.width/k/2;
            GUI.matrix=Matrix4x4.Scale(new Vector3(k,k,1));
            if(diagnostics && service!=null && service.InLobby && stats!=null)
            {
                GUI.Box(new Rect(x-205,12,410,58),GUIContent.none,theme.Card);
                GUI.Label(new Rect(x-193,15,386,52),stats,theme.StatusText);
            }
            bool loading=Loading;
            if(loading || noticeUntil>Time.realtimeSinceStartup)
            {
                float y=loading?Screen.height/k*.72f:78;
                float bob=reduceMotion?0:Mathf.Sin(Time.realtimeSinceStartup*5)*3;
                GUI.Box(new Rect(x-210,y,420,72),GUIContent.none,theme.Shell);
                GUI.Box(new Rect(x-204,y+5,408,58),GUIContent.none,theme.Sheet);
                theme.Icon(new Rect(x-197,y+9+bob,50,48),loading?"iconSlimePink":"iconMailPedia");
                GUI.Label(new Rect(x-138,y+6,334,55),loading?(TranslateStatus(ranch.Status)+"…"):notice,theme.Small);
            }
            GUI.matrix=old;
        }

        private void DrawWaiting()
        {
            GUILayout.Space(32);
            Rect r=GUILayoutUtility.GetRect(320,92);
            float bob=reduceMotion?0:Mathf.Sin(Time.realtimeSinceStartup*5)*5;
            theme.Icon(new Rect(r.center.x-45,r.y+bob,90,90),"iconSlimePink");
            GUILayout.FlexibleSpace();
            GUILayout.Label(L("Ждём ответа Steam…","Waiting for Steam…"),theme.Section);
        }

        private void DrawSettings()
        {
            GUILayout.Label(L("Настройки","Settings"),theme.Title);
            GUILayout.Space(14);
            if(Button("language",L("Язык     Русский","Language     English"),false,GUILayout.Height(46)))
                menuAction=()=>{russified=!russified;PlayerPrefs.SetInt("SRMP.ru",russified?1:0);};
            if(Button("motion",reduceMotion?L("Анимация выключена","Motion off"):L("Анимация включена","Motion on"),false,GUILayout.Height(46)))
                menuAction=ToggleMotion;
            bool isGuest = service != null && service.InLobby && !service.IsHost;
            string dupeLabel = RanchSession.AllowDupe
                ? L("Дюп ключей и предметов: ВКЛ","Key & item duping: ON")
                : L("Дюп ключей и предметов: ВЫКЛ","Key & item duping: OFF");
            if (isGuest)
                GUILayout.Label(dupeLabel + L(" (настройка хоста)"," (host setting)"), theme.Small, GUILayout.Height(26));
            else if (Button("dupe", dupeLabel, RanchSession.AllowDupe, GUILayout.Height(44)))
                menuAction = () =>
                {
                    RanchSession.SetAllowDupe(!RanchSession.AllowDupe);
                    if (ranch != null) ranch.BroadcastDupeSetting();
                };
            GUILayout.Space(8);
            GUILayout.Label(L("Соединение","Connection"),theme.Section);
            if(Button("diagnostics",diagnostics?L("Скрыть статистику","Hide network stats"):L("Показать статистику","Show network stats"),diagnostics,GUILayout.Height(44)))
                menuAction=()=>{diagnostics=!diagnostics;nextStats=0;PlayerPrefs.SetInt("SRMP.stats",diagnostics?1:0);};
            GUILayout.Label(diagnostics && stats!=null?stats:L("Пинг, пропуски пакетов движения, трафик и ошибки во время игры.","Ping, pose packet loss, traffic and errors in game."),theme.Small,GUILayout.Height(60));
            GUILayout.FlexibleSpace();
            if(ranch!=null && ranch.IsRunning && !service.IsHost && Button("resync",L("Получить мир заново","Resync from host"),true,GUILayout.Height(44)))
                menuAction=()=>{ranch.Resync();page=Page.Ranch;};
        }

        private void OpenInvites()
        {
            friends=SteamLobby.OnlineFriends();
            invited.Clear();
            inviteScroll=Vector2.zero;
            page=Page.Invite;
            focusOnOpen=true;
            refreshPeersAt=0;
        }

        private void DrawInvites()
        {
            GUILayout.Label(L("Друзья в Steam","Steam friends"),theme.Title);
            GUILayout.Label(L("Кого позвать на ранчо?","Who should join the ranch?"),theme.Small);
            GUILayout.Space(8);
            inviteScroll=GUILayout.BeginScrollView(inviteScroll,GUILayout.Height(240));
            int shown=0;
            foreach(var pair in friends)
            {
                CSteamID friend=pair.Key;
                if(roster.Exists(m=>m.Id==friend))continue;
                shown++;
                GUILayout.BeginHorizontal(theme.Card);
                DrawFace(friend,false);
                GUILayout.Space(6);
                GUILayout.Label(ShortName(pair.Value,124),theme.Section,GUILayout.Width(126),GUILayout.Height(46));
                bool sent=invited.Contains(friend);
                if(Button("invite-"+friend,sent?L("Отправлено","Sent"):L("Позвать","Invite"),!sent,GUILayout.Width(110),GUILayout.Height(44)) && !sent)
                    menuAction=()=>{if(service.InviteFriend(friend))invited.Add(friend);else service.Invite();};
                GUILayout.EndHorizontal();
                GUILayout.Space(6);
            }
            if(shown==0)GUILayout.Label(L("Нет друзей онлайн вне этого лобби.","No online friends outside this lobby."),theme.Body);
            GUILayout.EndScrollView();
            GUILayout.FlexibleSpace();
            GUILayout.BeginHorizontal();
            if(Button("back",L("Назад","Back"),false,GUILayout.Width(104),GUILayout.Height(46)))menuAction=()=>page=Page.Players;
            GUILayout.Space(8);
            if(Button("overlay",L("Открыть Steam","Open Steam"),true,GUILayout.Height(46)) && service!=null)menuAction=service.Invite;
            GUILayout.EndHorizontal();
        }

        private string ShortName(string value,int width)
        {
            if(string.IsNullOrEmpty(value))return "…";
            int n=Math.Min(48,value.Length);
            value=value.Replace('\n',' ').Replace('\r',' ');
            while(n>0)
            {
                if(char.IsHighSurrogate(value[n-1])){n--;continue;}
                string s=n==value.Length?value:value.Substring(0,n)+"…";
                if(theme.Section.CalcSize(new GUIContent(s)).x<=width)return s;
                n--;
            }
            return "…";
        }

        private void DrawFace(CSteamID id,bool host)
        {
            Rect r=GUILayoutUtility.GetRect(46,46,GUILayout.Width(46),GUILayout.Height(46));
            Texture2D face;
            if(faces.TryGetValue(id,out face) && face!=null)GUI.DrawTexture(r,face);
            else theme.Icon(r,host?"iconSlimePink":"iconSlimeTabby");
        }
        private void CacheFaces()
        {
            if(page!=Page.Invite && page!=Page.Players)return;
            int budget=6;
            foreach(var m in roster)if(budget>0 && LoadFace(m.Id))budget--;
            if(page==Page.Players && !service.InLobby)
                foreach(var member in friendsLobbies.Values){if(budget==0)break;if(LoadFace(member.Id))budget--;}
            if(page==Page.Invite)
                foreach(var id in friends.Keys){if(budget==0)break;if(LoadFace(id))budget--;}
        }
        private bool LoadFace(CSteamID id)
        {
            if(faces.Count>=96 || faces.ContainsKey(id) || !id.IsValid())return false;
            int handle=SteamFriends.GetMediumFriendAvatar(id);
            uint width,height;
            if(handle<=0 || !SteamUtils.GetImageSize(handle,out width,out height) || width==0 || width!=height || width>184)return false;
            int size=(int)width;
            var bytes=new byte[size*size*4];
            if(!SteamUtils.GetImageRGBA(handle,bytes,bytes.Length))return false;
            var pixels=new Color32[size*size];
            for(int y=0;y<size;y++)for(int x=0;x<size;x++)
            {
                int i=(y*size+x)*4;
                float dx=x+.5f-size*.5f,dy=y+.5f-size*.5f;
                byte alpha=(byte)(bytes[i+3]*Mathf.Clamp01(size*.5f-Mathf.Sqrt(dx*dx+dy*dy)));
                pixels[(size-y-1)*size+x]=new Color32(bytes[i],bytes[i+1],bytes[i+2],alpha);
            }
            var face=new Texture2D(size,size,TextureFormat.RGBA32,false){wrapMode=TextureWrapMode.Clamp};
            face.SetPixels32(pixels);
            face.Apply(false,true);
            faces.Add(id,face);
            return true;
        }
        private void ClearFaces()
        {
            foreach(var face in faces.Values)Destroy(face);
            faces.Clear();
        }
    }
}
