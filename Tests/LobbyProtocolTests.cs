using System;
using SlimeRancherMultiplayer;

internal static class LobbyProtocolTests
{
    private static void CheckRigBatches()
    {
        var actors = new EntityState[EntityFrame.Capacity];
        var offsets = new int[EntityFrame.MaxParts + 1];
        var pose = new byte[EntityFrame.RigPoseSize];
        for (int count = 0; count <= actors.Length; count++)
        {
            for (int i = 0; i < count; i++)
                actors[i] = new EntityState { Id = i + 2, Species = 16, RigPose = i < EntityFrame.RigBudget(count) ? pose : null };
            int parts = EntityFrame.Split(actors, count, offsets);
            int next = 0;
            for (int part = 0; part < parts; part++)
            {
                var bytes = EntityFrame.Encode(1, 1, part, parts, actors, offsets[part], offsets[part+1] - offsets[part]);
                EntityFrame frame;
                if (bytes.Length > 1100 || !EntityFrame.TryDecode(bytes, out frame))
                    throw new Exception("Invalid packed slime packet");
                foreach (var actor in frame.Records)
                    if (actor.Id != next++ + 2) throw new Exception("Actor lost or duplicated");
            }
            if (next != count) throw new Exception("Incomplete actor list");
        }
        Check(EntityFrame.RigBudget(18) >= 18, "crowded slime packets fit the network budget");
    }

    private static void Main()
    {
        ulong lobby;
        Check(LobbyProtocol.TryReadLaunchLobby(new[] { "game.exe", "-silent", "+connect_lobby", "109775243560000000" }, out lobby)
            && lobby == 109775243560000000UL, "valid Steam launch argument");
        Check(!LobbyProtocol.TryReadLaunchLobby(new[] { "game.exe", "+connect_lobby" }, out lobby) && lobby == 0, "missing lobby id");
        Check(!LobbyProtocol.TryReadLaunchLobby(new[] { "game.exe", "+connect_lobby", "18446744073709551616" }, out lobby), "overflow rejected");
        Check(!LobbyProtocol.TryReadLaunchLobby(new[] { "game.exe", "+connect_lobby", "0" }, out lobby), "zero rejected");
        Check(!LobbyProtocol.TryReadId(" +1", out lobby), "signed id rejected");
        Check(LobbyProtocol.IsCompatible(LobbyProtocol.Marker, "76561198000000000", 76561198000000000UL), "compatible host");
        Check(!LobbyProtocol.IsCompatible("srmp/1", "76561198000000000", 76561198000000000UL), "protocol mismatch");
        Check(!LobbyProtocol.IsCompatible(LobbyProtocol.Marker, "76561198000000000", 76561198000000001UL), "host changed");
        Check(!LobbyProtocol.IsCompatible(LobbyProtocol.Marker, "", 76561198000000000UL), "missing host metadata");
        Check(LobbyProtocol.FormatId(ulong.MaxValue) == "18446744073709551615", "full width Steam ID");
        Console.WriteLine("PASS 10 lobby protocol checks");
        CheckChatFrames();
        CheckWorldFrames();
        CheckPlotFrames();
        CheckDoorFrames();
        CheckRanchHandshake();
        CheckRecovery();
        CheckTeam();
        ReplicationTests.Run();
    }

    private static void CheckDoorFrames()
    {
        var door = new DoorFrame { Session = 1, Location = "door0540351639", State = 1 };
        DoorFrame decoded;
        Check(DoorFrame.TryDecode(door.Encode(), out decoded) && decoded.Location == door.Location && decoded.State == 1, "door open round trip");
        door.State = 3;
        Check(!DoorFrame.TryDecode(door.Encode(), out decoded), "unknown door state rejected");
        door.State = 1;
        door.Location = new string('d', 97);
        Check(door.Encode() == null, "overlength door id rejected");
        door.Location = "door\n1";
        Check(!DoorFrame.TryDecode(door.Encode(), out decoded), "control char door id rejected");
        door.Location = "gordo045";
        door.State = 0;
        door.GordoBurst = true;
        var burst = door.Encode();
        Check(burst[0] == DoorFrame.GordoKind && DoorFrame.TryDecode(burst, out decoded)
            && decoded.GordoBurst && decoded.Location == door.Location, "Gordo burst round trip");
        door.State = 1;
        Check(!DoorFrame.TryDecode(door.Encode(), out decoded), "invalid Gordo burst state rejected");
        door.GordoBurst=false;
        door.Feeding=true;
        door.State=17;
        Check(DoorFrame.TryDecode(door.Encode(),out decoded) && decoded.Feeding && !decoded.GordoBurst && decoded.State==17,"Gordo meals round trip");
        door.State=0;
        Check(!DoorFrame.TryDecode(door.Encode(),out decoded),"zero meals rejected");
        Console.WriteLine("PASS 6 ranch door and Gordo protocol checks");
    }

