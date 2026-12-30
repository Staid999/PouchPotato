#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

namespace PouchPotato.Shared;

// Used by both halves of the mod, so the F12 page and the server always agree on names, limits and defaults.

/// <summary>What a player can change about one type of pouch.</summary>
public sealed record PouchSettings(
    bool Enabled, bool OnlyOneVariation, string Variation, int Width, int Height, int Price, string Trader, string Colour,
    bool SpecialSlot = true, int LoyaltyLevel = 1, bool SecureContainer = true);

/// <summary>One type of pouch. Key is its name in config.json. Variations are in the same order as its looks.</summary>
public sealed record PouchType(string Key, string Title, string Holds, string[] Variations, PouchSettings Default);

public static class Pouches
{
    public const int MaxWidth = 14;
    public const int MaxHeight = 20;
    public const int MaxPrice = 100_000_000;

    /// <summary>Every trader here has these.</summary>
    public static readonly int[] LoyaltyLevels = [1, 2, 3, 4];
    public const int MaxLoyaltyLevel = 4;

    /// <summary>In the order they are listed in the menu and in config.json.</summary>
    public static readonly IReadOnlyList<PouchType> All =
    [
        new("magazines", "Magazines", "magazines",
            ["Coyote", "Black, Steel Nameplate", "Black, Fully Armoured", "Woodland Camo", "Coyote, Leather and Brass", "Woodland Camo, Fully Kitted"],
            new(true, false, "Coyote", 5, 5, 2_000_000, "Peacekeeper", "Violet")),
        new("grenades", "Grenades", "grenades and other throwables",
            ["Ranger Green", "M67 Markings", "Cold War Rubber", "Winter Camo", "Explosive Hazard", "Ukrainian Hazard"],
            new(true, false, "Ranger Green", 5, 5, 2_000_000, "Prapor", "Green")),
        new("plates", "Ballistic plates", "armour plates",
            ["Shot At", "Knight Armour", "Samurai Armour", "Paint Splatter", "Mech Armour", "Scrap Metal"],
            new(true, false, "Shot At", 5, 5, 2_000_000, "Ragman", "Olive")),
        new("ammo", "Ammo", "ammunition",
            ["Cartridge Loops", "Wooden Crate", "Hunter", "Warbird", "Jackpot", "Bullet Points"],
            new(true, false, "Cartridge Loops", 5, 5, 2_000_000, "Skier", "Orange")),
        new("attachments", "Attachments", "weapon attachments",
            ["Cut Foam", "Gunsmith", "Blueprint", "Pegboard", "Thermal View", "1 Attachment"],
            new(true, false, "Cut Foam", 5, 5, 2_000_000, "Mechanic", "None")),
        new("meds", "Meds", "medical items",
            ["Original", "Rip-Away Trauma", "Clinic White", "Mint Ward", "Slate Orange", "Hospital Blue"],
            new(true, false, "Original", 5, 5, 2_000_000, "Therapist", "Red")),
        new("snacks", "Snacks", "food and drink",
            ["Original", "Cool Bag", "Popcorn", "Mint Choc Chip", "Scav & Vinegar", "Dark Raid"],
            new(true, false, "Original", 5, 5, 2_000_000, "Jaeger", "Blue")),
    ];

    public static readonly string[] Traders =
        ["Prapor", "Therapist", "Skier", "Peacekeeper", "Mechanic", "Ragman", "Jaeger"];

    /// <summary>The names players see, and the names the game uses.</summary>
    public static readonly IReadOnlyList<KeyValuePair<string, string>> Colours =
    [
        new("Blue", "blue"),
        new("Red", "red"),
        new("Orange", "orange"),
        new("Olive", "yellow"),
        new("Green", "green"),
        new("Violet", "violet"),
        new("Black", "black"),
        new("None", "grey"),
    ];

    public static readonly string[] ColourNames = Colours.Select(c => c.Key).ToArray();

