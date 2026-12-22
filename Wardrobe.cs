namespace SentinelGlamour;

public sealed class Journal
{
    public CompletionLog Completion { get; set; } = new();
    public HashSet<uint> FavouritePieces {get;set;}=[];
    public Dictionary<uint,int> Quotes {get;set;}=[];
    public List<SpaceReading> CapacityHistory {get;set;}=[];
    public HashSet<uint> Favourites { get; set; } = [];
    public HashSet<uint> Wish { get; set; } = [];
    public List<Look> Looks { get; set; } = [];
    public Dictionary<string, Snapshot> Memory { get; set; } = [];
    public uint SelectedSet { get; set; }
    public uint SelectedPiece { get; set; }
    public int Look { get; set; }
    public bool Overlay { get; set; }
    public float OverlayX { get; set; } = 70;
    public float OverlayY { get; set; } = 125;
    public float? OverlayOpacity { get; set; }
    public float OverlayWidth { get; set; } = 432;
    public float OverlayHeight { get; set; } = 312;
    public bool Minimized { get; set; }
    public bool Locked { get; set; }
    public bool Remember { get; set; } = true;
    public bool ExcludeShop { get; set; }
    public bool ExcludeLimited { get; set; }
    public HashSet<uint> Hidden { get; set; } = [];
    internal static bool Toggle(HashSet<uint> list, uint id)
    {
        if (list.Remove(id)) return false;
        return list.Add(id);
    }
    internal Look? Current => Look >= 0 && Look < Looks.Count ? Looks[Look] : null;
    internal bool SaveLook(string title, IEnumerable<Selection> items)
    {
        if (string.IsNullOrWhiteSpace(title) || Looks.Count >= 100) return false;
        var look = new Look { Name = title };
        foreach (var item in items) look.Slots[item.Slot] = item;
        Look = Looks.Count;
        Looks.Add(look);
        return true;
    }
}

public sealed class Look
{
    public uint Job {get;set;}
    public string Name { get; set; } = "";
    public Dictionary<int, Selection> Slots { get; set; } = [];
}

public record Selection(int Slot, uint Item, byte First = 0, byte Second = 0);
public sealed record Snapshot(DateTimeOffset At, HashSet<uint> Items);
internal enum Evidence { Unread = -1, Absent, Owned, Remembered }
internal sealed record Finding(Evidence State, string Area, DateTimeOffset At);
internal sealed class Wardrobe
{
    internal Dictionary<string, Snapshot> Live { get; } = [];
    internal Dictionary<uint, Finding> Index { get; } = [];
    private static readonly Finding Unread = new(Evidence.Unread, "Unverified", default);
    private static readonly Finding Absent = new(Evidence.Absent, "Not found in checked storage", default);
    internal bool HasBags => Live.ContainsKey("Inventory");
    internal Finding Status(uint item) => Index.GetValueOrDefault(item) ?? (HasBags ? Absent : Unread);

    // A closed storage page can supply a lead, never a fresh confirmation.
    internal bool Apply(Journal j, Dictionary<string, Snapshot> incoming, out bool persist, bool force = false)
    {
        persist = false;
        if (!force && incoming.Count == Live.Count && incoming.All(x =>
            Live.TryGetValue(x.Key, out var old) && old.Items.SetEquals(x.Value.Items))) return false;
        Index.Clear();
        Live.Clear();
        foreach (var (name, sample) in incoming)
        {
            Live[name] = sample;
            foreach (var id in sample.Items) Index.TryAdd(id, new(Evidence.Owned, name, sample.At));
            if (j.Remember && (!j.Memory.TryGetValue(name, out var last) || !last.Items.SetEquals(sample.Items) || sample.At - last.At > TimeSpan.FromHours(1)))
            {
                j.Memory[name] = sample;
                persist = true;
            }
        }
        if (j.Remember)
            foreach (var (name, sample) in j.Memory.OrderByDescending(x => x.Value.At))
                if (!Live.ContainsKey(name))
                    foreach (var id in sample.Items) Index.TryAdd(id, new(Evidence.Remembered, name, sample.At));
        return true;
    }
}

