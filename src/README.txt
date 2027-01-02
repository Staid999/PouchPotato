Pouch Potato 1.3.0-alpha.1, for SPT 5.0.x

A set of pouches in one mod, each with several textures to choose from:

  Pouch             Holds                    Size    Price       Trader
  Magazines         magazines                5 x 5   2,000,000   Peacekeeper
  Grenades          grenades, throwables     5 x 5   2,000,000   Prapor
  Ballistic plates  armour plates            5 x 5   2,000,000   Ragman
  Ammo              ammunition               5 x 5   2,000,000   Skier
  Attachments       weapon attachments       5 x 5   2,000,000   Mechanic
  Meds              medical items            5 x 5   2,000,000   Therapist
  Snacks            food and drink           5 x 5   2,000,000   Jaeger
  Scav Junk         barter items             5 x 5   2,000,000   Fence
  Special Items     special items            5 x 5   2,000,000   Ref

Sizes are width x height. Prices are in roubles. All are sold at loyalty level 1
by default, with 1 in stock. Scav Junk holds the same things as the game's Lucky Scav Junk box:
barter items, posters, documents and special equipment.
Everything in the table can be changed in the game or in the launcher.

INSTALL
Stop the server and close the game. Extract the zip into your SPT folder (the one that
contains SPT_Runtime and BepInEx), then start the server. It adds two folders:
  SPT_Runtime\user\mods\PouchPotato    the pouches
  BepInEx\plugins\PouchPotato          the F12 settings page

IF YOU HAVE THE SEPARATE POUCH MODS
Before you start the server again, delete these folders from SPT_Runtime\user\mods:
  MagazinePouch, GrenadePouch, PlatePouch, AmmoPouch, AttachmentPouch, MedicalSICC, SnackPack
Your pouches keep their IDs, so the ones you own stay in your stash with their contents.
The separate mods had bigger pouches than the 5 x 5 here. If yours have things in them, empty
them first, or set the old size in config.json before you load your profile.
If one folder is left behind nothing breaks: that mod is used for its pouch, and the
server log tells you which folder to delete.

SETTINGS
There are two places to change them. Both edit the same settings.
  In the game      press F12 and pick Pouch Potato
  In the launcher  open SIC and pick Pouch Potato under Mod pages, then press Save

Each pouch has:
  Enabled             off takes it off the trader and the flea market
  Only one variation  sell one texture instead of all of them (off by default)
  Variation           which texture that is
  Special slots       lets it go in the special slots beside your pockets (off by default,
                      on for Special Items)
  Secure container    lets it, and what it holds, go in secure containers (on by default)
  Weightless contents what is inside weighs nothing, only the pouch itself does (off by default)
  Pouches fit inside  only on Special Items: lets the other pouches go in it, if they fit in
                      special slots themselves (off by default)
  Width, Height       up to 14 wide and 20 tall
  Payment             Roubles, Barter items, or Roubles or barter (Roubles by default)
  Price               in roubles
  Barter items        up to five different ones, each with an amount from 1 to 500
  Trader              Prapor, Therapist, Skier, Peacekeeper, Mechanic, Ragman, Jaeger, Ref or Fence
  Loyalty level       the level you need with that trader to buy them, 1 to 4
  Stock               how many there are until the trader restocks, 1 to 100
  Background colour   Blue, Red, Orange, Olive, Green, Violet, Black or None (plain)

The settings are also in SIC under Configs, Mods, Pouch Potato. That page has no drop-down
menus, so the choices are listed under each box and you type the one you want.

WHEN CHANGES SHOW UP
You never need to restart the server. The headings on each pouch say what to do instead.
Reopen the trader: enabled, variation, payment, price, barter items, trader,
loyalty level and stock.
Restart the game: special slots, secure container, weightless contents, pouches inside, size and
background colour.
On the Configs page, "Apply now" lasts until the server stops. "Save" keeps it.
The F12 page and SIC follow each other, so a change in one shows up in the other.

Pouches you already own always keep working, even if you stop selling them.
Empty your pouches before making them smaller.

TRADERS
You need to have unlocked a trader to buy from them. At every trader except Fence, the pouch is
not on the shelf at all until you have the loyalty level you picked.

STOCK
A trader has 1 of each type of pouch by default, in whichever texture you like. All textures
share the stock: buy one and every texture is out of stock until that trader restocks, when the
time on their card runs out. Roubles and barter items each have their own stock, so with
"Roubles or barter" you can buy one of each. Restarting the server or changing a setting doesn't
refill it, but a higher stock adds the difference. Everyone who plays on the same server shares it.

