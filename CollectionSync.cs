using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelGlamour;

internal sealed partial class Feature
{
    private readonly StorageCheck check=new();
    private string profileId="", syncMessage="", proposal="", preview="";
    private int storageMask;
    private long checkAt,confirmAt,fastUntil,nextProfileRead,expires;
    private bool browseArmoire;
    private string cabinetSearch="";
    private int cabinetOffset;
    private bool autoRead,acceptExport;
    private CancellationTokenSource? profileCancellation;
    private Task<CollectProfile>? reading;
    private string requestedId="";
    private ulong requester;

    private void ResetCollection()
    {
        profileCancellation?.Cancel();
        profileCancellation?.Dispose();
        profileCancellation=null;
        reading=null;
        check.Reset();
        profileId=requestedId=syncMessage=proposal=preview="";
        requester=0;
        nextProfileRead=checkAt=confirmAt=fastUntil=expires=0;
        browseArmoire=false;
        cabinetSearch="";
        cabinetOffset=0;
        storageMask=0;
        autoRead=acceptExport=false;
    }

    private void StartScan()
    {
        fastUntil=Environment.TickCount64+120000;
        sampleAt=0;
        dirty=true;
    }

    private void BeginRead(Journal j,long ms)
    {
        if (reading!=null || !Live || player==null || !Ready || !Closet.HasBags || paused)
        { syncMessage="Wait for the in-game inventory check."; return; }
        if (ms<nextProfileRead) { syncMessage="Wait a minute before refreshing again."; return; }
        string id=profileId.Trim();
        if (!CollectProfile.ValidId(id)) { syncMessage="Enter the number from your Lodestone profile URL."; return; }
        string name=player.CharacterName;
        string home=player.HomeWorld.ValueNullable?.Name.ExtractText()??"";
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(home)) { syncMessage="Waiting for character data."; return; }
        if (j.Completion.Lodestone.Length!=0 && id!=j.Completion.Lodestone)
        { syncMessage="Disconnect the old profile before changing IDs."; return; }
        autoRead=true;
        requestedId=id;
        requester=character;
        nextProfileRead=ms+60000;
        profileCancellation=new();
        var token=profileCancellation.Token;
        proposal=preview="";
        syncMessage="Reading outfits and Armoire from FFXIV Collect…";
        reading=Task.Run(()=>CollectProfile.Fetch(id,token,name,home),token);
        _=reading.ContinueWith(t=>{ _=t.Exception; },CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted,TaskScheduler.Default);
    }

    private void UpdateCollection(long ms,Journal j)
    {
        var log=j.Completion;
        if (reading is {IsCompleted:true} task)
        {
            reading=null;
            profileCancellation?.Dispose();
            profileCancellation=null;
            if (!Live || requester!=character || !ReferenceEquals(Book,j)) return;
            if (!task.IsCompletedSuccessfully)
            {
                syncMessage=task.Exception?.GetBaseException() is InvalidDataException error ?
                    error.Message : "Profile unavailable. Previous checks were kept.";
                return;
            }
            profileId=log.Lodestone=requestedId;
            log.Import(task.Result,DateTimeOffset.UtcNow);
            syncMessage=$"Matched character · {log.SiteSets.Count} outfits and {log.SiteCabinet.Count} Armoire items.";
            proposal=preview="";
            Index();
            SaveSoon();
        }
        if (proposal.Length!=0 && ms>=expires) { preview=proposal=""; acceptExport=false; }
        // Only an explicit link enables future profile requests. Always read
        // this character's bags before using a previously linked profile.
        if (!autoRead && reading==null && Closet.HasBags && log.Lodestone.Length!=0)
        {
            autoRead=true;
            if (log.LastRead==null || DateTimeOffset.UtcNow-log.LastRead.Value>=TimeSpan.FromMinutes(15))
                BeginRead(j,ms);
        }
    }

    private void ReviewExport(Journal j)
    {
        preview=proposal="";
        try
        {
            if (!acceptExport || !Live || !Closet.HasBags || paused || reading!=null)
            { syncMessage="Check the character and finish scanning before importing."; return; }
            var log=j.Completion;
            string json=ImGui.GetClipboardText();
            var site=CollectProfile.ParseExport(json);
            var local=log.Local(Library,Closet);
            string merged=CollectProfile.Merge(json,local,log.Previous);
            int outfits=local.Outfits.Except(site.Outfits).Count(), items=local.Armoires.Except(site.Armoires).Count();
            log.Import(site,DateTimeOffset.UtcNow);
            Index();
            SaveSoon();
            syncMessage=$"Read {site.Outfits.Length} outfits and {site.Armoires.Length} Armoire items from your export.";
            preview=merged.Length==0 ? "No additions. Your export already includes these checks." :
                $"Add {outfits} outfits and {items} Armoire items. Keep existing checks.";
            expires=Environment.TickCount64+300000;
            proposal=merged;
        }
        catch (InvalidDataException e) { syncMessage=e.Message; }
        catch { syncMessage="Copy the text inside the FFXIV Collect export and try again."; }
        finally { acceptExport=false; }
    }

    private void CollectionPage(ObsidianCanvas c,Journal j)
    {
        if (browseArmoire) { ArmoirePage(c,j); return; }
        long now=Environment.TickCount64;
        var log=j.Completion;
        Heading(c,"FFXIV Collect","Check in-game storage first, then review website progress.",170);
        if (c.Button("cabinet","Armoire list",c.Width-163,8,160,44,ObsidianIcon.Bag)) browseArmoire=true;
        var scan=Card(c,105,256,"1   ·   In-game checks",ObsidianIcon.Bag);
        Line(scan,95,"Glamour Dresser",check.DresserCount is {} d ? $"{d:N0} pieces checked" : "Open the dresser",check.DresserCount.HasValue?Mint:Gold);
        Line(scan,137,"Armoire",check.ArmoireCount is {} a ? $"{a:N0} items checked" : "Open the Armoire",check.ArmoireCount.HasValue?Mint:Gold);
        if (scan.Button("rescan","Scan again",16,185,165,45,ObsidianIcon.Pulse))
        { check.Reset(); StartScan(); }
        scan.Text(!j.Remember?"Session only · storage memory off":check.Ready?"Both locations checked":"Open each window in turn",196,207,18,c.Width-214,Silver);
        var box=Card(c,378,354,"2   ·   Public character progress",ObsidianIcon.Book);
        box.Text("Linking sends your Lodestone ID and exposes your IP to FFXIV Collect.",16,92,17,c.Width-32,Silver);
        box.Text("Saves the ID locally and refreshes after login. No credentials required.",16,125,17,c.Width-32,Silver);
        if (log.Lodestone.Length==0 && reading==null)
            Field(box,145,"Lodestone ID",()=>ImGui.InputTextWithHint("##id","Numeric character ID",ref profileId,16));
        else Line(box,165,"Lodestone ID",reading==null?log.Lodestone:requestedId);
        float w=(box.Width-42)/2;
        if (reading==null && box.Button("fetch",log.Lodestone.Length==0?"Link and read":"Refresh profile",16,202,w,44,ObsidianIcon.Pulse,Mint))
            BeginRead(j,now);
        if ((log.LastRead!=null || reading!=null || log.Lodestone.Length!=0) &&
            box.Button("unlink","Disconnect",26+w,202,w,44,hint:"Forget the linked ID and website checks. Keep game and manual progress."))
        {
            log.Unlink(); ResetCollection(); Index(); SaveSoon();
            syncMessage="Disconnected. Game and manual checks retained.";
        }
        box.Text(log.LastRead is {} whenRead ?
            $"{whenRead.LocalDateTime:g}   ·   {log.SiteSets.Count} outfits   ·   {log.SiteCabinet.Count} Armoire items" :
            "You can also use a website export without linking.",16,277,18,box.Width-32,Silver);
        box.Text(syncMessage.Length==0?"Only a matching character and home world can link.":syncMessage,16,316,17,box.Width-32,Mint);
        var send=Card(c,749,415,"3   ·   Review additions for the website",ObsidianIcon.BagCheck);
        send.Text("Sign in to FFXIV Collect. Choose your character and export a fresh backup.",16,92,17,c.Width-32);
        send.Text("Copy the JSON text. The export has no character ID.",16,125,17,c.Width-32,Silver);
        send.Cursor(16,150);
        ImGui.Checkbox("This export is for my current character",ref acceptExport);
        if (send.Button("site","Import page",16,200,w,44,hint:"Open FFXIV Collect's Import Progress page in a browser."))
        {
            try { Dalamud.Utility.Util.OpenLink("https://ffxivcollect.com/import"); }
            catch { Tell("Open ffxivcollect.com/import in your browser."); }
        }
        if (send.Button("review","Read clipboard",26+w,200,w,44,ObsidianIcon.Book))
        {
            if (acceptExport) ReviewExport(j);
            else Tell("Confirm the export belongs to this character first.");
        }
        send.Text(preview.Length==0?"The website replaces each category you submit. Keep the backup.":preview,16,275,17,c.Width-32,Gold);
        if (proposal.Length!=0 && now<expires && send.Button("copy","Copy merged JSON",16,303,c.Width-32,43,ObsidianIcon.BagCheck,Mint))
        {
            ImGui.SetClipboardText(proposal);
            Tell("Paste into Import Progress. Verify the character and totals before submitting.");
            proposal=preview="";
        }
        send.Text("Paste the merged text on the site. Verify totals and submit there.",16,377,17,c.Width-32,Silver);
        End(c,1174);
    }

    private void ArmoirePage(ObsidianCanvas c,Journal j)
    {
        var log=j.Completion;
        Heading(c,"Armoire","Check a piece here to include it in your next export.",155);
        if (c.Button("back","Collect",c.Width-145,8,140,44)) browseArmoire=false;
        c.Cursor(2,106);
        ImGui.SetNextItemWidth((c.Width-4)*c.Scale);
        if (ImGui.InputTextWithHint("##armoire","Search by item name or number",ref cabinetSearch,81)) cabinetOffset=0;
        var rows=Library.CollectCabinet.Where(kv=>Library.GearById.ContainsKey(kv.Key))
            .Select(kv=>(Item:Library.GearById[kv.Key],Id:kv.Value))
            .Where(r=>r.Item.Name.Contains(cabinetSearch.Trim(),StringComparison.OrdinalIgnoreCase) ||
                r.Item.Id.ToString()==cabinetSearch.Trim()).OrderBy(r=>r.Item.Name).ToArray();
        int count=rows.Count(r=>log.HasPiece(Library,r.Item.Id) ||
            Closet.Live.GetValueOrDefault("Armoire")?.Items.Contains(r.Item.Id)==true);
        c.Text($"{count} / {rows.Length} checked",4,176,20,c.Width-8,Mint,true);
        int size=9;
        float y=208;
        Pager(c,y,ref cabinetOffset,rows.Length,size);
        y+=55;
        foreach (var (item,id) in rows.Skip(cabinetOffset).Take(size))
        {
            bool live=Closet.Live.GetValueOrDefault("Armoire")?.Items.Contains(item.Id)==true;
            bool scanned=log.ScannedCabinet.Contains(id), site=log.SiteCabinet.Contains(id);
            bool marked=log.MarkedCabinet.Contains(id);
            DrawGameIcon(c,item.Icon,10,y+33,45,ObsidianIcon.Bag,item.Slot);
            c.Text(item.Name,72,y+17,19,c.Width-238,Ink,true);
            string status=live?"In Armoire":scanned?"Game scan":marked?"Checked here":site?"FFXIV Collect":"Unchecked";
            c.Text(status+(site && status!="FFXIV Collect"?" · FFXIV Collect":""),72,y+47,17,c.Width-240,live||scanned||site||marked?Mint:Silver);
            if ((marked || !live && !scanned && !site) && c.Button("mark"+id,marked?"Undo check":"Check off",c.Width-150,y+10,146,41))
            {
                Journal.Toggle(log.MarkedCabinet,id);
                proposal=preview="";
                Index(); SaveSoon();
            }
            y+=71;
        }
        End(c,y+12);
    }
}
