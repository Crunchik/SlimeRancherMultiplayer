// Included only in builds produced by Build.ps1 -PairTest.
// Two isolated Unity instances exchange the mod's packets over loopback UDP.
using System;
using System.Net;
using System.Net.Sockets;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    public sealed partial class LobbyPanel
    {
        private UdpClient pair;
        private bool source;
        private float nextPair;
        private long testId;
        private readonly EntityMirrors probeMirrors=new EntityMirrors();
        private readonly GuestBag probeBag=new GuestBag();
        private int receivedSnapshots;
        private bool sentCapture;

        private readonly RanchWorldSync probeWorld = new RanchWorldSync();

        // Advance only the isolated test profile. The game's own trackers must
        // schedule each message after progress and prior reading prerequisites.
        private static void AdvanceStory(SceneContext scene)
        {
            var director = scene.ProgressDirector;
            var trackers = (System.Collections.IDictionary)HarmonyLib.AccessTools.Field(
                typeof(ProgressDirector), "delayedProgressTrackerDict").GetValue(director);
            var model = scene.GameModel.GetProgressModel();
            var world = scene.GameModel.GetWorldModel();
            double originalTime = world.worldTime;
            try
            {
                for (int i = 1; i <= 12; i++)
                {
                    string key = i == 12 ? "hobson_1" : "casey_" + i;
                    var id = (ProgressDirector.ProgressTrackerId)Enum.Parse(typeof(ProgressDirector.ProgressTrackerId), key, true);
                    object tracker = trackers[id];
                    var type = tracker.GetType();
                    var required = (ProgressDirector.ProgressType[])HarmonyLib.AccessTools.Field(type, "progressTypes").GetValue(tracker);
                    var counts = (int[])HarmonyLib.AccessTools.Field(type, "progressCounts").GetValue(tracker);
                    for (int j = 0; j < required.Length; j++)
                        if (director.GetProgress(required[j]) < counts[j]) director.SetProgress(required[j], counts[j]);
                    HarmonyLib.AccessTools.Method(type, "CheckReady").Invoke(tracker, null);
                    double due = model.GetDelayedProgressTime(id);
                    if (double.IsInfinity(due)) throw new Exception("Story locked at " + key);
                    world.worldTime = Math.Max(world.worldTime, due + 1);
                    HarmonyLib.AccessTools.Method(type, "Update").Invoke(tracker, null);
                    var mail = scene.GameModel.GetMailModel().allMail.Find(m => m.key == key);
                    if (mail == null) throw new Exception("Missing letter " + key);
                    scene.MailDirector.MarkRead(mail);
                    Debug.Log("[PAIR] native mail " + key + " after " + required[0]);
                }
            }
            finally { world.worldTime = originalTime; }
        }

        private void VerifyStory(SceneContext scene)
        {
            var mail = scene.GameModel.GetMailModel().allMail;
            int count = mail.FindAll(m => WorldSyncFrame.IsStoryMail(m.key)).Count;
            var final = mail.Find(m => m.key == "casey_11");
            if (count != 12 || final == null || final.read)
                throw new Exception("Story mail mismatch: " + count);
            var prefabs = Resources.FindObjectsOfTypeAll<MailUI>();
            if (prefabs.Length == 0) throw new Exception("Ranch mailbox UI missing");
            var ui = UnityEngine.Object.Instantiate(prefabs[0]);
            ui.gameObject.SetActive(true);
            HarmonyLib.AccessTools.Method(typeof(MailUI), "Select").Invoke(ui, new object[] { final });
            if (!final.read || !(bool)HarmonyLib.AccessTools.Field(typeof(ProgressDirector), "readyForCredits").GetValue(scene.ProgressDirector))
                throw new Exception("Final letter did not queue credits");
            scene.ProgressDirector.NoteReturnedToRanch();
            var credits = UnityEngine.Object.FindObjectOfType<CreditsUI>();
            if (credits == null) throw new Exception("Missing story credits");
            credits.gameObject.SetActive(false);
            ui.gameObject.SetActive(false);
            Debug.Log("[PAIR] 12 unique story letters, final read, credits UI created");
        }

        private bool harvestPair;
        private Vector3 cropEye;
        private RemoteAvatar cropGuest;
        private bool eyeReady;
        private int cropRequests;
        private readonly long[] cropTargets = new long[EntityMirrors.PullLimit];
        private readonly System.Collections.Generic.Dictionary<long,WorldFrame> receipts =
            new System.Collections.Generic.Dictionary<long,WorldFrame>();

        private System.Collections.IEnumerator PlaceProduce(SceneContext scene)
        {
            cropEye = scene.Player.transform.position + Vector3.up*10f;
            foreach (var id in new[]{Identifiable.Id.CARROT_VEGGIE,Identifiable.Id.POGO_FRUIT})
            {
                var point=cropEye + Vector3.up*(id==Identifiable.Id.CARROT_VEGGIE ? -4.5f : 4.5f);
                var stem=new GameObject("Pair stem");
                stem.transform.position=point;
                stem.AddComponent<Rigidbody>().isKinematic=true;
                var joint=stem.AddComponent<FixedJoint>();
                var food=SRBehaviour.InstantiateActor(GameContext.Instance.LookupDirector.GetPrefab(id),
                    scene.RegionRegistry.GetCurrentRegionSetId(),point,Quaternion.identity);
                yield return null;
                var crop=food.GetComponent<ResourceCycle>();
                crop.Attach(joint,null,null);
                crop.ImmediatelyRipen(1f);
            }
            cropGuest=new RemoteAvatar("Probe");
            cropGuest.Apply(new WorldFrame {X=cropEye.x,Y=cropEye.y-1.55f,Z=cropEye.z,
                Flags=PoseFlags.Vacuuming,Region=(byte)scene.RegionRegistry.GetCurrentRegionSetId()},Time.realtimeSinceStartup);
            eyeReady=true;
        }

        private bool ProbeCrops(SceneContext scene)
        {
            float now=Time.realtimeSinceStartup;
            var ammo=scene.PlayerState.Ammo;
            if (source)
            {
                probeMirrors.ExpireHarvests(now);
                probeMirrors.UpdateVacuumPulls(now);
            }
            else probeMirrors.Tick(scene);
            if(eyeReady && now>=nextPair)
            {
                nextPair=now+.074f;
                if(source)
                {
                    probeWorld.SendStoryMail(scene, 41, true, true, PairSend);
                    PairSend(WorldFrame.Encode(new WorldFrame {Session=41,Kind=WorldMessage.Pose,
                        X=cropEye.x,Y=cropEye.y,Z=cropEye.z}));
                    probeMirrors.BuildSnapshot(scene,41,2,cropEye,PairSend,true);
                    foreach(var receipt in receipts.Values)PairSend(WorldFrame.Encode(receipt));
                }
                else
                {
                    var aim=new Ray(cropEye,ammo.GetCount(Identifiable.Id.CARROT_VEGGIE)==0 ? Vector3.down : Vector3.up);
                    int n=probeMirrors.FindPullTargets(ammo,aim,cropTargets);
                    for(int i=0;i<n;i++)
                    {
                        probeMirrors.MarkPull(cropTargets[i],now);
                        if(++cropRequests%4!=0)
                            PairSend(WorldFrame.Encode(new WorldFrame{Session=41,Kind=WorldMessage.Pull,Actor=cropTargets[i]}));
                    }
                }
            }
            for(int i=0;i<256 && pair.Available>0;i++)
            {
                IPEndPoint remote=null;
                byte[] packet;
                try {packet=pair.Receive(ref remote);}
                catch(SocketException e){if(e.SocketErrorCode==SocketError.ConnectionReset)continue;throw;}
                WorldSyncFrame story;
                if (!source && WorldSyncFrame.TryDecode(packet, false, out story) && story.Session == 41)
                {
                    probeWorld.ReceiveHostState(scene, story);
                    continue;
                }
                EntityFrame snap;
                if(!source && EntityFrame.TryDecode(packet,out snap) && snap.Session==41)
                {
                    probeMirrors.Receive(snap,scene);
                    continue;
                }
                WorldFrame f;
                if(!WorldFrame.TryDecode(packet,out f) || f.Session!=41)continue;
                if(!source && f.Kind==WorldMessage.Pose)
                {
                    cropEye=new Vector3(f.X,f.Y,f.Z);
                    eyeReady=true;
                }
                if(source && eyeReady && f.Kind==WorldMessage.Pull && !receipts.ContainsKey(f.Actor))
                {
                    probeBag.Changed=Identifiable.Id.NONE;
                    bool moved=probeMirrors.Pull(scene,f.Actor,cropGuest.Position,probeBag,cropGuest);
                    if (moved && probeBag.Changed!=Identifiable.Id.NONE)
                    {
                        var state=probeBag.State(41,probeBag.Changed);
                        state.Actor=f.Actor;
                        receipts.Add(f.Actor,state);
                        Debug.Log("[PAIR] collected "+probeBag.Changed);
                    }
                }
                if(!source && f.Kind==WorldMessage.Inventory && !receipts.ContainsKey(f.Actor))
                {
                    if(!GuestBag.Apply(ammo,f))throw new Exception("Crop inventory mismatch");
                    receipts.Add(f.Actor,f);
                    probeMirrors.Collect(f.Actor,scene);
                    if(ammo.GetCount(Identifiable.Id.CARROT_VEGGIE)==1 && ammo.GetCount(Identifiable.Id.POGO_FRUIT)==1)
                    {
                        VerifyStory(scene);
                        for(int j=0;j<3;j++)PairSend(WorldFrame.Encode(new WorldFrame{Session=41,Kind=WorldMessage.Baseline}));
                        pair.Close();
                        EndSmoke(true,"[PAIR] carrot from above, pogo from below, requests="+cropRequests+" omitted="+cropRequests/4);
                        return true;
                    }
                }
                if(source && f.Kind==WorldMessage.Baseline && receipts.Count==2)
                {
                    pair.Close();
                    EndSmoke(true,"[PAIR] both crops acknowledged");
                    return true;
                }
            }
            return true;
        }

        private bool PairProbe(SceneContext scene)
        {
            if(pair==null)
            {
                string[] args=Environment.GetCommandLineArgs();
                int ix=Array.IndexOf(args,"-srmp-pair");
                if(!localPreview || ix<0)return false;
                source=args[ix+1]=="host";
                var market=RanchSession.Balance(scene,scene.PlayerState.GetCurrency(),41);
                WorldFrame copy;
                if(!WorldFrame.TryDecode(WorldFrame.Encode(market),out copy) || copy.Plorts==null || copy.Plorts.Length<2)
                    throw new Exception("Missing plort prices");
                copy.Prices[0]=23;
                copy.Prices[1]=57;
                RanchSession.ApplyBalance(scene,copy);
                if(scene.EconomyDirector.GetCurrValue((Identifiable.Id)copy.Plorts[0])!=23 ||
                   scene.EconomyDirector.GetCurrValue((Identifiable.Id)copy.Plorts[1])!=57)
                    throw new Exception("Market price mismatch");
                RanchSession.ApplyBalance(scene,market);
                Debug.Log("[PAIR] market round trip "+copy.Plorts.Length);
                int port=int.Parse(args[ix+2]);
                pair=new UdpClient(new IPEndPoint(IPAddress.Loopback,source?port:port+1));
                pair.Connect(IPAddress.Loopback,source?port+1:port);
                // Windows reports ICMP resets until the other game has finished loading.
                harvestPair=Array.IndexOf(args,"-srmp-harvest-pair")>=0;
                if (harvestPair && source)
                {
                    AdvanceStory(scene);
                    StartCoroutine(PlaceProduce(scene));
                }
                if(source && !harvestPair)
                {
                    testId=Identifiable.GetActorId(smokeHen);
                    smokeHen.transform.position=scene.Player.transform.position+Vector3.up*3;
                    smokeHen.GetComponent<Rigidbody>().velocity=Vector3.zero;
                }
                Debug.Log("[PAIR] "+args[ix+1]+" ready");
            }
            if(harvestPair)return ProbeCrops(scene);
            if(Time.realtimeSinceStartup>=nextPair)
            {
                nextPair=Time.realtimeSinceStartup+.15f;
                if(source)
                {
                    if(sentCapture)
                    {
                        var state=probeBag.State(41,Identifiable.Id.HEN);
                        state.Actor=testId;
                        PairSend(WorldFrame.Encode(state));
                    }
                    else
                    {
                        probeMirrors.BuildSnapshot(scene,41,2,smokeHen.transform.position,PairSend,true);
                        PairSend(WorldFrame.Encode(new WorldFrame{Session=41,Kind=WorldMessage.Pull,Actor=testId}));
                    }
                }
                else if(receivedSnapshots>=2 && testId>1 && probeMirrors.HasActor(testId))
                    PairSend(WorldFrame.Encode(new WorldFrame{Session=41,Kind=WorldMessage.Pull,Actor=testId}));
            }
            if(!source)probeMirrors.Tick(scene);
            for(int i=0;i<64 && pair.Available>0;i++)
            {
                IPEndPoint remote=null;
                byte[] packet;
                try {packet=pair.Receive(ref remote);}
                catch(SocketException e){if(e.SocketErrorCode==SocketError.ConnectionReset)continue;throw;}
                WorldSyncFrame story;
                if (!source && WorldSyncFrame.TryDecode(packet, false, out story) && story.Session == 41)
                {
                    probeWorld.ReceiveHostState(scene, story);
                    continue;
                }
                EntityFrame snap;
                if(!source && EntityFrame.TryDecode(packet,out snap) && snap.Session==41)
                {
                    if(probeMirrors.Receive(snap,scene))receivedSnapshots++;
                    continue;
                }
                WorldFrame f;
                if(!WorldFrame.TryDecode(packet,out f) || f.Session!=41)continue;
                if(source && f.Kind==WorldMessage.Pull && f.Actor==testId && !sentCapture)
                {
                    var eye=smokeHen.transform.position-Vector3.up*.1f;
                    if(!probeMirrors.Pull(scene,testId,eye,probeBag))continue;
                    if(probeMirrors.Pull(scene,testId,eye,new GuestBag()))throw new Exception("duplicate actor");
                    sentCapture=true;
                    Debug.Log("[PAIR] host accepted one pickup, rejected duplicate");
                }
                else if(source && sentCapture && f.Kind==WorldMessage.Baseline)
                {
                    pair.Close();
                    EndSmoke(true,"[PAIR] guest confirmed inventory");
                    return true;
                }
                else if(!source && f.Kind==WorldMessage.Pull) testId=f.Actor;
                else if(!source && f.Kind==WorldMessage.Inventory && f.Actor==testId)
                {
                    var ammo=scene.PlayerState.Ammo;
                    if(!GuestBag.Apply(ammo,f) || !GuestBag.Apply(ammo,f) || ammo.GetCount(Identifiable.Id.HEN)!=1)
                        throw new Exception("guest inventory mismatch");
                    probeMirrors.Collect(testId,scene);
                    probeMirrors.Clear();
                    for(int n=0;n<3;n++)PairSend(WorldFrame.Encode(new WorldFrame{Session=41,Kind=WorldMessage.Baseline}));
                    pair.Close();
                    EndSmoke(true,"[PAIR] snapshots="+receivedSnapshots+" replicated inventory=1");
                    return true;
                }
            }
            return true;
        }

        private void PairSend(byte[] bytes)
        {
            try {pair.Send(bytes,bytes.Length);}
            catch(SocketException e){if(e.SocketErrorCode!=SocketError.ConnectionReset)throw;}
        }
    }
}
