using System.Text.Json.Serialization;
using PouchPotato.Shared;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Web.Models.Configs;
using SPTarkov.Server.Web.Services;

namespace PouchPotato;

/// <summary>Puts the settings in SPT's Server Information Center: Configs, Mods, Pouch Potato.</summary>
[Injectable(InjectionType.Singleton)]
public sealed class SicSettings(PouchService pouches) : IConfigEditorConfigProvider
{
    // SIC reads this object again after applying a change, so it has to stay the same one.
    private readonly SicPage _page = new();

    public IEnumerable<ConfigEditorConfigRegistration> GetConfigs()
    {
        _page.Fill(pouches.Settings);
        yield return new ConfigEditorConfigRegistration
        {
            Id = "com.sptpouches.pouchpotato",
            DisplayName = "Pouch Potato",
            RuntimeConfig = _page,
            RuntimeType = typeof(SicPage),
            FilePath = pouches.ConfigFile,
            FileName = "config.json",
            LoadFromDiskAsync = _ => ValueTask.FromResult<object?>(new SicPage().Fill(pouches.SavedSettings())),
            SaveToDiskAsync = (edited, _) =>
            {
                pouches.Save(((SicPage)edited).ToSettings(pouches.Settings));
                _page.Fill(pouches.Settings);
                return ValueTask.CompletedTask;
            },
            ApplyToRuntimeAsync = (edited, _) =>
            {
                pouches.Apply(((SicPage)edited).ToSettings(pouches.Settings));
                _page.Fill(pouches.Settings);
                return ValueTask.CompletedTask;
            },
        };
    }
}

/// <summary>
/// The page as SIC draws it: a section for each pouch, switches for bools and text boxes for the rest. It has no
/// drop-downs or descriptions, so the choices are listed under the box, and what a switch does under the switch.
/// Those lists are only there to be read.
/// </summary>
public sealed class SicPage
{
    [JsonPropertyName("magazines")]
    public SicPouch? Magazines { get; set; }

    [JsonPropertyName("grenades")]
    public SicPouch? Grenades { get; set; }

    [JsonPropertyName("ballisticPlates")]
    public SicPouch? Plates { get; set; }

    [JsonPropertyName("ammo")]
    public SicPouch? Ammo { get; set; }

    [JsonPropertyName("attachments")]
    public SicPouch? Attachments { get; set; }

    [JsonPropertyName("meds")]
    public SicPouch? Meds { get; set; }

    [JsonPropertyName("snacks")]
    public SicPouch? Snacks { get; set; }

    [JsonPropertyName("scavJunk")]
    public SicPouch? Junk { get; set; }

    [JsonPropertyName("specialItems")]
    public SicSpecialPouch? Special { get; set; }

    private SicPouch? Section(string key) => key switch
    {
        "magazines" => Magazines ??= new SicPouch(),
        "grenades" => Grenades ??= new SicPouch(),
        "plates" => Plates ??= new SicPouch(),
        "ammo" => Ammo ??= new SicPouch(),
        "attachments" => Attachments ??= new SicPouch(),
        "meds" => Meds ??= new SicPouch(),
        "snacks" => Snacks ??= new SicPouch(),
        "junk" => Junk ??= new SicPouch(),
        Pouches.Special => Special ??= new SicSpecialPouch(),
        _ => throw new InvalidOperationException($"No SIC section for {key}."),
    };