    private static void CheckPlotFrames()
    {
        var plot = new PlotFrame { Session = 1, Location = "plot-ranch-7", Type = 3, Upgrades = 1u << 17 };
        PlotFrame decoded;
        Check(PlotFrame.TryDecode(plot.Encode(), out decoded) && decoded.Location == plot.Location
            && decoded.Type == 3 && decoded.Upgrades == plot.Upgrades, "coop state round trip");
        plot.Upgrades = 1u << 18;
        Check(!PlotFrame.TryDecode(plot.Encode(), out decoded), "unknown plot upgrade rejected");
        plot.Upgrades = 0;
        plot.Type = 30;
        Check(!PlotFrame.TryDecode(plot.Encode(), out decoded), "unknown plot type rejected");
        plot.Location = new string('x', 97);
        Check(plot.Encode() == null, "overlength plot id rejected");
        plot.Location = "plot-ranch-7";
        plot.Type = 4;
        plot.Crop = 3;
        Check(PlotFrame.TryDecode(plot.Encode(), out decoded) && decoded.Crop == 3, "garden crop round trip");
        plot.Type = 3;
        Check(!PlotFrame.TryDecode(plot.Encode(), out decoded), "a coop cannot reference a crop prefab");
        Console.WriteLine("PASS 6 ranch plot protocol checks");
    }

    private static void CheckRanchHandshake()
    {
        var link = new RanchLink();
        var ready = new WorldFrame { Kind = WorldMessage.Ready, Session = 42 };
        WorldFrame restored;
        Check(WorldFrame.TryDecode(WorldFrame.Encode(ready), out restored) && restored.Kind == WorldMessage.Ready, "guest readiness round trip");
        var baseline = new WorldFrame { Kind = WorldMessage.Baseline, Session = 42 };
        Check(WorldFrame.TryDecode(WorldFrame.Encode(baseline), out restored) && restored.Kind == WorldMessage.Baseline, "host acknowledgement round trip");
        link.Offer(42, 0);
        Check(link.CurrentOffer(6.9f) == 42 && link.CurrentOffer(7) == 0, "stale invites expire");
        link.Offer(42, 7);
        link.SetSnapshot(0f);
        Check(!link.IsSynchronized, "snapshot without acknowledgement does not mark guest ready");
        link.Acknowledge();
        Check(link.IsSynchronized, "current host acknowledgement completes synchronization");
        link.Offer(42, 8);
        Check(link.IsSynchronized, "same session renews lease without discarding baseline");
        link.Stop(41);
        Check(link.IsSynchronized, "unrelated stop does not reset current ranch");
        link.Offer(43, 9);
        Check(!link.IsSynchronized && link.CurrentOffer(10) == 43, "changed session invalidates current baseline");
        link.Acknowledge();
        link.SetSnapshot(0f);
        link.Reset();
        Check(!link.IsSynchronized && link.CurrentOffer(10) == 0, "disconnect clears both lease and baseline");
        Console.WriteLine("PASS 9 ranch handshake checks");
    }

