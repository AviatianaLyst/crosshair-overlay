// SPDX-License-Identifier: LicenseRef-MITNC-1.1
// Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media;
using System.Windows.Threading;
using CrosshairOverlay.Models;

namespace CrosshairOverlay.Services;

/// <summary>Immutable description of what the background sampler should do next.</summary>
public sealed class SamplingJob
{
    public long Generation { get; }
    public ColorMode Mode { get; }
    public Artwork Artwork { get; }
    public Color Primary { get; }
    public int WindowLeft { get; }
    public int WindowTop { get; }
    public PrimaryMonitorInfo Monitor { get; }
    public int TargetCenterX { get; }
    public int TargetCenterY { get; }
    public bool CaptureProtection { get; }

    public SamplingJob(
        long generation, ColorMode mode, Artwork artwork, Color primary,
        int windowLeft, int windowTop, PrimaryMonitorInfo monitor, int targetCenterX, int targetCenterY,
        bool captureProtection)
    {
        Generation = generation;
        Mode = mode;
        Artwork = artwork;
        Primary = primary;
        WindowLeft = windowLeft;
        WindowTop = windowTop;
        Monitor = monitor;
        TargetCenterX = targetCenterX;
        TargetCenterY = targetCenterY;
        CaptureProtection = captureProtection;
    }
}

/// <summary>Result delivered to the UI thread. Pixels are a complete Pbgra32 frame for Invert mode.</summary>
public readonly record struct SamplingFrameUpdate(
    long Generation, ColorMode Mode, bool SmartBright, byte[]? Pixels, double MeanLuma, bool UsedFallbackRegion);

