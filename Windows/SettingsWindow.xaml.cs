// SPDX-License-Identifier: LicenseRef-MITNC-1.1
// Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CrosshairOverlay.Models;
using CrosshairOverlay.Services;
using Forms = System.Windows.Forms;
using MediaColor = System.Windows.Media.Color;

namespace CrosshairOverlay.Windows;

public partial class SettingsWindow : Window
{
    private readonly OverlayEngine _engine;
    private readonly Brush _accentBrush;
    private readonly Brush _swatchIdleBrush;
    private readonly Brush _successBrush;
    private readonly Brush _dangerBrush;
    private readonly Brush _warnBrush;
    private readonly Brush _mutedBrush;

    // True while we push engine state into controls, so control events do not bounce back.
    private bool _updatingUi = true;
    private bool _allowClose;
    private bool _closed;

    private bool _hotkeyDirty;
    private HotkeyConfig _pendingToggleHotkey = new();
    private HotkeyConfig _pendingCycleHotkey = new();

    public event Action? ExitRequested;

    public SettingsWindow(OverlayEngine engine)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        InitializeComponent();

        _accentBrush = (Brush)FindResource("AccentBrush");
        _successBrush = (Brush)FindResource("SuccessBrush");
        _dangerBrush = (Brush)FindResource("DangerBrush");
        _warnBrush = (Brush)FindResource("WarnBrush");
        _mutedBrush = (Brush)FindResource("TextMutedBrush");
        _swatchIdleBrush = Freeze(new SolidColorBrush(MediaColor.FromRgb(0x3A, 0x50, 0x68)));

