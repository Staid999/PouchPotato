using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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
[BepInPlugin(Guid, "Pouch Potato", "1.1.0-alpha.1")]
[BepInDependency(F12MenuStyle.MenuGuid, BepInDependency.DependencyFlags.SoftDependency)] // Only so that it loads first.
public sealed class Plugin : BasePlugin
{
    public const string Guid = "com.staid.pouchpotato";

    private sealed record Rows(
        ConfigEntry<bool> Enabled, ConfigEntry<bool> OnlyOne, ConfigEntry<string> Variation, ConfigEntry<int> Width, ConfigEntry<int> Height,
        ConfigEntry<int> Price, ConfigEntry<string> Trader, ConfigEntry<string> Colour,
        ConfigEntry<bool> SpecialSlot, ConfigEntry<int> LoyaltyLevel,
        ConfigEntry<bool> SecureContainer);

    private readonly Dictionary<string, Rows> _rows = new();

    // The size, special slots and secure containers the game is using. It only gets new ones when it starts.
    private readonly Dictionary<string, PouchSettings> _inUse = new();

    // How each setting on the page is put into config.json, and the ones waiting to be.
    private readonly Dictionary<ConfigEntryBase, (string Pouch, Func<PouchSettings, PouchSettings> Put)> _put = new();
    private readonly HashSet<ConfigEntryBase> _changed = new();
    private readonly object _writing = new();
    private string _file;
    private Timer _timer;
    private bool _loading;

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
            StyleMenu();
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

        var number = 1;
        foreach (var pouch in Pouches.All)
        {
            Bind($"{number++:00} {pouch.Title}", pouch);
        }

        if (!connected)
        {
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

        // config.json decides, so edits made by hand show up here too.
        ReadFile();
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
        Log.LogInfo($"Settings page ready. Saving to {_file}");
    }

    // Kept apart, so that a game update that breaks it can't take the settings page with it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void KeepPouchesClosed() => new Harmony(Guid).PatchAll(typeof(ClosedInSpecialSlots));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RefreshTradersAfterChanges(string file)
    {
        FreshStock.ConfigFile = file;
        new Harmony(Guid).PatchAll(typeof(FreshStock));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void StyleMenu() => F12MenuStyle.Enable(new Harmony(Guid));

    private void Bind(string section, PouchType pouch)
    {
        var d = pouch.Default;
        ConfigDescription Live(string text, int order, AcceptableValueBase allowed = null) => Text($"{text}\n{F12MenuStyle.Reopen}", order, allowed);
        ConfigDescription Restart(string text, int order, AcceptableValueBase allowed = null) => Text($"{text}\n{F12MenuStyle.Restart}", order, allowed);
        ConfigDescription Text(string text, int order, AcceptableValueBase allowed) =>
            new(text, allowed, new ConfigurationManagerAttributes { Order = order });

        var rows = _rows[pouch.Key] = new Rows(
            Enabled: Config.Bind(section, "Enabled", d.Enabled, Live(
                $"Sell pouches for {pouch.Holds}. Ones you own keep working when this is off.", 90)),
            OnlyOne: Config.Bind(section, "Only one variation", d.OnlyOneVariation, Live(
                "Sell one texture instead of all of them. Pick it below.", 80)),
            Variation: Config.Bind(section, "Variation", d.Variation, Live(
                "The texture to sell when Only one variation is on.", 70,
                new AcceptableValueList<string>(pouch.Variations))),
            Price: Config.Bind(section, "Price", d.Price, Live(
                "In roubles, for each pouch.", 60)),
            Trader: Config.Bind(section, "Trader", d.Trader, Live(
                "Who sells them. Jaeger has to be unlocked first.", 50,
                new AcceptableValueList<string>(Pouches.Traders))),
            LoyaltyLevel: Config.Bind(section, "Loyalty level", d.LoyaltyLevel, Live(
                "The level you need with that trader to buy them.", 45,
                new AcceptableValueList<int>(Pouches.LoyaltyLevels))),
            SpecialSlot: Config.Bind(section, "Fits in special slots", d.SpecialSlot, Restart(
                "On: pouch is allowed and kept on death. Off: pouch is not allowed. Take it out first.", 40)),
            SecureContainer: Config.Bind(section, "Fits in secure container", d.SecureContainer, Restart(
                "On: pouch and its contents are allowed. Off: pouch not allowed, original game restrictions apply to loose items. Take out anything restricted first.", 35)),
            Width: Config.Bind(section, "Width", d.Width, Restart(
                "Slots across. Empty your pouches before making them smaller.", 30,
                new AcceptableValueRange<int>(1, Pouches.MaxWidth))),
            Height: Config.Bind(section, "Height", d.Height, Restart(
                "Slots down. Empty your pouches before making them smaller.", 20,
                new AcceptableValueRange<int>(1, Pouches.MaxHeight))),
            Colour: Config.Bind(section, "Background colour", d.Colour, Restart(
                "The pouch's background square in your stash.", 10,
                new AcceptableValueList<string>(Pouches.ColourNames))));

        // The descriptions above are for any F12 menu. This is what BetterBepInEx shows instead, like the page in SIC.
        LiveText.SetCard(section, pouch.Title, $"Holds {pouch.Holds}", 
            () => rows.Colour.Value == "None" ? "#6F747C" : Pouches.Swatch(rows.Colour.Value)); // Its real grey can't be seen on this page.
        PouchSettings InUse() => _inUse.GetValueOrDefault(pouch.Key);
        string Slots() => $"{rows.Width.Value * rows.Height.Value} in total";
        const string Smaller = "Empty these pouches before you restart. Things that no longer fit could cause problems.";
        LiveText.Set(rows.Enabled, () => $"Sell pouches for {pouch.Holds}. Ones you own keep working when this is off");
        LiveText.Set(rows.OnlyOne, () => "Sell one texture instead of all of them");
        LiveText.Set(rows.Variation, () => rows.OnlyOne.Value ? "The only texture for sale" : "Turn on Only one variation to choose",
            applies: () => rows.OnlyOne.Value);
        LiveText.Set(rows.Price, () => $"{rows.Price.Value.ToString("N0", CultureInfo.InvariantCulture)} roubles");
        LiveText.Set(rows.Trader, () => rows.Trader.Value == "Jaeger" ? "Jaeger has to be unlocked first" : "Who sells them");
        LiveText.Set(rows.LoyaltyLevel, () => "Needed to buy them");
        LiveText.Set(rows.SpecialSlot, () => Notes.SpecialSlot(rows.SpecialSlot.Value),
            () => InUse()?.SpecialSlot == true && !rows.SpecialSlot.Value
                ? "Take these pouches out of your special slots before you restart." : null);
        LiveText.Set(rows.SecureContainer, () => Notes.SecureContainer(rows.SecureContainer.Value),
            () => InUse()?.SecureContainer == true && !rows.SecureContainer.Value
                ? "Take these pouches out of your secure container before you restart, and any loose items the original game restricts." : null);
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
        Put(rows.SecureContainer, s => s with { SecureContainer = rows.SecureContainer.Value });
        Put(rows.SpecialSlot, s => s with { SpecialSlot = rows.SpecialSlot.Value });
    }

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

        _loading = true;
        try
        {
            foreach (var (key, s) in SettingsFile.Read(_file, problem => Log.LogWarning($"config.json: {problem}")))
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
                rows.LoyaltyLevel.Value = s.LoyaltyLevel;
            }
        }
        catch (Exception e)
        {
            Log.LogError($"Could not read config.json: {e.Message}");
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
