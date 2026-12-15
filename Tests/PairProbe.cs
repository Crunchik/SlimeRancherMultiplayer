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

        private bool PairProbe(SceneContext scene)
        {
            if(pair==null)
            {
                string[] args=Environment.GetCommandLineArgs();
                int ix=Array.IndexOf(args,"-srmp-pair");
                if(!localPreview || ix<0)return false;
                source=args[ix+1]=="host";
                int port=int.Parse(args[ix+2]);
                pair=new UdpClient(new IPEndPoint(IPAddress.Loopback,source?port:port+1));
                pair.Connect(IPAddress.Loopback,source?port+1:port);
                // Windows reports ICMP resets until the other game has finished loading.
                if(source)
                {
                    testId=Identifiable.GetActorId(smokeHen);
                    smokeHen.transform.position=scene.Player.transform.position+Vector3.up*3;
                    smokeHen.GetComponent<Rigidbody>().velocity=Vector3.zero;
                }
                Debug.Log("[PAIR] "+args[ix+1]+" ready");
            }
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
                    if(!EntityMirrors.Pull(scene,testId,eye,probeBag))continue;
                    if(EntityMirrors.Pull(scene,testId,eye,new GuestBag()))throw new Exception("duplicate actor");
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
