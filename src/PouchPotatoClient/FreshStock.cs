using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EFT.Trading;
using EFT.UI;
using HarmonyLib;

namespace PouchPotato.Client;

// The game has its own kind.
using Task = Il2CppSystem.Threading.Tasks.Task;

/// <summary>
/// The game keeps a trader's stock for about 20 seconds before it asks the server for it again. After a change to
/// config.json, from F12, SIC or anywhere else, or after a pouch is bought, this makes it ask the next time the trader is opened.
/// </summary>
[HarmonyPatch(typeof(Trader))]
internal static class FreshStock
{
    // The server needs a moment to pick up a change. Stock from before that may still be the old one.
    private static readonly TimeSpan ServerDelay = TimeSpan.FromSeconds(1);

    // When the game last asked for each trader's stock.
    private static readonly Dictionary<IntPtr, DateTime> LastAsked = new();

    // When a pouch was last bought from each trader.
    private static readonly Dictionary<IntPtr, DateTime> LastBought = new();

    /// <summary>Remembers that a pouch was just bought from this trader.</summary>
    public static void Bought(IntPtr trader) => LastBought[trader] = DateTime.UtcNow;

    /// <summary>Where config.json is. The time it was last saved is the time of the last change.</summary>
    public static string ConfigFile { get; set; }

    /// <summary>Whether stock last asked for at that time could be from before the change.</summary>
    public static bool IsOld(DateTime lastAsked, DateTime changed) => lastAsked < changed + ServerDelay;

    /// <summary>Whether this trader's stock could be from before the last change.</summary>
    public static bool IsOld(Trader trader) =>
        LastAsked.TryGetValue(trader.Pointer, out var last)
        && (IsOld(last, File.GetLastWriteTimeUtc(ConfigFile)) || (LastBought.TryGetValue(trader.Pointer, out var bought) && IsOld(last, bought)));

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
    // New stock is there well within this. The number of pouches in it may be all that changed, so it is always drawn again.
    private static readonly TimeSpan Arrives = TimeSpan.FromSeconds(5);

    // What each trader still had when new stock was asked for, and when that was.
    private static readonly Dictionary<IntPtr, (string Offers, DateTime At)> Before = new();

    /// <summary>Remembers the pouches a trader had when new stock was asked for.</summary>
    public static void Asked(IntPtr trader, string offers) => Before[trader] = (offers, DateTime.UtcNow);

    /// <summary>True if the stock that was asked for could be there now. If that takes long, true once it has other pouches in it.</summary>
    public static bool HasNew(IntPtr trader, string offers) =>
        Before.TryGetValue(trader, out var before)
        && (DateTime.UtcNow - before.At < Arrives || (before.Offers != offers && Before.Remove(trader)));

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

/// <summary>
/// Every texture of a pouch takes from the same stock, so buying one changes the others. The game only counts down the one
/// that was bought. This makes it ask the trader for the rest.
/// </summary>
// Not the deal button's OnDealButtonClickAsync: the game's build merged that into OnDealButtonClick, so a patch on it never runs.
[HarmonyPatch(typeof(Assortment), nameof(Assortment.Purchase))]
internal static class FreshAfterBuying
{
    private static readonly TimeSpan LongEnough = TimeSpan.FromSeconds(10);

    // The server needs a moment to take it off the other offers.
    private static readonly TimeSpan ServerDelay = TimeSpan.FromMilliseconds(200);

    private static readonly HashSet<string> PouchIds =
        Looks.ByPouch.Values.SelectMany(looks => looks).Select(look => look.PouchId).ToHashSet();

    private static Trader _trader;
    private static Task _purchase;
    private static DateTime _since;
    private static bool _isDone;

    [HarmonyPrefix]
    private static void BeforeBuying(Assortment __instance, out bool __state)
    {
        try
        {
            __state = __instance.SelectedItem is { } item && PouchIds.Contains(item.StringTemplateId);
        }
        catch (Exception)
        {
            __state = false;
        }
    }

    [HarmonyPostfix]
    private static void AfterBuying(Assortment __instance, Task __result, bool __state)
    {
        try
        {
            if (__state && __instance._trader is { } trader)
            {
                FreshStock.Bought(trader.Pointer);
                (_trader, _purchase, _since, _isDone) = (trader, __result, DateTime.UtcNow, false);
            }
        }
        catch (Exception)
        {
            // The game asks again in its own time.
        }
    }

    /// <summary>The trader to ask for new stock now, or null. Gives each purchase once, when it is done.</summary>
    public static Trader Due()
    {
        if (_trader is null)
        {
            return null;
        }

        var now = DateTime.UtcNow;
        if (!_isDone)
        {
            _isDone = _purchase is null || _purchase.IsCompleted;
            _since = _isDone ? now : _since;
        }

        if (now - _since < (_isDone ? ServerDelay : LongEnough))
        {
            return null;
        }

        var trader = _trader;
        (_trader, _purchase) = (null, null);
        return trader;
    }
}

/// <summary>Runs on every frame that a trader is open, so that the game is asked at a safe time.</summary>
[HarmonyPatch(typeof(TraderDealScreen), nameof(TraderDealScreen.Update))]
internal static class FreshWhenBought
{
    [HarmonyPostfix]
    private static void EveryFrame()
    {
        try
        {
            if (FreshAfterBuying.Due() is { } trader)
            {
                FreshStock.Bought(trader.Pointer);
                trader.RefreshAssortment(true, true);
            }
        }
        catch (Exception)
        {
            // The game asks again in its own time.
        }
    }
}
