using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace PouchPotato.Client;

/// <summary>
/// The menu's Screenshot button does not photograph the page. It draws a plain picture of its own from the list of settings.
/// This draws this mod's picture like its page instead, with the pouches side by side if the screen is wide enough.
/// </summary>
internal static partial class F12MenuStyle
{
    private const int TallestPicture = 8000; // The menu's own limit. Anything taller becomes more than one picture.

    private static FieldInfo _shotPage, _shotParts, _shotWidth, _shotPart, _shotTop, _shotHeight;
    private static FieldInfo _pageSections, _sectionRows, _pageTitle, _pageSubtitle, _pageTitleStyle, _pageSubtitleStyle, _mutedStyle, _smallStyle, _windowColour, _dropdown, _switches;
    private static MethodInfo _drawSwitch;
    private static bool _shotFailed; // Every picture is the menu's own from then on.

    // What is in the picture. Draw is given how far down the piece starts.
    private sealed record Piece(int Part, float Top, float Height, Action<float> Draw);

    // The pieces of each picture that is being made.
    private static readonly ConditionalWeakTable<object, List<Piece>> Shots = new();

    private static void EnableScreenshot(Harmony harmony, Type menu, Type skin)
    {
        var layout = Method(menu, "LayoutSnapshot", 1);
        var shot = layout.GetParameters()[0].ParameterType;
        _shotPage = Field(shot, "Page");
        _shotParts = Field(shot, "Parts");
        _shotWidth = Field(shot, "Width");
        _shotPart = Field(shot, "Part");
        _shotTop = Field(shot, "TileTop");
        _shotHeight = Field(shot, "TileHeight");
        _pageSections = Field(_shotPage.FieldType, "Sections");
        _sectionRows = Field(_pageSections.FieldType.GetGenericArguments()[0], "Rows");
        _pageTitle = Field(_shotPage.FieldType, "Title");
        _pageSubtitle = Field(_shotPage.FieldType, "Subtitle");
        _pageTitleStyle = Field(skin, "PageTitle");
        _pageSubtitleStyle = Field(skin, "PageSubtitle");
        _mutedStyle = Field(skin, "Muted");
        _smallStyle = Field(skin, "Small");
        _windowColour = Field(skin, "WindowBg");
        _accent = Field(skin, "Accent");
        _dropdown = Field(skin, "Dropdown");
        _markStyle = Field(skin, "KeyPlus");
        _switches = Field(menu, "_switchAnim");
        _drawSwitch = Method(menu, "DrawPill", 4);
        harmony.Patch(Method(menu, "DrawSnapshotTile", 1), prefix: new HarmonyMethod(typeof(F12MenuStyle), nameof(BeforeTile)));
        harmony.Patch(layout, postfix: new HarmonyMethod(typeof(F12MenuStyle), nameof(AfterShotLayout)));
    }

    // The menu has worked out its own picture. This replaces the size and what is in it.
    private static void AfterShotLayout(object __instance, object __0)
    {
        try
        {
            if (!_shotFailed && Equals(_guid.GetValue(_shotPage.GetValue(__0)), Plugin.Guid))
            {
                WithRichText(__instance, () => LayOut(__instance, __0));
            }
        }
        catch (Exception e)
        {
            Report(e); // It is the menu's own picture.
        }
    }

    // One screenful of the picture.
    private static bool BeforeTile(object __instance, object __0)
    {
        if (!Shots.TryGetValue(__0, out var pieces))
        {
            return true;
        }

        try
        {
            var skin = _skin.GetValue(__instance);
            var (part, top, height) = ((int)_shotPart.GetValue(__0)!, (int)_shotTop.GetValue(__0)!, (int)_shotHeight.GetValue(__0)!);
            var tile = new Rect(0, 0, (int)_shotWidth.GetValue(__0)!, height);
            Fill(skin, tile, new Color { a = 1 }); // The window's colour can be see-through.
            Fill(skin, tile, _windowColour.GetValue(null));
            WithRichText(__instance, () =>
            {
                foreach (var piece in pieces.Where(p => p.Part == part && p.Top < top + height && p.Top + p.Height > top))
                {
                    piece.Draw(piece.Top - top);
                }
            });
            return false;
        }
        catch (Exception)
        {
            _shotFailed = true; // The menu says that this one failed. The next one is its own.
            throw;
        }
    }

