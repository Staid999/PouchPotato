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
    bool SpecialSlot = false, int LoyaltyLevel = 1, bool SecureContainer = true,
    string Payment = Payments.Roubles, BarterList? Barter = null, int Stock = 1, bool Weightless = false, bool PouchesInside = false)
{
    public BarterList Barter { get; init; } = Barter ?? BarterList.Empty;

    /// <summary>Whether there is any way to buy them.</summary>
    public bool IsSold => Enabled && (Payments.TakesRoubles(Payment) || Barter.Chosen.Any());
}

/// <summary>What traders can take for a pouch. The names are saved in config.json.</summary>
public static class Payments
{
    public const string Roubles = "Roubles";

    /// <summary>All of the pouch's barter items together, not just one of them.</summary>
    public const string Barter = "Barter items";

    /// <summary>Two offers for each pouch, and the player picks one.</summary>
    public const string RoublesOrBarter = "Roubles or barter";

    public static readonly string[] Names = [Roubles, Barter, RoublesOrBarter];

    public static bool TakesRoubles(string payment) => payment != Barter;

    public static bool TakesBarter(string payment) => payment != Roubles;
}

/// <summary>One of the things a trader wants for a pouch. The item is a name from <see cref="BarterGoods"/>, or None.</summary>
public readonly record struct BarterItem(string Item, int Amount)
{
    /// <summary>Whether this line of the list is not used.</summary>
    public bool IsNone => Item == BarterGoods.None;
}

/// <summary>What a trader wants for a pouch, all of it together. Always <see cref="Slots"/> long, and never changed once made.</summary>
public sealed class BarterList : IEquatable<BarterList>
{
    /// <summary>How many different items a trader can want for one pouch.</summary>
    public const int Slots = 5;

    public const int MaxAmount = 500;

    public static readonly BarterList Empty = new([]);

    // Only set while a list is being made.
    private BarterItem[] _items;

    /// <summary>An item that is in there twice becomes one, with the amounts added up.</summary>
    public BarterList(IEnumerable<BarterItem> items)
    {
        var none = new BarterItem(BarterGoods.None, 1);
        BarterItem[] all = [.. items.Concat(Enumerable.Repeat(none, Slots)).Take(Slots)];
        _items = [.. all.Select((item, slot) =>
            item.IsNone ? none
            : Array.FindIndex(all, i => i.Item == item.Item) < slot ? none
            : item with { Amount = Math.Min(MaxAmount, all.Where(i => i.Item == item.Item).Sum(i => i.Amount)) })];
    }

    public BarterItem this[int slot] => _items[slot];

    /// <summary>The items without the empty slots.</summary>
    public IEnumerable<BarterItem> Chosen => _items.Where(i => !i.IsNone);

    /// <summary>A copy with one slot changed. Repeats stay: moving an item to another slot takes two of these, and for a moment it is in both.</summary>
    public BarterList With(int slot, BarterItem item) => new([]) { _items = [.. _items.Select((old, i) => i == slot ? item : old)] };

    // Settings are compared to see what changed, so two lists with the same things in them have to be equal.
    public bool Equals(BarterList? other) => other is not null && _items.SequenceEqual(other._items);

    public override bool Equals(object? other) => Equals(other as BarterList);

    public override int GetHashCode() => _items.Aggregate(0, HashCode.Combine);

    public override string ToString() => Chosen.Any() ? string.Join(", ", Chosen.Select(i => $"{i.Amount} x {i.Item}")) : BarterGoods.None;
}

/// <summary>One type of pouch. Key is its name in config.json. Variations are in the same order as its looks.</summary>
public sealed record PouchType(string Key, string Title, string Holds, string[] Variations, PouchSettings Default);

/// <summary>Every type of pouch, and the limits and choices for their settings.</summary>
public static class Pouches
{
    public const int MaxWidth = 14;
    public const int MaxHeight = 20;
    public const int MaxPrice = 100_000_000;

    /// <summary>The most that a trader can have of one type of pouch, all its textures together.</summary>
    public const int MaxStock = 100;

    private const string Marked = "pouch_potato";
    private const string Weightless = "_weightless";
    private const string Spec = "_spec";

    /// <summary>
    /// The name that the server gives a pouch to tell the game about these two settings, or null if both are off. Players
    /// never see it.
    /// </summary>
    public static string? MarkedName(bool weightless, bool specialSlot) =>
        weightless || specialSlot ? Marked + (weightless ? Weightless : "") + (specialSlot ? Spec : "") : null;

    /// <summary>Whether what is inside an item with this name weighs nothing.</summary>
    public static bool IsWeightless(string? name) => Has(name, Weightless);

