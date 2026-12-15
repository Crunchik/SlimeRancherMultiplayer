using System;
using System.Collections.Generic;
using System.Diagnostics;
using SlimeRancherMultiplayer;

internal static class ReplicationTests
{
    private static void Require(bool pass,string name)
    {
        if(!pass)throw new Exception(name);
    }

    private sealed class Client
    {
        internal readonly ReplicationWindow Outbound=new ReplicationWindow();
        private EntityAssembly inbound=new EntityAssembly();
        private readonly Dictionary<long,uint> poses=new Dictionary<long,uint>();
        private readonly Dictionary<long,float> position=new Dictionary<long,float>();
        private readonly List<byte[]>[] queue=new List<byte[]>[16];
        internal long Bytes, RawBytes;
        internal int Drops;
        private int baseline;
        internal void Send(EntityState[] actors,int tick, bool reliable,Random random)
        {
            int n=Outbound.Select(actors,actors.Length,tick*.075f,0,reliable);
            // 0.9.5 always sent all 192 actors in 16 packets of 12.
            RawBytes+=actors.Length*31+20*16;
            if(n==0 && Outbound.Delta)return;
            uint sequence=++Outbound.Sequence;
            int parts=(n+11)/12;
            for(int part=0;part<parts;part++)
            {
                var packet=EntityFrame.Encode(1,sequence,part,parts,actors,part*12,Math.Min(12,n-12*part),
                    (uint)(tick*75),reliable,0,Outbound.Delta);
                Bytes+=packet.Length;
                if(!reliable && random.Next(100)<17){Drops++;continue;}
                int slot=(tick+random.Next(2,7))%16;
                if(queue[slot]==null)queue[slot]=new List<byte[]>();
                queue[slot].Add(packet);
            }
        }
        internal void Drain(int tick)
        {
            var batch=queue[tick%16];
            if(batch==null)return;
            foreach(byte[] bytes in batch)
            {
                EntityFrame frame;
                Require(EntityFrame.TryDecode(bytes,out frame),"decode");
                bool accepted;
                var all=inbound.Accept(frame,out accepted);
                if(!accepted)continue;
                foreach(var e in frame.Records)
                {
                    uint old;
                    if(poses.TryGetValue(e.Id,out old) && !WorldFrame.IsNewer(frame.Sequence,old))continue;
                    poses[e.Id]=frame.Sequence;
                    position[e.Id]=e.X;
                }
                if(all!=null)
                {
                    Require(!frame.Delta,"delta replaced baseline");
                    baseline++;
                    Require(position.Count==192,"baseline membership");
                }
            }
            batch.Clear();
        }
        internal void Restart()
        {
            Require(baseline>0,"no baseline before disconnect");
            poses.Clear();position.Clear();baseline=0;
            inbound=new EntityAssembly();
            foreach(var batch in queue)if(batch!=null)batch.Clear();
        }
        internal void Verify(EntityState[] actors)
        {
            Require(baseline>0 && Drops>0 && Bytes<RawBytes,"recovery and traffic");
            foreach(var actor in actors)Require(position[actor.Id]==actor.X,"convergence");
        }
    }

    internal static void Run()
    {
        var world=new TeamFrame{Action=TeamAction.State,Session=1,Maps=9,Keys=2,Weather=1,WeatherUntil=234,
            Fire=2,Ambiance=1,FireAt=70,FireUntil=90,ColumnsUntil=88,Seed=.4f};
        TeamFrame copy;
        Require(TeamFrame.TryDecode(world.Encode(),false,out copy) && copy.SameWorld(world),"environment");
        world.FireAt=double.PositiveInfinity;
        Require(TeamFrame.TryDecode(world.Encode(),false,out copy) && copy.SameWorld(world),"inactive storm timer");
        world.FireAt=double.NaN;
        Require(!TeamFrame.TryDecode(world.Encode(),false,out copy),"bad firestorm timestamp");
        var gate=new CaptureGate();
        Require(gate.Reserve(12,1) && !gate.Reserve(12,1) && gate.Reserve(13,1),"contested item");
        var loss=new PoseWindow();
        loss.Record(uint.MaxValue-1);loss.Record(1);
        Require(loss.Missing==2,"two lost around wrap");
        loss.Record(0);loss.Record(0);loss.Record(uint.MaxValue);
        Require(loss.Missing==0 && loss.Samples==4,"reordered or duplicate pose");
        var a=new WorldFrame{Session=3,Region=0};
        var b=a;
        Require(WorldFrame.SamePose(a,b),"stationary pose");
        b.Flags=PoseFlags.Vacuuming;
        Require(!WorldFrame.SamePose(a,b),"vacuum feedback");
        b=a;b.Region=1;
        Require(!WorldFrame.SamePose(a,b),"region change");
        var window=new ReplicationWindow();
        var sample=new[]{new EntityState{Id=2,Species=1}};
        Require(window.Select(sample,1,0,0,false)==1 && !window.Delta,"first");
        Require(window.Select(sample,1,.1f,0,false)==0 && window.Delta,"idle suppressed");
        sample[0].Expression=15;
        Require(window.Select(sample,1,.15f,0,false)==1 && window.Delta,"expression only");
        sample[0].Id=3;
        Require(window.Select(sample,1,.2f,0,false)==1 && !window.Delta,"replacement");
        Require(window.Select(sample,0,.3f,0,false)==0 && !window.Delta,"removal");
        EntityFrame invalid;
        Require(!EntityFrame.TryDecode(EntityFrame.Encode(1,2,0,1,sample,0,1,0,true,0,true),out invalid),"conflicting flags");
        var random=new Random(409);
        var peers=new[]{new Client(),new Client()};
        var state=new EntityState[192];
        var scratch=new EntityState[192];
        for(int i=0;i<state.Length;i++)state[i]=new EntityState{Id=i+2,Species=1,X=i};
        const int ticks=48000;
        var timer=Stopwatch.StartNew();
        for(int tick=0;tick<=ticks;tick++)
        {
            for(int i=0;i<24;i++)state[i].X=(tick%1000)*.02f+i;
            foreach(var peer in peers)
            {
                if(tick==ticks/2)peer.Restart();
                Array.Copy(state,scratch,state.Length);
                peer.Send(scratch,tick,tick%32==0 || tick==ticks,random);
                peer.Drain(tick);
            }
        }
        foreach(var peer in peers)
        {
            for(int t=ticks+1;t<ticks+16;t++)peer.Drain(t);
            peer.Verify(state);
        }
        Console.WriteLine("PASS 2 simulated clients, 60 min simulated, 192 actors, 150-450ms one-way, 17% loss, reconnect. Payload {0}/{1} bytes, test runtime {2} ms",
            peers[0].Bytes+peers[1].Bytes,peers[0].RawBytes+peers[1].RawBytes,timer.ElapsedMilliseconds);
    }
}
