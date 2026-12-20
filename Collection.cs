using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelGlamour;

internal sealed partial class Feature
{
    public ObsidianPage[] Pages { get; } =
    [
        new(0,"Wardrobe",ObsidianIcon.Grid), new(1,"Outfits",ObsidianIcon.Layers),
        new(2,"Details",ObsidianIcon.Search), new(3,"Planner",ObsidianIcon.Palette),
        new(4,"Storage",ObsidianIcon.Bag), new(5,"Plugins",ObsidianIcon.Plug,true),
        new(6,"Sources",ObsidianIcon.Book), new(7,"FFXIV Collect",ObsidianIcon.BagCheck)
    ];
    private static readonly string[] Progress = ["All outfits", "Complete", "Incomplete", "Entirely missing", "One remaining", "Favorites", "Wishlist", "Previously seen", "On FFXIV Collect", "Complete here only"];
    private static readonly string[] Kinds = ["All sources", "Craftable", "Dungeon and raid", "PvP", "Vendor", "Seasonal", "Online Store", "Armoire", "Marked unavailable"];
    private static readonly string[] Sort = ["Newest", "Name", "Most complete", "Least complete"];
    private string query = "", search = "", lookName = "";
    private int progress, kind, sort, offset, slot, choiceOffset, dye0, dye1;
    private uint choice;
    private bool deleting;
    private Score[] scores = [];
    private Score[] todo = [];
    private Score? focus;
    private int full, lastPiece;
    private bool showingSaved;

    // Recompute dashboard aggregates on inventory or preference changes only.
    private void RebuildFocus()
    {
        if (Book is not { } j)
        {
            todo = [];
            focus = null;
            return;
        }
        focus = scores.FirstOrDefault(x => x.Set.Id == j.SelectedSet) ??
            scores.FirstOrDefault(x => j.Wish.Contains(x.Set.Id)) ??
            scores.FirstOrDefault(x => x.Owned > 0 && x.Open == 1) ?? scores.FirstOrDefault();
        todo = scores.Where(s => j.Wish.Contains(s.Set.Id) || j.Favourites.Contains(s.Set.Id)).Take(3).ToArray();
        showingSaved = todo.Length != 0;
        if (!showingSaved) todo = scores.Where(s => s.Owned > 0 && s.Open > 0).Take(3).ToArray();
    }
    private Score[]? results;
    private Gear[]? equipment;
    private string[] dyeLabels = [];
    private byte[] dyeIds = [];
    private static uint Tint(Finding f) => f.State switch { Evidence.Owned => Mint, Evidence.Remembered => Gold, _ => Silver };
    private static string Short(Finding f) => f.State switch { Evidence.Owned => "Owned", Evidence.Remembered => "Seen before", Evidence.Absent => "Not found", _ => "Unverified" };
    private string Source(Outfit set)
    {
        var info = Library.Metadata.GetValueOrDefault(set.Id);
        var line = info?.Leads.FirstOrDefault() ?? set.Pieces.SelectMany(Library.Leads).FirstOrDefault(l => l.Kind != "Trade");
        var meta = info?.Patch is { Length:>0 } patch ? $"Patch {patch}   ·   " : "";
        return meta + (line == null ? "Inspect the individual pieces" : $"{line.Kind}   ·   {line.Text}");
    }
    private void ResetSelections()
    {
        query = search = "";
        progress = kind = sort = offset = slot = choiceOffset = dye0 = dye1 = 0;
        choice = 0;
        cards = null; peerItem = 0; peerLines = []; leadOffset = 0;
        deleting = false;
        lookName = Book?.Current?.Name ?? "";
    }
    private void Page(int page, ObsidianCanvas c, Journal j)
    {
        switch (page)
        {
            case 1: Browser(c,j); break;
            case 2: Details(c,j); break;
            case 3: Planner(c,j); break;
            case 4: Stores(c,j); break;
            case 5: Companions(c); break;
            case 6: Data(c,j); break;
            case 7: CollectionPage(c,j); break;
            default: Dashboard(c,j); break;
        }
    }
    private void OpenItem(uint id)
    {
        pending = 0;
        if (Book == null) return;
        if (Library.Sets.TryGetValue(id,out var set)) { SelectSet(set); return; }
        var member = Library.Sets.Values.FirstOrDefault(s => s.Pieces.Contains(id));
        if (member != null || Library.GearById.ContainsKey(id))
        {
            Book.SelectedSet = member?.Id ?? 0;
            Book.SelectedPiece = id;
            settings.Page = 2;
            Changed();
        }
        else { settings.Page = 1; Tell("This item has no compatible equipment or outfit record."); }
    }
    private void SelectSet(Outfit set)
    {
        if (Book == null) return;
        Book.SelectedSet = set.Id;
        Book.SelectedPiece = set.Pieces.FirstOrDefault(i => Closet.Status(i).State != Evidence.Owned, set.Pieces[0]);
        settings.Page = 2;
        leadOffset = 0; RebuildFocus(); SaveSoon();
    }
    private void Browse(int mode = 0)
    {
        query = "";
        kind = sort = offset = 0; progress = mode;
        settings.Page = 1;
        results = null;
        SaveSoon();
    }

