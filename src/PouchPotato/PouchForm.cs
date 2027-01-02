using System.Globalization;
using PouchPotato.Shared;

namespace PouchPotato;

/// <summary>One pouch's boxes on the mod page. Numbers stay as typed until they are saved.</summary>
public sealed class PouchForm
{
    public PouchForm(PouchSettings settings) => Set(settings);

    public bool Enabled { get; set; }
    public bool OnlyOneVariation { get; set; }
    public string Variation { get; set; } = "";
    public string Width { get; set; } = "";
    public string Height { get; set; } = "";
    public string Price { get; set; } = "";
    public string Trader { get; set; } = "";
    public string Colour { get; set; } = "";
    public bool SpecialSlot { get; set; }
    public bool SecureContainer { get; set; }
    public bool Weightless { get; set; }
    public bool PouchesInside { get; set; }
    public string LoyaltyLevel { get; set; } = "1";
    public string Stock { get; set; } = "";
    public string Payment { get; set; } = "";
    public BarterBox[] Barter { get; } = [.. Enumerable.Range(0, BarterList.Slots).Select(_ => new BarterBox())];

    /// <summary>Whether another line of the list has it already.</summary>
    public bool IsTaken(string item, BarterBox box) => item != box.Item && Barter.Any(b => b.Item == item);

    /// <summary>What has to be fixed before this can be saved, or null.</summary>
    public string? Problem =>
        Number(Width, Pouches.MaxWidth) is null ? $"Width must be a whole number from 1 to {Pouches.MaxWidth}."
        : Number(Height, Pouches.MaxHeight) is null ? $"Height must be a whole number from 1 to {Pouches.MaxHeight}."
        : Number(Price, Pouches.MaxPrice) is null ? $"Price must be a whole number from 1 to {Pouches.MaxPrice.ToString("N0", CultureInfo.InvariantCulture)}."
        : Number(Stock, Pouches.MaxStock) is null ? $"Stock must be a whole number from 1 to {Pouches.MaxStock}."
        : Barter.Any(b => Number(b.Amount, BarterList.MaxAmount) is null) ? $"Barter amounts must be whole numbers from 1 to {BarterList.MaxAmount}."
        : null;

    /// <summary>What was typed, or null if it isn't a whole number from 1 to the highest one allowed.</summary>
    public static int? Number(string text, int max) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= 1 && number <= max ? number : null;

    /// <summary>Fills in every box, over anything typed.</summary>
    public void Set(PouchSettings s)
    {
        Enabled = s.Enabled;
        OnlyOneVariation = s.OnlyOneVariation;
        Variation = s.Variation;
        Width = Text(s.Width);
        Height = Text(s.Height);
        Price = Text(s.Price);
        Trader = s.Trader;
        Colour = s.Colour;
        SpecialSlot = s.SpecialSlot;
        SecureContainer = s.SecureContainer;
        Weightless = s.Weightless;
        PouchesInside = s.PouchesInside;
        LoyaltyLevel = Text(s.LoyaltyLevel);
        Stock = Text(s.Stock);
        Payment = s.Payment;
        for (var i = 0; i < Barter.Length; i++)
        {
            (Barter[i].Item, Barter[i].Amount) = (s.Barter[i].Item, Text(s.Barter[i].Amount));
        }
    }

    /// <summary>Takes over the new settings, except where this form was changed from the old ones.</summary>
    public void Follow(PouchSettings old, PouchSettings now)
    {
        Enabled = Enabled == old.Enabled ? now.Enabled : Enabled;
        OnlyOneVariation = OnlyOneVariation == old.OnlyOneVariation ? now.OnlyOneVariation : OnlyOneVariation;
        Variation = Variation == old.Variation ? now.Variation : Variation;
        Width = Width == Text(old.Width) ? Text(now.Width) : Width;
        Height = Height == Text(old.Height) ? Text(now.Height) : Height;
        Price = Price == Text(old.Price) ? Text(now.Price) : Price;
        Trader = Trader == old.Trader ? now.Trader : Trader;
        Colour = Colour == old.Colour ? now.Colour : Colour;
        SpecialSlot = SpecialSlot == old.SpecialSlot ? now.SpecialSlot : SpecialSlot;
        SecureContainer = SecureContainer == old.SecureContainer ? now.SecureContainer : SecureContainer;
        Weightless = Weightless == old.Weightless ? now.Weightless : Weightless;
        PouchesInside = PouchesInside == old.PouchesInside ? now.PouchesInside : PouchesInside;
        LoyaltyLevel = LoyaltyLevel == Text(old.LoyaltyLevel) ? Text(now.LoyaltyLevel) : LoyaltyLevel;
        Stock = Stock == Text(old.Stock) ? Text(now.Stock) : Stock;
        Payment = Payment == old.Payment ? now.Payment : Payment;
        for (var i = 0; i < Barter.Length; i++)
        {
            Barter[i].Item = Barter[i].Item == old.Barter[i].Item ? now.Barter[i].Item : Barter[i].Item;
            Barter[i].Amount = Barter[i].Amount == Text(old.Barter[i].Amount) ? Text(now.Barter[i].Amount) : Barter[i].Amount;
        }
    }

    /// <summary>Whether saving this would change nothing.</summary>
    public bool Matches(PouchSettings s) => Problem is null && ToSettings() == s;

    public bool IsSmallerThan(PouchSettings s) => Problem is null && (ToSettings().Width < s.Width || ToSettings().Height < s.Height);

    /// <summary>Throws if there is a <see cref="Problem"/>.</summary>
    public PouchSettings ToSettings() => new(
        Enabled, OnlyOneVariation, Variation,
        Number(Width, Pouches.MaxWidth) ?? throw new InvalidOperationException(Problem),
        Number(Height, Pouches.MaxHeight) ?? throw new InvalidOperationException(Problem),
        Number(Price, Pouches.MaxPrice) ?? throw new InvalidOperationException(Problem),
        Trader, Colour, SpecialSlot,
        Number(LoyaltyLevel, Pouches.MaxLoyaltyLevel) ?? 1, SecureContainer,
        Payment,
        new BarterList(Barter.Select(b => new BarterItem(b.Item, Number(b.Amount, BarterList.MaxAmount) ?? throw new InvalidOperationException(Problem)))),
        Number(Stock, Pouches.MaxStock) ?? throw new InvalidOperationException(Problem), Weightless, PouchesInside);

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);

    /// <summary>One line of the list of barter items.</summary>
    public sealed class BarterBox
    {
        public string Item { get; set; } = BarterGoods.None;
        public string Amount { get; set; } = "1";

        // The amount can't be reached while there is no item, so a wrong one must not be left in it.
        public void Choose(string item) => (Item, Amount) = (item, item == BarterGoods.None ? "1" : Amount);
    }
}
