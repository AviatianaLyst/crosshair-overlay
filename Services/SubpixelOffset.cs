// SPDX-License-Identifier: LicenseRef-MITNC-1.1
// Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

using System;
using CrosshairOverlay.Models;

namespace CrosshairOverlay.Services;

/// <summary>
/// Floating-point screen offsets are represented exactly by an integer window movement plus a
/// non-negative subpixel phase that is passed to GDI+ while rasterising the artwork:
///     offset = integerShift + phase,   phase in [0, 1)
/// The top-level HWND can only sit on whole physical pixels, so the fractional part is applied
/// inside the layered bitmap. For example -1.5px => window shifts by -2px and artwork is drawn
/// 0.5px right/down inside that window, landing at -1.5px relative to the monitor centre.
/// </summary>
public static class SubpixelOffset
{
    public const int PrecisionDecimals = 3;

    public static double Min => PresetConfig.MinOffset;
    public static double Max => PresetConfig.MaxOffset;

    /// <summary>Clamps to ±300, normalises NaN/Infinity to 0, rounds to 0.001px and removes negative zero.</summary>
    public static double Normalize(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return 0.0;
        var rounded = Math.Round(Math.Clamp(value, Min, Max), PrecisionDecimals, MidpointRounding.AwayFromZero);
        return rounded == 0.0 ? 0.0 : rounded;
    }

    /// <summary>Splits an offset into the integer part that moves the window and the [0,1) phase drawn inside it.</summary>
    public static void Split(double offset, out int integerShift, out double phase)
    {
        if (double.IsNaN(offset) || double.IsInfinity(offset))
        {
            integerShift = 0;
            phase = 0.0;
            return;
        }
        var floor = Math.Floor(offset);
        integerShift = (int)floor;
        phase = offset - floor;
        if (phase < 0.0)
            phase = 0.0;
        else if (phase >= 1.0)
            phase = 0.0;
    }

    /// <summary>Fractional part in [0,1) used by the renderer for the current offset.</summary>
    public static double Phase(double offset)
    {
        Split(offset, out _, out var phase);
        return phase;
    }
}