    // The menu shows tags as plain text, so its styles are switched over and put back.
    private static void WithRichText(object menu, Action draw)
    {
        var skin = _skin.GetValue(menu);
        GUIStyle[] styles = [.. new[] { _labelStyle, _descriptionStyle, _mutedStyle }.Select(s => (GUIStyle)s.GetValue(skin))];
        var colour = GUI.color;
        try
        {
            foreach (var style in styles)
            {
                style.richText = true;
            }

            draw();
        }
        finally
        {
            GUI.color = colour;
            foreach (var style in styles)
            {
                style.richText = false;
            }
        }
    }

    // Works out where everything goes, before anything is drawn. A new picture only starts between rows of pouches.
    private static void LayOut(object menu, object shot)
    {
        var skin = _skin.GetValue(menu);
        var page = _shotPage.GetValue(shot);
        var (edge, gap) = (Scaled(menu, 28), Scaled(menu, 20));
        var columns = Screen.width >= Scaled(menu, 1560) ? 2 : 1;
        var width = (int)Math.Min(Scaled(menu, columns == 2 ? 1560 : 820), Screen.width);
        var column = (float)Math.Floor((width - (2 * edge) - ((columns - 1) * gap)) / columns);
        var pieces = new List<Piece>();
        var parts = new List<Vector2>();
        var (y, partTop) = (edge, 0f);

        void Line(GUIContent text, GUIStyle style, bool onTheRight = false)
        {
            var place = new Rect(edge, 0, width - (2 * edge), (float)Math.Ceiling(style.CalcHeight(text, width - (2 * edge))));
            if (onTheRight)
            {
                place.m_Width = (float)Math.Ceiling(style.CalcSize(text).x);
                place.m_XMin = width - edge - place.m_Width;
            }

            pieces.Add(new Piece(parts.Count, y, place.m_Height, at => style.Draw(place with { m_YMin = at }, text, false, false, false, false)));
            y += place.m_Height;
        }

        var sections = ((IEnumerable)_pageSections.GetValue(page)).Cast<object>()
            .Select(s => ((IEnumerable)_sectionRows.GetValue(s)).Cast<object>().ToList())
            .Where(rows => rows.Count > 0 && LiveText.HasCard((string)_section.GetValue(rows[0]), out _, out _, out _)).ToList();
        var changed = sections.SelectMany(rows => rows).Count(row => _entry.GetValue(row) is ConfigEntryBase entry && IsChanged(entry));
        Line((GUIContent)_pageTitle.GetValue(page), (GUIStyle)_pageTitleStyle.GetValue(skin));
        if (_pageSubtitle.GetValue(page) is GUIContent subtitle)
        {
            Line(new GUIContent(subtitle.text), (GUIStyle)_pageSubtitleStyle.GetValue(skin));
        }

        y += Scaled(menu, 6);
        Line(new GUIContent(changed == 0 ? "Everything is at its default." : $"{Highlighted($"{changed} changed")} from the default."), (GUIStyle)_mutedStyle.GetValue(skin));
        y += Scaled(menu, 14);

        foreach (var side in sections.Select(rows => Box(menu, skin, rows, column)).Chunk(columns))
        {
            var height = side.Max(box => box.Height);
            if (y + height + edge - partTop > TallestPicture && pieces.Count > 0)
            {
                parts.Add(new Vector2 { x = partTop, y = (float)Math.Ceiling(y - gap + edge) });
                partTop = (float)Math.Ceiling(y - gap + edge);
                y = partTop + edge;
            }

            for (var i = 0; i < side.Length; i++)
            {
                var (box, x) = (side[i], edge + (i * (column + gap)));
                pieces.Add(new Piece(parts.Count, y, box.Height, at => box.Draw(x, at)));
            }

            y += height + gap;
        }

        var made = new GUIContent($"BetterBepInEx  ·  {DateTime.Now:yyyy-MM-dd}");
        Line(made, (GUIStyle)_smallStyle.GetValue(skin), onTheRight: true);
        parts.Add(new Vector2 { x = partTop, y = (float)Math.Ceiling(y + edge) });

        // Only now that all of it worked.
        var shown = (List<Vector2>)_shotParts.GetValue(shot);
        shown.Clear();
        shown.AddRange(parts);
        _shotWidth.SetValue(shot, width);
        Shots.AddOrUpdate(shot, pieces);
    }