internal sealed record Gear(uint Id, string Name, int Slot, uint Icon, byte Dyes = 0, string Requirements = "", bool Armoire = false, bool Pvp = false)
{
    public static readonly string[] Labels = ["Main hand", "Off hand", "Head", "Body", "Hands", "Legs", "Feet", "Ears", "Neck", "Wrists", "Ring", "Second ring"];
    public bool Fits(int slot) => slot == Slot || (Slot == 10 && slot == 11);
    public Selection Choose(int slot, byte dye, byte second) => Fits(slot)
        ? new(slot, Id, Dyes > 0 ? dye : (byte)0, Dyes > 1 ? second : (byte)0)
        : throw new ArgumentException("Incompatible slot");
}
internal sealed record Outfit(uint Id, string Name, uint Icon, uint[] Slots)
{
    public readonly uint[] Pieces = [.. Slots.Where(id => id != 0).Distinct()];
    // Stored outfit rows can be partial. Ask the game about the original slot, not the compacted index.
    internal IEnumerable<uint> Unlocked(Func<int,bool> has)
    {
        for (int i = 0; i < Slots.Length; i++)
            if (Slots[i] != 0 && has(i)) yield return Slots[i];
    }
}
internal sealed record Lead(string Kind, string Text);
internal sealed record Extra(string Patch, Lead[] Leads)
{
    internal string Era => Patch.Split('.')[0] switch
    {
        "2" => "A Realm Reborn", "3" => "Heavensward", "4" => "Stormblood",
        "5" => "Shadowbringers", "6" => "Endwalker", "7" => "Dawntrail",
        _ => "Expansion unverified"
    };
    internal bool Premium => Leads.Any(l => l.Kind == "Premium");
    internal bool TimeLimited => Leads.Length > 0 && Leads.All(l =>
        l.Kind is "Event" or "Legacy" or "Unavailable" || l.Kind == "PvP" &&
        (l.Text.Contains("Series ") || l.Text.Contains("Season ")));
}
internal sealed record Score(Outfit Set, int Owned, int Seen)
{
    public int Additional { get; init; }
    public string Credit { get; init; } = "";
    public int Checked => Math.Min(Total,Owned+Additional);
    public int Total => Set.Pieces.Length;
    public int Open => Total - Checked;
    public float Fraction => Total == 0 ? 0 : (float)Checked / Total;
    public bool Matches(int progress, Journal j, bool scanned) => progress switch
    {
        1 => Open == 0,
        2 => scanned && Open > 0,
        3 => scanned && Checked == 0 && Seen == 0,
        4 => scanned && Open == 1 && Seen == 0,
        5 => j.Favourites.Contains(Set.Id),
        6 => j.Wish.Contains(Set.Id),
        7 => Seen > 0,
        8 => j.Completion.SiteSets.Contains(Set.Id),
        9 => Open==0 && !j.Completion.SiteSets.Contains(Set.Id),
        _ => true
    };
}