    private static void CheckTeam()
    {
        var request=new TeamFrame{Action=TeamAction.Purchase,Session=25,Item=102};
        TeamFrame copy;
        Check(TeamFrame.TryDecode(request.Encode(),true,out copy) && copy.Item==102,"valid upgrade request");
        request.Item=99;
        Check(!TeamFrame.TryDecode(request.Encode(),true,out copy),"undefined upgrade denied");
        request.Action=TeamAction.Earned;request.Item=56;
        Check(TeamFrame.TryDecode(request.Encode(),true,out copy),"last achievement");
        request.Item=57;
        Check(!TeamFrame.TryDecode(request.Encode(),true,out copy),"unknown achievement denied");
        var state=new TeamFrame{Action=TeamAction.State,Session=25,Owned=7,Available=8,Awards=1UL<<56,Balance=122};
        Check(TeamFrame.TryDecode(state.Encode(),false,out copy) && copy.Awards==state.Awards && copy.Owned==7 && copy.Available==8 && copy.Balance==122,"team snapshot roundtrip");
        Check(!TeamFrame.TryDecode(state.Encode(),true,out copy),"client cannot assign team state");
        state.Available=7;
        Check(!TeamFrame.TryDecode(state.Encode(),false,out copy),"duplicate ownership rejected");
        state.Available=0;state.Balance=-1;
        Check(!TeamFrame.TryDecode(state.Encode(),false,out copy),"negative coins denied");
        for(int i=0;i<23;i++) if(TeamFrame.Index(TeamFrame.Id(i))!=i)throw new Exception("upgrade index");
        WorldFrame p;
        var pose=new WorldFrame{Session=1,Kind=WorldMessage.Pose,Region=1};
        var legacyPose=WorldFrame.Encode(pose);
        Check(legacyPose[legacyPose.Length-1]==0,"new poses use the default outfit");
        legacyPose[legacyPose.Length-1]=0x65;
        Check(WorldFrame.TryDecode(legacyPose,out p) && p.Region==1,"old outfit field is safely ignored");
        pose.Region=5;
        Check(!WorldFrame.TryDecode(WorldFrame.Encode(pose),out p),"unknown region rejected");
        pose.Kind=WorldMessage.Inventory;pose.Count=100;pose.Species=4;
        Check(WorldFrame.TryDecode(WorldFrame.Encode(pose),out p) && p.Count==100,"upgraded capacity");
        EntityFrame entity;
        Check(EntityFrame.TryDecode(EntityFrame.Encode(1,1,1,2,new EntityState[0],0,0,50,true,4),out entity) && entity.Region==4 && entity.Part==1 && entity.Reliable,"snapshot distinguishes regions");
        Check(!EntityFrame.TryDecode(EntityFrame.Encode(1,1,0,1,new EntityState[0],0,0,50,true,5),out entity),"invalid snapshot region");
        Console.WriteLine("PASS 14 team, region and compatibility checks");
    }

