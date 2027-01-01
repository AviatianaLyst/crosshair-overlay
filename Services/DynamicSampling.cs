// SPDX-License-Identifier: LicenseRef-MITNC-1.1
// Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

using System;
using System.Collections.Generic;

namespace CrosshairOverlay.Services;

/// <summary>
/// A complete 48x48 background patch around the reticle. When capture protection is OFF,
/// pixels covered by the overlay are replaced with the nearest clean neighbour so the reticle
/// can never sample its own colours (no 30 FPS feedback flicker).
/// </summary>
public sealed class BackgroundPlate
{
    public const int Size = 48;
    public const int PixelCount = Size * Size;
    public const int ByteCount = PixelCount * 4;

    /// <summary>Top-down BGRA rows. Alpha is 255 for clean-plate pixels.</summary>
    public byte[] Bgra { get; }
    public int Left { get; }
    public int Top { get; }
    public double MeanLuma { get; }
    public int CleanPixelCount { get; }
    public bool UsedFallbackRegion { get; }
    public bool IsValid { get; }

    internal BackgroundPlate(byte[] bgra, int left, int top, double meanLuma, int cleanPixelCount, bool fallback, bool valid)
    {
        Bgra = bgra;
        Left = left;
        Top = top;
        MeanLuma = meanLuma;
        CleanPixelCount = cleanPixelCount;
        UsedFallbackRegion = fallback;
        IsValid = valid;
    }

    /// <summary>Underlying background colour at a physical screen pixel, clamped to the sampled plate.</summary>
    public Rgb At(int screenX, int screenY)
    {
        var ix = Math.Clamp(screenX - Left, 0, Size - 1);
        var iy = Math.Clamp(screenY - Top, 0, Size - 1);
        var p = (iy * Size + ix) * 4;
        var bytes = Bgra;
        return new Rgb(bytes[p + 2], bytes[p + 1], bytes[p]);
    }
}

public readonly record struct Rgb(byte R, byte G, byte B);

/// <summary>Pure sampling math; Win32 capture and threading live in SamplingWorker.</summary>
public static class DynamicSampling
{
    public const double SmartThreshold = 135.0;
    public const int TargetFps = 30;
    public const int IntervalMs = 33;
    public const int AdsPollMs = 12;

    public static bool IsBright(double meanLuma) => meanLuma > SmartThreshold;

    /// <summary>
    /// Marks the 48x48 pixels that are touched by the current artwork. Only used when capture
    /// protection is disabled; with WDA_EXCLUDEFROMCAPTURE the OS removes the overlay instead.
    /// </summary>
    public static void MarkCoveredPixels(Artwork art, int windowLeft, int windowTop, int plateLeft, int plateTop, bool[] covered)
    {
        if (covered.Length < BackgroundPlate.PixelCount)
            throw new ArgumentException("covered mask is too small", nameof(covered));
        for (var sy = 0; sy < BackgroundPlate.Size; sy++)
        {
            var localY = plateTop + sy - windowTop;
            var row = sy * BackgroundPlate.Size;
            if (localY < 0 || localY >= art.Height)
            {
                for (var sx = 0; sx < BackgroundPlate.Size; sx++)
                    covered[row + sx] = false;
                continue;
            }
            for (var sx = 0; sx < BackgroundPlate.Size; sx++)
            {
                var localX = plateLeft + sx - windowLeft;
                covered[row + sx] =
                    localX >= 0 && localX < art.Width &&
                    art.Coverage[localY * art.Width + localX] > 0;
            }
        }
    }

    public static int CountCovered(bool[] covered)
    {
        var count = 0;
        for (var i = 0; i < BackgroundPlate.PixelCount && i < covered.Length; i++)
        {
            if (covered[i]) count++;
        }
        return count;
    }

    /// <summary>
    /// Builds a clean plate from a raw 48x48 BGRA capture. With a dirty mask, the highlight
    /// (mean grey) is measured over clean pixels only and covered pixels are inpainted by a
    /// multi-source BFS from clean pixels. With a null mask every pixel is trusted.
    /// </summary>
    public static BackgroundPlate BuildPlate(byte[] raw, bool[]? covered, int left, int top, bool fallback = false)
    {
        if (raw == null || raw.Length < BackgroundPlate.ByteCount)
            throw new ArgumentException("raw capture must contain 48x48 BGRA pixels", nameof(raw));

        const int size = BackgroundPlate.Size;
        const int count = BackgroundPlate.PixelCount;
        var cleanCount = count;
        if (covered != null)
        {
            for (var i = 0; i < count; i++)
            {
                if (covered[i]) cleanCount--;
            }
        }

        var plate = new byte[BackgroundPlate.ByteCount];
        Buffer.BlockCopy(raw, 0, plate, 0, BackgroundPlate.ByteCount);

        if (cleanCount == 0)
            return new BackgroundPlate(new byte[BackgroundPlate.ByteCount], left, top, 0, 0, fallback, valid: false);

        var mean = MeanLuma(raw, covered, covered == null);

        if (covered != null && cleanCount < count)
        {
            var assigned = new bool[count];
            var queue = new Queue<int>(count);
            for (var i = 0; i < count; i++)
            {
                if (!covered[i])
                {
                    assigned[i] = true;
                    queue.Enqueue(i);
                }
            }

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                var cx = current % size;
                var cy = current / size;
                if (cx > 0) AssignNeighbour(plate, assigned, queue, current, current - 1);
                if (cx < size - 1) AssignNeighbour(plate, assigned, queue, current, current + 1);
                if (cy > 0) AssignNeighbour(plate, assigned, queue, current, current - size);
                if (cy < size - 1) AssignNeighbour(plate, assigned, queue, current, current + size);
            }
        }

        return new BackgroundPlate(plate, left, top, mean, cleanCount, fallback, valid: true);
    }

    private static void AssignNeighbour(byte[] plate, bool[] assigned, Queue<int> queue, int source, int target)
    {
        if (assigned[target])
            return;
        var s = source * 4;
        var t = target * 4;
        plate[t] = plate[s];
        plate[t + 1] = plate[s + 1];
        plate[t + 2] = plate[s + 2];
        plate[t + 3] = 255;
        assigned[target] = true;
        queue.Enqueue(target);
    }

    /// <summary>Mean BT.601 grey of a 48x48 BGRA patch, optionally excluding covered pixels.</summary>
    public static double MeanLuma(byte[] bgra, bool[]? covered, bool trustAll = false)
    {
        var sum = 0.0;
        var n = 0;
        for (var i = 0; i < BackgroundPlate.PixelCount; i++)
        {
            if (!trustAll && covered != null && covered[i])
                continue;
            var p = i * 4;
            sum += 0.299 * bgra[p + 2] + 0.587 * bgra[p + 1] + 0.114 * bgra[p];
            n++;
        }
        return n == 0 ? 0 : sum / n;
    }

    /// <summary>
    /// Chooses a 48x48 top-left such that the requested centre stays as close as possible
    /// while the square remains inside the primary monitor.
    /// </summary>
    public static int ClampPlateOrigin(int desiredCenter, int monitorStart, int monitorLength)
    {
        if (monitorLength <= BackgroundPlate.Size)
            return monitorStart;
        return Math.Clamp(desiredCenter - BackgroundPlate.Size / 2, monitorStart, monitorStart + monitorLength - BackgroundPlate.Size);
    }
}
