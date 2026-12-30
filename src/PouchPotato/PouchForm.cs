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
    public string LoyaltyLevel { get; set; } = "1";

    public string? Problem =>
        Number(Width, Pouches.MaxWidth) is null ? $"Width must be a whole number from 1 to {Pouches.MaxWidth}."
        : Number(Height, Pouches.MaxHeight) is null ? $"Height must be a whole number from 1 to {Pouches.MaxHeight}."
        : Number(Price, Pouches.MaxPrice) is null ? $"Price must be a whole number from 1 to {Pouches.MaxPrice.ToString("N0", CultureInfo.InvariantCulture)}."
        : null;

    public static int? Number(string text, int max) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= 1 && number <= max ? number : null;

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
        LoyaltyLevel = Text(s.LoyaltyLevel);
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
        LoyaltyLevel = LoyaltyLevel == Text(old.LoyaltyLevel) ? Text(now.LoyaltyLevel) : LoyaltyLevel;
    }

    public bool Matches(PouchSettings s) => Problem is null && ToSettings() == s;

    public bool IsSmallerThan(PouchSettings s) => Problem is null && (ToSettings().Width < s.Width || ToSettings().Height < s.Height);

    public PouchSettings ToSettings() => new(
        Enabled, OnlyOneVariation, Variation,
        Number(Width, Pouches.MaxWidth) ?? throw new InvalidOperationException(Problem),
        Number(Height, Pouches.MaxHeight) ?? throw new InvalidOperationException(Problem),
        Number(Price, Pouches.MaxPrice) ?? throw new InvalidOperationException(Problem),
        Trader, Colour, SpecialSlot,
        Number(LoyaltyLevel, Pouches.MaxLoyaltyLevel) ?? 1, SecureContainer);

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
}
