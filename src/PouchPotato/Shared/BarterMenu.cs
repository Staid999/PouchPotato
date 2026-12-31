#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace PouchPotato.Shared;

/// <summary>
/// What an open list of barter items shows, in SIC and on the F12 page: categories that open with a click, or everything that
/// matches what was typed.
/// </summary>
public sealed class BarterMenu
{
    /// <summary>Nothing is the line that says that no item matches.</summary>
    public enum Kind { Heading, Category, Item, Nothing }

    /// <summary>One line of the list, from top to bottom.</summary>
    /// <param name="Indent">How many steps to the right it starts.</param>
    /// <param name="Before">For a heading: the main category in front of it, if it has one.</param>
    /// <param name="Count">For a category: how many items are in it.</param>
    public readonly record struct Line(Kind Kind, string Text, int Indent = 0, string Before = "", int Count = 0, bool IsOpen = false);

    private readonly HashSet<string> _openCategories;

    /// <summary>Starts with the category of the chosen item open.</summary>
    public BarterMenu(string chosen) =>
        _openCategories = [.. BarterGoods.ByCategory.Where(c => c.Items.Any(i => i.Name == chosen)).Select(c => c.Category)];

    /// <summary>What was typed. An item has to have every word of it in its name, in any order.</summary>
    public string Search { get; set; } = "";

    private string[] Words => Search.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Opens a category, or closes it.</summary>
    public void Toggle(string category)
    {
        if (!_openCategories.Remove(category))
        {
            _openCategories.Add(category);
        }
    }

    /// <param name="isOffered">False leaves an item out.</param>
    public IEnumerable<Line> Lines(Func<string, bool> isOffered) => Words.Length > 0 ? Found(isOffered) : Categories(isOffered);

    /// <summary>The first item that matches what was typed, or null.</summary>
    public string? FirstFound(Func<string, bool> isOffered) =>
        Words.Length == 0 ? null : Found(isOffered).Where(l => l.Kind == Kind.Item).Select(l => l.Text).FirstOrDefault();

    /// <summary>A name in pieces, to make the ones that match what was typed stand out.</summary>
    public IEnumerable<(string Text, bool IsMatch)> Pieces(string name) =>
        Words.Length == 0
            ? [(name, false)]
            : Regex.Split(name, $"({string.Join('|', Words.OrderByDescending(w => w.Length).Select(Regex.Escape))})", RegexOptions.IgnoreCase)
                .Select((text, i) => (text, i % 2 == 1)).Where(p => p.text.Length > 0);

    private static IEnumerable<Line> Items(IEnumerable<string> names, int indent) => names.Select(n => new Line(Kind.Item, n, indent));

    // Everything, in categories that open and close.
    private IEnumerable<Line> Categories(Func<string, bool> isOffered)
    {
        yield return new Line(Kind.Heading, "No items");
        yield return new Line(Kind.Item, BarterGoods.None, 1);
        foreach (var main in BarterGoods.ByCategory.GroupBy(c => c.Main))
        {
            yield return new Line(Kind.Heading, main.Key);
            foreach (var (_, category, items) in main)
            {
                var names = items.Select(i => i.Name).Where(isOffered).ToArray();
                var isOpen = _openCategories.Contains(category);
                yield return new Line(Kind.Category, category, Count: names.Length, IsOpen: isOpen);
                foreach (var line in Items(isOpen ? names : [], 2))
                {
                    yield return line;
                }
            }
        }
    }

    // Only what matches what was typed, with every category open.
    private IEnumerable<Line> Found(Func<string, bool> isOffered)
    {
        var words = Words;
        var found = BarterGoods.ByCategory
            .Select(c => (c.Main, c.Category, Names: c.Items.Select(i => i.Name).Where(isOffered)
                .Where(n => words.All(w => n.Contains(w, StringComparison.OrdinalIgnoreCase))).ToArray()))
            .Where(c => c.Names.Length > 0).ToArray();
        return found.Length == 0
            ? [new Line(Kind.Nothing, "Nothing matches")]
            : found.SelectMany(c => Items(c.Names, 1).Prepend(new Line(Kind.Heading, c.Category, Before: c.Main)));
    }
}