    /// <summary>Brighter than the real tiles, which are too dark to tell apart when they are small.</summary>
    public static string Swatch(string colour) => colour switch
    {
        "Blue" => "#2f6f8f",
        "Red" => "#a33a2a",
        "Orange" => "#a85a1c",
        "Olive" => "#7d7b32",
        "Green" => "#3f7a1c",
        "Violet" => "#7d468c",
        "Black" => "#000000",
        _ => "#3a3a3f",
    };

    // Other names that may be in a config.json from before, or that someone is likely to type.
    private static readonly Dictionary<string, string> OtherColourNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Same as green flare"] = "Green",
        ["Same as plate case"] = "Olive",
        ["Yellow"] = "Olive",
        ["Tracer red"] = "Red",
        ["Tracer yellow"] = "Olive",
        ["Tracer green"] = "Green",
        ["Game default"] = "None",
    };

    public static string PlainColour(string name) => OtherColourNames.TryGetValue(name.Trim(), out var plain) ? plain : name;
}

/// <summary>The line under these switches, the same in SIC and on the F12 page.</summary>
public static class Notes
{
    public static string SpecialSlot(bool on) => on ? "Pouch is allowed and kept on death" : "Pouch is not allowed";

    public static string SecureContainer(bool on) =>
        on ? "Pouch and its contents are allowed" : "Pouch not allowed, original game restrictions apply";
}

/// <summary>
/// Reads and writes config.json, which lives in the server mod's folder. The game and the server both use it, so
/// neither may stop the other from reading or replacing it.
/// </summary>
public static class SettingsFile
{
    // Goes up when defaults change, so that a config.json from before can follow them once.
    // 2: the prices all became the same. 3: pouches fit in special slots.
    private const string DefaultsKey = "defaultsVersion";
    private const int DefaultsVersion = 3;

    // Default prices before version 2. A config.json without DefaultsKey was written with these.
    private static readonly Dictionary<string, int> FirstPrices = new()
    {
        ["magazines"] = 250_000,
        ["grenades"] = 500_000,
        ["plates"] = 750_000,
        ["ammo"] = 250_000,
        ["attachments"] = 600_000,
        ["meds"] = 500_000,
        ["snacks"] = 200_000,
    };

    private static readonly JsonDocumentOptions Lenient = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static Dictionary<string, PouchSettings> Defaults() => Pouches.All.ToDictionary(p => p.Key, p => p.Default);

    /// <summary>
    /// Every pouch's settings. Anything missing gets its default; anything wrong gets its default and is
    /// passed to <paramref name="problem"/>. Throws if the file isn't valid JSON.
    /// </summary>
    public static Dictionary<string, PouchSettings> Read(string file, Action<string> problem)
    {
        var root = JsonNode.Parse(ReadText(file), null, Lenient) as JsonObject
            ?? throw new JsonException("it should start with { and end with }");
        var result = new Dictionary<string, PouchSettings>();
        var version = VersionOf(root);
        foreach (var pouch in Pouches.All)
        {
            var d = pouch.Default;
            if (root[pouch.Key] is not JsonObject json)
            {
                if (root.ContainsKey(pouch.Key))
                {
                    problem($"\"{pouch.Key}\" is not a list of settings. Using its defaults.");
                }

                result[pouch.Key] = d;
                continue;
            }

            result[pouch.Key] = new PouchSettings(
                Flag(json, pouch.Key, "enabled", d.Enabled, problem),
                Flag(json, pouch.Key, "onlyOneVariation", d.OnlyOneVariation, problem),
                Choice(json, pouch.Key, "variation", d.Variation, pouch.Variations, problem),
                Number(json, pouch.Key, "width", d.Width, Pouches.MaxWidth, problem),
                Number(json, pouch.Key, "height", d.Height, Pouches.MaxHeight, problem),
                Number(json, pouch.Key, "price", d.Price, Pouches.MaxPrice, problem),
                Choice(json, pouch.Key, "trader", d.Trader, Pouches.Traders, problem),
                Choice(json, pouch.Key, "colour", d.Colour, Pouches.ColourNames, problem, Pouches.PlainColour),
                Flag(json, pouch.Key, "specialSlot", d.SpecialSlot, problem),
                Number(json, pouch.Key, "loyaltyLevel", d.LoyaltyLevel, Pouches.MaxLoyaltyLevel, problem),
                Flag(json, pouch.Key, "secureContainer", d.SecureContainer, problem));

            // Never changed by the player, so it follows the default.
            if (version < 2 && FirstPrices.TryGetValue(pouch.Key, out var first) && result[pouch.Key].Price == first)
            {
                result[pouch.Key] = result[pouch.Key] with { Price = d.Price };
            }

            // Off was the default. Turned on once; it stays off if the player turns it off after this.
            if (version < 3)
            {
                result[pouch.Key] = result[pouch.Key] with { SpecialSlot = d.SpecialSlot };
            }
        }

        return result;
    }

