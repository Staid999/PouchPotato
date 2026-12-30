using System;
using System.Collections.Generic;
using BepInEx.Configuration;

namespace PouchPotato.Client;

/// <summary>What the settings show at the moment. Nothing from the game is used here, so an update can't break it.</summary>
internal static class LiveText
{
    private const string WarningColour = "#FDE68A";

    private sealed record Texts(Func<string> Note, Func<string> Warning, Func<bool> Applies);

    private sealed record Card(string Title, string Note, Func<string> Colour);

    private static readonly Dictionary<ConfigEntryBase, Texts> Settings = new();
    private static readonly Dictionary<string, Card> Cards = new();

    /// <param name="note">The line under the setting.</param>
    /// <param name="warning">A yellow line under that, or null for none.</param>
    /// <param name="applies">False greys the setting out.</param>
    public static void Set(ConfigEntryBase entry, Func<string> note, Func<string> warning = null, Func<bool> applies = null) =>
        Settings[entry] = new Texts(note, warning, applies);

    /// <summary>Gives the settings in a section a title bar with this text, and a stripe down the side.</summary>
    /// <param name="colour">For both, like #3F7A1F. Asked for again each time, so it can change.</param>
    public static void SetCard(string section, string title, string note, Func<string> colour) =>
        Cards[section] = new Card(title, note, colour);

    public static bool HasCard(string section, out string title, out string note, out string colour)
    {
        var found = section is not null && Cards.TryGetValue(section, out var card) ? card : null;
        (title, note, colour) = (found?.Title, found?.Note, found?.Colour());
        return found is not null;
    }

    /// <summary>The text for one setting, in the menu's rich text.</summary>
    public static string For(ConfigEntryBase entry, string plain)
    {
        if (entry is null || !Settings.TryGetValue(entry, out var texts))
        {
            return plain;
        }

        var warning = texts.Warning?.Invoke();
        return warning is null ? texts.Note() : $"{texts.Note()}\n<color={WarningColour}>{warning}</color>";
    }

    public static bool Applies(ConfigEntryBase entry) =>
        !Settings.TryGetValue(entry, out var texts) || texts.Applies?.Invoke() != false;
}
