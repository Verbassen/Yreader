using Yreader.Core.Models;

namespace Yreader.App.Windows;

public static class HotkeyText
{
    public static string Format(HotkeyBinding binding)
    {
        var parts = new List<string>();
        if (binding.Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (binding.Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (binding.Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (binding.Modifiers.HasFlag(HotkeyModifiers.Windows)) parts.Add("Win");
        parts.Add(FormatKey(binding.VirtualKey));
        return string.Join(" + ", parts);
    }

    public static bool TryParse(string text, HotkeyAction action, out HotkeyBinding binding, out string? error)
    {
        binding = new HotkeyBinding(action, HotkeyModifiers.None, 0);
        error = null;
        var parts = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
        {
            error = "全局快捷键必须包含 Ctrl、Alt、Shift 或 Win 修饰键。";
            return false;
        }

        var modifiers = HotkeyModifiers.None;
        uint virtualKey = 0;
        foreach (var raw in parts)
        {
            var part = raw.Trim();
            if (part.Equals("ctrl", StringComparison.OrdinalIgnoreCase) || part.Equals("control", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= HotkeyModifiers.Control;
            }
            else if (part.Equals("alt", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= HotkeyModifiers.Alt;
            }
            else if (part.Equals("shift", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= HotkeyModifiers.Shift;
            }
            else if (part.Equals("win", StringComparison.OrdinalIgnoreCase) || part.Equals("windows", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= HotkeyModifiers.Windows;
            }
            else if (!TryParseKey(part, out virtualKey))
            {
                error = $"无法识别按键“{part}”。";
                return false;
            }
        }

        if (modifiers == HotkeyModifiers.None || virtualKey == 0)
        {
            error = "请输入修饰键和一个普通按键，例如 Ctrl + Alt + X。";
            return false;
        }

        binding = new HotkeyBinding(action, modifiers, virtualKey);
        return true;
    }

    private static string FormatKey(uint virtualKey)
    {
        var known = virtualKey switch
        {
            0xC0 => "`",
            0x20 => "Space",
            _ => null
        };
        if (known is not null)
        {
            return known;
        }

        var key = System.Windows.Input.KeyInterop.KeyFromVirtualKey((int)virtualKey);
        return key == System.Windows.Input.Key.None
            ? $"VK_{virtualKey:X2}"
            : ShortcutText.FormatKey(key);
    }

    private static bool TryParseKey(string text, out uint virtualKey)
    {
        virtualKey = 0;
        if (text is "`" or "~" || text.Equals("oem3", StringComparison.OrdinalIgnoreCase))
        {
            virtualKey = 0xC0;
            return true;
        }

        if (text.Equals("space", StringComparison.OrdinalIgnoreCase))
        {
            virtualKey = 0x20;
            return true;
        }

        if (text.StartsWith("VK_", StringComparison.OrdinalIgnoreCase)
            && uint.TryParse(text.AsSpan(3), System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out virtualKey))
        {
            return true;
        }

        if (ShortcutText.TryParseKey(text, out var key))
        {
            virtualKey = (uint)System.Windows.Input.KeyInterop.VirtualKeyFromKey(key);
            return virtualKey != 0;
        }

        return false;
    }
}