    private static void CheckRecovery()
    {
        WorldFrame request;
        byte[] bytes = WorldFrame.Encode(new WorldFrame { Kind=WorldMessage.Refresh, Session=42 });
        Check(WorldFrame.TryDecode(bytes,out request) && request.Session==42 && request.Kind==WorldMessage.Refresh, "repair request round trip");
        bytes[1]=0;
        Check(!WorldFrame.TryDecode(bytes,out request), "empty repair session rejected");
        var link = new RanchLink();
        link.Offer(42,0);
        link.SetSnapshot(0);
        Check(!link.RequestRefresh(3), "unconfirmed connection still uses Ready");
        link.Acknowledge();
        var stream = new EntityAssembly();
        var actors = new EntityState[EntityFrame.Capacity];
        for (int i=0; i<actors.Length; ++i) actors[i]=new EntityState { Id=2+i, Species=3 };
        bool accepted;
        EntityFrame frame;
        int requests = 0;
        for (uint seq=1; seq<=30; seq++)
        {
            float now = seq*.1f;
            for (int part=0;part<EntityFrame.MaxParts;part++)
            {
                if (part==seq%EntityFrame.MaxParts) continue;
                if (!EntityFrame.TryDecode(EntityFrame.Encode(42,seq,part,EntityFrame.MaxParts,actors,part*12,12,seq*100),out frame)
                    || stream.Accept(frame,out accepted)!=null || !accepted) throw new Exception("incomplete frame marked complete");
            }
            if (link.RequestRefresh(now)) requests++;
        }
        Check(requests==2 && link.Refreshing(3f) && link.IsSynchronized, "partial data does not hide packet loss or spam repairs");
        EntityState[][] result=null;
        for (int part=EntityFrame.MaxParts-1;part>=0;--part)
        {
            if (!EntityFrame.TryDecode(EntityFrame.Encode(42,31,part,EntityFrame.MaxParts,actors,part*12,12,3100),out frame))
                throw new Exception("invalid recovery test data");
            result=stream.Accept(frame,out accepted);
            if (result!=null) link.SetSnapshot(3.1f);
        }
        Check(result!=null && result[15][11].Id==193 && !link.Refreshing(3.2f), "reversed reliable snapshot repairs all 192 actors");
        Check(!link.RequestRefresh(4f) && link.RequestRefresh(4.4f), "healthy interval resets retry");
        link.Reset();
        Check(!link.RequestRefresh(9f), "no retry after disconnect");
        byte[] head = EntityFrame.Encode(42,32,0,2,actors,0,12,3200,true);
        byte[] tail = EntityFrame.Encode(42,32,1,2,actors,12,1,3200,true);
        Check(EntityFrame.TryDecode(head,out frame) && frame.Reliable && stream.Accept(frame,out accepted)==null && accepted,
            "begin reliable repair");
        for (uint seq=33;seq<43;seq++)
        {
            if (!EntityFrame.TryDecode(EntityFrame.Encode(42,seq,1,2,actors,12,1),out frame)
                || stream.Accept(frame,out accepted)!=null || !accepted) throw new Exception("incomplete movement data");
        }
        Check(EntityFrame.TryDecode(tail,out frame) && stream.Accept(frame,out accepted)!=null, "ten partial frames cannot evict repair");
        Check(EntityFrame.TryDecode(EntityFrame.Encode(42,42,0,2,actors,0,12),out frame) && stream.Accept(frame,out accepted)!=null, "repair preserves newer motion");
        Check(EntityFrame.TryDecode(tail,out frame) && stream.Accept(frame,out accepted)==null && !accepted, "late repair cannot undo a fresher snapshot");
        Console.WriteLine("PASS 11 snapshot recovery checks");
    }