internal sealed partial class Catalog
{
    internal readonly Dictionary<uint,Gear> GearById = [];
    internal readonly Dictionary<uint,Outfit> Sets = [];
    internal readonly Dictionary<uint,List<Lead>> Sources = [];
    internal readonly Dictionary<uint,uint> Cabinet = [];
    internal readonly Dictionary<uint,uint> CollectCabinet = [];
    internal readonly Dictionary<byte,string> Dyes = new() { [0] = "Undyed" };
    internal Dictionary<uint,Extra> Metadata = [];
    internal IEnumerable<Lead> Leads(uint item) => Sources.TryGetValue(item, out var list) ? list : [];
    internal void Add(uint id, string type, string text)
    {
        if (!GearById.ContainsKey(id)) return;
        if (!Sources.TryGetValue(id, out var list)) Sources[id] = list = [];
        Lead entry = new(type, text);
        if (!list.Contains(entry)) list.Add(entry);
    }
    internal Score[] Rank(Wardrobe storage, CompletionLog? log=null)
    {
        var entries = new List<Score>(Sets.Count);
        foreach (var set in Sets.Values)
        {
            int owned = 0, seen = 0, added = 0;
            foreach (var piece in set.Pieces)
            {
                var status=storage.Status(piece);
                if (status.State == Evidence.Owned) ++owned;
                else if (log?.HasPiece(this,piece)==true) ++added;
                else if (status.State == Evidence.Remembered) ++seen;
            }
            if (set.Pieces.Length==0) continue;
            string credit=log?.Credit(set.Id)??"";
            if (credit.Length>0) added=set.Pieces.Length-owned;
            entries.Add(new(set,owned,seen) { Additional=added, Credit=credit });
        }
        entries.Sort(static (a,b) => b.Set.Id.CompareTo(a.Set.Id));
        return entries.ToArray();
    }
    internal bool Matches(Outfit set, string query, int kind, Journal j)
    {
        Extra? m = Metadata.GetValueOrDefault(set.Id);
        if (j.ExcludeShop && m?.Premium == true || j.ExcludeLimited && (j.Hidden.Contains(set.Id) || m?.TimeLimited == true)) return false;
        var leads = m?.Leads ?? [];
        bool Find(string s) => s.Contains(query, StringComparison.OrdinalIgnoreCase);
        bool numeric = uint.TryParse(query, out var id);
        if (query.Length > 0 && !(numeric && (id == set.Id || set.Pieces.Contains(id))) && !Find(set.Name)
            && !set.Pieces.Any(i => GearById.TryGetValue(i, out var g) && Find(g.Name))
            && !leads.Any(s => Find(s.Text)) && !set.Pieces.Any(i => Leads(i).Any(s => Find(s.Text)))) return false;
        return kind switch
        {
            1 => set.Pieces.Any(i => Leads(i).Any(l => l.Kind == "Recipe")) || leads.Any(l => l.Text == "Crafted"),
            2 => leads.Any(l => l.Kind is "Dungeon" or "V&C Dungeon" or "Deep Dungeon" or "Raid" or "Trial"),
            3 => leads.Any(l => l.Kind == "PvP") || set.Pieces.Any(i => GearById.GetValueOrDefault(i)?.Pvp == true),
            4 => leads.Any(l => l.Kind is "Purchase" or "Gold Saucer" or "Hunts") ||
                set.Pieces.Any(i => Leads(i).Any(l => l.Kind is "Gil" or "Exchange")),
            5 => leads.Any(l => l.Kind == "Event"),
            6 => m?.Premium == true,
            7 => set.Pieces.All(Cabinet.ContainsKey),
            8 => j.Hidden.Contains(set.Id),
            _ => true
        };
    }
}

// Build once per wardrobe/collection revision, never during IPC reads.
// A piece can appear in several outfits and in the Armoire. A checked
// outfit grants collection progress, not live ownership of every piece.
internal readonly record struct CollectionProgress(int Total, int Collected, int Seen, int Missing)
{
    internal static CollectionProgress Read(Catalog catalog, Wardrobe wardrobe, CompletionLog log)
    {
        if (!wardrobe.HasBags) return default;
        var pieces = new HashSet<uint>();
        var credited = new HashSet<uint>();
        foreach (var set in catalog.Sets.Values)
        {
            pieces.UnionWith(set.Pieces);
            if (log.Credit(set.Id).Length > 0) credited.UnionWith(set.Pieces);
        }
        foreach (var id in catalog.CollectCabinet.Keys)
            if (catalog.GearById.ContainsKey(id)) pieces.Add(id);
        int seen = 0, missing = 0;
        foreach (var item in pieces)
        {
            if (credited.Contains(item)) continue;
            var evidence = wardrobe.Status(item).State;
            if (evidence == Evidence.Owned || log.HasPiece(catalog, item)) credited.Add(item);
            else if (evidence == Evidence.Remembered) ++seen;
            else if (evidence == Evidence.Absent) ++missing;
        }
        return new(pieces.Count, credited.Count, seen, missing);
    }
}
