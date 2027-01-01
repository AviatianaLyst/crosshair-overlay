// SPDX-License-Identifier: LicenseRef-MITNC-1.1
// Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

using System.Collections.Generic;
using System.Text;
using System.Windows.Input;
using CrosshairOverlay.Models;

namespace CrosshairOverlay.Services;

public static class HotkeyFormatter
{
    public static string Format(HotkeyConfig? hotkey)
    {
        if (hotkey == null || !hotkey.IsEnabled)
            return "未设置";

        var parts = new List<string>(5);
        if (hotkey.Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (hotkey.Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (hotkey.Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (hotkey.Modifiers.HasFlag(HotkeyModifiers.Windows)) parts.Add("Win");
        parts.Add(KeyName(hotkey.Key));
        return string.Join("+", parts);
    }

    public static string KeyName(int virtualKey)
    {
        if (virtualKey <= 0)
            return "无";

        // Friendly names for keys whose WPF/WinForms enum names are not user friendly.
        // Using virtual-key codes also avoids duplicate enum aliases on some WPF versions.
        var name = virtualKey switch
        {
            0x08 => "Backspace",
            0x09 => "Tab",
            0x0D => "Enter",
            0x13 => "Pause",
            0x14 => "CapsLock",
            0x1B => "Esc",
            0x20 => "Space",
            0x21 => "PageUp",
            0x22 => "PageDown",
            0x23 => "End",
            0x24 => "Home",
            0x25 => "Left",
            0x26 => "Up",
            0x27 => "Right",
            0x28 => "Down",
            0x2C => "PrintScreen",
            0x2D => "Insert",
            0x2E => "Delete",
            0x5B or 0x5C => "Win",
            0x5D => "Apps",
            0x6A => "Num*",
            0x6B => "Num+",
            0x6D => "Num-",
            0x6E => "Num.",
            0x6F => "Num/",
            0x90 => "NumLock",
            0x91 => "ScrollLock",
            0xBA => ";",
            0xBB => "=",
            0xBC => ",",
            0xBD => "-",
            0xBE => ".",
            0xBF => "/",
            0xC0 => "`",
            0xDB => "[",
            0xDC => "\\",
            0xDD => "]",
            0xDE => "'",
            _ => null
        };
        if (name != null)
            return name;
        if (virtualKey >= 0x30 && virtualKey <= 0x39)
            return ((char)virtualKey).ToString();
        if (virtualKey >= 0x41 && virtualKey <= 0x5A)
            return ((char)virtualKey).ToString();
        if (virtualKey >= 0x60 && virtualKey <= 0x69)
            return "Num" + (virtualKey - 0x60);
        if (virtualKey >= 0x70 && virtualKey <= 0x87)
            return "F" + (virtualKey - 0x6F);

        var key = KeyInterop.KeyFromVirtualKey(virtualKey);
        return key == Key.None ? $"VK_{virtualKey:X2}" : key.ToString();
    }
}
