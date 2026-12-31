using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EFT.Trading;
using EFT.UI;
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

    // When the game last asked for each trader's stock.
    private static readonly Dictionary<IntPtr, DateTime> LastAsked = new();

    /// <summary>Where config.json is. The time it was last saved is the time of the last change.</summary>
    public static string ConfigFile { get; set; }

    /// <summary>Whether stock last asked for at that time could be from before the change.</summary>
    public static bool IsOld(DateTime lastAsked, DateTime changed) => lastAsked < changed + ServerDelay;

    /// <summary>Whether this trader's stock could be from before the last change.</summary>
    public static bool IsOld(Trader trader) =>
        LastAsked.TryGetValue(trader.Pointer, out var last) && IsOld(last, File.GetLastWriteTimeUtc(ConfigFile));

    [HarmonyPrefix]
    [HarmonyPatch(nameof(Trader.RefreshAssortment))]
    private static void BeforeRefresh(Trader __instance, ref bool ignoreTimeout) => AskAgainIfOld(__instance, ref ignoreTimeout);

    [HarmonyPrefix]
    [HarmonyPatch(nameof(Trader.UpdateAssortment))]
    private static void BeforeUpdate(Trader __instance, ref bool ignoreTimeout) => AskAgainIfOld(__instance, ref ignoreTimeout);

    // Ignoring the timeout makes the game ask the server now, instead of using the stock it has.
    private static void AskAgainIfOld(Trader trader, ref bool ignoreTimeout)
    {
        try
        {
            var isOld = IsOld(trader);
            LastAsked[trader.Pointer] = DateTime.UtcNow;
            if (isOld)
            {
                ignoreTimeout = true;
                FreshShelf.Asked(trader.Pointer, FreshShelf.Offers(trader));
            }
        }
        catch (Exception)
        {
            // The game asks again in its own time.
        }
    }
}

/// <summary>
/// Opening a trader does not get as far as asking for stock if that was done in the last 20 seconds. After a change to
/// config.json this makes the game think it was longer ago.
/// </summary>
[HarmonyPatch(typeof(TraderScreensGroup), nameof(TraderScreensGroup.SelectTrader))]
internal static class FreshOnOpening
{
    [HarmonyPrefix]
    private static void BeforeOpening(Trader __0)
    {
        try
        {
            if (FreshStock.IsOld(__0))
            {
                __0._lastAssortmentUpdate = new Il2CppSystem.DateTime();
            }
        }
        catch (Exception)
        {
            // The game asks again in its own time.
        }
    }
}

/// <summary>
/// When new stock arrives, the game only draws the shelf again if the items on it look different. A pouch sold for roubles and
/// the same one sold for barter items look the same to it, so the old ones would stay there until another trader is opened.
/// </summary>
[HarmonyPatch(typeof(TraderDealScreen), nameof(TraderDealScreen.AssortmentUpdatedHandler))]
internal static class FreshShelf
{
    // What each trader still had when new stock was asked for.
    private static readonly Dictionary<IntPtr, string> OffersBefore = new();

    /// <summary>Remembers the pouches a trader had when new stock was asked for.</summary>
    public static void Asked(IntPtr trader, string offers) => OffersBefore[trader] = offers;

    /// <summary>True once, when the stock that was asked for is there and has other pouches in it.</summary>
    public static bool HasNew(IntPtr trader, string offers) =>
        OffersBefore.TryGetValue(trader, out var before) && before != offers && OffersBefore.Remove(trader);

    /// <summary>The pouches a trader has. Each way to buy one has its own ID.</summary>
    public static string Offers(Trader trader)
    {
        if (trader.CurrentAssortment is not { _schemes: { } costs })
        {
            return "";
        }

        return string.Join(' ', Looks.ByPouch.Values.SelectMany(looks => looks)
            .SelectMany(look => new[] { look.OfferId, look.BarterOfferId }).Where(id => costs.ContainsKey(id)));
    }

    [HarmonyPrefix]
    private static void BeforeDrawing(TraderDealScreen __instance)
    {
        try
        {
            if (__instance._trader is { } trader && HasNew(trader.Pointer, Offers(trader)))
            {
                __instance._traderContentHashSum = 0; // How the shelf looked. This makes the game draw it again.
            }
        }
        catch (Exception)
        {
            // The shelf is right the next time the trader is opened.
        }
    }
}
