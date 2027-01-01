// SPDX-License-Identifier: LicenseRef-MITNC-1.1
// Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using CrosshairOverlay.Models;
using Color = System.Windows.Media.Color;
using GdiColor = System.Drawing.Color;
using GdiBrush = System.Drawing.Brush;
using GdiPen = System.Drawing.Pen;
using GdiPointF = System.Drawing.PointF;
using GdiRectangle = System.Drawing.Rectangle;
using GdiRectangleF = System.Drawing.RectangleF;
using GdiSize = System.Drawing.Size;

namespace CrosshairOverlay.Services;

/// <summary>
/// Immutable, resolution-specific artwork. Vector presets store two coverage masks (the full
/// silhouette including its 1px outline, and the primary body). PNG presets store scaled,
/// premultiplied BGRA pixels. Every array is indexed row-major at Width x Height.
/// </summary>
public sealed class Artwork
{
    public CrosshairSource Source { get; }
    public int Width { get; }
    public int Height { get; }
    public int AnchorX { get; }
    public int AnchorY { get; }
    /// <summary>Subpixel translation applied inside the bitmap, in [0,1) physical pixels.</summary>
    public double PhaseX { get; }
    public double PhaseY { get; }
    public byte[] OutlineCoverage { get; }
    public byte[] BodyCoverage { get; }
    public byte[] PngPremulBgra { get; }
    public byte[] Coverage { get; }

    public bool IsVector => Source != CrosshairSource.Png;

    internal Artwork(
        CrosshairSource source, int width, int height, int anchorX, int anchorY,
        byte[] outlineCoverage, byte[] bodyCoverage, byte[] pngPremulBgra, byte[] coverage,
        double phaseX, double phaseY)
    {
        Source = source;
        Width = width;
        Height = height;
        AnchorX = anchorX;
        AnchorY = anchorY;
        PhaseX = phaseX;
        PhaseY = phaseY;
        OutlineCoverage = outlineCoverage;
        BodyCoverage = bodyCoverage;
        PngPremulBgra = pngPremulBgra;
        Coverage = coverage;
    }
}

public static class ArtworkRenderer
{
    public const int MaxRenderedSide = 4096;
    /// <summary>Even logical/base canvas at 100% zoom. Geometry is anchored at (BaseCenter, BaseCenter).</summary>
    public const int BaseCanvasSize = 128;
    public const float BaseCenter = 64.0f;
    public const double ClassicDotBodyDiameter = 2.0;
    public const double RingDotBodyDiameter = 4.0;

    /// <summary>Largest absolute logical coordinate of the 1px-outlined silhouette.</summary>
    public static double GetMaxExtent(CrosshairSource source) => source switch
    {
        CrosshairSource.Classic => 21,
        CrosshairSource.Ring => 19,
        CrosshairSource.Chevron => 22,
        _ => 0
    };

    public static bool TryCreate(
        CrosshairSource source, string? pngFullPath, double scalePercent, out Artwork? artwork, out string? error,
        double phaseX = 0.0, double phaseY = 0.0)
    {
        artwork = null;
        error = null;
        try
        {
            artwork = Create(source, pngFullPath, scalePercent, phaseX, phaseY);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or ExternalException or OutOfMemoryException)
        {
            error = ex.Message;
            return false;
        }
    }

    public static Artwork Create(
        CrosshairSource source, string? pngFullPath, double scalePercent,
        double phaseX = 0.0, double phaseY = 0.0)
    {
        var scale = Math.Clamp(scalePercent, PresetConfig.MinScalePercent, PresetConfig.MaxScalePercent) / 100.0;
        var px = NormalizePhase(phaseX);
        var py = NormalizePhase(phaseY);
        if (source == CrosshairSource.Png)
        {
            if (string.IsNullOrWhiteSpace(pngFullPath) || !File.Exists(pngFullPath))
                throw new FileNotFoundException("PNG 文件不存在。", pngFullPath);
            return CreatePng(pngFullPath, scale, px, py);
        }
        return CreateVector(source, scale, px, py);
    }