    /// <summary>Whether an item with this name is a pouch that fits in special slots.</summary>
    public static bool FitsSpecialSlots(string? name) => Has(name, Spec);

    private static bool Has(string? name, string mark) =>
        name?.StartsWith(Marked, StringComparison.Ordinal) == true && name.Contains(mark, StringComparison.Ordinal);

    /// <summary>The pouch for what fits in special slots. The only one with the setting for pouches inside it.</summary>
    public const string Special = "special";

    /// <summary>Every trader here has these, apart from Fence.</summary>
    public static readonly int[] LoyaltyLevels = [1, 2, 3, 4];
    public const int MaxLoyaltyLevel = 4;

    /// <summary>He works differently from the other traders: his levels are about scav karma, and his offers are never on the flea market.</summary>
    public const string Fence = "Fence";
    private const int MaxFenceLevel = 2;

    /// <summary>The level that is really needed. A level the trader doesn't have would mean nobody can ever buy them.</summary>
    public static int LevelAt(string trader, int level) => trader == Fence ? Math.Min(level, MaxFenceLevel) : level;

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
        new("junk", "Scav Junk", "barter items",
            ["Scav Works", "Trash Panda", "I Am Bush", "Graphics Card", "Video Cassette", "Pickled Junk"],
            new(true, false, "Scav Works", 5, 5, 2_000_000, Fence, "Olive")),
        new(Special, "Special Items", "special items",
            ["SPEC Orange", "RF Shielded", "Map Print", "Special Delivery", "Bad Compass", "Tin Foil"],
            new(true, false, "SPEC Orange", 5, 5, 2_000_000, "Ref", "Orange", SpecialSlot: true)),
    ];

    public static readonly string[] Traders =
        ["Prapor", "Therapist", "Skier", "Peacekeeper", "Mechanic", "Ragman", "Jaeger", "Ref", Fence];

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

    /// <summary>The name that is used now for a colour, or the same text if it isn't one of the other names.</summary>
    public static string PlainColour(string name) => OtherColourNames.TryGetValue(name.Trim(), out var plain) ? plain : name;
}

/// <summary>The line under these settings, the same in SIC and on the F12 page.</summary>
public static class Notes
{
    public static string Holds(PouchType pouch) => $"Holds {pouch.Holds}" + (pouch.Key == Pouches.Special
        ? ", but not unique quest items like The Eye" : "");

    public static string SpecialSlot(bool on) => on ? "Pouch is allowed, kept on death and marked SPEC" : "Pouch is not allowed";

    /// <summary>The Special Items pouch only takes pouches that fit in special slots, so they come out of both.</summary>
    public static string TakeOutOfSpecialSlots(string pouch, bool pouchesInside, string when) =>
        $"Take these pouches out of your special slots{(pouch != Pouches.Special && pouchesInside ? " and Special Items pouch" : "")} before you {when}.";

    public static string SecureContainer(bool on) =>
        on ? "Pouch and its contents are allowed" : "Pouch not allowed, original game restrictions apply";

    public static string Weightless(bool on) => on ? "What is inside weighs nothing" : "What is inside has its normal weight";

    public static string PouchesInside(bool on) =>
        on ? "Your other pouches that fit in special slots can go inside" : "Other pouches can't go inside";

    public static string Trader(string trader) => trader switch
    {
        Pouches.Fence => "Fence's offers are not on the flea market",
        "Therapist" or "Ragman" => "Who sells them", // The first ones a new player gets.
        _ => $"{trader} has to be unlocked first",
    };

    public static string LoyaltyLevel(string trader, int level) =>
        trader != Pouches.Fence ? "Needed to buy them"
        : Pouches.LevelAt(trader, level) < level ? "Fence has 2 levels, so this counts as level 2"
        : level == 1 ? "Needed to buy them" : "Needs 6 scav karma";

    /// <param name="stock">Null while it isn't a number that can be used.</param>
    public static string Stock(string trader, int? stock, string payment) =>
        (stock is null ? "How many there are"
            : payment == Payments.RoublesOrBarter ? $"{stock} for roubles and {stock} for barter"
            : $"{stock} in total") + $" until {trader} restocks";

    public static string Payment(string payment) => payment switch
    {
        Payments.Barter => "Traders swap them for all of the barter items below",
        Payments.RoublesOrBarter => "Traders take roubles, or all of the barter items below",
        _ => "Traders sell them for roubles",
    };

    /// <summary>A reminder if there are no items to swap them for yet, or null.</summary>
    public static string? NoBarterItems(string payment, bool anyItem) =>
        anyItem || !Payments.TakesBarter(payment) ? null
        : payment == Payments.RoublesOrBarter ? "Only roubles until you pick at least one barter item."
        : "Not for sale until you pick at least one barter item.";
}