    internal static (string Label, float Width) BrowseAction(float width, float measured)
    {
        // Reserve room for the icon, padding and rounding to a physical pixel.
        float wanted = Math.Max(234, MathF.Ceiling(measured) + 68);
        return wanted <= width * .40f ? ("Browse outfits", wanted) : ("Outfits", 163);
    }

    private void Dashboard(ObsidianCanvas c, Journal j)
    {
        bool known = Closet.HasBags;
        string state = known ? $"{Closet.Live.Count} storage groups checked   ·   Collection history includes saved checks." : "Waiting for inventory. Previously seen items stay separate.";
        var (label, button) = BrowseAction(c.Width, c.Measure("Browse outfits",23));
        Heading(c, "My wardrobe", state, button+10);
        if (c.Button("browse",label,c.Width-button,8,button,46,ObsidianIcon.Search,Mint)) Browse();
        Metric(c,108,0,"Complete",known ? $"{full} / {scores.Length:N0}" : "—");
        Metric(c,108,1,"One remaining",known ? lastPiece.ToString("N0") : "—",Gold);
        Metric(c,108,2,"Saved plans",j.Looks.Count.ToString(),Ink);
        if (c.Hit("done",0,108,(c.Width-24)/3,105)) Browse(1);
        if (c.Hit("last",(c.Width+12)/3,108,(c.Width-24)/3,105)) Browse(4);
        if (c.Hit("plans",2*(c.Width+12)/3,108,(c.Width-24)/3,105)) settings.Page=3;

        var selected = focus;
        float y = 232;
        if (c.Button("scan",check.Ready?"Storage checked · FFXIV Collect":"Scan dresser and Armoire",0,y,c.Width,44,ObsidianIcon.BagCheck,Mint))
        { settings.Page=7; StartScan(); }
        y+=60;
        if (selected != null)
        {
            var b = Card(c,y,245,"Outfit focus",ObsidianIcon.Palette);
            var set = selected.Set;
            DrawGameIcon(b,set.Icon,23,125,86,ObsidianIcon.Palette);
            b.Text(set.Name,130,98,27,b.Width-154,Ink,true);
            b.Text(Source(set),130,141,18,b.Width-154,Silver);
            b.Meter(23,197,b.Width-308,selected.Fraction,Mint);
            b.Text(known ? $"{selected.Checked}/{selected.Total}   ·   {selected.Fraction:P0}" : "Unverified",b.Width-271,197,19,133,Mint);
            if (b.Button("focus","Details",b.Width-128,174,110,45,ObsidianIcon.Right,Mint)) SelectSet(set);
            y += 263;
        }
        var section = Card(c,y,Math.Max(1,todo.Length)*66+81,showingSaved ? "Saved outfits" : "Getting closer",ObsidianIcon.Star);
        if (todo.Length == 0) section.Text("Choose a favorite or add an outfit to your wishlist.",20,104,19,c.Width-40,Silver);
        for (int i=0; i<todo.Length; ++i)
        {
            var entry = todo[i];
            float mid = 101 + i*66;
            DrawGameIcon(section,entry.Set.Icon,20,mid,42,ObsidianIcon.Layers);
            section.Text(entry.Set.Name,79,mid,21,c.Width*.54f-96,Ink,true);
            section.Meter(c.Width*.54f,mid,c.Width*.46f-143,entry.Fraction,Mint);
            section.Text(known ? $"{entry.Checked}/{entry.Total}" : "—",c.Width-127,mid,20,63,Mint,align:1);
            section.Icon(ObsidianIcon.Right,c.Width-34,mid,22);
            if (section.Hit($"saved{i}",11,mid-29,c.Width-22,58)) SelectSet(entry.Set);
        }
        y += section.Height+17;
        float width = (c.Width-22)/3;
        if (c.Button("fav",$"Favorites · {j.Favourites.Count}",0,y,width,44)) Browse(5);
        if (c.Button("wish",$"Wishlist · {j.Wish.Count}",width+11,y,width,44)) Browse(6);
        if (c.Button("sources",settings.UseCollect ? "Sources" : "Add sources",2*width+22,y,width,44,ObsidianIcon.Book,Mint)) settings.Page = 6;
        End(c,y+57);
    }

