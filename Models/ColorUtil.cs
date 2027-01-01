// SPDX-License-Identifier: LicenseRef-MITNC-1.1
// Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

using System;
using System.Globalization;
using System.Windows.Media;

namespace CrosshairOverlay.Models;

public static class ColorUtil
{
    public static readonly Color Cyan = Color.FromRgb(0x00, 0xFF, 0xFF);
    public static readonly Color Black = Color.FromRgb(0x00, 0x00, 0x00);
    public static readonly Color White = Color.FromRgb(0xFF, 0xFF, 0xFF);
    public static readonly Color Yellow = Color.FromRgb(0xFF, 0xE6, 0x00);

    public static readonly Color[] QuickColors = { Cyan, Black, White, Yellow };
    public static readonly string[] QuickColorNames = { "荧光青", "纯黑", "纯白", "亮黄" };

    public static bool TryParseHex(string? text, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var value = text.Trim();
        if (value.StartsWith('#'))
            value = value[1..];
        if (value.Length != 6 ||
            !uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            return false;

        color = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return true;
    }

    public static Color ParseHex(string? text, Color fallback) =>
        TryParseHex(text, out var color) ? color : fallback;

    public static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    /// <summary>BT.601 luma. Used both for the 135 threshold and for picking an outline colour.</summary>
    public static double Gray(Color color) =>
        0.299 * color.R + 0.587 * color.G + 0.114 * color.B;

    public static double Gray(byte r, byte g, byte b) =>
        0.299 * r + 0.587 * g + 0.114 * b;

    /// <summary>
    /// Pure black gets a white outline; every brighter colour (including cyan, white and
    /// bright yellow) gets a black outline. Very dark custom colours also get a light outline
    /// so the 1px border never becomes invisible.
    /// </summary>
    public static Color ContrastOutline(Color primary) =>
        Gray(primary) < 110.0 ? White : Black;

    public static bool IsQuickColor(Color color, out int index)
    {
        for (var i = 0; i < QuickColors.Length; i++)
        {
            if (QuickColors[i].R == color.R && QuickColors[i].G == color.G && QuickColors[i].B == color.B)
            {
                index = i;
                return true;
            }
        }
        index = -1;
        return false;
    }
}
