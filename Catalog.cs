using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace SentinelGlamour;

internal sealed partial class Catalog
{
    internal static int Slot(EquipSlotCategory s) => s.MainHand > 0 ? 0 : s.OffHand > 0 ? 1 : s.Head > 0 ? 2 :
        s.Body > 0 ? 3 : s.Gloves > 0 ? 4 : s.Legs > 0 ? 5 : s.Feet > 0 ? 6 : s.Ears > 0 ? 7 :
        s.Neck > 0 ? 8 : s.Wrists > 0 ? 9 : s.FingerL > 0 || s.FingerR > 0 ? 10 : -1;

    private static string Race(EquipRaceCategory r)
    {
        var names = new List<string>();
        if (r.Hyur) names.Add("Hyur");
        if (r.Elezen) names.Add("Elezen");
        if (r.Miqote) names.Add("Miqo’te");
        if (r.Lalafell) names.Add("Lalafell");
        if (r.Roegadyn) names.Add("Roegadyn");
        if (r.AuRa) names.Add("Au Ra");
        if (r.Hrothgar) names.Add("Hrothgar");
        if (r.Viera) names.Add("Viera");
        var gender = r.Male == r.Female ? "" : r.Male ? " · Male" : " · Female";
        return gender + (names.Count is 0 or 8 ? "" : " · " + string.Join(", ", names));
    }

