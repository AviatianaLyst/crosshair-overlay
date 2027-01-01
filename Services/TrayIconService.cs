// SPDX-License-Identifier: LicenseRef-MITNC-1.1
// Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Threading;
using CrosshairOverlay.Models;
using Forms = System.Windows.Forms;
using ColorMode = CrosshairOverlay.Models.ColorMode;
using MediaColor = System.Windows.Media.Color;

namespace CrosshairOverlay.Services;

/// <summary>
/// System tray icon and native popup menu. The menu is rebuilt after engine changes so check
/// marks, preset names, ADS mode and colour mode always reflect the live configuration.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private readonly OverlayEngine _engine;
    private readonly Forms.NotifyIcon _notifyIcon = new();
    private readonly List<Image> _ownedImages = new();
    private readonly Icon _icon;
    private readonly Font _menuFont;
    private readonly Dispatcher _dispatcher;
    private Forms.ContextMenuStrip? _menu;
    private bool _pendingRebuild;
    private bool _disposed;

    public event Action? ShowSettingsRequested;
    public event Action? ExitRequested;

    public TrayIconService(OverlayEngine engine)
    {
        StartupTrace.Write("Tray ctor begin");
        _engine = engine;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _icon = CreateTrayIcon();
        StartupTrace.Write("Tray ctor: icon created");
        try
        {
            _menuFont = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        }
        catch
        {
            _menuFont = (Font)(SystemFonts.MenuFont ?? SystemFonts.DefaultFont).Clone();
        }

        _notifyIcon.Icon = _icon;
        _notifyIcon.Text = "Crosshair Overlay · 双击打开设置";
        _notifyIcon.DoubleClick += (_, _) => ShowSettingsRequested?.Invoke();
        StartupTrace.Write("Tray ctor done");
    }

    public void Initialize()
    {
        StartupTrace.Write("Tray Initialize: RebuildMenuNow");
        RebuildMenuNow();
        StartupTrace.Write("Tray Initialize: menu built; setting Visible");
        _notifyIcon.Visible = true;
        StartupTrace.Write("Tray Initialize: Visible set");
    }

    /// <summary>Call after engine state changes. Rebuilding is deferred while a menu is open.</summary>
    public void RefreshMenu()
    {
        if (_disposed)
            return;
        if (_menu != null && _menu.Visible)
        {
            _pendingRebuild = true;
            return;
        }
        RebuildMenuNow();
    }

    public void ShowMessage(string message, bool warning = false)
    {
        if (_disposed)
            return;
        try
        {
            var text = message.Length > 240 ? message[..240] : message;
            _notifyIcon.ShowBalloonTip(
                3500, "Crosshair Overlay", text,
                warning ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);
        }
        catch
        {
            // Balloons can be disabled by policy; never let a notification break the app.
        }
    }

    private void RebuildMenuNow()
    {
        StartupTrace.Write("RebuildMenuNow begin");
        if (_disposed)
            return;
        _pendingRebuild = false;
        ReleaseOwnedImages();

        var menu = new Forms.ContextMenuStrip
        {
            Font = _menuFont,
            ShowCheckMargin = true,
            ShowImageMargin = true,
            ImageScalingSize = new Size(16, 16),
            RenderMode = Forms.ToolStripRenderMode.System
        };

        var visibleItem = MakeItem(_engine.Config.Visible ? "显示准心" : "显示准心（当前隐藏）", (_, _) => _engine.ToggleVisible());
        visibleItem.Checked = _engine.Config.Visible;
        menu.Items.Add(visibleItem);
        menu.Items.Add(new Forms.ToolStripSeparator());

        // Quick preset switcher.
        var presetsMenu = new Forms.ToolStripMenuItem("快速切换预设");
        foreach (var preset in _engine.Config.Presets)
        {
            var id = preset.Id;
            var item = MakeItem(preset.Name, (_, _) => _engine.SelectPreset(id));
            item.Checked = id == _engine.Config.SelectedPresetId;
            presetsMenu.DropDownItems.Add(item);
        }
        presetsMenu.DropDownItems.Add(new Forms.ToolStripSeparator());
        presetsMenu.DropDownItems.Add(MakeItem("管理与新建预设…", (_, _) => ShowSettingsRequested?.Invoke()));
        menu.Items.Add(presetsMenu);

        // Quick colour switcher.
        var colorsMenu = new Forms.ToolStripMenuItem("快速切换准心颜色");
        var currentPreset = _engine.CurrentPreset;
        if (currentPreset.IsPng)
        {
            var hint = MakeItem("当前为 PNG 预设，保留原始颜色", null);
            hint.Enabled = false;
            colorsMenu.DropDownItems.Add(hint);
        }
        else
        {
            var currentColor = ColorUtil.ParseHex(currentPreset.PrimaryColor, ColorUtil.Cyan);
            for (var i = 0; i < ColorUtil.QuickColors.Length; i++)
            {
                var color = ColorUtil.QuickColors[i];
                var label = $"{ColorUtil.QuickColorNames[i]}  {ColorUtil.ToHex(color)}";
                var item = MakeItem(label, (_, _) => _engine.SetPresetColor(color), CreateSwatch(color));
                item.Checked = color.R == currentColor.R && color.G == currentColor.G && color.B == currentColor.B;
                colorsMenu.DropDownItems.Add(item);
            }
            if (!ColorUtil.IsQuickColor(currentColor, out _))
            {
                var custom = MakeItem($"当前自定义色  {currentPreset.PrimaryColor}", null, CreateSwatch(currentColor));
                custom.Enabled = false;
                colorsMenu.DropDownItems.Add(new Forms.ToolStripSeparator());
                colorsMenu.DropDownItems.Add(custom);
            }
        }
        menu.Items.Add(colorsMenu);

        menu.Items.Add(new Forms.ToolStripSeparator());

        var captureItem = MakeItem("防截屏与录屏隐藏", (_, _) =>
        {
            var want = !_engine.Config.CaptureProtection;
            _engine.SetCaptureProtection(want);
        });
        captureItem.Checked = _engine.Config.CaptureProtection;
        captureItem.ToolTipText = "SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)，仅作用于准心窗口";
        menu.Items.Add(captureItem);

        // Right-button ADS hiding mode.
        var adsMenu = new Forms.ToolStripMenuItem("右键开镜隐藏");
        AddModeItem(adsMenu, "禁用", AdsMode.Disabled, currentPreset.AdsMode);
        AddModeItem(adsMenu, "按住右键隐藏", AdsMode.Hold, currentPreset.AdsMode);
        AddModeItem(adsMenu, "点击右键切换", AdsMode.Toggle, currentPreset.AdsMode);
        menu.Items.Add(adsMenu);

        // Background-aware colour visibility mode.
        var colorModeMenu = new Forms.ToolStripMenuItem("颜色可见性");
        AddColorModeItem(colorModeMenu, "原色", ColorMode.Original, _engine.Config.ColorMode);
        AddColorModeItem(colorModeMenu, "逐像素反色", ColorMode.Invert, _engine.Config.ColorMode);
        AddColorModeItem(colorModeMenu, "智能亮度黑白切换", ColorMode.Smart, _engine.Config.ColorMode);
        menu.Items.Add(colorModeMenu);

        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(MakeItem("打开设置面板", (_, _) => ShowSettingsRequested?.Invoke()));
        var exitItem = MakeItem("退出程序", (_, _) => ExitRequested?.Invoke());
        menu.Items.Add(exitItem);

        menu.Closed += (_, _) =>
        {
            if (!_pendingRebuild || _disposed)
                return;
            _pendingRebuild = false;
            _dispatcher.BeginInvoke(new Action(RebuildMenuNow));
        };

        var old = _menu;
        StartupTrace.Write("RebuildMenuNow: assigning menu");
        _menu = menu;
        _notifyIcon.ContextMenuStrip = menu;
        StartupTrace.Write("RebuildMenuNow: menu assigned");
        old?.Dispose();
        StartupTrace.Write("RebuildMenuNow done");
    }

    private void AddModeItem(Forms.ToolStripMenuItem parent, string text, AdsMode mode, AdsMode current)
    {
        var item = MakeItem(text, (_, _) => _engine.SetAdsMode(mode));
        item.Checked = current == mode;
        parent.DropDownItems.Add(item);
    }

    private void AddColorModeItem(Forms.ToolStripMenuItem parent, string text, ColorMode mode, ColorMode current)
    {
        var item = MakeItem(text, (_, _) => _engine.SetColorMode(mode));
        item.Checked = current == mode;
        parent.DropDownItems.Add(item);
    }

    private Forms.ToolStripMenuItem MakeItem(string text, EventHandler? click, Image? image = null)
    {
        var item = new Forms.ToolStripMenuItem(text);
        if (click != null)
            item.Click += click;
        if (image != null)
            item.Image = image;
        return item;
    }

    private Image CreateSwatch(MediaColor color)
    {
        var bitmap = new Bitmap(16, 16, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            using var fill = new SolidBrush(Color.FromArgb(color.R, color.G, color.B));
            using var pen = new Pen(Color.FromArgb(120, 138, 156), 1.2f);
            g.FillEllipse(fill, 1.5f, 1.5f, 13f, 13f);
            g.DrawEllipse(pen, 1.5f, 1.5f, 13f, 13f);
        }
        _ownedImages.Add(bitmap);
        return bitmap;
    }

    private void ReleaseOwnedImages()
    {
        foreach (var image in _ownedImages)
            image.Dispose();
        _ownedImages.Clear();
    }

    private static Icon CreateTrayIcon()
    {
        using var bitmap = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);

            using var badge = new SolidBrush(Color.FromArgb(255, 12, 22, 34));
            g.FillEllipse(badge, 1, 1, 30, 30);
            using var ring = new Pen(Color.FromArgb(255, 0, 225, 255), 2.2f);
            g.DrawEllipse(ring, 2.4f, 2.4f, 27.2f, 27.2f);

            using var white = new SolidBrush(Color.FromArgb(255, 244, 251, 255));
            // Four arms with a centre gap + crisp focal dot.
            g.FillRectangle(white, 15, 7, 2, 6);
            g.FillRectangle(white, 15, 19, 2, 6);
            g.FillRectangle(white, 7, 15, 6, 2);
            g.FillRectangle(white, 19, 15, 6, 2);
            using var dot = new SolidBrush(Color.FromArgb(255, 0, 229, 255));
            g.FillRectangle(dot, 14, 14, 4, 4);
            using var dotOutline = new Pen(Color.FromArgb(255, 6, 14, 24), 1f);
            g.DrawRectangle(dotOutline, 13.5f, 13.5f, 5f, 5f);
        }

        var handle = bitmap.GetHicon();
        try
        {
            using var temporary = Icon.FromHandle(handle);
            return (Icon)temporary.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(handle);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        try
        {
            _notifyIcon.Visible = false;
            _notifyIcon.ContextMenuStrip = null;
            _notifyIcon.Dispose();
        }
        catch
        {
            // ignored
        }
        _menu?.Dispose();
        _menu = null;
        ReleaseOwnedImages();
        _icon.Dispose();
        _menuFont.Dispose();
    }
}
