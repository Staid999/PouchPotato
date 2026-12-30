using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace PouchPotato.Client;

/// <summary>
/// Makes this mod's F12 page work like its page in SIC: a box for each pouch with its name inside, one heading for
/// the settings that need the trader reopening and one for those that need a restart, text that follows the setting,
/// and warnings under the setting they are about. The title bar and the stripe down the side of the box are in the
/// pouch's background colour. It adds to what BetterBepInEx draws, and only for this mod's settings. In any other F12 menu,
/// or if a new version of that one changes too much, each setting shows its plain description instead.
/// </summary>
internal static class F12MenuStyle
{
    // Yes, really. This is BetterBepInEx's own ID, so it has to stay exactly like this.
    public const string MenuGuid = "com.mybutthasarash.betterbepinex";

    // The last line of each plain description. It also says which heading the setting goes under.
    public const string Reopen = "Reopen the trader";
    public const string Restart = "Restart the game";

    private static readonly (string Line, string Colour)[] Groups = [(Reopen, "#86EFAC"), (Restart, "#FACC15")];

    private static FieldInfo _skin, _style, _label, _title, _cardTop, _cardMid, _divider, _sectionHeader, _hiddenNote;
    private static FieldInfo _page, _guid, _entry, _section, _plain, _content, _reset, _blocks, _blockRow, _blockHeader, _blockStyle;
    private static FieldInfo _noOptions, _noExpand;
    private static PropertyInfo _scaleOf;
    private static MethodInfo _scale, _fill, _make, _roundedPart, _newTexture;

    private static readonly ConditionalWeakTable<object, StrongBox<string>> Shown = new();
    private static readonly Dictionary<string, GUIContent> Contents = new();
    // Made by the menu for its size and theme, so they are made again when it replaces its own.
    private static object _madeFor;
    private static GUIStyle _roundTop;
    private static Texture2D _fade, _corner;
    private static float _titleHeight, _headingHeight, _changedMark;
    private static int _block;

    /// <summary>What was changed before a setting was drawn, to put back afterwards.</summary>
    private struct Drawing
    {
        public GUIStyle Rich;
        public bool Group;
        public bool Greyed;
        public bool Top;
        public bool Last;
        public float Title;
        public string Stripe;
    }

    public static bool Enable(Harmony harmony)
    {
        var menu = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "BetterBepInEx")
            ?.GetType("BetterBepInEx.MenuWindow");
        if (menu is null)
        {
            return false; // A different F12 menu.
        }

        var draw = Method(menu, "DrawRow", 6);
        var drawBlock = Method(menu, "DrawBlock", 2);
        var row = draw.GetParameters()[0].ParameterType;
        _skin = Field(menu, "_skin");
        var skin = _skin.FieldType;
        _style = Field(skin, "Description");
        _label = Field(skin, "Label");
        _title = Field(skin, "Title");
        _sectionHeader = Field(skin, "SectionHeader");
        _hiddenNote = Field(skin, "HiddenNote");
        _cardTop = Field(skin, "CardTop");
        _cardMid = Field(skin, "CardMid");
        _divider = Field(skin, "Divider");
        _fill = Method(skin, "Fill", 3);
        _make = Method(skin, "Make", 3);
        _roundedPart = Method(skin, "RoundedPart", 5);
        _newTexture = Method(skin, "NewTexture", 2);
        _scaleOf = AccessTools.Property(skin, "Scale") ?? throw new MissingMemberException("Scale is not in this version of the menu");
        _scale = Method(menu, "U", 1);
        _noOptions = Field(menu, "NoOptions");
        _noExpand = Field(menu, "NoExpand");
        _page = Field(row, "Page");
        _guid = Field(_page.FieldType, "Guid");
        _entry = Field(row, "Entry");
        _section = Field(row, "Section");
        _plain = Field(row, "Description");
        _content = Field(row, "DescriptionContent");
        _reset = Field(row, "ResetLabel");
        _blocks = Field(menu, "_blocks");
        var block = _blocks.FieldType.GetGenericArguments()[0];
        _blockRow = Field(block, "Row");
        _blockHeader = Field(block, "Header");
        _blockStyle = Field(block, "Style");

