using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Inventory.InventoryEventArgTypes;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelGlamour;

public sealed class Settings : SentinelPreferences
{
    public Dictionary<string, Journal> Characters { get; set; } = [];
    public bool UseCollect { get; set; }
    internal Journal Open(ulong id)
    {
        ArgumentOutOfRangeException.ThrowIfZero(id);
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"SentinelGlamour/{id:X16}")));
        if (!Characters.TryGetValue(key, out var j) || j == null) Characters[key] = j = new();
        return j;
    }
}

public sealed class Plugin : IDalamudPlugin
{
    private readonly Feature feature;
    private readonly SentinelHost host;
    public Plugin(IDalamudPluginInterface pi, ICommandManager commands, IFramework framework,
        IClientState client, IPlayerState player, ICondition conditions, IGameInventory inventory, IDataManager data, ITextureProvider textures)
    {
        var settings = pi.GetPluginConfig() as Settings ?? new();
        feature = new(settings, () => pi.SavePluginConfig(settings), framework, client, player, conditions, inventory, pi, data, textures, commands);
        try
        {
            host = new SentinelHost(pi, commands, "SentinelGlamour", "Sentinel Glamour", "/sglamour",
                settings, feature.SaveSoon, feature.Pages, feature.Draw, feature.ExtraDraw, feature.Command, feature.Summary);
            feature.Fonts = host.Fonts;
        }
        catch { feature.Dispose(); throw; }
    }
    public void Dispose() { try { host.Dispose(); } finally { feature.Dispose(); } }
}

internal sealed partial class Feature : IDisposable
{
    private readonly Settings settings;
    private readonly Action save;
    private readonly IFramework? framework;
    private readonly IClientState? client;
    private readonly IPlayerState? player;
    private readonly IGameInventory? inventory;
    private readonly ICondition? condition;
    private readonly IDataManager? data;
    private readonly IDalamudPluginInterface? pi;
    private readonly GameIcons? gameIcons;
    private CollectionProgress progressCounts;
    private readonly ICommandManager? commands;
    private readonly Stack<Action> disconnect = new();
    private readonly Storage storage = new();
    internal Catalog Library = new();
    internal Wardrobe Closet = new();
    internal Journal? Book { get; private set; }
    private IEnumerator<int>? builder;
    private CancellationTokenSource? cancel;
    private Task<Collect>? enrichment;
    private ulong character;
    private long saveAt, sampleAt, lastVisible, noticeUntil, cooldown;
    private bool saveFailed, disposed, dirty, failed, atBell, paused;
    private string notice = "", summary = "Waiting for character", metadataState = "Native game data only";
    private int stage;
    private uint pending;
    private ulong Current => client?.IsLoggedIn == true && player?.IsLoaded == true ? player.ContentId : 0;
    private bool Live => !disposed && character != 0 && (player == null || character == Current);
    private bool Ready => !failed && builder == null;

    internal Feature(Settings options, Action persist, IFramework? framework = null, IClientState? client = null,
        IPlayerState? player = null, ICondition? conditions = null, IGameInventory? inventory = null,
        IDalamudPluginInterface? pi = null, IDataManager? data = null, ITextureProvider? textures = null,
        ICommandManager? commands = null)
    {
        settings = options;
        save = persist;
        this.framework = framework;
        this.client = client;
        this.player = player;
        condition = conditions;
        this.inventory = inventory;
        this.pi = pi;
        this.data = data;
        if (data != null && textures != null) gameIcons = new(textures, data);
        this.commands = commands;
        builder = data == null ? null : Library.Build(data);
        if (client != null) client.Logout += Logout;
        if (inventory != null) inventory.InventoryChangedRaw += Dirty;
        if (framework != null) framework.Update += Update;
        if (pi != null)
        {
            WirePlanning(pi);
            pi.ActivePluginsChanged += InvalidateCompanions;
            try
            {
                var lookup = pi.GetIpcProvider<uint,bool>("Sentinel.SentinelGlamour.Lookup.v1");
                lookup.RegisterFunc(id => framework?.IsInFrameworkUpdateThread == true && Live && id is > 0 and < 500000 &&
                    commands?.ProcessCommand("/sglamour " + id) == true);
                disconnect.Push(lookup.UnregisterFunc);
                var evidence = pi.GetIpcProvider<uint,int>("Sentinel.SentinelGlamour.Owned.v1");
                evidence.RegisterFunc(id => framework?.IsInFrameworkUpdateThread == true && Live && Ready && Library.GearById.ContainsKey(id)
                    ? (int)Closet.Status(id).State : -1);
                disconnect.Push(evidence.UnregisterFunc);
            }
            catch { /* The local catalog continues without IPC. */ }
        }
        if (settings.UseCollect) LoadSources(false);
    }