    private static bool IsChanged(ConfigEntryBase entry) => !Equals(entry.BoxedValue, entry.DefaultValue);

    // A pouch, with everything in it.
    private static (float Height, Action<float, float> Draw) Box(object menu, object skin, List<object> rows, float width)
    {
        LiveText.HasCard((string)_section.GetValue(rows[0]), out var title, out var note, out var colour);
        var lines = new List<(float Height, Action<Rect> Draw)>();
        string group = null;
        LiveText.PairList drawn = null;
        foreach (var row in rows)
        {
            if (_entry.GetValue(row) is not ConfigEntryBase entry)
            {
                continue;
            }

            if (GroupOf(row) is { } next && next != group)
            {
                lines.Add(HeadingLine(menu, skin, group = next, width));
            }

            if (LiveText.ListOf(entry) is not { } list)
            {
                lines.Add(SettingLine(menu, skin, width, entry.Definition.Key, LiveText.For(entry, (string)_plainDescription.GetValue(row)), LiveText.Applies(entry), entry));
            }
            else if (!ReferenceEquals(list, drawn))
            {
                drawn = list;
                int[] picked = [.. Enumerable.Range(0, list.Lines.Count).Where(list.IsPicked)];
                foreach (var i in picked)
                {
                    lines.Add(SettingLine(menu, skin, width, list.Lines[i].Pick.Definition.Key, list.Note(i), list.Applies(), list.Lines[i].Pick, list.Lines[i].Amount));
                }

                if (picked.Length == 0)
                {
                    lines.Add(SettingLine(menu, skin, width, "Barter items", "None picked", false));
                }
            }
        }

        var card = (GUIStyle)_cardTop.GetValue(skin);
        var big = (GUIStyle)_titleStyle.GetValue(skin);
        var small = (GUIStyle)_descriptionStyle.GetValue(skin);
        var (titleText, noteText) = (Text(title), Text(note));
        var bar = (float)Math.Ceiling(big.CalcHeight(titleText, width) + card.padding.top + card.padding.bottom);
        var height = bar + lines.Sum(l => l.Height);
        return (height, (x, y) =>
        {
            var place = new Rect(x, y, width, bar);
            card.Draw(place, false, false, false, false);
            TintTitle(skin, place, colour, true);
            var titleSize = big.CalcSize(titleText);
            var titlePlace = new Rect(x + card.padding.left, y + card.padding.top, titleSize.x, bar - card.padding.top - card.padding.bottom);
            big.Draw(titlePlace, titleText, false, false, false, false);
            var noteHeight = small.CalcHeight(noteText, width);
            small.Draw(
                new Rect(titlePlace.m_XMin + titleSize.x + Scaled(menu, 8), titlePlace.m_YMin + titlePlace.m_Height - noteHeight - Scaled(menu, 1), width / 2, noteHeight),
                noteText, false, false, false, false);

            var at = y + bar;
            for (var i = 0; i < lines.Count; i++)
            {
                var line = new Rect(x, at, width, lines[i].Height);
                ((GUIStyle)(i == lines.Count - 1 ? _cardBottom : _cardMid).GetValue(skin)).Draw(line, false, false, false, false);
                Fill(skin, new Rect(x + Scaled(menu, 16), at, width - Scaled(menu, 32), 1), _divider.GetValue(null));
                lines[i].Draw(line);
                at += lines[i].Height;
            }

            DrawStripe(menu, new Rect(x, y, width, height), new Drawing { StripeColour = colour, TitleHeight = bar, Top = true, Last = true });
        });
    }

