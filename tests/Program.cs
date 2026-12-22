using System.Text;
using Newtonsoft.Json;
using SentinelGlamour;

int count=0;
CollectProfileTests.Run();
CompletionTests.Run();
void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
    Console.WriteLine("PASS "+message);
    ++count;
}

Check(Feature.BrowseAction(1200,186) == ("Browse outfits",254f), "Browse button reserves text and icon width");
Check(Feature.BrowseAction(525,186) == ("Outfits",163f), "Compact browse action keeps title space");

var s = new Settings();
Check(s.Theme==2 && !s.UseCollect,"Obsidian and local-only by default");
using var f = Demo.Create(s);
Check(f.Summary().EndsWith("2 wanted · 1 plan") && f.Summary().Length <= 160, "Hub reports a single plan in the singular");
Check(f.Summary().Contains("25/40 unique pieces") && f.Summary().Contains("13 missing in checked storage · 2 seen before") &&
    !f.Summary().Contains("Market day") && f.Summary().Split('\n').Length == 2, "Hub separates live collection, prior sightings and checked gaps");
{
    var demo = new Catalog();
    demo.Sets[11] = new(11, "One", 0, [1, 1, 2, 3, 0]);
    demo.Sets[12] = new(12, "Two", 0, [3, 4, 5]);
    demo.GearById[6] = new(6, "Cabinet only", 1, 0);
    demo.CollectCabinet[3] = 103;
    demo.CollectCabinet[6] = 106;
    var book = new Journal();
    var storage = new Wardrobe();
    Check(CollectionProgress.Read(demo, storage, book.Completion) == default, "No missing counts until bags load");
    var now = DateTimeOffset.UtcNow;
    storage.Apply(book, new() { ["Inventory"] = new(now, [1, 8]) }, out _);
    book.Completion.MarkedSets.Add(11);
    book.Completion.SiteCabinet.UnionWith([103, 106, 999]);
    Check(CollectionProgress.Read(demo, storage, book.Completion) == new CollectionProgress(6, 4, 0, 2) &&
        storage.Status(3).State == Evidence.Absent, "Shared slots and Armoire rows deduplicate while imported checks never become live ownership");
    book.Completion.Unlink();
    Check(CollectionProgress.Read(demo, storage, book.Completion).Missing == 3,
        "Unlink drops imported-only piece credit");
}
var j = f.Book!;
var w = f.Closet;
var l = f.Library;
{
    var prefs=new Journal{ExcludeShop=true,Locked=true};
    var safe=PlannerPreferences.Capture(prefs);
    prefs.ExcludeShop=false;
    Check(PlannerPreferences.Restore(prefs,safe,false) && !prefs.ExcludeShop &&
        PlannerPreferences.Restore(prefs,safe,true) && prefs.ExcludeShop &&
        !PlannerPreferences.Restore(prefs,"{}",true),"Safe preference preview and selective restore");
    var model = new Catalog();
    model.RegisterModel(1,new(2,100,0)); model.RegisterModel(2,new(2,100,0));
    model.RegisterModel(3,new(3,100,0)); model.RegisterModel(4,new(2,100,2));
    Check(model.OtherModels(1).SequenceEqual([2u]),"Exact model, slot and submodel");
    var look=new Look {Slots=new(){[2]=new(2,20,1,2), [3]=new(3,22,1)}};
    var estimate=Budget.Calculate(look,w,_=>500,b=>b==1?50:null);
    Check(estimate is {Owned:1,Pieces:2,KnownGil:600,MissingPrices:1} && estimate.Dyes[1]==2,"Dye quantities and partial estimates");
    var stocked=Budget.Calculate(look,w,_=>500,b=>b==1?50:null,b=>b==1?1:12);
    Check(stocked is {KnownGil:550,MissingPrices:0},"Only missing dyes contribute to the buying budget");
    var history=new List<SpaceReading>{new(DateTimeOffset.UnixEpoch,100,800),new(DateTimeOffset.UnixEpoch.AddDays(10),200,800)};
    Check(Budget.Days(history)==60 && Budget.Days(history.Take(1).ToArray())==null,"Capacity needs sustained growth");
    model.DyeItems[1]=8;
    var need=Budget.Needs(new Journal {Looks=[look,look]},model);
    Check(need[8]==2 && need[20]==1,"Outfits protect shared items without duplicate reservation");
}
var set = l.Sets[800];
var score = l.Rank(w).Single(x=>x.Set==set);
Check(score.Owned==4 && score.Total==5 && score.Open==1 && score.Fraction==.8f,"Four of five is 80 percent and one missing");
Check(score.Matches(4,j,true) && score.Matches(2,j,true) && !score.Matches(1,j,true),"Incomplete and one remaining filters");
Check(score.Matches(6,j,true) && !score.Matches(5,j,true),"Wishlist independent of favorites");
Check(!score.Matches(4,j,false) && !score.Matches(3,j,false),"No absence claims without a bag reading");
Check(l.Rank(w).Single(x=>x.Set.Id==798).Matches(1,j,true),"Complete set from live observations");
Check(l.Rank(w).Single(x=>x.Set.Id==797).Matches(4,j,true),"Multiple storage groups combine without double credit");
Check(w.Status(32).State==Evidence.Remembered && l.Rank(w).Single(x=>x.Set.Id==799).Seen==2,"Retainer observations are distinct");
Check(w.Status(22).State==Evidence.Absent,"Missing from checked sources");
Check(l.Matches(set,"gloves",1,j) && l.Matches(set,"22",4,j) && l.Matches(set,"weav",1,j),"Gear, numeric ID and source search");
Check(l.Matches(l.Sets[799],"",2,j),"Dungeon filter");
Check(!l.Matches(set,"",2,j) && !l.Matches(set,"",3,j),"No guessed dungeon or PvP coverage");
Check(set.Unlocked(slot=>slot==2||slot==6).SequenceEqual([20u,24u]),"Partial dresser set uses original native slots");
Check(!set.Unlocked(slot=>false).Any(),"No credit for an empty dresser set");
Check(Storage.Base(1000022)==22 && Storage.Base(500022)==22 && Storage.Base(2000022)==0,"HQ and collectable normalization and invalid ID rejection");
var stamp = DateTimeOffset.UtcNow;
var copy = new Dictionary<string,Snapshot>(w.Live);
Check(!w.Apply(j,copy,out var changed) && !changed,"Unchanged inventory does not dirty file");
copy["Inventory"] = new(stamp,[20,21,22,23,24]);
w.Apply(j,copy,out changed);
Check(changed && l.Rank(w).Single(x=>x.Set==set).Owned==5,"Duplicate sources count once");
copy.Remove("Inventory"); w.Apply(j,copy,out changed);
Check(w.Status(20).State==Evidence.Remembered && !w.HasBags,"Closed bags preserve past observations only");
copy["Inventory"] = new(stamp,[]);
w.Apply(j,copy,out changed);
Check(w.Status(20).State==Evidence.Absent,"A fresh empty reading removes an obsolete sighting");
Check(l.GearById[22].Choose(4,1,2)==new Selection(4,22,1,2),"Two-channel dye plan");
var ring = new Gear(9,"Ring",10,10,1);
Check(ring.Choose(11,1,2)==new Selection(11,9,1,0),"Second ring and one-channel dye validation");
try { ring.Choose(4,0,0); throw new Exception("Wrong slot accepted"); } catch (ArgumentException) { Check(true,"Wrong slot rejected"); }
Check(!j.SaveLook(" ",[]),"Blank plan name rejected");
Check(j.SaveLook("Travel",[new(4,22),new(4,32)]) && j.Current?.Slots[4].Item==32 && j.Current.Slots.Count==1,"One choice per slot");
Check(j.Looks[0].Slots[4].Item==22,"No change to a different plan");
j.Overlay = j.Minimized = j.Locked = true;
j.OverlayOpacity=.62f;
var config = JsonConvert.SerializeObject(s);
var restored = JsonConvert.DeserializeObject<Settings>(config)!;
Check(restored.Open(1).Current?.Slots[4].Item==32 && restored.Open(1).Wish.SetEquals(j.Wish),"Plans and wishlist persist after reload");
Check(restored.Open(1) is {Overlay:true,Minimized:true,Locked:true,OverlayOpacity:.62f},"Overlay state persists");
Check(restored.Open(2) is {Current:null,Memory.Count:0,Wish.Count:0,Overlay:false},"Storage and plans isolated between characters");
Check(!config.Contains("characterName",StringComparison.OrdinalIgnoreCase) && !config.Contains("retainerId",StringComparison.OrdinalIgnoreCase),"No names or retainer identifiers serialized");
f.Command("22");
Check(s.Page==2 && j.SelectedSet==800 && j.SelectedPiece==22,"Direct lookup opens the correct member piece");
f.Command("800");
Check(j.SelectedPiece==20 && s.Page==2,"Set navigation selects first unchecked item");
f.SelectCharacter(0);
Check(f.Summary()=="Waiting for character" && f.Closet.Status(20).State==Evidence.Unread,"Logout clears live wardrobe");
f.SelectCharacter(2);
Check(f.Book!.Current==null && f.Summary()=="Wardrobe unverified","Empty character has no inherited counts");
var map = Collect.Parse(Encoding.UTF8.GetBytes("""
    {"count":2,"results":[{"item_id":800,"patch":"7.5","sources":[{"type":"Premium","text":"Online Store"}]},
                          {"item_id":799,"patch":"5.5","sources":[{"type":"Event","text":"Holiday"}]}]}
    """));
