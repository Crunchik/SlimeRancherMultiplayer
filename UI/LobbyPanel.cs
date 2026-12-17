using System;
using System.Collections.Generic;
using System.IO;
using Steamworks;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel : MonoBehaviour
    {
        private static readonly ELobbyType[] LobbyTypes = {
            ELobbyType.k_ELobbyTypeFriendsOnly, ELobbyType.k_ELobbyTypePrivate, ELobbyType.k_ELobbyTypePublic
        };

        private SteamLobby service;
        private RanchSession ranch;
        private Dictionary<CSteamID, LobbyMember> friendsLobbies = new Dictionary<CSteamID, LobbyMember>();
        private Vector2 friendsScroll;
        private Vector2 chatScroll;
        private string draft = "";
        private bool visible, wasInLobby, wasJoinable, startedJoining;
        private uint lastChatRevision;
        private string chatNotice;
        private PanelTheme theme;
        private CursorLockMode priorCursor;
        private bool priorCursorVisible, priorForcedCursor, priorUtilityLock;
        private vp_FPInput playerInput;
        private SRInput capturedInput;
        private bool focusOnOpen;
        private readonly List<string> focusOrder = new List<string>();
        private string pendingAction;
        private bool russified;
        private Action menuAction;
        private readonly List<LobbyMember> roster = new List<LobbyMember>();
        private float refreshPeersAt;
        private enum Page { Ranch, Players, Chat, Settings, Invite }
        private Page page;
        private float pageChangedAt, openedAt;
        private Page lastPage;
        private bool reduceMotion;
        private int visibilityIndex;
        private int capacity = 2;
        private ulong launchLobby;
        private bool smoke;
        private bool smokeStarted;
        private float smokeDeadline;
        private SteamLoopbackProbe probe;
        private bool localPreview;
        private bool PreviewMembers { get { return localPreview && page != Page.Ranch; } }
        private static readonly string[] sampleChat = {
            "Mika   ·   Я у загона. Видишь курицу?", "Rin   ·   Да, сейчас поймаю!", "Mika   ·   Давай отнесём её в курятник."
        };
        private bool worldSmoke;
        private bool localIpMode;
        private string localIpLaunch;
        private bool resumeSmoke, stressTest;
        private bool cropTestStarted, cropTestPassed;
        private bool worldSmokeStarted;
        private bool transportTestPassed;
        private string previewPath;
        private int previewFrame;
        private int previewStage;
        private bool previewControlsValid = true;
        private GameObject smokeHen, testSlime;
        private string modelPreview;
        private int modelFrame;
        private RemoteAvatar previewAvatar;
        private WorldFrame previewPose;
        private float modelTime;
        private int testActorsAt;
        private PartyMap previewMap;
        private double mapOpenedAt;
        private int closeMapAt;

        private void Awake()
        {
            string[] args = Environment.GetCommandLineArgs();
            int pack = Array.IndexOf(args, "-srmp-pack");
            if (pack >= 0 && pack + 1 < args.Length && System.Text.RegularExpressions.Regex.IsMatch(args[pack+1], "^[A-F0-9]{16}$"))
                LobbyProtocol.Marker = LobbyProtocol.Protocol + "-" + args[pack+1];
            russified = PlayerPrefs.GetInt("SRMP.ru", Application.systemLanguage == SystemLanguage.Russian ? 1 : 0) != 0;
            reduceMotion = PlayerPrefs.GetInt("SRMP.reduceMotion", 0) != 0;
            diagnostics=PlayerPrefs.GetInt("SRMP.stats",0)!=0;
            LobbyProtocol.TryReadLaunchLobby(args, out launchLobby);
            int preview = Array.IndexOf(args, "-srmp-ui-preview");
            smoke = (Application.isBatchMode || preview >= 0) && Array.IndexOf(args, "-srmp-smoke-lobbies") >= 0;
            if (Array.IndexOf(args, "-srmp-local-host") >= 0) localIpLaunch = "host";
            else if (Array.IndexOf(args, "-srmp-local-join") >= 0) localIpLaunch = "guest";
            worldSmoke = smoke && Array.IndexOf(args, "-srmp-smoke-world") >= 0;
            resumeSmoke = worldSmoke && Array.IndexOf(args, "-srmp-smoke-resume") >= 0;
            if (worldSmoke && preview >= 0 && preview + 1 < args.Length) previewPath = args[preview + 1];
            localPreview = previewPath != null && Array.IndexOf(args,"-srmp-local-preview") >= 0;
            stressTest=localPreview && Array.IndexOf(args,"-srmp-load-test")>=0;
            if (smoke)
            {
                Application.runInBackground = true;
                smokeDeadline = Time.realtimeSinceStartup + (worldSmoke ? 85 : 30);
            }
        }

        private void Update()
        {
            if (smoke)
            {
                try { UpdateSmoke(); }
                catch (Exception error) { EndSmoke(false, error.ToString()); }
                return;
            }
            if (Input.GetKeyDown(KeyCode.F8))
            {
                menuAction=null;
                SetVisible(!visible);
            }
            if (menuAction != null)
            {
                Action apply = menuAction;
                menuAction = null;
                apply();
            }
            if (service != null)
            {
                bool inLobby = service.InLobby;
                if (inLobby || (ranch != null && (ranch.IsRunning || ranch.IsLoading)))
                    Application.runInBackground = true;
                service.ReconnectIfNeeded();
                service.Transport.Poll();
                RanchSession.MenuOpen = visible;
                ranch.Tick(inLobby);
                if (localIpLaunch == "host" && ranch.CanHost)
                {
                    if (ranch.StartHost(false)) localIpLaunch = null;
                }
                else if (localIpLaunch == "guest" && ranch.CanJoin)
                {
                    if (ranch.Join())
                    {
                        localIpLaunch = null;
                        SetVisible(false);
                    }
                }
                UpdateFeedback();
                // Returning from friend search should lead to the actual ranch, including a failed join.
                bool joinable = inLobby && ranch.CanJoin;
                if (inLobby != wasInLobby || (startedJoining && !service.Busy))
                {
                    if (inLobby && !service.IsHost && !visible) SetVisible(true);
                    ClearFaces();
                    friends.Clear();
                    friendsLobbies.Clear();
                    invited.Clear();
                    stats=null;
                    nextStats=0;
                    page = Page.Ranch;
                    focusOnOpen = true;
                    pendingAction = null;
                    startedJoining = false;
                    friendsScroll = chatScroll = Vector2.zero;
                    lastChatRevision = 0;
                    chatNotice = null;
                    draft = "";
                    refreshPeersAt = 0;
                }
                if (joinable && !wasJoinable && page == Page.Ranch)
                {
                    focusOnOpen=true;
                    if(!visible){notice=L("Ранчо открыто. Нажмите F8, чтобы войти.","The ranch is ready. Press F8 to join.");noticeUntil=Time.realtimeSinceStartup+5f;}
                }
                wasInLobby = inLobby;
                wasJoinable = joinable;
                if (visible && Time.realtimeSinceStartup >= refreshPeersAt)
                {
                    roster.Clear();
                    roster.AddRange(service.DescribeMembers());
                    CacheFaces();
                    refreshPeersAt = Time.realtimeSinceStartup + 0.6f;
                }
                return;
            }
            if (!SteamManager.Initialized) return;
            service = new SteamLobby();
            ranch = new RanchSession(service.Transport);
            if (localIpLaunch != null)
            {
                service.StartLoopback(localIpLaunch == "host");
                return;
            }
            if (launchLobby == 0) return;
            SetVisible(true);
            service.Join(new CSteamID(launchLobby));
            launchLobby = 0;
        }

        private void UpdateSmoke()
        {
            if (Time.realtimeSinceStartup >= smokeDeadline)
            {
                EndSmoke(false, "timed out waiting for Steam, lobby creation, or packet receipt");
                return;
            }
            if (localPreview)
            {
                if (previewPath == null) { UpdateWorldSmoke(); return; }
                if (!Levels.isMainMenu()) return;
                if (previewFrame == 0)
                {
                    roster.Add(new LobbyMember{Name="Mika", IsLocal=true, IsHost=true});
                    roster.Add(new LobbyMember{Name="Rin", Ping=38});
                    int width=1600, height=900;
                    var args=Environment.GetCommandLineArgs();
                    int ix=Array.IndexOf(args,"-screen-width"), iy=Array.IndexOf(args,"-screen-height");
                    if(ix>=0 && iy>=0 && ix+1<args.Length && iy+1<args.Length)
                    {
                        int w,h;
                        if(int.TryParse(args[ix+1],out w) && int.TryParse(args[iy+1],out h)
                            && w>=800 && h>=600 && w<=4096 && h<=4096) { width=w; height=h; }
                    }
                    Screen.SetResolution(width,height,false);
                    SetVisible(true);
                    previewFrame=Time.frameCount+22;
                }
                if (Time.frameCount < previewFrame) return;
                if (previewStage < 7)
                {
                    if (previewStage == 3 && (!focusOrder.Contains("new") || !focusOrder.Contains("resume") || !focusOrder.Contains("invite")))
                        throw new Exception("missing host controls");
                    if (previewStage == 4 && !focusOrder.Contains("join-ranch")) throw new Exception("missing guest controls");
                    if (page == Page.Chat && (!focusOrder.Contains("chat") || !focusOrder.Contains("send")))
                        throw new Exception("missing chat controls");
                    ScreenCapture.CaptureScreenshot(previewPath + (previewStage==0 ? "" : "."+previewStage+".png"));
                    previewFrame=Time.frameCount+8;
                    StartCoroutine(AfterPreviewFrame(()=> {
                        previewStage++;
                        page=previewStage<3 ? (Page)previewStage : previewStage==5 ? Page.Settings : previewStage==6 ? Page.Invite : Page.Ranch;
                        focusOnOpen=true;
                    }));
                    return;
                }
                SetVisible(false);
                modelPreview=previewPath+".actors.png";
                previewPath=null;
                return;
            }
            if (transportTestPassed)
            {
                if (previewPath != null) { UpdatePreview(); return; }
                UpdateWorldSmoke();
                return;
            }
            if (!SteamManager.Initialized) return;
            if (!smokeStarted)
            {
                Debug.Log("[SRMP SMOKE] InfiniDrone=" + SRML.SRModLoader.IsModPresent("infinidrone")
                    + " SteamInputFix=" + SRML.SRModLoader.IsModPresent("neo.steam-input-fix") + " pack=" + LobbyProtocol.Marker);
                smokeStarted = true;
                service = new SteamLobby();
                service.Create(ELobbyType.k_ELobbyTypePrivate, 2);
                return;
            }
            if (service.Busy) return;
            if (!service.InLobby || service.MemberCount != 1)
            {
                EndSmoke(false, service.Status);
                return;
            }
            if (!service.Transport.IsListening)
            {
                EndSmoke(false, "lobby created, but the P2P listener did not start");
                return;
            }

            if (probe == null)
            {
                probe = new SteamLoopbackProbe();
                if (!probe.Start()) EndSmoke(false, "could not send a reliable packet through a local Steam socket pair");
                return;
            }
            bool valid;
            if (!probe.Poll(out valid)) return;
            if (valid && worldSmoke)
            {
                if (previewPath == null) service.Leave();
                transportTestPassed = true;
                return;
            }
            service.Leave();
            EndSmoke(valid, valid ? "private Steam lobby, P2P listener, and reliable loopback packet"
                : "Steam delivered an invalid loopback packet");
        }

        private void UpdatePreview()
        {
            if (previewFrame == 0)
            {
                Screen.SetResolution(1600, 900, false);
                ranch = new RanchSession(service.Transport);
                SetVisible(true);
                previewFrame = Time.frameCount + 20;
            }
            if (Time.frameCount < previewFrame) return;
            if (previewStage == 0)
            {
                previewControlsValid &= focusOrder.Contains("new") && focusOrder.Contains("invite");
                ScreenCapture.CaptureScreenshot(previewPath);
                menuAction = () => { page = Page.Players; roster.AddRange(service.DescribeMembers()); CacheFaces(); };
            }
            else if (previewStage == 1)
            {
                CacheFaces();
                Debug.Log("[SRMP SMOKE] cached Steam portraits="+faces.Count);
                previewControlsValid &= roster.Count == 1 && roster[0].IsHost && roster[0].IsLocal;
                menuAction = () => page = Page.Chat;
            }
            else if (previewStage == 2)
            {
                previewControlsValid &= focusOrder.Contains("send") && focusOrder.Contains("chat");
                menuAction = () => { service.Leave(); page = Page.Ranch; };
            }
            else if (previewStage == 3)
            {
                previewControlsValid &= focusOrder.Contains("create") && focusOrder.Contains("friends");
                ScreenCapture.CaptureScreenshot(previewPath + ".create.png");
                menuAction = () => page = Page.Players;
            }
            if (menuAction != null)
            {
                Action apply = menuAction;
                menuAction = null;
                // Screenshot capture reads the rendered frame at the end of this frame.
                StartCoroutine(AfterPreviewFrame(apply));
            }
            previewStage++;
            previewFrame = Time.frameCount + 8;
            if (previewStage < 5) return;
            if (!previewControlsValid) { EndSmoke(false, "menu smoke did not find the ranch, roster or chat controls"); return; }
            Debug.Log("[SRMP SMOKE] Ranch, player roster and chat rendered with expected controls");
            SetVisible(false);
            service.Leave();
            modelPreview = previewPath + ".actors.png";
            previewPath = null;
        }

        private static System.Collections.IEnumerator AfterPreviewFrame(Action apply)
        {
            yield return new WaitForEndOfFrame();
            apply();
        }

        private void UpdateWorldSmoke()
        {
            if (!MultiplayerProfile.Isolated)
            {
                EndSmoke(false, "the game's profile has not been redirected");
                return;
            }
            if (GameContext.Instance == null || GameContext.Instance.AutoSaveDirector == null) return;
            AutoSaveDirector director = GameContext.Instance.AutoSaveDirector;
            if (!worldSmokeStarted)
            {
                if (!Levels.isMainMenu() || director.IsLoadingGame()) return;
                worldSmokeStarted = true;
                if (resumeSmoke)
                {
                    var continuation = director.GetSaveToContinue();
                    if (continuation == null) { EndSmoke(false, "no ranch to resume in the test profile"); return; }
                    director.BeginLoad(continuation.name, continuation.saveName, () => EndSmoke(false, "saved ranch failed to load"));
                }
                else RanchSession.LoadNew(director, () => EndSmoke(false, "new ranch failed to load"));
                return;
            }
            if (director.IsLoadingGame() || Levels.isMainMenu() || SceneContext.Instance == null || SceneContext.Instance.Player == null
                || FindObjectOfType<IntroUI>() != null) return;
            SceneContext scene = SceneContext.Instance;
            Vector3 position = scene.Player.transform.position;
            if (testActorsAt == 0)
            {
                TestCoopWorld(scene);
                GameObject prefab = GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.HEN);
                smokeHen = SRBehaviour.InstantiateActor(prefab, scene.RegionRegistry.GetCurrentRegionSetId(),
                    position + Vector3.up * 6f + Vector3.right * 3f, Quaternion.identity);
                if (modelPreview != null)
                    testSlime = SRBehaviour.InstantiateActor(GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.PINK_SLIME),
                        scene.RegionRegistry.GetCurrentRegionSetId(),position+Vector3.up*6+Vector3.left*3,Quaternion.identity);
                testActorsAt = Time.frameCount + 8;
                return;
            }
            if (Time.frameCount < testActorsAt) return;
            if(stressTest)
            {
                Stress(scene);
                return;
            }