    private void Browser(ObsidianCanvas c, Journal j)
    {
        Heading(c,"Outfit collection",metadataState,170);
        if (c.Button("help","Sources",c.Width-153,8,150,44,ObsidianIcon.Book)) settings.Page = 6;
        c.Cursor(2,110);
        ImGui.SetNextItemWidth((c.Width-4)*c.Scale);
        bool change = ImGui.InputTextWithHint("##outfits","Search outfit, item, ID, recipe, source or currency",ref query,81);
        float w = (c.Width-22)/3;
        change |= Choose(c,1,163,w,"progress",ref progress,Progress);
        change |= Choose(c,w+11,163,w,"category",ref kind,Kinds);
        change |= Choose(c,w*2+21,163,w,"sort",ref sort,Sort);
        c.Cursor(3,215);
        bool shop = j.ExcludeShop, limited = j.ExcludeLimited;
        if (ImGui.Checkbox(c.Width<640 ? "No premium" : "Exclude premium",ref shop)) { j.ExcludeShop = shop; change = true; SaveSoon(); }
        c.Cursor(c.Width*.48f,215);
        if (ImGui.Checkbox(c.Width<640 ? "Hide limited" : "Hide limited / unavailable",ref limited)) { j.ExcludeLimited = limited; change = true; SaveSoon(); }
        if (change) { offset = 0; results = null; }
        if (results == null)
        {
            string term = query.Trim();
            var filtered = scores.Where(s => s.Matches(progress,j,Closet.HasBags) && Library.Matches(s.Set,term,kind,j));
            results = (sort switch
            {
                1 => filtered.OrderBy(x => x.Set.Name,StringComparer.CurrentCultureIgnoreCase),
                2 => filtered.OrderByDescending(x => x.Fraction),
                3 => filtered.OrderBy(x => x.Fraction),
                _ => filtered
            }).ToArray();
        }
        var matches = results;
        c.Text($"{matches.Length:N0} outfits   ·   Details shows current ownership separately.",3,274,18,c.Width-6,Silver);
        float y = 304;
        int columns = c.Width >= 890 ? 2 : 1, count = columns*4;
        float width = (c.Width-(columns-1)*14)/columns;
        offset = Math.Clamp(offset,0,Math.Max(0,(matches.Length-1)/count*count));
        offset = offset / count * count;
        if (matches.Length == 0)
        {
            c.Text("Try a different filter or enable FFXIV Collect under Sources.",6,y+30,20,c.Width-12,Gold);
            y += 70;
        }
        for (int k = 0; k < count && offset+k < matches.Length; ++k)
        {
            var s = matches[offset+k];
            var set = s.Set;
            var b = c.At((width+14)*(k%columns),y+(k/columns)*176,width,162);
            bool fav = j.Favourites.Contains(set.Id), wish = j.Wish.Contains(set.Id);
            b.Fill(0,0,width,162,Panel,12,1,true);
            b.Fade(0x40464a,width,106,.38f,true);
            b.Edge(0,0,width,162,s.Open == 0 ? Mint : Rule,12);
            DrawGameIcon(b,set.Icon,15,55,69,ObsidianIcon.Palette);
            b.Text(set.Name,98,32,21,width-165,Ink,true);
            b.Text(s.Credit.Length>0 ? s.Credit+"  ·  "+Source(set) : Source(set),98,72,17,width-114,Silver);
            b.Meter(18,124,width-215,s.Fraction,Mint);
            b.Text(Closet.HasBags ? $"{s.Checked}/{s.Total}  ·  {s.Fraction:P0}" : "Unverified",width-182,123,18,118,Mint,align:1);
            if (b.Hit($"set{set.Id}",0,0,width-63,162)) SelectSet(set);
            b.Icon(ObsidianIcon.Star,width-33,31,29,fav ? Gold : Silver);
            b.Icon(wish ? ObsidianIcon.BagCheck : ObsidianIcon.Plus,width-33,123,29,wish ? Mint : Silver);
            if (b.Hit($"fav{set.Id}",width-54,11,41,40,"Toggle favorite"))
            { Journal.Toggle(j.Favourites,set.Id); Changed(); }
            if (b.Hit($"want{set.Id}",width-54,103,41,40,"Toggle wishlist"))
            { Journal.Toggle(j.Wish,set.Id); Changed(); }
        }
        y += ((Math.Min(matches.Length-offset,count)+columns-1)/columns)*176;
        Pager(c,y,ref offset,matches.Length,count);
        End(c,y+57);
    }
}