/// <summary>
/// Owns one background thread that samples at ~30 FPS. Frames are handed to the UI through a
/// single coalescing slot: if the UI is still busy, the worker drops that frame instead of
/// building a backlog. Stale generations are rejected on the UI side.
/// </summary>
public sealed class SamplingWorker : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly Action<SamplingFrameUpdate> _callback;
    private readonly AutoResetEvent _signal = new(false);
    private readonly Thread _thread;
    private readonly object _jobGate = new();
    private SamplingJob? _job;
    private volatile bool _stopping;
    private int _pending;
    private bool _disposed;

    public SamplingWorker(Dispatcher dispatcher, Action<SamplingFrameUpdate> callback)
    {
        _dispatcher = dispatcher;
        _callback = callback;
        _thread = new Thread(ThreadMain)
        {
            IsBackground = true,
            Name = "CrosshairSampling",
            Priority = ThreadPriority.BelowNormal
        };
        _thread.Start();
    }

    public void SetJob(SamplingJob? job)
    {
        lock (_jobGate)
            _job = job;
        _signal.Set();
    }

    private SamplingJob? CurrentJob()
    {
        lock (_jobGate)
            return _job;
    }

    private void ThreadMain()
    {
        ScreenRegionCapturer? capturer = null;
        var covered = new bool[BackgroundPlate.PixelCount];
        var raw = new byte[BackgroundPlate.ByteCount];
        long lastGeneration = -1;
        ColorMode lastMode = ColorMode.Original;
        bool? lastSmartAccepted = null;

        try
        {
            while (!_stopping)
            {
                var job = CurrentJob();
                if (job == null || job.Mode == ColorMode.Original)
                {
                    lastGeneration = -1;
                    lastSmartAccepted = null;
                    _signal.WaitOne(100);
                    continue;
                }

                var started = Stopwatch.GetTimestamp();
                if (job.Generation != lastGeneration || job.Mode != lastMode)
                {
                    lastGeneration = job.Generation;
                    lastMode = job.Mode;
                    lastSmartAccepted = null;
                }

                capturer ??= new ScreenRegionCapturer();
                var update = TryProcess(job, capturer, raw, covered);
                if (update.HasValue)
                {
                    var frame = update.Value;
                    if (job.Mode == ColorMode.Smart)
                    {
                        if (lastSmartAccepted != frame.SmartBright)
                        {
                            if (Dispatch(frame))
                                lastSmartAccepted = frame.SmartBright;
                        }
                    }
                    else
                    {
                        Dispatch(frame);
                    }
                }

                var elapsedMs = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
                var wait = DynamicSampling.IntervalMs - (int)elapsedMs;
                if (wait > 0)
                    _signal.WaitOne(wait);
                else
                    Thread.Yield();
            }
        }
        catch (ObjectDisposedException)
        {
            // Shutdown raced with the wait handle.
        }
        catch (Exception ex)
        {
            // A failed capture worker must never take down the UI process. The overlay simply keeps its last frame.
            Debug.WriteLine("Sampling worker stopped unexpectedly: " + ex);
        }
        finally
        {
            capturer?.Dispose();
        }
    }

    private static SamplingFrameUpdate? TryProcess(SamplingJob job, ScreenRegionCapturer capturer, byte[] raw, bool[] covered)
    {
        var monitor = job.Monitor;
        var plateLeft = DynamicSampling.ClampPlateOrigin(job.TargetCenterX, monitor.Left, monitor.Width);
        var plateTop = DynamicSampling.ClampPlateOrigin(job.TargetCenterY, monitor.Top, monitor.Height);
        if (!capturer.Capture(plateLeft, plateTop, raw))
            return null;

        BackgroundPlate plate;
        if (job.CaptureProtection)
        {
            // WDA_EXCLUDEFROMCAPTURE + non-CAPTUREBLT BitBlt: the 48x48 capture already contains
            // the pixels underneath the reticle, so all of them are trustworthy.
            plate = DynamicSampling.BuildPlate(raw, null, plateLeft, plateTop);
        }
        else
        {
            DynamicSampling.MarkCoveredPixels(job.Artwork, job.WindowLeft, job.WindowTop, plateLeft, plateTop, covered);
            var dirty = DynamicSampling.CountCovered(covered);
            if (BackgroundPlate.PixelCount - dirty >= 64)
            {
                // Avoid the reticle's own opaque pixels and use only clean pixels for mean luma.
                plate = DynamicSampling.BuildPlate(raw, covered, plateLeft, plateTop);
            }
            else
            {
                // A large imported PNG can cover nearly the whole centre 48x48. Fall back to a
                // nearby clean 48x48 patch outside the overlay window instead of self-sampling.
                plate = TryCaptureCleanFallback(job, capturer, raw) ?? DynamicSampling.BuildPlate(raw, null, plateLeft, plateTop);
            }
        }

        if (!plate.IsValid)
            return null;

        var bright = DynamicSampling.IsBright(plate.MeanLuma);
        if (job.Mode == ColorMode.Smart)
            return new SamplingFrameUpdate(job.Generation, job.Mode, bright, null, plate.MeanLuma, plate.UsedFallbackRegion);

        var pixels = ArtworkRenderer.ComposeInvert(job.Artwork, job.Primary, plate, job.WindowLeft, job.WindowTop);
        return new SamplingFrameUpdate(job.Generation, job.Mode, bright, pixels, plate.MeanLuma, plate.UsedFallbackRegion);
    }

    private static BackgroundPlate? TryCaptureCleanFallback(SamplingJob job, ScreenRegionCapturer capturer, byte[] scratch)
    {
        var m = job.Monitor;
        var art = job.Artwork;
        var right = job.WindowLeft + art.Width + 8;
        var left = job.WindowLeft - 8 - BackgroundPlate.Size;
        var bottom = job.WindowTop + art.Height + 8;
        var top = job.WindowTop - 8 - BackgroundPlate.Size;
        var centerX = DynamicSampling.ClampPlateOrigin(job.TargetCenterX, m.Left, m.Width);
        var centerY = DynamicSampling.ClampPlateOrigin(job.TargetCenterY, m.Top, m.Height);

        Span<(int X, int Y)> candidates = stackalloc (int, int)[]
        {
            (right, centerY),
            (left, centerY),
            (centerX, bottom),
            (centerX, top)
        };
        foreach (var (x, y) in candidates)
        {
            if (x < m.Left || y < m.Top || x + BackgroundPlate.Size > m.Right || y + BackgroundPlate.Size > m.Bottom)
                continue;
            if (!capturer.Capture(x, y, scratch))
                continue;
            return DynamicSampling.BuildPlate(scratch, null, x, y, fallback: true);
        }
        return null;
    }

    private bool Dispatch(SamplingFrameUpdate frame)
    {
        if (_stopping)
            return false;
        if (Interlocked.CompareExchange(ref _pending, 1, 0) != 0)
            return false;
        try
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
            {
                try
                {
                    if (!_stopping)
                        _callback(frame);
                }
                finally
                {
                    Interlocked.Exchange(ref _pending, 0);
                }
            }));
            return true;
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref _pending, 0);
            if (ex is not InvalidOperationException and not ObjectDisposedException)
                Debug.WriteLine("Sampling dispatch failed: " + ex);
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _stopping = true;
        _signal.Set();
        if (_thread.IsAlive)
            _thread.Join(700);
        _signal.Dispose();
    }

    /// <summary>Persistent 48x48 GDI memory bitmap. Only ever touched by the sampling worker thread.</summary>
    private sealed class ScreenRegionCapturer : IDisposable
    {
        private readonly IntPtr _memoryDc;
        private readonly IntPtr _bitmap;
        private readonly IntPtr _previousBitmap;
        private bool _disposed;

        public ScreenRegionCapturer()
        {
            var screenDc = NativeMethods.GetDC(IntPtr.Zero);
            try
            {
                _memoryDc = NativeMethods.CreateCompatibleDC(screenDc);
                _bitmap = NativeMethods.CreateCompatibleBitmap(screenDc, BackgroundPlate.Size, BackgroundPlate.Size);
                _previousBitmap = NativeMethods.SelectObject(_memoryDc, _bitmap);
            }
            finally
            {
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            }
            if (_memoryDc == IntPtr.Zero || _bitmap == IntPtr.Zero)
                throw new InvalidOperationException("无法创建屏幕采样缓冲区。");
        }

        public bool Capture(int x, int y, byte[] destination)
        {
            if (_disposed || destination.Length < BackgroundPlate.ByteCount)
                return false;

            var screenDc = NativeMethods.GetDC(IntPtr.Zero);
            bool copied;
            try
            {
                // Deliberately SRCCOPY only (no CAPTUREBLT). Layered overlays are normally omitted
                // by GDI without CAPTUREBLT; the dirty mask adds a second line of defence.
                copied = NativeMethods.BitBlt(_memoryDc, 0, 0, BackgroundPlate.Size, BackgroundPlate.Size, screenDc, x, y, NativeMethods.SRCCOPY);
            }
            finally
            {
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            }
            if (!copied)
                return false;

            NativeMethods.BITMAPINFO info = default;
            info.bmiHeader.biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>();
            info.bmiHeader.biWidth = BackgroundPlate.Size;
            info.bmiHeader.biHeight = BackgroundPlate.Size; // positive => bottom-up rows
            info.bmiHeader.biPlanes = 1;
            info.bmiHeader.biBitCount = 32;
            info.bmiHeader.biCompression = NativeMethods.BI_RGB;

            // GetDIBits requires that the bitmap is not currently selected into a DC.
            NativeMethods.SelectObject(_memoryDc, _previousBitmap);
            int rows;
            try
            {
                rows = NativeMethods.GetDIBits(_memoryDc, _bitmap, 0, BackgroundPlate.Size, destination, ref info, NativeMethods.DIB_RGB_COLORS);
            }
            finally
            {
                NativeMethods.SelectObject(_memoryDc, _bitmap);
            }
            if (rows != BackgroundPlate.Size)
                return false;

            // Convert from bottom-up to top-down and set the ignored alpha byte to opaque.
            var stride = BackgroundPlate.Size * 4;
            var swap = new byte[stride];
            for (var top = 0; top < BackgroundPlate.Size / 2; top++)
            {
                var bottom = BackgroundPlate.Size - 1 - top;
                Buffer.BlockCopy(destination, top * stride, swap, 0, stride);
                Buffer.BlockCopy(destination, bottom * stride, destination, top * stride, stride);
                Buffer.BlockCopy(swap, 0, destination, bottom * stride, stride);
            }
            for (var p = 3; p < destination.Length; p += 4)
                destination[p] = 255;
            return true;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_previousBitmap != IntPtr.Zero)
                NativeMethods.SelectObject(_memoryDc, _previousBitmap);
            if (_bitmap != IntPtr.Zero)
                NativeMethods.DeleteObject(_bitmap);
            if (_memoryDc != IntPtr.Zero)
                NativeMethods.DeleteDC(_memoryDc);
        }
    }
}