    private void Dirty(IReadOnlyCollection<InventoryEventArgs> _) => dirty = true;
    internal void SelectCharacter(ulong id)
    {
        if (id == character) return;
        Flush();
        ResetCollection();
        character = id;
        Book = id == 0 ? null : settings.Open(id);
        if (Book!=null)
        {
            Book.Completion??=new();
            profileId=Book.Completion.Lodestone;
        }
        storage.BagDyes=null;onlyFavorites=false;costs=false;editingCost=0;comparisons.Clear();scanResults=null;filterJob=duplicatePage=0;
        Closet = new();
        if (Book != null) Closet.Apply(Book, [], out _, true);
        storage.Clear();
        overlayFirst = true;
        pending = 0;
        sampleAt = 0;
        notice = "";
        dirty = true;
        ResetSelections();
        Index();
    }

    private void Logout(int type, int code) => SelectCharacter(0);
    private void LoadSources(bool refresh)
    {
        if (pi == null || !settings.UseCollect || enrichment != null || Environment.TickCount64 < cooldown) return;
        try
        {
            string path = Path.Combine(pi.GetPluginConfigDirectory(), "collect-outfits-v1.json");
            cancel?.Dispose();
            cancel = new();
            var token = cancel.Token;
            enrichment = Task.Run(() => Collect.Fetch(path, refresh, token), token);
            metadataState = "Reading FFXIV Collect sources…";
        }
        catch { metadataState = "Cache directory unavailable. Using game data."; }
    }

    internal void SetSources(Collect value)
    {
        Library.Metadata = value.Entries;
        metadataState = value.Message;
        results = null;
    }

    private void Update(IFramework sender)
    {
        if (disposed) return;
        long ms = Environment.TickCount64;
        if (saveAt != 0 && ms >= saveAt) Flush();
        var id = Current;
        if (id != character) SelectCharacter(id);
        if (enrichment is { IsCompleted:true } done)
        {
            enrichment = null;
            cooldown = ms + 60_000;
            if (settings.UseCollect && done.IsCompletedSuccessfully)
            {
                SetSources(done.Result);
            }
            else if (settings.UseCollect) metadataState = "Sources unavailable. Using native data.";
        }
        if (Book == null) return;
        if (client?.IsPvP == true || condition?[ConditionFlag.BetweenAreas] == true || condition?[ConditionFlag.BetweenAreas51] == true)
        {
            if (!paused)
            {
                storage.Clear();
                Closet.Apply(Book, [], out _);
                Index();
                paused = dirty = true;
            }
            return;
        }
        paused = false;
        if (builder != null)
        {
            try
            {
                var start = Stopwatch.GetTimestamp();
                for (int n = 0; n < 1200; ++n)
                {
                    if (!builder.MoveNext())
                    {
                        builder.Dispose();
                        builder = null;
                        Index();
                        if (pending != 0) OpenItem(pending);
                        dirty = true;
                        break;
                    }
                    stage = builder.Current;
                    if ((n & 15) == 15 && Stopwatch.GetElapsedTime(start).TotalMilliseconds > .55) break;
                }
            }
            catch
            {
                builder?.Dispose(); builder = null; failed = true;
                Refresh();
            }
        }
        if (!Ready) return;
        UpdateCollection(ms,Book);
        if (ms>=checkAt)
        {
            checkAt=ms+250;
            int loaded;
            try { loaded=Storage.Loaded(); }
            catch { loaded=0; }
            if (loaded!=storageMask)
            {
                storageMask=loaded;
                sampleAt=0;
                dirty=true;
                confirmAt=ms+650;
            }
        }
        if (confirmAt!=0 && ms>=confirmAt) { sampleAt=0; confirmAt=0; dirty=true; }
        bool bell = condition?[ConditionFlag.OccupiedSummoningBell] == true;
        if (bell != atBell) { dirty = true; atBell = bell; storage.Clear(); }
        var interval = ms<fastUntil && !check.Ready ? 600 : atBell ? 1400 : ms < lastVisible + 2000 || Book.Overlay ? 3500 : 15000;
        if (ms < sampleAt + (dirty ? 900 : interval)) return;
        dirty = false;
        sampleAt = ms;
        Dictionary<string,Snapshot> sample;
        try { sample = storage.Sample(Library, atBell, DateTimeOffset.UtcNow); }
        catch { sample = []; }
        if(costs)scanResults=null;
        if (sample.ContainsKey("Glamour Dresser")) RecordSpace(Book);
        check.Observe(sample);
        bool changed=Closet.Apply(Book, sample, out var persist);
        if (Book.Remember && changed && Book.Completion.Record(Library, Closet, check.Pieces))
            persist=true;
        if (changed) Index();
        if (persist) SaveSoon();
    }