    public SicPage Fill(IReadOnlyDictionary<string, PouchSettings> settings)
    {
        foreach (var pouch in Pouches.All)
        {
            var s = settings[pouch.Key];
            var section = Section(pouch.Key)!;
            section.Enabled = s.Enabled;
            section.OnlyOneVariation = s.OnlyOneVariation;
            section.Variation = s.Variation;
            section.Variations = [.. pouch.Variations];
            section.Width = s.Width;
            section.Height = s.Height;
            section.Payment = s.Payment;
            section.PaymentChoices = [.. Payments.Names];
            section.Price = s.Price;
            (section.BarterItem1, section.BarterAmount1) = (s.Barter[0].Item, s.Barter[0].Amount);
            (section.BarterItem2, section.BarterAmount2) = (s.Barter[1].Item, s.Barter[1].Amount);
            (section.BarterItem3, section.BarterAmount3) = (s.Barter[2].Item, s.Barter[2].Amount);
            (section.BarterItem4, section.BarterAmount4) = (s.Barter[3].Item, s.Barter[3].Amount);
            (section.BarterItem5, section.BarterAmount5) = (s.Barter[4].Item, s.Barter[4].Amount);
            section.BarterItems = [.. BarterGoods.Names];
            section.Trader = s.Trader;
            section.Traders = [.. Pouches.Traders];
            section.LoyaltyLevel = s.LoyaltyLevel;
            section.Stock = s.Stock;
            section.Colour = s.Colour;
            section.Colours = [.. Pouches.ColourNames];
            section.SpecialSlot = s.SpecialSlot;
            section.SpecialSlotText =
            [
                "On: pouch is allowed, kept on death and marked SPEC",
                "Off: pouch is not allowed",
                "Before turning it off: take these pouches out of your special slots",
            ];
            section.SecureContainer = s.SecureContainer;
            section.SecureContainerText =
            [
                "On: pouch and its contents are allowed",
                "Off: pouch not allowed, original game restrictions apply",
                "Before turning it off: take these pouches out, and any loose items the original game restricts",
            ];
            section.Weightless = s.Weightless;
            if (section is SicSpecialPouch special)
            {
                special.PouchesInside = s.PouchesInside;
            }
        }

        return this;
    }

    /// <summary>Throws with a message for the player if something was typed that can't be used. SIC shows it.</summary>
    public Dictionary<string, PouchSettings> ToSettings(IReadOnlyDictionary<string, PouchSettings> current)
    {
        var problems = new List<string>();
        var result = new Dictionary<string, PouchSettings>();
        foreach (var pouch in Pouches.All)
        {
            var now = current[pouch.Key];
            var s = Section(pouch.Key)!;
            result[pouch.Key] = new PouchSettings(
                s.Enabled ?? now.Enabled,
                s.OnlyOneVariation ?? now.OnlyOneVariation,
                Choice("variation", s.Variation, now.Variation, pouch.Variations),
                Number("width", s.Width, now.Width, Pouches.MaxWidth),
                Number("height", s.Height, now.Height, Pouches.MaxHeight),
                Number("price", s.Price, now.Price, Pouches.MaxPrice),
                Choice("trader", s.Trader, now.Trader, Pouches.Traders),
                Choice("background colour", s.Colour is null ? null : Pouches.PlainColour(s.Colour), now.Colour, Pouches.ColourNames),
                s.SpecialSlot ?? now.SpecialSlot,
                Number("loyalty level", s.LoyaltyLevel, now.LoyaltyLevel, Pouches.MaxLoyaltyLevel),
                s.SecureContainer ?? now.SecureContainer,
                Choice("way to pay", s.Payment, now.Payment, Payments.Names),
                new BarterList(
                [
                    Barter(0, s.BarterItem1, s.BarterAmount1),
                    Barter(1, s.BarterItem2, s.BarterAmount2),
                    Barter(2, s.BarterItem3, s.BarterAmount3),
                    Barter(3, s.BarterItem4, s.BarterAmount4),
                    Barter(4, s.BarterItem5, s.BarterAmount5),
                ]),
                Number("stock", s.Stock, now.Stock, Pouches.MaxStock),
                s.Weightless ?? now.Weightless,
                (s as SicSpecialPouch)?.PouchesInside ?? now.PouchesInside);

            // Clearing the box is the same as typing None.
            BarterItem Barter(int slot, string? item, int? amount) => new(
                Choice($"barter item {slot + 1}", item?.Trim() == "" ? BarterGoods.None : item, now.Barter[slot].Item, BarterGoods.Names),
                Number($"barter amount {slot + 1}", amount, now.Barter[slot].Amount, BarterList.MaxAmount));

            string Choice(string what, string? typed, string fallback, string[] allowed)
            {
                if (typed is null)
                {
                    return fallback;
                }

                var match = allowed.FirstOrDefault(a => a.Equals(typed.Trim(), StringComparison.OrdinalIgnoreCase));
                if (match is null)
                {
                    problems.Add(allowed.Length > 20
                        ? $"{pouch.Title}: \"{typed}\" can't be used for {what}. Copy a name from the list of choices."
                        : $"{pouch.Title}: \"{typed}\" is not a {what}. Choose from: {string.Join(" / ", allowed)}.");
                }

                return match ?? fallback;
            }

            int Number(string what, int? typed, int fallback, int max)
            {
                if (typed is null || (typed >= 1 && typed <= max))
                {
                    return typed ?? fallback;
                }

                problems.Add($"{pouch.Title}: {what} must be from 1 to {max:N0}.");
                return fallback;
            }
        }

        return problems.Count == 0
            ? result
            : throw new InvalidOperationException("Nothing was changed. " + string.Join(" ", problems));
    }
}

