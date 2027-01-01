using System;
using EFT.InventoryLogic;
using HarmonyLib;
using PouchPotato.Shared;

namespace PouchPotato.Client;

/// <summary>
/// The game adds up the weight of a container and everything in it. A pouch that the server marked as weightless only
/// counts itself. That comes from the server and not from config.json, so it also works when the server is on another PC.
/// </summary>
[HarmonyPatch(typeof(ContainerCollection), nameof(ContainerCollection.TotalWeight), MethodType.Getter)]
internal static class WeightlessContents
{
    private static void Postfix(ContainerCollection __instance, ref float __result)
    {
        try
        {
            if (__instance.Template?.Name == Pouches.WeightlessName)
            {
                __result = __instance.Weight;
            }
        }
        catch (Exception)
        {
            // The game's own total stays.
        }
    }
}
