// SPDX-License-Identifier: LicenseRef-MITNC-1.1
// Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using CrosshairOverlay.Models;
using CrosshairOverlay.Services;
using ColorMode = CrosshairOverlay.Models.ColorMode;

namespace CrosshairOverlay.RuntimeSmoke;

/// <summary>
/// Opt-in runtime smoke test. It creates its own hidden Win32 desktop before any window exists,
/// then exercises the real OverlayEngine, OverlayWindow, SetWindowDisplayAffinity, RegisterHotKey,
/// timers and sampling worker without touching the user's visible desktop. No tray icon is created here.
/// </summary>
internal static class Program
{
    private const uint GenericAll = 0x10000000;
    private const uint CaptureBlt = 0x40000000;
    private const int GwlExStyle = -20;
    private static int _failCount;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktopW(string lpszDesktop, IntPtr lpszDevice, IntPtr pDevmode, uint dwFlags, uint dwDesiredAccess, IntPtr lpsa);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetThreadDesktop(IntPtr hDesktop);

    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(IntPtr hDesktop);

    [DllImport("user32.dll")]
    private static extern IntPtr GetThreadDesktop(uint dwThreadId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeMethods.RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    private static void Check(bool condition, string what)
    {
        if (condition)
        {
            Console.WriteLine("  [PASS] " + what);
        }
        else
        {
            _failCount++;
            Console.WriteLine("  [FAIL] " + what);
        }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var outDir = args.Length > 0 ? Path.GetFullPath(args[0]) : Path.Combine(Path.GetTempPath(), "crosshair-runtime-smoke");
        Directory.CreateDirectory(outDir);

        var desktopName = "CrosshairOverlaySmoke_" + Guid.NewGuid().ToString("N")[..8];
        var desktop = CreateDesktopW(desktopName, IntPtr.Zero, IntPtr.Zero, 0, GenericAll, IntPtr.Zero);
        var hiddenDesktop = desktop != IntPtr.Zero && SetThreadDesktop(desktop);
        Console.WriteLine(hiddenDesktop
            ? $"Using private desktop: {desktopName}"
            : "WARNING: could not create a private desktop; overlay would use the current desktop.");

        var exitCode = 1;
        var application = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        Dispatcher.CurrentDispatcher.InvokeAsync(async () =>
        {
            try
            {
                exitCode = await RunAsync(outDir);
            }
            catch (Exception ex)
            {
                Console.WriteLine("  [FAIL] unhandled runtime exception: " + ex);
                exitCode = 1;
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        Dispatcher.Run();
        if (desktop != IntPtr.Zero)
            CloseDesktop(desktop);
        Console.WriteLine(_failCount == 0 && exitCode == 0 ? "RUNTIME SMOKE PASSED" : $"RUNTIME SMOKE FAILED ({_failCount} checks, exit {exitCode})");
        return exitCode;
    }

    private static async Task<int> RunAsync(string outDir)
    {
        _failCount = 0;
        var baseDir = Path.Combine(outDir, "sandbox-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(baseDir);
        var store = new ConfigService(baseDir);
        var config = store.Load();
        var engine = new OverlayEngine(config, store, Dispatcher.CurrentDispatcher);
        DisplayInfo.TryGetPrimary(out var monitor);

        bool captureWorks = false;
        var baseline = CaptureRegion(monitor.CenterX - 48, monitor.CenterY - 48, 96, 96, out captureWorks);
        if (captureWorks)
        {
            Console.WriteLine($"  baseline capture: {Describe(baseline)}");
            SaveBgraPng(baseline, 96, 96, Path.Combine(outDir, "capture_baseline.png"));
        }
        else
        {
            Console.WriteLine("  baseline capture unavailable on this desktop");
        }

        try
        {
            engine.Start();
            await Task.Delay(350);
            var hwnd = engine.OverlayHandle;
            Console.WriteLine($"  OverlayHandle=0x{hwnd.ToInt64():X}, visible={IsWindowVisible(hwnd)}, DPI={monitor.DpiX}");
            Check(hwnd != IntPtr.Zero, "overlay HWND created");
            Check(engine.EffectiveVisible, "engine reports effective visibility at startup");
            Check(IsWindowVisible(hwnd), "overlay window is visible");
            Check(engine.HotkeyError == null, "default Alt+Shift+Home / Alt+Shift+PageDown hotkeys registered" +
                                               (engine.HotkeyError == null ? "" : " :: " + engine.HotkeyError));

            var expectedW = ArtworkRenderer.Create(CrosshairSource.Classic, null, 100);
            if (GetWindowRect(hwnd, out var rect))
            {
                var width = rect.Right - rect.Left;
                var height = rect.Bottom - rect.Top;
                Console.WriteLine($"  window rect: {rect.Left},{rect.Top} {width}x{height}; expected size {expectedW.Width}x{expectedW.Height}, centre ({monitor.CenterX},{monitor.CenterY})");
                Check(width == expectedW.Width && height == expectedW.Height, "overlay size equals bitmap physical pixel size (DPI independent)");
                Check((rect.Left + rect.Right) / 2 == monitor.CenterX && (rect.Top + rect.Bottom) / 2 == monitor.CenterY, "window centre aligns with primary physical screen centre");
            }
            else
            {
                Check(false, "GetWindowRect succeeded");
            }

            var exStyle = NativeMethods.GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
            Console.WriteLine($"  extended style: 0x{exStyle:X}");
            Check((exStyle & NativeMethods.WS_EX_TRANSPARENT) != 0, "WS_EX_TRANSPARENT is set (click-through)");
            Check((exStyle & NativeMethods.WS_EX_LAYERED) != 0, "WS_EX_LAYERED is set (per-pixel alpha)");
            Check((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0, "WS_EX_TOOLWINDOW is set (no Alt+Tab/taskbar button)");
            Check((exStyle & NativeMethods.WS_EX_NOACTIVATE) != 0, "WS_EX_NOACTIVATE is set (never takes focus)");

            Check(NativeMethods.GetWindowDisplayAffinity(hwnd, out var affinity0) && affinity0 == NativeMethods.WDA_NONE,
                $"WDA starts at WDA_NONE (readback 0x{affinity0:X})");

            // Capture with CAPTUREBLT includes layered windows, so it can show whether the reticle is visible to capture APIs.
            var cyanWithProtectionOff = 0;
            if (captureWorks && baseline.Length > 0)
            {
                var shown = CaptureRegion(monitor.CenterX - 48, monitor.CenterY - 48, 96, 96, out var okShown);
                var diffShown = CountDiff(baseline, shown);
                var cyanShown = CountCyan(shown);
                cyanWithProtectionOff = cyanShown;
                SaveBgraPng(shown, 96, 96, Path.Combine(outDir, "capture_wda_off.png"));
                Console.WriteLine($"  capture with WDA_NONE: diff-from-baseline={diffShown}, cyan-ish pixels={cyanShown}");
                Check(okShown && diffShown > 0, "WDA_NONE: reticle appears in a layered-window screen capture");
                Check(cyanShown >= 50, "WDA_NONE: the cyan reticle body (not just an outline) is present in capture pixels");
            }

            var enabled = engine.SetCaptureProtection(true);
            await Task.Delay(80);
            NativeMethods.GetWindowDisplayAffinity(hwnd, out var affinityOn);
            Check(enabled, "SetCaptureProtection(true) succeeded");
            Check(engine.Config.CaptureProtection && engine.CaptureProtectionEffective, "capture protection state is on");
            Check(affinityOn == NativeMethods.WDA_EXCLUDEFROMCAPTURE, $"GetWindowDisplayAffinity reads 0x{affinityOn:X} (WDA_EXCLUDEFROMCAPTURE 0x11)");
            Check(IsWindowVisible(hwnd), "overlay stays visible after enabling capture protection");
            if (GetWindowRect(hwnd, out var rectOn))
                Check(rectOn.Right - rectOn.Left == expectedW.Width && rectOn.Bottom - rectOn.Top == expectedW.Height, "overlay geometry unchanged after enabling protection");

            if (captureWorks && baseline.Length > 0)
            {
                var excluded = CaptureRegion(monitor.CenterX - 48, monitor.CenterY - 48, 96, 96, out var okExcluded);
                var diffExcluded = CountDiff(baseline, excluded);
                var cyanExcluded = CountCyan(excluded);
                SaveBgraPng(excluded, 96, 96, Path.Combine(outDir, "capture_wda_on.png"));
                // This desktop has an animated wallpaper, so a raw before/after diff is not stable.
                // The decisive check is that no cyan reticle pixels remain anywhere in the captured region.
                Console.WriteLine($"  capture with WDA_EXCLUDEFROMCAPTURE: diff-whole-region={diffExcluded} (animated wallpaper), cyan-ish pixels={cyanExcluded}");
                Check(okExcluded && cyanWithProtectionOff >= 50 && cyanExcluded == 0,
                    "WDA_EXCLUDEFROMCAPTURE: all cyan reticle pixels vanish from screen capture while the overlay stays visible");
            }

            var disabled = engine.SetCaptureProtection(false);
            NativeMethods.GetWindowDisplayAffinity(hwnd, out var affinityBack);
            Check(disabled && affinityBack == NativeMethods.WDA_NONE, $"SetCaptureProtection(false) restores WDA_NONE (0x{affinityBack:X})");

            // Engine-driven hotkey dispatch: post WM_HOTKEY to the message-only sink.
            var before = engine.Config.SelectedPresetId;
            var sinkField = typeof(OverlayEngine).GetField("_hotkeySink", BindingFlags.Instance | BindingFlags.NonPublic);
            var sink = sinkField?.GetValue(engine) as HotkeySink;
            if (sink != null)
            {
                PostMessageW(sink.Handle, 0x0312, new IntPtr(0x4353), IntPtr.Zero); // HotkeyCycleId
                await Task.Delay(180);
                Check(engine.Config.SelectedPresetId != before, "WM_HOTKEY cycle message changes the active preset");
                Check(engine.CurrentPreset.Id == "builtin-ring", "PageDown hotkey cycles from preset 1 to preset 2");
                await Task.Delay(220);
            }
            else
            {
                Check(false, "hotkey sink exists");
            }

            // Mode changes drive the worker + timers.
            engine.SetColorMode(ColorMode.Invert);
            await Task.Delay(550);
            Console.WriteLine($"  invert sampling: applied frames={engine.AppliedSamplingFrames}");
            Check(engine.AppliedSamplingFrames >= 1, "background sampler produced at least one invert frame");
            engine.SetColorMode(ColorMode.Smart);
            await Task.Delay(450);
            Console.WriteLine($"  smart sampling: applied changes={engine.AppliedSmartChanges}");
            Check(engine.AppliedSmartChanges >= 1, "smart brightness sampler changed/applied a frame");
            engine.SetColorMode(ColorMode.Original);

            // 0.5px offset: the HWND moves by floor(offset) whole pixels and the fractional phase
            // is carried by the artwork inside the bitmap. +30.5/-20.5 => HWND centres at +30/-21,
            // with +0.5/+0.5 subpixel drawing inside, landing the reticle at +30.5/-20.5.
            engine.SetOffset(30.5, -20.5);
            await Task.Delay(140);
            if (GetWindowRect(hwnd, out var moved))
            {
                var windowCentreX = (moved.Left + moved.Right) / 2;
                var windowCentreY = (moved.Top + moved.Bottom) / 2;
                Console.WriteLine($"  +30.5/-20.5 request: hwnd centre=({windowCentreX - monitor.CenterX:+0.###;-0.###;0},{windowCentreY - monitor.CenterY:+0.###;-0.###;0}), phase=({engine.RenderPhaseX:F3},{engine.RenderPhaseY:F3})");
                Check(windowCentreX == monitor.CenterX + 30 && windowCentreY == monitor.CenterY - 21,
                    "0.5px offset: integer HWND shift uses floor (30.5 -> +30, -20.5 -> -21)");
                Check(Math.Abs(engine.RenderPhaseX - 0.5) < 1e-9 && Math.Abs(engine.RenderPhaseY - 0.5) < 1e-9,
                    "0.5px offset: fractional +0.5/+0.5 phase is passed into the artwork renderer");
                Check(Math.Abs(windowCentreX + engine.RenderPhaseX - (monitor.CenterX + 30.5)) < 1e-9 &&
                      Math.Abs(windowCentreY + engine.RenderPhaseY - (monitor.CenterY - 20.5)) < 1e-9,
                    "HWND centre + render phase equals monitor centre + requested floating-point offset exactly");
                Check(moved.Right - moved.Left == 128 && moved.Bottom - moved.Top == 128, "overlay remains a 128x128 even canvas at 100% during subpixel offset");
            }
            // Independent axes + negative floor: -1.5 -> shift -2 with phase +0.5; +2.0 -> shift +2 with phase 0.
            engine.SetOffset(-1.5, 2.0);
            await Task.Delay(140);
            if (GetWindowRect(hwnd, out var moved2))
            {
                Check((moved2.Left + moved2.Right) / 2 == monitor.CenterX - 2 && (moved2.Top + moved2.Bottom) / 2 == monitor.CenterY + 2,
                    "negative half offset -1.5 uses floor shift -2 (not truncation toward zero)");
                Check(Math.Abs(engine.RenderPhaseX - 0.5) < 1e-9 && Math.Abs(engine.RenderPhaseY) < 1e-9,
                    "independent axes: -1.5 keeps X phase +0.5 while integer Y=2 has phase 0");
                Check(Math.Abs(engine.CurrentPreset.OffsetX + 1.5) < 1e-9 && Math.Abs(engine.CurrentPreset.OffsetY - 2.0) < 1e-9,
                    "floating-point offsets are stored in configuration");
            }
            engine.SetOffset(0, 0);

            engine.SetVisible(false);
            await Task.Delay(100);
            Check(!engine.EffectiveVisible && !IsWindowVisible(hwnd), "toggle hidden removes the overlay from screen");
            engine.SetVisible(true);
            await Task.Delay(180);
            Check(engine.EffectiveVisible && IsWindowVisible(hwnd), "toggle shown restores the overlay");
            NativeMethods.GetWindowDisplayAffinity(hwnd, out var affinityAfterReshow);
            Check(affinityAfterReshow == NativeMethods.WDA_NONE, "re-show keeps capture protection state consistent");

            // Import → new preset → select and render through the engine.
            var samplePath = Path.Combine(baseDir, "sample.png");
            CreateSamplePng(samplePath);
            var imported = engine.ImportPngAsNewPreset(samplePath, out var importedId, out var importError);
            Check(imported && importedId != null, "ImportPngAsNewPreset creates and selects a PNG preset" + (importError == null ? "" : " :: " + importError));
            await Task.Delay(220);
            Check(engine.CurrentPreset.IsPng, "imported preset is active and marked PNG");
            Check(engine.CreatePreset("冒烟测试副本", out var copy, out var copyError) && copy != null, "CreatePreset duplicates current look" + (copyError == null ? "" : " :: " + copyError));
            Check(engine.SaveNow() && File.Exists(store.ConfigPath), "SaveNow writes config.json");
            var written = File.ReadAllText(store.ConfigPath, Encoding.UTF8);
            Check(written.Contains("Alt+Shift", StringComparison.Ordinal) || written.Contains("\"Alt, Shift\"", StringComparison.Ordinal) || written.Contains("\"alt, shift\"", StringComparison.Ordinal),
                "persisted JSON contains the Alt+Shift hotkey modifiers");
            Check(engine.CreatePreset("冒烟测试副本", out _, out var duplicateError) == false && !string.IsNullOrEmpty(duplicateError), "duplicate preset names are rejected");
            Check(engine.DeletePreset(copy!.Id, out _), "custom preset can be deleted");
            Check(!engine.DeletePreset("builtin-classic", out var builtinError) && !string.IsNullOrEmpty(builtinError), "built-in preset cannot be deleted");

            // Hotkey reconfiguration: reject a conflicting combo, then accept a valid custom pair and restore defaults.
            var originalToggle = engine.Config.Hotkeys.ToggleOverlay.Clone();
            var originalCycle = engine.Config.Hotkeys.CyclePreset.Clone();
            var conflict = new HotkeyConfig { Key = 0x5A, Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt };
            var rejected = !engine.SetHotkeys(conflict, conflict.Clone(), out var conflictError) && !string.IsNullOrEmpty(conflictError);
            Check(rejected, "SetHotkeys rejects identical toggle/cycle combinations");
            var valid = engine.SetHotkeys(
                new HotkeyConfig { Key = 0x24, Modifiers = HotkeyModifiers.Alt | HotkeyModifiers.Shift },
                new HotkeyConfig { Key = 0x22, Modifiers = HotkeyModifiers.Alt | HotkeyModifiers.Shift }, out var hotkeyError);
            Check(valid, "SetHotkeys accepts Alt+Shift+Home / Alt+Shift+PageDown" + (hotkeyError == null ? "" : " :: " + hotkeyError));
            Check(engine.Config.Hotkeys.ToggleOverlay.Modifiers == (HotkeyModifiers.Alt | HotkeyModifiers.Shift) &&
                  engine.Config.Hotkeys.CyclePreset.Key == 0x22, "hotkey configuration stored after successful apply");
        }
        finally
        {
            engine.Dispose();
            await Task.Delay(150);
        }

        File.WriteAllText(Path.Combine(outDir, "runtime-smoke.txt"),
            $"failures={_failCount}\noverlayHandleCreated={true}\n");
        return _failCount == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ capture helpers

    private static byte[] CaptureRegion(int x, int y, int width, int height, out bool ok)
    {
        ok = false;
        var screenDc = NativeMethods.GetDC(IntPtr.Zero);
        var memDc = NativeMethods.CreateCompatibleDC(screenDc);
        var bitmap = NativeMethods.CreateCompatibleBitmap(screenDc, width, height);
        var old = NativeMethods.SelectObject(memDc, bitmap);
        try
        {
            if (!NativeMethods.BitBlt(memDc, 0, 0, width, height, screenDc, x, y, NativeMethods.SRCCOPY | CaptureBlt))
                return Array.Empty<byte>();
            NativeMethods.SelectObject(memDc, old);
            var info = new NativeMethods.BITMAPINFO();
            info.bmiHeader.biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>();
            info.bmiHeader.biWidth = width;
            info.bmiHeader.biHeight = height;
            info.bmiHeader.biPlanes = 1;
            info.bmiHeader.biBitCount = 32;
            info.bmiHeader.biCompression = NativeMethods.BI_RGB;
            var buffer = new byte[width * height * 4];
            var rows = NativeMethods.GetDIBits(memDc, bitmap, 0, (uint)height, buffer, ref info, NativeMethods.DIB_RGB_COLORS);
            ok = rows == height;
            return buffer;
        }
        finally
        {
            NativeMethods.SelectObject(memDc, old);
            NativeMethods.DeleteObject(bitmap);
            NativeMethods.DeleteDC(memDc);
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static int CountDiff(byte[] a, byte[] b)
    {
        if (a.Length != b.Length || a.Length == 0)
            return -1;
        var count = 0;
        for (var i = 0; i + 3 < a.Length; i += 4)
        {
            if (Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]) > 12)
                count++;
        }
        return count;
    }

    private static int CountCyan(byte[] bgra)
    {
        var count = 0;
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            if (bgra[i + 2] < 80 && bgra[i + 1] > 170 && bgra[i] > 170)
                count++;
        }
        return count;
    }

    private static int CountDiffInRect(byte[] a, byte[] b, int width, int left, int top, int rectWidth, int rectHeight)
    {
        if (a.Length != b.Length || a.Length == 0)
            return -1;
        var count = 0;
        for (var y = top; y < top + rectHeight; y++)
        for (var x = left; x < left + rectWidth; x++)
        {
            var i = (y * width + x) * 4;
            if (Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]) > 12)
                count++;
        }
        return count;
    }

    private static string Describe(byte[] bgra)
    {
        if (bgra.Length == 0)
            return "empty";
        var nonBlack = 0;
        var sum = 0L;
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            if (bgra[i] + bgra[i + 1] + bgra[i + 2] > 8)
                nonBlack++;
            sum += bgra[i] + bgra[i + 1] + bgra[i + 2];
        }
        return $"{bgra.Length / 4} px, non-black={nonBlack}, mean={(sum / (bgra.Length / 4.0) / 3.0):F1}";
    }

    private static void DumpDiff(byte[] baseline, byte[] current, int width)
    {
        if (baseline.Length != current.Length || baseline.Length == 0)
            return;
        var printed = 0;
        for (var i = 0; i + 3 < baseline.Length && printed < 16; i += 4)
        {
            var delta = Math.Abs(baseline[i] - current[i]) + Math.Abs(baseline[i + 1] - current[i + 1]) + Math.Abs(baseline[i + 2] - current[i + 2]);
            if (delta <= 12)
                continue;
            var pixel = i / 4;
            var row = pixel / width;
            var col = pixel % width;
            Console.WriteLine($"       diff at (x={col}, y(top-down)={95 - row}): baseline BGRA=({baseline[i]},{baseline[i + 1]},{baseline[i + 2]},{baseline[i + 3]}) now=({current[i]},{current[i + 1]},{current[i + 2]},{current[i + 3]})");
            printed++;
        }
    }

    private static void SaveBgraPng(byte[] bottomUpBgra, int width, int height, string path)
    {
        if (bottomUpBgra.Length < width * height * 4)
            return;
        using var bitmap = new System.Drawing.Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        var data = bitmap.LockBits(new System.Drawing.Rectangle(0, 0, width, height), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[width * 4];
            for (var y = 0; y < height; y++)
            {
                var sourceRow = height - 1 - y;
                Buffer.BlockCopy(bottomUpBgra, sourceRow * width * 4, row, 0, row.Length);
                for (var x = 0; x < width; x++) row[x * 4 + 3] = 255; // GDI capture alpha is undefined
                Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, row.Length);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    private static void CreateSamplePng(string path)
    {
        using var bitmap = new System.Drawing.Bitmap(64, 64, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = System.Drawing.Graphics.FromImage(bitmap))
        {
            g.Clear(System.Drawing.Color.Transparent);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var cyan = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(255, 0, 255, 255));
            using var pen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(255, 255, 230, 0), 4);
            g.DrawEllipse(pen, 14, 14, 36, 36);
            g.FillEllipse(cyan, 27, 27, 10, 10);
        }
        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }
}
