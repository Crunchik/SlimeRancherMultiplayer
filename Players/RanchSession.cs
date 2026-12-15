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
        private readonly RanchLink link = new RanchLink();
        private readonly Dictionary<ulong, float> pullAllowedAt = new Dictionary<ulong, float>();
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
        internal bool Refreshing { get { return !transport.IsListening && link.Refreshing(Time.realtimeSinceStartup); } }
        private int lastRegion=-1;
        private float nextOffer;
        private float nextPose;
        private float nextEntities;
        private float nextPull;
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
            burstGordos.Clear();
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
            nextPull = 0;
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
            if (host) entities.ExpireHarvests(now);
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
                    poseHeartbeat=now+((flags & (PoseFlags.Vacuuming|PoseFlags.Shooting))!=0?.10f:.25f);
                    transport.SendWorld(pose);
                }
                nextPose = now + 0.04f;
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
                        packet => transport.SendEntities(player, packet, baseline),baseline);
                    if (baseline)
                    {
                        if (transport.IsLoopback) Debug.Log("[SRMP IP] Host sent ranch baseline");
                        SendGordoBursts(scene, player, true);
                        transport.SendWorldTo(player, new WorldFrame { Kind = WorldMessage.Baseline, Session = session });
                    }
                }
                nextEntities = now + 0.075f;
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
                SendGordoBursts(scene, 0, refreshDoors);
                if(refreshDoors)nextDoorRefresh=now+15f;
                int currency = scene.PlayerState != null ? scene.PlayerState.GetCurrency() : -1;
                if (currency >= 0 && (currency != lastCurrency || now >= nextCurrencyRefresh))
                {
                    lastCurrency = currency;
                    nextCurrencyRefresh = now + 5f;
                    transport.SendWorld(new WorldFrame { Kind = WorldMessage.Currency, Session = session, Currency = currency });
                }
                nextWorldState = now + 0.5f;
            }
            if (!host && !MenuOpen && link.IsSynchronized && Camera.main != null && SRInput.Actions.vac.IsPressed && now >= nextPull)
            {
                nextPull = now + 0.08f;
                Camera camera = Camera.main;
                long target = entities.FindPullTarget(scene.PlayerState.Ammo, new Ray(camera.transform.position, camera.transform.forward));
                if (target != 0) entities.MarkPull(target,now);
                if (target != 0) transport.SendWorld(new WorldFrame { Kind = WorldMessage.Pull, Session = session, Actor = target });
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
                        transport.SendWorldTo(sender, new WorldFrame { Kind = WorldMessage.Currency, Session = session, Currency = currency });
                    }
                    transport.SendTeam(Team(scene,session),sender);
                    SendInventory(sender);
                    plots.SendAllTo(scene, transport, sender, session);
                    doors.SendAllTo(scene, transport, sender, session);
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
                if (!host) scene.GameModel.GetPlayerModel().currency = frame.Currency;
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
            if (frame.Kind == WorldMessage.Pull || frame.Kind == WorldMessage.Release)
            {
                if (!host) return;
                RemoteAvatar requester;
                float receivedAt = Time.realtimeSinceStartup;
                float allowed;
                if (!avatars.TryGetValue(sender, out requester) || !requester.Here || receivedAt - requester.LastReceived > 0.6f) return;
                if (frame.Kind == WorldMessage.Pull)
                {
                    if (pullAllowedAt.TryGetValue(sender, out allowed) && receivedAt < allowed) return;
                    pullAllowedAt[sender] = receivedAt + 0.065f;
                }
                GuestBag bag;
                if (!bags.TryGetValue(sender, out bag)) return;
                bag.Changed = Identifiable.Id.NONE;
                bool acted = frame.Kind == WorldMessage.Pull
                    ? entities.Pull(scene, frame.Actor, requester.Position, bag)
                    : bag.Release(scene, requester.Position, frame, sender);
                if (bag.Changed != Identifiable.Id.NONE)
                {
                    var update = bag.State(session,bag.Changed);
                    if (frame.Kind == WorldMessage.Pull) update.Actor=frame.Actor;
                    if(!transport.SendWorldTo(sender,update))unsentBags.Add(sender);
                }
                if (acted)
                {
                    if (frame.Kind == WorldMessage.Release)
                        transport.SendWorldTo(sender, new WorldFrame
                        {
                            Kind = WorldMessage.TutorialShot, Session = session, Species = frame.Species
                        });
                    nextEntities = 0;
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
            plots.Receive(scene, snapshot);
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
            burstGordos.Clear();
            sentGordos.Clear();
        }

        internal static bool AllowLocalConsume(WeaponVacuum __instance)
        {
            if (!GuestVacuumActive && !MultiplayerProfile.SmokeInput.HasValue) return true;
            if (__instance != null && __instance.siloActivator != null) __instance.siloActivator.enabled = false;
            return false;
        }

        internal static bool AllowLocalExpel(WeaponVacuum __instance)
        {
            if (!GuestVacuumActive && !MultiplayerProfile.SmokeInput.HasValue) return true;
            if (__instance == null || SceneContext.Instance == null || SceneContext.Instance.PlayerState == null) return false;
            if (SceneContext.Instance.PlayerState.Ammo.HasSelectedAmmo())
            {
                var guest = guestSession;
                if (guest == null || MenuOpen || !guest.link.IsSynchronized || Camera.main == null) return false;
                Vector3 aim = Camera.main.transform.forward;
                guest.transport.SendWorld(new WorldFrame
                {
                    Kind = WorldMessage.Release,
                    Session = guest.session,
                    Sequence = ++guest.releaseSequence,
                    Species = (short)SceneContext.Instance.PlayerState.Ammo.GetSelectedId(),
                    X = aim.x, Y = aim.y, Z = aim.z
                });
                if (__instance.vacShootCue != null)
                    SECTR_AudioSystem.Play(__instance.vacShootCue, __instance.transform.position, false);
                if (__instance.shootFX != null && __instance.vacOrigin != null)
                    SRBehaviour.SpawnAndPlayFX(__instance.shootFX, __instance.vacOrigin.transform.position, __instance.vacOrigin.transform.rotation);
            }
            else if (__instance.vacShootEmptyCue != null)
                SECTR_AudioSystem.Play(__instance.vacShootEmptyCue, __instance.transform.position, false);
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
        }
    }
}