    // ------------------------------------------------------------------ Vector artwork

    private static double NormalizePhase(double phase)
    {
        if (double.IsNaN(phase) || double.IsInfinity(phase))
            return 0.0;
        phase -= Math.Floor(phase);
        return phase < 0.0 ? 0.0 : phase >= 1.0 ? 0.0 : phase;
    }

    private static Artwork CreateVector(CrosshairSource source, double scale, double phaseX, double phaseY)
    {
        // Base canvas is always at least 128x128 (even). The artwork is mapped around logical
        // (64,64) -> pixel boundary (anchor + phase). Only extreme zoom-out beyond the base
        // canvas's 64px half-extent enlarges the bitmap, always by whole even pixels per side.
        var half = Math.Max(
            BaseCanvasSize / 2,
            (int)Math.Ceiling(GetMaxExtent(source) * scale + Math.Max(phaseX, phaseY) + 1.0));
        var size = half * 2;
        var anchor = half;

        var outline = RenderVectorMask(source, size, anchor, scale, phaseX, phaseY, silhouette: true);
        var body = RenderVectorMask(source, size, anchor, scale, phaseX, phaseY, silhouette: false);
        var coverage = new byte[size * size];
        for (var i = 0; i < coverage.Length; i++)
            coverage[i] = Math.Max(outline[i], body[i]);

        return new Artwork(
            source, size, size, anchor, anchor,
            outline, body, Array.Empty<byte>(), coverage, phaseX, phaseY);
    }

