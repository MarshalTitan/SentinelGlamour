using System.Text.Json;
using Dalamud.Bindings.ImGui;
using SentinelCore.Ipc;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelGlamour;

public sealed record SpaceReading(DateTimeOffset When,int Used,int Capacity);
internal readonly record struct AppearanceKey(int Slot,ulong Primary,ulong Secondary);
internal sealed record Price(uint Currency,int Cost,int Yield,string Seller);
internal sealed record Budget(int Pieces,int Owned,long KnownGil,int MissingPrices,Dictionary<byte,int> Dyes)
{
    internal static Budget Calculate(Look plan,Wardrobe closet,Func<uint,int?> quote,Func<byte,int?> dye, Func<byte,int>? stock=null)
    {
        var pieces=plan.Slots.Values.Select(x=>x.Item).Distinct().ToArray();
        long cost=0;
        int owned=0,unknown=0;
        foreach(uint id in pieces)
        {
            if(closet.Status(id).State==Evidence.Owned){owned++;continue;}
            if(quote(id) is int price && price>=0) cost+=price; else unknown++;
        }
        var dyes=plan.Slots.Values.SelectMany(x=>new[]{x.First,x.Second}).Where(n=>n>0)
            .GroupBy(x=>x).ToDictionary(g=>g.Key,g=>g.Count());
        foreach(var (id,count) in dyes)
        {
            int remaining=count-Math.Clamp(stock?.Invoke(id)??0,0,count);
            if(remaining<=0)continue;
            if (dye(id) is int price && price>=0) cost+=(long)price*remaining;else unknown++;
        }
        return new(pieces.Length,owned,cost,unknown,dyes);
    }
    internal static Dictionary<uint,int> Needs(Journal book,Catalog catalog)
    {
        var items=new Dictionary<uint,int>();
        foreach (var look in book.Looks)
        {
            foreach (var id in look.Slots.Values.Select(s=>s.Item).Where(x=>x!=0))
                items.TryAdd(id,1);
            foreach(var group in look.Slots.Values.SelectMany(s=>new[]{s.First,s.Second}).Where(b=>b>0)
                        .Select(b=>catalog.DyeItems.GetValueOrDefault(b)).Where(id=>id>0).GroupBy(x=>x))
                items[group.Key]=Math.Max(items.GetValueOrDefault(group.Key),group.Count());
        }
        foreach(var id in book.Wish)
            if(catalog.Sets.TryGetValue(id,out var set))
                foreach(var piece in set.Pieces)items.TryAdd(piece,1);
        return items;
    }
    internal static int? Days(IReadOnlyList<SpaceReading> readings)
    {
        if(readings.Count==0)return null;
        var last=readings[^1];
        if(last.Used>=last.Capacity)return 0;
        var prev=readings.FirstOrDefault(r=>r.Capacity==last.Capacity && (last.When-r.When).TotalHours>=24);
        if(prev==null || prev.Used>=last.Used)return null;
        return (int)Math.Min(int.MaxValue, Math.Ceiling((last.Capacity-last.Used)*(last.When-prev.When).TotalDays/(last.Used-prev.Used)));
    }
}
internal sealed partial class Catalog
{
    internal Dictionary<uint,AppearanceKey> Models = [];
    internal Dictionary<AppearanceKey,List<uint>> Variants = [];
    internal Dictionary<uint,int> Prices = [];
    internal Dictionary<byte,uint> DyeItems = [];
    internal HashSet<uint> DyeRowIds=[];
    internal Dictionary<uint,string> Jobs = [];
    internal Dictionary<uint,uint> JobCategory = [];
    internal Dictionary<uint,HashSet<uint>> Rules=[];
    internal void RegisterModel(uint id, AppearanceKey key)
    {
        if(key.Primary==0 || Models.ContainsKey(id))return;
        Models[id]=key;
        if(!Variants.TryGetValue(key,out var list)) Variants[key]=list=[];
        list.Add(id);
    }
    internal IEnumerable<uint> OtherModels(uint id) => Models.TryGetValue(id,out var key)
        ? Variants[key].Where(x=>x!=id) : [];
    internal bool? CanWear(uint id,uint job) => job>0 && JobCategory.TryGetValue(id,out var category) &&
        Rules.TryGetValue(category,out var allowed) && allowed.Count>0 && Jobs.ContainsKey(job)?allowed.Contains(job):null;

