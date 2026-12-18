using System;
using System.Collections.Generic;
using HarmonyLib;
using Steamworks;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed partial class RanchSession : IDisposable
    {
        private readonly SteamPeerConnections transport;
        private readonly Dictionary<ulong, RemoteAvatar> avatars = new Dictionary<ulong, RemoteAvatar>();
        private readonly List<ulong> expired = new List<ulong>();
        private readonly EntityMirrors entities = new EntityMirrors();
        private readonly RanchPlots plots = new RanchPlots();
        private readonly RanchDoors doors = new RanchDoors();
        private readonly RanchWorldSync worldSync = new RanchWorldSync();
        private readonly RanchLink link = new RanchLink();
        private static readonly System.Reflection.FieldInfo VacAnimatorField = AccessTools.Field(typeof(WeaponVacuum), "vacAnimator");
        private static readonly System.Reflection.FieldInfo AnimHoldingIdField = AccessTools.Field(typeof(WeaponVacuum), "animHoldingId");
        private float nextLiquid, nextSiloTake, nextBurst, lastHeldAt;
        private long lastHeldId;
        private bool wasGuestHolding;
        internal static bool AllowDupe { get; private set; }

        internal static void SetAllowDupe(bool enabled)
        {
            AllowDupe = enabled;
            PlayerPrefs.SetInt("SRMP.allowDupe", enabled ? 1 : 0);
        }

        internal static void ApplyRemoteDupeSetting(bool enabled)
        {
            AllowDupe = enabled;
        }

        internal void BroadcastDupeSetting()
        {
            if (!IsRunning || !transport.IsListening) return;
            byte[] pkt = new WorldSyncFrame { Session = session, Action = WorldSyncAction.DupeSetting, State = (byte)(AllowDupe ? 1 : 0) }.Encode();
            if (pkt != null) transport.SendWorldSync(pkt);
        }
        private readonly long[] pullTargets = new long[EntityMirrors.PullLimit];
        private readonly Dictionary<ulong, PullWindow> pullAllowedAt = new Dictionary<ulong, PullWindow>();

        private sealed class PullWindow
        {
            private readonly long[] ids = new long[EntityMirrors.PullLimit];
            private int count;
            private float reset;
            internal bool Accept(long id, float now)
            {
                if (now >= reset) { count=0; reset=now+.018f; }
                if (count==ids.Length) return false;
                for(int i=0;i<count;i++) if(ids[i]==id) return false;
                ids[count++]=id;
                return true;
            }
        }
        private readonly Dictionary<ulong, GuestBag> bags = GuestBag.All;
        private uint inventoryRevision, releaseSequence;
        private static RanchSession guestSession;
        internal static bool MenuOpen;
        private ulong session;
        private bool awaitingScene;
        private bool guestProfile;
        private bool hadConnection;
        private readonly HashSet<ulong> pendingBaselines = new HashSet<ulong>();
        private readonly Dictionary<ulong, float> refreshAllowedAt = new Dictionary<ulong, float>();
        private readonly HashSet<ulong> unsentBags=new HashSet<ulong>();
        private float retryBagsAt;
        private void SendInventory(ulong player)
        {
            bool complete=true;
            foreach(var state in bags[player].Snapshot(session))
                if(!transport.SendWorldTo(player,state)){complete=false;break;}
            if(complete)unsentBags.Remove(player);
            else unsentBags.Add(player);
        }
        private float nextCurrencyRefresh;

        private static readonly System.Reflection.FieldInfo marketValues =
            AccessTools.Field(typeof(EconomyDirector),"currValueMap");

        internal static WorldFrame Balance(SceneContext scene,int amount,ulong session)
        {
            var f=new WorldFrame { Kind=WorldMessage.Currency,Session=session,Currency=amount };
            var map=scene.EconomyDirector==null || marketValues==null ? null :
                marketValues.GetValue(scene.EconomyDirector) as System.Collections.IDictionary;
            if(map==null) return f;
            var ids=new List<short>();
            var prices=new List<float>();
            var previous=new List<float>();
            foreach(System.Collections.DictionaryEntry e in map)
            {
                var id=(Identifiable.Id)e.Key;
                if(!Identifiable.IsPlort(id) || (short)id<=0 || e.Value==null) continue;
                float price=(float)AccessTools.Field(e.Value.GetType(),"currValue").GetValue(e.Value);
                float prev=(float)AccessTools.Field(e.Value.GetType(),"prevValue").GetValue(e.Value);
                if(!(price>=0 && price<=1000000 && prev>=-1 && prev<=1000000)) continue;
                ids.Add((short)id);
                prices.Add(price);
                previous.Add(prev);
                if(ids.Count==64) break;
            }
            f.Plorts=ids.ToArray();
            f.Prices=prices.ToArray();
            f.Previous=previous.ToArray();
            return f;
        }

        internal static void ApplyBalance(SceneContext scene,WorldFrame f)
        {
            scene.GameModel.GetPlayerModel().currency=f.Currency;
            if(f.Plorts==null || scene.EconomyDirector==null || marketValues==null) return;
            var map=marketValues.GetValue(scene.EconomyDirector) as System.Collections.IDictionary;
            if(map==null) return;
            bool changed=false;
            for(int i=0;i<f.Plorts.Length;i++)
            {
                var id=(Identifiable.Id)f.Plorts[i];
                var row=map[id];
                if(row==null || !Identifiable.IsPlort(id)) continue;
                var price=AccessTools.Field(row.GetType(),"currValue");
                var prev=AccessTools.Field(row.GetType(),"prevValue");
                if((float)price.GetValue(row)==f.Prices[i] && (float)prev.GetValue(row)==f.Previous[i]) continue;
                price.SetValue(row,f.Prices[i]);
                prev.SetValue(row,f.Previous[i]);
                changed=true;
            }
            if(changed)
                foreach(var ui in UnityEngine.Object.FindObjectsOfType<MarketUI>())
                    AccessTools.Method(typeof(MarketUI),"EconUpdate").Invoke(ui,null);
        }
        internal bool Refreshing { get { return !transport.IsListening && link.Refreshing(Time.realtimeSinceStartup); } }
        private int lastRegion=-1;
        private float nextOffer;
        private float nextPose;
        private float nextEntities;
        private float nextPull, largoUntil;
        private float nextPlots;
        private float nextPlotRefresh;
        private float nextWorldState, nextDoorRefresh;
        private float nextPendingFlush;
        private float nextReady;
        private uint sequence;
        private int lastCurrency = -1;
        private Vector3 lastPlayerPos;
        private float lastPoseSentAt, poseHeartbeat;
        private WorldFrame sentPose;
        private readonly Dictionary<ulong,PoseWindow> loss = new Dictionary<ulong,PoseWindow>();
        internal string PacketLoss()
        {
            int n=0,missed=0;
            foreach(var stream in loss.Values) { n+=stream.Samples; missed+=stream.Missing; }
            return n<2 ? "—" : (100f*missed/n).ToString("0.#")+"%";
        }
        internal int SyncErrors { get; private set; }
        internal void Resync()
        {
            if (!IsRunning || transport.IsListening) return;
            link.LoseBaseline();
            nextReady = 0;
            Status = "Receiving ranch state / Получаем состояние ранчо";
        }

        internal string Status { get; private set; }
        internal bool IsLoading { get { return awaitingScene; } }
        internal bool IsRunning { get { return session != 0 && !awaitingScene; } }
        internal bool IsSynchronized { get { return IsRunning && (transport.IsListening || link.IsSynchronized); } }
        internal static bool GuestVacuumActive { get; private set; }
        internal bool CanShareLoadedRanch
        {
            get
            {
                var scene = SceneContext.Instance;
                return transport.IsLoopback && transport.IsListening && MultiplayerProfile.Isolated
                    && !guestProfile && session == 0 && Director != null && !Director.IsLoadingGame()
                    && !Levels.isMainMenu() && scene != null && scene.Player != null;
            }
        }

        internal bool CanHost { get { return transport.IsListening && MultiplayerProfile.Isolated && CanBegin; } }
        internal bool CanJoin { get { return !transport.IsListening && transport.HasConnectedPeers
            && link.CurrentOffer(Time.realtimeSinceStartup) != 0 && MultiplayerProfile.Isolated && CanBegin; } }
        private bool CanBegin { get { return session == 0 && Director != null && !Director.IsLoadingGame() && Levels.isMainMenu(); } }
        private static AutoSaveDirector Director { get { return GameContext.Instance == null ? null : GameContext.Instance.AutoSaveDirector; } }

        internal RanchSession(SteamPeerConnections transport)
        {
            this.transport = transport;
            transport.TeamReceived += ReceiveTeam;
            transport.PeerClosed += ForgetPeer;
            transport.WorldReceived += Receive;
            transport.EntitiesReceived += ReceiveEntities;
            transport.PlotReceived += ReceivePlot;
            transport.DoorReceived += ReceiveDoor;
            transport.WorldSyncReceived += ReceiveWorldSync;
        }

        internal bool StartHost(bool resume)
        {
            if (!CanHost) return false;
            var director = Director;
            var saved = resume ? director.GetSaveToContinue() : null;
            if (resume && saved == null)
            {
                Status = "No network save / Сетевого сохранения пока нет";
                return false;
            }
            Begin(NewSessionToken());
            if (saved != null) director.BeginLoad(saved.name, saved.saveName, LoadFailed);
            else LoadNew(director);
            return true;
        }

        private static ulong NewSessionToken()
        {
            ulong token = BitConverter.ToUInt64(Guid.NewGuid().ToByteArray(), 0);
            return token == 0 ? 1UL : token;
        }

        internal bool ShareLoadedRanch()
        {
            if (!CanShareLoadedRanch) return false;
            Begin(NewSessionToken());
            Debug.Log("[SRMP IP] Sharing already loaded ranch");
            return true;
        }

        internal bool Join()
        {
            if (!CanJoin) return false;
            ulong offered = link.CurrentOffer(Time.realtimeSinceStartup);
            MultiplayerProfile.SwitchToGuest();
            guestProfile = true;
            Begin(offered);
            LoadNew(Director);
            return true;
        }

        internal static void LoadNew(AutoSaveDirector director, Action onError)
        {
            director.LoadNewGame("Network Ranch", Identifiable.Id.PINK_SLIME, PlayerState.GameMode.CLASSIC, onError);
        }

        private void LoadNew(AutoSaveDirector director) { LoadNew(director, LoadFailed); }

        private void Begin(ulong token)
        {
            bags.Clear();
            plots.Reset();
            doors.Reset();
            worldSync.Reset();
            nextLiquid = nextSiloTake = nextBurst = lastHeldAt = 0;
            lastHeldId = 0;
            wasGuestHolding = false;
            if (transport.IsListening) AllowDupe = PlayerPrefs.GetInt("SRMP.allowDupe", 0) != 0;
            burstGordos.Clear();
            meals.Clear();
            sentGordos.Clear();
            SyncErrors=0;
            active=this;
            awards=unsent=0;
            receivedAwards=false;
            lastTeam=new TeamFrame();
            nextTeam=repeatTeam=0;
            session = token;
            awaitingScene = true;
            sequence = 0;
            lastCurrency = -1;
            lastPoseSentAt = 0;
            nextOffer = 0;
            nextPose = 0;
            nextEntities = 0;
            nextPull = largoUntil = 0;
            nextPlots = 0;
            nextPlotRefresh = 0;
            nextDoorRefresh=nextWorldState = nextCurrencyRefresh = 0;
            nextPendingFlush = 0;
            nextReady = 0;
            link.LoseBaseline();
            Status = "Loading ranch / Загрузка ранчо";
        }

        private void LoadFailed()
        {
            Stop();
            Status = "Ranch load failed / Ранчо не загрузилось";
        }

        internal void Tick(bool inLobby)
        {
            if (!inLobby) { if (session != 0) Stop(); else link.Reset(); }
            bool host = transport.IsListening;
            bool connected = transport.HasConnectedPeers;
            if (!host && hadConnection && !connected)
            {
                link.Reset();
                DropMirrors();
                if (session != 0) Status = "Reconnecting to host / Восстанавливаем связь с хостом";
            }
            hadConnection = connected;
            var director = Director;
            if (director == null || director.IsLoadingGame()) return;
            if (Levels.isMainMenu())
            {
                if (!awaitingScene && session != 0) Stop();
                if (!awaitingScene && session == 0) bags.Clear();
                if (!awaitingScene && guestProfile)
                {
                    MultiplayerProfile.RestoreHost();
                    guestProfile = false;
                    AccessTools.Method(typeof(AutoSaveDirector), "LoadProfile").Invoke(director, null);
                }
                return;
            }
            var scene = SceneContext.Instance;
            if (session == 0 || scene == null || scene.Player == null) return;
            if (awaitingScene)
            {
                awaitingScene = false;
                GuestVacuumActive = !transport.IsListening;
                if (GuestVacuumActive) guestSession = this;
                Status = host ? "Ranch is open / Ранчо открыто" : "Receiving ranch state / Получаем состояние ранчо";
                if (host) director.SaveAllNow();
            }

            float now = Time.realtimeSinceStartup;
            int region=(int)scene.RegionRegistry.GetCurrentRegionSetId();
            if(!host && lastRegion!=region)
            {
                entities.Clear();
                link.LoseBaseline();
                nextReady=0;
            }
            lastRegion=region;
            TickTeam(scene,now,host);
            if (host)
            {
                entities.ExpireHarvests(now);
                entities.UpdateVacuumPulls(now);
            }
            if(host && unsentBags.Count!=0 && now>=retryBagsAt)
            {
                retryBagsAt=now+.8f;
                foreach(ulong id in new List<ulong>(unsentBags))SendInventory(id);
            }
            RemoteAvatar hostAvatar;
            bool separateWorld=!host && avatars.TryGetValue(transport.OwnerId,out hostAvatar) && !hostAvatar.Here;
            if(separateWorld && (entities.HasSnapshot || link.IsSynchronized))
            {
                entities.Clear();
                link.LoseBaseline();
                nextReady=0;
            }
            if (!host && !separateWorld && !link.IsSynchronized && connected && now >= nextReady)
            {
                transport.SendWorld(new WorldFrame { Kind = WorldMessage.Ready, Session = session });
                nextReady = now + 1.2f;
            }
            if (transport.IsListening && connected && now >= nextOffer)
            {
                transport.SendWorld(new WorldFrame { Kind = WorldMessage.Offer, Session = session });
                transport.SendWorld(new WorldFrame { Kind = WorldMessage.Clock, Session = session,
                    WorldTime = scene.TimeDirector.WorldTime() });
                nextOffer = now + 1.5f;
            }
            if (connected && now >= nextPose)
            {
                Transform player = scene.Player.transform;
                Vector3 position = player.position;
                Vector3 velocity = MeasurePlayerVelocity(scene.Player, position, now);
                lastPlayerPos = position;
                lastPoseSentAt = now;
                sbyte pitch = MeasurePitch();
                byte flags = MeasurePoseFlags(scene.Player);
                var pose = new WorldFrame { Kind = WorldMessage.Pose, Session = session,
                    Player = transport.IsListening ? transport.LocalPlayerId : 0,
                    Stamp = (uint)(now * 1000f), X = position.x, Y = position.y, Z = position.z,
                    Yaw = player.eulerAngles.y, VX = velocity.x, VY = velocity.y, VZ = velocity.z,
                    Region=(byte)scene.RegionRegistry.GetCurrentRegionSetId(), Pitch = pitch, Flags = flags };
                if (connected && (now >= poseHeartbeat || !WorldFrame.SamePose(sentPose,pose)))
                {
                    pose.Sequence=++sequence;
                    sentPose=pose;
                    poseHeartbeat=now+((flags & (PoseFlags.Vacuuming|PoseFlags.Shooting|PoseFlags.Jetpack))!=0?.10f:.25f);
                    transport.SendWorld(pose);
                }
                nextPose = now + 0.03f;
            }

            expired.Clear();
            foreach (var avatar in avatars)
            {
                if (now - avatar.Value.LastReceived > 4f) expired.Add(avatar.Key);
                else
                {
                    avatar.Value.SetNearby(avatar.Value.Here);
                    if(avatar.Value.Here)avatar.Value.Interpolate(Time.unscaledDeltaTime,now);
                }
            }
            foreach (ulong id in expired)
            {
                avatars[id].Remove();
                avatars.Remove(id);
                loss.Remove(id);
            }
            if (transport.IsListening && now >= nextEntities)
            {
                regions.Begin(scene);
                foreach(var a in avatars)
                    if(a.Value.Here && bags.ContainsKey(a.Key))regions.Include(scene,a.Value.Position);
                regions.Commit();
                foreach (var avatar in avatars)
                {
                    ulong player = avatar.Key;
                    if(!avatar.Value.Here || !bags.ContainsKey(player))continue;
                    bool baseline = pendingBaselines.Remove(player);
                    entities.BuildSnapshot(scene, session, player, avatar.Value.Position,
                        packet => transport.SendEntities(player, packet, baseline), baseline, avatar.Value);
                    if (baseline)
                    {
                        if (transport.IsLoopback) Debug.Log("[SRMP IP] Host sent ranch baseline");
                        SendGordoBursts(scene, player, true);
                        transport.SendWorldTo(player, new WorldFrame { Kind = WorldMessage.Baseline, Session = session });
                    }
                }
                nextEntities = now + 0.035f;
            }
            else if (!host)
            {
                entities.Tick(scene);
                if (connected && entities.HasSnapshot && link.RequestRefresh(now))
                {
                    SyncErrors++;
                    transport.SendWorld(new WorldFrame { Kind = WorldMessage.Refresh, Session = session });
                }
                if (now >= nextPendingFlush)
                {
                    plots.FlushPending(scene);
                    doors.FlushPending(scene);
                    worldSync.FlushPending(scene);
                    ApplyGordoBursts(scene);
                    nextPendingFlush = now + 0.5f;
                }
                if(separateWorld)
                    Status="Return to the same world region as the host / Вернитесь в тот же мир, что и хост";
                if (link.IsSynchronized && !entities.HasSnapshot)
                {
                    link.LoseBaseline();
                    Status = "Receiving ranch state / Получаем состояние ранчо";
                }
            }
            if (transport.IsListening && avatars.Count > 0 && now >= nextPlots)
            {
                bool fullRefresh = now >= nextPlotRefresh;
                plots.SendChanged(scene, transport, session, fullRefresh);
                nextPlots = now + 0.35f;
                if (fullRefresh) nextPlotRefresh = now + 10f;
            }
            if (transport.IsListening && avatars.Count > 0 && now >= nextWorldState)
            {
                bool refreshDoors=now>=nextDoorRefresh;
                doors.SendChanged(scene, transport, session, refreshDoors);
                worldSync.SendChanged(scene, transport, session, refreshDoors);
                SendGordoBursts(scene, 0, refreshDoors);
                CollectNearbyKeysForGuests(scene);
                if(refreshDoors)nextDoorRefresh=now+15f;
                int currency = scene.PlayerState != null ? scene.PlayerState.GetCurrency() : -1;
                if (currency >= 0 && (currency != lastCurrency || now >= nextCurrencyRefresh))
                {
                    lastCurrency = currency;
                    if(now>=nextCurrencyRefresh)
                    {
                        nextCurrencyRefresh=now+5f;
                        transport.SendWorld(Balance(scene,currency,session));
                    }
                    else transport.SendWorld(new WorldFrame { Kind=WorldMessage.Currency,Session=session,Currency=currency });
                }
                nextWorldState = now + 0.2f;
            }
            if (!host && !MenuOpen && link.IsSynchronized && Camera.main != null)
            {
                var camera = Camera.main.transform;
                var vac = scene.Player.GetComponentInChildren<WeaponVacuum>();
                bool vacPressed = SRInput.Actions.vac.IsPressed;
                if (vacPressed && now >= nextPull)
                {
                    Vector3 nozzle = vac != null && vac.vacOrigin != null ? vac.vacOrigin.transform.position : camera.position + camera.forward * 0.6f;
                    int count = entities.FindPullTargets(scene.PlayerState.Ammo, new Ray(camera.position, camera.forward), pullTargets);
                    nextPull = now + .025f;
                    for (int i = 0; i < count; i++)
                    {
                        long target = pullTargets[i];
                        entities.MarkPull(target, now, nozzle);
                        if (entities.NearLargo(target, camera.position))
                        {
                            largoUntil = now + .22f;
                            lastHeldId = target;
                            lastHeldAt = now;
                        }
                        transport.SendWorld(new WorldFrame { Kind = WorldMessage.Pull, Session = session, Actor = target });
                    }
                }
                else if (!vacPressed && entities.ActiveHeldLarge != 0)
                {
                    long dropped = entities.ActiveHeldLarge;
                    lastHeldId = dropped;
                    lastHeldAt = now;
                    entities.EndLocalHold(dropped);
                    transport.SendWorld(new WorldFrame { Kind = WorldMessage.DropHeld, Session = session, Actor = dropped });
                }
                bool holdingLarge = entities.ActiveHeldLarge != 0;
                if (holdingLarge != wasGuestHolding)
                {
                    wasGuestHolding = holdingLarge;
                    if (vac != null && VacAnimatorField != null && AnimHoldingIdField != null)
                    {
                        var anim = VacAnimatorField.GetValue(vac) as Animator;
                        if (anim != null) anim.SetBool((int)AnimHoldingIdField.GetValue(vac), holdingLarge);
                    }
                }
                if (SRInput.Actions.attack.WasPressed && (entities.ActiveHeldLarge != 0 || (lastHeldId != 0 && now - lastHeldAt < .35f)))
                {
                    TryLaunchHeld(vac);
                }
            }
        }

        private Vector3 MeasurePlayerVelocity(GameObject player, Vector3 position, float now)
        {
            var controller = player.GetComponent<CharacterController>();
            if (controller != null && controller.velocity.sqrMagnitude > 0.0001f)
                return ClampVelocity(controller.velocity);
            if (lastPoseSentAt > 0f)
            {
                float dt = now - lastPoseSentAt;
                if (dt > 0.005f && dt < 0.5f)
                    return ClampVelocity((position - lastPlayerPos) / dt);
            }
            return Vector3.zero;
        }

        private static Vector3 ClampVelocity(Vector3 velocity)
        {
            if (velocity.sqrMagnitude > 40000f) return Vector3.zero;
            return velocity;
        }

        private static sbyte MeasurePitch()
        {
            Camera cam = Camera.main;
            if (cam == null) return 0;
            float angle = cam.transform.eulerAngles.x;
            if (angle > 180f) angle -= 360f;
            return (sbyte)Mathf.RoundToInt(Mathf.Clamp(angle, -85f, 85f));
        }

        private byte MeasurePoseFlags(GameObject player)
        {
            byte flags = 0;
            if (!MenuOpen)
            {
                WeaponVacuum vac = player.GetComponentInChildren<WeaponVacuum>();
                if ((vac != null && vac.InVacMode()) || SRInput.Actions.vac.IsPressed) flags |= PoseFlags.Vacuuming;
                if (SRInput.Actions.attack.IsPressed) flags |= PoseFlags.Shooting;
            }
            var controller = player.GetComponent<CharacterController>();
            if (controller == null || controller.isGrounded) flags |= PoseFlags.Grounded;
            var events = player.GetComponent<vp_FPPlayerEventHandler>();
            if (events != null && events.Jetpack != null && events.Jetpack.Active) flags |= PoseFlags.Jetpack;
            if (events != null && events.Run.Active) flags |= PoseFlags.Sprinting;
            return flags;
        }

        private void Receive(ulong sender, WorldFrame frame)
        {
            bool host = transport.IsListening;
            if (frame.Kind == WorldMessage.Offer)
            {
                if (!host)
                {
                    if (session != 0 && frame.Session != session) Stop();
                    link.Offer(frame.Session, Time.realtimeSinceStartup);
                    if (session != 0 && !awaitingScene && !link.IsSynchronized)
                        Status = "Receiving ranch state / Получаем состояние ранчо";
                }
                return;
            }
            if (frame.Kind == WorldMessage.Stop)
            {
                if (host) return;
                if (session == frame.Session) Stop();
                link.Stop(frame.Session);
                return;
            }
            var scene = SceneContext.Instance;
            if (frame.Session != session || awaitingScene || Levels.isMainMenu() || scene == null) return;
            if (frame.Kind == WorldMessage.Refresh)
            {
                if (!host || !bags.ContainsKey(sender) || !avatars.ContainsKey(sender)) return;
                float allowedAt;
                float received = Time.realtimeSinceStartup;
                if (refreshAllowedAt.TryGetValue(sender, out allowedAt) && received < allowedAt) return;
                refreshAllowedAt[sender] = received + 1f;
                pendingBaselines.Add(sender);
                nextEntities = 0;
                return;
            }
            if (frame.Kind == WorldMessage.Ready)
            {
                if (host)
                {
                    float nowReady=Time.realtimeSinceStartup;
                    float allowed;
                    if(refreshAllowedAt.TryGetValue(sender,out allowed) && nowReady<allowed)return;
                    refreshAllowedAt[sender]=nowReady+.75f;
                    if (!bags.ContainsKey(sender)) bags.Add(sender, new GuestBag());
                    pendingBaselines.Add(sender);
                    transport.SendWorldTo(sender, new WorldFrame { Kind = WorldMessage.Clock, Session = session,
                        WorldTime = scene.TimeDirector.WorldTime() });
                    if (scene.PlayerState != null)
                    {
                        int currency = scene.PlayerState.GetCurrency();
                        // This unicast must not advance the last balance broadcast to the other guests.
                        transport.SendWorldTo(sender, Balance(scene,currency,session));
                    }
                    transport.SendTeam(Team(scene,session),sender);
                    SendInventory(sender);
                    plots.SendAllTo(scene, transport, sender, session);
                    doors.SendAllTo(scene, transport, sender, session);
                    worldSync.SendAllTo(scene, transport, sender, session);
                    nextEntities = 0;
                }
                return;
            }
            if (frame.Kind == WorldMessage.Baseline)
            {
                if (!host)
                {
                    link.Acknowledge();
                    ReportSynchronized();
                    if (transport.IsLoopback && link.IsSynchronized) Debug.Log("[SRMP IP] Guest synchronized");
                }
                return;
            }
            if (frame.Kind == WorldMessage.Clock)
            {
                if (!host)
                {
                    var world = scene.GameModel.GetWorldModel();
                    double drift = frame.WorldTime - world.worldTime;
                    if (Math.Abs(drift) > 90.0) world.worldTime = frame.WorldTime;
                    else if (Math.Abs(drift) > 1.5) world.worldTime += drift * 0.5;
                }
                return;
            }
            if (frame.Kind == WorldMessage.Currency)
            {
                if (!host) ApplyBalance(scene,frame);
                return;
            }
            if (frame.Kind == WorldMessage.TutorialShot || frame.Kind == WorldMessage.TutorialCorral)
            {
                if (!host) ApplyGuestTutorial(scene, frame);
                return;
            }
            if (frame.Kind == WorldMessage.Inventory)
            {
                if (!host && WorldFrame.IsNewer(frame.Sequence, inventoryRevision))
                {
                    inventoryRevision = frame.Sequence;
                    if (!GuestBag.Apply(scene.PlayerState.Ammo, frame))
                    {
                        SyncErrors++;
                        // Retry from the host's ordered snapshot, including cleared slots.
                        if (link.IsSynchronized) Resync();
                        Status = "Tank unavailable / Нет места в вакпаке";
                    }
                    else if (frame.Actor != 0)
                    {
                        ApplyGuestCapture(entities, scene, frame);
                    }
                }
                return;
            }
            if (frame.Kind == WorldMessage.WaterSpray)
            {
                if (!host)
                    GuestWaterEffect.Spawn(new Vector3(frame.X, frame.Y, frame.Z), new Vector3(frame.VX, frame.VY, frame.VZ), (Identifiable.Id)frame.Species);
                return;
            }
            if (frame.Kind == WorldMessage.AirBurst && !host)
            {
                var guestVac = scene.Player == null ? null : scene.Player.GetComponentInChildren<WeaponVacuum>();
                Vector3 origin = new Vector3(frame.X, frame.Y, frame.Z);
                if (guestVac != null)
                {
                    if (guestVac.airBurstFX != null) SRBehaviour.SpawnAndPlayFX(guestVac.airBurstFX, origin, Quaternion.identity);
                    if (guestVac.vacBurstCue != null) SECTR_AudioSystem.Play(guestVac.vacBurstCue, origin, false);
                }
                return;
            }
            if (frame.Kind == WorldMessage.LaunchHeld || frame.Kind == WorldMessage.DropHeld ||
                frame.Kind == WorldMessage.AirBurst || frame.Kind == WorldMessage.TakeLiquid)
            {
                if (!host) return;
                RemoteAvatar requester;
                float receivedAt = Time.realtimeSinceStartup;
                if (!avatars.TryGetValue(sender, out requester) || !requester.Here || receivedAt - requester.LastReceived > 1.5f) return;
                if (frame.Kind == WorldMessage.LaunchHeld)
                {
                    if (entities.LaunchHeld(scene, frame.Actor, requester, new Vector3(frame.X, frame.Y, frame.Z)))
                        nextEntities = Mathf.Min(nextEntities, receivedAt + 0.01f);
                }
                else if (frame.Kind == WorldMessage.DropHeld)
                {
                    entities.DropHeld(scene, frame.Actor, requester);
                    nextEntities = Mathf.Min(nextEntities, receivedAt + 0.01f);
                }
                else if (frame.Kind == WorldMessage.AirBurst)
                {
                    entities.ApplyAirBurst(scene, requester, new Vector3(frame.X, frame.Y, frame.Z));
                    nextEntities = receivedAt;
                }
                else if (frame.Kind == WorldMessage.TakeLiquid)
                {
                    GuestBag bag;
                    if (!bags.TryGetValue(sender, out bag)) return;
                    var liquidId = (Identifiable.Id)frame.Species;
                    if (bag.ClaimLiquid(liquidId))
                    {
                        if (bag.ReplacedLiquid != Identifiable.Id.NONE)
                            if (!transport.SendWorldTo(sender, bag.State(session, bag.ReplacedLiquid))) unsentBags.Add(sender);
                        if (!transport.SendWorldTo(sender, bag.State(session, liquidId))) unsentBags.Add(sender);
                    }
                }
                return;
            }
            if (frame.Kind == WorldMessage.Pull || frame.Kind == WorldMessage.Release)
            {
                if (!host) return;
                RemoteAvatar requester;
                float receivedAt = Time.realtimeSinceStartup;
                if (!avatars.TryGetValue(sender, out requester) || !requester.Here || receivedAt - requester.LastReceived > 0.6f) return;
                if (frame.Kind == WorldMessage.Pull)
                {
                    PullWindow requests;
                    if (!pullAllowedAt.TryGetValue(sender,out requests))
                        pullAllowedAt.Add(sender,requests=new PullWindow());
                    if (!requests.Accept(frame.Actor,receivedAt)) return;
                }
                GuestBag bag;
                if (!bags.TryGetValue(sender, out bag)) return;
                bag.Changed = Identifiable.Id.NONE;
                bool acted = frame.Kind == WorldMessage.Pull
                    ? entities.Pull(scene, frame.Actor, requester.Position, bag, requester)
                    : bag.Release(scene, requester.Position, frame, sender);
                if (bag.Changed != Identifiable.Id.NONE)
                {
                    var update = bag.State(session,bag.Changed);
                    if (frame.Kind == WorldMessage.Pull) update.Actor=frame.Actor;
                    if(!transport.SendWorldTo(sender,update))unsentBags.Add(sender);
                }
                if (acted)
                {
                    nextEntities = Mathf.Min(nextEntities, receivedAt + 0.01f);
                    if (frame.Kind == WorldMessage.Release)
                    {
                        if (Identifiable.IsLiquid((Identifiable.Id)frame.Species))
                        {
                            transport.SendWorld(new WorldFrame
                            {
                                Kind = WorldMessage.WaterSpray,
                                Session = session,
                                Player = sender,
                                Species = frame.Species,
                                X = bag.LastSpawnPos.x, Y = bag.LastSpawnPos.y, Z = bag.LastSpawnPos.z,
                                VX = bag.LastSpawnVel.x, VY = bag.LastSpawnVel.y, VZ = bag.LastSpawnVel.z
                            });
                        }
                        transport.SendWorldTo(sender, new WorldFrame
                        {
                            Kind = WorldMessage.TutorialShot, Session = session, Species = frame.Species
                        });
                    }
                }
                return;
            }
            if (frame.Kind!=WorldMessage.Pose || (host && frame.Player != 0)) return;
            if (host) frame.Player = sender;
            if (frame.Player == 0 || frame.Player == transport.LocalPlayerId) return;

            float now = Time.realtimeSinceStartup;
            PoseWindow window;
            if (!loss.TryGetValue(frame.Player,out window) && avatars.Count<7)
                loss.Add(frame.Player,window=new PoseWindow());
            if (window!=null) window.Record(frame.Sequence);
            RemoteAvatar avatar;
            if (!avatars.TryGetValue(frame.Player, out avatar))
            {
                if (avatars.Count >= 7) return;
                avatar = new RemoteAvatar(transport.PlayerName(frame.Player));
                avatars.Add(frame.Player, avatar);
            }
            else if (!WorldFrame.IsNewer(frame.Sequence, avatar.Sequence)) return;
            avatar.Apply(frame, now);
            if (host) transport.SendWorld(frame);
        }

        internal static void ApplyGuestCapture(EntityMirrors mirrors, SceneContext scene, WorldFrame update)
        {
            mirrors.Collect(update.Actor, scene);
            scene.TutorialDirector.OnVac((Identifiable.Id)update.Species);
        }

        private void ReceiveEntities(EntityFrame snapshot)
        {
            var scene = SceneContext.Instance;
            if (session != snapshot.Session || awaitingScene || Levels.isMainMenu() || scene == null || scene.Player == null) return;
            if(snapshot.Region!=(byte)scene.RegionRegistry.GetCurrentRegionSetId())return;
            if (entities.Receive(snapshot, scene)) { link.SetSnapshot(Time.realtimeSinceStartup); ReportSynchronized(); }
        }

        private void ReportSynchronized()
        {
            if (link.IsSynchronized) Status = "Ranch state received / Получены данные ранчо";
        }

        private void ReceivePlot(PlotFrame snapshot)
        {
            var scene = SceneContext.Instance;
            if (session != snapshot.Session || awaitingScene || Levels.isMainMenu() || scene == null) return;
            if (plots.Receive(scene, snapshot)) worldSync.FlushPending(scene);
        }

        private void ReceiveDoor(DoorFrame snapshot)
        {
            var scene = SceneContext.Instance;
            if (session != snapshot.Session || awaitingScene || Levels.isMainMenu() || scene == null) return;
            if (snapshot.GordoBurst)
            {
                burstGordos.Add(snapshot.Location);
                HideGordo(scene, snapshot.Location);
            }
            else if (snapshot.Feeding)
            {
                if (!burstGordos.Contains(snapshot.Location))
                {
                    meals[snapshot.Location] = snapshot.State;
                    ApplyMeals(scene,snapshot.Location,snapshot.State);
                }
            }
            else doors.Receive(scene, snapshot);
        }

        internal void Stop()
        {
            if (session != 0 && transport.IsListening)
                transport.SendWorld(new WorldFrame { Kind = WorldMessage.Stop, Session = session });
            poseHeartbeat=0;
            inventoryRevision = releaseSequence = 0;
            if(active==this)active=null;
            lastRegion=-1;
            session = 0;
            lastCurrency = -1;
            link.Reset();
            awaitingScene = false;
            GuestVacuumActive = false;
            if (guestSession == this) guestSession = null;
            DropMirrors();
            Status = guestProfile ? "Session closed. Return to the main menu / Сессия закрыта. Выйдите в главное меню" : null;
        }

        private void ForgetPeer(ulong player)
        {
            RemoteAvatar avatar;
            if (avatars.TryGetValue(player, out avatar))
            {
                avatar.Remove();
                avatars.Remove(player);
            }
            unsentBags.Remove(player);
            loss.Remove(player);
            entities.Forget(player);
            purchaseAt.Remove(player);
            pullAllowedAt.Remove(player);
            refreshAllowedAt.Remove(player);
            pendingBaselines.Remove(player);
            GuestBag bag;
            if (bags.TryGetValue(player, out bag)) bag.Reconnect();
        }

        private void DropMirrors()
        {
            purchaseAt.Clear();
            regions.Clear();
            map.Clear();
            pullAllowedAt.Clear();
            refreshAllowedAt.Clear();
            pendingBaselines.Clear();
            foreach (RemoteAvatar avatar in avatars.Values) avatar.Remove();
            unsentBags.Clear();
            loss.Clear();
            avatars.Clear();
            entities.Clear();
            plots.Reset();
            doors.Reset();
            worldSync.Reset();
            lastHeldId = 0;
            wasGuestHolding = false;
            burstGordos.Clear();
            meals.Clear();
            sentGordos.Clear();
        }

        private void ReceiveWorldSync(ulong sender, WorldSyncFrame frame)
        {
            var scene = SceneContext.Instance;
            if (session != frame.Session || awaitingScene || Levels.isMainMenu() || scene == null) return;
            if (transport.IsListening)
            {
                GuestBag bag;
                if (!bags.TryGetValue(sender, out bag)) return;
                if (frame.Action == WorldSyncAction.RequestPlotTake)
                {
                    bag.Changed = Identifiable.Id.NONE;
                    if (worldSync.HandleGuestPlotTake(scene, frame, bag))
                    {
                        if (bag.Changed != Identifiable.Id.NONE)
                            if (!transport.SendWorldTo(sender, bag.State(session, bag.Changed))) unsentBags.Add(sender);
                        nextWorldState = 0f;
                    }
                    return;
                }
                if (worldSync.HandleGuestRequest(scene, frame))
                {
                    nextPlots = 0f;
                    nextWorldState = 0f;
                }
                return;
            }
            worldSync.ReceiveHostState(scene, frame);
        }

        private bool TryLaunchHeld(WeaponVacuum vac)
        {
            if (Camera.main == null || MenuOpen || !link.IsSynchronized) return false;
            float now = Time.realtimeSinceStartup;
            long target = entities.ActiveHeldLarge != 0 ? entities.ActiveHeldLarge : (now - lastHeldAt < .35f ? lastHeldId : 0);
            if (target == 0) return false;
            Vector3 aim = Camera.main.transform.forward.normalized;
            float speed = vac != null && vac.ejectSpeed > 1f ? vac.ejectSpeed : 24f;
            entities.BeginLocalLaunch(target, aim, speed, now);
            lastHeldId = 0;
            lastHeldAt = 0f;
            largoUntil = now + .22f;
            nextPull = Mathf.Max(nextPull, now + .25f);
            transport.SendWorld(new WorldFrame
            {
                Kind = WorldMessage.LaunchHeld,
                Session = session,
                Actor = target,
                X = aim.x, Y = aim.y, Z = aim.z
            });
            if (vac != null)
            {
                if (vac.vacShootCue != null)
                    SECTR_AudioSystem.Play(vac.vacShootCue, vac.transform.position, false);
                if (vac.shootFX != null && vac.vacOrigin != null)
                    SRBehaviour.SpawnAndPlayFX(vac.shootFX, vac.vacOrigin.transform.position, vac.vacOrigin.transform.rotation);
            }
            return true;
        }

        internal static bool AllowLocalConsume(WeaponVacuum __instance, HashSet<GameObject> __0)
        {
            if (!GuestVacuumActive && !MultiplayerProfile.SmokeInput.HasValue) return true;
            if (__instance != null && __instance.siloActivator != null) __instance.siloActivator.enabled = false;
            var guest = guestSession;
            var scene = SceneContext.Instance;
            if (guest != null && __0 != null && !MenuOpen && guest.link.IsSynchronized && scene != null && scene.PlayerState != null)
            {
                float now = Time.realtimeSinceStartup;
                bool hasLiquidSlot = scene.PlayerState.HasUpgrade(PlayerState.Upgrade.LIQUID_SLOT);
                foreach (var obj in __0)
                {
                    if (obj == null) continue;
                    if (hasLiquidSlot && now >= guest.nextLiquid)
                    {
                        var source = obj.GetComponentInParent<LiquidSource>();
                        if (source != null && source.Available() && Identifiable.IsLiquid(source.liquidId))
                        {
                            bool canTake = scene.PlayerState.Ammo.CouldAddToSlot(source.liquidId)
                                || (source.liquidId == Identifiable.Id.MAGIC_WATER_LIQUID && scene.PlayerState.Ammo.GetCount(Identifiable.Id.WATER_LIQUID) > 0);
                            if (canTake)
                            {
                                guest.nextLiquid = now + 0.12f;
                                guest.transport.SendWorld(new WorldFrame
                                {
                                    Kind = WorldMessage.TakeLiquid,
                                    Session = guest.session,
                                    Species = (short)source.liquidId
                                });
                                if (__instance != null && __instance.captureFX != null && __instance.vacOrigin != null)
                                    SRBehaviour.SpawnAndPlayFX(__instance.captureFX, __instance.vacOrigin, Vector3.zero, Quaternion.identity);
                                break;
                            }
                        }
                    }
                    if (now >= guest.nextSiloTake)
                    {
                        var catcher = obj.GetComponentInParent<SiloCatcher>();
                        if (catcher != null && guest.TryTakeFromCatcher(scene, catcher, __instance, now))
                            break;
                    }
                }
                if (now >= guest.nextSiloTake && Camera.main != null)
                {
                    var cam = Camera.main.transform;
                    foreach (var hit in Physics.RaycastAll(cam.position, cam.forward, 5.5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide))
                    {
                        var catcher = hit.transform.GetComponentInParent<SiloCatcher>();
                        if (catcher != null && guest.TryTakeFromCatcher(scene, catcher, __instance, now))
                            break;
                    }
                }
            }
            return false;
        }

        private bool TryTakeFromCatcher(SceneContext scene, SiloCatcher catcher, WeaponVacuum vac, float now)
        {
            string plotKey;
            byte packedSlot;
            Identifiable.Id itemId;
            if (!RanchWorldSync.TryDescribeCatcher(scene, catcher, out plotKey, out packedSlot, out itemId)
                || !scene.PlayerState.Ammo.CouldAddToSlot(itemId))
                return false;
            nextSiloTake = now + 0.11f;
            byte[] pkt = new WorldSyncFrame
            {
                Session = session,
                Action = WorldSyncAction.RequestPlotTake,
                Location = plotKey,
                State = packedSlot
            }.Encode();
            if (pkt != null) transport.SendWorldSync(pkt);
            if (vac != null && vac.captureFX != null && vac.vacOrigin != null)
                SRBehaviour.SpawnAndPlayFX(vac.captureFX, vac.vacOrigin, Vector3.zero, Quaternion.identity);
            return true;
        }

        internal static bool AllowLocalExpel(WeaponVacuum __instance)
        {
            if (!GuestVacuumActive && !MultiplayerProfile.SmokeInput.HasValue) return true;
            if (__instance == null || SceneContext.Instance == null || SceneContext.Instance.PlayerState == null) return false;
            var guest = guestSession;
            if (guest != null && guest.TryLaunchHeld(__instance)) return false;
            if (SceneContext.Instance.PlayerState.Ammo.HasSelectedAmmo())
            {
                if (guest == null || Time.realtimeSinceStartup < guest.largoUntil || MenuOpen || !guest.link.IsSynchronized || Camera.main == null) return false;
                Vector3 aim = Camera.main.transform.forward;
                var selectedId = SceneContext.Instance.PlayerState.Ammo.GetSelectedId();
                guest.transport.SendWorld(new WorldFrame
                {
                    Kind = WorldMessage.Release,
                    Session = guest.session,
                    Sequence = ++guest.releaseSequence,
                    Species = (short)selectedId,
                    X = aim.x, Y = aim.y, Z = aim.z
                });
                if (Identifiable.IsLiquid(selectedId))
                {
                    Vector3 origin = __instance.vacOrigin != null ? __instance.vacOrigin.transform.position : Camera.main.transform.position + aim * 0.6f;
                    float speed = (__instance.ejectSpeed > 1f ? __instance.ejectSpeed : 18f) * 0.85f;
                    GuestWaterEffect.Spawn(origin, aim.normalized * speed, selectedId);
                }
                if (__instance.vacShootCue != null)
                    SECTR_AudioSystem.Play(__instance.vacShootCue, __instance.transform.position, false);
                if (__instance.shootFX != null && __instance.vacOrigin != null)
                    SRBehaviour.SpawnAndPlayFX(__instance.shootFX, __instance.vacOrigin.transform.position, __instance.vacOrigin.transform.rotation);
            }
            else if (__instance.vacShootEmptyCue != null)
                SECTR_AudioSystem.Play(__instance.vacShootEmptyCue, __instance.transform.position, false);
            return false;
        }

        internal static void OnAirBurstPrefix(WeaponVacuum __instance)
        {
            var scene = SceneContext.Instance;
            if (scene == null || scene.PlayerState == null || __instance == null) return;
            if (scene.PlayerState.GetCurrEnergy() < __instance.staminaPerBurst) return;
            float now = Time.realtimeSinceStartup;
            if (GuestVacuumActive)
            {
                var guest = guestSession;
                if (guest == null || MenuOpen || !guest.link.IsSynchronized || now < guest.nextBurst) return;
                guest.nextBurst = now + 0.30f;
                Vector3 aim = Camera.main != null ? Camera.main.transform.forward.normalized : scene.Player.transform.forward;
                guest.transport.SendWorld(new WorldFrame
                {
                    Kind = WorldMessage.AirBurst,
                    Session = guest.session,
                    X = aim.x, Y = aim.y, Z = aim.z
                });
                return;
            }
            var host = active;
            if (host != null && host.IsRunning && host.transport.IsListening && host.transport.HasConnectedPeers && now >= host.nextBurst)
            {
                host.nextBurst = now + 0.30f;
                Vector3 pos = __instance.vacOrigin != null ? __instance.vacOrigin.transform.position : scene.Player.transform.position + Vector3.up * 1.45f;
                host.transport.SendWorld(new WorldFrame
                {
                    Kind = WorldMessage.AirBurst,
                    Session = host.session,
                    X = pos.x, Y = pos.y, Z = pos.z
                });
            }
        }

        internal static void OnHostExpelActor(GameObject __0)
        {
            var host = active;
            if (host == null || !host.IsRunning || !host.transport.IsListening || !host.transport.HasConnectedPeers || __0 == null) return;
            var ident = __0.GetComponent<Identifiable>();
            if (ident == null || !Identifiable.IsLiquid(ident.id)) return;
            var body = __0.GetComponent<Rigidbody>();
            Vector3 pos = __0.transform.position;
            Vector3 vel = body != null ? body.velocity : Vector3.zero;
            host.transport.SendWorld(new WorldFrame
            {
                Kind = WorldMessage.WaterSpray,
                Session = host.session,
                Species = (short)ident.id,
                X = pos.x, Y = pos.y, Z = pos.z,
                VX = vel.x, VY = vel.y, VZ = vel.z
            });
        }

        internal static void KeepGuestHoldingAnim(WeaponVacuum __instance)
        {
            if (!GuestVacuumActive || guestSession == null || __instance == null || guestSession.entities.ActiveHeldLarge == 0) return;
            if (VacAnimatorField != null && AnimHoldingIdField != null)
            {
                var anim = VacAnimatorField.GetValue(__instance) as Animator;
                if (anim != null) anim.SetBool((int)AnimHoldingIdField.GetValue(__instance), true);
            }
        }

        internal static bool AllowKeyTrigger()
        {
            return !GuestVacuumActive || AllowDupe;
        }

        internal static bool AllowSpendKey(ref bool __result)
        {
            if (!AllowDupe || active == null || !active.IsRunning) return true;
            __result = true;
            return false;
        }

        internal static bool GuestUnlockMap(ZoneDirector.Zone __0)
        {
            if (!GuestVacuumActive) return true;
            var guest = guestSession;
            if (guest == null || !guest.link.IsSynchronized) return false;
            byte[] pkt = new WorldSyncFrame { Session = guest.session, Action = WorldSyncAction.RequestMapUnlock, Value = (int)__0 }.Encode();
            if (pkt != null) guest.transport.SendWorldSync(pkt);
            return false;
        }

        internal static bool GuestStepFeederSpeed(SlimeFeeder __instance)
        {
            if (!GuestVacuumActive) return true;
            var guest = guestSession;
            var scene = SceneContext.Instance;
            if (guest == null || !guest.link.IsSynchronized || scene == null) return false;
            string key = RanchWorldSync.FindFeederPlotKey(scene, __instance);
            if (string.IsNullOrEmpty(key)) return false;
            byte[] pkt = new WorldSyncFrame { Session = guest.session, Action = WorldSyncAction.RequestFeederSpeed, Location = key }.Encode();
            if (pkt != null) guest.transport.SendWorldSync(pkt);
            return false;
        }

        private void CollectNearbyKeysForGuests(SceneContext scene)
        {
            if (scene == null || scene.PlayerState == null || SlimeKey.allKeys == null || SlimeKey.allKeys.Count == 0) return;
            for (int i = SlimeKey.allKeys.Count - 1; i >= 0; i--)
            {
                var key = SlimeKey.allKeys[i];
                if (key == null || !key.gameObject.activeInHierarchy) continue;
                Vector3 keyPos = key.transform.position;
                bool touched = false;
                foreach (var avatar in avatars.Values)
                {
                    if (!avatar.Here) continue;
                    if ((avatar.Position + Vector3.up - keyPos).sqrMagnitude <= 7.84f) { touched = true; break; }
                }
                if (!touched) continue;
                scene.PlayerState.AddKey();
                if (key.pickupFX != null) SRBehaviour.SpawnAndPlayFX(key.pickupFX, keyPos, Quaternion.identity);
                Destroyer.DestroyActor(key.gameObject, "SRMP guest key pickup", false);
            }
        }

        internal static bool GuestDoorUnlock(AccessDoorUI __instance)
        {
            if (!GuestVacuumActive) return true;
            var guest = guestSession;
            var door = RanchWorldSync.GetDoor(__instance);
            if (guest == null || !guest.link.IsSynchronized || door == null || string.IsNullOrEmpty(door.id)) return false;
            byte[] pkt = new WorldSyncFrame { Session = guest.session, Action = WorldSyncAction.RequestDoorUnlock, Location = door.id }.Encode();
            if (pkt != null) guest.transport.SendWorldSync(pkt);
            if (__instance != null) __instance.Close();
            return false;
        }

        internal static bool GuestGateActivate(SlimeGateActivator __instance)
        {
            if (!GuestVacuumActive) return true;
            var guest = guestSession;
            var door = RanchWorldSync.GetGateDoor(__instance);
            if (guest == null || !guest.link.IsSynchronized || door == null || string.IsNullOrEmpty(door.id)) return false;
            byte[] pkt = new WorldSyncFrame { Session = guest.session, Action = WorldSyncAction.RequestDoorUnlock, Location = door.id }.Encode();
            if (pkt != null) guest.transport.SendWorldSync(pkt);
            return false;
        }

        internal static bool GuestPodActivate(TreasurePod __instance)
        {
            if (!GuestVacuumActive) return true;
            var guest = guestSession;
            if (guest == null || !guest.link.IsSynchronized || __instance == null || string.IsNullOrEmpty(__instance.id)) return false;
            byte[] pkt = new WorldSyncFrame { Session = guest.session, Action = WorldSyncAction.RequestPodOpen, Location = __instance.id }.Encode();
            if (pkt != null) guest.transport.SendWorldSync(pkt);
            return false;
        }

        internal static bool GuestSwitchActivate(WorldStateMasterSwitch __instance)
        {
            if (!GuestVacuumActive) return true;
            var guest = guestSession;
            if (guest == null || !guest.link.IsSynchronized || __instance == null || string.IsNullOrEmpty(__instance.id)) return false;
            byte[] pkt = new WorldSyncFrame { Session = guest.session, Action = WorldSyncAction.RequestSwitchToggle, Location = __instance.id }.Encode();
            if (pkt != null) guest.transport.SendWorldSync(pkt);
            return false;
        }

        internal static bool GuestBuyPlot(LandPlotUI __instance, LandPlotUI.PlotPurchaseItem plot, ref bool __result)
        {
            if (!GuestVacuumActive) return true;
            __result = false;
            var guest = guestSession;
            var scene = SceneContext.Instance;
            if (guest == null || !guest.link.IsSynchronized || scene == null || plot == null || plot.plotPrefab == null) return false;
            var lp = plot.plotPrefab.GetComponent<LandPlot>();
            string key = RanchWorldSync.FindPlotKey(scene, RanchWorldSync.GetPlot(__instance));
            if (lp == null || string.IsNullOrEmpty(key)) return false;
            byte[] pkt = new WorldSyncFrame
            {
                Session = guest.session,
                Action = WorldSyncAction.RequestPlotBuy,
                Location = key,
                State = (byte)lp.typeId,
                Extra = plot.cost
            }.Encode();
            if (pkt != null) guest.transport.SendWorldSync(pkt);
            if (__instance != null) __instance.Close();
            return false;
        }

        internal static bool GuestUpgradePlot(LandPlotUI __instance, LandPlot.Upgrade upgrade, int cost)
        {
            if (!GuestVacuumActive) return true;
            var guest = guestSession;
            var scene = SceneContext.Instance;
            if (guest == null || !guest.link.IsSynchronized || scene == null) return false;
            string key = RanchWorldSync.FindPlotKey(scene, RanchWorldSync.GetPlot(__instance));
            if (string.IsNullOrEmpty(key)) return false;
            byte[] pkt = new WorldSyncFrame
            {
                Session = guest.session,
                Action = WorldSyncAction.RequestPlotUpgrade,
                Location = key,
                State = (byte)upgrade,
                Extra = cost
            }.Encode();
            if (pkt != null) guest.transport.SendWorldSync(pkt);
            if (__instance != null) __instance.Close();
            return false;
        }

        internal static bool GuestReplacePlot(LandPlotUI __instance, GameObject replacementPrefab)
        {
            if (!GuestVacuumActive) return true;
            var guest = guestSession;
            var scene = SceneContext.Instance;
            if (guest == null || !guest.link.IsSynchronized || scene == null || replacementPrefab == null) return false;
            var lp = replacementPrefab.GetComponent<LandPlot>();
            string key = RanchWorldSync.FindPlotKey(scene, RanchWorldSync.GetPlot(__instance));
            if (lp == null || lp.typeId != LandPlot.Id.EMPTY || string.IsNullOrEmpty(key)) return false;
            byte[] pkt = new WorldSyncFrame
            {
                Session = guest.session,
                Action = WorldSyncAction.RequestPlotClear,
                Location = key
            }.Encode();
            if (pkt != null) guest.transport.SendWorldSync(pkt);
            if (__instance != null) __instance.Close();
            return false;
        }

        public void Dispose()
        {
            Stop();
            transport.TeamReceived -= ReceiveTeam;
            transport.PeerClosed -= ForgetPeer;
            transport.WorldReceived -= Receive;
            transport.EntitiesReceived -= ReceiveEntities;
            transport.PlotReceived -= ReceivePlot;
            transport.DoorReceived -= ReceiveDoor;
            transport.WorldSyncReceived -= ReceiveWorldSync;
        }
    }
}
