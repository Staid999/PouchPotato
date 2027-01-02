using System;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using PouchPotato.Shared;

namespace PouchPotato.Client;

/// <summary>
/// The SPEC in the corner of an item's square is a small picture of its own, apart from the background colour. The game
/// only has it for some kinds of items, so for a pouch that fits in special slots it is told to draw what an MS2000
/// Marker gets. The server marks those pouches, so it also works when the server is on another PC.
/// </summary>
[HarmonyPatch(typeof(ItemViewStats), nameof(ItemViewStats.SetItemIcon))]
internal static class SpecLabel
{
    private const string Marker = "5991b51486f77447b112d44f";

    private static Item _marker; // Made once, and never in anyone's inventory.

    private static void Prefix(ref Item item)
    {
        try
        {
            if (Pouches.FitsSpecialSlots(item?.Template?.Name))
            {
                _marker ??= Singleton<ItemFactory>.Instance.CreateItem("6b193c5e7a2d4f9081c6eff1", Marker, null);
                item = _marker ?? item;
            }
        }
        catch (Exception)
        {
            // The pouch is shown without it.
        }
    }
}
