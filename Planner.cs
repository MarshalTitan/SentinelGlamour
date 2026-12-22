using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelGlamour;

internal sealed partial class Feature
{
    private bool onlyFavorites;
    private void BeginPlan(Journal j)
    {
        equipment=null;choice=0;choiceOffset=0;
        lookName = j.Current?.Name ?? "";
        deleting = false;
    }
    private void Edit(Selection item)
    {
        choice = item.Item;
        slot = item.Slot;
        dye0 = Math.Max(0, Array.IndexOf(dyeIds,item.First));
        dye1 = Math.Max(0, Array.IndexOf(dyeIds,item.Second));
        search = Library.GearById.GetValueOrDefault(choice)?.Name ?? "";
        equipment = null; choiceOffset = 0;
    }
    private void Planner(ObsidianCanvas c, Journal j)
    {
        if(costs){CostPanel(c,j);return;}
        Heading(c,"Glamour planner","Save pieces and dyes. Try on one piece at a time without equipping or consuming it.");
        if (dyeIds.Length != Library.Dyes.Count)
        {
            dyeIds = [.. Library.Dyes.Keys];
            dyeLabels = [.. Library.Dyes.Values];
        }
        var b = Card(c,107,229,"Saved plans",ObsidianIcon.Palette);
        int index = Math.Clamp(j.Look,0,Math.Max(0,j.Looks.Count-1));
        if (j.Looks.Count > 0 && Choose(b,16,72,b.Width-32,"saved",ref index,
            [.. j.Looks.Select((x,i)=> $"{i+1}. {x.Name}")]))
        { j.Look=index; BeginPlan(j); SaveSoon(); }
        if (j.Looks.Count == 0) b.Text("Name a new plan, or start one from an outfit.",18,93,20,b.Width-36,Silver);
        b.Cursor(16,121);
        ImGui.SetNextItemWidth((b.Width-32)*b.Scale);
        if (ImGui.InputTextWithHint("##title","Plan name",ref lookName,65)) deleting = false;
        var name = Clean(lookName);
        float width = (c.Width-59)/4;
        if (b.Button("create","New",16,170,width,43,ObsidianIcon.Plus,Mint))
        {
            if (j.SaveLook(name,[])) { BeginPlan(j); Changed("New plan saved."); }
            else Tell("Enter a name and check the 100-plan limit.");
        }
        if (j.Current is { } current)
        {
            if (b.Button("rename","Rename",width+25,170,width,43))
            {
                if (name.Length > 0) { current.Name = name; BeginPlan(j); Changed("Renamed."); }
                else Tell("Enter a plan name.");
            }
            if (b.Button("copy","Duplicate",2*width+34,170,width,43))
            {
                if (j.SaveLook(Clean(current.Name+" copy"),current.Slots.Values)) { j.Current!.Job=current.Job; BeginPlan(j); Changed("Copy saved."); }
                else Tell("The plan limit is 100.");
            }
            if (b.Button("remove",deleting?"Confirm":"Delete",3*width+43,170,width,43,color:Danger))
            {
                if (deleting)
                {
                    j.Looks.RemoveAt(j.Look);
                    j.Look = Math.Max(0,j.Look-1);
                    BeginPlan(j); Changed("Plan deleted.");
                }
                else deleting = true;
            }
        }
        float y = 353;
        if(c.Button("costs","Cost estimate, matching models and dye list",4,y,c.Width-8,42,ObsidianIcon.Bag,Mint))
        {costs=true; scanResults=null; editingCost=0;}
        y+=58;
        if(jobs==null || jobs.Length!=Library.Jobs.Count+1)
        {
            jobIds=[0,..Library.Jobs.Keys];
            jobs=["Any job",..Library.Jobs.Values];
        }
        filterJob=Math.Max(0,Array.IndexOf(jobIds,j.Current?.Job??0));
        if(j.Current!=null && Choose(c,4,y,c.Width-8,"job",ref filterJob,jobs))
        {j.Current.Job=jobIds[filterJob];equipment=null;choice=0;choiceOffset=0;Changed();}
        y+=j.Current!=null?54:0;
        if(Switch(c,y+20,"Show favourite appearances only",onlyFavorites))
        {onlyFavorites=!onlyFavorites;equipment=null;choice=0;choiceOffset=0;}
        y+=56;
        
        if (j.Current is { } plan && plan.Slots.Count>0)
        {
            var owned = plan.Slots.Values.Count(s=>Closet.Status(s.Item).State==Evidence.Owned);
            var box = Card(c,y,80+plan.Slots.Count*82,$"{plan.Name}   ·   {owned}/{plan.Slots.Count} confirmed",ObsidianIcon.Layers);
            int i = 0;
            foreach (var pick in plan.Slots.Values.OrderBy(x=>x.Slot).ToArray())
            {
                var item = Library.GearById.GetValueOrDefault(pick.Item);
                var f = Closet.Status(pick.Item);
                int mid = 110+(i++)*82;
                var left = box.Width>645 ? 215 : 142;
                DrawGameIcon(box,item?.Icon??0,16,mid,55,ObsidianIcon.Bag,pick.Slot);
                var dyes = string.Join(" / ", new byte[]{pick.First,pick.Second}.Take(item?.Dyes??0)
                    .Select(id=>Library.Dyes.GetValueOrDefault(id)??"Unknown"));
                box.Text(item?.Name??$"Item #{pick.Item}",85,mid-17,20,box.Width-left-95,Ink,true);
                box.Text(Library.CanWear(pick.Item,plan.Job)==false?"Job mismatch":dyes.Length == 0 ? Short(f) : Short(f)+"   ·   "+dyes,85,mid+18,17,box.Width-left-95,Tint(f));
                if (box.Hit($"info{pick.Slot}",12,mid-37,box.Width-left-17,72,"View acquisition and ownership")) OpenItem(pick.Item);
                float actionWidth = (left-29)/3f;
                if (box.Button("edit"+pick.Slot,"Edit",box.Width-left,mid-21,actionWidth,42)) Edit(pick);
                if (box.Button("try"+pick.Slot,"Try",box.Width-left+actionWidth+5,mid-21,actionWidth,42,color:Mint) && item!=null)
                    Try(item,pick.First,pick.Second);
                if (box.Button("drop"+pick.Slot,"×",box.Width-left+2*(actionWidth+5),mid-21,actionWidth,42,color:Danger,hint:"Remove this slot"))
                { plan.Slots.Remove(pick.Slot); Changed(); }
            }
            y += box.Height+15;
        }
        if (Choose(c,1,y,c.Width*.31f,"slot",ref slot,Gear.Labels)) { search=""; equipment=null; choice=0; choiceOffset=0; }
        c.Cursor(c.Width*.33f,y);
        ImGui.SetNextItemWidth((c.Width*.67f-1)*c.Scale);
        if (ImGui.InputTextWithHint("##equipment","Search equipment by name or ID",ref search,90))
        { equipment=null; choice=0; choiceOffset=0; }
        y+=54;
        if (equipment==null)
        {
            var term = search.Trim();
            uint.TryParse(term,out uint id);
            equipment = [.. Library.GearById.Values.Where(g => g.Fits(slot) &&
                (!onlyFavorites || j.FavouritePieces.Contains(g.Id)) && Library.CanWear(g.Id,j.Current?.Job??0)!=false &&
                (term.Length==0 || g.Id == id || g.Name.Contains(term,StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(g => Closet.Status(g.Id).State == Evidence.Owned).ThenByDescending(g => g.Id)];
        }
        if (Library.GearById.TryGetValue(choice,out var chosen) && chosen.Fits(slot))
        {
            var card = Card(c,y,chosen.Dyes==0 ? 145 : 197,chosen.Name,ObsidianIcon.Brush);
            if (chosen.Dyes>0) Choose(card,16,75,(c.Width-46)/2,"dyeA",ref dye0,dyeLabels);
            if (chosen.Dyes>1) Choose(card,(c.Width+10)/2,75,(c.Width-46)/2,"dyeB",ref dye1,dyeLabels);
            var v = chosen.Choose(slot,dyeIds[dye0],dyeIds[dye1]);
            float x = (card.Width-48)/3;
            if (card.Button("save","Save slot",16,card.Height-61,x,44,ObsidianIcon.BagCheck,Mint))
            {
                if (j.Current is { } target) { target.Slots[slot] = v; Changed("Plan updated."); }
                else Tell("Name and create a plan first.");
            }
            if (card.Button("fitting","Try on",24+x,card.Height-61,x,44)) Try(chosen,v.First,v.Second);
            if (card.Button("details","Sources",32+2*x,card.Height-61,x,44)) OpenItem(chosen.Id);
            y+=card.Height+13;
            if(c.Button("fave",j.FavouritePieces.Contains(chosen.Id)?"Remove from favourite appearances":"Add to favourite appearances",4,y,c.Width-8,40))
            {Journal.Toggle(j.FavouritePieces,chosen.Id);results=null;Changed();}
            y+=56;
        }
        var displayed=equipment;
        if (displayed.Length == 0) { c.Text("No matching equipment in this slot.",8,y+23,20,c.Width-16,Silver); y+=57; }
        choiceOffset = Math.Clamp(choiceOffset,0,Math.Max(0,(displayed.Length-1)/5*5));
        foreach (var row in displayed.Skip(choiceOffset).Take(5))
        {
            var status = Closet.Status(row.Id);
            DrawGameIcon(c,row.Icon,8,y+36,52,ObsidianIcon.Bag,row.Slot);
            c.Text(row.Name,74,y+19,21,c.Width-196,Ink,true);
            c.Text(Short(status)+"   ·   "+row.Requirements,74,y+50,17,c.Width-196,Tint(status));
            if (c.Button($"select{row.Id}","Select",c.Width-112,y+14,106,43,color:Mint))
            { choice = row.Id; dye0=dye1=0; }
            y+=76;
        }
        Pager(c,y,ref choiceOffset,displayed.Length,5);
        if(onlyFavorites && !j.FavouritePieces.Contains(choice) && choice!=0) {equipment=null;choice=0;}
        End(c,y+57);
    }

    private static bool Switch(ObsidianCanvas c, float mid, string label, bool value)
    {
        c.Text(label,20,mid,20,c.Width-111);
        c.Toggle(c.Width-72,mid,value);
        return c.Hit(label,13,mid-20,c.Width-27,41);
    }

    private void Stores(ObsidianCanvas c, Journal j)
    {
        Heading(c,"Storage","Open a storage location to verify it. A past sighting stays separate.",150);
        if (c.Button("reread","Refresh",c.Width-145,9,142,44,ObsidianIcon.Pulse,Mint)) dirty=true;
        var names = Areas.Concat(Closet.Live.Keys).Concat(j.Memory.Keys).Distinct().ToArray();
        var card = Card(c,107,81+names.Length*47,"Evidence",ObsidianIcon.Bag);
        int mid = 97;
        foreach (var name in names)
        {
            var sample = Closet.Live.GetValueOrDefault(name);
            var seen = j.Memory.GetValueOrDefault(name);
            string value = sample != null ? $"{sample.Items.Count:N0} live" : seen != null ?
                $"{seen.Items.Count:N0} seen · {seen.At.LocalDateTime:g}" : "Unverified";
            Line(card,mid,name,value,sample != null ? Mint : seen != null ? Gold : Silver);
            mid+=47;
        }
        float y = 124+card.Height;
        var prefs = Card(c,y,244,"Storage and tracker",ObsidianIcon.Tune);
        if (Switch(prefs,94,"Remember previous storage",j.Remember))
        {
            j.Remember=!j.Remember;
            if (!j.Remember) { j.CapacityHistory.Clear(); j.Memory.Clear(); j.Completion.ClearScans(); check.Reset(); }
            Closet.Apply(j,new(Closet.Live),out _,true);
            if (j.Remember) j.Completion.Record(Library,Closet,check.Pieces);
            proposal=preview="";
            Index(); Changed();
        }
        if (Switch(prefs,145,"Show selected outfit",j.Overlay))
        {
            if (j.SelectedSet==0 && !j.Overlay) Tell("Choose a set in Outfits first.");
            else { j.Overlay=!j.Overlay; Changed(); }
        }
        if (Switch(prefs,196,"Lock tracker position and controls",j.Locked))
        { j.Locked=!j.Locked; Changed(); }
        c.Text("Counts are distinct equipment IDs. Visit a bell to inspect each retainer.",3,y+276,18,c.Width-6,Silver);
        End(c,y+303);
    }

    private void Data(ObsidianCanvas c, Journal j)
    {
        Heading(c,"Acquisition sources","Item names, previews and wardrobe slots come from the local game.");
        Metric(c,109,0,"Native outfits",Library.Sets.Count.ToString("N0"));
        Metric(c,109,1,"Equipment",Library.GearById.Count.ToString("N0"),Ink);
        Metric(c,109,2,"FFXIV Collect",Library.Metadata.Count.ToString("N0"),Gold);
        var card = Card(c,231,382,"FFXIV Collect",ObsidianIcon.Book);
        card.Text("Optional outfit sources and patch data for non-commercial use.",18,96,20,c.Width-36);
        card.Text("Downloads the public outfit list. No player data is submitted.",18,138,18,c.Width-36,Silver);
        card.Text("The service sees your IP address. Local cache lasts seven days.",18,176,18,c.Width-36,Silver);
        if (Switch(card,226,"Use public source descriptions",settings.UseCollect))
        {
            settings.UseCollect=!settings.UseCollect;
            if (settings.UseCollect) { cooldown=0; LoadSources(false); }
            else
            {
                cancel?.Cancel(); enrichment=null;
                Library.Metadata=[]; metadataState="Native game data only";
            }
            Changed();
        }
        card.Text(metadataState,18,276,18,c.Width-36,Mint);
        if (settings.UseCollect && card.Button("download","Refresh sources",16,309,205,46))
        {
            if (Environment.TickCount64 < cooldown || enrichment!=null) Tell("Please wait before refreshing again.");
            else LoadSources(true);
        }
        if (card.Button("website","Copy website",card.Width-206,309,188,46))
        { ImGui.SetClipboardText("https://ffxivcollect.com/outfits"); Tell("FFXIV Collect link copied."); }
        var help = Card(c,631,273,"Reading availability",ObsidianIcon.Shield);
        help.Text("Source metadata courtesy of FFXIV Collect · ffxivcollect.com",18,96,18,c.Width-36,Silver);
        help.Text("Some source filters need FFXIV Collect. Unknowns stay visible.",18,139,18,c.Width-36,Silver);
        help.Text("Limited hides event and ranked-only outfits plus your manual marks.",18,182,18,c.Width-36,Silver);
        help.Text("Check current event dates and shop unlocks in the game.",18,225,18,c.Width-36,Silver);
        if (c.Button("collection","Link character and sync progress",0,921,c.Width,46,ObsidianIcon.BagCheck,Mint)) settings.Page=7;
        End(c,984);
    }
}
