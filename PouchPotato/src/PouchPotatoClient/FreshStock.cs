using System;
using System.Collections.Generic;
using System.IO;
using EFT.Trading;
using HarmonyLib;

namespace PouchPotato.Client;

/// <summary>
/// The game keeps a trader's stock for about 20 seconds before it asks the server for it again. After a change to
/// config.json, from F12, SIC or anywhere else, this makes it ask the next time the trader is opened.
/// </summary>
[HarmonyPatch(typeof(Trader))]
internal static class FreshStock
{
    // The server needs a moment to pick up a change. Stock from before that may still be the old one.
    private static readonly TimeSpan ServerDelay = TimeSpan.FromSeconds(1);

    private static readonly Dictionary<IntPtr, DateTime> LastAsked = new();

    public static string ConfigFile { get; set; }

    /// <summary>Whether stock last asked for at that time could be from before the change.</summary>
    public static bool IsOld(DateTime lastAsked, DateTime changed) => lastAsked < changed + ServerDelay;

    [HarmonyPrefix]
    [HarmonyPatch(nameof(Trader.RefreshAssortment))]
    private static void BeforeRefresh(Trader __instance, ref bool ignoreTimeout) => Check(__instance, ref ignoreTimeout);

    [HarmonyPrefix]
    [HarmonyPatch(nameof(Trader.UpdateAssortment))]
    private static void BeforeUpdate(Trader __instance, ref bool ignoreTimeout) => Check(__instance, ref ignoreTimeout);

    private static void Check(Trader trader, ref bool ignoreTimeout)
    {
        try
        {
            if (LastAsked.TryGetValue(trader.Pointer, out var last) && IsOld(last, File.GetLastWriteTimeUtc(ConfigFile)))
            {
                ignoreTimeout = true;
            }

            LastAsked[trader.Pointer] = DateTime.UtcNow;
        }
        catch (Exception)
        {
            // The game asks again in its own time.
        }
    }
}
