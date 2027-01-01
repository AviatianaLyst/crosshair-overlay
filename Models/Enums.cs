// SPDX-License-Identifier: LicenseRef-MITNC-1.1
// Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

using System;
using System.Text.Json.Serialization;

namespace CrosshairOverlay.Models;

/// <summary>The kind of artwork a preset uses.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CrosshairSource
{
    Classic,
    Ring,
    Chevron,
    Png
}

/// <summary>Right-button aiming behaviour.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AdsMode
{
    Disabled,
    Hold,
    Toggle
}

/// <summary>How the reticle colour reacts to the background.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ColorMode
{
    Original,
    Invert,
    Smart
}

[Flags]
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,
    Windows = 0x0008,
    NoRepeat = 0x4000
}