FENCE
He works like the other traders: his pouches stay on the shelf, and are restocked when the time
on his card runs out. His other things still change every few minutes. You can sell pouches to
him, but he doesn't sell those on. Empty them first, because what is inside is gone as well.
He has two loyalty levels, and level 2 needs 6 scav karma. Levels 3 and 4 count as level 2.
The game never lists his offers on the flea market, so pouches he sells are not there.

BARTER
Traders can take roubles for a pouch, barter items, or either. With "Roubles or barter", the
trader has two offers for each pouch, and you pick one. If you only see one of them, look at the
filter buttons beside the shelf: the one with two arrows hides most offers for money. The trader
wants everything in the list for each pouch, not just one of the items. Leave a slot as None to
not use it.
You can pick any barter item, food or drink that can be sold on the flea market, and Physical
Bitcoin, GP coins and Lega Medals. Dogtags, posters and quest items are not in the list. Click a
category to open it, or type part of a name in the search box.
If a pouch is sold for barter items only, pick at least one. Until then it is not for sale.

SECURE CONTAINER
Every pouch fits in every secure container, empty or full. For that to work, the things a pouch
holds can go straight in as well: ammo and ammo packs, magazines (loaded or not), attachments,
grenades, armour plates, meds, food and drink, barter items, special items.
Each pouch has a switch for this. Off keeps that pouch out, and the original game restrictions
apply to loose items again. Before you turn it off, take the pouch out of your secure container, and
any loose items the original game restricts.
If another mod removes the secure container's filters (SVM and Not So Secure Container can), loose
items go in whatever you pick here.

SPECIAL SLOTS
Off by default, except for Special Items. If you already had the mod, your own settings are kept.
While it is on, the pouch says SPEC in the bottom left corner, like the MS2000 Marker.
A pouch in a special slot, and everything in it, is kept when you die. It stays closed there:
double-click it to open it. Take pouches out of your special slots before you turn this
setting off or uninstall the mod.
If you use Not So Secure Container, its deleteSpecialSlotContents setting has to stay false,
or it empties the special slots when you die.

SPECIAL ITEMS POUCH
It holds any item that fits in your special slots: markers, flares, CMS, Surv12, compass, maps
and so on. That includes every item that a game update or another mod adds to the special slots.
If a mod like SVM lets everything into special slots, this pouch takes everything as well.
Unique quest items that the game keeps in special slots only don't go in, like The Eye, the
Sacred Amulet, the DSP transmitter and story keycards.
Your other pouches from this mod only go in with "Pouches fit inside" on, and "Special slots" on
for the pouch itself. Take them out before you turn either of those off. A Special Items pouch
never fits in another one.

The settings are kept in config.json in the server folder, which you can also edit by
hand. If the server runs on another PC, use SIC: the F12 page can only change a server on
the same PC as the game. What was bought from Fence is kept in fence-stock.json beside it.

UPDATING
Stop the server, close the game and extract the new zip over the old one. Your settings are kept.
From 1.1.0 or older: traders now have 1 of each type of pouch until they restock. To get more,
raise Stock.

UNINSTALL
Take pouches out of your special slots, empty and sell every pouch, then delete both folders.

CREDITS
Based on Snack Pack and S I C C medical by Staid999 (MIT, see LICENSE), with their original
textures. The other textures are new, on the game's S I C C pouch model. Game assets belong
to Battlestate Games. Written with an AI assistant (Claude).
Material scans, all CC0, from Poly Haven: Rough Linen, Brown Leather, Smooth Concrete Floor,
Raw Plank Wall, Brown Planks 09, Plywood, Poly Wool Herringbone, Fabric Leather 01 and 02,
Metal Plate, Metal Plate 02, Blue Metal Plate, Green Metal Rust, Rust Coarse 01, Rusty Metal
03, 04 and 05, Rusty Metal Grid, Rusty Metal Sheet, Rusted Shutter, Corrugated Iron 03,
Crepe Satin and Curly Teddy Natural.
Also the Khronos Flight Helmet sample model (CC0).
Fonts: Rye, Limelight, Kalam, Black Ops One, Lilita One, Archivo Black, Bowlby One, Russo One
and Saira Stencil One (SIL Open Font License), Permanent Marker (Apache License 2.0), DejaVu
Sans, Serif and Mono (Bitstream Vera license) and Liberation Sans Narrow (GPL 2 with font
exception). No font files are included, only lettering in the textures.
The emblems, badges and brands are made up. The warning signs are props for the game,
not real safety signs.
