// SPDX-License-Identifier: LicenseRef-MITNC-1.1
// Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

using System.Collections.Generic;

namespace CrosshairOverlay.Models;

public sealed class HotkeySettings
{
    // Defaults requested for this build: Alt+Shift+Home (show/hide) and Alt+Shift+PageDown (cycle preset).
    public const HotkeyModifiers DefaultModifiers = HotkeyModifiers.Alt | HotkeyModifiers.Shift;
    public const int DefaultToggleKey = 0x24;   // Home
    public const int DefaultCycleKey = 0x22;    // PageDown

    public HotkeyConfig ToggleOverlay { get; set; } = new() { Key = DefaultToggleKey, Modifiers = DefaultModifiers };
    public HotkeyConfig CyclePreset { get; set; } = new() { Key = DefaultCycleKey, Modifiers = DefaultModifiers };
}

/// <summary>
/// Everything persisted to config.json. Appearance lives in PresetConfig; capture protection,
/// the background-aware colour mode, the visible flag and hotkeys are global.
/// </summary>
public sealed class AppConfig
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;
    public bool Visible { get; set; } = true;
    public string SelectedPresetId { get; set; } = "builtin-classic";
    public bool CaptureProtection { get; set; }
    public ColorMode ColorMode { get; set; } = ColorMode.Original;
    public HotkeySettings Hotkeys { get; set; } = new();
    public List<PresetConfig> Presets { get; set; } = new();

    public static AppConfig CreateDefault()
    {
        var config = new AppConfig();
        config.Presets.AddRange(CreateBuiltInPresets());
        return config;
    }

    public static IReadOnlyList<PresetConfig> CreateBuiltInPresets() => new[]
    {
        new PresetConfig
        {
            Id = "builtin-classic",
            Name = "预设1: COD/BF6 经典带点十字",
            Source = CrosshairSource.Classic,
            PrimaryColor = "#00FFFF",
            AdsMode = AdsMode.Disabled
        },
        new PresetConfig
        {
            Id = "builtin-ring",
            Name = "预设2: 冲锋/霰弹圆环点",
            Source = CrosshairSource.Ring,
            PrimaryColor = "#00FFFF",
            AdsMode = AdsMode.Disabled
        },
        new PresetConfig
        {
            Id = "builtin-chevron",
            Name = "预设3: Squad/RON 战术人字翼",
            Source = CrosshairSource.Chevron,
            PrimaryColor = "#FFE600",
            AdsMode = AdsMode.Hold
        }
    };
}