    internal IEnumerator<int> Build(IDataManager data)
    {
        foreach (var s in data.GetExcelSheet<Stain>())
        {
            if (s.RowId is > 0 and <= 255 && !string.IsNullOrWhiteSpace(s.Name.ExtractText()))
                Dyes[(byte)s.RowId] = s.Name.ExtractText();
            yield return 0;
        }
        foreach (var row in data.GetExcelSheet<Cabinet>())
        {
            if (row.Item.RowId > 0) Cabinet[row.Item.RowId] = row.RowId;
            // Collect numbers the displayable Cabinet rows starting at one.
            if (row.Order != 0 && row.Item.RowId > 0) CollectCabinet[row.Item.RowId] = row.RowId + 1;
            yield return 0;
        }
        var items = data.GetExcelSheet<Item>();
        foreach (var row in data.GetExcelSheet<ClassJob>())
        {
            string abbr=row.Abbreviation.ExtractText().ToUpperInvariant();
            if(row.RowId!=0 && abbr.Length>0 && typeof(ClassJobCategory).GetProperty(abbr)?.PropertyType==typeof(bool)) Jobs[row.RowId]=abbr;
            yield return 1;
        }
        foreach(var group in data.GetExcelSheet<ClassJobCategory>())
        {
            JobRules(group);
            yield return 1;
        }
        foreach(var x in data.GetExcelSheet<Stain>())
        {
            if (x.RowId is >0 and <=255)
            {
                foreach(var example in x.Item)
                    if (example.RowId>0 && items.GetRowOrDefault(example.RowId) is { IsUntradable:false })
                    { DyeItems[(byte)x.RowId]=example.RowId;break; }
            }
            yield return 1;
        }
        var dyeRows=DyeItems.Values.ToHashSet();
        DyeRowIds=dyeRows;
        var slots = data.GetExcelSheet<EquipSlotCategory>().ToDictionary(s => s.RowId, Slot);
        var jobs = data.GetExcelSheet<ClassJobCategory>().ToDictionary(s => s.RowId, s => s.Name.ExtractText());
        var races = data.GetExcelSheet<EquipRaceCategory>().ToDictionary(s => s.RowId, Race);
        foreach (var row in data.GetExcelSheet<MirageStoreSetItem>())
        {
            if (row.RowId > 0 && items.GetRowOrDefault(row.RowId) is { } item)
            {
                var set = new Outfit(row.RowId, item.Name.ExtractText(), item.Icon, [
                    row.MainHand.RowId, row.OffHand.RowId, row.Head.RowId, row.Body.RowId, row.Hands.RowId,
                    row.Legs.RowId, row.Feet.RowId, row.Earrings.RowId, row.Necklace.RowId, row.Bracelets.RowId, row.Ring.RowId
                ]);
                if (set.Name.Length > 0 && set.Pieces.Length > 0) Sets[set.Id] = set;
            }
            yield return 1;
        }
        foreach (var row in items)
        {
            yield return 2;
            if (!slots.TryGetValue(row.EquipSlotCategory.RowId, out var slot) || slot < 0 || row.Icon == 0) continue;
            string name = row.Name.ExtractText();
            if (name.Length == 0) continue;
            string job = jobs.GetValueOrDefault(row.ClassJobCategory.RowId) ?? "";
            string requirement = $"Lv. {row.LevelEquip}" + (job.Length == 0 ? "" : " · " + job) + races.GetValueOrDefault(row.EquipRestriction.RowId);
            GearById[row.RowId] = new(row.RowId, name, slot, row.Icon, row.DyeCount, requirement, Cabinet.ContainsKey(row.RowId), row.IsPvP);
            JobCategory[row.RowId]=row.ClassJobCategory.RowId;
            RegisterModel(row.RowId,new(slot,row.ModelMain,row.ModelSub));
            if (!row.IsUntradable && row.ItemSearchCategory.RowId != 0)
                Add(row.RowId, "Trade", "Check the market board for listings.");
        }
        foreach (var row in data.GetExcelSheet<Recipe>())
        {
            yield return 3;
            if (GearById.ContainsKey(row.ItemResult.RowId) && row.AmountResult > 0)
                Add(row.ItemResult.RowId, "Recipe", $"{row.CraftType.ValueNullable?.Name} · Lv. {row.RecipeLevelTable.ValueNullable?.ClassJobLevel} · Recipe #{row.RowId}");
        }
        foreach (var row in data.GetExcelSheet<Achievement>())
        {
            yield return 4;
            if (GearById.ContainsKey(row.Item.RowId)) Add(row.Item.RowId, "Achievement", row.Name.ExtractText());
        }
        foreach (var row in data.GetExcelSheet<Quest>())
        {
            yield return 4;
            if (row.ItemRewardType is 1 or 3 or 5)
                foreach (var r in row.Reward)
                    if (GearById.ContainsKey(r.RowId)) Add(r.RowId, "Quest", row.Name.ExtractText());
            foreach (var r in row.OptionalItemReward)
                if (GearById.ContainsKey(r.RowId)) Add(r.RowId, "Quest choice", row.Name.ExtractText());
        }
        var shops = data.GetExcelSheet<GilShop>();
        foreach (var offer in data.GetSubrowExcelSheet<GilShopItem>().Flatten())
        {
            yield return 5;
            if ((!GearById.ContainsKey(offer.Item.RowId) && !dyeRows.Contains(offer.Item.RowId)) || offer.Item.ValueNullable is not { } item) continue;
            if(item.PriceMid>0 && item.PriceMid<=int.MaxValue)Prices[item.RowId]=(int)item.PriceMid;
            var name = shops.GetRowOrDefault(offer.RowId)?.Name.ExtractText();
            if (string.IsNullOrWhiteSpace(name)) name = $"Gil shop #{offer.RowId}";
            Add(item.RowId, "Gil", $"{name} · {item.PriceMid:N0} gil base price");
        }
        foreach (var shop in data.GetExcelSheet<SpecialShop>())
        {
            foreach (var offer in shop.Item)
            {
                yield return 6;
                foreach (var reward in offer.ReceiveItems)
                {
                    if (reward.ReceiveCount == 0 || !GearById.ContainsKey(reward.Item.RowId)) continue;
                    var costs = new List<string>();
                    foreach (var cost in offer.ItemCosts)
                    {
                        if (cost.CurrencyCost == 0) continue;
                        var id = cost.ItemCost.RowId;
                        var currency = shop.UseCurrencyType is 0 or 4 or 8 or 16 && id >= 8 && cost.CostType == 0 && cost.CollectabilityCost == 0
                            ? cost.ItemCost.ValueNullable?.Name.ExtractText() : null;
                        costs.Add($"{cost.CurrencyCost:N0} " + (string.IsNullOrWhiteSpace(currency) ? "unresolved tokens" : currency));
                    }
                    var name = shop.Name.ExtractText();
                    Add(reward.Item.RowId, "Exchange", (name.Length > 0 ? name : $"Special shop #{shop.RowId}") +
                        " · " + (costs.Count > 0 ? string.Join(" + ", costs) : "Cost unknown"));
                }
            }
        }
    }
}
