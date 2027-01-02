using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using PouchPotato.Shared;

namespace PouchPotato.Client;

// The game has classes with these names as well.
using Paths = BepInEx.Paths;
using Timer = System.Threading.Timer;

/// <summary>
/// Puts the mod's settings on the F12 page. It edits config.json in the server mod's folder. The server watches that file, and SIC edits it too.
/// </summary>
[BepInPlugin(Guid, "Pouch Potato", "1.3.0-alpha.1")]
[BepInDependency(F12MenuStyle.MenuGuid, BepInDependency.DependencyFlags.SoftDependency)] // Only so that it loads first.
public sealed class Plugin : BasePlugin
{
    public const string Guid = "com.staid.pouchpotato";

    /// <summary>One pouch's settings on the page.</summary>
    private sealed record Rows(
        ConfigEntry<bool> Enabled, ConfigEntry<bool> OnlyOne, ConfigEntry<string> Variation, ConfigEntry<int> Width, ConfigEntry<int> Height,
        ConfigEntry<int> Price, ConfigEntry<string> Trader, ConfigEntry<string> Colour,
        ConfigEntry<bool> SpecialSlot, ConfigEntry<int> LoyaltyLevel, ConfigEntry<int> Stock,
        ConfigEntry<bool> SecureContainer, ConfigEntry<bool> Weightless, ConfigEntry<bool> PouchesInside, // Null for all but one pouch.
        ConfigEntry<string> Payment, (ConfigEntry<string> Item, ConfigEntry<int> Amount)[] Barter)
    {
        public BarterList BarterNow => new(Barter.Select(b => new BarterItem(b.Item.Value, b.Amount.Value)));
    }

    private readonly Dictionary<string, Rows> _rows = new();

    // The size, special slots and secure containers the game is using. It only gets new ones when it starts.
    private readonly Dictionary<string, PouchSettings> _inUse = new();

    private static readonly AcceptableValueBase BarterChoices = new LongList(BarterGoods.Names);

    /// <summary>A list that isn't written out in full above every setting that uses it in the .cfg file.</summary>
    private sealed class LongList(string[] names) : AcceptableValueList<string>(names)
    {
        public override string ToDescriptionString() => $"# One of {AcceptableValues.Length} names. Pick one on the F12 page.";
    }

    // How each setting on the page is put into config.json, and the ones waiting to be.
    private readonly Dictionary<ConfigEntryBase, (string Pouch, Func<PouchSettings, PouchSettings> Put)> _put = new();
    private readonly HashSet<ConfigEntryBase> _changed = new();
    private readonly object _writing = new(); // Only one write at a time.
    private string _file;
    private DateTime _seen; // When config.json was last saved, at the last look.
    private Timer _timer;
    private bool _loading; // Values are coming from config.json, so they don't have to be saved to it.

