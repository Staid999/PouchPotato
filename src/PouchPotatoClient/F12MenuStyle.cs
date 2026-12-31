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
/// pouch's background colour. The barter items are a list with their amounts beside them.
/// It adds to what BetterBepInEx draws, and only for this mod's settings. In any other F12 menu, or if a new version of
/// that one changes too much, each setting shows its plain description instead.
/// </summary>
internal static partial class F12MenuStyle
{
    // Yes, really. This is BetterBepInEx's own ID, so it has to stay exactly like this.
    public const string MenuGuid = "com.mybutthasarash.betterbepinex";

    // The last line of each plain description. It also says which heading the setting goes under.
    public const string Reopen = "Reopen the trader";
    public const string Restart = "Restart the game";

    private static readonly (string Line, string Colour)[] Groups = [(Reopen, "#86EFAC"), (Restart, "#FACC15")];

    // Parts of the menu, found by name in Enable. None of them are public, and a new version of the menu can lack some.
    private static FieldInfo _skin, _descriptionStyle, _labelStyle, _titleStyle, _cardTop, _cardMid, _divider, _sectionHeader, _hiddenNote;
    private static FieldInfo _rowPage, _guid, _entry, _section, _plainDescription, _descriptionContent, _resetLabel, _blocks, _blockRow, _blockHeader, _blockStyle;
    private static FieldInfo _noOptions, _noExpand;
    private static PropertyInfo _menuScale;
    private static MethodInfo _scaleSize, _fill, _makeStyle, _roundedPart, _newTexture;

    // The text that is in each label now.
    private static readonly ConditionalWeakTable<object, StrongBox<string>> Shown = new();

    /// <summary>Everything in a drop-down, and what was left out of it last time.</summary>
    private sealed record Choices(object[] Values, GUIContent[] Labels)
    {
        public object[] Taken = [];
    }

    private static readonly ConditionalWeakTable<object, Choices> AllChoices = new();
    // Labels for text that never or hardly ever changes, so they are not made again for every frame.
    private static readonly Dictionary<string, GUIContent> Contents = new();
    // Made by the menu for its size and theme, so they are made again when it replaces its own.
    private static object _madeFor;
    private static GUIStyle _roundTop;
    private static Texture2D _fade, _corner;
    // Measured while drawing, and used for the setting under them in the next layout.
    private static float _titleHeight, _headingHeight;
    private static float _changedMarkWidth; // Of the menu's line beside a changed setting. 0 while other things are drawn.
    private static int _currentBlock; // The place in the menu's list of what is being drawn.
    private static FieldInfo _plugin, _showDescriptions, _nameContent;
    private static FieldInfo _options, _optionLabels;
    private static FieldInfo _cardBottom, _cardSingle, _numberField, _valueWidth, _model, _rowsByEntry;
    private static MethodInfo _drawDropdown, _drawEditField, _widthOption, _isExitGui, _isArgument;
    private static bool _listFailed; // The barter items are the menu's own rows from then on.
    private static FieldInfo _openPage;
    private static Action<string> _problem;
    private static bool _reported;

    // Worked out when the menu asks for the layout, and used until it asks again. A click can change a setting
    // halfway through drawing, and the page must not change shape before the next layout.
    private static readonly ConditionalWeakTable<object, Plan> Plans = new();

    private sealed class Plan
    {
        public bool Shown = true;
        public bool Top; // Of the box.
        public bool Last; // In the box.
        public bool NewSection; // Has the pouch's title above it.
        public bool NewGroup; // Has a heading above it.
    }

    /// <summary>What was changed before a setting was drawn, to put back afterwards.</summary>
    private struct Drawing
    {
        public GUIStyle DescriptionStyle; // These two take rich text while the setting is drawn.
        public GUIStyle NameStyle;
        public bool IsGrouped; // With the title or heading above it.
        public bool Greyed;
        public bool Top;
        public bool Last;
        public float TitleHeight;
        public string StripeColour;
    }

