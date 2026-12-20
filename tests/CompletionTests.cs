using Newtonsoft.Json;
namespace SentinelGlamour;

internal static class CompletionTests
{
    internal static void Run()
    {
        int checks=0;
        void Check(bool ok,string message)
        {
            if (!ok) throw new Exception("Completion log · "+message);
            ++checks;
        }
        var c=new Catalog();
        c.Sets[700]=new(700,"Ensemble",0,[0,0,100,101,102,0,103]);
        c.Sets[701]=new(701,"Second",0,[201,202]);
        c.Sets[702]=new(702,"Third",0,[301,302]);
        c.Sets[703]=new(703,"Fourth",0,[401,402]);
        c.CollectCabinet[103]=1;
        c.CollectCabinet[202]=71;
        var w=new Wardrobe();
        var j=new Journal();
        var log=j.Completion;
        var check=new StorageCheck();
        var stamp=DateTimeOffset.UtcNow;
        Score Score(uint id)=>c.Rank(w,log).Single(x=>x.Set.Id==id);
        void Read(Dictionary<string,Snapshot> sample)
        {
            check.Observe(sample);
            w.Apply(j,sample,out _);
            log.Record(c,w,check.Pieces);
        }
        Read(new(){["Glamour Dresser"]=new(stamp,[100,101,102,103])});
        Check(check.DresserCount==null && !log.ScannedSets.Any(),"unavailable inventory");
        Read(new(){["Inventory"]=new(stamp,[201]),["Glamour Dresser"]=new(stamp,[100]),
            ["Stored outfits"]=new(stamp,[100,101,102])});
        Check(!check.Ready && check.DresserCount==3,"only distinct pieces, waiting for Armoire");
        Check(Score(700) is { Open:1, Owned:3 } && !log.ScannedSets.Any(),"a partial set stays incomplete");
        Read(new(){["Inventory"]=new(stamp,[201]),["Armoire"]=new(stamp,[103,600])});
        Check(check.Ready && check.ArmoireCount==2 && log.ScannedSets.SetEquals([700u]),"two separate windows");
        Check(log.ScannedCabinet.SetEquals([1u]),"Cabinet mapping uses site IDs, including row zero");
        Check(Score(700) is {Owned:1,Open:0,Credit:"Game scan"},"a check is not physical evidence");
        Read(new(){["Inventory"]=new(stamp,[201])});
        Check(Score(700).Matches(1,j,true) && !Score(700).Matches(2,j,true),"completion after closing storage");
        Check(w.Status(100).State==Evidence.Remembered && w.Status(102).State!=Evidence.Owned,"IPC evidence");
        Check(!log.Record(c,w,check.Pieces),"unchanged sample");
        log.Import(new([700,702,9900],[71,555]),stamp);
        Check(log.Credit(700)=="Game scan","in-game wins over website");
        Check(Score(702) is {Owned:0,Open:0,Credit:"FFXIV Collect"},"website only");
        Check(Score(701) is {Owned:1,Additional:1,Open:0},"site Armoire plus live inventory");
        Check(!Score(701).Matches(4,j,true) && Score(702).Matches(8,j,true),"filters");
        Check(w.Status(202).State==Evidence.Absent,"website never changes the physical item");
        Check(Journal.Toggle(log.MarkedSets,703) && Score(703).Matches(9,j,true),"checked off locally");
        var export=log.Local(c,w);
        Check(export.Outfits.SequenceEqual([700u,703u]) && export.Armoires.SequenceEqual([1u]),"only local evidence is exported");
        Check(!Journal.Toggle(log.MarkedSets,703) && Score(703).Open==2,"undo does not invent state");
        log.MarkedCabinet.Add(71);
        Check(log.Local(c,w).Armoires.SequenceEqual([1u,71u]),"manual Armoire check");
        var reload=JsonConvert.DeserializeObject<Journal>(JsonConvert.SerializeObject(j))!.Completion;
        Check(reload.ScannedSets.Contains(700) && reload.SiteSets.Contains(702) && reload.MarkedCabinet.Contains(71),"reload");
        reload.Unlink();
        Check(reload.Previous==null && reload.Credit(700)=="Game scan" && reload.Credit(702)=="","disconnect");
        reload.ClearScans();
        Check(reload.Credit(700)=="" && reload.ScannedCabinet.Count==0 && reload.MarkedCabinet.Contains(71),"forget scans");
        check.Reset();
        Check(!check.Ready && !check.Pieces.Any(),"reset between characters");
        var settings=new Settings();
        using var f=Demo.Create(settings);
        f.Book!.Completion.Import(new([800],[1]),stamp);
        f.Index();
        f.Command("collect");
        Check(settings.Page==7,"Collect navigation");
        f.SelectCharacter(2);
        Check(f.Book!.Completion.Previous==null && f.Book.Completion.MarkedSets.Count==0,"character isolation");
        Console.WriteLine($"PASS {checks} scan, profile, manual completion and export checks");
    }
}
