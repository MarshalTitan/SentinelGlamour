# Sentinel Glamour

Browse outfit sets on the current character, check individual pieces against available storage, preview gear and save combinations. Install **Sentinel Glamour** from the [Sentinel catalog](https://raw.githubusercontent.com/MarshalTitan/Sentinel/main/repo.json) in Dalamud. It works without Hub or any external service.

## Find a missing piece

1. Open `/sglamour`. **Wardrobe** shows confirmed totals and the selected outfit. Choose **Browse outfits** or use `/sglamour outfits`.
2. Search for an outfit, item, numeric ID, currency or acquisition source. Sort by name, newest item ID or progress. Select **One remaining** to find sets short one observed item. Add favorites with the star or use the plus for the wishlist.
3. In **Details**, select any row. The panel shows job, level and race restrictions when available, dye channels, armoire eligibility and the evidence for ownership. Check the source list for recipes, quest or achievement rewards, vendors and exchanges. Outfit-level sources can describe a whole set. Shop access conditions and current availability must be verified in game.
4. Choose **Try on** while idle to preview one item in the native fitting room. **Plan outfit** saves a combination without withdrawing, buying or equipping anything.
5. Select **Track outfit** to keep the selected set in a floating window. Drag the header, resize the corner or use the opacity, minimize and close controls. **Storage** controls the position lock. `/sglamour overlay` toggles visibility. The tracker follows the selected outfit.

## Reading ownership

- **Owned** means a live reading of a physical item, an armoire flag, a dresser slot or an unlocked slot of a stored outfit. A partial outfit grants only those slots the client confirms. An applied glamour alone gives no credit.
- **Seen before** means the item was observed in an area no longer available. It does not increase the confirmed percentage.
- **Not found** means absent from the checked areas. **Unverified** means even the main bags were unavailable. A missing filter never proves your unopened retainers are empty.
- The game only supplies some containers while in use. Open the dresser, armoire and saddlebags and visit each retainer in turn. Stay on a retainer long enough to populate all seven pages. Use `/sglamour refresh` for another sample. Turning off **Remember previous storage** removes observations for this character. Retainers are identified locally by position. Recheck after changing the roster.
- Records are separated by a digest of the local character ID. Equipment IDs and timestamps, plan names and preferences stay in the local configuration. No player or retainer name is recorded automatically.

## Planner

Use `/sglamour planner`, name a plan and choose **New**. Pick a slot, search by name or ID, select the piece, then choose available dye channels and **Save slot**. Select an existing row for details. Edit, remove, duplicate or rename plans. The planner accepts up to 100 combinations per character. A plan is a wishlist and does not validate every job, multi-slot or unique-item restriction. Use the game's fitting room for the final look.

## Data and attribution

Native catalogs use the local game sheets including MirageStoreSetItem, Item, Cabinet, Stain, Recipe, Quest, Achievement, GilShopItem and SpecialShop. Sheet indexing is spread over framework updates. Preview icons use the local client texture provider. The plugin has no bundled equipment art or outfit photographs.

**Sources** offers an optional [FFXIV Collect](https://ffxivcollect.com/outfits) integration for **non-commercial use** under its [published API terms](https://ffxivcollect.com/api/docs). Credit for community acquisition and patch data belongs to FFXIV Collect and its contributors. The software retrieves the [public outfit list](https://ffxivcollect.com/api/outfits) on a background task, sends no player details, and joins source text and patches to local outfit IDs. A normal HTTPS request exposes network information such as the IP address. The response is limited to 6 MiB with an 18-second timeout. It is cached for seven days in `collect-outfits-v1.json` in this plugin's configuration directory. A manual refresh respects a 15-minute cache minimum. An unavailable endpoint leaves the existing cache usable. Turning the option off stops using that data. No community dataset is bundled in the release.

Premium, seasonal, dungeon and patch details depend on source records. **Hide limited / unavailable** omits known event-only or PvP season-only sets and any outfits marked unavailable by the player. It cannot verify current event schedules or store listings. Unclassified sources remain visible. Hover over shortened labels for full text.

## Optional Sentinel connections

**Craft**, **Buy**, **Locate**, **Find** and **Track** open Workshop, Exchange, Atlas, Inventory and Goals for review. Those buttons never start production or authorize spending. **Check peers** requests previous storage observations and simple Exchange offers. Install compatible versions for direct links. If an integration is unavailable use **Copy name** to search manually. The local catalog stays usable when peers are disabled.

The local call gates are `Sentinel.SentinelGlamour.Summary.v1` returning an aggregate string, `Sentinel.SentinelGlamour.Lookup.v1` taking a positive item ID and returning whether the command opened, and `Sentinel.SentinelGlamour.Owned.v1` taking a gear ID. Its integer result is 1 for current, 2 for historical, 0 for absent in checked sources or −1 for unknown. Call on the framework thread after login. Never interpret 0 as permission to buy.

## Verification

On Windows with .NET 10 and Dalamud API 15 development files, use the same checks as CI.

```sh
python .github/package.py prepare
dotnet restore tests/Tests.csproj --locked-mode
dotnet build tests/Tests.csproj -c Release --no-restore
dotnet run --project tests/Tests.csproj -c Release --no-build
python .github/package.py check
```

The native test host uses synthetic data. In game, compare a set with four of five pieces, store and recover only part of an outfit, move equipment between containers and confirm that stale entries remain distinct. Try dyes on one- and two-channel pieces. Test two characters and a reload with a minimized tracker. Check both themes and verify that movement is smooth with the catalog open and closed.