    /// <param name="problem">Told once if something goes wrong while drawing.</param>
    public static bool Enable(Harmony harmony, Action<string> problem)
    {
        _problem = problem;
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
        _descriptionStyle = Field(skin, "Description");
        _labelStyle = Field(skin, "Label");
        _titleStyle = Field(skin, "Title");
        _sectionHeader = Field(skin, "SectionHeader");
        _hiddenNote = Field(skin, "HiddenNote");
        _cardTop = Field(skin, "CardTop");
        _cardMid = Field(skin, "CardMid");
        _divider = Field(skin, "Divider");
        _fill = Method(skin, "Fill", 3);
        _makeStyle = Method(skin, "Make", 3);
        _roundedPart = Method(skin, "RoundedPart", 5);
        _newTexture = Method(skin, "NewTexture", 2);
        _menuScale = AccessTools.Property(skin, "Scale") ?? throw new MissingMemberException("Scale is not in this version of the menu");
        _scaleSize = Method(menu, "U", 1);
        _noOptions = Field(menu, "NoOptions");
        _noExpand = Field(menu, "NoExpand");
        _rowPage = Field(row, "Page");
        _guid = Field(_rowPage.FieldType, "Guid");
        _entry = Field(row, "Entry");
        _section = Field(row, "Section");
        _plainDescription = Field(row, "Description");
        _descriptionContent = Field(row, "DescriptionContent");
        _resetLabel = Field(row, "ResetLabel");
        _blocks = Field(menu, "_blocks");
        var block = _blocks.FieldType.GetGenericArguments()[0];
        _blockRow = Field(block, "Row");
        _blockHeader = Field(block, "Header");
        _blockStyle = Field(block, "Style");
        _plugin = Field(menu, "_plugin");
        _showDescriptions = Field(_plugin.FieldType, "ShowDescriptions");
        _nameContent = Field(row, "Name");
        _options = Field(row, "Options");
        _optionLabels = Field(row, "OptionLabels");
        _cardBottom = Field(skin, "CardBottom");
        _cardSingle = Field(skin, "CardSingle");
        _numberField = Field(skin, "NumberField");
        _valueWidth = Field(menu, "_valueWidth");
        _model = Field(menu, "_model");
        _rowsByEntry = Field(_model.FieldType, "_rowsByEntry");
        _drawDropdown = Method(menu, "DrawDropdown", 1);
        _drawEditField = Method(menu, "DrawEditField", 3);
        _widthOption = Method(menu, "W", 1);
        var errors = menu.Assembly.GetType("BetterBepInEx.Il2CppErrors") ?? throw new MissingMemberException("Il2CppErrors is not in this version of the menu");
        _isExitGui = Method(errors, "IsExitGui", 1);
        _isArgument = Method(errors, "IsArgument", 1);

        try
        {
            harmony.Patch(_fill, prefix: new HarmonyMethod(typeof(F12MenuStyle), nameof(BeforeFill)));
            harmony.Patch(drawBlock, prefix: new HarmonyMethod(typeof(F12MenuStyle), nameof(BeforeBlock)));
            harmony.Patch(draw,
                prefix: new HarmonyMethod(typeof(F12MenuStyle), nameof(BeforeRow)),
                finalizer: new HarmonyMethod(typeof(F12MenuStyle), nameof(AfterRow)));
        }
        catch (Exception)
        {
            // Half of it would be worse than none: the names would be gone from above the boxes, but not be in them.
            harmony.UnpatchSelf();
            throw;
        }

        try
        {
            EnableList(harmony, menu, skin);
        }
        catch (Exception e)
        {
            Report(e); // The rest of the page doesn't need it.
        }

        try
        {
            EnableScreenshot(harmony, menu, skin);
        }
        catch (Exception e)
        {
            Report(e); // It is the menu's own picture.
        }

        try
        {
            _openPage = Field(menu, "_page");
            harmony.Patch(Method(menu, "DrawTooltip", 0), prefix: new HarmonyMethod(typeof(F12MenuStyle), nameof(BeforeTip)));
        }
        catch (Exception e)
        {
            Report(e); // A tip can stay on the page.
        }

        return true;
    }

    // Unity also gives the tip of whatever has the keyboard, wherever the mouse is. Tab, and Alt+Tab with it, goes from the menu's
    // search box to the buttons after it, so the tip of one of those would stay on the page. The boxes to type in all have a name.
    private static void BeforeTip(object __instance)
    {
        try
        {
            if (Event.current.type == EventType.Repaint && Equals(_openPage.GetValue(__instance), Plugin.Guid)
                && GUIUtility.keyboardControl != 0 && string.IsNullOrEmpty(GUI.GetNameOfFocusedControl()))
            {
                GUIUtility.keyboardControl = 0;
            }
        }
        catch (Exception e)
        {
            Report(e);
        }
    }

