namespace SentinelGlamour;

// The capture host supplies anonymous in-memory fixtures. The plugin project excludes tests.
internal static class Demo
{
    public static Feature Create(Settings settings)
    {
        var f = new Feature(settings, () => { });
        var library = f.Library;
        library.Dyes[1] = "Snow White";
        library.Dyes[2] = "Soot Black";
        string[] names = ["Scholar’s Promenade","Skywatcher’s Regalia","Dawn Courier","Frontier Artisan",
            "Songbird Ensemble","Field Researcher","Crystalline Knight","Celestial Envoy"];
        string[] pieces = ["Hat","Coat","Gloves","Trousers","Boots"];
        for (int i=0; i<names.Length; ++i)
        {
            uint id = (uint)(800-i);
            uint start = (uint)(20+10*i);
            var set = new Outfit(id,names[i],0,[0,0,start,start+1,start+2,start+3,start+4,0,0,0,0]);
            library.Sets[id]=set;
            for (int k=0; k<5; ++k)
                library.GearById[start+(uint)k] = new(start+(uint)k,names[i]+" "+pieces[k],k+2,0,2,"Lv. 1 · All classes",i==0);
            library.Metadata[id] = new($"7.{5-i/2}",(i%3) switch
            {
                0 => [new("Crafting","Weaver · Lv. 60")],
                1 => [new("Dungeon","Skyward Keep")],
                _ => [new("Purchase","Harbor outfitter · 8,000 gil")]
            });
        }
        settings.UseCollect = true;
        f.SetSources(new(library.Metadata,"Illustrative sources · Offline preview"));
        library.Add(22,"Recipe","Weaver · Lv. 60");
        library.Add(22,"Gil","Outfitter · 800 gil base price");
        f.SelectCharacter(1);
        var j = f.Book!;
        var at = new DateTimeOffset(2026,12,19,18,0,0,TimeSpan.Zero);
        j.Memory["Retainer 1"] = new(at,[32,33]);
        j.Wish.UnionWith([800,799]);
        j.Favourites.Add(798);
        j.SelectedSet = 800;
        j.SelectedPiece = 22;
        j.SaveLook("Market day",[new(2,20,1),new(3,31,2,1),new(4,22),new(6,24)]);
        f.Closet.Apply(j,new()
        {
            ["Inventory"] = new(at,[20,21,30,40,41,42,43,44,50]),
            ["Glamour Dresser"] = new(at,[23,24,31,52]),
            ["Armoury Chest"] = new(at,[91,92,93]),
            ["Equipped"] = new(at,[53,54,82,83]),
            ["Armoire"] = new(at,[60,61,62,63,64])
        },out _);
        f.SelectCharacter(0);
        f.SelectCharacter(1);
        f.Closet.Apply(j,new()
        {
            ["Inventory"] = j.Memory["Inventory"],
            ["Glamour Dresser"] = j.Memory["Glamour Dresser"],
            ["Armoury Chest"] = j.Memory["Armoury Chest"],
            ["Equipped"] = j.Memory["Equipped"],
            ["Armoire"] = j.Memory["Armoire"]
        },out _);
        f.Index();
        f.SetCompanions(CompanionCard.Scan(
            () => [("SentinelInventory",true),("SentinelWorkshop",true),("SentinelExchange",false)],
            id => id=="SentinelInventory" ? "Items indexed" : "No active order"));
        return f;
    }
}