    private static byte[] RenderVectorMask(
        CrosshairSource source, int size, int anchor, double scale, double phaseX, double phaseY, bool silhouette)
    {
        // Integer anchor + fractional phase. GDI+ PixelOffsetMode.Half + AntiAlias distributes
        // fractional edges over neighbouring pixels (true subpixel rasterisation), so a 0.5px
        // offset produces two equal half-intensity edge pixels instead of jumping a full pixel.
        var centerX = anchor + phaseX;
        var centerY = anchor + phaseY;
        using var bitmap = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(GdiColor.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half; // integer coordinates land on pixel edges -> crisp axis-aligned strokes
            g.CompositingMode = CompositingMode.SourceOver;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;

            using var white = new SolidBrush(GdiColor.White);
            switch (source)
            {
                case CrosshairSource.Classic:
                    DrawClassic(g, white, centerX, centerY, scale, silhouette);
                    break;
                case CrosshairSource.Ring:
                    DrawRing(g, white, centerX, centerY, scale, silhouette);
                    break;
                case CrosshairSource.Chevron:
                    DrawChevron(g, white, centerX, centerY, scale, silhouette);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(source));
            }
        }
        return ExtractAlpha(bitmap);
    }

    private static void DrawClassic(Graphics g, GdiBrush brush, double centerX, double centerY, double scale, bool silhouette)
    {
        // Even-symmetric body: gap radius 6, arm length 14 -> spans -20..+20, stroke 2px, dot diameter 2px.
        // The silhouette expands every shape by exactly 1 logical pixel, producing the 1px outer border.
        var e = silhouette ? 1.0 : 0.0;
        var barHalfWidth = 1.0 + e;
        var outer = 20.0 + e;
        var inner = 6.0 - e;

        // Keep X and Y extents separate: phaseX and phaseY are independent subpixel phases.
        var xOuterLeft = centerX - outer * scale;
        var xOuterRight = centerX + outer * scale;
        var xInnerLeft = centerX - inner * scale;
        var xInnerRight = centerX + inner * scale;
        var yOuterTop = centerY - outer * scale;
        var yOuterBottom = centerY + outer * scale;
        var yInnerTop = centerY - inner * scale;
        var yInnerBottom = centerY + inner * scale;
        var xThinLeft = centerX - barHalfWidth * scale;
        var xThinRight = centerX + barHalfWidth * scale;
        var yThinTop = centerY - barHalfWidth * scale;
        var yThinBottom = centerY + barHalfWidth * scale;

        // Left / right horizontal bars.
        g.FillRectangle(brush, (float)xOuterLeft, (float)yThinTop, (float)(xInnerLeft - xOuterLeft), (float)(yThinBottom - yThinTop));
        g.FillRectangle(brush, (float)xInnerRight, (float)yThinTop, (float)(xOuterRight - xInnerRight), (float)(yThinBottom - yThinTop));
        // Top / bottom vertical bars.
        g.FillRectangle(brush, (float)xThinLeft, (float)yOuterTop, (float)(xThinRight - xThinLeft), (float)(yInnerTop - yOuterTop));
        g.FillRectangle(brush, (float)xThinLeft, (float)yInnerBottom, (float)(xThinRight - xThinLeft), (float)(yOuterBottom - yInnerBottom));

        DrawDot(g, brush, centerX, centerY, scale, silhouette, bodyDiameter: ClassicDotBodyDiameter);
    }

    private static void DrawRing(Graphics g, GdiBrush brush, double centerX, double centerY, double scale, bool silhouette)
    {
        // Body: 2px-thick annulus with outer diameter 36 (radii 16..18), plus a 4px centre dot.
        // Silhouette: radii 15..19 annulus and a 6px centre dot => 1px border inside and outside.
        var e = silhouette ? 1.0 : 0.0;
        var center = new GdiPointF((float)centerX, (float)centerY);
        FillAnnulus(g, brush, center, (float)((18.0 + e) * scale), (float)((16.0 - e) * scale));
        DrawDot(g, brush, centerX, centerY, scale, silhouette, bodyDiameter: RingDotBodyDiameter);
    }

    private static void DrawDot(Graphics g, GdiBrush brush, double centerX, double centerY, double scale, bool silhouette, double bodyDiameter)
    {
        var diameter = (bodyDiameter + (silhouette ? 2.0 : 0.0)) * scale;
        // Both built-in dots now have even body diameters (Classic 2px, Ring 4px), so at an integer
        // phase they are exactly symmetric about the same pixel boundary as the 2px cross/ring.
        g.FillEllipse(brush, (float)(centerX - diameter / 2.0), (float)(centerY - diameter / 2.0), (float)diameter, (float)diameter);
    }

    private static void DrawChevron(Graphics g, GdiBrush brush, double centerX, double centerY, double scale, bool silhouette)
    {
        // Horizontal wings: body x in [-21,-10] and [10,21], 2px thick; silhouette expands by 1px.
        var e = silhouette ? 1.0 : 0.0;
        var barHalf = 1.0 + e;
        var outerX = 21.0 + e;
        var innerX = 10.0 - e;
        var top = centerY - barHalf * scale;
        var height = 2.0 * barHalf * scale;
        g.FillRectangle(brush, (float)(centerX - outerX * scale), (float)top, (float)((outerX - innerX) * scale), (float)height);
        g.FillRectangle(brush, (float)(centerX + innerX * scale), (float)top, (float)((outerX - innerX) * scale), (float)height);

        // Chevron: the visible 90-degree tip is aligned with local (0,0), the screen centre.
        // GDI+ miters a stroked vertex outward by (strokeWidth / 2) * sqrt(2) at a 90 degree corner,
        // so the whole path is shifted down by exactly that amount. Both the 2px body stroke and
        // the 4px silhouette stroke then have their outer tip on the same centre row; the outline
        // only adds thickness around the arms. Centre-line slant length remains 7px.
        const double arm = 7.0 / 1.4142135623730951;
        const double root2 = 1.4142135623730951;
        var logicalStroke = silhouette ? 4.0 : 2.0;
        var width = logicalStroke * scale;
        var miterOffset = logicalStroke / 2.0 * root2;
        var apexY = centerY + miterOffset * scale;
        var endY = centerY + (arm + miterOffset) * scale;
        var endX = arm * scale;
        var path = new GraphicsPath();
        path.AddLines(new[]
        {
            new GdiPointF((float)(centerX - endX), (float)endY),
            new GdiPointF((float)centerX, (float)apexY),
            new GdiPointF((float)(centerX + endX), (float)endY)
        });
        using var pen = new GdiPen(GdiColor.White, (float)width)
        {
            LineJoin = LineJoin.Miter,
            MiterLimit = 4f,
            StartCap = LineCap.Flat,
            EndCap = LineCap.Flat
        };
        g.DrawPath(pen, path);
        path.Dispose();
    }

    private static void FillAnnulus(Graphics g, GdiBrush brush, GdiPointF center, float outerRadius, float innerRadius)
    {
        if (innerRadius <= 0.01f)
        {
            g.FillEllipse(brush, center.X - outerRadius, center.Y - outerRadius, outerRadius * 2, outerRadius * 2);
            return;
        }
        using var path = new GraphicsPath(FillMode.Alternate);
        path.AddEllipse(center.X - outerRadius, center.Y - outerRadius, outerRadius * 2, outerRadius * 2);
        path.AddEllipse(center.X - innerRadius, center.Y - innerRadius, innerRadius * 2, innerRadius * 2);
        g.FillPath(brush, path);
    }

    private static byte[] ExtractAlpha(Bitmap bitmap)
    {
        var width = bitmap.Width;
        var height = bitmap.Height;
        var result = new byte[width * height];
        var data = bitmap.LockBits(
            new GdiRectangle(0, 0, width, height), ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[width * 4];
            for (var y = 0; y < height; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                for (var x = 0; x < width; x++)
                    result[y * width + x] = row[x * 4 + 3];
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
        return result;
    }

    // ------------------------------------------------------------------ PNG artwork

    private static Artwork CreatePng(string fullPath, double scale, double phaseX, double phaseY)
    {
        byte[] pixels;
        int targetWidth, targetHeight, canvasWidth, canvasHeight, anchorX, anchorY;
        using (var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var source = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: true))
        {
            if (source.Width < 1 || source.Height < 1)
                throw new InvalidDataException("PNG 尺寸无效。");
            targetWidth = Math.Max(1, (int)Math.Round(source.Width * scale, MidpointRounding.AwayFromZero));
            targetHeight = Math.Max(1, (int)Math.Round(source.Height * scale, MidpointRounding.AwayFromZero));
            if (targetWidth > MaxRenderedSide || targetHeight > MaxRenderedSide)
                throw new InvalidDataException($"PNG 放大后达到 {targetWidth}×{targetHeight}px，超过 {MaxRenderedSide}px 的安全上限。");

            // Even canvas with an integer pixel-boundary anchor. At least the 128px base canvas
            // is used; larger PNGs get a symmetric canvas with a transparent guard on every side.
            canvasWidth = Math.Max(BaseCanvasSize, MakeEven(targetWidth + 2));
            canvasHeight = Math.Max(BaseCanvasSize, MakeEven(targetHeight + 2));
            anchorX = canvasWidth / 2;
            anchorY = canvasHeight / 2;

            // Step 1: scale the source PNG to integer physical pixel dimensions using GDI+ bicubic.
            using var target = new Bitmap(targetWidth, targetHeight, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(target))
            {
                g.Clear(GdiColor.Transparent);
                g.CompositingMode = CompositingMode.SourceCopy;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.SmoothingMode = SmoothingMode.None;
                using var attributes = new ImageAttributes();
                attributes.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(
                    source,
                    new GdiRectangle(0, 0, targetWidth, targetHeight),
                    0, 0, source.Width, source.Height,
                    GraphicsUnit.Pixel,
                    attributes);
            }
            var scaled = ExtractPremultipliedBgra(target);
            // Step 2: place the scaled PNG on the even canvas and apply the fractional phase as a
            // premultiplied-alpha bilinear subpixel translation. With phase 0 and an even target
            // this is a pure pixel-exact copy. At phase 0.5 the boundary pixels become half-covered
            // (e.g. an 8px solid PNG spans x=60..68), so PNG presets align on half pixels too.
            pixels = PlacePngOnCanvas(scaled, targetWidth, targetHeight, canvasWidth, canvasHeight, anchorX, anchorY, phaseX, phaseY);
        }

        var coverage = new byte[canvasWidth * canvasHeight];
        for (var i = 0; i < coverage.Length; i++)
            coverage[i] = pixels[i * 4 + 3];

        return new Artwork(
            CrosshairSource.Png, canvasWidth, canvasHeight, anchorX, anchorY,
            Array.Empty<byte>(), Array.Empty<byte>(), pixels, coverage, phaseX, phaseY);
    }

    private static int MakeEven(int value) => value % 2 == 0 ? value : value + 1;

    /// <summary>Subpixel placement of premultiplied BGRA pixels; outside the source image is transparent.</summary>
    private static byte[] PlacePngOnCanvas(
        byte[] source, int sourceWidth, int sourceHeight, int canvasWidth, int canvasHeight,
        int anchorX, int anchorY, double phaseX, double phaseY)
    {
        var result = new byte[canvasWidth * canvasHeight * 4];
        var destX = anchorX + phaseX - sourceWidth / 2.0;
        var destY = anchorY + phaseY - sourceHeight / 2.0;
        for (var y = 0; y < canvasHeight; y++)
        {
            var sy = y - destY;
            var y0 = (int)Math.Floor(sy);
            if (y0 < -1 || y0 >= sourceHeight)
                continue;
            var fy = sy - y0;
            var wy0 = 1.0 - fy;
            for (var x = 0; x < canvasWidth; x++)
            {
                var sx = x - destX;
                var x0 = (int)Math.Floor(sx);
                if (x0 < -1 || x0 >= sourceWidth)
                    continue;
                var fx = sx - x0;
                var w00 = (1.0 - fx) * wy0;
                var w10 = fx * wy0;
                var w01 = (1.0 - fx) * fy;
                var w11 = fx * fy;
                var p = (y * canvasWidth + x) * 4;
                for (var channel = 0; channel < 4; channel++)
                {
                    var value = 0.0;
                    if (y0 >= 0)
                    {
                        if (x0 >= 0)
                            value += source[(y0 * sourceWidth + x0) * 4 + channel] * w00;
                        if (x0 + 1 < sourceWidth)
                            value += source[(y0 * sourceWidth + x0 + 1) * 4 + channel] * w10;
                    }
                    if (y0 + 1 < sourceHeight)
                    {
                        if (x0 >= 0)
                            value += source[((y0 + 1) * sourceWidth + x0) * 4 + channel] * w01;
                        if (x0 + 1 < sourceWidth)
                            value += source[((y0 + 1) * sourceWidth + x0 + 1) * 4 + channel] * w11;
                    }
                    result[p + channel] = ClampByte(value);
                }
            }
        }
        return result;
    }

    private static byte[] ExtractPremultipliedBgra(Bitmap bitmap)
    {
        var width = bitmap.Width;
        var height = bitmap.Height;
        var result = new byte[width * height * 4];
        var data = bitmap.LockBits(
            new GdiRectangle(0, 0, width, height), ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        try
        {
            for (var y = 0; y < height; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, result, y * width * 4, width * 4);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
        return result;
    }

    // ------------------------------------------------------------------ Colour composition

    /// <summary>
    /// "原色" / "智能亮度-暗背景": vector body in the preset's primary colour, 1px outline in the
    /// automatically contrasting colour. PNG keeps its own pixels.
    /// </summary>
    public static byte[] ComposeOriginal(Artwork art, Color primary)
    {
        if (!art.IsVector)
            return (byte[])art.PngPremulBgra.Clone();
        return ComposeVector(art, primary, ColorUtil.ContrastOutline(primary));
    }

    /// <summary>"智能亮度-亮背景": pure black body with a pure white 1px outline; PNG becomes a black silhouette.</summary>
    public static byte[] ComposeSmartBright(Artwork art)
    {
        if (!art.IsVector)
            return ComposePngBlack(art);
        return ComposeVector(art, ColorUtil.Black, ColorUtil.White);
    }

    private static byte[] ComposePngBlack(Artwork art)
    {
        var result = new byte[art.Width * art.Height * 4];
        var src = art.PngPremulBgra;
        for (var i = 0; i < result.Length; i += 4)
        {
            // Premultiplied black is (0,0,0,alpha). WPF expects Pbgra32, so only alpha survives.
            result[i + 3] = src[i + 3];
        }
        return result;
    }

    private static byte[] ComposeVector(Artwork art, Color bodyColor, Color outlineColor)
    {
        var count = art.Width * art.Height;
        var result = new byte[count * 4];
        var outline = art.OutlineCoverage;
        var body = art.BodyCoverage;
        for (var i = 0; i < count; i++)
        {
            var oc = outline[i];
            var bc = body[i];
            if ((oc | bc) == 0)
                continue;

            var o = oc / 255.0;
            var b = bc / 255.0;
            var outlineWeight = o * (1.0 - b);
            var alpha = b + outlineWeight;
            var p = i * 4;
            result[p] = ClampByte(outlineColor.B * outlineWeight + bodyColor.B * b);
            result[p + 1] = ClampByte(outlineColor.G * outlineWeight + bodyColor.G * b);
            result[p + 2] = ClampByte(outlineColor.R * outlineWeight + bodyColor.R * b);
            result[p + 3] = ClampByte(alpha * 255.0);
        }
        return result;
    }

    /// <summary>
    /// "逐像素反色": inside the reticle body each pixel takes 255 - the underlying background RGB.
    /// The 1px border keeps the contrast colour derived from the preset's primary colour, so the
    /// silhouette stays readable and never feeds its own colour back into the sampler.
    /// For PNGs the inverse background is written through the PNG's own alpha (no extra border).
    /// </summary>
    public static byte[] ComposeInvert(Artwork art, Color primary, BackgroundPlate plate, int windowLeft, int windowTop)
    {
        var result = new byte[art.Width * art.Height * 4];
        if (!art.IsVector)
        {
            var png = art.PngPremulBgra;
            for (var y = 0; y < art.Height; y++)
            {
                for (var x = 0; x < art.Width; x++)
                {
                    var p = (y * art.Width + x) * 4;
                    var alpha = png[p + 3];
                    if (alpha == 0)
                        continue;
                    var bg = plate.At(windowLeft + x, windowTop + y);
                    result[p] = (byte)((255 - bg.B) * alpha / 255);
                    result[p + 1] = (byte)((255 - bg.G) * alpha / 255);
                    result[p + 2] = (byte)((255 - bg.R) * alpha / 255);
                    result[p + 3] = alpha;
                }
            }
            return result;
        }

        var outlineColor = ColorUtil.ContrastOutline(primary);
        var outline = art.OutlineCoverage;
        var body = art.BodyCoverage;
        for (var y = 0; y < art.Height; y++)
        {
            for (var x = 0; x < art.Width; x++)
            {
                var i = y * art.Width + x;
                var oc = outline[i];
                var bc = body[i];
                if ((oc | bc) == 0)
                    continue;
                var bg = plate.At(windowLeft + x, windowTop + y);
                var o = oc / 255.0;
                var b = bc / 255.0;
                var outlineWeight = o * (1.0 - b);
                var alpha = b + outlineWeight;
                var p = i * 4;
                result[p] = ClampByte(outlineColor.B * outlineWeight + (255 - bg.B) * b);
                result[p + 1] = ClampByte(outlineColor.G * outlineWeight + (255 - bg.G) * b);
                result[p + 2] = ClampByte(outlineColor.R * outlineWeight + (255 - bg.R) * b);
                result[p + 3] = ClampByte(alpha * 255.0);
            }
        }
        return result;
    }

    private static byte ClampByte(double value)
    {
        if (value <= 0)
            return 0;
        if (value >= 255)
            return 255;
        return (byte)Math.Round(value);
    }
}