    /// <summary>True if the file still has to be saved with <see cref="Write"/> to keep up with new defaults.</summary>
    public static bool NeedsUpdating(string file) =>
        JsonNode.Parse(ReadText(file), null, Lenient) is JsonObject root && VersionOf(root) < DefaultsVersion;

    private static int VersionOf(JsonObject root) =>
        !root.ContainsKey(DefaultsKey) ? 1
        : root[DefaultsKey] is JsonValue value && value.TryGetValue<int>(out var version) ? version
        : DefaultsVersion;

    /// <summary>Writes beside the file first, so a crash halfway can't leave half a config.json.</summary>
    public static void Write(string file, IReadOnlyDictionary<string, PouchSettings> settings)
    {
        var root = new JsonObject { [DefaultsKey] = DefaultsVersion };
        foreach (var pouch in Pouches.All)
        {
            var s = settings.TryGetValue(pouch.Key, out var found) ? found : pouch.Default;
            root[pouch.Key] = new JsonObject
            {
                ["enabled"] = s.Enabled,
                ["onlyOneVariation"] = s.OnlyOneVariation,
                ["variation"] = s.Variation,
                ["width"] = s.Width,
                ["height"] = s.Height,
                ["price"] = s.Price,
                ["trader"] = s.Trader,
                ["loyaltyLevel"] = s.LoyaltyLevel,
                ["colour"] = s.Colour,
                ["specialSlot"] = s.SpecialSlot,
                ["secureContainer"] = s.SecureContainer,
            };
        }

        var temporary = file + ".tmp";
        File.WriteAllText(temporary, root.ToJsonString(Indented) + "\n");
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(temporary, file, true);
                return;
            }
            catch (Exception e) when (attempt < 10 && e is (IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(50); // Something else has it open for a moment.
            }
        }
    }

    private static string ReadText(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static bool Flag(JsonObject json, string pouch, string key, bool fallback, Action<string> problem)
    {
        if (json[key] is not { } node)
        {
            return fallback;
        }

        if (node.GetValueKind() is JsonValueKind.True or JsonValueKind.False)
        {
            return node.GetValue<bool>();
        }

        problem($"{pouch}: \"{key}\" must be true or false. Using {(fallback ? "true" : "false")}.");
        return fallback;
    }

    private static int Number(JsonObject json, string pouch, string key, int fallback, int max, Action<string> problem)
    {
        if (json[key] is not { } node)
        {
            return fallback;
        }

        if (node is JsonValue value && value.TryGetValue<int>(out var number) && number >= 1 && number <= max)
        {
            return number;
        }

        problem($"{pouch}: \"{key}\" must be a whole number from 1 to {max}. Using {fallback}.");
        return fallback;
    }

    private static string Choice(JsonObject json, string pouch, string key, string fallback, string[] allowed, Action<string> problem, Func<string, string>? rename = null)
    {
        if (json[key] is not { } node)
        {
            return fallback;
        }

        var text = node.ToString().Trim();
        text = rename?.Invoke(text) ?? text;
        var match = allowed.FirstOrDefault(a => a.Equals(text, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            problem($"{pouch}: \"{key}\" must be one of {string.Join(" / ", allowed)}. Using {fallback}.");
        }

        return match ?? fallback;
    }
}
