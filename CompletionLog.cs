namespace SentinelGlamour;

// Completion is a character's collection history. A checkmark never turns
// into an item in the wardrobe, a retainer result or an Owned IPC response.
public sealed class CompletionLog
{
    public HashSet<uint> ScannedSets { get; set; } = [];
    public HashSet<uint> ScannedCabinet { get; set; } = [];
    public HashSet<uint> MarkedSets { get; set; } = [];
    public HashSet<uint> MarkedCabinet { get; set; } = [];
    public HashSet<uint> SiteSets { get; set; } = [];
    public HashSet<uint> SiteCabinet { get; set; } = [];
    public string Lodestone { get; set; } = "";
    public DateTimeOffset? LastRead { get; set; }

    internal string Credit(uint id) => ScannedSets.Contains(id) ? "Game scan" :
        MarkedSets.Contains(id) ? "Checked here" : SiteSets.Contains(id) ? "FFXIV Collect" : "";

    internal bool HasPiece(Catalog catalog,uint item) =>
        catalog.CollectCabinet.TryGetValue(item,out uint id) &&
        (ScannedCabinet.Contains(id) || MarkedCabinet.Contains(id) || SiteCabinet.Contains(id));

    internal void ClearScans()
    {
        ScannedCabinet.Clear();
        ScannedSets.Clear();
    }

    internal void Unlink()
    {
        SiteSets.Clear();
        SiteCabinet.Clear();
        Lodestone="";
        LastRead=null;
    }

    internal void Import(CollectProfile profile,DateTimeOffset now)
    {
        SiteSets=[..profile.Outfits];
        SiteCabinet=[..profile.Armoires];
        LastRead=now;
    }

    internal CollectProfile? Previous => LastRead.HasValue ? new([..SiteSets],[..SiteCabinet]) : null;

    internal bool Record(Catalog catalog, Wardrobe closet, IEnumerable<uint> sessionPieces)
    {
        if (!closet.HasBags) return false;
        bool changed=false;
        var pieces=new HashSet<uint>(sessionPieces);
        if (closet.Live.TryGetValue("Armoire",out var armoire))
            foreach (uint item in armoire.Items)
                if (catalog.CollectCabinet.TryGetValue(item,out uint siteId))
                    changed |= ScannedCabinet.Add(siteId);
        foreach (var set in catalog.Sets.Values)
        {
            if (set.Pieces.Length==0 || ScannedSets.Contains(set.Id)) continue;
            if (set.Pieces.All(i=>pieces.Contains(i) || closet.Status(i).State==Evidence.Owned))
                changed |= ScannedSets.Add(set.Id);
        }
        return changed;
    }

    // Only locally checked sets or actual game observations can add site IDs.
    // Collect armoires use Cabinet.RowId+1. Outfits use MirageStoreSetItem.RowId.
    internal CollectProfile Local(Catalog catalog,Wardrobe closet)
    {
        var sets=ScannedSets.Union(MarkedSets).Where(catalog.Sets.ContainsKey).ToHashSet();
        var armoires=ScannedCabinet.Union(MarkedCabinet).Intersect(catalog.CollectCabinet.Values).ToHashSet();
        if (closet.HasBags)
        {
            foreach (var set in catalog.Sets.Values)
                if (set.Pieces.Length>0 && set.Pieces.All(i=>closet.Status(i).State==Evidence.Owned))
                    sets.Add(set.Id);
            if (closet.Live.TryGetValue("Armoire",out var armoire))
                foreach (var item in armoire.Items)
                    if (catalog.CollectCabinet.TryGetValue(item,out var id)) armoires.Add(id);
        }
        return new([..sets],[..armoires]);
    }
}

// One scan can span opening the two windows in either order. Do not reuse
// an old retainer or saddlebag sighting as a completed collection.
internal sealed class StorageCheck
{
    private HashSet<uint>? dresser,armoire;
    internal int? DresserCount=>dresser?.Count;
    internal int? ArmoireCount=>armoire?.Count;
    internal bool Ready=>dresser!=null && armoire!=null;
    internal void Reset() { dresser=armoire=null; }
    internal IEnumerable<uint> Pieces=>(dresser??[]).Concat(armoire??[]);
    internal void Observe(Dictionary<string,Snapshot> readings)
    {
        if (!readings.ContainsKey("Inventory")) return;
        if (readings.TryGetValue("Glamour Dresser",out var gear) &&
            readings.TryGetValue("Stored outfits",out var outfits))
            dresser=[..gear.Items,..outfits.Items];
        if (readings.TryGetValue("Armoire",out var items)) armoire=[..items.Items];
    }
}
