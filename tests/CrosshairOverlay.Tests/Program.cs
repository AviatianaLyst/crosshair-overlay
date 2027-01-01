// SPDX-License-Identifier: LicenseRef-MITNC-1.1
// Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using CrosshairOverlay.Models;
using CrosshairOverlay.Services;
using Color = System.Drawing.Color;
using ColorMode = CrosshairOverlay.Models.ColorMode;
using GdiBitmap = System.Drawing.Bitmap;
using GdiRectangle = System.Drawing.Rectangle;
using MediaColor = System.Windows.Media.Color;

namespace CrosshairOverlay.Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;
    private static readonly List<string> Failures = new();
    private static string _root = string.Empty;
    private static string _previewDir = string.Empty;

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        _root = args.Length > 0
            ? Path.GetFullPath(args[0])
            : Path.Combine(Path.GetTempPath(), "crosshair-overlay-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _previewDir = Path.Combine(_root, "preview");
        Directory.CreateDirectory(_previewDir);
        Console.WriteLine("Test root: " + _root);

        Run("default config values", TestDefaults);
        Run("config normalize and clamp", TestNormalize);
        Run("config save / load roundtrip", TestSaveLoadRoundtrip);
        Run("corrupt config recovery", TestCorruptConfig);
        Run("PNG validation and import", TestPngImport);
        Run("vector geometry at 100%", TestVectorGeometry100);
        Run("vector geometry at other scales", TestVectorGeometryScaled);
        Run("even canvas and 0.5px subpixel alignment", TestSubpixelAlignment);
        Run("vector and PNG colour composition", TestComposition);
        Run("invert composition per pixel", TestInvertComposition);
        Run("dirty-mask inpainting and luma threshold", TestSamplingMath);
        Run("right-button ADS state machine", TestAdsStateMachine);
        Run("hotkey formatting", TestHotkeyFormatting);
        Run("primary display info", TestDisplayInfo);
        GeneratePreviews();

        Console.WriteLine();
        Console.WriteLine($"PASSED {_passed}, FAILED {_failed}");
        if (_failed > 0)
        {
            foreach (var failure in Failures)
                Console.WriteLine("  FAIL: " + failure);
            return 1;
        }
        return 0;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine("[PASS] " + name);
        }
        catch (Exception ex)
        {
            _failed++;
            Failures.Add(name + " :: " + ex.Message);
            Console.WriteLine("[FAIL] " + name + " :: " + ex.Message);
        }
    }

    private static void AssertTrue(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }

    private static void AssertEqual<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{what}: expected {expected}, got {actual}");
    }

    private static void AssertNear(double expected, double actual, double tolerance, string what)
    {
        if (Math.Abs(expected - actual) > tolerance)
            throw new Exception($"{what}: expected {expected} ± {tolerance}, got {actual}");
    }

    private static Color Rgb(byte r, byte g, byte b) => Color.FromArgb(r, g, b);

    // ------------------------------------------------------------------ config

    private static void TestDefaults()
    {
        var config = AppConfig.CreateDefault();
        AssertEqual(3, config.Presets.Count, "built-in count");
        AssertEqual("预设1: COD/BF6 经典带点十字", config.Presets[0].Name, "preset 1 name");
        AssertEqual("预设2: 冲锋/霰弹圆环点", config.Presets[1].Name, "preset 2 name");
        AssertEqual("预设3: Squad/RON 战术人字翼", config.Presets[2].Name, "preset 3 name");
        AssertEqual(CrosshairSource.Classic, config.Presets[0].Source, "preset 1 source");
        AssertEqual(CrosshairSource.Ring, config.Presets[1].Source, "preset 2 source");
        AssertEqual(CrosshairSource.Chevron, config.Presets[2].Source, "preset 3 source");
        AssertEqual("#00FFFF", config.Presets[0].PrimaryColor, "preset 1 colour");
        AssertEqual("#00FFFF", config.Presets[1].PrimaryColor, "preset 2 colour");
        AssertEqual("#FFE600", config.Presets[2].PrimaryColor, "preset 3 colour");
        AssertEqual(AdsMode.Disabled, config.Presets[0].AdsMode, "preset 1 ADS");
        AssertEqual(AdsMode.Disabled, config.Presets[1].AdsMode, "preset 2 ADS");
        AssertEqual(AdsMode.Hold, config.Presets[2].AdsMode, "preset 3 ADS default Hold");
        AssertEqual(0.0, config.Presets[0].OffsetX + config.Presets[0].OffsetY, "preset 1 offset 0");
        AssertEqual(100.0, config.Presets[0].ScalePercent, "preset 1 scale");
        AssertEqual(100.0, config.Presets[0].OpacityPercent, "preset 1 opacity");
        AssertEqual(true, config.Visible, "visible default");
        AssertEqual(false, config.CaptureProtection, "capture protection default");
        AssertEqual(ColorMode.Original, config.ColorMode, "colour mode default");
        AssertEqual(0x24, config.Hotkeys.ToggleOverlay.Key, "Home default");
        AssertEqual(0x22, config.Hotkeys.CyclePreset.Key, "PageDown default");
        AssertEqual(HotkeyModifiers.Alt | HotkeyModifiers.Shift, config.Hotkeys.ToggleOverlay.Modifiers, "Alt+Shift+Home default");
        AssertEqual(HotkeyModifiers.Alt | HotkeyModifiers.Shift, config.Hotkeys.CyclePreset.Modifiers, "Alt+Shift+PageDown default");
        AssertEqual("builtin-classic", config.SelectedPresetId, "default selection");
        AssertTrue(config.Presets.All(p => p.IsBuiltIn), "all default presets built-in");
    }

    private static void TestNormalize()
    {
        using var scope = new TempDir(_root, "normalize");
        var store = new ConfigService(scope.Path);
        var config = new AppConfig
        {
            ColorMode = (ColorMode)999,
            SelectedPresetId = "does-not-exist",
            Hotkeys = new HotkeySettings
            {
                ToggleOverlay = new HotkeyConfig { Key = 0x24, Modifiers = HotkeyModifiers.Control },
                CyclePreset = new HotkeyConfig { Key = 0x24, Modifiers = HotkeyModifiers.Control }
            },
            Presets = new List<PresetConfig>
            {
                new()
                {
                    Id = "builtin-classic", Name = "  ", Source = CrosshairSource.Classic, PrimaryColor = "not-a-colour",
                    OffsetX = 1000.0, OffsetY = -1000.0, ScalePercent = 999, OpacityPercent = 1, AdsMode = AdsMode.Hold
                },
                new()
                {
                    Id = "custom-one", Name = "  我的预设  ", Source = CrosshairSource.Chevron, PrimaryColor = "00ffff",
                    OffsetX = -301.0, OffsetY = 301.0, ScalePercent = double.NaN, OpacityPercent = double.PositiveInfinity,
                    AdsMode = (AdsMode)77
                },
                new()
                {
                    Id = "custom-two", Name = "丢失的 PNG", Source = CrosshairSource.Png,
                    ImagePath = "Assets/missing.png", PrimaryColor = "#112233", OffsetX = 12.3456, OffsetY = -0.0004
                },
                new()
                {
                    Id = "custom-one", Name = "重复 Id", Source = CrosshairSource.Ring, PrimaryColor = "#FFFFFF",
                    OffsetX = double.NaN, OffsetY = double.NegativeInfinity
                }
            }
        };

        var warnings = store.Normalize(config);
        AssertTrue(warnings.Count >= 4, "normalize should report warnings");
        AssertEqual((int)ColorMode.Original, (int)config.ColorMode, "invalid colour mode reset");
        AssertEqual(3, config.Presets.Count(p => p.IsBuiltIn), "all built-ins restored");
        AssertTrue(config.Presets[0].Id == "builtin-classic" && config.Presets[1].Id == "builtin-ring" &&
                   config.Presets[2].Id == "builtin-chevron", "built-ins canonical order");
        AssertTrue(config.Presets.Select(p => p.Id).Distinct().Count() == config.Presets.Count, "ids unique");
        AssertTrue(config.Presets.Any(p => p.Id == config.SelectedPresetId), "selected preset exists");
        var classic = config.Presets.First(p => p.Id == "builtin-classic");
        AssertEqual(300.0, classic.OffsetX, "classic offset clamp high");
        AssertEqual(-300.0, classic.OffsetY, "classic offset clamp low");
        AssertEqual(300.0, classic.ScalePercent, "classic scale clamp");
        AssertEqual(10.0, classic.OpacityPercent, "classic opacity clamp to 10%");
        var ring = config.Presets.First(p => p.Id == "builtin-ring");
        AssertEqual("预设2: 冲锋/霰弹圆环点", ring.Name, "missing built-in restored with template name");
        AssertEqual("#00FFFF", ring.PrimaryColor, "missing built-in restored with template colour");
        var missingPng = config.Presets.First(p => p.Name == "丢失的 PNG");
        AssertEqual(CrosshairSource.Classic, missingPng.Source, "missing PNG falls back to classic");
        AssertEqual(string.Empty, missingPng.ImagePath, "missing PNG path cleared");
        AssertNear(12.346, missingPng.OffsetX, 1e-9, "fractional offset rounded to 0.001px precision");
        AssertNear(0.0, missingPng.OffsetY, 1e-9, "tiny negative offset normalised to +0.0");
        var custom = config.Presets.First(p => p.Name == "我的预设");
        AssertEqual(100.0, custom.ScalePercent, "NaN scale fallback");
        AssertEqual(100.0, custom.OpacityPercent, "infinite opacity fallback");
        AssertEqual(AdsMode.Disabled, custom.AdsMode, "invalid ADS reset");
        AssertEqual("#00FFFF", custom.PrimaryColor, "hex gets normalised with #");
        AssertTrue(config.Hotkeys.CyclePreset.Key == 0, "conflicting cycle hotkey cleared");
        AssertEqual(0x24, config.Hotkeys.ToggleOverlay.Key, "first hotkey survives conflict");
        AssertEqual(0.0, config.Presets.Last().OffsetX, "NaN offset normalised to 0.0 on the duplicate-id preset");
        AssertEqual(0.0, config.Presets.Last().OffsetY, "infinite offset normalised to 0.0 on the duplicate-id preset");
        AssertEqual("重复 Id", config.Presets.Last().Name, "duplicate-id preset keeps its name");
    }

    private static void TestSaveLoadRoundtrip()
    {
        using var scope = new TempDir(_root, "roundtrip");
        var store = new ConfigService(scope.Path);
        var config = AppConfig.CreateDefault();
        config.Presets.Add(new PresetConfig
        {
            Id = "custom-roundtrip", Name = "中文预设 “引号” & <标签>", Source = CrosshairSource.Ring,
            PrimaryColor = "#123456", OffsetX = -37.5, OffsetY = 48.25, ScalePercent = 175, OpacityPercent = 73,
            AdsMode = AdsMode.Toggle
        });
        config.SelectedPresetId = "custom-roundtrip";
        config.ColorMode = ColorMode.Smart;
        config.CaptureProtection = true;
        config.Hotkeys.CyclePreset = new HotkeyConfig { Key = 0x50, Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Shift };

        var saved = store.Save(config);
        AssertTrue(saved.Success, "save succeeds: " + saved.Error);
        var json = File.ReadAllText(store.ConfigPath, Encoding.UTF8);
        AssertTrue(json.Contains("预设3: Squad/RON 战术人字翼", StringComparison.Ordinal), "Chinese names readable in JSON");
        AssertTrue(json.Contains("\"colorMode\": \"Smart\"", StringComparison.Ordinal), "enums stored as readable strings");
        AssertTrue(json.Contains("\"captureProtection\": true", StringComparison.Ordinal), "camelCase fields");
        AssertTrue(json.Contains("\"adsMode\": \"Hold\"", StringComparison.Ordinal), "preset ADS persisted");
        AssertTrue(!json.Contains("\\u9884", StringComparison.OrdinalIgnoreCase), "Chinese not unicode-escaped");

        var loaded = store.Load();
        AssertTrue(string.IsNullOrEmpty(store.LastLoadWarning), "clean load warning: " + store.LastLoadWarning);
        AssertEqual(4, loaded.Presets.Count, "preset count after load");
        AssertEqual("custom-roundtrip", loaded.SelectedPresetId, "selected id after load");
        AssertEqual(ColorMode.Smart, loaded.ColorMode, "colour mode after load");
        AssertEqual(true, loaded.CaptureProtection, "capture flag after load");
        AssertEqual(HotkeyModifiers.Control | HotkeyModifiers.Shift, loaded.Hotkeys.CyclePreset.Modifiers, "modifiers after load");
        AssertEqual(0x50, loaded.Hotkeys.CyclePreset.Key, "hotkey key after load");
        var p = loaded.Presets.First(x => x.Id == "custom-roundtrip");
        AssertEqual("中文预设 “引号” & <标签>", p.Name, "custom name after load");
        AssertNear(-37.5, p.OffsetX, 1e-9, "fractional offset X after load");
        AssertNear(48.25, p.OffsetY, 1e-9, "fractional offset Y after load");
        AssertTrue(json.Contains("-37.5", StringComparison.Ordinal) && json.Contains("48.25", StringComparison.Ordinal), "fractional offsets stored as JSON numbers");
        AssertEqual(175.0, p.ScalePercent, "scale");
        AssertEqual(73.0, p.OpacityPercent, "opacity");
        AssertEqual(AdsMode.Toggle, p.AdsMode, "ADS mode");
        AssertTrue(!File.Exists(store.ConfigPath + ".tmp"), "temp file cleaned by atomic replace");
    }

    private static void TestCorruptConfig()
    {
        using var scope = new TempDir(_root, "corrupt");
        var store = new ConfigService(scope.Path);
        File.WriteAllText(store.ConfigPath, "{ this is not valid json ", Encoding.UTF8);
        var loaded = store.Load();
        AssertEqual(3, loaded.Presets.Count, "fallback default presets");
        AssertTrue(!string.IsNullOrEmpty(store.LastLoadWarning), "corrupt warning surfaced");
        AssertTrue(!File.Exists(store.ConfigPath), "corrupt file moved away");
        var backups = Directory.GetFiles(scope.Path, "config.corrupt-*.json");
        AssertEqual(1, backups.Length, "corrupt backup created");

        File.WriteAllText(store.ConfigPath, "null", Encoding.UTF8);
        var second = store.Load();
        AssertEqual(3, second.Presets.Count, "null JSON falls back to defaults");
        AssertEqual(2, Directory.GetFiles(scope.Path, "config.corrupt-*.json").Length, "second corrupt backup created");

        // Partial JSON with missing properties must normalize instead of crashing.
        File.WriteAllText(store.ConfigPath, "{ \"visible\": false, \"presets\": [] }", Encoding.UTF8);
        var partial = store.Load();
        AssertEqual(false, partial.Visible, "partial config preserves supplied field");
        AssertEqual(3, partial.Presets.Count, "partial config restores built-ins");
        AssertTrue(!string.IsNullOrEmpty(store.LastLoadWarning), "repair warning for missing built-ins");
    }

    // ------------------------------------------------------------------ PNG import + artwork

    private static string CreateTestPng(string dir, string name, int width, int height, Action<GdiBitmap> draw)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        using var bitmap = new GdiBitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.None;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            draw(bitmap);
        }
        bitmap.Save(path, ImageFormat.Png);
        return path;
    }

    private static void TestPngImport()
    {
        using var scope = new TempDir(_root, "png");
        var store = new ConfigService(scope.Path);
        var sourceDir = Path.Combine(_root, "png-sources");
        var sourcePath = CreateTestPng(sourceDir, "my-crosshair.png", 32, 24, bitmap =>
        {
            // Asymmetric pattern so we can catch accidental flips/rotations.
            for (var y = 0; y < bitmap.Height; y++)
            for (var x = 0; x < bitmap.Width; x++)
            {
                if ((x == 3 && y == 2) || (x == 28 && y == 20))
                    bitmap.SetPixel(x, y, Color.FromArgb(255, 255, 0, 0));
                else if (x is >= 10 and < 22 && y is >= 6 and < 18)
                    bitmap.SetPixel(x, y, Color.FromArgb(180, 0, 255, 0));
            }
        });

        var imported = store.ImportPng(sourcePath);
        AssertTrue(imported.Success, "PNG import succeeds: " + imported.Error);
        AssertEqual(32, imported.Width, "import width");
        AssertEqual(24, imported.Height, "import height");
        AssertTrue(imported.RelativePath!.StartsWith("Assets/custom-", StringComparison.Ordinal), "asset relative path");
        AssertTrue(imported.RelativePath.EndsWith(".png", StringComparison.Ordinal), "asset extension");
        var copiedPath = Path.Combine(scope.Path, imported.RelativePath.Replace('/', Path.DirectorySeparatorChar));
        AssertTrue(File.Exists(copiedPath), "asset copied into Assets");
        AssertTrue(!Path.GetFullPath(sourcePath).Equals(Path.GetFullPath(copiedPath), StringComparison.OrdinalIgnoreCase), "source not referenced in place");

        var fake = Path.Combine(sourceDir, "fake.png");
        File.WriteAllText(fake, "not a png");
        AssertTrue(!store.ImportPng(fake).Success, "text file with .png extension rejected");
        var jpegAsPng = Path.Combine(sourceDir, "jpeg.png");
        using (var bmp = new GdiBitmap(10, 10)) { bmp.Save(jpegAsPng, ImageFormat.Jpeg); }
        AssertTrue(!store.ImportPng(jpegAsPng).Success, "non-PNG content rejected");
        var missing = store.ImportPng(Path.Combine(sourceDir, "nope.png"));
        AssertTrue(!missing.Success && !string.IsNullOrEmpty(missing.Error), "missing file rejected gracefully");
        var huge = CreateTestPng(sourceDir, "huge.png", 1025, 1, _ => { });
        var hugeResult = store.ImportPng(huge);
        AssertTrue(!hugeResult.Success, "oversized PNG rejected");
        AssertTrue(hugeResult.Error!.Contains("1024", StringComparison.Ordinal), "size limit mentioned");
        var wrongExt = CreateTestPng(sourceDir, "thing.bmp", 4, 4, _ => { });
        AssertTrue(!store.ImportPng(wrongExt).Success, "non-.png extension rejected");
        Directory.Delete(sourceDir, recursive: true);

        // Add a PNG preset and make sure relative asset resolution survives save/load.
        var config = AppConfig.CreateDefault();
        config.Presets.Add(new PresetConfig
        {
            Id = "custom-png", Name = "导入的 PNG", Source = CrosshairSource.Png, ImagePath = imported.RelativePath,
            PrimaryColor = "#00FFFF", ScalePercent = 100, OpacityPercent = 100, AdsMode = AdsMode.Disabled
        });
        config.SelectedPresetId = "custom-png";
        AssertTrue(store.Save(config).Success, "save PNG config");
        var loaded = store.Load();
        var pngPreset = loaded.Presets.First(p => p.Id == "custom-png");
        AssertEqual(CrosshairSource.Png, pngPreset.Source, "PNG preset remains PNG after load");
        AssertEqual(imported.RelativePath, pngPreset.ImagePath, "PNG path preserved");
        AssertTrue(AppPaths.TryResolveAsset(scope.Path, pngPreset.ImagePath, out var full) && File.Exists(full), "asset resolves");
        AssertTrue(!AppPaths.TryResolveAsset(scope.Path, "Assets/../config.json", out _), "path traversal rejected");
        AssertTrue(!AppPaths.TryResolveAsset(scope.Path, Path.Combine(scope.Path, "config.json"), out _), "absolute path rejected");

        // Rendering the PNG uses its real alpha and exact 1:1 pixels at 100% inside an even
        // canvas whose anchor is the 128px base-canvas centre (64,64).
        var art = ArtworkRenderer.Create(CrosshairSource.Png, full, 100);
        AssertEqual(128, art.Width, "PNG even canvas width at 100%");
        AssertEqual(128, art.Height, "PNG even canvas height at 100%");
        AssertEqual(64, art.AnchorX, "PNG anchor X is the even canvas centre");
        AssertEqual(64, art.AnchorY, "PNG anchor Y is the even canvas centre");
        var originX = art.AnchorX - 16; // 32px image centred on the 64px boundary
        var originY = art.AnchorY - 12; // 24px image centred on the 64px boundary
        var red = PixelAt(art.PngPremulBgra, art.Width, originX + 3, originY + 2);
        AssertEqual(255, (int)red.A, "opaque red alpha");
        AssertTrue(red.R > 240 && red.G < 15 && red.B < 15, "top-left asymmetric marker stays at x=3,y=2");
        var red2 = PixelAt(art.PngPremulBgra, art.Width, originX + 28, originY + 20);
        AssertTrue(red2.R > 240 && red2.G < 15 && red2.B < 15, "bottom-right asymmetric marker stays at x=28,y=20");
        var semitransparent = PixelAt(art.PngPremulBgra, art.Width, originX + 12, originY + 9);
        AssertEqual(180, (int)semitransparent.A, "semi-transparent alpha preserved");
        AssertTrue(semitransparent.G > 170 && semitransparent.R < 10, "premultiplied colour preserved");
        AssertEqual(0, (int)PixelAt(art.PngPremulBgra, art.Width, originX, originY).A, "transparent pixel stays transparent");
        AssertEqual(0, (int)art.Coverage[0], "transparent canvas corner coverage zero");
        AssertEqual(255, (int)art.Coverage[(originY + 2) * art.Width + originX + 3], "opaque coverage value");
        AssertEqual(0, (int)art.Coverage[originY * art.Width + originX + 3], "transparent source row stays transparent");

        var scaled = ArtworkRenderer.Create(CrosshairSource.Png, full, 150);
        AssertEqual(128, scaled.Width, "PNG 150% still fits the 128px even base canvas");
        AssertEqual(128, scaled.Height, "PNG 150% height is the even base canvas");
        AssertEqual(64, scaled.AnchorX, "PNG 150% anchor X");
        AssertEqual(64, scaled.AnchorY, "PNG 150% anchor Y");
        var small = ArtworkRenderer.Create(CrosshairSource.Png, full, 20);
        AssertEqual(128, small.Width, "PNG 20% uses the even base canvas");
        var smallBounds = AlphaBounds(small.PngPremulBgra, small.Width, small.Height, alphaOffset: 3);
        AssertEqual(6, smallBounds.Width, "PNG 20% target width uses rounding (6.4 -> 6)");
        // 20% height target is 5px; GDI+ rounds 4.8 to 5, an odd pixel count, so the 64px-boundary
        // centring places it at y=61.5 and bilinear coverage spreads across 6 rows (symmetrically).
        AssertEqual(6, smallBounds.Height, "PNG 20% 5px target at half-pixel Y centre covers 6 antialiased rows");

        var pngHalf = ArtworkRenderer.Create(CrosshairSource.Png, full, 100, 0.5, 0.5);
        AssertEqual(128, pngHalf.Width, "PNG phase+half keeps even canvas width");
        AssertEqual(0.5, pngHalf.PhaseX, "PNG renderer stores phase X");
        AssertEqual(0.5, pngHalf.PhaseY, "PNG renderer stores phase Y");

        // A solid PNG lets us verify smart/invert treatment of imported artwork.
        var solidPath = CreateTestPng(sourceDir + "-solid", "solid.png", 8, 8, bmp =>
        {
            using var g = Graphics.FromImage(bmp);
            using var brush = new SolidBrush(Color.FromArgb(255, 12, 34, 200));
            g.FillRectangle(brush, 0, 0, 8, 8);
        });
        var solidArt = ArtworkRenderer.Create(CrosshairSource.Png, solidPath, 100);
        var solidBounds = AlphaBounds(solidArt.PngPremulBgra, solidArt.Width, solidArt.Height);
        AssertEqual(60, solidBounds.Left, "8px PNG at 100% starts at x=60 inside 128px canvas");
        AssertEqual(67, solidBounds.Right, "8px PNG at 100% ends at x=67 (pixel-exact, no resampling)");
        AssertEqual(60, solidBounds.Top, "8px PNG at 100% starts at y=60");
        AssertEqual(67, solidBounds.Bottom, "8px PNG at 100% ends at y=67");
        var solidHalf = ArtworkRenderer.Create(CrosshairSource.Png, solidPath, 100, 0.5, 0.5);
        var solidHalfBounds = AlphaBounds(solidHalf.PngPremulBgra, solidHalf.Width, solidHalf.Height);
        AssertEqual(60, solidHalfBounds.Left, "half-phase PNG keeps its left edge pixel partially covered");
        AssertEqual(68, solidHalfBounds.Right, "half-phase PNG spreads 0.5px into the guard pixel on the right");
        AssertEqual(60, solidHalfBounds.Top, "half-phase PNG keeps its top edge pixel partially covered");
        AssertEqual(68, solidHalfBounds.Bottom, "half-phase PNG spreads 0.5px into the guard pixel at the bottom");
        AssertTrue(PixelAt(solidHalf.PngPremulBgra, solidHalf.Width, 68, 64).A is >= 100 and <= 155, "PNG right guard pixel contains about half coverage at phase 0.5");
        var brightPng = ArtworkRenderer.ComposeSmartBright(solidArt);
        var pixel = PixelAt(brightPng, solidArt.Width, 64, 64);
        AssertTrue(pixel.A == 255 && pixel.R == 0 && pixel.G == 0 && pixel.B == 0, "smart bright turns PNG into pure black silhouette");
        var originalPng = ArtworkRenderer.ComposeOriginal(solidArt, ColorUtil.Cyan);
        var origPixel = PixelAt(originalPng, solidArt.Width, 64, 64);
        AssertTrue(origPixel.R == 12 && origPixel.G == 34 && origPixel.B == 200 && origPixel.A == 255, "PNG original keeps its colours regardless of primary");
        Directory.Delete(sourceDir + "-solid", recursive: true);

        // Once the scaled image no longer fits the 128px base canvas, the PNG canvas grows symmetrically to an even size.
        var largePath = CreateTestPng(sourceDir + "-large", "large.png", 200, 100, bmp =>
        {
            using var g = Graphics.FromImage(bmp);
            using var brush = new SolidBrush(Color.FromArgb(255, 0, 255, 255));
            g.FillRectangle(brush, 0, 0, 200, 100);
        });
        var large = ArtworkRenderer.Create(CrosshairSource.Png, largePath, 300);
        AssertEqual(602, large.Width, "large PNG 300%: 600px image + 2px guard = 602 even canvas");
        AssertEqual(302, large.Height, "large PNG 300%: 300px image + 2px guard = 302 even canvas");
        AssertEqual(301, large.AnchorX, "large PNG anchor X");
        AssertEqual(151, large.AnchorY, "large PNG anchor Y");
        var largeCentre = PixelAt(large.PngPremulBgra, large.Width, 301, 151);
        AssertTrue(largeCentre.A == 255 && largeCentre.G > 200 && largeCentre.B > 200, "large cyan PNG content is centred on its anchor");
        AssertEqual(0, (int)PixelAt(large.PngPremulBgra, large.Width, 0, 0).A, "large PNG transparent guard border");
        Directory.Delete(sourceDir + "-large", recursive: true);
    }

    // ------------------------------------------------------------------ geometry / composition

    private readonly record struct Pixel(byte B, byte G, byte R, byte A);
    private readonly record struct AlphaBox(int Left, int Top, int Right, int Bottom)
    {
        public int Width => Right - Left + 1;
        public int Height => Bottom - Top + 1;
    }

    private static AlphaBox AlphaBounds(byte[] bgra, int width, int height, int alphaOffset = 3)
    {
        var left = int.MaxValue;
        var top = int.MaxValue;
        var right = -1;
        var bottom = -1;
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            if (bgra[(y * width + x) * 4 + alphaOffset] == 0)
                continue;
            if (x < left) left = x;
            if (x > right) right = x;
            if (y < top) top = y;
            if (y > bottom) bottom = y;
        }
        return right < left ? new AlphaBox(0, 0, -1, -1) : new AlphaBox(left, top, right, bottom);
    }

    private static Pixel PixelAt(byte[] pbgra, int width, int x, int y)
    {
        var p = (y * width + x) * 4;
        return new Pixel(pbgra[p], pbgra[p + 1], pbgra[p + 2], pbgra[p + 3]);
    }

    private static Pixel MaskPixel(Artwork art, byte[] mask, int x, int y)
    {
        var p = (y * art.Width + x) * 4;
        return new Pixel(mask[p], mask[p + 1], mask[p + 2], mask[p + 3]);
    }

    private static Artwork Art(CrosshairSource source, double scale = 100) =>
        ArtworkRenderer.Create(source, null, scale);

    private static void AssertNoOpaqueBorder(Artwork art, string name)
    {
        for (var x = 0; x < art.Width; x++)
        {
            AssertEqual(0, (int)art.Coverage[x], $"{name}: top border x={x}");
            AssertEqual(0, (int)art.Coverage[(art.Height - 1) * art.Width + x], $"{name}: bottom border x={x}");
        }
        for (var y = 0; y < art.Height; y++)
        {
            AssertEqual(0, (int)art.Coverage[y * art.Width], $"{name}: left border y={y}");
            AssertEqual(0, (int)art.Coverage[y * art.Width + art.Width - 1], $"{name}: right border y={y}");
        }
    }

    private static void TestVectorGeometry100()
    {
        const int C = 64;

        // All built-in vectors use the same even 128x128 base canvas at 100%, anchored at (64,64).
        var classic = Art(CrosshairSource.Classic);
        AssertEqual(128, classic.Width, "classic even canvas width");
        AssertEqual(128, classic.Height, "classic even canvas height");
        AssertEqual(C, classic.AnchorX, "classic anchor X = 64");
        AssertEqual(C, classic.AnchorY, "classic anchor Y = 64");
        AssertEqual(0.0, classic.PhaseX, "classic integer phase X");
        AssertEqual(0.0, classic.PhaseY, "classic integer phase Y");
        AssertNoOpaqueBorder(classic, "classic");
        AssertTrue(classic.IsVector && classic.PngPremulBgra.Length == 0, "classic is vector artwork");

        // Classic arms: gap radius 6, length 14, span 40, width 2, body centred on the x=64/y=64 boundary.
        for (var x = C - 20; x <= C - 7; x++)
        {
            AssertEqual(255, (int)classic.BodyCoverage[(C - 1) * 128 + x], $"classic left arm upper body pixel x={x}");
            AssertEqual(255, (int)classic.BodyCoverage[C * 128 + x], $"classic left arm lower body pixel x={x}");
            AssertEqual(0, (int)classic.BodyCoverage[(C - 2) * 128 + x], $"classic pixel above body row x={x}");
            AssertEqual(0, (int)classic.BodyCoverage[(C - 3) * 128 + x], $"classic far above body row x={x}");
        }
        for (var x = C + 6; x <= C + 19; x++)
        {
            AssertEqual(255, (int)classic.BodyCoverage[(C - 1) * 128 + x], $"classic right arm upper body pixel x={x}");
            AssertEqual(255, (int)classic.BodyCoverage[C * 128 + x], $"classic right arm lower body pixel x={x}");
        }
        for (var y = C - 20; y <= C - 7; y++)
        {
            AssertEqual(255, (int)classic.BodyCoverage[y * 128 + (C - 1)], $"classic top arm left body pixel y={y}");
            AssertEqual(255, (int)classic.BodyCoverage[y * 128 + C], $"classic top arm right body pixel y={y}");
        }
        for (var y = C + 6; y <= C + 19; y++)
        {
            AssertEqual(255, (int)classic.BodyCoverage[y * 128 + (C - 1)], $"classic bottom arm left body pixel y={y}");
            AssertEqual(255, (int)classic.BodyCoverage[y * 128 + C], $"classic bottom arm right body pixel y={y}");
        }
        AssertEqual(0, (int)classic.BodyCoverage[C * 128 + (C - 6)], "classic horizontal gap starts at x=58");
        AssertEqual(0, (int)classic.BodyCoverage[C * 128 + (C + 5)], "classic horizontal gap ends before x=69");
        AssertEqual(0, (int)classic.BodyCoverage[C * 128 + (C - 21)], "classic outer arm pixel is outline, not body");
        AssertTrue(classic.OutlineCoverage[C * 128 + (C - 21)] >= 250, "classic left 1px outline at x=43");
        AssertTrue(classic.OutlineCoverage[C * 128 + (C + 20)] >= 250, "classic right 1px outline at x=84");
        AssertTrue(classic.OutlineCoverage[C * 128 + (C - 6)] >= 250, "classic inner outline cap at x=58");
        AssertTrue(classic.OutlineCoverage[(C - 2) * 128 + (C - 17)] >= 250, "classic outline row above horizontal arm");
        AssertTrue(classic.OutlineCoverage[(C + 1) * 128 + (C - 17)] >= 250, "classic outline row below horizontal arm");
        var leftBody = 0;
        var rightBody = 0;
        for (var x = C - 21; x < C - 5; x++) if (classic.BodyCoverage[C * 128 + x] > 127) leftBody++;
        for (var x = C + 5; x < C + 21; x++) if (classic.BodyCoverage[C * 128 + x] > 127) rightBody++;
        AssertEqual(14, leftBody, "classic left arm pixel length at 100%");
        AssertEqual(14, rightBody, "classic right arm pixel length at 100%");

        // Dot: even 2px body (+2px silhouette => 4px), no odd-diameter pixel-centre shifting.
        AssertEqual(2.0, ArtworkRenderer.ClassicDotBodyDiameter, "classic dot diameter spec is 2px");
        var dotMass = 0;
        for (var y = C - 1; y <= C; y++)
        for (var x = C - 1; x <= C; x++)
            dotMass += classic.BodyCoverage[y * 128 + x];
        var dotArea = dotMass / 255.0;
        // A 2px-diameter circle has geometric area pi*1^2 = 3.14px, split symmetrically over the four
        // pixels that meet at the centre boundary (no pixel is forced to an odd-diameter ink blob).
        AssertTrue(dotArea > 2.6 && dotArea < 3.45, $"2px classic dot covers about 3px of body area ({dotArea:F2}px)");
        AssertTrue(classic.BodyCoverage[C * 128 + C] >= 200, "classic dot contributes strong coverage at the centre pixel");
        AssertEqual(0, (int)classic.BodyCoverage[C * 128 + (C - 2)], "2px dot does not extend to x=62 on centre row");
        AssertEqual(0, (int)classic.BodyCoverage[C * 128 + (C + 1)], "2px dot does not extend to x=65 on centre row");
        AssertTrue(classic.OutlineCoverage[C * 128 + (C - 2)] >= 150, "dot outline pixel at x=62 on centre row");
        AssertTrue(classic.OutlineCoverage[C * 128 + (C + 1)] >= 150, "dot outline pixel at x=65 on centre row");
        AssertTrue(classic.OutlineCoverage[(C - 2) * 128 + (C - 1)] > 0, "4px outlined dot silhouette reaches y=62");
        AssertEqual(0, (int)classic.OutlineCoverage[C * 128 + (C - 3)], "outlined dot silhouette stops before x=61");
        var dotBodyMass = 0;
        for (var y = C - 3; y <= C + 2; y++)
        for (var x = C - 3; x <= C + 2; x++)
            if (Math.Abs(x - C) > 20 || Math.Abs(y - C) > 5) dotBodyMass += classic.BodyCoverage[y * 128 + x];
        AssertEqual(0, dotBodyMass, "no stray body pixels outside arms/dot core");

        // Ring: same 128 canvas and anchor; ring radii 16..18 body / 15..19 silhouette, dot Ø4 / Ø6.
        var ring = Art(CrosshairSource.Ring);
        AssertEqual(128, ring.Width, "ring even canvas width");
        AssertEqual(128, ring.Height, "ring even canvas height");
        AssertEqual(C, ring.AnchorX, "ring anchor X = 64");
        AssertEqual(C, ring.AnchorY, "ring anchor Y = 64");
        AssertNoOpaqueBorder(ring, "ring");
        AssertTrue(ring.OutlineCoverage[(C - 19) * 128 + C] >= 150, "ring outer 1px outline at y=45");
        AssertTrue(ring.BodyCoverage[(C - 18) * 128 + C] >= 150, "ring top body anti-aliased edge at y=46");
        AssertTrue(ring.BodyCoverage[(C - 17) * 128 + C] >= 250, "ring top body fully covered at y=47");
        AssertTrue(ring.OutlineCoverage[(C - 18) * 128 + C] >= 250, "ring silhouette contains body edge at y=46");
        AssertEqual(0, (int)ring.BodyCoverage[(C - 10) * 128 + C], "ring annulus gap is transparent at y=54");
        AssertEqual(0, (int)ring.OutlineCoverage[(C - 10) * 128 + C], "ring silhouette gap at y=54");
        AssertEqual(255, (int)ring.BodyCoverage[C * 128 + C], "ring 4px dot centre opaque");
        AssertTrue(ring.OutlineCoverage[(C - 3) * 128 + C] >= 150, "ring dot outline at y=61");
        var ringBodyArea = ring.BodyCoverage.Sum(v => (int)v) / 255.0;
        AssertTrue(ringBodyArea > 215 && ringBodyArea < 240, $"ring body area plausible ({ringBodyArea:F1}px)");

        // Chevron: same 128 canvas, 90-degree tip on the centre row, horizontal wings symmetric about y=64.
        var chevron = Art(CrosshairSource.Chevron);
        AssertEqual(128, chevron.Width, "chevron even canvas width");
        AssertEqual(128, chevron.Height, "chevron even canvas height");
        AssertEqual(C, chevron.AnchorX, "chevron anchor X = 64");
        AssertEqual(C, chevron.AnchorY, "chevron anchor Y = 64");
        AssertNoOpaqueBorder(chevron, "chevron");
        for (var x = C - 21; x <= C - 11; x++)
            AssertEqual(255, (int)chevron.BodyCoverage[C * 128 + x], $"chevron left wing body x={x}");
        AssertEqual(0, (int)chevron.BodyCoverage[C * 128 + (C - 10)], "chevron left wing gap starts at x=54");
        AssertTrue(chevron.OutlineCoverage[C * 128 + (C - 22)] >= 250, "chevron left wing outer outline at x=42");
        AssertTrue(chevron.OutlineCoverage[C * 128 + (C - 10)] >= 250, "chevron left wing inner outline at x=54");
        for (var x = C + 10; x <= C + 20; x++)
            AssertEqual(255, (int)chevron.BodyCoverage[C * 128 + x], $"chevron right wing body x={x}");
        AssertTrue(chevron.OutlineCoverage[C * 128 + (C + 9)] >= 250, "chevron right wing inner outline at x=73");
        AssertTrue(chevron.OutlineCoverage[C * 128 + (C + 21)] >= 250, "chevron right wing outer outline at x=85");
        AssertTrue(chevron.BodyCoverage[(C - 1) * 128 + (C - 17)] >= 250, "chevron wing body upper row y=63");
        AssertEqual(0, (int)chevron.BodyCoverage[(C - 2) * 128 + (C - 17)], "chevron wing body absent on row y=62");
        AssertTrue(chevron.OutlineCoverage[(C - 2) * 128 + (C - 17)] >= 250, "chevron wing outline row y=62");
        AssertTrue(chevron.OutlineCoverage[(C + 1) * 128 + (C - 17)] >= 250, "chevron wing outline row y=65");

        // Visible tip starts exactly on the centre row; nothing is painted above it in the centre column.
        AssertTrue(chevron.BodyCoverage[C * 128 + (C - 1)] > 0 && chevron.BodyCoverage[C * 128 + C] > 0, "chevron tip starts on centre row y=64");
        for (var y = 0; y < C; y++)
            AssertEqual(0, (int)chevron.Coverage[y * 128 + C], $"chevron paints nothing above its centred tip (row {y})");
        var apexAlpha = 0;
        for (var y = C - 3; y <= C + 4; y++) apexAlpha += chevron.BodyCoverage[y * 128 + C];
        AssertTrue(apexAlpha > 300, "chevron apex/arms body around x=64");
        AssertTrue(chevron.BodyCoverage[(C + 4) * 128 + (C - 3)] > 150, "chevron left arm at y=68, x=61");
        AssertTrue(chevron.BodyCoverage[(C + 4) * 128 + (C + 3)] > 150, "chevron right arm at y=68, x=67");
        AssertEqual(0, (int)chevron.BodyCoverage[(C + 4) * 128 + C], "chevron is a ^ with open space under apex");
        var extraOutline = 0;
        for (var i = 0; i < chevron.OutlineCoverage.Length; i++)
            if (chevron.OutlineCoverage[i] > chevron.BodyCoverage[i]) extraOutline++;
        AssertTrue(extraOutline > 100, $"chevron silhouette has a 1px outer border beyond the body ({extraOutline} pixels)");
    }

    private static void TestVectorGeometryScaled()
    {
        const int C = 64;
        var classic300 = Art(CrosshairSource.Classic, 300);
        AssertEqual(128, classic300.Width, "classic 300% still fits the even 128px base canvas");
        AssertEqual(C, classic300.AnchorX, "classic 300% anchor");
        AssertNoOpaqueBorder(classic300, "classic300");
        var body = 0;
        var cover = 0;
        for (var x = 0; x < 128; x++)
        {
            if (classic300.BodyCoverage[C * 128 + x] > 127) body++;
            if (classic300.Coverage[C * 128 + x] > 0) cover++;
        }
        AssertTrue(body >= 84 && cover > body, $"classic 300% centre row has 42px arms + 6px dot plus outline (body={body}, cover={cover})");
        AssertEqual(0, (int)classic300.BodyCoverage[C * 128 + 1], "classic 300% leftmost body starts later than outline");

        var ring300 = Art(CrosshairSource.Ring, 300);
        AssertEqual(128, ring300.Width, "ring 300% still fits the even 128px base canvas");
        AssertEqual(C, ring300.AnchorX, "ring 300% anchor");
        AssertNoOpaqueBorder(ring300, "ring300");
        var ringTopHit = false;
        for (var y = 4; y <= 10; y++) if (ring300.Coverage[y * 128 + C] > 0) ringTopHit = true;
        AssertTrue(ringTopHit, "ring 300% silhouette reaches the top of the 57px radius around y=7");
        AssertTrue(ring300.Coverage[C * 128 + (C - 57)] > 0 || ring300.Coverage[(C - 57) * 128 + C] > 0, "ring 300% silhouette pixel at radius 57");

        var chevron300 = Art(CrosshairSource.Chevron, 300);
        AssertEqual(134, chevron300.Width, "chevron 300% grows symmetrically to 134px (even)");
        AssertEqual(67, chevron300.AnchorX, "chevron 300% anchor is 67, not an integer-artefact shift");
        AssertNoOpaqueBorder(chevron300, "chevron300");
        var pixelsAboveTip = 0;
        for (var y = 50; y < 67; y++) if (chevron300.OutlineCoverage[y * 134 + 67] > 0) pixelsAboveTip++;
        AssertEqual(0, pixelsAboveTip, "chevron 300% paints nothing above the anchor row");
        AssertTrue(chevron300.OutlineCoverage[67 * 134 + 67] > 0 && chevron300.BodyCoverage[67 * 134 + 67] > 0,
            "chevron 300% tip starts exactly on the anchor row");

        var classic20 = Art(CrosshairSource.Classic, 20);
        AssertEqual(128, classic20.Width, "classic 20% keeps the even base canvas");
        AssertEqual(C, classic20.AnchorX, "classic 20% anchor stays centred");
        AssertNoOpaqueBorder(classic20, "classic20");
        var nonzero = classic20.BodyCoverage.Count(v => v > 0) + classic20.OutlineCoverage.Count(v => v > 0);
        AssertTrue(nonzero > 0, "classic 20% still renders anti-aliased pixels");
        AssertTrue(classic20.BodyCoverage.Max() < 255, "classic 20% thin lines are alpha-blended rather than solid blocks");
    }

    private static (double X, double Y, double Mass) CoverageCentroid(Artwork art, bool body = false)
    {
        var data = body ? art.BodyCoverage : art.Coverage;
        double sx = 0, sy = 0, mass = 0;
        for (var y = 0; y < art.Height; y++)
        for (var x = 0; x < art.Width; x++)
        {
            double a = data[y * art.Width + x];
            if (a <= 0) continue;
            sx += a * (x + 0.5);
            sy += a * (y + 0.5);
            mass += a;
        }
        return (sx / mass, sy / mass, mass / 255.0);
    }

    private static void TestSubpixelAlignment()
    {
        AssertEqual(128, ArtworkRenderer.BaseCanvasSize, "base canvas is even 128px");
        AssertEqual(64f, ArtworkRenderer.BaseCenter, "base canvas centre is exactly (64,64)");
        const int C = 64;

        foreach (var source in new[] { CrosshairSource.Classic, CrosshairSource.Ring, CrosshairSource.Chevron })
        {
            var art = ArtworkRenderer.Create(source, null, 100);
            AssertEqual(128, art.Width, $"{source}: even 128px canvas at phase 0");
            AssertEqual(128, art.Height, $"{source}: even 128px canvas height at phase 0");
            AssertEqual(C, art.AnchorX, $"{source}: anchor X is 64");
            AssertEqual(C, art.AnchorY, $"{source}: anchor Y is 64");
            var baseC = CoverageCentroid(art);
            AssertTrue(Math.Abs(baseC.X - C) < 0.2, $"{source}: geometry centred on x=64 (centroid {baseC.X:F3})");
            if (source == CrosshairSource.Chevron)
                AssertTrue(baseC.Y > C, "chevron mass lies below its centred tip as expected");
            else
                AssertTrue(Math.Abs(baseC.Y - C) < 0.2, $"{source}: geometry centred on y=64 (centroid {baseC.Y:F3})");

            // X phase 0.5 only: the coverage centroid must move by half a physical pixel in X
            // and stay on the same subpixel row in Y (independent axes).
            var xOnly = ArtworkRenderer.Create(source, null, 100, 0.5, 0.0);
            var xc = CoverageCentroid(xOnly);
            AssertNear(baseC.X + 0.5, xc.X, 0.03, $"{source}: X phase 0.5 moves centroid +0.5px");
            AssertNear(baseC.Y, xc.Y, 0.03, $"{source}: X phase 0.5 leaves Y centroid unchanged");
            AssertNear(baseC.Mass, xc.Mass, baseC.Mass * 0.02, $"{source}: X phase 0.5 preserves coverage mass");
            AssertNoOpaqueBorder(xOnly, $"{source} x-phase .5");

            // Y phase 0.5 only.
            var yOnly = ArtworkRenderer.Create(source, null, 100, 0.0, 0.5);
            var yc = CoverageCentroid(yOnly);
            AssertNear(baseC.X, yc.X, 0.03, $"{source}: Y phase 0.5 leaves X centroid unchanged");
            AssertNear(baseC.Y + 0.5, yc.Y, 0.03, $"{source}: Y phase 0.5 moves centroid +0.5px");
            AssertNear(baseC.Mass, yc.Mass, baseC.Mass * 0.02, $"{source}: Y phase 0.5 preserves coverage mass");
            AssertNoOpaqueBorder(yOnly, $"{source} y-phase .5");

            // Both phases together accumulate to (+0.5, +0.5).
            var both = ArtworkRenderer.Create(source, null, 100, 0.5, 0.5);
            var bc = CoverageCentroid(both);
            AssertNear(baseC.X + 0.5, bc.X, 0.03, $"{source}: XY phase 0.5 moves centroid +0.5px in X");
            AssertNear(baseC.Y + 0.5, bc.Y, 0.03, $"{source}: XY phase 0.5 moves centroid +0.5px in Y");
            AssertTrue(Math.Abs(both.PhaseX - 0.5) < 1e-12 && Math.Abs(both.PhaseY - 0.5) < 1e-12, $"{source}: artwork records subpixel phases");

            // Extreme zoom + phase must never clip at the even bitmap border (guard accounts for phase).
            var big = ArtworkRenderer.Create(source, null, 300, 0.5, 0.5);
            AssertNoOpaqueBorder(big, $"{source} 300% phase .5");
        }

        // Direct pixel splits for the classic arms: at X phase .5 the outer left body pixel is
        // exactly half-covered; vertical rows remain fully covered because Y phase is still 0.
        var classic = Art(CrosshairSource.Classic);
        var classicHalfX = ArtworkRenderer.Create(CrosshairSource.Classic, null, 100, 0.5, 0.0);
        AssertTrue(classicHalfX.BodyCoverage[C * 128 + (C - 20)] is >= 126 and <= 129, "classic X phase .5 splits left arm outer pixel 50/50");
        AssertEqual(255, (int)classicHalfX.BodyCoverage[(C - 1) * 128 + (C - 14)], "classic X phase .5 keeps full-height body rows (Y phase 0)");
        AssertEqual(0, (int)classicHalfX.BodyCoverage[(C - 2) * 128 + (C - 14)], "classic X phase .5 does not shift body vertically");
        var classicHalfY = ArtworkRenderer.Create(CrosshairSource.Classic, null, 100, 0.0, 0.5);
        AssertTrue(classicHalfY.BodyCoverage[(C - 1) * 128 + (C - 14)] is >= 126 and <= 129, "classic Y phase .5 splits upper arm row 50/50");
        AssertEqual(255, (int)classicHalfY.BodyCoverage[C * 128 + (C - 14)], "classic Y phase .5 keeps centre row fully covered");
        AssertTrue(classicHalfY.BodyCoverage[(C + 1) * 128 + (C - 14)] is >= 126 and <= 129, "classic Y phase .5 splits lower arm row 50/50");
        AssertEqual(0, (int)classicHalfY.BodyCoverage[(C - 2) * 128 + (C - 14)], "classic Y phase .5 does not bleed above its geometric edge");

        // Offset split: offset = integer window shift + [0,1) phase drawn inside that window.
        var cases = new (double Offset, int Shift, double Phase)[]
        {
            (0.0, 0, 0.0), (0.5, 0, 0.5), (-0.5, -1, 0.5), (1.5, 1, 0.5), (-1.5, -2, 0.5),
            (2.25, 2, 0.25), (-2.25, -3, 0.75), (0.75, 0, 0.75), (-0.25, -1, 0.75),
            (300.0, 300, 0.0), (-300.0, -300, 0.0), (299.5, 299, 0.5), (-299.5, -300, 0.5)
        };
        foreach (var (offset, shift, phase) in cases)
        {
            SubpixelOffset.Split(offset, out var gotShift, out var gotPhase);
            AssertEqual(shift, gotShift, $"split({offset}) integer window shift");
            AssertNear(phase, gotPhase, 1e-12, $"split({offset}) subpixel phase");
            AssertNear(offset, gotShift + gotPhase, 1e-12, $"split({offset}) reconstructs exact offset");
            // Visual centre after the split equals monitor centre + offset for an arbitrary monitor.
            const int monitorCentre = 1280;
            const int anchor = 64;
            var windowLeft = monitorCentre + gotShift - anchor;
            var visualCentre = windowLeft + anchor + gotPhase;
            AssertNear(monitorCentre + offset, visualCentre, 1e-12, $"window + phase lands at monitor centre {offset:+0.0;-0.0;0}");
        }

        AssertNear(12.346, SubpixelOffset.Normalize(12.3456), 1e-12, "offset normalised to 0.001px precision");
        AssertNear(-300.0, SubpixelOffset.Normalize(-300.123), 1e-12, "offset clamp low");
        AssertNear(300.0, SubpixelOffset.Normalize(300.123), 1e-12, "offset clamp high");
        AssertNear(0.5, SubpixelOffset.Normalize(0.5004), 1e-12, "offset small fractional preserved");
        AssertEqual(0.0, SubpixelOffset.Normalize(double.NaN), "NaN offset becomes 0");
        AssertEqual(0.0, SubpixelOffset.Normalize(double.PositiveInfinity), "infinite offset becomes 0");
        AssertEqual(0.0, SubpixelOffset.Normalize(-0.0004), "negative zero removed");
    }

    private static void TestComposition()
    {
        const int C = 64;
        var classic = Art(CrosshairSource.Classic);
        var cyan = ArtworkRenderer.ComposeOriginal(classic, ColorUtil.Cyan);
        var outlinePixel = PixelAt(cyan, 128, C - 21, C);
        AssertTrue(outlinePixel.A == 255 && outlinePixel.R == 0 && outlinePixel.G == 0 && outlinePixel.B == 0, "cyan classic outline is pure black");
        var bodyPixel = PixelAt(cyan, 128, C - 17, C);
        AssertTrue(bodyPixel.A == 255 && bodyPixel.R == 0 && bodyPixel.G == 255 && bodyPixel.B == 255, "cyan classic body is #00FFFF");
        AssertEqual(0, (int)PixelAt(cyan, 128, 0, 0).A, "transparent pixel remains transparent");

        // Pure black primary => automatically pure white outline.
        var black = ArtworkRenderer.ComposeOriginal(classic, ColorUtil.Black);
        var blackBody = PixelAt(black, 128, C - 17, C);
        var blackOutline = PixelAt(black, 128, C - 21, C);
        AssertTrue(blackBody.A == 255 && blackBody.R == 0 && blackBody.G == 0 && blackBody.B == 0, "black classic body is pure black");
        AssertTrue(blackOutline.A == 255 && blackOutline.R == 255 && blackOutline.G == 255 && blackOutline.B == 255, "black classic outline is pure white");

        foreach (var color in new[] { ColorUtil.White, ColorUtil.Yellow })
        {
            var frame = ArtworkRenderer.ComposeOriginal(classic, color);
            var op = PixelAt(frame, 128, C + 20, C);
            AssertTrue(op.A == 255 && op.R == 0 && op.G == 0 && op.B == 0, $"bright primary {color} uses black outline");
            var bp = PixelAt(frame, 128, C + 18, C);
            AssertTrue(bp.A == 255 && bp.R == color.R && bp.G == color.G && bp.B == color.B, $"primary {color} painted exactly");
        }

        // Smart-bright variant: black body with white 1px border, including the ring's inner border.
        var bright = ArtworkRenderer.ComposeSmartBright(classic);
        var brightBody = PixelAt(bright, 128, C - 17, C);
        var brightOutline = PixelAt(bright, 128, C - 21, C);
        AssertTrue(brightBody.A == 255 && brightBody.R == 0 && brightBody.G == 0 && brightBody.B == 0, "smart bright body is pure black");
        AssertTrue(brightOutline.A == 255 && brightOutline.R == 255 && brightOutline.G == 255 && brightOutline.B == 255, "smart bright outline is pure white");

        var ring = Art(CrosshairSource.Ring);
        var ringBright = ArtworkRenderer.ComposeSmartBright(ring);
        var ringBrightOuter = PixelAt(ringBright, 128, C, C - 19);
        AssertTrue(ringBrightOuter.A > 150 && ringBrightOuter.R == ringBrightOuter.A && ringBrightOuter.R > 150, "ring outer outline is white in smart bright");
        var ringBody = PixelAt(ringBright, 128, C, C - 17);
        AssertTrue(ringBody.A >= 250 && ringBody.R == 0, "ring body black in smart bright");
        var ringBrightInner = PixelAt(ringBright, 128, C, C - 15);
        AssertTrue(ringBrightInner.A > 30 && ringBrightInner.R == ringBrightInner.A, "ring inner outline is white too");

        // Every primary colour keeps a visible 1px contrasting outline pixel at the same place.
        foreach (var color in ColorUtil.QuickColors)
        {
            var frame = ArtworkRenderer.ComposeOriginal(ring, color);
            var outer = PixelAt(frame, 128, C, C - 19);
            var expected = ColorUtil.ContrastOutline(color);
            AssertTrue(outer.A >= 150 && outer.R == expected.R * outer.A / 255 && outer.G == expected.G * outer.A / 255 && outer.B == expected.B * outer.A / 255,
                $"ring outline for {ColorUtil.ToHex(color)} should be {ColorUtil.ToHex(expected)}");
        }
    }

    private static BackgroundPlate MakePlate(int left, int top, Func<int, int, (byte R, byte G, byte B)> background, int size = 48)
    {
        var raw = new byte[BackgroundPlate.ByteCount];
        for (var y = 0; y < BackgroundPlate.Size; y++)
        for (var x = 0; x < BackgroundPlate.Size; x++)
        {
            var (r, g, b) = background(left + x, top + y);
            var p = (y * BackgroundPlate.Size + x) * 4;
            raw[p] = b;
            raw[p + 1] = g;
            raw[p + 2] = r;
            raw[p + 3] = 255;
        }
        return DynamicSampling.BuildPlate(raw, null, left, top);
    }

    private static void TestInvertComposition()
    {
        const int C = 64;
        var art = Art(CrosshairSource.Classic);
        // Window at (100,100), anchor 64 => reticle centre (164,164). Plate is the 48x48 square around it.
        const int plateLeft = 140, plateTop = 140;
        var plate = MakePlate(plateLeft, plateTop, (sx, sy) =>
        {
            // Background gradient makes each inverse pixel unique.
            return ((byte)((sx * 7) % 256), (byte)((sy * 5) % 256), (byte)(((sx + sy) * 3) % 256));
        });

        var invert = ArtworkRenderer.ComposeInvert(art, ColorUtil.Cyan, plate, 100, 100);
        // Body pixel local (47,64) => screen (147,164).
        var bg = plate.At(147, 164);
        var body = PixelAt(invert, 128, C - 17, C);
        AssertEqual(255, (int)body.A, "invert body opaque");
        AssertEqual((byte)(255 - bg.B), body.B, "invert B channel");
        AssertEqual((byte)(255 - bg.G), body.G, "invert G channel");
        AssertEqual((byte)(255 - bg.R), body.R, "invert R channel");
        // Outline keeps the primary-derived contrast colour (black for cyan).
        var outline = PixelAt(invert, 128, C - 21, C);
        AssertTrue(outline.A == 255 && outline.B == 0 && outline.G == 0 && outline.R == 0, "cyan invert outline stays pure black");
        // Each neighbouring body pixel must use its own background pixel, not one sampled colour.
        var bgNext = plate.At(148, 164);
        var bodyNext = PixelAt(invert, 128, C - 16, C);
        AssertEqual((byte)(255 - bgNext.R), bodyNext.R, "invert reads per-pixel background R");
        AssertTrue(bg.R != bgNext.R || bg.G != bgNext.G || bg.B != bgNext.B, "test background varies per pixel");
        AssertEqual(0, (int)PixelAt(invert, 128, 0, 0).A, "transparent area stays transparent in invert mode");

        var invertBlack = ArtworkRenderer.ComposeInvert(art, ColorUtil.Black, plate, 100, 100);
        var outlineBlack = PixelAt(invertBlack, 128, C - 21, C);
        AssertTrue(outlineBlack.A == 255 && outlineBlack.R == 255 && outlineBlack.G == 255 && outlineBlack.B == 255, "black primary invert keeps white outline");

        // Even far outside the 48x48 sample, lookup clamps gracefully to the nearest plate pixel.
        var huge = Art(CrosshairSource.Chevron, 300);
        var hugeFrame = ArtworkRenderer.ComposeInvert(huge, ColorUtil.Yellow, plate, 100, 100);
        AssertEqual(huge.Width * huge.Height * 4, hugeFrame.Length, "invert frame covers all pixels at 300%");
        var anyBody = false;
        for (var i = 3; i < hugeFrame.Length; i += 4)
            if (hugeFrame[i] > 0) { anyBody = true; break; }
        AssertTrue(anyBody, "300% invert frame is not empty");

        // PNG invert preserves the PNG alpha and inverts the underlying patch.
        var solidPath = CreateTestPng(Path.Combine(_root, "invert-src"), "png.png", 6, 6, bmp =>
        {
            for (var y = 0; y < 6; y++)
            for (var x = 0; x < 6; x++)
                bmp.SetPixel(x, y, Color.FromArgb(x == 0 ? 128 : 255, 250, 40, 20));
        });
        var pngArt = ArtworkRenderer.Create(CrosshairSource.Png, solidPath, 100);
        var pngOrigin = 64 - 3; // 6px PNG centred on the 64 boundary inside the 128px even canvas
        var pngInvert = ArtworkRenderer.ComposeInvert(pngArt, ColorUtil.Cyan, plate, 100, 100);
        var pngOpaque = PixelAt(pngInvert, pngArt.Width, pngOrigin + 3, pngOrigin + 3);
        var pngBg = plate.At(100 + pngOrigin + 3, 100 + pngOrigin + 3);
        AssertTrue(pngOpaque.A == 255 && pngOpaque.R == 255 - pngBg.R && pngOpaque.G == 255 - pngBg.G && pngOpaque.B == 255 - pngBg.B,
            "PNG invert uses background inverse through alpha");
        var pngSemi = PixelAt(pngInvert, pngArt.Width, pngOrigin, pngOrigin + 3);
        AssertTrue(pngSemi.A <= 130 && pngSemi.A >= 126, "PNG semi alpha preserved in invert mode");
        Directory.Delete(Path.Combine(_root, "invert-src"), true);
    }

    private static void TestSamplingMath()
    {
        // Threshold is strictly greater than 135.
        AssertEqual(false, DynamicSampling.IsBright(135.0), "L=135 stays in the dark branch (<= 135)");
        AssertEqual(true, DynamicSampling.IsBright(135.0001), "L>135 switches to bright branch");
        AssertEqual(false, DynamicSampling.IsBright(134.9), "L=134.9 dark");
        AssertEqual(true, DynamicSampling.IsBright(240), "bright L");

        // BT.601 luma and threshold boundary with a uniform patch.
        var raw = new byte[BackgroundPlate.ByteCount];
        void Fill(byte r, byte g, byte b)
        {
            for (var p = 0; p < raw.Length; p += 4) { raw[p] = b; raw[p + 1] = g; raw[p + 2] = r; raw[p + 3] = 255; }
        }
        Fill(255, 255, 255);
        var whitePlate = DynamicSampling.BuildPlate(raw, null, 0, 0);
        AssertNear(255, whitePlate.MeanLuma, 0.001, "white mean luma");
        AssertEqual(true, DynamicSampling.IsBright(whitePlate.MeanLuma), "white plate bright");
        AssertTrue(DynamicSampling.IsBright(whitePlate.MeanLuma), "white background => bright");
        Fill(0, 0, 0);
        var blackPlate = DynamicSampling.BuildPlate(raw, null, 0, 0);
        AssertNear(0, blackPlate.MeanLuma, 0.001, "black mean luma");
        AssertEqual(false, DynamicSampling.IsBright(blackPlate.MeanLuma), "black background => dark");
        Fill(200, 100, 50);
        var colored = DynamicSampling.BuildPlate(raw, null, 0, 0);
        AssertNear(0.299 * 200 + 0.587 * 100 + 0.114 * 50, colored.MeanLuma, 0.01, "BT.601 weighted grey");

        // Coverage mask: dirty pixels are the ones touched by the reticle's silhouette.
        var art = Art(CrosshairSource.Classic);
        var covered = new bool[BackgroundPlate.PixelCount];
        // window (100,100), anchor (64,64) => reticle centre (164,164); plate (140,140) is the 48x48 square around it.
        DynamicSampling.MarkCoveredPixels(art, 100, 100, 140, 140, covered);
        var dirty = DynamicSampling.CountCovered(covered);
        AssertTrue(dirty > 150 && dirty < 2304, $"classic covers a plausible number of the 48x48 pixels: {dirty}");
        // local bar pixel (47,64) => screen (147,164) => plate offset (7,24) => index 24*48+7
        AssertTrue(covered[24 * 48 + 7], "bar body pixel marked dirty");
        // local (50,50) => screen (150,150) => plate offset (10,10) sits in the diagonal gap and is clean
        AssertTrue(!covered[10 * 48 + 10], "gap pixel is clean");
        // Plate fully far from the window is clean.
        DynamicSampling.MarkCoveredPixels(art, 500, 500, 140, 140, covered);
        AssertEqual(0, DynamicSampling.CountCovered(covered), "far plate has no dirty pixels");

        // Inpainting: a synthetic dirty 10x10 block must never keep its original colour.
        var synthetic = new byte[BackgroundPlate.ByteCount];
        var mask = new bool[BackgroundPlate.PixelCount];
        for (var y = 0; y < BackgroundPlate.Size; y++)
        for (var x = 0; x < BackgroundPlate.Size; x++)
        {
            var i = y * BackgroundPlate.Size + x;
            var p = i * 4;
            var isDirty = x is >= 15 and < 25 && y is >= 15 and < 25;
            mask[i] = isDirty;
            if (isDirty) { synthetic[p] = 0; synthetic[p + 1] = 255; synthetic[p + 2] = 0; }
            else { synthetic[p] = 255; synthetic[p + 1] = 0; synthetic[p + 2] = 0; }
            synthetic[p + 3] = 255;
        }
        var inpainted = DynamicSampling.BuildPlate(synthetic, mask, 100, 200);
        AssertTrue(inpainted.IsValid, "partial plate valid");
        AssertEqual(48 * 48 - 100, inpainted.CleanPixelCount, "2304-100 clean pixels");
        AssertEqual(100, inpainted.Left, "plate left");
        AssertEqual(200, inpainted.Top, "plate top");
        AssertNear(0.114 * 255, inpainted.MeanLuma, 0.02, "mean luma uses clean pixels only (blue)");
        for (var y = 0; y < BackgroundPlate.Size; y++)
        for (var x = 0; x < BackgroundPlate.Size; x++)
        {
            var p = (y * BackgroundPlate.Size + x) * 4;
            AssertEqual((byte)255, inpainted.Bgra[p], $"inpaint B at {x},{y}");
            AssertEqual((byte)0, inpainted.Bgra[p + 1], $"inpaint G at {x},{y}");
            AssertEqual((byte)0, inpainted.Bgra[p + 2], $"inpaint R at {x},{y}");
        }
        // At() clamps outside coordinates instead of throwing.
        var far = inpainted.At(99999, -99999);
        AssertTrue(far.R == 0 && far.G == 0 && far.B == 255, "At clamps to plate edge");
        // A fully covered mask is invalid; the worker falls back to a nearby clean patch.
        for (var i = 0; i < mask.Length; i++) mask[i] = true;
        var invalid = DynamicSampling.BuildPlate(synthetic, mask, 0, 0);
        AssertEqual(false, invalid.IsValid, "fully covered plate is invalid");

        // ClampPlateOrigin keeps 48x48 inside monitor bounds.
        AssertEqual(0, DynamicSampling.ClampPlateOrigin(10, 0, 1920), "clamp left");
        AssertEqual(1920 - 48, DynamicSampling.ClampPlateOrigin(1919, 0, 1920), "clamp right");
        AssertEqual(960 - 24, DynamicSampling.ClampPlateOrigin(960, 0, 1920), "centre clamp");
        AssertEqual(-24, DynamicSampling.ClampPlateOrigin(0, -100, 300), "negative monitor origin keeps square inside bounds");
    }

    // ------------------------------------------------------------------ non-GPU logic

    private static void TestAdsStateMachine()
    {
        var ads = new AdsStateMachine();
        ads.SetMode(AdsMode.Disabled, false);
        AssertEqual(false, ads.Sample(true), "disabled never changes");
        AssertEqual(false, ads.Hidden, "disabled hidden false");
        AssertEqual(false, ads.Sample(false), "disabled release no change");

        ads.SetMode(AdsMode.Hold, false);
        AssertEqual(true, ads.Sample(true), "hold press hides");
        AssertEqual(true, ads.Hidden, "hold hidden while held");
        AssertEqual(false, ads.Sample(true), "hold repeated down no change");
        AssertEqual(true, ads.Sample(false), "hold release changes state back to visible");
        AssertEqual(false, ads.Hidden, "hold visible after release");

        ads.SetMode(AdsMode.Toggle, false);
        AssertEqual(true, ads.Sample(true), "toggle first press hides");
        AssertEqual(false, ads.Sample(true), "toggle held no repeated flip");
        AssertEqual(false, ads.Sample(false), "toggle release does not show");
        AssertEqual(true, ads.Hidden, "toggle remains hidden after release");
        AssertEqual(true, ads.Sample(true), "toggle second press shows");
        AssertEqual(false, ads.Hidden, "toggle visible");
        AssertEqual(false, ads.Sample(false), "toggle second release no change");
        AssertEqual(true, ads.Sample(true), "toggle third press hides again");
        AssertEqual(true, ads.Hidden, "hidden again");

        // Switching modes resets transient hiding; a button already down must not become a new press.
        ads.SetMode(AdsMode.Toggle, true);
        AssertEqual(false, ads.Hidden, "mode switch clears hidden state");
        AssertEqual(false, ads.Sample(true), "held button at mode switch is not a new press");
        AssertEqual(false, ads.Sample(false), "release after mode switch");
        AssertEqual(true, ads.Sample(true), "next fresh press toggles");
        ads.SetMode(AdsMode.Hold, true);
        AssertEqual(false, ads.Hidden, "SetMode alone resets hidden");
        AssertEqual(true, ads.Sample(true), "engine-style immediate Sample on Hold applies while held");
        AssertEqual(true, ads.Hidden, "hold mode hides while held");
        ads.SetMode(AdsMode.Disabled, true);
        ads.Sample(true);
        AssertEqual(false, ads.Hidden, "disabled clears hold");
    }

    private static void TestHotkeyFormatting()
    {
        AssertEqual("Home", HotkeyFormatter.Format(new HotkeyConfig { Key = 0x24 }), "Home label");
        AssertEqual("PageDown", HotkeyFormatter.Format(new HotkeyConfig { Key = 0x22 }), "PageDown label");
        AssertEqual("未设置", HotkeyFormatter.Format(new HotkeyConfig()), "empty hotkey label");
        var combo = new HotkeyConfig { Key = 0x50, Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift };
        AssertEqual("Ctrl+Alt+Shift+P", HotkeyFormatter.Format(combo), "modifier combination label");
        AssertEqual("F12", HotkeyFormatter.KeyName(0x7B), "F12 name");
        AssertEqual("Num5", HotkeyFormatter.KeyName(0x65), "numpad 5 name");
        AssertEqual("Enter", HotkeyFormatter.KeyName(0x0D), "Enter name");
        var copy = combo.Clone();
        AssertTrue(copy.SameCombination(combo), "SameCombination true for identical combo");
        copy.Key = 0x51;
        AssertTrue(!copy.SameCombination(combo), "SameCombination false for different key");
        AssertTrue(new HotkeyConfig { Key = 0 }.IsEnabled == false, "key 0 is disabled");
    }

    private static void TestDisplayInfo()
    {
        AssertTrue(DisplayInfo.TryGetPrimary(out var monitor), "primary monitor info available");
        Console.WriteLine($"       primary: {monitor.Left},{monitor.Top} {monitor.Width}x{monitor.Height}, DPI {monitor.DpiX}x{monitor.DpiY}, centre ({monitor.CenterX},{monitor.CenterY})");
        AssertTrue(monitor.Width >= 640 && monitor.Height >= 480, "monitor bounds plausible");
        AssertTrue(monitor.DpiX >= 96 && monitor.DpiY >= 96, "DPI >= 96");
        var sys = NativeMethods.GetDpiForSystem();
        Console.WriteLine($"       GetDpiForSystem = {sys}");
    }

    // ------------------------------------------------------------------ preview images

    private static void GeneratePreviews()
    {
        try
        {
            foreach (var (source, color, name) in new[]
                     {
                         (CrosshairSource.Classic, ColorUtil.Cyan, "classic_cyan"),
                         (CrosshairSource.Ring, ColorUtil.Cyan, "ring_cyan"),
                         (CrosshairSource.Chevron, ColorUtil.Yellow, "chevron_yellow")
                     })
            {
                var art = Art(source, 100);
                var pixels = ArtworkRenderer.ComposeOriginal(art, color);
                SavePbgraPng(pixels, art.Width, art.Height, Path.Combine(_previewDir, name + "_100.png"));
            }
            BuildContactSheet();
            Console.WriteLine("Previews written to " + _previewDir);
        }
        catch (Exception ex)
        {
            Console.WriteLine("Preview generation warning: " + ex.Message);
        }
    }

    private static void SavePbgraPng(byte[] pbgra, int width, int height, string path)
    {
        using var bitmap = new GdiBitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        var data = bitmap.LockBits(new GdiRectangle(0, 0, width, height), ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        try
        {
            for (var y = 0; y < height; y++)
                Marshal.Copy(pbgra, y * width * 4, data.Scan0 + y * data.Stride, width * 4);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
        bitmap.Save(path, ImageFormat.Png);
    }

    private static void BuildContactSheet()
    {
        const int width = 1040, height = 420;
        using var sheet = new GdiBitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(sheet);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        using (var bg = new LinearGradientBrush(new PointF(0, 0), new PointF(width, height), Color.FromArgb(16, 26, 39), Color.FromArgb(6, 12, 20)))
            g.FillRectangle(bg, 0, 0, width, height);

        using var titleFont = new Font("Microsoft YaHei UI", 20, FontStyle.Bold, GraphicsUnit.Pixel);
        using var subFont = new Font("Microsoft YaHei UI", 12, FontStyle.Regular, GraphicsUnit.Pixel);
        using var labelFont = new Font("Microsoft YaHei UI", 14, FontStyle.Bold, GraphicsUnit.Pixel);
        using var smallFont = new Font("Consolas", 11, FontStyle.Regular, GraphicsUnit.Pixel);
        using var titleBrush = new SolidBrush(Color.FromArgb(238, 248, 255));
        using var mutedBrush = new SolidBrush(Color.FromArgb(142, 164, 186));
        using var accentBrush = new SolidBrush(Color.FromArgb(32, 214, 239));

        g.DrawString("CROSSHAIR OVERLAY", titleFont, titleBrush, 34, 24);
        g.DrawString("内置矢量准心 · 100% 基准规格 ×4 放大预览 · 1px 外描边", subFont, mutedBrush, 36, 56);
        g.FillRectangle(accentBrush, 36, 82, 50, 3);

        var columns = new[]
        {
            (CrosshairSource.Classic, ColorUtil.Cyan, "01  经典带点十字", "COD / BF6 · 荧光青 #00FFFF", "canvas 128x128 · centre (64,64) · gap 6 · arm 14 · dot Ø2"),
            (CrosshairSource.Ring, ColorUtil.Cyan, "02  圆环中心点", "冲锋 / 霰弹 · 荧光青 #00FFFF", "canvas 128x128 · centre (64,64) · ring Ø36 · dot Ø4"),
            (CrosshairSource.Chevron, ColorUtil.Yellow, "03  战术人字翼", "Squad / RON · 亮黄 #FFE600", "canvas 128x128 · centre (64,64) · tip at y=64 · arm 7")
        };

        for (var i = 0; i < columns.Length; i++)
        {
            var col = columns[i];
            var x = 34 + i * 330;
            var card = new RectangleF(x, 104, 312, 292);
            using var path = RoundedRect(card, 16);
            using var cardBrush = new SolidBrush(Color.FromArgb(255, 15, 27, 40));
            using var cardPen = new Pen(Color.FromArgb(255, 36, 58, 79), 1f);
            g.FillPath(cardBrush, path);
            g.DrawPath(cardPen, path);

            // Subtle preview stage gradient + tiny grid dots.
            var stage = new RectangleF(x + 18, 122, 276, 160);
            using (var stagePath = RoundedRect(stage, 12))
            using (var stageBrush = new LinearGradientBrush(new PointF(stage.Left, stage.Top), new PointF(stage.Right, stage.Bottom),
                       Color.FromArgb(255, 19, 38, 54), Color.FromArgb(255, 8, 17, 27)))
            {
                g.FillPath(stageBrush, stagePath);
            }

            var art = Art(col.Item1, 100);
            var pixels = ArtworkRenderer.ComposeOriginal(art, col.Item2);
            var framePath = Path.Combine(_previewDir, "contact_" + i + ".png");
            SavePbgraPng(pixels, art.Width, art.Height, framePath);
            using var frame = new GdiBitmap(framePath);
            // Centre the reticle's actual centre, not the safety border's centre.
            const int zoom = 4;
            var drawW = art.Width * zoom;
            var drawH = art.Height * zoom;
            var centreX = stage.Left + stage.Width / 2f;
            var centreY = stage.Top + stage.Height / 2f;
            var drawRect = new RectangleF(centreX - art.AnchorX * zoom, centreY - art.AnchorY * zoom, drawW, drawH);
            using (var attributes = new ImageAttributes())
            {
                attributes.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(frame, Rectangle.Round(drawRect), 0, 0, frame.Width, frame.Height, GraphicsUnit.Pixel, attributes);
            }
            // Centre reference lines (very faint) show the exact physical centre.
            using var guidePen = new Pen(Color.FromArgb(48, 130, 176, 205), 1f) { DashStyle = DashStyle.Dot };
            g.DrawLine(guidePen, centreX, stage.Top + 10, centreX, stage.Bottom - 10);
            g.DrawLine(guidePen, stage.Left + 10, centreY, stage.Right - 10, centreY);

            g.DrawString(col.Item3, labelFont, titleBrush, x + 20, 295);
            g.DrawString(col.Item4, subFont, accentBrush, x + 20, 321);
            g.DrawString(col.Item5, smallFont, mutedBrush, x + 20, 352);
        }
        g.DrawString("左滑 / 错位像素已按整数像素对齐  ·  动态配色（原色 / 逐像素反色 / 智能亮度）由实时采样驱动", subFont, mutedBrush, 36, 404);
        sheet.Save(Path.Combine(_previewDir, "presets_contact_sheet.png"), ImageFormat.Png);
    }

    private static GraphicsPath RoundedRect(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        var d = radius * 2;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private sealed class TempDir : IDisposable
    {
        public string Path { get; }
        public TempDir(string root, string label)
        {
            Path = System.IO.Path.Combine(root, label + "-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(Path);
        }
        public void Dispose()
        {
            try { Directory.Delete(Path, true); } catch { /* best effort */ }
        }
    }
}