    // "Reopen the trader to see changes", or the other one.
    private static (float Height, Action<Rect> Draw) HeadingLine(object menu, object skin, string group, float width)
    {
        var (card, label, text) = ((GUIStyle)_cardMid.GetValue(skin), (GUIStyle)_labelStyle.GetValue(skin), Heading(group));
        var height = (float)Math.Ceiling(label.CalcHeight(text, width));
        return (height + card.padding.top + card.padding.bottom, place => label.Draw(
            new Rect(place.m_XMin + card.padding.left, place.m_YMin + card.padding.top, width - card.padding.left, height), text, false, false, false, false));
    }

    // Its name and note, and up to two boxes with what it is set to.
    private static (float Height, Action<Rect> Draw) SettingLine(
        object menu, object skin, float width, string name, string note, bool applies, ConfigEntryBase entry = null, ConfigEntryBase amount = null)
    {
        var (card, label, small) = ((GUIStyle)_cardMid.GetValue(skin), (GUIStyle)_labelStyle.GetValue(skin), (GUIStyle)_descriptionStyle.GetValue(skin));
        var column = Scaled(menu, 270);
        var room = width - card.padding.left - card.padding.right - Scaled(menu, 20) - column;
        if (entry is not null && IsChanged(entry))
        {
            note += $"\n{Highlighted($"Default: {ValueOf(entry.DefaultValue)}")}";
        }

        var (nameText, noteText) = (new GUIContent(name), new GUIContent(note));
        var nameHeight = (float)Math.Ceiling(label.CalcHeight(nameText, room));
        var noteHeight = (float)Math.Ceiling(small.CalcHeight(noteText, room));
        return (nameHeight + noteHeight + card.padding.top + card.padding.bottom, place =>
        {
            var old = GUI.color;
            GUI.color = old with { a = old.a * (applies ? 1 : 0.4f) };
            var (x, y) = (place.m_XMin + card.padding.left, place.m_YMin + card.padding.top);
            label.Draw(new Rect(x, y, room, nameHeight), nameText, false, false, false, false);
            small.Draw(new Rect(x, y + nameHeight, room, noteHeight), noteText, false, false, false, false);
            var right = place.m_XMin + width - card.padding.right;
            if (entry?.BoxedValue is bool isOn)
            {
                // The menu slides the switch over a few frames. A new one starts where it should be.
                var (switches, key) = ((IDictionary)_switches.GetValue(menu), new object());
                _drawSwitch.Invoke(menu, [new Rect(right - Scaled(menu, 46), y, Scaled(menu, 46), Scaled(menu, 26)), isOn, key, false]);
                switches.Remove(key);
            }
            else if (entry is not null)
            {
                var second = amount is null ? 0 : Scaled(menu, 60);
                if (amount is not null)
                {
                    DrawValue(menu, skin, _numberField, new Rect(right - second, y, second, 0), ValueOf(amount.BoxedValue));
                }

                var isNumber = entry.BoxedValue is int && entry.Description.AcceptableValues is not AcceptableValueList<int>;
                var size = isNumber ? Scaled(menu, 120) : column - (amount is null ? 0 : second + Scaled(menu, 6));
                var left = right - (amount is null ? 0 : second + Scaled(menu, 6)) - size;
                DrawValue(menu, skin, isNumber ? _numberField : _dropdown, new Rect(left, y, size, 0), ValueOf(entry.BoxedValue));
            }

            GUI.color = old;
        });
    }

    // A box with what a setting is set to. kind is the style: a drop-down also gets its arrow.
    private static void DrawValue(object menu, object skin, FieldInfo kind, Rect place, string value)
    {
        var (style, text) = ((GUIStyle)kind.GetValue(skin), Text(value));
        place.m_Height = (float)Math.Ceiling(style.CalcHeight(text, place.m_Width));
        style.Draw(place, text, false, false, false, false);
        if (ReferenceEquals(kind, _dropdown))
        {
            Mark((GUIStyle)_markStyle.GetValue(skin), place, place.m_XMin + place.m_Width - Scaled(menu, 26), Scaled(menu, 18), "▼");
        }
    }

    private static string ValueOf(object value) =>
        value is bool isOn ? isOn ? "On" : "Off" : Convert.ToString(value, CultureInfo.InvariantCulture);
}
