using System.Windows.Input;

namespace Yreader.App.Windows;

public static class ShortcutText
{
    public static string Format(Key key, ModifierKeys modifiers)
    {
        var parts = FormatModifiers(modifiers);
        parts.Add(FormatKey(key));
        return string.Join(" + ", parts);
    }

    public static string FormatWheel(ModifierKeys modifiers)
    {
        var parts = FormatModifiers(modifiers);
        parts.Add("Wheel");
        return string.Join(" + ", parts);
    }

    public static bool IsModifierKey(Key key) => key is
        Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
        Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;

    public static bool Matches(KeyEventArgs args, string text)
    {
        var pressedKey = args.Key == Key.System ? args.SystemKey : args.Key;
        return Matches(pressedKey, Keyboard.Modifiers, text);
    }

    public static bool Matches(Key pressedKey, ModifierKeys pressedModifiers, string text)
    {
        if (!TryParse(text, out var modifiers, out var key, out var wheel, out _ ) || wheel)
        {
            return false;
        }

        return pressedKey == key && pressedModifiers == modifiers;
    }

    public static bool MatchesWheel(string text) =>
        TryParse(text, out var modifiers, out _, out var wheel, out _) && wheel && Keyboard.Modifiers == modifiers;

    public static bool TryNormalize(string text, bool requireWheel, out string signature, out string? error,
        bool allowUnmodifiedKey = false)
    {
        signature = string.Empty;
        if (!TryParse(text, out var modifiers, out var key, out var wheel, out error))
        {
            return false;
        }

        if (wheel != requireWheel)
        {
            error = requireWheel ? "透明度调节快捷键必须包含 Wheel。" : "该操作需要键盘按键，不能使用 Wheel。";
            return false;
        }

        if (!allowUnmodifiedKey && modifiers == ModifierKeys.None && key is < Key.F1 or > Key.F24)
        {
            error = "普通按键必须搭配 Ctrl、Alt 或 Shift；功能键 F1–F24 可单独使用。";
            return false;
        }

        signature = wheel
            ? $"{(int)modifiers}:Wheel"
            : $"{(int)modifiers}:VK{KeyInterop.VirtualKeyFromKey(key)}";
        return true;
    }

    private static bool TryParse(string text, out ModifierKeys modifiers, out Key key, out bool wheel, out string? error)
    {
        modifiers = ModifierKeys.None;
        key = Key.None;
        wheel = false;
        error = null;
        var parts = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            error = "快捷键不能为空。";
            return false;
        }

        foreach (var raw in parts)
        {
            var part = raw.Trim();
            if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || part.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= ModifierKeys.Control;
            }
            else if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= ModifierKeys.Alt;
            }
            else if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= ModifierKeys.Shift;
            }
            else if (part.Equals("Win", StringComparison.OrdinalIgnoreCase) || part.Equals("Windows", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= ModifierKeys.Windows;
            }
            else if (part.Equals("Wheel", StringComparison.OrdinalIgnoreCase) || part.Equals("滚轮", StringComparison.OrdinalIgnoreCase))
            {
                if (wheel || key != Key.None)
                {
                    error = "快捷键只能包含一个按键或 Wheel。";
                    return false;
                }

                wheel = true;
            }
            else if (key != Key.None || wheel || !TryParseKey(part, out key))
            {
                error = $"无法识别快捷键按键“{part}”。";
                return false;
            }
        }

        if (!wheel && key == Key.None)
        {
            error = "快捷键缺少普通按键。";
            return false;
        }

        return true;
    }

    internal static bool TryParseKey(string text, out Key key)
    {
        key = text switch
        {
            "[" => Key.OemOpenBrackets,
            "]" => Key.OemCloseBrackets,
            "`" or "~" => Key.Oem3,
            _ => Key.None
        };
        if (key != Key.None)
        {
            return true;
        }

        try
        {
            var converted = new KeyConverter().ConvertFromInvariantString(text);
            if (converted is Key parsed && parsed != Key.None)
            {
                key = parsed;
                return true;
            }
        }
        catch (NotSupportedException)
        {
        }

        return false;
    }

    internal static string FormatKey(Key key) => key switch
    {
        Key.OemOpenBrackets => "[",
        Key.OemCloseBrackets => "]",
        Key.Oem3 => "`",
        Key.Space => "Space",
        _ => new KeyConverter().ConvertToInvariantString(key) ?? key.ToString()
    };

    private static List<string> FormatModifiers(ModifierKeys modifiers)
    {
        var parts = new List<string>();
        if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        return parts;
    }
}