        FitToWorkArea();
        CreateTilePreviews();
        _engine.StateChanged += Engine_StateChanged;
        _updatingUi = false;
        RefreshFromEngine();
    }

    private static Brush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    private void FitToWorkArea()
    {
        var work = SystemParameters.WorkArea;
        Width = Math.Min(Width, Math.Max(720, work.Width - 24));
        Height = Math.Min(Height, Math.Max(540, work.Height - 24));
    }

    private void CreateTilePreviews()
    {
        ClassicTileImage.Source = CreateTilePreview(CrosshairSource.Classic, ColorUtil.Cyan);
        RingTileImage.Source = CreateTilePreview(CrosshairSource.Ring, ColorUtil.Cyan);
        ChevronTileImage.Source = CreateTilePreview(CrosshairSource.Chevron, ColorUtil.Yellow);
    }

    private static BitmapSource CreateTilePreview(CrosshairSource source, MediaColor primary)
    {
        // Render near the 128px even canvas height so the reticle fills the tile after WPF
        // downscales the whole canvas to the 48px image box.
        var art = ArtworkRenderer.Create(source, null, 300);
        var pixels = ArtworkRenderer.ComposeOriginal(art, primary);
        var sourceBitmap = BitmapSource.Create(
            art.Width, art.Height, 96, 96, PixelFormats.Pbgra32, null, pixels, art.Width * 4);
        sourceBitmap.Freeze();
        return sourceBitmap;
    }

    private void Engine_StateChanged()
    {
        if (!_closed)
            RefreshFromEngine();
    }

    // ------------------------------------------------------------------ window chrome / lifetime

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _engine.StateChanged -= Engine_StateChanged;
        base.OnClosed(e);
    }

    /// <summary>Called by AppController only when the whole application is exiting.</summary>
    public void AllowCloseForExit()
    {
        _allowClose = true;
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch (InvalidOperationException) { /* released too quickly */ }
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void HideButton_Click(object sender, RoutedEventArgs e) => Close();

    private void ExitButton_Click(object sender, RoutedEventArgs e) => ExitRequested?.Invoke();

    // ------------------------------------------------------------------ state -> controls

    private void RefreshFromEngine()
    {
        if (_updatingUi || _closed || _engine == null)
            return;
        _updatingUi = true;
        try
        {
            var config = _engine.Config;
            var preset = _engine.CurrentPreset;
            var presets = config.Presets.ToList();

            PresetCombo.ItemsSource = presets;
            PresetCombo.SelectedItem = presets.FirstOrDefault(p => p.Id == config.SelectedPresetId);
            PresetCombo.ToolTip = preset.Name;
            DeletePresetButton.IsEnabled = !preset.IsBuiltIn;
            NewPresetButton.IsEnabled = presets.Count < 40;

            ClassicTile.IsChecked = preset.Source == CrosshairSource.Classic;
            RingTile.IsChecked = preset.Source == CrosshairSource.Ring;
            ChevronTile.IsChecked = preset.Source == CrosshairSource.Chevron;

            var primary = ColorUtil.ParseHex(preset.PrimaryColor, ColorUtil.Cyan);
            ColorControlsPanel.IsEnabled = !preset.IsPng;
            CustomColorDot.Fill = Freeze(new SolidColorBrush(primary));
            UpdateSwatchSelection(primary, preset.IsPng);
            ColorHintText.Text = preset.IsPng
                ? "PNG 保留原始颜色；主色按钮仅作用于内置矢量准心。"
                : "内置矢量强制 1px 外描边：亮色配黑边，纯黑自动配白边。";

            OffsetXBox.Text = FormatOffset(preset.OffsetX);
            OffsetYBox.Text = FormatOffset(preset.OffsetY);

            ScaleSlider.Value = preset.ScalePercent;
            OpacitySlider.Value = preset.OpacityPercent;
            ScaleValueText.Text = $"{preset.ScalePercent:0}%";
            OpacityValueText.Text = $"{preset.OpacityPercent:0}%";

            AdsDisabledRadio.IsChecked = preset.AdsMode == AdsMode.Disabled;
            AdsHoldRadio.IsChecked = preset.AdsMode == AdsMode.Hold;
            AdsToggleRadio.IsChecked = preset.AdsMode == AdsMode.Toggle;

            ModeOriginalRadio.IsChecked = config.ColorMode == ColorMode.Original;
            ModeInvertRadio.IsChecked = config.ColorMode == ColorMode.Invert;
            ModeSmartRadio.IsChecked = config.ColorMode == ColorMode.Smart;

            var supported = OverlayEngine.IsCaptureProtectionSupported;
            CaptureProtectionToggle.IsEnabled = supported;
            CaptureProtectionToggle.IsChecked = config.CaptureProtection;
            if (!supported)
            {
                SetText(CaptureStateText, "需要 Windows 10 2004+", _warnBrush);
            }
            else if (!config.CaptureProtection)
            {
                SetText(CaptureStateText, "未开启", _mutedBrush);
            }
            else if (_engine.CaptureProtectionEffective)
            {
                SetText(CaptureStateText, "已开启 · 生效中", _successBrush);
            }
            else
            {
                SetText(CaptureStateText, "已开启 · 准心显示后生效", _warnBrush);
            }

            // Checkerboard preview: real pixels rendered by the same pipeline as the overlay.
            PreviewImage.Source = _engine.CreatePreviewBitmap();
            PreviewImage.Opacity = preset.OpacityPercent / 100.0;
            var size = _engine.CurrentArtworkSize;
            PreviewInfoText.Text = size.Width > 0
                ? $"{size.Width}×{size.Height} px · 缩放 {preset.ScalePercent:0}%"
                : "—";

            if (!config.Visible)
            {
                SetText(RunStatusText, "准心已隐藏", _mutedBrush);
                RunStatusDot.Fill = _mutedBrush;
            }
            else if (_engine.IsRightButtonHidden)
            {
                SetText(RunStatusText, "右键开镜隐藏中", _warnBrush);
                RunStatusDot.Fill = _warnBrush;
            }
            else
            {
                SetText(RunStatusText, "准心运行中", _successBrush);
                RunStatusDot.Fill = _successBrush;
            }

            if (!_hotkeyDirty)
                UpdateHotkeyControlsFromEngine();

            if (!string.IsNullOrEmpty(_engine.LastSaveError))
                SetFooter("配置保存失败：" + _engine.LastSaveError, _dangerBrush);
            else if (!string.IsNullOrEmpty(_engine.LastArtworkError))
                SetFooter("图形加载异常：" + _engine.LastArtworkError, _warnBrush);
            else
                SetFooter("配置自动保存已开启 · 所有修改写入程序同目录 config.json", _mutedBrush);
        }
        finally
        {
            _updatingUi = false;
        }
    }

    private static void SetText(TextBlock block, string text, Brush foreground)
    {
        block.Text = text;
        block.Foreground = foreground;
    }

    private void SetFooter(string text, Brush foreground)
    {
        FooterStatusText.Text = text;
        FooterStatusText.Foreground = foreground;
        FooterStatusText.ToolTip = text;
    }

    private void UpdateSwatchSelection(MediaColor color, bool isPng)
    {
        var pairs = new (Button Button, MediaColor Color)[]
        {
            (CyanSwatch, ColorUtil.Cyan),
            (BlackSwatch, ColorUtil.Black),
            (WhiteSwatch, ColorUtil.White),
            (YellowSwatch, ColorUtil.Yellow)
        };
        foreach (var (button, swatchColor) in pairs)
        {
            var selected = !isPng && swatchColor.R == color.R && swatchColor.G == color.G && swatchColor.B == color.B;
            button.BorderBrush = selected ? _accentBrush : _swatchIdleBrush;
            button.BorderThickness = new Thickness(selected ? 2 : 1);
        }
    }

    // ------------------------------------------------------------------ preset management

    private void PresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingUi)
            return;
        if (PresetCombo.SelectedItem is PresetConfig preset && preset.Id != _engine.Config.SelectedPresetId)
            _engine.SelectPreset(preset.Id);
        else if (PresetCombo.SelectedItem == null)
            RefreshFromEngine();
    }

    private string SuggestPresetName()
    {
        for (var i = 1; i < 100; i++)
        {
            var candidate = $"自定义预设 {i}";
            if (!_engine.Config.Presets.Any(p => string.Equals(p.Name, candidate, StringComparison.OrdinalIgnoreCase)))
                return candidate;
        }
        return "自定义预设";
    }

    private void NewPreset_Click(object sender, RoutedEventArgs e)
    {
        var suggested = SuggestPresetName();
        while (true)
        {
            var dialog = new TextInputDialog("新建自定义预设", "新预设会复制当前准心的款式、颜色、偏移、缩放、透明度与右键开镜模式。", suggested)
            {
                Owner = this
            };
            if (dialog.ShowDialog() != true)
                return;
            if (_engine.CreatePreset(dialog.InputText, out _, out var error))
            {
                SetFooter("已新建并选中自定义预设。", _successBrush);
                return;
            }
            suggested = dialog.InputText;
            MessageBox.Show(this, error ?? "无法新建预设。", "Crosshair Overlay", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void RenamePreset_Click(object sender, RoutedEventArgs e)
    {
        var preset = _engine.CurrentPreset;
        var dialog = new TextInputDialog("重命名预设", "输入新的预设名称（最多 80 个字符）。", preset.Name)
        {
            Owner = this
        };
        if (dialog.ShowDialog() != true)
            return;
        if (_engine.RenamePreset(preset.Id, dialog.InputText, out var error))
            SetFooter("预设名称已更新并保存。", _successBrush);
        else
            MessageBox.Show(this, error ?? "无法重命名预设。", "Crosshair Overlay", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void DeletePreset_Click(object sender, RoutedEventArgs e)
    {
        var preset = _engine.CurrentPreset;
        if (preset.IsBuiltIn)
            return;
        var answer = MessageBox.Show(
            this,
            $"确定删除自定义预设“{preset.Name}”吗？\n\n删除后会自动切换到相邻预设；内置预设不会被删除。",
            "删除预设", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes)
            return;
        if (_engine.DeletePreset(preset.Id, out var error))
            SetFooter("自定义预设已删除。", _successBrush);
        else
            MessageBox.Show(this, error ?? "无法删除预设。", "Crosshair Overlay", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void BuiltinTile_Click(object sender, RoutedEventArgs e)
    {
        if (_updatingUi)
            return;
        if (sender is FrameworkElement element && element.Tag is string tag &&
            Enum.TryParse<CrosshairSource>(tag, out var source) && source != CrosshairSource.Png)
        {
            _engine.SetSource(source);
        }
    }

    // ------------------------------------------------------------------ PNG

    private void ImportPng_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择带 Alpha 透明通道的 PNG 准心",
            Filter = "PNG 图片 (*.png)|*.png",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true)
            return;
        if (_engine.ImportPngAsNewPreset(dialog.FileName, out _, out var error))
            SetFooter("PNG 已复制到 Assets/ 并新建预设；源图片之后可移动或删除。", _successBrush);
        else
        {
            SetFooter("PNG 导入失败：" + (error ?? "未知错误"), _dangerBrush);
            MessageBox.Show(this, error ?? "PNG 导入失败。", "Crosshair Overlay", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ------------------------------------------------------------------ colours

    private void QuickColor_Click(object sender, RoutedEventArgs e)
    {
        if (_updatingUi)
            return;
        if (sender is FrameworkElement element && element.Tag is string hex &&
            ColorUtil.TryParseHex(hex, out var color))
        {
            _engine.SetPresetColor(color);
        }
    }

    private void CustomColor_Click(object sender, RoutedEventArgs e)
    {
        if (_updatingUi)
            return;
        var current = ColorUtil.ParseHex(_engine.CurrentPreset.PrimaryColor, ColorUtil.Cyan);
        using var dialog = new Forms.ColorDialog
        {
            FullOpen = true,
            AnyColor = true,
            Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B)
        };
        if (dialog.ShowDialog() == Forms.DialogResult.OK)
            _engine.SetPresetColor(MediaColor.FromRgb(dialog.Color.R, dialog.Color.G, dialog.Color.B));
    }

    // ------------------------------------------------------------------ offsets

    private const double NudgeStep = 0.5;

    private static string FormatOffset(double value) =>
        value.ToString("0.###", CultureInfo.InvariantCulture);

    private static bool TryParseOffset(string? text, out double value) =>
        double.TryParse((text ?? string.Empty).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
        double.IsFinite(value);

    private void XMinus_Click(object sender, RoutedEventArgs e) => Nudge(-NudgeStep, 0);
    private void XPlus_Click(object sender, RoutedEventArgs e) => Nudge(NudgeStep, 0);
    private void YMinus_Click(object sender, RoutedEventArgs e) => Nudge(0, -NudgeStep);
    private void YPlus_Click(object sender, RoutedEventArgs e) => Nudge(0, NudgeStep);
    private void LeftNudge_Click(object sender, RoutedEventArgs e) => Nudge(-NudgeStep, 0);
    private void RightNudge_Click(object sender, RoutedEventArgs e) => Nudge(NudgeStep, 0);
    private void UpNudge_Click(object sender, RoutedEventArgs e) => Nudge(0, -NudgeStep);
    private void DownNudge_Click(object sender, RoutedEventArgs e) => Nudge(0, NudgeStep);
    private void ResetOffset_Click(object sender, RoutedEventArgs e) => _engine.ResetOffset();

    private void Nudge(double dx, double dy)
    {
        if (!_updatingUi)
            _engine.NudgeOffset(dx, dy);
    }

    private void OffsetBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!_updatingUi && sender is TextBox box)
            box.SelectAll();
    }

    private void OffsetBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_updatingUi)
            CommitOffsetBoxes();
    }

    private void OffsetBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_updatingUi)
            return;
        switch (e.Key)
        {
            case Key.Enter:
                e.Handled = true;
                CommitOffsetBoxes();
                if (sender is TextBox box)
                    box.SelectAll();
                break;
            case Key.Escape:
                e.Handled = true;
                RefreshFromEngine();
                break;
            case Key.Left:
                e.Handled = true;
                Nudge(-NudgeStep, 0);
                break;
            case Key.Right:
                e.Handled = true;
                Nudge(NudgeStep, 0);
                break;
            case Key.Up:
                e.Handled = true;
                Nudge(0, -NudgeStep);
                break;
            case Key.Down:
                e.Handled = true;
                Nudge(0, NudgeStep);
                break;
        }
    }

    private void CommitOffsetBoxes()
    {
        var preset = _engine.CurrentPreset;
        var x = TryParseOffset(OffsetXBox.Text, out var parsedX) ? parsedX : preset.OffsetX;
        var y = TryParseOffset(OffsetYBox.Text, out var parsedY) ? parsedY : preset.OffsetY;
        _engine.SetOffset(x, y);
        // Engine.SetOffset is a no-op when clamped values did not change; force the boxes to normalised text anyway.
        if (!_updatingUi)
            RefreshFromEngine();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_updatingUi)
            return;
        // Inputs that use arrow keys themselves keep their native behaviour.
        var focused = Keyboard.FocusedElement;
        if (focused is TextBoxBase || focused is Slider || focused is ComboBox || focused is ComboBoxItem ||
            focused is ToggleButton)
            return;

        switch (e.Key)
        {
            case Key.Left:
                e.Handled = true;
                Nudge(-NudgeStep, 0);
                break;
            case Key.Right:
                e.Handled = true;
                Nudge(NudgeStep, 0);
                break;
            case Key.Up:
                e.Handled = true;
                Nudge(0, -NudgeStep);
                break;
            case Key.Down:
                e.Handled = true;
                Nudge(0, NudgeStep);
                break;
        }
    }

    // ------------------------------------------------------------------ appearance / modes

    private void ScaleSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingUi)
            return;
        _engine.SetScalePercent(e.NewValue);
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingUi)
            return;
        _engine.SetOpacityPercent(e.NewValue);
    }

    private void AdsRadio_Click(object sender, RoutedEventArgs e)
    {
        if (_updatingUi)
            return;
        if (sender is FrameworkElement element && element.Tag is string tag && Enum.TryParse<AdsMode>(tag, out var mode))
            _engine.SetAdsMode(mode);
    }

    private void ColorModeRadio_Click(object sender, RoutedEventArgs e)
    {
        if (_updatingUi)
            return;
        if (sender is FrameworkElement element && element.Tag is string tag && Enum.TryParse<ColorMode>(tag, out var mode))
            _engine.SetColorMode(mode);
    }

    private void CaptureToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingUi)
            return;
        _engine.SetCaptureProtection(CaptureProtectionToggle.IsChecked == true);
    }

    // ------------------------------------------------------------------ global hotkeys

    private static HotkeyModifiers ToHotkeyModifiers(ModifierKeys modifiers)
    {
        var result = HotkeyModifiers.None;
        if (modifiers.HasFlag(ModifierKeys.Control)) result |= HotkeyModifiers.Control;
        if (modifiers.HasFlag(ModifierKeys.Alt)) result |= HotkeyModifiers.Alt;
        if (modifiers.HasFlag(ModifierKeys.Shift)) result |= HotkeyModifiers.Shift;
        if (modifiers.HasFlag(ModifierKeys.Windows)) result |= HotkeyModifiers.Windows;
        return result;
    }

    private static bool IsModifierOnlyKey(Key key) => key is
        Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or
        Key.LWin or Key.RWin or Key.System;

    private void UpdateHotkeyControlsFromEngine()
    {
        _pendingToggleHotkey = _engine.Config.Hotkeys.ToggleOverlay.Clone();
        _pendingCycleHotkey = _engine.Config.Hotkeys.CyclePreset.Clone();
        HotkeyToggleBox.Text = HotkeyFormatter.Format(_pendingToggleHotkey);
        HotkeyCycleBox.Text = HotkeyFormatter.Format(_pendingCycleHotkey);
        UpdateHotkeyStatusFromEngine();
    }

    private void UpdateHotkeyStatusFromEngine()
    {
        if (!string.IsNullOrEmpty(_engine.HotkeyError))
        {
            SetHotkeyStatus("未生效：" + _engine.HotkeyError, _dangerBrush);
            return;
        }
        SetHotkeyStatus(
            $"已生效：{HotkeyFormatter.Format(_engine.Config.Hotkeys.ToggleOverlay)}  /  {HotkeyFormatter.Format(_engine.Config.Hotkeys.CyclePreset)}",
            _mutedBrush);
    }

    private void SetHotkeyStatus(string text, Brush brush)
    {
        HotkeyStatusText.Text = text;
        HotkeyStatusText.Foreground = brush;
        HotkeyStatusText.ToolTip = text;
    }

    private void HotkeyBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_updatingUi || sender is not TextBox box)
            return;
        box.SelectAll();
        if (!_hotkeyDirty)
            SetHotkeyStatus("录入中：直接按新的组合键；Esc 清除，Tab 跳过。", _accentBrush);
    }

    private void HotkeyBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is not TextBox box)
            return;
        if (box.Text == "请按组合键…")
            box.Text = HotkeyFormatter.Format(ReferenceEquals(box, HotkeyToggleBox) ? _pendingToggleHotkey : _pendingCycleHotkey);
        if (!_hotkeyDirty)
            UpdateHotkeyStatusFromEngine();
    }

    private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_updatingUi || sender is not TextBox box)
            return;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Tab)
        {
            // Let keyboard navigation continue (Tab / Shift+Tab) instead of trapping focus in the recorder.
            if (box.Text == "请按组合键…")
                box.Text = HotkeyFormatter.Format(ReferenceEquals(box, HotkeyToggleBox) ? _pendingToggleHotkey : _pendingCycleHotkey);
            e.Handled = false;
            return;
        }

        e.Handled = true;

        if (IsModifierOnlyKey(key))
        {
            box.Text = "请按组合键…";
            box.SelectAll();
            return;
        }
        if (key == Key.Escape)
        {
            SetPendingHotkey(box, new HotkeyConfig());
            return;
        }
        if (key == Key.None)
        {
            box.Text = HotkeyFormatter.Format(ReferenceEquals(box, HotkeyToggleBox) ? _pendingToggleHotkey : _pendingCycleHotkey);
            return;
        }

        var virtualKey = KeyInterop.VirtualKeyFromKey(key);
        if (virtualKey <= 0 || virtualKey > 0xFE)
            return;

        var hotkey = new HotkeyConfig
        {
            Key = virtualKey,
            Modifiers = ToHotkeyModifiers(Keyboard.Modifiers) & HotkeyConfig.AllowedModifiers
        };
        SetPendingHotkey(box, hotkey);
    }

    private void SetPendingHotkey(TextBox box, HotkeyConfig hotkey)
    {
        if (ReferenceEquals(box, HotkeyToggleBox))
            _pendingToggleHotkey = hotkey;
        else
            _pendingCycleHotkey = hotkey;
        box.Text = HotkeyFormatter.Format(hotkey);
        _hotkeyDirty = true;
        SetHotkeyStatus("热键已修改但尚未生效：请点击“应用热键”。", _warnBrush);
    }

    private void ApplyHotkeys_Click(object sender, RoutedEventArgs e)
    {
        if (!_engine.SetHotkeys(_pendingToggleHotkey, _pendingCycleHotkey, out var error))
        {
            SetHotkeyStatus(error ?? "热键应用失败。", _dangerBrush);
            return;
        }
        _hotkeyDirty = false;
        UpdateHotkeyControlsFromEngine();
        SetHotkeyStatus(
            $"已应用并生效：{HotkeyFormatter.Format(_pendingToggleHotkey)}  /  {HotkeyFormatter.Format(_pendingCycleHotkey)}",
            _successBrush);
        SetFooter("全局热键已应用并保存到 config.json。", _successBrush);
    }

    // ------------------------------------------------------------------ save / exit

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (_engine.SaveNow())
        {
            SetFooter($"已保存 config.json · {DateTime.Now:HH:mm:ss}", _successBrush);
        }
        else
        {
            SetFooter("保存失败：" + (_engine.LastSaveError ?? "未知错误"), _dangerBrush);
        }
    }
}