        harmony.Patch(_fill, prefix: new HarmonyMethod(typeof(F12MenuStyle), nameof(BeforeFill)));
        harmony.Patch(drawBlock, prefix: new HarmonyMethod(typeof(F12MenuStyle), nameof(BeforeBlock)));
        harmony.Patch(draw,
            prefix: new HarmonyMethod(typeof(F12MenuStyle), nameof(Before)),
            finalizer: new HarmonyMethod(typeof(F12MenuStyle), nameof(After)));
        return true;
    }

    // The menu's list is made of blocks: a pouch's name, or a setting.
    private static void BeforeBlock(object __instance, int __0)
    {
        _block = __0;
        try
        {
            // The name goes in the box instead, so the one above it becomes a small gap.
            var blocks = (IList)_blocks.GetValue(__instance);
            var block = blocks[__0];
            var skin = _skin.GetValue(__instance);
            if (_blockRow.GetValue(block) is null && ReferenceEquals(_blockStyle.GetValue(block), _sectionHeader.GetValue(skin))
                && __0 + 1 < blocks.Count && _blockRow.GetValue(blocks[__0 + 1]) is { } row && IsOurs(row)
                && LiveText.HasCard((string)_section.GetValue(row), out _, out _, out _))
            {
                _blockHeader.SetValue(block, new GUIContent(""));
                _blockStyle.SetValue(block, _hiddenNote.GetValue(skin));
                blocks[__0] = block;
            }
        }
        catch (Exception)
        {
            // The name shows twice.
        }
    }

    // Harmony numbers the arguments: the setting, its mod's name shown, first in its card, last, out of sight, place.
    private static void Before(object __instance, object __0, ref bool __2, bool __3, bool __4, ref Rect __5, out Drawing __state)
    {
        __state = default;
        try
        {
            if (!IsOurs(__0))
            {
                return;
            }

            // Unity asks for the layout first and then draws it, and both have to see the same text.
            var now = Event.current.type;
            if (now == EventType.Layout)
            {
                SetText(__0);
                if (_reset.GetValue(__0) is null)
                {
                    // Without the menu's tip, "Back to Violet". That can show when the mouse is somewhere else.
                    _reset.SetValue(__0, new GUIContent("Reset"));
                }
            }

            var skin = _skin.GetValue(__instance);
            __state.Rich = (GUIStyle)_style.GetValue(skin);
            __state.Rich.richText = true;

            // A search or the Changed filter can leave any setting at the top of its pouch or its group.
            var above = RowAbove(__instance);
            var section = (string)_section.GetValue(__0);
            var hasCard = LiveText.HasCard(section, out var title, out var note, out var colour);
            var newSection = above is null || (string)_section.GetValue(above) != section;
            var group = GroupOf(__0);
            var newGroup = group is not null && (newSection || group != GroupOf(above));
            __state.Stripe = now == EventType.Repaint && !__4 ? colour : null;
            __state.Top = __2;
            __state.Last = __3;
            if ((hasCard && newSection) || newGroup)
            {
                // These go in one group with the setting under them, so the menu measures them as one.
                GUILayout.BeginVertical((Il2CppReferenceArray<GUILayoutOption>)_noOptions.GetValue(null));
                __state.Group = true;
                var height = 0f;
                if (hasCard && newSection)
                {
                    DrawTitle(__instance, skin, title, note, colour, __2, now == EventType.Repaint);
                    height += _titleHeight;
                    __state.Title = _titleHeight;
                    __2 = false; // The title is the top of the box now.
                }

                if (newGroup)
                {
                    DrawHeading(__instance, skin, group, __2, now == EventType.Repaint, __4);
                    height += _headingHeight;
                    __2 = false;
                }

                if (__5.m_Width > 0)
                {
                    // Where the menu lights the setting up under the mouse. Not the title or heading.
                    __5.m_YMin += height;
                    __5.m_Height -= height;
                }
            }

            if (GUI.enabled && _entry.GetValue(__0) is ConfigEntryBase entry && !LiveText.Applies(entry))
            {
                GUI.enabled = false;
                __state.Greyed = true;
            }

            _changedMark = hasCard ? Scaled(__instance, 3) : 0;
        }
        catch (Exception)
        {
            // The setting itself is still drawn, just without the extras.
        }
    }

    // The menu marks a changed setting with a thin line, which looks odd beside the stripe. Its Reset link says the same.
    private static bool BeforeFill(Rect __0) => _changedMark <= 0 || __0.m_Width != _changedMark;

    // A finalizer, so it runs even if the menu stops halfway through a setting.
    private static void After(object __instance, Drawing __state, Exception __exception)
    {
        _changedMark = 0;
        if (__state.Rich is not null)
        {
            __state.Rich.richText = false;
        }

        if (__state.Greyed)
        {
            GUI.enabled = true;
        }

        if (__exception is not null)
        {
            return;
        }

        if (__state.Group)
        {
            GUILayout.EndVertical();
        }

        if (__state.Stripe is not null)
        {
            DrawStripe(__instance, GUILayoutUtility.GetLastRect(), __state);
        }
    }

    // Each setting draws its own piece. The stripe fades in down the title bar, and ends along the round corner.
    private static void DrawStripe(object menu, Rect place, Drawing setting)
    {
        var skin = _skin.GetValue(menu);
        MakePieces(skin);
        var colour = Colour(setting.Stripe, 1);
        var corner = Scaled(menu, 8);
        var bottom = place.m_YMin + place.m_Height;
        place.m_Width = Scaled(menu, 4);
        if (setting.Title > 0)
        {
            var start = setting.Top ? corner : 0;
            Fill(skin, place with { m_YMin = place.m_YMin + start, m_Height = setting.Title - start }, colour, _fade);
        }

        var from = place.m_YMin + setting.Title;
        var to = setting.Last ? bottom - corner : bottom;
        Fill(skin, place with { m_YMin = from, m_Height = to - from }, colour);
        if (setting.Last)
        {
            Fill(skin, place with { m_YMin = to, m_Height = corner }, colour, _corner);
        }
    }

    // Space is kept for the text first, then it is drawn on top of the colour.
    private static void DrawTitle(object menu, object skin, string title, string note, string colour, bool top, bool repaint)
    {
        var card = (GUIStyle)(top ? _cardTop : _cardMid).GetValue(skin);
        var big = (GUIStyle)_title.GetValue(skin);
        var small = (GUIStyle)_style.GetValue(skin);
        var titleText = Text(title);
        var noteText = Text(note);
        GUILayout.BeginHorizontal(card, (Il2CppReferenceArray<GUILayoutOption>)_noOptions.GetValue(null));
        var titlePlace = GUILayoutUtility.GetRect(titleText, big, (Il2CppReferenceArray<GUILayoutOption>)_noExpand.GetValue(null));
        var notePlace = GUILayoutUtility.GetRect(noteText, small, (Il2CppReferenceArray<GUILayoutOption>)_noOptions.GetValue(null));
        GUILayout.EndHorizontal();
        if (!repaint)
        {
            return;
        }

        var place = GUILayoutUtility.GetLastRect();
        _titleHeight = place.m_Height;
        var tint = Colour(colour, 0.3f);
        MakePieces(skin);
        if (top && _roundTop is not null)
        {
            var old = GUI.color;
            tint.a *= old.a;
            GUI.color = tint;
            _roundTop.Draw(place, false, false, false, false);
            GUI.color = old;
        }
        else
        {
            Fill(skin, place, tint);
        }

        big.Draw(titlePlace, titleText, false, false, false, false);
        notePlace.m_XMin += Scaled(menu, 8);
        notePlace.m_Width -= Scaled(menu, 8);
        notePlace.m_YMin = titlePlace.m_YMin + titlePlace.m_Height - notePlace.m_Height - Scaled(menu, 1); // Along the bottom of the title.
        small.Draw(notePlace, noteText, false, false, false, false);
    }

    // All white, and coloured when they are drawn.
    private static void MakePieces(object skin)
    {
        var current = _cardTop.GetValue(skin);
        if (ReferenceEquals(_madeFor, current))
        {
            return;
        }

        _madeFor = current;
        (_roundTop, _fade, _corner) = (null, null, null);
        try
        {
            _roundTop = (GUIStyle)_make.Invoke(skin, [null, _roundedPart.Invoke(skin, [White(1), 8, White(1), true, false]), 8]);

            // A texture's first row is its bottom one.
            _fade = Picture(skin, 1, 32, (_, y) => 1 - (y / 31f));

            // The part of the box's bottom left corner that the stripe covers, with the same soft edge.
            var scale = (float)_scaleOf.GetValue(skin)!;
            var radius = Math.Max(1, (int)Math.Round(8 * scale));
            _corner = Picture(skin, Math.Max(1, (int)Math.Round(4 * scale)), radius, (x, y) =>
            {
                var (across, up) = (radius - x - 0.5, radius - y - 0.5);
                return (float)Math.Clamp(radius - Math.Sqrt((across * across) + (up * up)) + 0.5, 0, 1);
            });
        }
        catch (Exception)
        {
            // Square ends.
        }
    }

    private static Texture2D Picture(object skin, int width, int height, Func<int, int, float> alpha)
    {
        var pixels = new Color[width * height];
        for (var i = 0; i < pixels.Length; i++)
        {
            pixels[i] = White(alpha(i % width, i / width));
        }

        var picture = (Texture2D)_newTexture.Invoke(skin, [width, height]);
        picture.SetPixels(pixels);
        picture.Apply();
        return picture;
    }

    private static Color White(float alpha) => new() { r = 1, g = 1, b = 1, a = alpha };

    private static void DrawHeading(object menu, object skin, string group, bool top, bool repaint, bool offscreen)
    {
        var none = (Il2CppReferenceArray<GUILayoutOption>)_noOptions.GetValue(null);
        var card = (GUIStyle)(top ? _cardTop : _cardMid).GetValue(skin);
        var label = (GUIStyle)_label.GetValue(skin);
        var heading = Heading(group);
        GUILayout.BeginHorizontal(card, none);
        label.richText = true;
        GUILayout.Label(heading, label, none);
        label.richText = false;
        GUILayout.EndHorizontal();
        if (!repaint)
        {
            return;
        }

        var place = GUILayoutUtility.GetLastRect();
        _headingHeight = place.m_Height;
        if (!top && !offscreen)
        {
            var margin = Scaled(menu, 16);
            var line = new Rect { m_XMin = place.m_XMin + margin, m_YMin = place.m_YMin, m_Width = place.m_Width - (2 * margin), m_Height = 1 };
            Fill(skin, line, _divider.GetValue(null));
        }
    }

    private static GUIContent Heading(string group)
    {
        var colour = Groups.First(g => g.Line == group).Colour;
        return Text($"<b><color={colour}>{group} to see changes</color></b>");
    }

    private static GUIContent Text(string text)
    {
        if (!Contents.TryGetValue(text, out var content))
        {
            Contents[text] = content = new GUIContent(text);
        }

        return content;
    }

    private static float Scaled(object menu, float size) => (float)_scale.Invoke(menu, [size])!;

    private static void Fill(object skin, Rect place, object colour, Texture2D texture = null) => _fill.Invoke(skin, [place, colour, texture]);

    private static Color Colour(string hex, float alpha)
    {
        var rgb = Convert.ToInt32(hex[1..], 16);
        return new Color { r = (rgb >> 16) / 255f, g = ((rgb >> 8) & 255) / 255f, b = (rgb & 255) / 255f, a = alpha };
    }

    private static void SetText(object row)
    {
        if (_content.GetValue(row) is not GUIContent content)
        {
            return;
        }

        var text = LiveText.For(_entry.GetValue(row) as ConfigEntryBase, (string)_plain.GetValue(row));
        var shown = Shown.GetValue(row, _ => new StrongBox<string>());
        if (shown.Value != text)
        {
            content.text = text;
            shown.Value = text;
        }
    }

    // Null if the one above is a name, a gap or another mod's.
    private static object RowAbove(object menu)
    {
        var blocks = (IList)_blocks.GetValue(menu);
        return _block > 0 && _block <= blocks.Count && _blockRow.GetValue(blocks[_block - 1]) is { } row && IsOurs(row) ? row : null;
    }

    private static string GroupOf(object row)
    {
        var plain = (string)_plain.GetValue(row);
        foreach (var (line, _) in Groups)
        {
            if (plain is not null && plain.EndsWith(line, StringComparison.Ordinal))
            {
                return line;
            }
        }

        return null;
    }

    private static bool IsOurs(object row) => _guid.GetValue(_page.GetValue(row)) is Plugin.Guid;

    private static FieldInfo Field(Type type, string name) =>
        AccessTools.Field(type, name) ?? throw new MissingMemberException($"{name} is not in this version of the menu");

    private static MethodInfo Method(Type type, string name, int arguments) =>
        AccessTools.GetDeclaredMethods(type).SingleOrDefault(m => m.Name == name && m.GetParameters().Length == arguments)
        ?? throw new MissingMemberException($"{name} is not in this version of the menu");
}