    // Once, or it would fill the log: this can happen many times a second.
    private static void Report(Exception e)
    {
        if (!_reported)
        {
            _reported = true;
            _problem?.Invoke(e.ToString());
        }
    }

    // The menu's list is made of blocks: a pouch's name, or a setting.
    private static void BeforeBlock(object __instance, int __0)
    {
        _currentBlock = __0;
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
        catch (Exception e)
        {
            Report(e); // The name shows twice.
        }
    }

    // Harmony numbers the arguments: the setting, its mod's name shown, first in its card, last, out of sight, place.
    private static bool BeforeRow(object __instance, object __0, ref bool __2, ref bool __3, bool __4, ref Rect __5, out Drawing __state)
    {
        __state = default;
        LiveText.PairList list = null;
        try
        {
            if (!IsOurs(__0))
            {
                return true;
            }

            // Unity asks for the layout first and then draws it, and both have to see the same text.
            var now = Event.current.type;
            var plan = Plans.GetOrCreateValue(__0);
            if (now == EventType.Layout)
            {
                MakePlan(__instance, __0, __2, __3, plan);
                SetText(__instance, __0);
                if (_resetLabel.GetValue(__0) is null)
                {
                    // Without the menu's tip, "Back to Violet". That can show when the mouse is somewhere else.
                    _resetLabel.SetValue(__0, new GUIContent("Reset"));
                }
            }

            if (!plan.Shown)
            {
                GUILayout.Space(0); // The menu measures whatever was drawn last, so there has to be something.
                return false;
            }

            var skin = _skin.GetValue(__instance);
            __state.DescriptionStyle = (GUIStyle)_descriptionStyle.GetValue(skin);
            __state.DescriptionStyle.richText = true;
            var hasCard = LiveText.HasCard((string)_section.GetValue(__0), out var title, out var note, out var colour);
            var group = GroupOf(__0);
            var (newSection, newGroup) = (plan.NewSection, plan.NewGroup);
            (__2, __3) = (plan.Top, plan.Last);
            __state.StripeColour = now == EventType.Repaint && !__4 ? colour : null;
            __state.Top = __2;
            __state.Last = __3;
            if ((hasCard && newSection) || newGroup)
            {
                // These go in one group with the setting under them, so the menu measures them as one.
                GUILayout.BeginVertical((Il2CppReferenceArray<GUILayoutOption>)_noOptions.GetValue(null));
                __state.IsGrouped = true;
                var height = 0f;
                if (hasCard && newSection)
                {
                    DrawTitle(__instance, skin, title, note, colour, __2, now == EventType.Repaint);
                    height += _titleHeight;
                    __state.TitleHeight = _titleHeight;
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

            // After the heading, which uses the same style and switches this off again.
            if (!ShowsDescriptions(__instance))
            {
                __state.NameStyle = (GUIStyle)_labelStyle.GetValue(skin);
                __state.NameStyle.richText = true;
            }

            if (GUI.enabled && _entry.GetValue(__0) is ConfigEntryBase entry && !LiveText.Applies(entry))
            {
                GUI.enabled = false;
                __state.Greyed = true;
            }

            _changedMarkWidth = hasCard ? Scaled(__instance, 3) : 0;
            list = _listFailed ? null : LiveText.ListOf(_entry.GetValue(__0) as ConfigEntryBase);
        }
        catch (Exception e)
        {
            Report(e); // The setting itself is still drawn, just without the extras.
        }

        if (list is null)
        {
            return true;
        }

        try
        {
            DrawPairs(__instance, list, __2, __3);
        }
        catch (Exception e) when (!IsFromUnity(e))
        {
            // From the next layout they are drawn one by one, the menu's own way. Without this, nobody could use the menu at all.
            _listFailed = true;
            Report(e);
        }

        return false;
    }

    // Unity can stop a page halfway by throwing. The menu knows what to do then, so it has to hear about it.
    private static bool IsFromUnity(Exception e) => (bool)_isExitGui.Invoke(null, [e])! || (bool)_isArgument.Invoke(null, [e])!;

    // In one box piece, so there are no lines between them: they belong to the switch above.
    private static void DrawPairs(object menu, LiveText.PairList list, bool top, bool last)
    {
        var skin = _skin.GetValue(menu);
        var rows = (IDictionary)_rowsByEntry.GetValue(_model.GetValue(menu));
        var none = (Il2CppReferenceArray<GUILayoutOption>)_noOptions.GetValue(null);
        var card = (GUIStyle)(top && last ? _cardSingle : top ? _cardTop : last ? _cardBottom : _cardMid).GetValue(skin);
        var name = (GUIStyle)_labelStyle.GetValue(skin);
        var small = (GUIStyle)_descriptionStyle.GetValue(skin);
        var notes = ShowsDescriptions(menu);
        var number = _numberField.GetValue(skin);
        var column = (float)_valueWidth.GetValue(menu)!;
        var (gap, box) = (Scaled(menu, 6), Scaled(menu, 72));
        var enabled = GUI.enabled;
        object RowOf(ConfigEntryBase entry) => rows[entry] ?? throw new InvalidOperationException($"The menu has no row for {entry.Definition.Key}");
        try
        {
            GUILayout.BeginHorizontal(card, none);
            GUILayout.BeginVertical(none);
            for (var i = 0; i < list.Lines.Count; i++)
            {
                if (i > 0)
                {
                    GUILayout.Space(notes ? 2 * gap : gap);
                }

                var isUsed = list.Applies() && list.IsPicked(i);
                GUI.enabled = enabled && isUsed;
                GUILayout.BeginHorizontal(none);
                GUILayout.BeginVertical(none);
                if (!notes)
                {
                    GUILayout.Space(gap); // Level with the text in the boxes.
                }

                GUILayout.Label(Text(list.Lines[i].Pick.Definition.Key), name, none);
                if (notes)
                {
                    GUILayout.Label(Text(list.Note(i)), small, none);
                }

                GUILayout.EndVertical();
                GUILayout.Space(Scaled(menu, 20));
                GUI.enabled = enabled && list.Applies();

                var pick = RowOf(list.Lines[i].Pick);
                LeaveOutTaken(pick, list, i);

                // The drop-down is as wide as the menu's column, so that is made narrower while it is drawn.
                _valueWidth.SetValue(menu, column - gap - box);
                Call(_drawDropdown, menu, pick);
                _valueWidth.SetValue(menu, column);
                GUILayout.Space(gap);
                GUI.enabled = enabled && isUsed;
                Call(_drawEditField, menu, RowOf(list.Lines[i].Amount), number, _widthOption.Invoke(menu, [box]));
                GUILayout.EndHorizontal();
            }

            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
        }
        finally
        {
            _valueWidth.SetValue(menu, column);
            GUI.enabled = enabled;
        }
    }

    // What is picked on one line can't be picked on another.
    private static void LeaveOutTaken(object row, LiveText.PairList list, int line)
    {
        var all = AllChoices.GetValue(row, r => new Choices((object[])_options.GetValue(r), (GUIContent[])_optionLabels.GetValue(r)));
        var own = list.Lines[line].Pick.BoxedValue;
        object[] taken = [.. Enumerable.Range(0, list.Lines.Count).Where(list.IsPicked).Select(i => list.Lines[i].Pick.BoxedValue).Where(v => !v.Equals(own))];
        if (taken.SequenceEqual(all.Taken))
        {
            return;
        }

        all.Taken = taken;
        int[] left = [.. Enumerable.Range(0, all.Values.Length).Where(i => !taken.Contains(all.Values[i]))];
        _options.SetValue(row, left.Select(i => all.Values[i]).ToArray());
        _optionLabels.SetValue(row, left.Select(i => all.Labels[i]).ToArray());
    }

    // Without this, anything thrown would arrive in a wrapper that the menu doesn't look inside.
    private static object Call(MethodInfo method, object target, params object[] arguments) =>
        method.Invoke(target, BindingFlags.DoNotWrapExceptions, null, arguments, null);

    // A search or the Changed filter can leave any setting at the top of its pouch or its group.
    private static void MakePlan(object menu, object row, bool first, bool last, Plan plan)
    {
        var blocks = (IList)_blocks.GetValue(menu);
        plan.Shown = IsShown(blocks, _currentBlock);
        var above = Neighbour(blocks, -1, out var skipped);
        plan.Top = first || (skipped && above is null);
        plan.Last = last || (Neighbour(blocks, 1, out skipped) is null && skipped);
        plan.NewSection = above is null || !Equals(_section.GetValue(above), _section.GetValue(row));
        plan.NewGroup = GroupOf(row) is { } group && (plan.NewSection || group != GroupOf(above));
    }

    // The next setting in that direction that is on the page. Null at the end of the box.
    private static object Neighbour(IList blocks, int step, out bool skipped)
    {
        skipped = false;
        for (var i = _currentBlock + step; i >= 0 && i < blocks.Count; i += step)
        {
            if (RowAt(blocks, i) is not { } row)
            {
                return null;
            }

            if (IsShown(blocks, i))
            {
                return row;
            }

            skipped = true;
        }

        return null;
    }

    // The first setting of a list draws all of it, whichever one that is. The others take no space.
    private static bool IsShown(IList blocks, int block) =>
        ListAt(blocks, block) is not { } list || !ReferenceEquals(list, ListAt(blocks, block - 1));

    private static LiveText.PairList ListAt(IList blocks, int block) =>
        !_listFailed && RowAt(blocks, block) is { } row ? LiveText.ListOf(_entry.GetValue(row) as ConfigEntryBase) : null;

    // Null for a name, a gap, or another mod's setting.
    private static object RowAt(IList blocks, int block) =>
        block >= 0 && block < blocks.Count && _blockRow.GetValue(blocks[block]) is { } row && IsOurs(row) ? row : null;

    private static bool ShowsDescriptions(object menu) => ((ConfigEntry<bool>)_showDescriptions.GetValue(_plugin.GetValue(menu))).Value;

    // The menu marks a changed setting with a thin line, which looks odd beside the stripe. Its Reset link says the same.
    private static bool BeforeFill(Rect __0) => _changedMarkWidth <= 0 || __0.m_Width != _changedMarkWidth;

    // A finalizer, so it runs even if the menu stops halfway through a setting.
    private static void AfterRow(object __instance, Drawing __state, Exception __exception)
    {
        _changedMarkWidth = 0;
        if (__state.DescriptionStyle is not null)
        {
            __state.DescriptionStyle.richText = false;
        }

        if (__state.NameStyle is not null)
        {
            __state.NameStyle.richText = false;
        }

        if (__state.Greyed)
        {
            GUI.enabled = true;
        }

        if (__exception is not null)
        {
            return;
        }

        if (__state.IsGrouped)
        {
            GUILayout.EndVertical();
        }

        if (__state.StripeColour is not null)
        {
            DrawStripe(__instance, GUILayoutUtility.GetLastRect(), __state);
        }
    }

    // Each setting draws its own piece. The stripe fades in down the title bar, and ends along the round corner.
    private static void DrawStripe(object menu, Rect place, Drawing setting)
    {
        var skin = _skin.GetValue(menu);
        MakePieces(skin);
        var colour = Colour(setting.StripeColour, 1);
        var corner = Scaled(menu, 8);
        var bottom = place.m_YMin + place.m_Height;
        place.m_Width = Scaled(menu, 4);
        if (setting.TitleHeight > 0)
        {
            var start = setting.Top ? corner : 0;
            Fill(skin, place with { m_YMin = place.m_YMin + start, m_Height = setting.TitleHeight - start }, colour, _fade);
        }

        var from = place.m_YMin + setting.TitleHeight;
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
        var big = (GUIStyle)_titleStyle.GetValue(skin);
        var small = (GUIStyle)_descriptionStyle.GetValue(skin);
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
        TintTitle(skin, place, colour, top);
        big.Draw(titlePlace, titleText, false, false, false, false);
        notePlace.m_XMin += Scaled(menu, 8);
        notePlace.m_Width -= Scaled(menu, 8);
        notePlace.m_YMin = titlePlace.m_YMin + titlePlace.m_Height - notePlace.m_Height - Scaled(menu, 1); // Along the bottom of the title.
        small.Draw(notePlace, noteText, false, false, false, false);
    }

    // The pouch's background colour over the title bar, with round corners at the top of a box.
    private static void TintTitle(object skin, Rect place, string colour, bool top)
    {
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
            _roundTop = (GUIStyle)_makeStyle.Invoke(skin, [null, _roundedPart.Invoke(skin, [White(1), 8, White(1), true, false]), 8]);

            // A texture's first row is its bottom one.
            _fade = Picture(skin, 1, 32, (_, y) => 1 - (y / 31f));

            // The part of the box's bottom left corner that the stripe covers, with the same soft edge.
            var scale = (float)_menuScale.GetValue(skin)!;
            var radius = Math.Max(1, (int)Math.Round(8 * scale));
            _corner = Picture(skin, Math.Max(1, (int)Math.Round(4 * scale)), radius, (x, y) =>
            {
                var (across, up) = (radius - x - 0.5, radius - y - 0.5);
                return (float)Math.Clamp(radius - Math.Sqrt((across * across) + (up * up)) + 0.5, 0, 1);
            });
        }
        catch (Exception e)
        {
            Report(e); // Square ends.
        }
    }

    // A white picture that is only see-through in places. x and y start at its bottom left.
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

    // One of the two lines that say what to do to see a change.
    private static void DrawHeading(object menu, object skin, string group, bool top, bool repaint, bool offscreen)
    {
        var none = (Il2CppReferenceArray<GUILayoutOption>)_noOptions.GetValue(null);
        var card = (GUIStyle)(top ? _cardTop : _cardMid).GetValue(skin);
        var label = (GUIStyle)_labelStyle.GetValue(skin);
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

    // The menu can be made bigger, so every size goes through this.
    private static float Scaled(object menu, float size) => (float)_scaleSize.Invoke(menu, [size])!;

    private static void Fill(object skin, Rect place, object colour, Texture2D texture = null) => _fill.Invoke(skin, [place, colour, texture]);

    private static Color Colour(string hex, float alpha)
    {
        var rgb = Convert.ToInt32(hex[1..], 16);
        return new Color { r = (rgb >> 16) / 255f, g = ((rgb >> 8) & 255) / 255f, b = (rgb & 255) / 255f, a = alpha };
    }

    private static void SetText(object menu, object row)
    {
        // The player can turn descriptions off. Warnings go under the name then, as they still matter.
        if (_nameContent.GetValue(row) is GUIContent name)
        {
            var entry = _entry.GetValue(row) as ConfigEntryBase;
            var warning = ShowsDescriptions(menu) ? null : LiveText.WarningFor(entry);
            Set(name, entry is null ? null : warning is null ? entry.Definition.Key : $"{entry.Definition.Key}\n{warning}");
        }

        if (_descriptionContent.GetValue(row) is not GUIContent content)
        {
            return;
        }

        Set(content, LiveText.For(_entry.GetValue(row) as ConfigEntryBase, (string)_plainDescription.GetValue(row)));
    }

    // Only when it is different, as this is asked for many times a second.
    private static void Set(GUIContent content, string text)
    {
        var shown = Shown.GetValue(content, _ => new StrongBox<string>());
        if (text is not null && shown.Value != text)
        {
            content.text = text;
            shown.Value = text;
        }
    }

    // Which heading a setting goes under, from the last line of its plain description. Null for neither.
    private static string GroupOf(object row)
    {
        var plain = (string)_plainDescription.GetValue(row);
        foreach (var (line, _) in Groups)
        {
            if (plain is not null && plain.EndsWith(line, StringComparison.Ordinal))
            {
                return line;
            }
        }

        return null;
    }

    private static bool IsOurs(object row) => _guid.GetValue(_rowPage.GetValue(row)) is Plugin.Guid;

    // Both throw if it isn't there, so that part is left to the menu instead of failing while drawing.
    private static FieldInfo Field(Type type, string name) =>
        AccessTools.Field(type, name) ?? throw new MissingMemberException($"{name} is not in this version of the menu");

    private static MethodInfo Method(Type type, string name, int arguments) =>
        AccessTools.GetDeclaredMethods(type).SingleOrDefault(m => m.Name == name && m.GetParameters().Length == arguments)
        ?? throw new MissingMemberException($"{name} is not in this version of the menu");
}
