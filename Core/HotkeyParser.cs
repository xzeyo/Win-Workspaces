using System.Windows.Input;

namespace Workspaces.Core;

public static class HotkeyParser
{
    public static bool TryParseModifiers(string text, out uint modifiers)
    {
        modifiers = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "alt":
                    modifiers |= NativeMethods.MOD_ALT;
                    break;
                case "ctrl":
                case "control":
                    modifiers |= NativeMethods.MOD_CONTROL;
                    break;
                case "shift":
                    modifiers |= NativeMethods.MOD_SHIFT;
                    break;
                case "win":
                case "windows":
                    modifiers |= NativeMethods.MOD_WIN;
                    break;
                default:
                    return false;
            }
        }

        return modifiers != 0;
    }

    public static bool TryParseHotkey(string text, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
            return false;

        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "alt":
                    modifiers |= NativeMethods.MOD_ALT;
                    break;
                case "ctrl":
                case "control":
                    modifiers |= NativeMethods.MOD_CONTROL;
                    break;
                case "shift":
                    modifiers |= NativeMethods.MOD_SHIFT;
                    break;
                case "win":
                case "windows":
                    modifiers |= NativeMethods.MOD_WIN;
                    break;
                default:
                    return false;
            }
        }

        if (modifiers == 0)
            return false;

        string keyPart = parts[^1];
        keyPart = keyPart.ToLowerInvariant() switch
        {
            "leftarrow" => "Left",
            "rightarrow" => "Right",
            "uparrow" => "Up",
            "downarrow" => "Down",
            "esc" => "Escape",
            _ => keyPart
        };

        if (keyPart.Length == 1 && char.IsDigit(keyPart[0]))
            keyPart = "D" + keyPart;

        if (!Enum.TryParse<Key>(keyPart, ignoreCase: true, out var wpfKey))
            return false;

        int vk = KeyInterop.VirtualKeyFromKey(wpfKey);
        if (vk <= 0)
            return false;

        virtualKey = (uint)vk;
        return true;
    }

    public static string FormatKeyCombo(ModifierKeys mods, Key key)
    {
        var parts = new List<string>();
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");

        string keyName = key.ToString();
        if (keyName.Length == 2 && keyName[0] == 'D' && char.IsDigit(keyName[1]))
            keyName = keyName[1].ToString();

        parts.Add(keyName);
        return string.Join("+", parts);
    }
}
