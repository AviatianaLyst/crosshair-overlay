// SPDX-License-Identifier: LicenseRef-MITNC-1.1
// Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

using System;
using System.Text.Json.Serialization;

namespace CrosshairOverlay.Models;

/// <summary>
/// One complete crosshair look. Built-in presets use the reserved ids builtin-*.
/// Offsets are signed floating-point physical pixels (0.5px steps, decimals allowed);
/// scale is 20..300 percent; opacity is 10..100 percent.
/// </summary>
public sealed class PresetConfig
{
    public const double MinScalePercent = 20;
    public const double MaxScalePercent = 300;
    public const double MinOpacityPercent = 10;
    public const double MaxOpacityPercent = 100;
    public const double MinOffset = -300.0;
    public const double MaxOffset = 300.0;
    public const int MaxPngSide = 1024;

    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public CrosshairSource Source { get; set; } = CrosshairSource.Classic;

    /// <summary>Relative path below Assets/ for Png presets. Empty for vector presets.</summary>
    public string ImagePath { get; set; } = string.Empty;

    /// <summary>Primary colour in #RRGGBB form. Only used by built-in vector reticles.</summary>
    public string PrimaryColor { get; set; } = "#00FFFF";

    public double OffsetX { get; set; }
    public double OffsetY { get; set; }
    public double ScalePercent { get; set; } = 100;
    public double OpacityPercent { get; set; } = 100;
    public AdsMode AdsMode { get; set; } = AdsMode.Disabled;

    [JsonIgnore]
    public bool IsBuiltIn => Id.StartsWith("builtin-", StringComparison.Ordinal);

    [JsonIgnore]
    public bool IsPng => Source == CrosshairSource.Png;

    public bool IsValid()
    {
        if (string.IsNullOrWhiteSpace(Id) || string.IsNullOrWhiteSpace(Name))
            return false;
        if (!Enum.IsDefined(typeof(CrosshairSource), Source) || !Enum.IsDefined(typeof(AdsMode), AdsMode))
            return false;
        if (!ColorUtil.TryParseHex(PrimaryColor, out _))
            return false;
        if (!double.IsFinite(OffsetX) || !double.IsFinite(OffsetY) ||
            OffsetX < MinOffset || OffsetX > MaxOffset || OffsetY < MinOffset || OffsetY > MaxOffset)
            return false;
        if (double.IsNaN(ScalePercent) || ScalePercent < MinScalePercent || ScalePercent > MaxScalePercent)
            return false;
        if (double.IsNaN(OpacityPercent) || OpacityPercent < MinOpacityPercent || OpacityPercent > MaxOpacityPercent)
            return false;
        if (Source == CrosshairSource.Png && string.IsNullOrWhiteSpace(ImagePath))
            return false;
        return true;
    }

    public PresetConfig Clone(bool freshId = false) => new()
    {
        Id = freshId ? "custom-" + Guid.NewGuid().ToString("N") : Id,
        Name = Name,
        Source = Source,
        ImagePath = ImagePath,
        PrimaryColor = PrimaryColor,
        OffsetX = OffsetX,
        OffsetY = OffsetY,
        ScalePercent = ScalePercent,
        OpacityPercent = OpacityPercent,
        AdsMode = AdsMode
    };
}