    public override void Load()
    {
        try
        {
            KeepPouchesClosed();
        }
        catch (Exception e)
        {
            Log.LogWarning($"Pouches in special slots will show their contents beside the slot: {e.Message}");
        }

        try
        {
            MakeContentsWeightless();
        }
        catch (Exception e)
        {
            Log.LogWarning($"Weightless contents will not work: {e.Message}");
        }

        try
        {
            LabelPouches();
        }
        catch (Exception e)
        {
            Log.LogWarning($"Pouches that fit in special slots will not say SPEC in their corner: {e.Message}");
        }

        try
        {
            StyleMenu(problem => Log.LogWarning($"The F12 page may look wrong: {problem}"));
        }
        catch (Exception e)
        {
            Log.LogWarning($"The F12 page will be plainer than usual: {e.Message}");
        }

        var folder = Path.Combine(Paths.GameRootPath, "SPT_Runtime", "user", "mods", "PouchPotato");
        _file = Path.Combine(folder, "config.json");
        var connected = Directory.Exists(folder);

        var note = Config.Bind("00 Read me first", "Applying changes", "The server never needs a restart", new ConfigDescription(
            connected
                ? "Changes save by themselves. Each setting says what to do to see them. The same settings are in SIC, in the launcher, under Mod pages."
                : "The Pouch Potato server mod was not found on this PC, so changes here do nothing. Install it in SPT_Runtime\\user\\mods, or edit config.json on the PC that runs the server.",
            null, new ConfigurationManagerAttributes { ReadOnly = true, HideDefaultButton = true }));
        note.Value = (string)note.DefaultValue; // Not the wording an older version saved.
        if (connected)
        {
            LiveText.Set(note, () => "Changes save by themselves. The headings on each pouch say what to do to see them. The same settings are in SIC, in the launcher, under Mod pages.");
        }

        // Otherwise the whole .cfg file would be written again for every setting that is added or read.
        Config.SaveOnConfigSet = false;
        var number = 1;
        foreach (var pouch in Pouches.All)
        {
            Bind($"{number++:00} {pouch.Title}", pouch);
        }

        if (!connected)
        {
            SaveFromNowOn();
            Log.LogWarning($"Server mod not found at {folder}. The settings on the F12 page will have no effect.");
            return;
        }

        try
        {
            RefreshTradersAfterChanges(_file);
        }
        catch (Exception e)
        {
            Log.LogWarning($"Traders can take 20 seconds to show a change: {e.Message}");
        }

        try
        {
            RedrawShelves();
        }
        catch (Exception e)
        {
            Log.LogWarning($"A trader may have to be opened twice to show a change: {e.Message}");
        }

        try
        {
            RefreshAfterBuying();
        }
        catch (Exception e)
        {
            Log.LogWarning($"Other textures can look in stock for 20 seconds after one is sold out: {e.Message}");
        }

        // config.json decides, so edits made by hand show up here too.
        ReadFile();
        SaveFromNowOn();
        foreach (var pouch in Pouches.All)
        {
            _inUse[pouch.Key] = Current(pouch);
        }

        _timer = new Timer(_ => WriteFile(), null, Timeout.Infinite, Timeout.Infinite);
        Config.SettingChanged += (_, change) =>
        {
            if (_loading || !_put.ContainsKey(change.ChangedSetting))
            {
                return;
            }

            lock (_changed)
            {
                _changed.Add(change.ChangedSetting);
            }

            // Dragging a slider changes its value many times a second, so wait for it to settle.
            var isSlider = change.ChangedSetting.Description.AcceptableValues is AcceptableValueRange<int>;
            _timer.Change(isSlider ? 400 : 50, Timeout.Infinite);
        };

        // Closing the game within that moment must not lose the change.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => WriteFile();
        try
        {
            FollowFile();
        }
        catch (Exception e)
        {
            Log.LogWarning($"Changes made in SIC will not show on the F12 page until the game restarts: {e.Message}");
        }

        Log.LogInfo($"Settings page ready. Saving to {_file}");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void FollowFile()
    {
        SettingsFollower.Look = ReadIfChanged;
        AddComponent<SettingsFollower>();
    }

    // Writes the .cfg file once, now that every setting is in it, and then after each change.
    private void SaveFromNowOn()
    {
        Config.Save();
        Config.SaveOnConfigSet = true;
    }

    // Kept apart, so that a game update that breaks it can't take the settings page with it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void KeepPouchesClosed() => new Harmony(Guid).PatchAll(typeof(ClosedInSpecialSlots));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void MakeContentsWeightless() => new Harmony(Guid).PatchAll(typeof(WeightlessContents));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void LabelPouches() => new Harmony(Guid).PatchAll(typeof(SpecLabel));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RefreshTradersAfterChanges(string file)
    {
        FreshStock.ConfigFile = file;
        var harmony = new Harmony(Guid);
        harmony.PatchAll(typeof(FreshStock));
        harmony.PatchAll(typeof(FreshOnOpening));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RedrawShelves() => new Harmony(Guid).PatchAll(typeof(FreshShelf));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RefreshAfterBuying()
    {
        var harmony = new Harmony(Guid);
        harmony.PatchAll(typeof(FreshAfterBuying));
        harmony.PatchAll(typeof(FreshWhenBought));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void StyleMenu(Action<string> problem) => F12MenuStyle.Enable(new Harmony($"{Guid}.f12"), problem);

    // Adds one pouch's settings to the page, with their text and how each of them is saved.
    private void Bind(string section, PouchType pouch)
    {
        var d = pouch.Default;
        ConfigDescription Live(string text, int order, AcceptableValueBase allowed = null) => Text($"{text}\n{F12MenuStyle.Reopen}", order, allowed);
        ConfigDescription Restart(string text, int order, AcceptableValueBase allowed = null) => Text($"{text}\n{F12MenuStyle.Restart}", order, allowed);
        ConfigDescription Text(string text, int order, AcceptableValueBase allowed) =>
            new(text, allowed, new ConfigurationManagerAttributes { Order = order, ShowRangeAsPercent = false }); // The menu would show 1 to 100 as 0% to 100%.

        var rows = _rows[pouch.Key] = new Rows(
            Enabled: Config.Bind(section, "Enabled", d.Enabled, Live(
                $"Sell this pouch. {Notes.Holds(pouch)}. Ones you own keep working when this is off.", 900)),
            OnlyOne: Config.Bind(section, "Only one variation", d.OnlyOneVariation, Live(
                "Sell one texture instead of all of them. Pick it below.", 800)),
            Variation: Config.Bind(section, "Variation", d.Variation, Live(
                "The texture to sell when Only one variation is on.", 700,
                new AcceptableValueList<string>(pouch.Variations))),
            Payment: Config.Bind(section, "Payment", d.Payment, Live(
                "What traders take for one: roubles, all of the barter items below, or either. With either, you choose when you buy.", 650,
                new AcceptableValueList<string>(Payments.Names))),
            Price: Config.Bind(section, "Price", d.Price, Live(
                "In roubles, for each pouch.", 640)),
            Barter: [.. Enumerable.Range(0, BarterList.Slots).Select(slot => (
                Config.Bind(section, $"Barter item {slot + 1}", d.Barter[slot].Item, Live(
                    "Something the trader wants for each pouch, or None.", 629 - (2 * slot),
                    BarterChoices)),
                Config.Bind(section, $"Barter amount {slot + 1}", d.Barter[slot].Amount, Live(
                    "How many of that item.", 628 - (2 * slot),
                    new AcceptableValueRange<int>(1, BarterList.MaxAmount)))))],
            Trader: Config.Bind(section, "Trader", d.Trader, Live(
                "Who sells them. Apart from Therapist, Ragman and Fence, they have to be unlocked first. Fence's offers are not on the flea market.", 500,
                new AcceptableValueList<string>(Pouches.Traders))),
            LoyaltyLevel: Config.Bind(section, "Loyalty level", d.LoyaltyLevel, Live(
                "The level you need with that trader to buy them. Fence has 2, so 3 and 4 count as 2.", 450,
                new AcceptableValueList<int>(Pouches.LoyaltyLevels))),
            Stock: Config.Bind(section, "Stock", d.Stock, Live(
                "How many the trader has until he restocks, all textures together. Roubles and barter items each have their own stock.", 425,
                new AcceptableValueRange<int>(1, Pouches.MaxStock))),
            SpecialSlot: Config.Bind(section, "Fits in special slots", d.SpecialSlot, Restart(
                "On: pouch is allowed, kept on death and marked SPEC. Off: pouch is not allowed. Take it out first.", 400)),
            SecureContainer: Config.Bind(section, "Fits in secure container", d.SecureContainer, Restart(
                "On: pouch and its contents are allowed. Off: pouch not allowed, original game restrictions apply to loose items. Take out anything restricted first.", 350)),
            Weightless: Config.Bind(section, "Weightless contents", d.Weightless, Restart(
                "On: what is inside weighs nothing. The pouch itself keeps its own weight.", 325)),
            PouchesInside: pouch.Key != Pouches.Special ? null : Config.Bind(section, "Pouches fit inside", d.PouchesInside, Restart(
                "On: your other pouches can go inside, if they fit in special slots. Off: they can't. Take them out first.", 312)),
            Width: Config.Bind(section, "Width", d.Width, Restart(
                "Slots across. Empty your pouches before making them smaller.", 300,
                new AcceptableValueRange<int>(1, Pouches.MaxWidth))),
            Height: Config.Bind(section, "Height", d.Height, Restart(
                "Slots down. Empty your pouches before making them smaller.", 200,
                new AcceptableValueRange<int>(1, Pouches.MaxHeight))),
            Colour: Config.Bind(section, "Background colour", d.Colour, Restart(
                "The pouch's background square in your stash.", 100,
                new AcceptableValueList<string>(Pouches.ColourNames))));

        // The descriptions above are for any F12 menu. This is what BetterBepInEx shows instead, like the page in SIC.
        LiveText.SetCard(section, pouch.Title, Notes.Holds(pouch),
            () => rows.Colour.Value == "None" ? "#6F747C" : Pouches.Swatch(rows.Colour.Value)); // Its real grey can't be seen on this page.
        PouchSettings InUse() => _inUse.GetValueOrDefault(pouch.Key);
        string Slots() => $"{rows.Width.Value * rows.Height.Value} in total";
        const string Smaller = "Empty these pouches before you restart. Things that no longer fit could cause problems.";
        LiveText.Set(rows.Enabled, () => $"Sell pouches for {pouch.Holds}. Ones you own keep working when this is off");
        LiveText.Set(rows.OnlyOne, () => "Sell one texture instead of all of them");
        LiveText.Set(rows.Variation, () => rows.OnlyOne.Value ? "The only texture for sale" : "Turn on Only one variation to choose",
            applies: () => rows.OnlyOne.Value);
        LiveText.Set(rows.Payment, () => Notes.Payment(rows.Payment.Value),
            () => rows.Enabled.Value ? Notes.NoBarterItems(rows.Payment.Value, rows.BarterNow.Chosen.Any()) : null);
        LiveText.Set(rows.Price, () => $"{rows.Price.Value.ToString("N0", CultureInfo.InvariantCulture)} roubles",
            applies: () => Payments.TakesRoubles(rows.Payment.Value));
        LiveText.SetList(new LiveText.PairList(
            [.. rows.Barter.Select(b => ((ConfigEntryBase)b.Item, (ConfigEntryBase)b.Amount))],
            () => Payments.TakesBarter(rows.Payment.Value),
            line => rows.Barter[line].Item.Value != BarterGoods.None,
            line => Payments.TakesBarter(rows.Payment.Value) && rows.Barter[line].Item.Value != BarterGoods.None
                ? $"Trader wants {rows.Barter[line].Amount.Value} x {rows.Barter[line].Item.Value}" : "Not used"));
        LiveText.Set(rows.Trader, () => Notes.Trader(rows.Trader.Value));
        LiveText.Set(rows.LoyaltyLevel, () => Notes.LoyaltyLevel(rows.Trader.Value, rows.LoyaltyLevel.Value));
        LiveText.Set(rows.Stock, () => Notes.Stock(rows.Trader.Value, rows.Stock.Value, rows.Payment.Value));
        LiveText.Set(rows.SpecialSlot, () => Notes.SpecialSlot(rows.SpecialSlot.Value),
            () => InUse()?.SpecialSlot == true && !rows.SpecialSlot.Value
                ? Notes.TakeOutOfSpecialSlots(pouch.Key, _inUse.GetValueOrDefault(Pouches.Special)?.PouchesInside == true, "restart") : null);
        LiveText.Set(rows.SecureContainer, () => Notes.SecureContainer(rows.SecureContainer.Value),
            () => InUse()?.SecureContainer == true && !rows.SecureContainer.Value
                ? "Take these pouches out of your secure container before you restart, and any loose items the original game restricts." : null);
        LiveText.Set(rows.Weightless, () => Notes.Weightless(rows.Weightless.Value));
        if (rows.PouchesInside is { } inside)
        {
            LiveText.Set(inside, () => Notes.PouchesInside(inside.Value),
                () => InUse()?.PouchesInside == true && !inside.Value ? "Take your other pouches out of this one before you restart." : null);
            Put(inside, s => s with { PouchesInside = inside.Value });
        }

        LiveText.Set(rows.Width, () => $"Slots across, {Slots()}", () => rows.Width.Value < InUse()?.Width ? Smaller : null);
        LiveText.Set(rows.Height, () => $"Slots down, {Slots()}", () => rows.Height.Value < InUse()?.Height ? Smaller : null);
        LiveText.Set(rows.Colour, () => "The pouch's background square in your stash");

        void Put(ConfigEntryBase entry, Func<PouchSettings, PouchSettings> put) => _put[entry] = (pouch.Key, put);
        Put(rows.Enabled, s => s with { Enabled = rows.Enabled.Value });
        Put(rows.OnlyOne, s => s with { OnlyOneVariation = rows.OnlyOne.Value });
        Put(rows.Variation, s => s with { Variation = rows.Variation.Value });
        Put(rows.Width, s => s with { Width = rows.Width.Value });
        Put(rows.Height, s => s with { Height = rows.Height.Value });
        Put(rows.Price, s => s with { Price = Math.Clamp(rows.Price.Value, 1, Pouches.MaxPrice) });
        Put(rows.Trader, s => s with { Trader = rows.Trader.Value });
        Put(rows.Colour, s => s with { Colour = rows.Colour.Value });
        Put(rows.LoyaltyLevel, s => s with { LoyaltyLevel = rows.LoyaltyLevel.Value });
        Put(rows.Stock, s => s with { Stock = rows.Stock.Value });
        Put(rows.SecureContainer, s => s with { SecureContainer = rows.SecureContainer.Value });
        Put(rows.Weightless, s => s with { Weightless = rows.Weightless.Value });
        Put(rows.SpecialSlot, s => s with { SpecialSlot = rows.SpecialSlot.Value });
        Put(rows.Payment, s => s with { Payment = rows.Payment.Value });
        for (var i = 0; i < rows.Barter.Length; i++)
        {
            var slot = i;
            var (item, amount) = rows.Barter[slot];
            item.SettingChanged += (_, _) =>
            {
                if (!_loading && item.Value == BarterGoods.None)
                {
                    amount.Value = 1; // It can't be seen or changed now, and the next item should not start with it.
                }
            };
            Put(item, s => s with { Barter = s.Barter.With(slot, s.Barter[slot] with { Item = item.Value }) });
            Put(amount, s => s with { Barter = s.Barter.With(slot, s.Barter[slot] with { Amount = amount.Value }) });
        }
    }

    // What the page shows for one pouch at the moment.
    private PouchSettings Current(PouchType pouch)
    {
        var settings = pouch.Default;
        foreach (var (key, put) in _put.Values)
        {
            settings = key == pouch.Key ? put(settings) : settings;
        }

        return settings;
    }

    private void ReadFile()
    {
        if (!File.Exists(_file))
        {
            return; // The server writes it the first time it starts.
        }

        try
        {
            _seen = File.GetLastWriteTimeUtc(_file);
            Show(SettingsFile.Read(_file, problem => Log.LogWarning($"config.json: {problem}")));
        }
        catch (Exception e)
        {
            Log.LogError($"Could not read config.json: {e.Message}");
        }
    }

    // Shows what was changed in SIC or by hand while the game is running. Not while changes made here are waiting to be saved.
    private void ReadIfChanged()
    {
        var saved = File.GetLastWriteTimeUtc(_file);
        if (saved == _seen || !File.Exists(_file) || !Monitor.TryEnter(_writing))
        {
            return;
        }

        try
        {
            lock (_changed)
            {
                if (_changed.Count > 0)
                {
                    return;
                }
            }

            var settings = SettingsFile.Read(_file, problem => Log.LogWarning($"config.json: {problem}"));
            Config.SaveOnConfigSet = false; // Once at the end is enough.
            Show(settings);
            Config.Save();
            _seen = saved;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Being saved at this moment. The next look gets it.
        }
        catch (Exception)
        {
            _seen = saved; // Damaged. The page stays as it is until the file is saved again.
        }
        finally
        {
            Config.SaveOnConfigSet = true;
            Monitor.Exit(_writing);
        }
    }

    // Puts these on the page, without saving them again.
    private void Show(Dictionary<string, PouchSettings> settings)
    {
        _loading = true;
        try
        {
            foreach (var (key, s) in settings)
            {
                var rows = _rows[key];
                rows.Enabled.Value = s.Enabled;
                rows.OnlyOne.Value = s.OnlyOneVariation;
                rows.Variation.Value = s.Variation;
                rows.Width.Value = s.Width;
                rows.Height.Value = s.Height;
                rows.Price.Value = s.Price;
                rows.Trader.Value = s.Trader;
                rows.Colour.Value = s.Colour;
                rows.SpecialSlot.Value = s.SpecialSlot;
                rows.SecureContainer.Value = s.SecureContainer;
                rows.Weightless.Value = s.Weightless;
                if (rows.PouchesInside is { } inside)
                {
                    inside.Value = s.PouchesInside;
                }

                rows.LoyaltyLevel.Value = s.LoyaltyLevel;
                rows.Stock.Value = s.Stock;
                rows.Payment.Value = s.Payment;
                for (var i = 0; i < rows.Barter.Length; i++)
                {
                    (rows.Barter[i].Item.Value, rows.Barter[i].Amount.Value) = (s.Barter[i].Item, s.Barter[i].Amount);
                }
            }
        }
        finally
        {
            _loading = false;
        }
    }

    // Only what was changed here is written, so anything changed in SIC since the game started stays as it is.
    private void WriteFile()
    {
        lock (_writing)
        {
            ConfigEntryBase[] changed;
            lock (_changed)
            {
                changed = [.. _changed];
                _changed.Clear();
            }

            if (changed.Length == 0)
            {
                return;
            }

            try
            {
                var settings = ReadForWriting();
                foreach (var entry in changed)
                {
                    var (pouch, put) = _put[entry];
                    settings[pouch] = put(settings[pouch]);
                }

                SettingsFile.Write(_file, settings);
                Log.LogInfo("Settings saved.");
            }
            catch (Exception e)
            {
                lock (_changed)
                {
                    _changed.UnionWith(changed); // Tried again with the next change, or when the game closes.
                }

                Log.LogError($"Could not save the settings to {_file}: {e.Message}");
            }
        }
    }

    // What is in config.json now, to put the changes in.
    private Dictionary<string, PouchSettings> ReadForWriting()
    {
        try
        {
            return SettingsFile.Read(_file, _ => { });
        }
        catch (Exception e) when (e is FileNotFoundException or not (IOException or UnauthorizedAccessException))
        {
            // Missing or damaged. This page has a full set of settings to replace it with.
            var settings = SettingsFile.Defaults();
            foreach (var (pouch, put) in _put.Values)
            {
                settings[pouch] = put(settings[pouch]);
            }

            return settings;
        }
    }
}