    private static void CheckWorldFrames()
    {
        var pose = new WorldFrame { Kind = WorldMessage.Pose, Session = 1, Player = 3, X = 24, Y = -8, Z = 9, Yaw = 270, VX = 3.5f, VY = -1.25f, VZ = 6.75f, Pitch = -25, Flags = PoseFlags.Vacuuming | PoseFlags.Grounded, Sequence = 219, Stamp = 4294967288 };
        WorldFrame restored;
        Check(WorldFrame.TryDecode(WorldFrame.Encode(pose), out restored) && restored.Player == 3 && restored.Sequence == 219
            && restored.Stamp == pose.Stamp && restored.X == 24 && restored.Y == -8 && restored.Yaw == 270 && restored.VX == 3.5f && restored.VY == -1.25f && restored.VZ == 6.75f
            && restored.Pitch == -25 && restored.Flags == (PoseFlags.Vacuuming | PoseFlags.Grounded), "player state round trip");
        pose.Pitch = 95;
        Check(!WorldFrame.TryDecode(WorldFrame.Encode(pose), out restored), "out of bounds pitch rejected");
        pose.Pitch = 0;
        pose.Flags = PoseFlags.Jetpack | PoseFlags.Vacuuming;
        Check(WorldFrame.TryDecode(WorldFrame.Encode(pose),out restored) && restored.Flags == pose.Flags,"powered flight and suction round trip");
        pose.Flags = 64;
        Check(!WorldFrame.TryDecode(WorldFrame.Encode(pose), out restored), "unknown pose flags rejected");
        pose.Flags = PoseFlags.Grounded;
        pose.VX = 2000f;
        Check(!WorldFrame.TryDecode(WorldFrame.Encode(pose), out restored), "out of bounds velocity rejected");
        pose.VX = 0f;
        pose.Z = float.NaN;
        Check(!WorldFrame.TryDecode(WorldFrame.Encode(pose), out restored), "invalid position rejected");
        Check(WorldFrame.IsNewer(1, uint.MaxValue) && !WorldFrame.IsNewer(400, 401), "sequence wrap and stale data");
        var money = new WorldFrame { Kind = WorldMessage.Currency, Session = 2, Currency = 12450 };
        Check(WorldFrame.TryDecode(WorldFrame.Encode(money), out restored) && restored.Currency == 12450, "currency round trip");
        money.Plorts=new short[]{1,2};
        money.Prices=new float[]{23,57};
        money.Previous=new float[]{31,42};
        var table=WorldFrame.Encode(money);
        Check(WorldFrame.TryDecode(table,out restored) && restored.Plorts[1]==2 && restored.Prices[1]==57 &&
            restored.Previous[0]==31 && restored.Currency==12450,"market prices remain keyed");
        Array.Resize(ref table,table.Length-1);
        Check(!WorldFrame.TryDecode(table,out restored),"partial price row rejected");
        money.Prices[0]=float.NaN;
        Check(!WorldFrame.TryDecode(WorldFrame.Encode(money),out restored),"invalid market price rejected");
        money.Prices[0]=23;
        money.Currency = -5;
        Check(!WorldFrame.TryDecode(WorldFrame.Encode(money), out restored), "negative currency rejected");
        var clock = new WorldFrame { Kind = WorldMessage.Clock, Session = 2, WorldTime = 32302.5 };
        Check(WorldFrame.TryDecode(WorldFrame.Encode(clock), out restored) && restored.WorldTime == 32302.5, "world clock round trip");
        clock.WorldTime = double.PositiveInfinity;
        Check(!WorldFrame.TryDecode(WorldFrame.Encode(clock), out restored), "invalid clock rejected");
        var pull = new WorldFrame { Kind = WorldMessage.Pull, Session = 1, Actor = 125 };
        Check(WorldFrame.TryDecode(WorldFrame.Encode(pull), out restored) && restored.Actor == 125, "pull request round trip");
        pull.Actor = 1;
        Check(!WorldFrame.TryDecode(WorldFrame.Encode(pull), out restored), "pull request cannot target player");

        var tank = new WorldFrame {Kind=WorldMessage.Inventory,Session=1,Sequence=2,Species=3,Count=20};
        Check(WorldFrame.TryDecode(WorldFrame.Encode(tank),out restored) && restored.Count==20 && restored.Species==3 && restored.Sequence==2,"full tank");
        tank.Actor=126;
        Check(WorldFrame.TryDecode(WorldFrame.Encode(tank),out restored) && restored.Actor==126,"pickup identity");
        tank.Actor=1;
        Check(!WorldFrame.TryDecode(WorldFrame.Encode(tank),out restored),"player is not a pickup");
        tank.Actor=0;
        tank.Count=101;
        Check(!WorldFrame.TryDecode(WorldFrame.Encode(tank),out restored),"overflow");
        tank.Count=0;
        Check(WorldFrame.TryDecode(WorldFrame.Encode(tank),out restored) && restored.Count==0,"empty tank");
        tank.Kind=WorldMessage.Release;
        Check(!WorldFrame.TryDecode(WorldFrame.Encode(tank),out restored),"zero direction");
        tank.Z=1;
        Check(WorldFrame.TryDecode(WorldFrame.Encode(tank),out restored) && restored.Z==1,"release");
        tank.X=float.NaN;
        Check(!WorldFrame.TryDecode(WorldFrame.Encode(tank),out restored),"invalid aim");
        var kinds = new System.Collections.Generic.HashSet<byte> {
            ChatFrame.MessageKind, DoorFrame.Kind, DoorFrame.GordoKind, DoorFrame.FeedKind,
            TeamFrame.Kind, EntityFrame.Kind, PlotFrame.Kind, WorldSyncFrame.Kind
        };
        foreach (WorldMessage message in Enum.GetValues(typeof(WorldMessage)))
            if (!kinds.Add((byte)message)) throw new Exception("Packet routing conflict: " + message);
        Check(kinds.Count == Enum.GetValues(typeof(WorldMessage)).Length + 8, "unique dispatch bytes");
        CheckRigBatches();
        var records = new EntityState[13];
        for (int i = 0; i < records.Length; i++) records[i] = new EntityState { Id = 120 + i, Species = 16, X = i + 0.25f };
        EntityFrame first, second;
        Check(EntityFrame.TryDecode(EntityFrame.Encode(1, 8, 0, 2, records, 0, 12), out first)
            && first.Records[11].X == 11.25f, "first actor batch round trip");
        Check(EntityFrame.TryDecode(EntityFrame.Encode(1, 8, 1, 2, records, 12, 1), out second), "last actor batch round trip");
        bool accepted;
        var split = new EntityAssembly();
        EntityFrame wrong;
        Check(EntityFrame.TryDecode(EntityFrame.Encode(1,8,1,2,records,12,1,488u),out wrong) && wrong.Stamp==488u,"timestamp roundtrip");
        Check(split.Accept(first, out accepted)==null && split.Accept(wrong, out accepted)==null && !accepted && split.Accept(second, out accepted)!=null,"mismatched batch time ignored");
        var assemble = new EntityAssembly();
        Check(assemble.Accept(second, out accepted) == null && accepted, "partial snapshot available for movement");
        Check(assemble.Accept(second, out accepted) == null && !accepted, "duplicate batch ignored");
        var complete = assemble.Accept(first, out accepted);
        Check(complete != null && complete[1][0].Id == 132, "out of order actor batches assemble");
        Check(!EntityFrame.TryDecode(EntityFrame.Encode(1, 8, 0, 2, records, 0, 11), out first), "malformed batch rejected");
        records[0].VX = -2.25f;
        records[0].VZ = 60f;
        records[0].Roll = 90f;
        records[0].RigPose = new byte[EntityFrame.RigPoseSize];
        records[0].RigPose[0] = 48;
        records[0].RigPose[EntityFrame.RigPoseSize - 1] = 127;
        var encoded = EntityFrame.Encode(1, 10, 0, 2, records, 0, 12);
        Check(encoded.Length <= EntityFrame.MaximumSize && EntityFrame.TryDecode(encoded, out first), "packet fits Steam receive buffer");
        Check(first.Records[0].VX == -2.25f && first.Records[0].VZ == 31.75f && Math.Abs(first.Records[0].Roll - 90) < 2, "speed and rotation");
        Check(first.Records[0].RigPose[0] == 48 &&
            first.Records[0].RigPose[EntityFrame.RigPoseSize - 1] == 127 && first.Records[1].RigPose == null,
            "authoritative rig pose round trip");
        records[0].RigPose = null;
        records[0].PullBlocked = true;
        records[0].ContactDamage = 21;
        EntityFrame interaction;
        Check(EntityFrame.TryDecode(EntityFrame.Encode(1,12,0,1,records,0,1),out interaction) &&
            interaction.Records[0].PullBlocked && interaction.Records[0].ContactDamage==21,"harvest eligibility and contact damage round trip");
        records[0].PullBlocked = false;
        records[0].ContactDamage = 0;
        var overlap = new EntityAssembly();
        Check(overlap.Accept(second, out accepted) == null && overlap.Accept(first, out accepted) == null, "overlap");
        EntityFrame third;
        Check(EntityFrame.TryDecode(EntityFrame.Encode(1, 11, 0, 2, records, 0, 12), out third) && overlap.Accept(third, out accepted) == null, "third concurrent sequence held");
        EntityFrame tail;
        Check(EntityFrame.TryDecode(EntityFrame.Encode(1, 8, 0, 2, records, 0, 12), out tail) && overlap.Accept(tail, out accepted) != null, "late completion across 3-slot window");
        Check(EntityFrame.TryDecode(EntityFrame.Encode(1, 10, 1, 2, records, 12, 1), out tail) && overlap.Accept(tail, out accepted) != null && overlap.Accept(second, out accepted) == null, "newest wins");
        records[0].Y = float.PositiveInfinity;
        Check(!EntityFrame.TryDecode(EntityFrame.Encode(1, 8, 0, 1, records, 0, 1), out first), "invalid actor position rejected");
        Check(EntityFrame.TryDecode(EntityFrame.Encode(1, 9, 0, 1, records, 0, 0), out first)
            && assemble.Accept(first, out accepted)[0].Length == 0 && assemble.Accept(second, out accepted) == null, "new empty snapshot supersedes previous actors");
        WorldFrame tutorial;
        var shot = new WorldFrame { Kind = WorldMessage.TutorialShot, Session = 1, Species = 7 };
        Check(WorldFrame.TryDecode(WorldFrame.Encode(shot), out tutorial) &&
            tutorial.Kind == shot.Kind && tutorial.Species == shot.Species, "guest tutorial shot round trip");
        shot.Species = 0;
        Check(!WorldFrame.TryDecode(WorldFrame.Encode(shot), out tutorial), "invalid tutorial shot rejected");
        var corral = new WorldFrame { Kind = WorldMessage.TutorialCorral, Session = 1 };
        Check(WorldFrame.TryDecode(WorldFrame.Encode(corral), out tutorial) &&
            tutorial.Kind == corral.Kind, "guest tutorial corral round trip");
        var launch = new WorldFrame { Kind = WorldMessage.LaunchHeld, Session = 1, Actor = 55, X = 0, Y = 0, Z = 1 };
        Check(WorldFrame.TryDecode(WorldFrame.Encode(launch), out restored) && restored.Kind == WorldMessage.LaunchHeld && restored.Actor == 55, "held launch round trip");
        launch.Z = 0;
        Check(!WorldFrame.TryDecode(WorldFrame.Encode(launch), out restored), "zero launch direction rejected");
        var drop = new WorldFrame { Kind = WorldMessage.DropHeld, Session = 1, Actor = 55 };
        Check(WorldFrame.TryDecode(WorldFrame.Encode(drop), out restored) && restored.Kind == WorldMessage.DropHeld && restored.Actor == 55, "held drop round trip");
        var burst = new WorldFrame { Kind = WorldMessage.AirBurst, Session = 1, X = 0, Y = 0, Z = 1 };
        Check(WorldFrame.TryDecode(WorldFrame.Encode(burst), out restored) && restored.Kind == WorldMessage.AirBurst && restored.Z == 1, "air burst round trip");
        var water = new WorldFrame { Kind = WorldMessage.TakeLiquid, Session = 1, Species = 48 };
        Check(WorldFrame.TryDecode(WorldFrame.Encode(water), out restored) && restored.Kind == WorldMessage.TakeLiquid && restored.Species == 48, "liquid pickup round trip");
        var spray = new WorldFrame { Kind = WorldMessage.WaterSpray, Session = 1, Species = 48, X = 1, Y = 2, Z = 3, VX = 4, VY = 5, VZ = 6 };
        Check(WorldFrame.TryDecode(WorldFrame.Encode(spray), out restored) && restored.Kind == WorldMessage.WaterSpray && restored.Species == 48 && restored.VZ == 6, "water spray round trip");
        var pod = new WorldSyncFrame { Session = 7, Action = WorldSyncAction.PodState, Location = "pod01", State = 1 };
        WorldSyncFrame synced;
        Check(WorldSyncFrame.TryDecode(pod.Encode(), false, out synced) && synced.Action == WorldSyncAction.PodState && synced.Location == "pod01" && synced.State == 1, "world sync host pod round trip");
        Check(!WorldSyncFrame.TryDecode(pod.Encode(), true, out synced), "client cannot spoof host world state");
        var plotSlot = new WorldSyncFrame { Session = 7, Action = WorldSyncAction.PlotSlot, Location = "plot01", State = 0x12, Value = 16, Extra = 42 };
        Check(WorldSyncFrame.TryDecode(plotSlot.Encode(), false, out synced) && synced.Action == WorldSyncAction.PlotSlot && synced.State == 0x12 && synced.Value == 16 && synced.Extra == 42, "plort collector slot sync round trip");
        var dupe = new WorldSyncFrame { Session = 7, Action = WorldSyncAction.DupeSetting, State = 1 };
        Check(WorldSyncFrame.TryDecode(dupe.Encode(), false, out synced) && synced.Action == WorldSyncAction.DupeSetting && synced.State == 1, "dupe setting round trip");
        var takeSlot = new WorldSyncFrame { Session = 7, Action = WorldSyncAction.RequestPlotTake, Location = "plot01", State = 0x12 };
        Check(WorldSyncFrame.TryDecode(takeSlot.Encode(), true, out synced) && synced.Action == WorldSyncAction.RequestPlotTake && synced.State == 0x12, "plort collector take request round trip");
        var plotReq = new WorldSyncFrame { Session = 7, Action = WorldSyncAction.RequestPlotBuy, Location = "plot01", State = 2, Extra = 250 };
        Check(WorldSyncFrame.TryDecode(plotReq.Encode(), true, out synced) && synced.Action == WorldSyncAction.RequestPlotBuy && synced.State == 2 && synced.Extra == 250, "world sync client plot buy round trip");
        var gadget = new WorldSyncFrame { Session = 7, Action = WorldSyncAction.GadgetSite, Location = "site01", Value = 100 };
        Check(WorldSyncFrame.TryDecode(gadget.Encode(), false, out synced) && synced.Action == WorldSyncAction.GadgetSite && synced.Value == 100, "gadget site sync round trip");
        var mapReq = new WorldSyncFrame { Session = 7, Action = WorldSyncAction.RequestMapUnlock, Value = 3 };
        Check(WorldSyncFrame.TryDecode(mapReq.Encode(), true, out synced) && synced.Action == WorldSyncAction.RequestMapUnlock && synced.Value == 3, "guest map unlock request round trip");
        var letter = new WorldSyncFrame { Session = 7, Action = WorldSyncAction.StoryMail, Location = "casey_11" };
        Check(WorldSyncFrame.TryDecode(letter.Encode(), false, out synced) && synced.Location == "casey_11", "final letter delivered");
        Check(!WorldSyncFrame.TryDecode(letter.Encode(), true, out synced), "guest cannot issue story mail");
        letter.Location = "casey_12";
        Check(!WorldSyncFrame.TryDecode(letter.Encode(), false, out synced), "unknown story letter rejected");
        var feederSpd = new WorldSyncFrame { Session = 7, Action = WorldSyncAction.PlotFeederSpeed, Location = "plot01", State = 2 };
        Check(WorldSyncFrame.TryDecode(feederSpd.Encode(), false, out synced) && synced.Action == WorldSyncAction.PlotFeederSpeed && synced.State == 2, "feeder speed sync round trip");
        Console.WriteLine("PASS 61 world and actor protocol checks");
    }

