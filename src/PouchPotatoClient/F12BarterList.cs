using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using PouchPotato.Shared;
using UnityEngine;

namespace PouchPotato.Client;

/// <summary>
/// The open list of a barter item: a search box, and categories that open with a click. If a new version of the menu changes
/// too much for this, it is the menu's own list again, from A to Z.
/// </summary>
internal static partial class F12MenuStyle
{
    // Unity's name for the box, to give it the keyboard.
    private const string SearchName = "PouchPotatoSearch";

    private static FieldInfo _popup, _popupId, _screenMouse, _expand, _recordDepth;
    private static FieldInfo _popupPlace, _popupScroll, _popupFocused, _popupPick;
    private static FieldInfo _popupItem, _searchField, _markStyle, _accent, _textColour;
    private static MethodInfo _closePopup, _searchBox;

    /// <summary>What belongs to one opening of a list. It is gone when the list closes.</summary>
    private sealed class OpenList(string chosen, Dictionary<string, int> places)
    {
        public readonly string Chosen = chosen;
        public readonly Dictionary<string, int> Places = places; // Where each item is in the menu's own list.
        public readonly BarterMenu Menu = new(chosen);
        public (BarterMenu.Line Line, GUIContent Label)[] Lines; // Null when they have to be made again.
        public int FocusTries; // To put the keyboard in the search box.
        public bool HasScrolled;
    }

    private static readonly ConditionalWeakTable<object, OpenList> OpenLists = new();

    private static void EnableList(Harmony harmony, Type menu, Type skin)
    {
        _popup = Field(menu, "_popup");
        _popupId = Field(menu, "PopupId");
        _screenMouse = Field(menu, "_screenMouse");
        _expand = Field(menu, "Expand");
        _recordDepth = Field(_model.FieldType, "RecordDepth");
        _popupPlace = Field(_popup.FieldType, "Rect");
        _popupScroll = Field(_popup.FieldType, "Scroll");
        _popupFocused = Field(_popup.FieldType, "Focused");
        _popupPick = Field(_popup.FieldType, "OnPick");
        _popupItem = Field(skin, "PopupItem");
        _searchField = Field(skin, "SidebarFilter");
        _markStyle = Field(skin, "KeyPlus");
        _accent = Field(skin, "Accent");
        _textColour = Field(skin, "TextColor");
        _closePopup = Method(menu, "ClosePopup", 0);
        _searchBox = Method(menu, "SearchBox", 6);
        harmony.Patch(Method(menu, "DrawPopup", 1), prefix: new HarmonyMethod(typeof(F12MenuStyle), nameof(BeforePopup)));
        harmony.Patch(Method(menu, "OpenPopup", 5), postfix: new HarmonyMethod(typeof(F12MenuStyle), nameof(AfterOpen)));
    }

    // The setting, and the text of everything in its list.
    private static void AfterOpen(object __instance, object __0, GUIContent[] __2)
    {
        try
        {
            if (_listFailed || _entry.GetValue(__0) is not ConfigEntryBase entry || LiveText.ListOf(entry) is null)
            {
                return;
            }

            var popup = _popup.GetValue(__instance);
            var places = new Dictionary<string, int>();
            for (var i = 0; i < __2.Length; i++)
            {
                places[__2[i].text] = i;
            }

            // Room for the search box and for moving the names in a little.
            var place = (Rect)_popupPlace.GetValue(popup)!;
            var isBelow = place.m_YMin > ((Vector2)_screenMouse.GetValue(__instance)!).y;
            var taller = Math.Max(0, Math.Min(Scaled(__instance, 100), isBelow ? Screen.height - place.m_YMin - place.m_Height : place.m_YMin));
            var width = Math.Min(place.m_Width + Scaled(__instance, 40), Screen.width);
            _popupPlace.SetValue(popup, new Rect
            {
                m_XMin = Math.Max(0, Math.Min(place.m_XMin, Screen.width - width)),
                m_YMin = isBelow ? place.m_YMin : place.m_YMin - taller,
                m_Width = width,
                m_Height = place.m_Height + taller,
            });
            _popupScroll.SetValue(popup, new Vector2());
            OpenLists.Add(popup, new OpenList((string)entry.BoxedValue, places));
        }
        catch (Exception e)
        {
            Report(e); // The menu's own list opens.
        }
    }

    // Draws our list instead of the menu's, but only in a pop-up that AfterOpen knows.
    private static bool BeforePopup(object __instance)
    {
        if (_popup.GetValue(__instance) is not { } popup || !OpenLists.TryGetValue(popup, out var list))
        {
            return true;
        }

        var model = _model.GetValue(__instance);
        _recordDepth.SetValue(model, (int)_recordDepth.GetValue(model)! + 1); // What is picked here can be undone.
        try
        {
            DrawList(__instance, popup, list);
        }
        catch (Exception e) when ((bool)_isArgument.Invoke(null, [e])!)
        {
            // Unity, when the list changed between the layout and drawing it. The menu ignores this too.
        }
        catch (Exception e) when (!IsFromUnity(e))
        {
            OpenLists.Remove(popup);
            Report(e);
        }
        finally
        {
            _recordDepth.SetValue(model, (int)_recordDepth.GetValue(model)! - 1);
        }

        return false;
    }