public class SicPouch
{
    [JsonPropertyName("enabled")]
    public bool? Enabled { get; set; }

    [JsonPropertyName("onlyOneVariation")]
    public bool? OnlyOneVariation { get; set; }

    [JsonPropertyName("variation")]
    public string? Variation { get; set; }

    [JsonPropertyName("variationsToChooseFrom")]
    public List<string> Variations { get; set; } = [];

    [JsonPropertyName("payment")]
    public string? Payment { get; set; }

    [JsonPropertyName("paymentToChooseFrom")]
    public List<string> PaymentChoices { get; set; } = [];

    [JsonPropertyName("price")]
    public int? Price { get; set; }

    [JsonPropertyName("barterItem1")]
    public string? BarterItem1 { get; set; }

    [JsonPropertyName("barterAmount1")]
    public int? BarterAmount1 { get; set; }

    [JsonPropertyName("barterItem2")]
    public string? BarterItem2 { get; set; }

    [JsonPropertyName("barterAmount2")]
    public int? BarterAmount2 { get; set; }

    [JsonPropertyName("barterItem3")]
    public string? BarterItem3 { get; set; }

    [JsonPropertyName("barterAmount3")]
    public int? BarterAmount3 { get; set; }

    [JsonPropertyName("barterItem4")]
    public string? BarterItem4 { get; set; }

    [JsonPropertyName("barterAmount4")]
    public int? BarterAmount4 { get; set; }

    [JsonPropertyName("barterItem5")]
    public string? BarterItem5 { get; set; }

    [JsonPropertyName("barterAmount5")]
    public int? BarterAmount5 { get; set; }

    [JsonPropertyName("barterItemsToChooseFrom")]
    public List<string> BarterItems { get; set; } = [];

    [JsonPropertyName("trader")]
    public string? Trader { get; set; }

    [JsonPropertyName("tradersToChooseFrom")]
    public List<string> Traders { get; set; } = [];

    [JsonPropertyName("loyaltyLevel")]
    public int? LoyaltyLevel { get; set; }

    [JsonPropertyName("stock")]
    public int? Stock { get; set; }

    [JsonPropertyName("fits in special slots (restart the game)")]
    public bool? SpecialSlot { get; set; }

    // SIC shows a name as it is, with nothing under it, when only its first letter is a capital.
    [JsonPropertyName("Special slots: on and off explained")]
    public List<string> SpecialSlotText { get; set; } = [];

    [JsonPropertyName("fits in secure container (restart the game)")]
    public bool? SecureContainer { get; set; }

    [JsonPropertyName("Secure container: on and off explained")]
    public List<string> SecureContainerText { get; set; } = [];

    [JsonPropertyName("weightless contents (restart the game)")]
    public bool? Weightless { get; set; }

    [JsonPropertyName("width (restart the game)")]
    public int? Width { get; set; }

    [JsonPropertyName("height (restart the game)")]
    public int? Height { get; set; }

    [JsonPropertyName("background colour (restart the game)")]
    public string? Colour { get; set; }

    // SIC only opens a list by itself when it has 8 entries or fewer.
    [JsonPropertyName("backgroundColoursToChooseFrom")]
    public List<string> Colours { get; set; } = [];
}

/// <summary>The Special Items pouch has one more switch than the others.</summary>
public sealed class SicSpecialPouch : SicPouch
{
    [JsonPropertyName("pouches fit inside (restart the game)")]
    public bool? PouchesInside { get; set; }
}
