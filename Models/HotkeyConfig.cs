// SPDX-License-Identifier: LicenseRef-MITNC-1.1
// Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

using System;
using System.Text.Json.Serialization;

namespace CrosshairOverlay.Models;

/// <summary>
/// A global hotkey. <see cref="Key"/> is a Win32 virtual-key code; 0 disables the hotkey.
/// </summary>
public sealed class HotkeyConfig
{
    public HotkeyModifiers Modifiers { get; set; } = HotkeyModifiers.None;
    public int Key { get; set; }

    [JsonIgnore]
    public bool IsEnabled => Key > 0 && Key <= 0xFE;

    public HotkeyConfig Clone() => new() { Modifiers = Modifiers & AllowedModifiers, Key = Key };

    public const HotkeyModifiers AllowedModifiers =
        HotkeyModifiers.Alt | HotkeyModifiers.Control | HotkeyModifiers.Shift | HotkeyModifiers.Windows;

    public bool SameCombination(HotkeyConfig other) =>
        other != null && Key == other.Key && (Modifiers & AllowedModifiers) == (other.Modifiers & AllowedModifiers);
}
