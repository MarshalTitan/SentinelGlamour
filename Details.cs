using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using SentinelCore;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelGlamour;

internal sealed partial class Feature
{
    private static readonly (string Button, string Peer)[] Links =
        [("Craft","Workshop"),("Vendors","Exchange"),("Locate","Atlas"),("Find","Inventory"),("Track","Goals")];
    private string[] peerLines = [];
    private uint peerItem;
    private int leadOffset;
    private static readonly string[] Areas =
        ["Inventory","Armoury Chest","Equipped","Glamour Dresser","Stored outfits","Armoire","Saddlebag","Premium saddlebag"];

    private void Try(Gear item, byte first = 0, byte second = 0)
    {
        if (!Live || client == null || condition == null || client.IsPvP || paused || condition[ConditionFlag.BetweenAreas] ||
            condition[ConditionFlag.BetweenAreas51] || condition[ConditionFlag.InCombat] || condition[ConditionFlag.Occupied] ||
            condition[ConditionFlag.Crafting] || condition[ConditionFlag.Gathering] || condition[ConditionFlag.WatchingCutscene] ||
            condition[ConditionFlag.WatchingCutscene78] || condition[ConditionFlag.OccupiedInCutSceneEvent])
        { Tell("Try on while idle outside PvP, combat, transitions and cutscenes."); return; }
        if (!Library.GearById.ContainsKey(item.Id) || !Library.Dyes.ContainsKey(first) || !Library.Dyes.ContainsKey(second))
        { Tell("Check the selected item and dyes."); return; }
        try
        {
            using var lease = new SentinelActivityLease("SentinelGlamour");
            if (!lease.TryAcquire()) { Tell("Wait for the active Sentinel task to finish before trying on gear."); return; }
            var value = item.Choose(item.Slot, first, second);
            if (!AgentTryon.TryOn(0,item.Id,value.First,value.Second)) Tell("The game could not preview this item.");
        }
        catch { Tell("The fitting room is unavailable."); }
    }

    private void Link(string peer, Gear gear)
    {
        if (!Live || pi == null) return;
        try
        {
            if (!pi.InstalledPlugins.Any(p => p.InternalName == "Sentinel"+peer && p.IsLoaded))
            { Tell($"Enable Sentinel {peer} to use this shortcut."); return; }
            string prefix = $"Sentinel.Sentinel{peer}.";
            if (peer == "Atlas")
            {
                var locate = pi.GetIpcSubscriber<string,bool>(prefix + "Locate.v1");
                if (locate.HasFunction && locate.InvokeFunc(gear.Name)) return;
            }
            else
            {
                if (peer=="Exchange")
                {
                    var vendors=pi.GetIpcSubscriber<uint,bool>(SentinelCore.Ipc.Production.VendorSearch);
                    if(vendors.HasFunction && vendors.InvokeFunc(gear.Id))return;
                }
                var gate = pi.GetIpcSubscriber<uint,bool>(prefix + (peer == "Goals" ? "TrackItem.v1" : "Lookup.v1"));
                if (gate.HasFunction && gate.InvokeFunc(gear.Id)) return;
                if (!gate.HasFunction && peer is "Inventory" or "Goals" &&
                    commands?.ProcessCommand(peer == "Inventory" ? "/sinventory search" : "/sgoals overview") == true)
                { Tell($"Direct lookup unavailable. Use item #{gear.Id} in {peer}."); return; }
            }
        }
        catch { }
        Tell($"{peer} could not find this piece. Check its data and try again.");
    }

    // Optional lookups run only when the player asks. No order, spend or transfer is requested.
    private void CheckSources(Gear gear)
    {
        if (!Live || pi == null) return;
        List<string> lines = [];
        try
        {
            var stock = pi.GetIpcSubscriber<uint,string>("Sentinel.SentinelInventory.Stock.v1");
            if (stock.HasFunction && stock.InvokeFunc(gear.Id) is { Length: > 0 and < 32000 } raw)
            {
                using var data = JsonDocument.Parse(raw);
                foreach (var r in data.RootElement.EnumerateArray().Take(4))
                {
                    var stamp = DateTimeOffset.FromUnixTimeSeconds(r.GetProperty("ObservedUnix").GetInt64());
                    lines.Add($"Inventory · {r.GetProperty("Location")} · {r.GetProperty("Count")} observed {stamp.LocalDateTime:g}");
                }
            }
        }
        catch { }
        try
        {
            var gate = pi.GetIpcSubscriber<string,string>("Sentinel.SentinelExchange.Order.v1");
            if (gate.HasFunction && gate.InvokeFunc(JsonSerializer.Serialize(new { Op="search", Item=gear.Id })) is { Length: >0 and < 120000 } raw)
            {
                using var data = JsonDocument.Parse(raw);
                if (data.RootElement.GetProperty("Status").GetString() == "Completed")
                    foreach (var r in data.RootElement.GetProperty("Rows").EnumerateArray().Take(5))
                    {
                        if (r.GetProperty("Item").GetUInt32() != gear.Id) continue;
                        uint id = r.GetProperty("Currency").GetUInt32();
                        var name = this.data?.GetExcelSheet<Lumina.Excel.Sheets.Item>().GetRowOrDefault(id)?.Name.ExtractText();
                        if (string.IsNullOrEmpty(name)) name = $"currency #{id}";
                        lines.Add($"Exchange · {r.GetProperty("Vendor")} · {r.GetProperty("Cost")} {name} per {r.GetProperty("Yield")}");
                    }
            }
        }
        catch { }
        peerItem = gear.Id;
        peerLines = lines.Count > 0 ? [.. lines.Select(s => Clean(s,220))] : ["No additional matches. Check Inventory and Exchange availability."];
    }