    public bool Command(string args)
    {
        costs=args.Trim().Equals("costs",StringComparison.OrdinalIgnoreCase);
        if(costs){settings.Page=3;return false;}
        if (uint.TryParse(args, out uint item) && item > 0)
        {
            if (Ready) OpenItem(item);
            else { pending = item; settings.Page = 1; }
            return false;
        }
        if (args == "overlay" && Book is { } j)
        {
            if (!j.Overlay && !Library.Sets.ContainsKey(j.SelectedSet)) { Browse(); Tell("Select an outfit to track."); return false; }
            j.Overlay = !j.Overlay; Changed(); return true;
        }
        if (args == "refresh") { dirty = true; return true; }
        settings.Page = args.ToLowerInvariant() switch
        {
            "overview" => 0, "outfits" => 1, "details" => 2, "planner" => 3, "storage" => 4,
            "plugins" => 5, "sources" => 6, "collect" => 7, "sync" => 7, _ => settings.Page
        };
        return false;
    }
    internal void Index()
    {
        scanResults=null;
        scores = Ready ? Library.Rank(Closet,Book?.Completion) : [];
        full = scores.Count(s => s.Open == 0);
        progressCounts = Ready && Book != null ? CollectionProgress.Read(Library, Closet, Book.Completion) : default;
        lastPiece = scores.Count(s => s.Open == 1 && s.Seen == 0);
        RebuildFocus();
        results = null;
        equipment = null;
        Refresh();
    }
    private void Refresh() => Volatile.Write(ref summary, Book == null ? "Waiting for character" :
        !Ready || !Closet.HasBags ? "Wardrobe unverified" :
        $"{full}/{scores.Length} outfits · {scores.Count(s=>s.Owned==s.Total)} confirmed now · {progressCounts.Collected}/{progressCounts.Total} unique pieces\n" +
        $"{progressCounts.Missing} missing in checked storage · {progressCounts.Seen} seen before · " +
        $"{Book.Wish.Count} wanted · {Book.Looks.Count} {(Book.Looks.Count == 1 ? "plan" : "plans")}");
    public string Summary() => Volatile.Read(ref summary);
    public void SaveSoon()
    {
        if (saveAt == 0) saveAt = Environment.TickCount64 + 900;
    }
    private void Flush()
    {
        if (saveAt == 0) return;
        try { save(); saveAt = 0; saveFailed = false; }
        catch { saveAt = Environment.TickCount64 + 7000; saveFailed = true; }
    }
    private void Changed(string note = "")
    {
        scanResults=null;
        results = null;
        RebuildFocus();
        Refresh();
        SaveSoon();
        if (note.Length != 0) Tell(note);
    }
    private void Tell(string message) { notice = message; noticeUntil = Environment.TickCount64 + 4500; }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        ResetCollection();
        if (framework != null) framework.Update -= Update;
        if (client != null) client.Logout -= Logout;
        if (inventory != null) inventory.InventoryChangedRaw -= Dirty;
        if (pi != null) pi.ActivePluginsChanged -= InvalidateCompanions;
        while (disconnect.TryPop(out var action)) try { action(); } catch { }
        cancel?.Cancel(); cancel?.Dispose();
        builder?.Dispose();
        Flush();
    }

    public void Draw(int page, ObsidianCanvas c)
    {
        if (pi!=null && PlanningPort.Private(pi)){Heading(c,"Privacy mode","Collection details hidden.");End(c,130);return;}
        lastVisible = Environment.TickCount64;
        if (Book == null || !Live)
        {
            c.Text("Waiting for character", 4, 38, 34, c.Width - 8, Ink, true);
            c.Text("Log in to browse this character’s wardrobe.", 4, 90, 22, c.Width - 8, Silver);
            End(c, 148);
            return;
        }
        if (saveFailed || (notice.Length > 0 && Environment.TickCount64 < noticeUntil))
        {
            c.Text(saveFailed ? "Save failed. Retrying shortly." : notice, 5, 21, 21, c.Width - 10, saveFailed ? Danger : Mint);
            c = c.At(0, 44, c.Width, c.Height - 44);
        }
        ImGui.PushID(character.GetHashCode());
        try
        {
            if (!Ready && (page < 4 || page==7))
            {
                Heading(c, failed ? "Catalog unavailable" : "Indexing game data", failed ? "Check your game version and try loading the wardrobe again." :
                    $"Stage {stage+1} of 7   ·   {Library.Sets.Count:N0} outfits   ·   {Library.GearById.Count:N0} items");
                if (failed && data != null && c.Button("again","Retry",5,126,165,45))
                {
                    Library = new() { Metadata = Library.Metadata };
                    builder = Library.Build(data); failed = false;
                }
                End(c,210);
                return;
            }
            Page(page,c,Book);
        }
        finally { ImGui.PopID(); }
    }
}