l.Metadata=map;
Check(map[800].Era=="Dawntrail" && l.Matches(set,"",6,j),"Patch, expansion and Online Store");
j.ExcludeShop=true;
Check(!l.Matches(set,"",0,j) && l.Matches(l.Sets[797],"",0,j),"Premium exclusion keeps unknowns");
j.ExcludeLimited=true;
Check(!l.Matches(l.Sets[799],"",0,j) && l.Matches(l.Sets[798],"",0,j),"Time-limited and unknown source distinction");
j.Hidden.Add(798);
Check(!l.Matches(l.Sets[798],"",0,j),"Manually unavailable set excluded");
try { Collect.Parse("{\"count\":4,\"results\":[]}"u8.ToArray()); throw new Exception("Malformed metadata accepted"); }
catch (InvalidDataException) { Check(true,"Incomplete metadata rejected"); }
var cards = CompanionCard.Scan(()=>[("SentinelInventory",true),("SentinelGoals",false)],_=>throw new InvalidOperationException());
Check(cards.Count(x=>x.Loaded)==1 && cards[0].Summary?.First=="Unavailable","Lost IPC response keeps loaded status distinct");
Check(CompanionCard.Scan(()=>throw new Exception(),_=>"").All(x=>x.State==CompanionState.Unknown),"Enumeration failure stays unknown");
if (args.Length==2 && args[0]=="--public-file")
{
    var live = Collect.Parse(File.ReadAllBytes(args[1]));
    Check(live.Count>500 && live.Values.Any(m=>m.Premium),$"FFXIV Collect response with {live.Count} records parsed");
}
if (!args.Contains("--logic-only")) { SurfaceTests.Run(); OverlayTests.Run(); }
Console.WriteLine($"{count} Sentinel Glamour checks passed.");
