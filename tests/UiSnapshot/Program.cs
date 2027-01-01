// SPDX-License-Identifier: LicenseRef-MITNC-1.1
// Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CrosshairOverlay.Models;
using CrosshairOverlay.Services;
using CrosshairOverlay.Windows;
using ColorMode = CrosshairOverlay.Models.ColorMode;
using Size = System.Windows.Size;
using GdiBitmap = System.Drawing.Bitmap;
using GdiBrush = System.Drawing.SolidBrush;
using GdiColor = System.Drawing.Color;
using GdiGraphics = System.Drawing.Graphics;
using GdiMatrix = System.Drawing.Drawing2D.Matrix;
using GdiPixelFormat = System.Drawing.Imaging.PixelFormat;
using GdiImageFormat = System.Drawing.Imaging.ImageFormat;

namespace CrosshairOverlay.UiSnapshot;

/// <summary>
/// Renders the settings window's visual tree offscreen (no HWND is ever shown) so the real XAML
/// styles, templates, checkerboard preview and responsive layout can be inspected on CI or by a developer.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var outDir = args.Length > 0
            ? Path.GetFullPath(args[0])
            : Path.Combine(Path.GetTempPath(), "crosshair-ui-snapshot");
        Directory.CreateDirectory(outDir);
        var root = Path.Combine(outDir, "_snapshot-work");
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
        Directory.CreateDirectory(root);

        var app = new App();
        app.InitializeComponent();

        RenderCase(Path.Combine(outDir, "settings_default.png"), root, "default", config => { });
        RenderCase(Path.Combine(outDir, "settings_chevron_smart.png"), root, "chevron", config =>
        {
            config.SelectedPresetId = "builtin-chevron";
            config.ColorMode = ColorMode.Smart;
            config.CaptureProtection = true;
            var p = config.Presets.First(x => x.Id == "builtin-chevron");
            p.ScalePercent = 150;
            p.OffsetX = 24;
            p.OffsetY = -12;
            p.OpacityPercent = 85;
        });
        RenderCase(Path.Combine(outDir, "settings_png_custom.png"), root, "png", (config, store) =>
        {
            var pngPath = Path.Combine(root, "imported-reticle.png");
            CreateImportedSamplePng(pngPath);
            var imported = store.ImportPng(pngPath);
            if (!imported.Success)
                throw new InvalidOperationException(imported.Error);
            config.Presets.Add(new PresetConfig
            {
                Id = "custom-ui-png",
                Name = "导入样例 · 战术圆环",
                Source = CrosshairSource.Png,
                ImagePath = imported.RelativePath!,
                PrimaryColor = "#00FFFF",
                ScalePercent = 200,
                OpacityPercent = 100,
                OffsetX = -10,
                OffsetY = 6,
                AdsMode = AdsMode.Toggle
            });
            config.SelectedPresetId = "custom-ui-png";
            config.ColorMode = ColorMode.Invert;
        });

        Console.WriteLine("UI snapshots written to " + outDir);
        return 0;
    }

    private static void RenderCase(string outputPath, string root, string label, Action<AppConfig> configure)
    {
        RenderCase(outputPath, root, label, (config, _) => configure(config));
    }

    private static void RenderCase(string outputPath, string root, string label, Action<AppConfig, ConfigService> configure)
    {
        var dir = Path.Combine(root, label);
        Directory.CreateDirectory(dir);
        var store = new ConfigService(dir);
        var config = AppConfig.CreateDefault();
        configure(config, store);
        var warnings = store.Normalize(config);
        if (warnings.Count > 0)
            Console.WriteLine($"[{label}] normalize warnings: {string.Join(" | ", warnings)}");

        var engine = new OverlayEngine(config, store, Dispatcher.CurrentDispatcher);
        var window = new SettingsWindow(engine);
        var width = (int)Math.Round(window.Width);
        var height = (int)Math.Round(window.Height);
        if (!(window.Content is FrameworkElement content))
            throw new InvalidOperationException("SettingsWindow.Content is not a FrameworkElement");
        window.Content = null;

        // A fresh visual parent lets us measure/arrange/render the exact content without an HWND.
        var host = new System.Windows.Controls.Grid
        {
            Width = width,
            Height = height,
            Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(7, 12, 18))
        };
        host.Children.Add(content);
        host.Measure(new Size(width, height));
        host.Arrange(new Rect(0, 0, width, height));
        host.UpdateLayout();
        content.UpdateLayout();

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(host);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(outputPath))
            encoder.Save(stream);
        Console.WriteLine($"  {label}: {width}x{height} -> {outputPath}");

        host.Children.Remove(content);
        engine.Dispose();
    }

    private static void CreateImportedSamplePng(string path)
    {
        const int size = 96;
        using var bitmap = new GdiBitmap(size, size, GdiPixelFormat.Format32bppArgb);
        using (var g = GdiGraphics.FromImage(bitmap))
        {
            g.Clear(GdiColor.Transparent);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            var cx = size / 2f;
            var cy = size / 2f;
            using var cyan = new GdiBrush(GdiColor.FromArgb(255, 0, 255, 255));
            using var orange = new GdiBrush(GdiColor.FromArgb(255, 255, 120, 40));
            g.FillEllipse(cyan, cx - 36, cy - 36, 72, 72);
            using var hole = new GdiBrush(GdiColor.FromArgb(255, 10, 20, 34));
            g.FillEllipse(hole, cx - 28, cy - 28, 56, 56);
            for (var i = 0; i < 4; i++)
            {
                g.Transform = new GdiMatrix();
                g.TranslateTransform(cx, cy);
                g.RotateTransform(i * 90);
                g.FillRectangle(cyan, 6, -4, 34, 8);
                g.FillEllipse(orange, 39, -6, 12, 12);
                g.ResetTransform();
            }
            g.FillEllipse(cyan, cx - 5, cy - 5, 10, 10);
        }
        bitmap.Save(path, GdiImageFormat.Png);
    }
}
