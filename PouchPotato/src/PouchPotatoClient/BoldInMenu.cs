using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace PouchPotato.Client;

/// <summary>
/// The F12 menu shows descriptions as plain text. This switches on text styles while it draws one of this mod's
/// settings, and off again straight after, so other mods' settings look the way they always did. Without it, the
/// line that says what to do looks like the rest of the description.
/// </summary>
internal static class BoldInMenu
{
    public const string MenuGuid = "com.mybutthasarash.betterbepinex";
    public const string Reopen = "Reopen the trader";
    public const string Restart = "Restart the game";

    private static FieldInfo _skin, _style, _page, _guid, _plain, _content;

    // The text size each setting was last styled for. The menu's size can be changed while it is open.
    private static readonly ConditionalWeakTable<object, StrongBox<int>> Styled = new();

    public static bool Enable(Harmony harmony)
    {
        var menu = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "BetterBepInEx")
            ?.GetType("BetterBepInEx.MenuWindow");
        if (menu is null)
        {
            return false; // A different F12 menu.
        }

        var draw = Need(AccessTools.Method(menu, "DrawRow"), "DrawRow");
        var row = draw.GetParameters()[0].ParameterType;
        _skin = Field(menu, "_skin");
        _style = Field(_skin.FieldType, "Description");
        _page = Field(row, "Page");
        _guid = Field(_page.FieldType, "Guid");
        _plain = Field(row, "Description");
        _content = Field(row, "DescriptionContent");
        harmony.Patch(draw,
            prefix: new HarmonyMethod(typeof(BoldInMenu), nameof(Before)),
            finalizer: new HarmonyMethod(typeof(BoldInMenu), nameof(After)));
        return true;
    }

    /// <summary>The last line as a small heading: bold, coloured and slightly larger.</summary>
    public static string Style(string text, int size)
    {
        foreach (var (line, colour) in new[] { (Reopen, "#86EFAC"), (Restart, "#FACC15") })
        {
            if (text.EndsWith("\n" + line, StringComparison.Ordinal))
            {
                return text[..^line.Length] + $"<b><size={size}><color={colour}>{line}</color></size></b>";
            }
        }

        return text;
    }

    private static void Before(object __instance, object __0, out GUIStyle __state)
    {
        __state = null;
        try
        {
            if (_guid.GetValue(_page.GetValue(__0)) is not Plugin.Guid || _content.GetValue(__0) is not GUIContent content
                || _style.GetValue(_skin.GetValue(__instance)) is not GUIStyle style)
            {
                return;
            }

            var size = (int)Math.Round(style.fontSize * 1.05);
            var last = Styled.GetValue(__0, _ => new StrongBox<int>(-1));
            if (last.Value != size)
            {
                content.text = Style((string)_plain.GetValue(__0), size);
                last.Value = size;
            }

            style.richText = true;
            __state = style;
        }
        catch (Exception)
        {
            // The line stays as plain text.
        }
    }

    // A finalizer, so it runs even if the menu stops halfway through a setting.
    private static void After(GUIStyle __state)
    {
        if (__state is not null)
        {
            __state.richText = false;
        }
    }

    private static FieldInfo Field(Type type, string name) => Need(AccessTools.Field(type, name), name);

    private static T Need<T>(T found, string name) where T : class => found ?? throw new MissingMemberException($"{name} is not in this version of the menu");
}