    internal void JobRules(Lumina.Excel.Sheets.ClassJobCategory category)
    {
        // Only map columns whose exact job abbreviation is present on this sheet version.
        HashSet<uint> supported=[];
        foreach(var (job,name) in Jobs)
        {
            var p=typeof(Lumina.Excel.Sheets.ClassJobCategory).GetProperty(name);
            if (p?.PropertyType==typeof(bool) && p.GetValue(category) is true) supported.Add(job);
        }
        if(supported.Count>0)Rules[category.RowId]=supported;
    }
}
internal sealed record PlannerPreferences(int Schema,bool ExcludeShop,bool ExcludeLimited,bool Locked,float Width,float Height)
{
    internal static string Capture(Journal j) => JsonSerializer.Serialize(
        new PlannerPreferences(1,j.ExcludeShop,j.ExcludeLimited,j.Locked,j.OverlayWidth,j.OverlayHeight));
    internal static bool Restore(Journal book,string json,bool apply)
    {
        if(!PreferencePart.Safe(json))return false;
        try
        {
            using var d=JsonDocument.Parse(json);
            var o=d.RootElement;
            if(o.EnumerateObject().Count()!=6 || !o.TryGetProperty("Locked",out _) ||
               !o.TryGetProperty("ExcludeShop",out _) || !o.TryGetProperty("ExcludeLimited",out _) ||
               JsonSerializer.Deserialize<PlannerPreferences>(json) is not
               {Schema:1, Width:>=80 and <=16384, Height:>=50 and <=16384} p)return false;
            if(apply)
            {
                book.ExcludeShop=p.ExcludeShop;book.ExcludeLimited=p.ExcludeLimited;
                book.Locked=p.Locked;book.OverlayWidth=p.Width;book.OverlayHeight=p.Height;
            }
            return true;
        }
        catch(JsonException){return false;}
    }
}
internal sealed partial class Feature
{
    private bool costs;
    private readonly Dictionary<uint,string> comparisons=[];
    private uint editingCost;
    private int asking,filterJob;
    private string[]? jobs;
    private uint[] jobIds=[];
    private int duplicatePage;
    private Battery? scanResults;
    private sealed record Battery(Look? Look, Budget? Cost, uint[][] Groups, int? Days);
    private void WirePlanning(Dalamud.Plugin.IDalamudPluginInterface api)
    {
        bool CanRead()=>framework?.IsInFrameworkUpdateThread==true && Live && Ready && Book!=null && !PlanningPort.Private(api);
        var p=new PlanningPort(api,"SentinelGlamour",()=>
        {
            if(!CanRead() || !Closet.HasBags) return [];
            return scores.Where(x=>x.Open>0 && x.Seen==0 && Book!.Wish.Contains(x.Set.Id))
                .OrderBy(x=>x.Open).Take(6).Select(x=>new ActivityOffer("Glamour",Clean(x.Set.Name),
                $"{x.Open} pieces missing in checked storage","Review outfit sources and alternatives",
                Math.Clamp(x.Open*5,5,45),x.Open==1?45:20,48,RowId:x.Set.Id));
        },id=>CanRead() && (Library.Sets.ContainsKey(id) || Library.GearById.ContainsKey(id)) &&
            commands?.ProcessCommand("/sglamour "+id)==true,
            ()=>CanRead()?PlannerPreferences.Capture(Book!):"",
            (json,apply)=>{
                if(!CanRead() || !PlannerPreferences.Restore(Book!,json,apply))return false;
                if(apply) {overlayFirst=true;Changed("Planner preferences restored.");}
                return true;
            });
        disconnect.Push(p.Dispose);
        try
        {
            var provider=api.GetIpcProvider<string>("Sentinel.SentinelGlamour.Needs.v1");
            provider.RegisterFunc(()=> CanRead()?JsonSerializer.Serialize(Budget.Needs(Book!,Library)):"");
            disconnect.Push(provider.UnregisterFunc);
        }catch{}
    }
    private void RecordSpace(Journal journal)
    {
        if(!journal.Remember || storage.Capacity is not {} read)return;
        var log=journal.CapacityHistory;
        if(log.LastOrDefault() is {} last && last.When.UtcDateTime.Date==read.When.UtcDateTime.Date)
        {
            if(last.Used==read.Used && last.Capacity==read.Capacity)return;
            log.RemoveAt(log.Count-1);
        }
        log.Add(read);
        if(log.Count>60)log.RemoveRange(0,log.Count-60);
        scanResults=null;SaveSoon();
    }
    private void CostLookup(uint id)
    {
        try
        {
            var gate=pi?.GetIpcSubscriber<uint,string>("Sentinel.SentinelExchange.Cost.v1");
            if (gate?.HasFunction==true && gate.InvokeFunc(id) is {Length:>0 and <65536} raw &&
                JsonSerializer.Deserialize<Price[]>(raw) is {} rows)
            {
                var values=rows.Where(p=>p!=null && p.Currency>0 && p.Yield>0 && p.Cost>0).GroupBy(p=>p.Currency)
                    .Select(g=>g.OrderBy(p=>p.Cost).ThenByDescending(p=>p.Yield).First()).Take(4)
                    .Select(p=>$"{p.Cost} × #{p.Currency} for {p.Yield}").ToArray();
                if(values.Length>0){comparisons[id]=string.Join(" · ",values);return;}
            }
        }
        catch {}
        comparisons[id]="Exchange quote unavailable";
    }
    private void CostPanel(ObsidianCanvas c,Journal j)
    {
        var look=j.Current;
        Heading(c,"Outfit costs","One appearance per item ID. Dye costs deduct confirmed stock in your bags.",142);
        if(c.Button("back","Back",c.Width-130,10,128,44))costs=false;
        int? PriceOf(uint id)
        {
            int? gil=Library.Prices.TryGetValue(id,out var basePrice)?basePrice:null;
            return j.Quotes.TryGetValue(id,out int manual) && manual>=0 ? Math.Min(manual,gil??int.MaxValue) : gil;
        }
        int InBags(byte b) => Library.DyeItems.TryGetValue(b,out var id)?storage.BagDyes?.GetValueOrDefault(id)??0:0;
        if(scanResults==null || scanResults.Look!=look)
        {
            var groups=Closet.Live.TryGetValue("Glamour Dresser",out var ds) ?
                ds.Items.Where(Library.Models.ContainsKey).GroupBy(x=>Library.Models[x]).Where(g=>g.Count()>1)
                    .Select(g=>g.ToArray()).ToArray():[];
            scanResults=new(look,look==null?null:Budget.Calculate(look,Closet,PriceOf,
                b=>Library.DyeItems.TryGetValue(b,out var id)?PriceOf(id):null,InBags),groups,Budget.Days(j.CapacityHistory));
        }
        float y=117;
        void TextRow(string value,uint? color=null)
        {
            c.Text(value,6,y+19,19,c.Width-12,color??Silver);
            y+=40;
        }
        void Quote(uint id)
        {
            if(id==0)return;
            var amount=PriceOf(id);
            string source=amount==null?"No gil quote":j.Quotes.TryGetValue(id,out int personal) && personal==amount?
                $"Entered · {amount:N0} gil":"Shop base · "+amount.Value.ToString("N0")+" gil";
            c.Text(source,6,y+19,18,c.Width-292,Mint);
            if (c.Button("price"+id,"Set price",c.Width-280,y,125,39))
            {editingCost=id;asking=j.Quotes.GetValueOrDefault(id,-1);}
            if(c.Button("cost"+id,"Exchange",c.Width-146,y,143,39)) CostLookup(id);
            y+=47;
            if(editingCost==id)
            {
                c.Cursor(5,y);ImGui.SetNextItemWidth((c.Width-250)*c.Scale);
                ImGui.InputInt("##amount"+id,ref asking,0,0);
                if(c.Button("save"+id,"Save gil",c.Width-235,y,110,40,color:Mint) && asking>=0)
                {j.Quotes[id]=asking;editingCost=0;scanResults=null;Changed("Price saved.");}
                if(c.Button("forget"+id,"Clear",c.Width-113,y,110,40))
                {j.Quotes.Remove(id);editingCost=0;scanResults=null;Changed("Price cleared.");}
                y+=52;
            }
            if(comparisons.TryGetValue(id,out var hint)) TextRow(hint);
        }
        var facts=scanResults;
        if(look!=null && facts.Cost is {} value && value.Pieces>0)
        {
            Metric(c,y,0,"Live ownership",$"{value.Owned*100/value.Pieces}%");
            Metric(c,y,1,value.MissingPrices>0?"Partial gil est.":"Gil estimate",$"{value.KnownGil:N0}");
            Metric(c,y,2,"Unpriced rows",value.MissingPrices.ToString(),Gold);
            y+=130;
            TextRow("Uses the lower entered or shop gil price. Exchange currencies stay separate.");
            TextRow("Past sightings need checking before buying. No items are spent.");
            foreach(var pick in look.Slots.Values.DistinctBy(s=>s.Item).OrderBy(s=>Closet.Status(s.Item).State==Evidence.Owned))
            {
                if (!Library.GearById.TryGetValue(pick.Item,out var gear))continue;
                var finding=Closet.Status(pick.Item);
                TextRow(gear.Name+" · "+Short(finding),Ink);
                TextRow(gear.Requirements,Library.CanWear(gear.Id,look.Job)==false?Gold:Silver);
                if(finding.State!=Evidence.Owned) Quote(gear.Id);
                var alternatives=Library.OtherModels(gear.Id).Where(x=>Library.CanWear(x,look.Job)!=false)
                    .OrderByDescending(x=>Closet.Status(x).State==Evidence.Owned).ThenBy(x=>PriceOf(x)??int.MaxValue).Take(3);
                foreach(var alt in alternatives)
                {
                    string label=Library.GearById[alt].Name+" · "+(Closet.Status(alt).State==Evidence.Owned?"Owned":PriceOf(alt) is {} cost?$"{cost:N0} gil":"Check sources");
                    if(c.Button($"alt{gear.Id}_{alt}",label,5,y,c.Width-10,39))
                    {costs=false;OpenItem(alt);}
                    y+=45;
                }
                if(c.Button("sources"+pick.Item,"Sources",5,y,138,40))
                {costs=false;OpenItem(pick.Item);}
                if (c.Button("preview"+pick.Item,"Try dyes",153,y,140,40)) Try(gear,pick.First,pick.Second);
                if(c.Button("favorite"+pick.Item,j.FavouritePieces.Contains(pick.Item)?"Unfavourite":"Favourite",304,y,158,40))
                {Journal.Toggle(j.FavouritePieces,pick.Item);equipment=null;Changed();}
                y+=60;
            }
            TextRow("Dye shopping list · all selected channels",Ink);
            foreach(var (dye,count) in value.Dyes)
            {
                string supply=storage.BagDyes==null || !Library.DyeItems.ContainsKey(dye) ? "Stock unknown" :
                    $"Bags {InBags(dye)} · Need {Math.Max(0,count-InBags(dye))}";
                TextRow($"{count} × {Library.Dyes.GetValueOrDefault(dye)??"Unknown dye"} · {supply}");
                if(Library.DyeItems.TryGetValue(dye,out var id))Quote(id);
                else TextRow("Item link unavailable");
            }
        }
        else TextRow("Save a plan with at least one item to estimate its cost.");
        var latest=j.CapacityHistory.LastOrDefault();
        TextRow(latest==null?"Open the Glamour Dresser to record capacity.":
            $"{latest.Used}/{latest.Capacity} slots · {latest.When.LocalDateTime:d} · "+
            (facts.Days is {} d?$"~{d} days until full":"No positive growth trend"),Ink);
        TextRow("Matching dresser models · check dye channels and job restrictions before cleanup.");
        if(!Closet.Live.ContainsKey("Glamour Dresser"))TextRow("Open the dresser to check for matching appearances.");
        else if(facts.Groups.Length==0) TextRow("No duplicates in the loaded dresser.");
        Pager(c,y,ref duplicatePage,facts.Groups.Length,6);if(facts.Groups.Length>6)y+=60;
        foreach(var group in facts.Groups.Skip(duplicatePage).Take(6))
            TextRow(string.Join(" · ",group.Select(x=>Library.GearById[x].Name)));
        if(c.Button("issue","Report Issue",4,y,185,43) && pi!=null && !PlanningPort.Report(pi,"SentinelGlamour"))
            Tell("Rewind unavailable.");
        End(c,y+66);
    }
}