    private static void CheckChatFrames()
    {
        ulong author;
        string text;
        byte[] chat = ChatFrame.Encode(76561198000000000UL, "Привет, Beatrix! 🐾");
        Check(ChatFrame.TryDecode(chat, out author, out text) && author == 76561198000000000UL
            && text == "Привет, Beatrix! 🐾", "Unicode payload and author round trip");
        Check(ChatFrame.Encode(0, "\n") == null && ChatFrame.Encode(0, "one\ntwo") == null, "control characters rejected");
        Check(ChatFrame.Encode(0, new string('a', 181)) == null, "character limit enforced");
        Check(ChatFrame.Encode(0, new string('界', 129)) == null, "byte limit enforced");
        Check(ChatFrame.Encode(0, "\uD800") == null, "invalid UTF-16 rejected");
        Check(!ChatFrame.TryDecode(new byte[9], out author, out text), "truncated frame rejected");
        chat[0] = 9;
        Check(!ChatFrame.TryDecode(chat, out author, out text), "unknown message type rejected");
        chat[0] = 1;
        chat[chat.Length - 1] = 255;
        Check(!ChatFrame.TryDecode(chat, out author, out text), "invalid UTF-8 rejected");
        Console.WriteLine("PASS 8 chat frame checks");
    }

    private static void Check(bool success, string scenario)
    {
        if (!success) throw new InvalidOperationException("FAIL " + scenario);
    }
}