    private void Details(ObsidianCanvas c, Journal j)
    {
        var selected = scores.FirstOrDefault(x => x.Set.Id == j.SelectedSet);
        var set = selected?.Set;
        var gear = Library.GearById.GetValueOrDefault(j.SelectedPiece);
        if (gear == null && set == null)
        {
            Heading(c,"Outfit details","Choose an outfit to review its pieces, dyes and sources.");
            if (c.Button("pick","Browse outfits",6,118,206,48,ObsidianIcon.Search,Mint)) Browse();
            End(c,190); return;
        }
        var info = set == null ? null : Library.Metadata.GetValueOrDefault(set.Id);
        string subtitle = set == null ? "Individual item" :
            (info?.Patch is { Length:>0 } patch ? $"Patch {patch}  ·  {info.Era}   ·   " : "") +
            (Closet.HasBags ? $"{selected!.Owned}/{selected.Total} owned now   ·   {selected.Checked}/{selected.Total} checked" : "Inventory unverified");
        Heading(c,set?.Name ?? gear!.Name,subtitle,136);
        if (c.Button("back","Outfits",c.Width-126,8,122,45)) settings.Page = 1;
        float y = 108;
        if (set != null)
        {
            var w = (c.Width-30)/4;
            bool star = j.Favourites.Contains(set.Id), wish = j.Wish.Contains(set.Id);
            if (c.Button("star","Favorite",0,y,w,43,ObsidianIcon.Star,star?Gold:Silver))
            { Journal.Toggle(j.Favourites,set.Id); Changed(); }
            if (c.Button("wish","Wishlist",w+10,y,w,43,ObsidianIcon.BagCheck,wish?Mint:Silver))
            { Journal.Toggle(j.Wish,set.Id); Changed(); }
            if (c.Button("overlay",j.Overlay ? "Hide tracker" : "Track outfit",2*w+20,y,w,43))
            { j.Overlay = !j.Overlay; Changed(); }
            if (c.Button("new","Plan outfit",3*w+30,y,w,43,ObsidianIcon.Plus,Mint))
            {
                var pieces = set.Pieces.Select(item => Library.GearById.GetValueOrDefault(item)).OfType<Gear>().Select(g => g.Choose(g.Slot,0,0)).ToArray();
                if (pieces.Length == 0 || !j.SaveLook(Clean(set.Name),pieces)) Tell("Check available equipment and the 100-plan limit.");
                else { BeginPlan(j); settings.Page = 3; Changed(); }
            }
            y+=60;
            bool manual=j.Completion.MarkedSets.Contains(set.Id);
            bool online=j.Completion.SiteSets.Contains(set.Id);
            string label=selected!.Open>0 ? "Incomplete" : selected.Credit.Length==0 ? "Complete" : "Complete · "+selected.Credit;
            if (online && selected.Credit!="FFXIV Collect") label+=" · FFXIV Collect";
            c.Text(label,5,y+20,18,c.Width-205,selected.Open==0?Mint:Silver);
            bool canMark=!online && !j.Completion.ScannedSets.Contains(set.Id) && selected.Owned<selected.Total;
            if ((manual || canMark) && c.Button("checkset",manual?"Undo check":"Mark complete",c.Width-187,y,184,41,
                hint:"Track completion for export. Your current inventory stays separate."))
            {
                Journal.Toggle(j.Completion.MarkedSets,set.Id);
                proposal=preview="";
                Index(); SaveSoon();
            }
            y+=55;
        }
        if (gear != null)
        {
            var box = c.At(0,y,c.Width,192);
            box.Fill(0,0,c.Width,192,Panel,13,1,true);
            box.Fade(0x40464a,c.Width,112,.4f,true);
            box.Edge(0,0,c.Width,192,Rule,13);
            DrawGameIcon(box,gear.Icon,17,60,79,ObsidianIcon.Bag,gear.Slot);
            var f = Closet.Status(gear.Id);
            box.Text(gear.Name,112,30,23,c.Width-249,Ink,true);
            box.Text(gear.Requirements,112,66,17,c.Width-249,Silver);
            box.Text($"{Gear.Labels[gear.Slot]}  ·  {gear.Dyes} dye channels  ·  {(gear.Armoire?"Armoire eligible":"No armoire")}  ·  #{gear.Id}",
                112,103,18,c.Width-126,Silver);
            var evidence = f.State switch
            {
                Evidence.Owned => $"Owned  ·  {f.Area}",
                Evidence.Remembered => $"Seen before  ·  {f.Area}  ·  {f.At.LocalDateTime:g}",
                _ => f.Area
            };
            if (j.Completion.HasPiece(Library,gear.Id)) evidence+=" · Armoire checked";
            box.Text(evidence,20,155,19,c.Width-174,Tint(f));
            if (box.Button("try","Try on",box.Width-125,16,108,44,ObsidianIcon.Picture,Mint)) Try(gear);
            if (box.Button("plan","Plan piece",box.Width-144,132,127,43))
            {
                slot = gear.Slot;
                choice = gear.Id;
                dye0=dye1=choiceOffset=0; search=gear.Name; equipment=null; settings.Page = 3;
            }
            y += 206;
            float w = (c.Width-32)/5;
            for (int i=0; i<Links.Length; ++i)
            {
                var (label,peer) = Links[i];
                if (c.Button("link"+i,label,i*(w+8),y,w,42, hint:$"Open Sentinel {peer}")) Link(peer,gear);
            }
            y += 60;
        }
        if (set != null)
        {
            var b = Card(c,y,74+set.Pieces.Length*62,"Pieces",ObsidianIcon.Layers);
            for (int i=0; i<set.Pieces.Length; ++i)
            {
                uint id = set.Pieces[i];
                float mid = 96+i*62;
                var item = Library.GearById.GetValueOrDefault(id);
                var f = Closet.Status(id);
                if (j.SelectedPiece == id) b.Fill(12,mid-28,b.Width-24,56,Mint,6,.105f);
                DrawGameIcon(b,item?.Icon??0,19,mid,44,ObsidianIcon.Bag,item?.Slot??-1);
                b.Text(item==null ? $"Item #{id}" : Gear.Labels[item.Slot],79,mid,17,92,Silver);
                b.Text(item?.Name ?? "Unavailable",176,mid,20,b.Width-343,Ink,true);
                b.Text(Short(f),b.Width-161,mid,17,109,Tint(f),align:1);
                b.Icon(ObsidianIcon.Right,b.Width-29,mid,20);
                if (b.Hit("piece"+id,12,mid-28,b.Width-24,56,f.Area))
                {
                    j.SelectedPiece = id; leadOffset = 0; SaveSoon();
                    ImGui.SetScrollY(0);
                }
            }
            y += b.Height+14;
        }
        var leads = gear == null ? [] : Library.Leads(gear.Id).ToArray();
        int n = leads.Length + (info?.Leads.Length??0);
        leadOffset = Math.Clamp(leadOffset,0,Math.Max(0,(n-1)/6*6));
        var extra = peerItem == gear?.Id ? peerLines : [];
        float h = 146 + Math.Max(1,Math.Min(n-leadOffset,6)+extra.Length)*42 + (n>6 ? 55:0);
        var panel = Card(c,y,h,"How to obtain",ObsidianIcon.Bag);
        float textY=96;
        foreach (var l in leads.Select(l => $"{l.Kind}  ·  {l.Text}").Concat((info?.Leads??[]).Select(l=>$"Outfit  ·  {l.Kind}  ·  {l.Text}")).Skip(leadOffset).Take(6).Concat(extra))
        {
            panel.Text(l,17,textY,18,c.Width-34); textY+=42;
        }
        if (n == 0 && extra.Length == 0) panel.Text("Source unverified. Check Sources or connected plugins.",17,96,18,c.Width-34,Silver);
        if (n>6) Pager(panel,textY-12,ref leadOffset,n,6);
        if (gear!=null && panel.Button("sup","Check peers",17,h-64,157,43,hint:"Look for Inventory observations and Exchange offers.")) CheckSources(gear);
        if (gear!=null && panel.Button("copy","Copy name",184,h-64,141,43)) { ImGui.SetClipboardText(gear.Name); Tell("Item name copied."); }
        y += h+13;
        c.Text("Check shop conditions. Outfit sources may apply to the entire set.",4,y+19,18,c.Width-8,Silver); y+=48;
        if (set != null)
        {
            if (c.Button("availability",j.Hidden.Contains(set.Id) ? "Mark available" : "Mark unavailable",0,y,226,42))
            { Journal.Toggle(j.Hidden,set.Id); Changed(); }
            y+=58;
        }
        End(c,y);
    }
}
