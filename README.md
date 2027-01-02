# Pouch Potato

A set of S I C C sized pouches for SPT 5.0, each for one kind of item and with several textures to choose from.
Everything can be changed in the game or in the launcher.

## Every Pouch and Texture
![Every pouch and texture](image/PouchPotato.webp)

## SIC Configuration
In the launcher, click the puzzle piece to open Mod Pages, then pick Pouch Potato.

![The settings page in SIC](image/SICLauncherConfig.webp)

## F12 Configuration Example
In the game, press F12 and pick Pouch Potato. This is how it looks with BetterBepInEx, which is optional.

![The settings page in F12](image/F12ConfigurationExample.webp)

## Features

| Pouch | Holds | Trader |
| --- | --- | --- |
| Magazines | Magazines | Peacekeeper |
| Grenades | Grenades and other throwables | Prapor |
| Ballistic plates | Armour plates | Ragman |
| Ammo | Ammunition | Skier |
| Attachments | Weapon attachments | Mechanic |
| Meds | Medical items | Therapist |
| Snacks | Food and drink | Jaeger |
| Scav Junk | Barter items, the same as the Lucky Scav Junk box | Fence |
| Special Items | Special items: MS2000 markers, flares, CMS, compass, maps and more | Ref |

- 5 x 5 storage, 2,000,000 roubles, loyalty level 1, 1 in stock. These are only the defaults
- Fits in the secure container and in special slots, empty or full. Each pouch has a switch for both. Special slots are
  off by default, except for the Special Items pouch
- While a pouch is allowed in the secure container, everything it can hold can also go straight in: ammo and ammo packs,
  magazines (loaded or not), attachments, grenades, armour plates, meds, food and drink, barter items, special items
- The Special Items pouch holds any item that fits in your special slots, including items that a game update or another
  mod (SVM, for example) adds there
- Unique quest items that the game keeps in special slots only, like The Eye and story keycards, don't go in that pouch
- Sold by the trader for roubles, barter items or either, and listed on the flea market (not for Fence, the game never
  lists his offers there)

## Settings

Press **F12** in the game, or open **SIC** in the launcher and pick Pouch Potato under Mod Pages. For each pouch:

- Turn it on or off
- Sell every texture, or only the one you pick
- Sell for roubles, for up to five items of your choice (barter items, food, drinks, GP coins and Lega Medals), or for either
- Price and loyalty level
- Trader: Prapor, Therapist, Skier, Peacekeeper, Mechanic, Ragman, Jaeger, Ref or Fence. You need to have unlocked them
- Stock, from 1 to 100, refilled when the trader restocks. All textures of a pouch share the same stock, with separate
  stock for roubles and barter items
- Width and height
- Background colour
- Whether it fits in special slots. If it does, it says SPEC in the bottom left corner
- Whether it fits in the secure container
- Weightless contents: what is inside weighs nothing, only the pouch itself does. Off by default
- Pouches fit inside, only on the Special Items pouch: lets your other pouches go in it, if they fit in special slots
  themselves. Off by default

The server never needs a restart. Size, background colour, special slots, the secure container, weightless contents and
pouches inside need a game restart. For everything else, reopen the trader. F12 and SIC show the same settings, so a
change in one shows up in the other.

## Requirements

- SPT 5.0.x

## Optional

- **[BetterBepInEx](https://sp-mod.com/mod/3207/better-bepinex):** gives you the F12 page in the picture, with a search for barter items. Without it, the mod uses SPT's standard F12 menu (Configuration Manager), which has all the same settings.

## Installation

1. Close the SPT server and game.
2. Download the latest zip from the Releases page.
3. Extract it into your SPT folder. You should end up with `SPT_Runtime/user/mods/PouchPotato/` and
   `BepInEx/plugins/PouchPotato/`.
4. If you have Snack Pack or S I C C medical, delete `SPT_Runtime/user/mods/SnackPack` and
   `SPT_Runtime/user/mods/MedicalSICC`. Both are part of this mod, and the ones you own are kept. Pouches here are 5 x 5
   by default, so if yours are bigger, empty them first.
5. Start the server, then the game.

## Updating

Close the server and game, then extract the new version over the old one. Your settings are kept.

From 1.1.0 or older: traders now have 1 of each type of pouch until they restock. To get more, raise Stock.

## Uninstalling

Take pouches out of your special slots, empty them, then sell or discard every pouch. Then delete both folders.
A profile that still contains a removed mod item may fail to load. Back up your profile first.

## Building from source

You need the .NET 10 SDK, and an SPT 5.0.x install that has been started once.

1. Set `GameDir` in `src/Directory.Build.props` to your SPT folder.
2. Run:

       dotnet build src -c Release

`dist/` then holds `BepInEx` and `SPT_Runtime`. Zip those two for a release.

| File in `src` | What it does |
| --- | --- |
| `PouchPotato/PouchPotato.cs` | Server mod: creates and sells the pouches, applies changed settings while running |
| `PouchPotato/Shelf.cs` | Puts the pouches on a trader's shelf |
| `PouchPotato/FenceShelf.cs` | The same for Fence, with his own count of what was bought and when he restocks |
| `PouchPotato/Looks.cs` | Every texture: item IDs, names, descriptions, bundles. **Never change an ID**, pouches in stashes are saved under it |
| `PouchPotato/Shared/Settings.cs` | Defaults, limits and `config.json`. Used by both halves |
| `PouchPotato/Shared/BarterGoods.cs` | The barter items to choose from, with their item IDs. Used by both halves |
| `PouchPotato/Shared/BarterMenu.cs` | The categories and the search in the list of barter items. Used by both halves |
| `PouchPotato/SicBarterList.razor` | The list of barter items on the SIC page |
| `PouchPotato/PouchPage.razor`, `PouchForm.cs` | The page under Mod Pages in SIC |
| `PouchPotato/Sic.cs` | The entry under Configs in SIC |
| `PouchPotatoClient/Plugin.cs` | The F12 page |
| `PouchPotatoClient/SettingsFollower.cs` | Updates the F12 page when a setting is changed in SIC while the game is running |
| `PouchPotatoClient/ClosedInSpecialSlots.cs` | Keeps a pouch closed in a special slot |
| `PouchPotatoClient/WeightlessContents.cs` | Leaves out the weight of what is inside, for pouches with that switch on |
| `PouchPotatoClient/SpecLabel.cs` | Puts SPEC in the corner of pouches that fit in special slots |
| `PouchPotatoClient/FreshStock.cs` | Reloads a trader's stock after a setting changes or a pouch is bought, and shows it |
| `PouchPotatoClient/F12MenuStyle.cs` | Makes the F12 page look and work like the one in SIC |
| `PouchPotatoClient/F12BarterList.cs` | The list of barter items on the F12 page |
| `PouchPotatoClient/F12Screenshot.cs` | The picture that the Screenshot button makes of the F12 page |
| `PouchPotatoClient/LiveText.cs` | The text and warnings under each setting on the F12 page |

To add a texture, add a `Look` with new IDs in `Looks.cs`, its short name at the same place in `Variations` in
`Settings.cs`, and its bundle in `bundles` and `bundles.json`.

## License and credits

Source code is MIT licensed. Based on Snack Pack and S I C C medical. The model and original texture detail belong to
Battlestate Games; see [NOTICE.md](NOTICE.md).