#if SRMP_PAIR_TEST
            if (PairProbe(scene)) return;
#endif
            if (localPreview && !resumeSmoke && !cropTestPassed)
            {
                if (!cropTestStarted) { cropTestStarted = true; StartCoroutine(ProbeGuestHarvest(scene)); }
                return;
            }
            if (modelPreview != null)
            {
                if (modelFrame == 0)
                {
                    var eye = Camera.main.transform;
                    var center = eye.position + eye.forward*3.4f;
                    Vector3 feet = center - Vector3.up + eye.right*0.22f;
                    TestMotion();
                    if(localPreview && !resumeSmoke)TestFeeding(scene);
                    previewAvatar = new RemoteAvatar("Rancher");
                    modelTime = Time.realtimeSinceStartup;
                    previewPose = new WorldFrame { X=feet.x,Y=feet.y,Z=feet.z,Yaw=eye.eulerAngles.y+218,
                        Pitch=6, Flags=PoseFlags.Jetpack|PoseFlags.Vacuuming };
                    previewAvatar.Apply(previewPose,modelTime);
                    EntityMirrors.CreateVisual(smokeHen,Identifiable.Id.HEN).transform.SetPositionAndRotation(
                        center - eye.right*.68f - eye.forward*1.35f - Vector3.up*.39f,Quaternion.Euler(0,eye.eulerAngles.y+158,0));
                    EntityMirrors.CreateVisual(testSlime,Identifiable.Id.PINK_SLIME).transform.SetPositionAndRotation(
                        center - eye.right*1.96f,Quaternion.Euler(0,eye.eulerAngles.y+185,0));
                    if (localPreview) MultiplayerProfile.SmokeInput = true;
                    modelFrame=Time.frameCount+22;
                    return;
                }
                int step = Time.frameCount - modelFrame;
                Vector3 travel = Camera.main.transform.right * .025f;
                if (step <= 0)
                {
                    if (step%3==0)
                    {
                        previewPose.X += travel.x*3;
                        previewPose.Z += travel.z*3;
                        previewPose.VX = travel.x*60;
                        previewPose.VZ = travel.z*60;
                        previewPose.Stamp = (uint)((22+step)*1000/60);
                        previewAvatar.Apply(previewPose,modelTime+(22+step)/60f);
                    }
                    previewAvatar.Interpolate(1f/60f,modelTime+(22+step)/60f);
                }
                if (step < 0) return;
                var activeVac = scene.Player.GetComponentInChildren<WeaponVacuum>(true);
                if (Time.frameCount == modelFrame)
                {
                    var exhaust = GameObject.Find("SRMP jet");
                    if (exhaust==null || !exhaust.GetComponent<LineRenderer>().enabled) throw new Exception("missing jet thrust");
                    Debug.Log("[SRMP SMOKE] remote jetpack active");
                    var remote = GameObject.Find("RemoteVacCone");
                    if (remote == null || remote.GetComponentInChildren<Animator>() == null)
                        throw new Exception("remote suction effect missing");
                    var localAnimator = (Animator)HarmonyLib.AccessTools.Field(typeof(WeaponVacuum),"vacAnimator").GetValue(activeVac);
                    if (localPreview && (!activeVac.InVacMode() || !activeVac.vacFX.activeInHierarchy ||
                        localAnimator == null || !localAnimator.GetBool("vacMode") || !localAnimator.GetBool("active")))
                        throw new Exception("guest held input failed to start suction");
                    var model = GameObject.Find("SRMP player").transform;
                    var aim = Quaternion.AngleAxis(previewPose.Pitch,model.right) * model.forward;
                    if (Vector3.Dot(aim,remote.transform.parent.forward) < .98f)
                        throw new Exception("vacuum direction does not follow aim");
                    Debug.Log("[SRMP SMOKE] remote cone aimed and animated, local vacuum active=" + activeVac.InVacMode());
                    ScreenCapture.CaptureScreenshot(modelPreview);
                    return;
                }
                if (step==1)
                {
                    previewPose.Yaw = Camera.main.transform.eulerAngles.y + 35f;
                    previewPose.Flags = PoseFlags.Jetpack;
                    previewPose.Y += .36f;
                    previewPose.Stamp += 800;
                    previewPose.VX=previewPose.VZ=0f;
                    MultiplayerProfile.SmokeInput=false;
                    previewAvatar.Apply(previewPose,Time.realtimeSinceStartup);
                    previewAvatar.Interpolate(.016f,Time.realtimeSinceStartup+.2f);
                }
                if (step==3) ScreenCapture.CaptureScreenshot(modelPreview+".jet.png");
                if (step < 4) return;
                previewAvatar.Interpolate(1f/60f, Time.realtimeSinceStartup+1f);
                if (step==4)
                {
                    for(int i=0;i<12;i++) previewAvatar.Interpolate(1f/60f,modelTime+1f+i/60f);
                    if (GameObject.Find("SRMP jet").GetComponent<LineRenderer>().enabled)
                        throw new Exception("Jet thrust stuck after lost packets");
                    Debug.Log("[SRMP SMOKE] jetpack faded out");
                }
                if (GameObject.Find("RemoteVacCone") != null) throw new Exception("remote suction stuck after lost packets");
                if (localPreview && closeMapAt==0)
                {
                    MultiplayerProfile.SmokeInput = false;
                    if (Time.frameCount < modelFrame+8) return;
                    var releasedAnimator = (Animator)HarmonyLib.AccessTools.Field(typeof(WeaponVacuum),"vacAnimator").GetValue(activeVac);
                    if (activeVac.InVacMode() || activeVac.vacFX.activeInHierarchy || releasedAnimator.GetBool("vacMode"))
                        throw new Exception("guest suction stuck after release");
                    MultiplayerProfile.SmokeInput = null;
                }
                if(localPreview && closeMapAt==0)
                {
                    RanchSession.MapTest(true);
                    mapOpenedAt=scene.TimeDirector.WorldTime();
                    Map.Instance.OpenMap(ZoneDirector.Zone.NONE);
                    previewPose.Flags=PoseFlags.Grounded;
                    previewPose.X=position.x+48;previewPose.Z=position.z+24;
                    previewAvatar.Apply(previewPose,Time.realtimeSinceStartup);
                    previewMap=new PartyMap();
                    previewMap.Draw(Map.Instance.mapUI,new Dictionary<ulong,RemoteAvatar>{{77,previewAvatar}});
                    closeMapAt=Time.frameCount+24;
                    return;
                }
                if(localPreview)
                {
                    if(Time.frameCount<closeMapAt)return;
                    if(Time.frameCount==closeMapAt)
                    {
                        if(scene.TimeDirector.WorldTime()<=mapOpenedAt)throw new Exception("world paused with map open");
                        ScreenCapture.CaptureScreenshot(modelPreview+".map.png");
                        Debug.Log("[SRMP SMOKE] world clock advanced during map");
                        return;
                    }
                    previewMap.Clear();
                    GameplayMenus.ToggleMapOnPress(Map.Instance,false);
                    if(GameplayMenus.ToggleMapOnPress(Map.Instance,true))
                        throw new Exception("map binding did not close the open map");
                    Debug.Log("[SRMP SMOKE] map closes on its opening control");
                    RanchSession.MapTest(false);
                }
                previewAvatar.Remove();
                previewAvatar=null;
                modelPreview=null;
            }
            var sample = new WorldFrame { Kind = WorldMessage.Pose, Session = 1, Player = 2, Sequence = 1,
                X = position.x + 2, Y = position.y, Z = position.z, Yaw = 45, VX = 1.5f, VY = 0f, VZ = -0.5f,
                Pitch = -12, Flags = PoseFlags.Grounded | PoseFlags.Vacuuming };
            WorldFrame decoded;
            if (!WorldFrame.TryDecode(WorldFrame.Encode(sample), out decoded))
            {
                EndSmoke(false, "player state encoding failed in the ranch");
                return;
            }
            var avatar = new RemoteAvatar("Local test");
            float sampleNow = Time.realtimeSinceStartup;
            avatar.Apply(decoded, sampleNow);
            avatar.Interpolate(0.1f, sampleNow + 0.04f);
            avatar.Remove();
            Debug.Log("[SRMP SMOKE] loaded guest profiles="+GuestBag.All.Count);
            if (!TestHenSnapshot(smokeHen))
            {
                EndSmoke(false, "host hen snapshot, replica, or pull check failed");
                return;
            }
            if (!TestCoop(scene))
            {
                EndSmoke(false, "host coop could not be applied to a ranch plot");
                return;
            }
            if (!TestGarden(scene))
            {
                EndSmoke(false, "host garden crop could not be applied to a ranch plot");
                return;
            }
            if (!TestDoor(scene))
            {
                EndSmoke(false, "host door state could not be applied");
                return;
            }
            GuestBag restoredBag;
            if (resumeSmoke && (!GuestBag.All.TryGetValue(1,out restoredBag) || restoredBag.State(1,Identifiable.Id.HEN).Count!=1))
                throw new Exception("saved guest inventory did not survive reload");
            if (GuestBag.All.TryGetValue(1,out restoredBag))
                Debug.Log("[SRMP SMOKE] Restored test hen count="+restoredBag.State(1,Identifiable.Id.HEN).Count);
            var heldBag=new GuestBag();
            heldBag.Claim(1234,Identifiable.Id.HEN);
            GuestBag.All[1]=heldBag;
            bool saved = director.SaveAllNow() && Directory.GetFiles(MultiplayerProfile.ActiveDirectory, "*.sav").Length != 0;
            EndSmoke(saved, saved ? (resumeSmoke ? "isolated save reopened" : "new world loaded") +
                ", remote avatar created, host hen mirrored and pulled, coop and garden applied; isolated game saved" + (localPreview ? "; local test only" : "; Steam loopback passed")
                : "isolated world save failed");
        }

        private readonly EntityMirrors stressMirrors=new EntityMirrors();
        private int stressFrames,stressBytes,stressSlimes;
        private float stressStart,stressNext;
        private readonly System.Diagnostics.Stopwatch stressClock=new System.Diagnostics.Stopwatch();
        private void Stress(SceneContext scene)
        {
            float now=Time.realtimeSinceStartup;
            var center=scene.Player.transform.position;
            if(stressStart==0)
            {
                var prefab=GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.PINK_SLIME);
                for(int i=0;i<100;i++)
                {
                    var p=center+new Vector3((i%10-5)*1.3f,4f,(i/10-5)*1.3f);
                    SRBehaviour.InstantiateActor(prefab,scene.RegionRegistry.GetCurrentRegionSetId(),p,Quaternion.identity);
                }
                stressStart=now+1;
                return;
            }
            if(now<stressStart)return;
            stressFrames++;
            if(now<stressNext)return;
            stressNext=now+.075f;
            stressClock.Start();
            stressMirrors.BuildSnapshot(scene,45,2,center,packet=>{
                stressBytes+=packet.Length;
                EntityFrame frame;
                if(!EntityFrame.TryDecode(packet,out frame))throw new Exception("stress decode");
                foreach(var e in frame.Records)if(Identifiable.IsSlime((Identifiable.Id)e.Species))stressSlimes++;
            });
            stressClock.Stop();
            float duration=now-stressStart;
            if(duration<15)return;
            EndSmoke(stressSlimes>=100,"100 spawned slimes, "+stressSlimes+" slime records, "+stressBytes+
                " bytes, capture+codec "+stressClock.ElapsedMilliseconds+" ms over "+duration+" s, "+(stressFrames/duration)+" fps");
        }

        private void TestCoopWorld(SceneContext scene)
        {
            RanchSession.ProbeTime(scene.TimeDirector);
            RanchSession.ProbeSharedAchievement(scene);
            if(!Application.isBatchMode)
            {
                var cursorDriver=scene.Player.GetComponentInChildren<vp_FPInput>();
                if(cursorDriver==null)throw new Exception("no gameplay cursor driver");
                var old=cursorDriver.MouseCursorForced;
                SetVisible(true);
                if(!cursorDriver.MouseCursorForced || vp_Utility.LockCursor)
                    throw new Exception("game still captures the overlay mouse");
                SetVisible(false);
                if(cursorDriver.MouseCursorForced!=old)throw new Exception("cursor state did not restore");
                var tabby=Identifiable.Id.TABBY_SLIME;
                var loaded=EntityMirrors.CreateVisual(GameContext.Instance.LookupDirector.GetPrefab(tabby),tabby);
                if(loaded.GetComponentInChildren<SpriteRenderer>()!=null ||
                    loaded.transform.Find("SRMP model/SRMP 3D placeholder")!=null || loaded.GetComponentInChildren<SkinnedMeshRenderer>()==null)
                    throw new Exception("Tabby did not use a game mesh");
                Debug.Log("[SRMP SMOKE] tabby face change="+loaded.GetComponent<ReplicaResources>().SetExpression(15));
                Destroy(loaded);
                Debug.Log("[SRMP SMOKE] Tabby prefab built its 3D appearance; F8 cursor acquired and restored");
                foreach (var species in new[] { Identifiable.Id.PINK_SLIME, Identifiable.Id.ROCK_SLIME,
                    Identifiable.Id.TABBY_SLIME, Identifiable.Id.PINK_TABBY_LARGO })
                {
                    var model = EntityMirrors.CreateVisual(GameContext.Instance.LookupDirector.GetPrefab(species), species);
                    try
                    {
                        var body = model.transform.Find("SRMP model");
                        var mesh = body.GetComponentInChildren<SkinnedMeshRenderer>();
                        if (mesh == null || body.Find("SRMP 3D placeholder") != null)
                            throw new Exception("Missing game mesh for " + species);
                        var source = body.GetComponentInChildren<SlimeAppearanceApplicator>();
                        var rig = model.GetComponent<ReplicaResources>().Rig;
                        var pose = SlimeReplicaRig.Capture(source.transform, source);
                        if (rig == null || pose == null) throw new Exception("Missing replicated rig for " + species);
                        pose[0] = 60;
                        pose[1] = 38;
                        pose[2] = 48;
                        rig.SetPose(pose);
                        rig.Render(0f);
                        if (Mathf.Abs(body.GetChild(0).localScale.x - 1.25f) > .01f || model.transform.localScale != Vector3.one)
                            throw new Exception("Slime rig scale did not apply independently for " + species);
                    }
                    finally { Destroy(model); }
                }
                Debug.Log("[SRMP SMOKE] pink, rock, tabby and largo use native skeletons and apply replicated scale");
            }
            var position=scene.Player.transform.position;
            var remote=new RemoteAvatar("Coop");
            remote.Apply(new WorldFrame{X=position.x+2,Y=position.y,Z=position.z,Region=0},Time.realtimeSinceStartup);
            var slime=EntityMirrors.CreateVisual(GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.PINK_SLIME),Identifiable.Id.PINK_SLIME);
            slime.transform.position=position+Vector3.up*3;
            Physics.SyncTransforms();
            var sphere=slime.GetComponent<SlimeHull>().Shape;
            var controller=scene.Player.GetComponent<CharacterController>();
            if(controller==null || Physics.GetIgnoreLayerCollision(controller.gameObject.layer,0) || sphere==null || sphere.isTrigger ||
                remote.Hitbox.isTrigger || remote.Hitbox.bounds.size.y<1 || sphere.bounds.size.x<.2f)
                throw new Exception("invalid contact layer or shape");
            var probe = new GameObject("SRMP collision test") {layer=controller.gameObject.layer};
            var testController=probe.AddComponent<CharacterController>();
            testController.height=controller.height;
            testController.stepOffset=controller.stepOffset;
            testController.skinWidth=controller.skinWidth;
            testController.radius=controller.radius;
            testController.center=controller.center;
            var high=position+Vector3.up*28;
            remote.Apply(new WorldFrame{X=high.x+2,Y=high.y,Z=high.z},Time.realtimeSinceStartup);
            slime.transform.position=high+Vector3.left*2+Vector3.up*.6f;
            slime.GetComponent<SlimeHull>().Move();
            Physics.SyncTransforms();
            foreach(int side in new[]{1,-1})
            {
                probe.transform.position=high;
                Physics.SyncTransforms();
                for(int n=0;n<16;n++)testController.Move(Vector3.right*(side*.25f));
                Debug.Log("[SRMP SMOKE] controller travel="+(probe.transform.position-high)+" step="+controller.stepOffset+" slime="+sphere.bounds);
                if(Mathf.Abs(probe.transform.position.x-high.x)>1.95f)throw new Exception("controller walked through "+side);
            }
            Destroy(probe);
            Debug.Log("[SRMP SMOKE] controller blocked in both directions");
            Debug.Log("[SRMP SMOKE] solid remote player and slime, layer="+controller.gameObject.layer+" player center="+controller.center);
            if(!Application.isBatchMode)
            {
                var ui=Map.Instance.mapUI;
                var point=PartyMap.Project(ui,new Vector3(89.3f,0,-144.5f),false);
                var pin=PartyMap.Pin(ui.mapMarkerSection.transform,"Coop");
                pin.anchoredPosition=point;
                if((point-new Vector2(2468,-2532)).magnitude>2)throw new Exception("map projection "+point);
                Debug.Log("[SRMP SMOKE] map pin projected at "+point);
                Destroy(pin.gameObject);
            }
            remote.Remove();
            Destroy(slime);
            bool found=false;
            var loader=new GuestRegions();
            var list=scene.RegionRegistry.GetRegions(scene.RegionRegistry.GetCurrentRegionSetId());
            foreach(var region in list)
            {
                if(region==null || region.root==null || !region.Hibernated || !region.Proxied ||
                    (region.bounds.center-position).sqrMagnitude<10000 || region.bounds.size.sqrMagnitude<1)continue;
                loader.Begin(scene);
                loader.Include(scene,region.bounds.center);
                loader.Include(scene,region.bounds.center);
                loader.Commit();
                if(region.Hibernated || region.Proxied)throw new Exception("guest region still asleep");
                loader.Clear();
                if(!region.Hibernated || !region.Proxied)throw new Exception("guest region reference leaked");
                Debug.Log("[SRMP SMOKE] woke remote region at "+(region.bounds.center-position).magnitude+" and released both references");
                found=true;
                break;
            }
            if(!found)throw new Exception("no eligible distant region");
            var player=scene.PlayerState;
            var id=PlayerState.Upgrade.AMMO_1;
            if(!player.HasUpgrade(id))
            {
                var model=scene.GameModel.GetPlayerModel();
                int cost=GameContext.Instance.LookupDirector.GetUpgradeDefinition(id).Cost;
                model.currency=cost+100;
                if(!RanchSession.Purchase(player,id) || RanchSession.Purchase(player,id) || model.currency!=100 || model.maxAmmo!=30)
                    throw new Exception("duplicate or missing upgrade");
            }
            TeamFrame copy;
            if(!TeamFrame.TryDecode(RanchSession.Team(scene,1).Encode(),false,out copy) || (copy.Owned&(1u<<6))==0)
                throw new Exception("guest upgrade missing");
            var original=copy;
            copy.Maps^=2;
            copy.Keys++;
            copy.Weather=(byte)(1-copy.Weather);
            RanchSession.ApplyTeam(scene,copy);
            if(!RanchSession.Team(scene,1).SameWorld(copy))throw new Exception("guest environment mismatch");
            RanchSession.ApplyTeam(scene,original);
            Debug.Log("[SRMP SMOKE] keys, maps and weather applied and restored");
            var bag=new GuestBag();
            for(int i=0;i<30;i++)if(!bag.Claim(700+i,Identifiable.Id.HEN))throw new Exception("upgraded capacity");
            if(bag.Claim(730,Identifiable.Id.HEN))throw new Exception("overfilled bag");
            Debug.Log("[SRMP SMOKE] shared AMMO_1, 30 accepted, 31 rejected");
        }

        private static void TestMotion()
        {
            var aim = new Ray(Vector3.zero,Vector3.forward);
            if (!float.IsPositiveInfinity(EntityMirrors.AimScore(aim,Vector3.back))
                || !float.IsPositiveInfinity(EntityMirrors.AimScore(aim,Vector3.right))
                || EntityMirrors.AimScore(aim,Vector3.forward*3f) >= EntityMirrors.AimScore(aim,new Vector3(.35f,0f,1f)))
                throw new Exception("vacuum target selection ignores aim");
            var track = new MotionTrack(.085f);
            for (int i=0;i<5;i++)
                track.Push(unchecked((uint)(i*50-75)), i<1 ? 2f : 2.2f,
                    Vector3.right*(.25f*i), Quaternion.Euler(0,350+i*5,0), Vector3.right*5);
            Vector3 p;
            Quaternion q;
            float last = -1;
            for (int i=0; i<30; i++)
            {
                track.Sample(2.2f+i*.01f,out p,out q);
                if (p.x < last || (last>=0 && p.x-last>.061f) || p.x>1.16f || Quaternion.Angle(q,Quaternion.identity)>11f)
                    throw new Exception("unstable motion after delivery burst");
                last=p.x;
            }
            if (last<1f) throw new Exception("missing pose");
            track.Push(176,2.52f,Vector3.forward*18,Quaternion.identity,Vector3.zero);
            track.Sample(2.52f,out p,out q);
            if (p.z!=18f) throw new Exception("teleport did not reset the track");
            Debug.Log("[SRMP SMOKE] burst, wrapped clock, yaw, packet loss and teleport passed");
        }

        private System.Collections.IEnumerator ProbeGuestHarvest(SceneContext scene)
        {
            foreach (var above in new[]{true,false})
            foreach (var produceId in new[]{Identifiable.Id.CARROT_VEGGIE,Identifiable.Id.POGO_FRUIT})
            {
                var origin = scene.Player.transform.position + Vector3.up * 9f;
                var support = new GameObject("SRMP crop fixture");
                support.transform.position = origin;
                support.AddComponent<Rigidbody>().isKinematic = true;
                var joint = support.AddComponent<FixedJoint>();
                var food = SRBehaviour.InstantiateActor(GameContext.Instance.LookupDirector.GetPrefab(produceId),
                    scene.RegionRegistry.GetCurrentRegionSetId(), origin, Quaternion.identity);
                yield return null;
                var crop = food.GetComponent<ResourceCycle>();
                var body = food.GetComponent<Rigidbody>();
                long id = Identifiable.GetActorId(food);
                crop.Attach(joint, null, null);
                var mirrors = new EntityMirrors();
                var bag = new GuestBag();
                if (mirrors.Pull(scene,id,origin,bag)) { EndSmoke(false,"unripe crop was accepted"); yield break; }
                crop.ImmediatelyRipen(1f);
                var client = new EntityMirrors {TestHostScene=true};
                var eye = origin + Vector3.right*1.6f + Vector3.up*(above ? 3.8f : -3.8f);
                // Point at a blocked fruit with another visible at the edge of the cone.
                var blockedPoint = origin + Vector3.forward*.85f;
                var ray = new Ray(eye,(blockedPoint-eye).normalized);
                var block = new GameObject("SRMP branch fixture");
                block.transform.position=Vector3.Lerp(eye,blockedPoint,.65f);
                block.AddComponent<SphereCollider>().radius=.17f;
                var mount=new GameObject("SRMP second stem");
                mount.transform.position=blockedPoint;
                mount.AddComponent<Rigidbody>().isKinematic=true;
                var blocked=SRBehaviour.InstantiateActor(GameContext.Instance.LookupDirector.GetPrefab(produceId),
                    scene.RegionRegistry.GetCurrentRegionSetId(),blockedPoint,Quaternion.identity);
                yield return null;
                var blockedCrop=blocked.GetComponent<ResourceCycle>();
                blockedCrop.Attach(mount.AddComponent<FixedJoint>(),null,null);
                blockedCrop.ImmediatelyRipen(1f);
                long blockedId=Identifiable.GetActorId(blocked);
                int denied=0;
                float start = Time.realtimeSinceStartup;
                int attempts=0, matched=0, acted=0;
                var selectedIds=new long[EntityMirrors.PullLimit];
                while (Time.realtimeSinceStartup-start < 4f && food != null && bag.Changed==Identifiable.Id.NONE)
                {
                    mirrors.BuildSnapshot(scene,55,3,eye,packet=>{
                        EntityFrame frame;
                        if (!EntityFrame.TryDecode(packet,out frame)) throw new Exception("Crop snapshot invalid");
                        client.Receive(frame,scene);
                    },attempts==0);
                    client.Tick(scene);
                    int selectedCount=client.FindPullTargets(scene.PlayerState.Ammo,ray,selectedIds);
                    attempts++;
                    for(int i=0;i<selectedCount;i++)
                    {
                        long selected=selectedIds[i];
                        if (selected==blockedId)
                        {
                            if (mirrors.Pull(scene,selected,eye-Vector3.up*1.1f,bag))
                            { EndSmoke(false,"harvest through obstacle"); yield break; }
                            denied++;
                            continue;
                        }
                        if(selected!=id) continue;
                        matched++;
                        client.MarkPull(selected,Time.realtimeSinceStartup);
                        if(mirrors.Pull(scene,selected,eye-Vector3.up*1.1f,bag)) acted++;
                    }
                    float next = Time.realtimeSinceStartup+.06f;
                    do {
                        mirrors.ExpireHarvests(Time.realtimeSinceStartup);
                        mirrors.UpdateVacuumPulls(Time.realtimeSinceStartup);
                        yield return null;
                    } while(Time.realtimeSinceStartup<next);
                }
                // Even if the reliable capture reply is still in flight, a full snapshot
                // without the actor must release its aim slot immediately.
                client.MarkPull(id,Time.realtimeSinceStartup);
                mirrors.BuildSnapshot(scene,55,3,eye,packet=>{
                    EntityFrame f;
                    if(!EntityFrame.TryDecode(packet,out f))throw new Exception("Invalid removal snapshot");
                    client.Receive(f,scene);
                },true);
                int remaining=client.FindPullTargets(scene.PlayerState.Ammo,ray,selectedIds);
                for (int j=0;j<remaining;j++) if(selectedIds[j]==id)
                    throw new Exception("Removed crop still occupies a vacuum slot");
                client.Clear();
                Destroyer.DestroyActor(blocked,"end blocked harvest test");
                Destroy(mount);
                Destroy(block);
                if (denied==0) { EndSmoke(false,"blocked fruit was never targeted"); yield break; }
                Debug.Log("[SRMP SMOKE] aimed "+produceId+" blocked="+denied+" above="+above+" requests="+attempts+" targeted="+matched+" acted="+acted+" collected="+bag.Changed);
                if (bag.Changed!=produceId)
                {
                    EndSmoke(false,"aimed harvest did not enter guest inventory");
                    yield break;
                }
                var update = bag.State(1,produceId);
                update.Actor=id;
                var tutorial=scene.TutorialDirector;
                var tracker=HarmonyLib.AccessTools.Field(typeof(TutorialDirector),"currTracker");
                var trackers=(System.Collections.IDictionary)HarmonyLib.AccessTools.Field(typeof(TutorialDirector),"trackers").GetValue(tutorial);
                var vacTracker=trackers[TutorialDirector.Id.VACCING];
                var endTime=HarmonyLib.AccessTools.Field(vacTracker.GetType(),"endTime");
                var previous=tracker.GetValue(tutorial);
                object previousTime=endTime.GetValue(vacTracker);
                tracker.SetValue(tutorial,vacTracker);
                endTime.SetValue(vacTracker,float.PositiveInfinity);
                bool added=GuestBag.Apply(scene.PlayerState.Ammo,update);
                RanchSession.ApplyGuestCapture(mirrors,scene,update);
                bool finished=!float.IsPositiveInfinity((float)endTime.GetValue(vacTracker));
                endTime.SetValue(vacTracker,previousTime);
                tracker.SetValue(tutorial,previous);
                if (added) scene.PlayerState.Ammo.Decrement(produceId,1);
                Destroy(support);
                if (!added || !finished) { EndSmoke(false,"guest inventory or vacuum tutorial failed"); yield break; }
                Debug.Log("[SRMP SMOKE] ripe attached "+produceId+" detached; guest inventory and tutorial countdown confirmed");
                var shotTracker = trackers[TutorialDirector.Id.SHOOTING];
                var shotEnd = HarmonyLib.AccessTools.Field(shotTracker.GetType(), "endTime");
                object oldShotEnd = shotEnd.GetValue(shotTracker);
                bool credited;
                try
                {
                    tracker.SetValue(tutorial, shotTracker);
                    shotEnd.SetValue(shotTracker, float.PositiveInfinity);
                    RanchSession.ApplyGuestTutorial(scene, new WorldFrame { Kind = WorldMessage.TutorialCorral });
                    credited = !float.IsPositiveInfinity((float)shotEnd.GetValue(shotTracker));
                }
                finally
                {
                    shotEnd.SetValue(shotTracker, oldShotEnd);
                    tracker.SetValue(tutorial, previous);
                }
                if (!credited) { EndSmoke(false, "guest corral tutorial did not complete"); yield break; }
                Debug.Log("[SRMP SMOKE] guest corral confirmation started the native shooting tutorial countdown");
            }
            var wake = new GuestRegions();
            wake.Begin(scene);
            foreach(var target in Resources.FindObjectsOfTypeAll<GordoEat>())
                if(target.gameObject.scene.IsValid() && target.name.ToLowerInvariant().Contains("tabby"))
                    wake.Include(scene,target.transform.position);
            wake.Commit();
            yield return null;
            var mouths = FindObjectsOfType<GordoEatTrigger>();
            Debug.Log("[SRMP SMOKE] loaded Gordo mouths="+mouths.Length);
            foreach (var mouth in mouths)
            {
                var eat = mouth.GetComponentInParent<GordoEat>();
                var shape = mouth.GetComponent<Collider>();
                if (eat == null || shape == null || !shape.enabled) continue;
                Debug.Log("[SRMP SMOKE] Gordo "+eat.name);
                if (eat.name.ToLowerInvariant().IndexOf("tabby")<0) continue;
                var bag = new GuestBag();
                bag.Claim(123456, Identifiable.Id.HEN);
                var from = shape.bounds.center + eat.transform.forward*(shape.bounds.extents.magnitude + 2f);
                var aim = (shape.bounds.center-from).normalized;
                var shot = new WorldFrame {Kind=WorldMessage.Release, Sequence=1, Species=(short)Identifiable.Id.HEN, X=aim.x,Y=aim.y,Z=aim.z};
                var getCount = HarmonyLib.AccessTools.Method(typeof(GordoEat),"GetEatenCount");
                var before = (int)getCount.Invoke(eat,null);
                if (!bag.Release(scene,from-Vector3.up*1.55f,shot,2)) throw new Exception("Tabby shot refused");
                for (int step=0; step<50 && (int)getCount.Invoke(eat,null)==before; step++) yield return new WaitForFixedUpdate();
                if ((int)getCount.Invoke(eat,null)<=before) throw new Exception("Tabby Gordo meal missed");
                Debug.Log("[SRMP SMOKE] Tabby Gordo ate guest hen");
                break;
            }
            wake.Clear();
            // Exercise the real hen controller, snapshot codec, replica and animator over a landing.
            var network = new EntityMirrors {TestHostScene=true};
            var sender = new EntityMirrors();
            var bird = SRBehaviour.InstantiateActor(GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.HEN),
                scene.RegionRegistry.GetCurrentRegionSetId(),scene.Player.transform.position+Vector3.up*5f+Vector3.right*1.5f,Quaternion.identity);
            long birdId = Identifiable.GetActorId(bird);
            bool flap=false, landed=false;
            for (int tick=0;tick<45 && !landed;tick++)
            {
                yield return new WaitForSeconds(.09f);
                sender.BuildSnapshot(scene,45,2,bird.transform.position,packet=>{
                    EntityFrame f;
                    if(!EntityFrame.TryDecode(packet,out f))throw new Exception("Hen snapshot rejected");
                    network.Receive(f,scene);
                },tick==0);
                network.Tick(scene);
                var replica=network.ProbeBird(birdId);
                if(replica==null) continue;
                var clips=replica.GetCurrentAnimatorClipInfo(0);
                if(clips.Length==0)continue;
                if(clips[0].clip.name=="Flap") flap=true;
                else if(flap && replica.GetBool("grounded"))
                {
                    Debug.Log("[SRMP SMOKE] network hen Flap -> "+clips[0].clip.name);
                    landed=true;
                }
            }
            if (landed)
            {
                var copy = network.ProbeBird(birdId);
                var replicaRoot = copy.GetComponentInParent<ReplicaResources>().transform;
                var eye = Camera.main.transform;
                var close = eye.position + eye.forward*3.1f - eye.right*.65f;
                RaycastHit floor;
                if (Physics.Raycast(close,Vector3.down,out floor,4f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
                    close.y = floor.point.y + .32f;
                replicaRoot.SetPositionAndRotation(close,Quaternion.Euler(0,eye.eulerAngles.y+135,0));
                yield return new WaitForSeconds(.45f);
                if(copy.GetCurrentAnimatorClipInfo(0)[0].clip.name=="Flap") { EndSmoke(false,"hen reverted to flap"); yield break; }
                ScreenCapture.CaptureScreenshot(modelPreview+".landed.png");
                yield return new WaitForEndOfFrame();
                yield return null;
            }
            network.Clear();
            sender.Clear();
            Destroyer.DestroyActor(bird,"hen landing test");
            if (!landed) { EndSmoke(false,"hen landing missing, flapped="+flap); yield break; }
            cropTestPassed=true;
        }

        private void TestFeeding(SceneContext scene)
        {
            var henCopy = EntityMirrors.CreateVisual(smokeHen, Identifiable.Id.HEN);
            var anim = henCopy.GetComponentInChildren<Animator>();
            if (anim == null) throw new Exception("Hen animator missing");
            var skin = henCopy.GetComponentInChildren<SkinnedMeshRenderer>();
            foreach (byte state in new byte[]{11,8,9,13})
            {
                henCopy.GetComponent<ReplicaResources>().SetBirdState(state);
                for (int i=0;i<15;i++) anim.Update(.025f);
                var bones = skin.bones;
                var angles = Array.ConvertAll(bones,t=>t.localRotation);
                anim.Update(.09f);
                float movement=0;
                for(int i=0;i<bones.Length;i++)
                    if (bones[i].name.Contains("wing") || bones[i].name.Contains("thigh") || bones[i].name.Contains("skull"))
                        movement=Mathf.Max(movement,Quaternion.Angle(angles[i],bones[i].localRotation));
                Debug.Log("[SRMP SMOKE] hen "+state+" "+anim.GetCurrentAnimatorClipInfo(0)[0].clip.name+" bone degrees="+movement);
                if ((state==11 || state==8) && movement<.1f) throw new Exception("Hen bones stalled");
            }
            Destroy(henCopy);
            var pos=scene.Player.transform.position + Vector3.up*10f;
            var largo=SRBehaviour.InstantiateActor(GameContext.Instance.LookupDirector.GetPrefab(Identifiable.Id.PINK_TABBY_LARGO),
                scene.RegionRegistry.GetCurrentRegionSetId(),pos+Vector3.forward*2f,Quaternion.identity);
            var mirrorTest=new EntityMirrors();
            var first=new RemoteAvatar("Largo test");
            var second=new RemoteAvatar("Largo contender");
            var bagTest=new GuestBag();
            long largoId=Identifiable.GetActorId(largo);
            bool held=mirrorTest.Pull(scene,largoId,pos,bagTest,first);
            bool contested=mirrorTest.Pull(scene,largoId,pos,new GuestBag(),second);
            first.Remove(); second.Remove();
            Destroyer.DestroyActor(largo,"end grip test");
            if (!held || contested || bagTest.Changed!=Identifiable.Id.NONE) throw new Exception("Largo grip failed "+held+" "+contested);
            Debug.Log("[SRMP SMOKE] exclusive largo grip without inventory");
            var carrot=Identifiable.Id.CARROT_VEGGIE;
            var plort=Identifiable.Id.PINK_PLORT;
            var replicaPosition=scene.Player.transform.position+Vector3.up*2;
            var ghost=new EntityMirrors { TestHostScene=true };
            var ghostState=new EntityState{Id=50000,Species=(short)Identifiable.Id.PINK_SLIME,ContactDamage=12,
                X=replicaPosition.x,Y=replicaPosition.y,Z=replicaPosition.z};
            ghost.Receive(new EntityFrame{Session=1,Sequence=1,Parts=1,Records=new[]{ghostState}},scene);
            bool damaged=ghost.ProbeSlimeContact(ghostState.Id,scene);
            ghost.Clear();
            if(!damaged)throw new Exception("slime cue or replica contact damage failed");
            Debug.Log("[SRMP SMOKE] slime replica resolved native sounds and applied contact damage");
            var eat=testSlime.GetComponent<SlimeEat>();
            var meals=eat.GetEatMapById(carrot);
            if(meals==null || meals.Count==0)throw new Exception("missing pink slime diet");
            var point=testSlime.transform.position;
            var food=SRBehaviour.InstantiateActor(GameContext.Instance.LookupDirector.GetPrefab(carrot),
                scene.RegionRegistry.GetCurrentRegionSetId(),point+Vector3.up,Quaternion.identity);
            var crop = (MonomiPark.SlimeRancher.DataModel.ProduceModel)scene.GameModel.AllActors()[Identifiable.GetActorId(food)];
            var body = food.GetComponent<Rigidbody>();
            var vac = food.GetComponent<Vacuumable>();
            var initial = crop.state;
            body.isKinematic = true;
            crop.state = ResourceCycle.State.RIPE;
            var harvest = new EntityMirrors();
            if (!harvest.Pull(scene, crop.actorId, food.transform.position + Vector3.up, null))
                throw new Exception("Ripe carrot pull denied");
            vac.Pending = false;
            harvest.ExpireHarvests(Time.realtimeSinceStartup + .05f);
            if (!vac.Pending) throw new Exception("Carrot pull lost between requests");
            vac.Pending = false;
            harvest.ExpireHarvests(Time.realtimeSinceStartup + 1f);
            if (vac.Pending) throw new Exception("Stale carrot pull renewed");
            body.isKinematic = false;
            crop.state = initial;
            Debug.Log("[SRMP SMOKE] ripe carrot pull sustained and expired");
            var prior=new HashSet<long>(scene.GameModel.AllActors().Keys);
            HarmonyLib.AccessTools.Method(typeof(SlimeEat),"EatAndProduce").Invoke(eat,new object[]{food,meals[0],false,true,false});
            bool produced=false;
            var stream=new EntityMirrors();
            stream.BuildSnapshot(scene,22,32,point,packet=>{
                EntityFrame frame;
                if(!EntityFrame.TryDecode(packet,out frame))throw new Exception("bad meal packet");
                foreach(var e in frame.Records)
                    if(e.Species==(short)plort && !prior.Contains(e.Id))produced=true;
            },true);
            if(!produced)throw new Exception("meal produced no replicated pink plort");
            Debug.Log("[SRMP SMOKE] host feed produced a new pink plort in guest snapshot");
        }

        private static bool TestHenSnapshot(GameObject hen)
        {
            if (hen == null) return false;
            var scene = SceneContext.Instance;
            Vector3 position = hen.transform.position;
            long actor = Identifiable.GetActorId(hen);
            bool found = false;
            var mirrors = new EntityMirrors {TestHostScene=true};
            mirrors.BuildSnapshot(scene, 1, 2, position, packet =>
            {
                EntityFrame frame;
                if (!EntityFrame.TryDecode(packet, out frame)) return;
                foreach (EntityState entry in frame.Records)
                    if (entry.Id == actor && entry.Species == (short)Identifiable.Id.HEN) found = true;
                mirrors.Receive(frame, scene);
            });
            mirrors.Tick(scene);
            if(!Application.isBatchMode)
            {
                var client=new EntityMirrors();
                var test=new EntityFrame {Session=2,Sequence=1,Parts=1,Part=0,Records=new[]{new EntityState{Id=actor,
                    Species=(short)Identifiable.Id.HEN,X=position.x,Y=position.y,Z=position.z}}};
                if(!client.Receive(test,scene) || hen.activeSelf)throw new Exception("guest duplicate still active");
                client.Clear();
                if(!hen.activeSelf)throw new Exception("guest original did not restore");
                Debug.Log("[SRMP SMOKE] duplicate actor physics and audio suspended, restored");
            }
            // The test hen can fall near a rail on a resumed ranch. Approach it from above.
            Vector3 from = position + Vector3.up * (3f - 1.1f);
            bool rejectsTooFar = !EntityMirrors.ApplyPull(scene, actor, position + Vector3.right * 30f);
            bool pulled = EntityMirrors.ApplyPull(scene, actor, from);
            Debug.Log("[SRMP SMOKE] Actor present=" + found + " out of range denied=" + rejectsTooFar + " pull applied=" + pulled);
            var bag = new GuestBag();
            var ammo = scene.PlayerState.Ammo;
            bool caught = mirrors.Pull(scene,actor,position+Vector3.up*(1f-1.1f),bag);
            if (!caught) return false;
            var otherBag=new GuestBag();
            if(mirrors.Pull(scene,actor,position+Vector3.up*(1f-1.1f),otherBag) || otherBag.Changed!=Identifiable.Id.NONE)
                throw new Exception("two inventories claimed one hen");
            Debug.Log("[SRMP SMOKE] simultaneous capture rejected for second bag");
            WorldFrame update;
            var capture = bag.State(1,Identifiable.Id.HEN);
            capture.Actor=actor;
            if (!WorldFrame.TryDecode(WorldFrame.Encode(capture),out update)) return false;
            mirrors.Collect(update.Actor,scene);
            if (!Application.isBatchMode && UnityEngine.Object.FindObjectOfType<PickupFlight>()==null) return false;
            mirrors.Clear();
            bool added = GuestBag.Apply(ammo,update) && GuestBag.Apply(ammo,update) && ammo.GetCount(Identifiable.Id.HEN)==1;
            var release = new WorldFrame {Kind=WorldMessage.Release,Session=1,Sequence=1,Species=(short)Identifiable.Id.HEN,X=1};
            var clearPoint=scene.Player.transform.position + Vector3.up*12f;
            bool released = bag.Release(scene,clearPoint,release) && !bag.Release(scene,clearPoint,release)
                && GuestBag.Apply(ammo,bag.State(1,Identifiable.Id.HEN)) && ammo.GetCount(Identifiable.Id.HEN)==0;
            Debug.Log("[SRMP SMOKE] capture="+caught+" tank="+added+" release="+released);
            return found && rejectsTooFar && pulled && added && released;
        }

        private static bool TestCoop(SceneContext scene)
        {
            foreach (var plot in scene.GameModel.AllLandPlots())
            {
                if (plot.Value.typeId != LandPlot.Id.EMPTY || !RanchPlots.IsLoaded(plot.Value)) continue;
                var frame = new PlotFrame { Session = 1, Location = plot.Key, Type = (byte)LandPlot.Id.COOP,
                    Upgrades = 1u << (int)LandPlot.Upgrade.WALLS };
                PlotFrame decoded;
                return PlotFrame.TryDecode(frame.Encode(), out decoded) && RanchPlots.Apply(scene, decoded)
                    && plot.Value.typeId == LandPlot.Id.COOP && plot.Value.HasUpgrade(LandPlot.Upgrade.WALLS);
            }
            return false;
        }

        private static bool TestGarden(SceneContext scene)
        {
            foreach (var plot in scene.GameModel.AllLandPlots())
            {
                if (plot.Value.typeId != LandPlot.Id.EMPTY || !RanchPlots.IsLoaded(plot.Value)) continue;
                var frame = new PlotFrame { Session = 1, Location = plot.Key, Type = (byte)LandPlot.Id.GARDEN,
                    Crop = (byte)SpawnResource.Id.CARROT_PATCH };
                PlotFrame decoded;
                return PlotFrame.TryDecode(frame.Encode(), out decoded) && RanchPlots.Apply(scene, decoded)
                    && plot.Value.typeId == LandPlot.Id.GARDEN && plot.Value.attachedId == SpawnResource.Id.CARROT_PATCH
                    && plot.Value.attachedResourceId != Identifiable.Id.NONE;
            }
            return false;
        }

        private static bool TestDoor(SceneContext scene)
        {
            foreach (var door in scene.GameModel.AllDoors())
            {
                if (!RanchDoors.IsLoaded(door.Value)) continue;
                AccessDoor.State original = door.Value.state;
                AccessDoor.State target = original == AccessDoor.State.OPEN ? AccessDoor.State.CLOSED : AccessDoor.State.OPEN;
                var frame = new DoorFrame { Session = 1, Location = door.Key, State = (byte)target };
                DoorFrame decoded;
                bool ok = DoorFrame.TryDecode(frame.Encode(), out decoded)
                    && RanchDoors.Apply(scene, decoded)
                    && door.Value.state == target;
                RanchDoors.Apply(scene, new DoorFrame { Session = 1, Location = door.Key, State = (byte)original });
                return ok;
            }
            return false;
        }

        private void EndSmoke(bool passed, string message)
        {
            smoke = false;
            Debug.Log("[SRMP SMOKE] " + (passed ? "PASS " : "FAIL ") + message);
            Application.Quit(passed ? 0 : 1);
        }

        private void OnGUI()
        {
            if (!visible && !HasFeedback) return;
            if (theme == null) theme = new PanelTheme();
            if (!visible) { DrawFeedback(); return; }
            ReadMenuKeys();
            if (!visible) return;
            focusOrder.Clear();
            GUI.depth = -1000;
            const float width=650, height=516;
            Rect safe = Screen.safeArea;
            if (safe.width < 1 || safe.height < 1) safe = new Rect(0, 0, Screen.width, Screen.height);
            float scale = Mathf.Min(1.40f, (safe.width - 22) / width, (safe.height - 22) / height);
            if (scale <= 0) return;
            float elapsed = Time.realtimeSinceStartup - openedAt;
            float appear = reduceMotion || smoke || elapsed >= .22f ? 1f : StatusEase(elapsed/.22f);
            Matrix4x4 original = GUI.matrix;
            if (Event.current.type==EventType.Repaint)
            {
                Color prior=GUI.color;
                GUI.color=new Color(.06f,.15f,.21f,(Levels.isMainMenu()?.47f:.28f)*appear);
                GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height),Texture2D.whiteTexture);
                GUI.color=prior;
            }
            scale*=.94f+.06f*appear;
            GUI.matrix = Matrix4x4.TRS(new Vector3(safe.center.x-width*scale/2,
                Screen.height-safe.center.y-height*scale/2+(1f-appear)*17*scale),Quaternion.identity,new Vector3(scale,scale,1));
            GUI.Box(new Rect(0,0,width,height),GUIContent.none,theme.Shell);
            GUI.Box(new Rect(14,66,218,428),GUIContent.none,theme.Sheet);
            GUI.Box(new Rect(240,66,396,428),GUIContent.none,theme.Sheet);
            DrawHeader();
            DrawNavigation();
            if(lastPage!=page){lastPage=page;pageChangedAt=Time.realtimeSinceStartup;pendingAction=null;}
            float t=Time.realtimeSinceStartup-pageChangedAt;
            float reveal=reduceMotion||smoke||t>=.17f?1f:StatusEase(t/.17f);
            Color tint=GUI.color;
            GUI.color=new Color(1,1,1,.45f+.55f*reveal);
            GUILayout.BeginArea(new Rect(266+10*(1-reveal),82,344,396));
            DrawRanchMenu();
            GUILayout.EndArea();
            GUI.color=tint;
            DrawFooter();
            GUI.matrix = original;
            if (focusOnOpen && Event.current.type == EventType.Repaint && focusOrder.Count > 0)
            {
                string primary = focusOrder.Contains("new") ? "new" : focusOrder.Contains("join-ranch") ? "join-ranch"
                    : focusOrder.Contains("create") ? "create" : focusOrder[0];
                if (page == Page.Chat && focusOrder.Contains("chat")) primary = "chat";
                else if (page == Page.Players && focusOrder.Contains("refresh")) primary = "refresh";
                else if (primary == "close") primary = "page-" + page;
                GUI.FocusControl(primary);
                focusOnOpen = false;
            }
            if (Event.current.type == EventType.MouseDown || Event.current.type == EventType.MouseUp)
                Event.current.Use();
        }

        private void SetVisible(bool open)
        {
            if (open == visible) return;
            RanchSession.MenuOpen = open;
            visible = open;
            if (open)
            {
                openedAt = Time.realtimeSinceStartup;
                capturedInput = SRInput.Instance;
                if (capturedInput != null) capturedInput.SetInputMode(SRInput.InputMode.NONE, GetInstanceID());
                priorCursor = Cursor.lockState;
                priorCursorVisible = Cursor.visible;
                priorUtilityLock=vp_Utility.LockCursor;
                var scene=SceneContext.Instance;
                playerInput=scene==null || scene.Player==null?null:scene.Player.GetComponentInChildren<vp_FPInput>();
                if(playerInput!=null)
                {
                    priorForcedCursor=playerInput.MouseCursorForced;
                    scene.TimeDirector.EnableCursor(playerInput);
                }
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                focusOnOpen = true;
                refreshPeersAt = 0;
            }
            else
            {
                if (capturedInput != null) capturedInput.ClearInputMode(GetInstanceID());
                capturedInput = null;
                if(playerInput!=null)
                {
                    playerInput.MouseCursorForced=priorForcedCursor;
                    vp_Utility.LockCursor=priorUtilityLock;
                }
                playerInput=null;
                Cursor.lockState = priorCursor;
                Cursor.visible = priorCursorVisible;
                pendingAction = null;
            }
        }

        private string L(string russian, string english) { return russified ? russian : english; }

        private string TranslateStatus(string status)
        {
            if (string.IsNullOrEmpty(status)) return "";
            int cut = status.IndexOf(" / ", StringComparison.Ordinal);
            return cut < 0 ? status : (russified ? status.Substring(cut + 3) : status.Substring(0, cut));
        }

        private void DrawHeader()
        {
            theme.Icon(new Rect(17,5,60,55),"iconSlimePink");
            GUI.Label(new Rect(82,9,425,48),L("Игра с друзьями","Multiplayer"),theme.RailTitle);
            GUILayout.BeginArea(new Rect(605,0,42,50));
            if (DrawButton("close","×",theme.Close,GUILayout.Height(42)))
                menuAction=()=>SetVisible(false);
            GUILayout.EndArea();
            bool online=service!=null && service.InLobby;
            string role=service==null ? L("Steam недоступен","Steam offline") : !online ? "Steam" :
                (service.IsHost?L("Хост","Host"):L("Гость","Guest"))+"   "+service.MemberCount+" / "+service.Capacity;
            if (localPreview)role=previewStage==0?"Steam":L("Пример   2 / 2","Preview   2 / 2");
            if(online && ranch.Refreshing)role=L("Обновление…","Refreshing…");
            GUI.Label(new Rect(565,8,38,32),"F8",theme.Section);
            Color prior=GUI.color;
            GUI.color=service==null && !localPreview?PanelTheme.Waiting:PanelTheme.Ready;
            GUI.DrawTexture(new Rect(34,93,10,10),theme.Dot);
            GUI.color=prior;
            GUI.Label(new Rect(52,80,172,34),role,theme.StatusText);
        }

        private void DrawNavigation()
        {
            GUILayout.BeginArea(new Rect(24,123,198,266));
            DrawTab(Page.Ranch,L("Ранчо","Ranch"));
            DrawTab(Page.Players,L("Игроки","Players"));
            DrawTab(Page.Chat,L("Чат","Chat"));
            DrawTab(Page.Settings,L("Настройки","Settings"));
            GUILayout.EndArea();
        }

        private void DrawFooter()
        {
            if(ranch!=null && ranch.IsRunning)
                GUI.Label(new Rect(34,397,178,70),L("Время идёт, пока открыто меню","Time runs while menus are open"),theme.StatusText);
            else theme.Icon(new Rect(86,394,74,75),"iconSlimeTabby");
        }

        private void DrawRanchMenu()
        {
            if (localPreview && page==Page.Ranch && previewStage>=3)
            {
                bool host = previewStage==3;
                GUILayout.Label(host ? L("Сетевое ранчо","Network ranch") : L("Ранчо готово к входу","Ranch ready to join"),theme.HeroTitle);
                GUILayout.Label(host ? L("Откройте ранчо, чтобы друзья могли войти.","Open the ranch so friends can join.")
                    : L("Хост открыл ранчо. Можно присоединяться.","The host is ready. Join the ranch."),theme.Small,GUILayout.Height(52));
                GUILayout.Space(10);
                DrawLobbyActions(host,!host,false);
            }
            else if (page == Page.Ranch) { DrawHero(); DrawActions(); }
            else if (page == Page.Players) DrawPlayers();
            else if(page==Page.Settings)DrawSettings();
            else if(page==Page.Invite)DrawInvites();
            else DrawChat();
        }

        private void DrawTab(Page destination, string label)
        {
            bool pressed=RailButton("page-"+destination,label,page==destination || (destination==Page.Players && page==Page.Invite));
            Rect row=GUILayoutUtility.GetLastRect();
            if(Event.current.type==EventType.Repaint)
                theme.Icon(new Rect(row.x+9,row.y+6,44,44),destination==Page.Ranch?"iconZoneRanch":
                    destination==Page.Chat?"iconMailPedia":destination==Page.Settings?"iconDrone":"iconPartnerPedia");
            if (!pressed) return;
            menuAction = () =>
            {
                if (destination == Page.Players && service != null && !service.InLobby)
                    friendsLobbies = SteamLobby.FindFriendsLobbies();
                if (destination == Page.Chat) chatScroll.y = float.MaxValue;
                page = destination;
                focusOnOpen = true;
            };
        }

        private void ToggleMotion()
        {
            reduceMotion = !reduceMotion;
            PlayerPrefs.SetInt("SRMP.reduceMotion", reduceMotion ? 1 : 0);
        }

        private void DrawHero()
        {
            bool inLobby = service != null && service.InLobby;
            string title = !inLobby ? L("Сетевое ранчо", "Network ranch")
                : ranch.IsLoading ? L("Загружаем ранчо", "Loading the ranch")
                : ranch.Refreshing ? L("Обновляем ранчо", "Refreshing ranch")
                : ranch.IsSynchronized ? L("Ранчо открыто", "Ranch is open")
                : ranch.IsRunning ? L("Синхронизация", "Synchronizing")
                : ranch.CanJoin ? L("Ранчо готово к входу", "Ranch ready to join")
                : service.IsHost ? L("Лобби создано", "Lobby created")
                : !service.Transport.HasConnectedPeers ? L("Связь с хостом", "Connecting to host")
                : L("Ждём хоста", "Waiting for the host");
            string detail = inLobby ? (ranch.CanJoin ? L("Хост открыл ранчо. Можно присоединяться.", "The host is ready. Join the ranch.")
                : ranch.Refreshing ? L("Ждём полные данные от хоста. Игра продолжается.", "Waiting for a full update from the host. You can keep playing.")
                : !string.IsNullOrEmpty(ranch.Status) ? TranslateStatus(ranch.Status)
                : service.IsHost ? L("После загрузки ранчо друзья смогут войти", "Friends can join once the ranch loads")
                : !service.Transport.HasConnectedPeers ? (service.Transport.IsLoopback
                    ? TranslateStatus(service.Transport.LastState ?? service.Status)
                    : L("Вы уже в лобби. Steam устанавливает соединение с хостом.", "You are in the lobby. Steam is connecting to the host."))
                : L("Кнопка входа появится после загрузки ранчо.", "Join becomes available after the ranch loads."))
                : localPreview ? L("Создайте лобби или найдите друга в Steam.","Create a lobby or find a Steam friend.")
                : service == null ? L("Войдите в Steam. Если лобби недоступно, перезапустите игру через лаунчер.", "Sign in to Steam. If lobbies stay unavailable, restart the game from the launcher.")
                : service.Status != null && (service.Status.StartsWith("Steam ready", StringComparison.Ordinal) || service.Status.StartsWith("Left lobby", StringComparison.Ordinal))
                    ? L("Создайте лобби или найдите друга в Steam", "Create a lobby or find a Steam friend") : TranslateStatus(service.Status);
            GUILayout.Label(title, theme.HeroTitle);
            GUILayout.Label(detail, theme.Small, GUILayout.Height(46));
            GUILayout.Space(10);
        }

        // The shared ease-out token is cubic-bezier(0.23, 1, 0.32, 1).
        private static float StatusEase(float progress)
        {
            float left = 0, right = 1;
            for (int i = 0; i < 10; i++)
            {
                float t = (left + right) * 0.5f;
                float rest = 1 - t;
                float x = 3 * rest * rest * t * 0.23f + 3 * rest * t * t * 0.32f + t * t * t;
                if (x < progress) left = t; else right = t;
            }
            float m = 1 - (left + right) * 0.5f;
            return 1 - m * m * m;
        }

        private void DrawActions()
        {
            if (service != null && service.Busy) { DrawWaiting(); return; }
            if (service == null || !service.InLobby)
            {
                if (Button("local-ip-mode", localIpMode ? L("Назад к Steam", "Back to Steam") :
                    L("Два окна на одном ПК", "Two windows on one PC"), false, GUILayout.Height(35)))
                    localIpMode = !localIpMode;
                if (localIpMode)
                {
                    GUILayout.Space(10);
                    GUILayout.Label("127.0.0.1:4333", theme.Section);
                    GUILayout.Label(L("Откройте ранчо в первом окне и подключитесь во втором.",
                        "Host a ranch in the first window and connect in the second."), theme.Body);
                    GUILayout.FlexibleSpace();
                    if (Button("local-ip-host", L("Создать по IP", "Host by IP"), true, GUILayout.Height(46)) && service != null)
                        menuAction = () =>
                        {
                            service.StartLoopback(true);
                            if (ranch.ShareLoadedRanch()) SetVisible(false);
                        };
                    GUILayout.Space(6);
                    if (Button("local-ip-join", L("Подключиться по IP", "Connect by IP"), false, GUILayout.Height(46)) && service != null)
                        menuAction = () => service.StartLoopback(false);
                    return;
                }
                GUILayout.Label(L("Кто может войти", "Who can join"), theme.Section);
                GUILayout.Space(6);
                GUILayout.BeginHorizontal();
                string[] labels = { L("Друзья", "Friends"), L("По приглашению", "Invite only"), L("Все", "Public") };
                for (int i = 0; i < labels.Length; i++)
                {
                    if (DrawButton("privacy-" + i, labels[i], i == visibilityIndex ? theme.RailActive : theme.Secondary, GUILayout.Height(44), GUILayout.Width(i==1?151:i==0?103:80))) visibilityIndex = i;
                    if (i < labels.Length - 1) GUILayout.Space(5);
                }
                GUILayout.EndHorizontal();
                GUILayout.Space(17);
                GUILayout.BeginHorizontal();
                GUILayout.Label(L("Игроков", "Player limit"), theme.Section, GUILayout.Width(150),GUILayout.Height(34));
                GUILayout.FlexibleSpace();
                if (Button("capacity-minus", "−", false, GUILayout.Width(43))) capacity = Mathf.Max(2, capacity - 1);
                GUILayout.Space(7);
                GUILayout.Label("  "+capacity.ToString(),theme.Section,GUILayout.Width(32),GUILayout.Height(34));
                if (Button("capacity-plus", "+", false, GUILayout.Width(43))) capacity = Mathf.Min(8, capacity + 1);
                GUILayout.EndHorizontal();
                GUILayout.FlexibleSpace();
                bool previous = GUI.enabled;
                GUI.enabled = previous && (service != null || localPreview);
                if (Button("create", L("Создать лобби", "Create lobby"), true, GUILayout.Height(46)) && service != null) menuAction = () => service.Create(LobbyTypes[visibilityIndex], capacity);
                GUILayout.Space(6);
                if (Button("friends", L("Найти лобби друга", "Find a friend's lobby"), false, GUILayout.Height(46)) && service != null)
                    menuAction = () => { page = Page.Players; friendsLobbies = SteamLobby.FindFriendsLobbies(); focusOnOpen = true; };
                GUI.enabled = previous;
                return;
            }

            if (!ranch.CanHost && !ranch.CanJoin && !string.IsNullOrEmpty(service.Transport.LastState))
            {
                string state = service.Transport.LastState.StartsWith("P2P listener ready", StringComparison.Ordinal)
                    ? L("Steam принимает подключения", "Steam is accepting connections") : TranslateStatus(service.Transport.LastState);
                GUILayout.Label(state, theme.Small);
            }
            GUILayout.Space(7);
            if (!MultiplayerProfile.Isolated) GUILayout.Label(L("Запустите игру через новый EXE.", "Use the updated launcher."), theme.Body);
            if (ranch.CanShareLoadedRanch && Button("share-loaded-ranch", L("Открыть это ранчо", "Share this ranch"),
                true, GUILayout.Height(48)))
                menuAction = () => { if (ranch.ShareLoadedRanch()) SetVisible(false); };
            DrawLobbyActions(ranch.CanHost,ranch.CanJoin,!service.Transport.IsListening && string.IsNullOrEmpty(ranch.Status));
        }

        private void DrawLobbyActions(bool canHost, bool canJoin, bool waiting)
        {
            if (canHost)
            {
                GUILayout.Space(16);
                GUILayout.Label(L("Выберите сохранение", "Choose a save"),theme.Section);
                GUILayout.Space(6);
                if (Button("new", L("Новое ранчо", "Start a new ranch"), true, GUILayout.Height(52)) && ranch!=null) menuAction = () => StartRanch(false);
                GUILayout.Space(5);
                if (Button("resume", L("Продолжить ранчо", "Continue ranch"), false, GUILayout.Height(52)) && ranch!=null) menuAction = () => StartRanch(true);
            }
            else if (canJoin)
            {
                if (Button("join-ranch", L("Войти на ранчо", "Join ranch"), true,GUILayout.Height(52)) && ranch!=null) menuAction = () => { if (ranch.Join()) SetVisible(false); };
            }
            else if (waiting)
                GUILayout.Label(L("Можно пообщаться в чате, пока ранчо загружается.", "Chat with friends while the ranch loads."), theme.Body);
            GUILayout.FlexibleSpace();
            GUILayout.BeginHorizontal();
            if ((service == null || !service.Transport.IsLoopback) && Button("invite", L("Пригласить", "Invite"), !canHost && !canJoin, GUILayout.Height(40)) && service!=null) menuAction = OpenInvites;
            GUILayout.Space(12);
            if (Button("leave", L("Выйти из лобби", "Leave lobby"), false, GUILayout.Height(40)) && service!=null) menuAction = () => { ranch.Stop(); service.Leave(); };
            GUILayout.EndHorizontal();
        }

        private void StartRanch(bool resume)
        {
            if (ranch.StartHost(resume)) SetVisible(false);
        }

        private void DrawPlayers()
        {
            if (!PreviewMembers && (service == null || !service.InLobby))
            {
                GUILayout.Label(L("Ранчо друзей", "Friends’ ranches"), theme.Title);
                GUILayout.Label(L("Откройте лобби друга или примите приглашение в Steam.", "Select a friend’s lobby or accept an invitation in Steam."), theme.Small);
                GUILayout.Space(8);
                if (service == null) { DrawDisconnected(); return; }
                friendsScroll = GUILayout.BeginScrollView(friendsScroll, GUILayout.Height(218));
                if (friendsLobbies.Count == 0) GUILayout.Label(L("Лобби друзей не загружены или их пока нет.", "No friends’ lobbies are listed."), theme.Body);
                foreach (var friend in friendsLobbies)
                {
                    CSteamID id = friend.Key;
                    GUILayout.BeginHorizontal(theme.Card);
                    DrawFace(friend.Value.Id,false);
                    GUILayout.Space(8);
                    GUILayout.Label(ShortName(friend.Value.Name,138),theme.Section,GUILayout.Width(142),GUILayout.Height(46));
                    if (Button("friend-" + id, L("Войти","Join"), true,GUILayout.Width(94),GUILayout.Height(44)))
                        menuAction = () => { startedJoining=true; page=Page.Ranch; service.Join(id); };
                    GUILayout.EndHorizontal();
                    GUILayout.Space(6);
                }
                GUILayout.EndScrollView();
                GUILayout.FlexibleSpace();
                if (Button("refresh", L("Обновить список", "Refresh list"), false,GUILayout.Height(46))) menuAction = () => friendsLobbies = SteamLobby.FindFriendsLobbies();
                return;
            }

            GUILayout.Label(L("Игроки в лобби", "Lobby players"), theme.Title);
            GUILayout.Label(L("Роли и задержка соединения", "Roles and connection latency"),theme.Small);
            GUILayout.Space(18);
            friendsScroll = GUILayout.BeginScrollView(friendsScroll, GUILayout.Height(225));
            if (roster.Count == 0) GUILayout.Label(L("Получаем список игроков…", "Loading players…"), theme.Body);
            foreach (LobbyMember member in roster)
            {
                GUILayout.BeginHorizontal(theme.Card);
                DrawFace(member.Id,member.IsHost);
                GUILayout.Space(10);
                GUILayout.BeginVertical(GUILayout.Width(162));
                GUILayout.Label(ShortName(member.Name,160),theme.Section,GUILayout.Height(25));
                GUILayout.Label((member.IsHost?L("Хост","Host"):L("Гость","Guest"))+(member.IsLocal?L("  ·  Вы","  ·  You"):""),theme.Small,GUILayout.Height(22));
                GUILayout.EndVertical();
                GUILayout.FlexibleSpace();
                GUILayout.Label(member.Ping.HasValue ? member.Ping.Value + L(" мс", " ms") : "—", theme.Small, GUILayout.Width(64),GUILayout.Height(46));
                GUILayout.EndHorizontal();
                GUILayout.Space(9);
            }
            GUILayout.EndScrollView();
            GUILayout.FlexibleSpace();
            if (Button("team-invite",L("Пригласить друга","Invite a friend"),true,GUILayout.Height(48)) && service!=null)
                menuAction=OpenInvites;
        }

        private void DrawDisconnected()
        {
            GUILayout.Space(22);
            GUILayout.BeginVertical(theme.Card);
            GUILayout.Label(L("Нет подключения к Steam","Steam is offline"),theme.Section);
            GUILayout.Label(L("Откройте Steam и войдите в свой аккаунт. Если подключение не появилось, перезапустите игру.", "Sign in to Steam. Restart the game if it stays offline."),theme.Small);
            GUILayout.EndVertical();
            GUILayout.FlexibleSpace();
            if (Button("back",L("Вернуться на ранчо","Back to ranch"),false,GUILayout.Height(46)))
                menuAction = () => page = Page.Ranch;
        }

        private void DrawChat()
        {
            GUILayout.Label(L("Чат команды", "Team chat"), theme.Title);
            if (!PreviewMembers && (service == null || !service.InLobby))
            {
                GUILayout.Label(L("Здесь видны сообщения только вашего лобби.", "Only your lobby can read these messages."), theme.Small);
                if (service == null) { DrawDisconnected(); return; }
                GUILayout.Space(24);
                GUILayout.Label(L("Сначала создайте лобби или присоединитесь к другу.", "Create or join a lobby to start chatting."), theme.Body);
                GUILayout.FlexibleSpace();
                if (Button("back", L("Перейти к лобби", "Go to lobby"),true,GUILayout.Height(48)))
                    menuAction = () => page = Page.Ranch;
                return;
            }
            GUILayout.Label(L("Только для участников лобби", "Visible to lobby members"),theme.Small);
            GUILayout.Space(12);
            chatScroll = GUILayout.BeginScrollView(chatScroll, GUILayout.Height(224));
            int lines = 0;
            uint revision = PreviewMembers ? 1u : service.Transport.ChatRevision;
            IEnumerable<string> messages = PreviewMembers ? sampleChat : service.Transport.Chat;
            foreach (string line in messages)
            {
                lines++;
                GUILayout.BeginVertical(theme.Card,GUILayout.Width(316));
                float lineHeight = theme.Body.CalcHeight(new GUIContent(line),286);
                GUILayout.Label(line,theme.Body,GUILayout.Width(286),GUILayout.Height(Mathf.Ceil(lineHeight)+2));
                GUILayout.EndVertical();
                GUILayout.Space(8);
            }
            if (lines == 0) GUILayout.Label(L("Здесь появятся сообщения игроков.", "Messages from players appear here."), theme.Small);
            GUILayout.EndScrollView();
            if (revision != lastChatRevision)
            {
                lastChatRevision = revision;
                chatScroll.y = float.MaxValue;
            }
            GUILayout.Label(chatNotice ?? (draft.Length == 0 ? L("Enter — отправить", "Enter to send") : ""),theme.Small,GUILayout.Height(26));
            GUILayout.FlexibleSpace();
            GUILayout.BeginHorizontal();
            focusOrder.Add("chat");
            GUI.SetNextControlName("chat");
            var cursorColor = GUI.skin.settings.cursorColor;
            GUI.skin.settings.cursorColor = PanelTheme.Ink;
            try
            {
                string before = draft;
                draft = GUILayout.TextField(draft, ChatFrame.MaximumCharacters, theme.Field, GUILayout.Height(46), GUILayout.Width(222));
                if (draft != before) chatNotice = null;
            }
            finally { GUI.skin.settings.cursorColor = cursorColor; }
            GUILayout.Space(12);
            if (Button("send", L("Отправить", "Send"), true, GUILayout.Width(110),GUILayout.Height(46)) && service!=null) menuAction = SendChat;
            GUILayout.EndHorizontal();
            GUILayout.Space(4);
        }

        private void SendChat()
        {
            string message = draft.Trim();
            if (message.Length == 0) return;
            if (ChatFrame.Encode(0,message) == null)
            {
                chatNotice = L("Сообщение слишком длинное.", "Message is too long.");
                return;
            }
            if (!service.Transport.SendChat(message))
            {
                chatNotice = L("Чат недоступен. Сообщение сохранено.", "Chat is unavailable. Draft kept.");
                return;
            }
            draft = "";
            chatNotice = null;
            chatScroll.y = float.MaxValue;
        }

        private bool Button(string key, string label, bool primary, params GUILayoutOption[] options)
        {
            return DrawButton(key, label, primary ? theme.Primary : theme.Secondary, options);
        }

        private bool RailButton(string key, string label, bool selected)
        {
            var style=selected?theme.RailActive:theme.RailButton;
            TextAnchor before=style.alignment;
            int left=style.padding.left;
            style.alignment=TextAnchor.MiddleLeft;
            style.padding.left=60;
            bool hit=DrawButton(key,label,style,GUILayout.Height(56),GUILayout.Width(198));
            style.alignment=before;
            style.padding.left=left;
            return hit;
        }

        private bool DrawButton(string key, string label, GUIStyle style, params GUILayoutOption[] options)
        {
            if (GUI.enabled) focusOrder.Add(key);
            GUI.SetNextControlName(key);
            var focused=style.focused.background;
            if(!keyboardFocus)style.focused.background=style.normal.background;
            bool clicked = GUILayout.Button(label, style, options);
            style.focused.background=focused;
            if (!GUI.enabled || pendingAction != key) return clicked;
            pendingAction = null;
            return true;
        }

        private bool keyboardFocus;
        private void ReadMenuKeys()
        {
            Event current = Event.current;
            if(current.type==EventType.MouseDown)keyboardFocus=false;
            if (current.type != EventType.KeyDown) return;
            keyboardFocus=true;
            if (current.keyCode == KeyCode.Escape) { if(page==Page.Invite)menuAction=()=>page=Page.Players;else SetVisible(false); current.Use(); return; }
            if (focusOrder.Count == 0) return;
            string focused = GUI.GetNameOfFocusedControl();
            if (current.keyCode == KeyCode.Tab)
            {
                int index = focusOrder.IndexOf(focused);
                int next = index < 0 ? (current.shift ? focusOrder.Count - 1 : 0)
                    : (index + (current.shift ? -1 : 1) + focusOrder.Count) % focusOrder.Count;
                GUI.FocusControl(focusOrder[next]);
                current.Use();
            }
            if (current.keyCode == KeyCode.Return || current.keyCode == KeyCode.KeypadEnter)
            {
                pendingAction = focused == "chat" ? "send" : focused;
                current.Use();
            }
        }

        private void OnDestroy()
        {
            if (visible) SetVisible(false);
            ClearFaces();
            if (theme != null) theme.Dispose();
            DisposeSteam();
        }

        private void DisposeSteam()
        {
            if (probe != null)
            {
                probe.Dispose();
                probe = null;
            }
            if (service == null) return;
            if (ranch != null) ranch.Dispose();
            service.Dispose();
            service = null;
        }

        private void OnApplicationQuit()
        {
            // Release callbacks while the game's SteamManager is still alive.
            DisposeSteam();
        }
    }
}