    private static void DrawList(object menu, object popup, OpenList list)
    {
        var skin = _skin.GetValue(menu);
        var none = (Il2CppReferenceArray<GUILayoutOption>)_noOptions.GetValue(null);
        var expand = (Il2CppReferenceArray<GUILayoutOption>)_expand.GetValue(null);
        var item = (GUIStyle)_popupItem.GetValue(skin);
        var heading = (GUIStyle)_descriptionStyle.GetValue(skin);
        var now = Event.current;
        var place = (Rect)_popupPlace.GetValue(popup)!;
        string picked = null;
        var changed = false;
        if (!(bool)_popupFocused.GetValue(popup)!)
        {
            GUI.FocusWindow((int)_popupId.GetValue(null)!);
            _popupFocused.SetValue(popup, true);
        }

        if (now.type == EventType.KeyDown && now.keyCode is KeyCode.Return or KeyCode.KeypadEnter)
        {
            picked = list.Menu.FirstFound(list.Places.ContainsKey);
        }

        // Not in the middle of drawing: everything Unity was told about in the layout has to be drawn.
        if (now.type == EventType.Layout)
        {
            list.Lines ??= [.. list.Menu.Lines(list.Places.ContainsKey).Select(line => (line, new GUIContent(LabelOf(line, list))))];
        }

        if (list.Lines is null)
        {
            return; // The window opened after this layout. The next one has the list.
        }

        var edge = Scaled(menu, 4);
        item.richText = heading.richText = true;
        try
        {
            GUILayout.BeginArea(new Rect(edge, edge, place.m_Width - (2 * edge), place.m_Height - (2 * edge)));
            var typed = (string)Call(_searchBox, menu, SearchName, list.Menu.Search, Text("Search"), _searchField.GetValue(skin), false, expand);
            if (typed != list.Menu.Search)
            {
                list.Menu.Search = typed;
                changed = true;
                _popupScroll.SetValue(popup, new Vector2());
            }

            // Ready to type in. The window has only just opened, so it can take more than one try.
            if (now.type == EventType.Repaint && list.FocusTries < 5 && GUI.GetNameOfFocusedControl() != SearchName)
            {
                list.FocusTries++;
                GUI.FocusControl(SearchName);
            }

            _popupScroll.SetValue(popup, GUILayout.BeginScrollView(
                (Vector2)_popupScroll.GetValue(popup)!, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none, none));
            foreach (var (line, label) in list.Lines)
            {
                switch (line.Kind)
                {
                    case BarterMenu.Kind.Item:
                        if (GUILayout.Button(label, item, expand))
                        {
                            picked = line.Text;
                        }

                        if (line.Text == list.Chosen && !list.HasScrolled && now.type == EventType.Repaint)
                        {
                            list.HasScrolled = true;
                            var y = GUILayoutUtility.GetLastRect().m_YMin - (place.m_Height / 2);
                            _popupScroll.SetValue(popup, new Vector2 { y = Math.Max(0, y) });
                        }

                        break;
                    case BarterMenu.Kind.Category:
                        if (GUILayout.Button(label, item, expand))
                        {
                            list.Menu.Toggle(line.Text);
                            changed = true;
                        }

                        if (now.type == EventType.Repaint)
                        {
                            var row = GUILayoutUtility.GetLastRect();
                            var mark = (GUIStyle)_markStyle.GetValue(skin);
                            Mark(mark, row, row.m_XMin + Scaled(menu, 6), Scaled(menu, 16), line.IsOpen ? "▼" : "►");
                            Mark(mark, row, row.m_XMin + row.m_Width - Scaled(menu, 40), Scaled(menu, 32), $"{line.Count}");
                        }

                        break;
                    default:
                        GUILayout.Space(Scaled(menu, 8));
                        GUILayout.BeginHorizontal(none);
                        GUILayout.Space(Scaled(menu, 10));
                        GUILayout.Label(label, heading, none);
                        GUILayout.EndHorizontal();
                        GUILayout.Space(Scaled(menu, 2));
                        break;
                }
            }

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }
        finally
        {
            item.richText = heading.richText = false;
        }

        if (changed)
        {
            list.Lines = null; // Made again with the next layout.
        }

        if (picked is not null)
        {
            Call(_closePopup, menu);
            GUIUtility.keyboardControl = 0;
            ((Action<int>)_popupPick.GetValue(popup))!(list.Places[picked]);
        }
    }

    // The arrow or the number on a category's line, on top of its button.
    private static void Mark(GUIStyle style, Rect row, float x, float width, string text) =>
        style.Draw(new Rect { m_XMin = x, m_YMin = row.m_YMin, m_Width = width, m_Height = row.m_Height }, Text(text), false, false, false, false);

    // Made once, as a search can match a few hundred names.
    private static string LabelOf(BarterMenu.Line line, OpenList list) => line.Kind switch
    {
        BarterMenu.Kind.Item => new string(' ', 4 * line.Indent) + (line.Text == list.Chosen ? Highlighted(line.Text) : Marked(list.Menu, line.Text)),
        BarterMenu.Kind.Category => $"    {line.Text}",
        BarterMenu.Kind.Heading => HeadingText(line),
        _ => line.Text,
    };

    // The main category in the menu's accent colour, with the category after it if there is one.
    private static string HeadingText(BarterMenu.Line line) =>
        line.Before.Length == 0 ? Highlighted(line.Text)
        : $"<color={Hex(_accent)}>{line.Before}  ></color>  <b><color={Hex(_textColour)}>{line.Text}</color></b>";

    private static string Marked(BarterMenu menu, string name) =>
        string.Concat(menu.Pieces(name).Select(p => p.IsMatch ? Highlighted(p.Text) : p.Text));

    private static string Highlighted(string text) => $"<b><color={Hex(_accent)}>{text}</color></b>";

    // From the menu's theme, which the player can change.
    private static string Hex(FieldInfo colour)
    {
        var c = (Color)colour.GetValue(null)!;
        return $"#{(int)(c.r * 255):X2}{(int)(c.g * 255):X2}{(int)(c.b * 255):X2}";
    }
}
