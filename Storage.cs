using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace SentinelGlamour;

internal sealed unsafe class Storage
{
    private static readonly InventoryType[] Armoury =
    [
        InventoryType.ArmoryMainHand, InventoryType.ArmoryOffHand, InventoryType.ArmoryHead,
        InventoryType.ArmoryBody, InventoryType.ArmoryHands, InventoryType.ArmoryLegs, InventoryType.ArmoryFeets,
        InventoryType.ArmoryEar, InventoryType.ArmoryNeck, InventoryType.ArmoryWrist, InventoryType.ArmoryRings
    ];
    private static readonly InventoryType[] Inventory = [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4];
    private static readonly InventoryType[] Retainer = [.. Enumerable.Range(0,7).Select(i => (InventoryType)((int)InventoryType.RetainerPage1+i))];
    internal SpaceReading? Capacity;
    internal Dictionary<uint,int>? BagDyes;
    private ulong watching;
    private long readyAt;
    internal void Clear() => watching = 0;
    internal static unsafe int Loaded()
    {
        var ui = UIState.Instance();
        var box = MirageManager.Instance();
        return (box!=null && box->PrismBoxLoaded ? 1 : 0) |
               (ui!=null && ui->Cabinet.IsCabinetLoaded() ? 2 : 0);
    }
    internal static uint Base(uint id) => id >= 2_000_000 ? 0 : id >= 1_000_000 ? id - 1_000_000 : id >= 500_000 ? id - 500_000 : id;

    private static Snapshot? Read(InventoryManager* manager, ReadOnlySpan<InventoryType> types, DateTimeOffset at,
        Catalog catalog, int? expected = null, bool main = false, Dictionary<uint,int>? dyes=null)
    {
        int stacks = 0;
        HashSet<uint> ids = [];
        foreach (var type in types)
        {
            var bag = manager->GetInventoryContainer(type);
            if (bag == null || bag->Type != type || !bag->IsLoaded || bag->Items == null ||
                bag->Size is <= 0 or > 256 || main && bag->Size != 35) return null;
            for (int i = 0; i < bag->Size; i++)
            {
                var slot = bag->Items[i];
                if (slot.IsSymbolic) return null;
                if (slot.ItemId == 0) continue;
                uint id = Base(slot.ItemId);
                if (id == 0 || slot.Quantity <= 0) return null;
                ++stacks;
                if (dyes!=null && catalog.DyeRowIds.Contains(id))
                    dyes[id]=checked(dyes.GetValueOrDefault(id)+(int)slot.Quantity);
                // A projected appearance is not evidence we still own its source item.
                if (catalog.GearById.ContainsKey(id)) ids.Add(id);
            }
        }
        return expected != null && expected != stacks ? null : new(at, ids);
    }

    internal Dictionary<string,Snapshot> Sample(Catalog catalog, bool atBell, DateTimeOffset at)
    {
        Capacity=null; BagDyes=null;
        Dictionary<uint,int> dyes=[];
        Dictionary<string,Snapshot> result = [];
        var manager = InventoryManager.Instance();
        if (manager == null || Read(manager, Inventory, at, catalog, main:true, dyes:dyes) is not { } bags) return result;
        BagDyes=dyes;
        result["Inventory"] = bags;
        if (Read(manager, [InventoryType.EquippedItems], at, catalog) is { } gear) result["Equipped"] = gear;
        if (Read(manager, Armoury, at, catalog) is { } armoury) result["Armoury Chest"] = armoury;
        if (Read(manager, [InventoryType.SaddleBag1,InventoryType.SaddleBag2], at, catalog) is { } saddle) result["Saddlebag"] = saddle;
        if (Read(manager, [InventoryType.PremiumSaddleBag1,InventoryType.PremiumSaddleBag2], at, catalog) is { } premium) result["Premium saddlebag"] = premium;
        if (!atBell) Clear(); else ReadRetainer(manager, result, at, catalog);

        var state = UIState.Instance();
        if (state != null && state->Cabinet.IsCabinetLoaded())
        {
            HashSet<uint> ids = [];
            foreach (var (item,row) in catalog.Cabinet)
                if (state->Cabinet.IsItemInCabinet(row)) ids.Add(item);
            result["Armoire"] = new(at, ids);
        }
        var dresser = MirageManager.Instance();
        if (dresser != null && dresser->PrismBoxLoaded)
        {
            int occupied=0;
            HashSet<uint> gearIds = [], pieces = [];
            for (int i = 0; i < dresser->PrismBoxItemIds.Length; ++i)
            {
                if(dresser->PrismBoxItemIds[i]!=0)occupied++;
                uint id = Base(dresser->PrismBoxItemIds[i]);
                if (id == 0) continue;
                if (catalog.Sets.TryGetValue(id, out var set))
                {
                    foreach (var piece in set.Unlocked(slot => MirageManager.Instance()->IsSetSlotUnlocked((uint)i, slot)))
                        pieces.Add(piece);
                }
                else if (catalog.GearById.ContainsKey(id)) gearIds.Add(id);
            }
            Capacity=new(at,occupied,dresser->PrismBoxItemIds.Length);
            result["Glamour Dresser"] = new(at, gearIds);
            result["Stored outfits"] = new(at, pieces);
        }
        return result;
    }

    private void ReadRetainer(InventoryManager* manager, Dictionary<string, Snapshot> result, DateTimeOffset at, Catalog catalog)
    {
        var roster = RetainerManager.Instance();
        if (roster == null || !roster->IsReady || roster->LastSelectedRetainerId == 0 || roster->RetainerObjectId is 0 or 0xE0000000)
        { Clear(); return; }
        if (watching != roster->LastSelectedRetainerId)
        {
            watching = roster->LastSelectedRetainerId;
            readyAt = Environment.TickCount64 + 1200;
            return;
        }
        if (Environment.TickCount64 < readyAt) return;
        for (int i = 0; i < roster->Retainers.Length; ++i)
        {
            var retainer = roster->Retainers[i];
            if (retainer.RetainerId != watching || !retainer.Available) continue;
            if (Read(manager, Retainer, at, catalog, retainer.ItemCount) is not { } pages) return;
            result[$"Retainer {i+1}"] = pages;
            if (Read(manager, [InventoryType.RetainerEquippedItems], at, catalog) is { } equipment)
                result[$"Retainer {i+1} gear"] = equipment;
            return;
        }
    }
}
