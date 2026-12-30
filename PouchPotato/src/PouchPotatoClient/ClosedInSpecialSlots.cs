using System;
using System.Collections.Generic;
using System.Linq;
using EFT.InventoryLogic;
using EFT.UI.DragAndDrop;
using HarmonyLib;

namespace PouchPotato.Client;

/// <summary>
/// The game lays out everything inside a container in a special slot beside it, like a rig. Pouches stay closed
/// instead, and open with a double-click like they do in the stash.
/// </summary>
// Not TryShowSearchableItemView: the game's build merged that into ShowContent, so nothing calls it and a patch on it
// never runs. A special slot is the only one of these slots that takes a pouch, so checking the item is enough.
[HarmonyPatch(typeof(SearchableSlotView), nameof(SearchableSlotView.ShowContent))]
internal static class ClosedInSpecialSlots
{
    private static readonly HashSet<string> PouchIds =
        Looks.ByPouch.Values.SelectMany(looks => looks).Select(look => look.PouchId).ToHashSet();

    private static bool Prefix(Item item)
    {
        try
        {
            return item == null || !PouchIds.Contains(item.StringTemplateId);
        }
        catch (Exception)
        {
            return true; // Let the game do what it always does.
        }
    }
}