/// <summary>
/// Reads and writes config.json, which lives in the server mod's folder. The game and the server both use it, so
/// neither may stop the other from reading or replacing it.
/// </summary>
public static class SettingsFile
{
    // Goes up when defaults change, so that a config.json from before can follow them once.
    // 2: the prices all became the same. 3: pouches fitted in special slots, which is off again now. 4: the Scav Junk pouch is new. 5: stock is limited.
    // 6: weightless contents are new. 7: the Special Items pouch is new.
    private const string DefaultsKey = "defaultsVersion";
    private const int DefaultsVersion = 7;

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

            // Test builds of 1.1.0-alpha.2 called "payment" "soldFor", and "Roubles or barter" "Both".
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
                Flag(json, pouch.Key, "secureContainer", d.SecureContainer, problem),
                Choice(json, pouch.Key, json.ContainsKey("payment") ? "payment" : "soldFor", d.Payment, Payments.Names, problem,
                    name => name.Equals("Both", StringComparison.OrdinalIgnoreCase) ? Payments.RoublesOrBarter : name),
                Barter(json, pouch.Key, problem),
                Number(json, pouch.Key, "stock", d.Stock, Pouches.MaxStock, problem),
                Flag(json, pouch.Key, "weightless", d.Weightless, problem),
                pouch.Key == Pouches.Special && Flag(json, pouch.Key, "pouchesInside", d.PouchesInside, problem));

            // Never changed by the player, so it follows the default.
            if (version < 2 && FirstPrices.TryGetValue(pouch.Key, out var first) && result[pouch.Key].Price == first)
            {
                result[pouch.Key] = result[pouch.Key] with { Price = d.Price };
            }
        }

        return result;
    }

    /// <summary>True if the file still has to be saved with <see cref="Write"/> to keep up with new defaults.</summary>
    public static bool NeedsUpdating(string file) =>
        JsonNode.Parse(ReadText(file), null, Lenient) is JsonObject root && VersionOf(root) < DefaultsVersion;

    // No version means the first one. A version that isn't a number was edited by hand, so nothing is changed for it.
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
                ["payment"] = s.Payment,
                ["price"] = s.Price,
                ["barterItems"] = new JsonArray([.. Enumerable.Range(0, BarterList.Slots)
                    .Select(i => new JsonObject { ["item"] = s.Barter[i].Item, ["amount"] = s.Barter[i].Amount })]),
                ["trader"] = s.Trader,
                ["loyaltyLevel"] = s.LoyaltyLevel,
                ["stock"] = s.Stock,
                ["colour"] = s.Colour,
                ["specialSlot"] = s.SpecialSlot,
                ["secureContainer"] = s.SecureContainer,
                ["weightless"] = s.Weightless,
            };
            if (pouch.Key == Pouches.Special)
            {
                root[pouch.Key]!["pouchesInside"] = s.PouchesInside;
            }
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

    // Lets the other half of the mod replace the file while it is being read.
    private static string ReadText(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    // Flag, Number, Barter and Choice each read one setting. A missing one gets the fallback, and a wrong one is reported as well.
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

    private static BarterList Barter(JsonObject json, string pouch, Action<string> problem)
    {
        if (json["barterItems"] is not { } node)
        {
            return BarterList.Empty;
        }

        if (node is not JsonArray list)
        {
            problem($"{pouch}: \"barterItems\" must be a list. Using none.");
            return BarterList.Empty;
        }

        if (list.Count > BarterList.Slots)
        {
            problem($"{pouch}: \"barterItems\" can have {BarterList.Slots} items. Using the first {BarterList.Slots}.");
        }

        return new BarterList(list.Take(BarterList.Slots).Select(entry =>
        {
            if (entry is not JsonObject item)
            {
                problem($"{pouch}: each of \"barterItems\" needs an \"item\" and an \"amount\". Skipping one.");
                return new BarterItem(BarterGoods.None, 1);
            }

            return new BarterItem(
                Choice(item, $"{pouch} barterItems", "item", BarterGoods.None, BarterGoods.Names, problem),
                Number(item, $"{pouch} barterItems", "amount", 1, BarterList.MaxAmount, problem));
        }));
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
            problem(allowed.Length > 20
                ? $"{pouch}: \"{key}\" is \"{text}\", which is not one of the choices. Using {fallback}."
                : $"{pouch}: \"{key}\" must be one of {string.Join(" / ", allowed)}. Using {fallback}.");
        }

        return match ?? fallback;
    }
}
