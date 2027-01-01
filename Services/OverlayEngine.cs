// SPDX-License-Identifier: LicenseRef-MITNC-1.1
// Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CrosshairOverlay.Models;
using CrosshairOverlay.Overlay;

namespace CrosshairOverlay.Services;

/// <summary>
/// Owns the overlay window, timers, global hotkeys and all configuration mutations.
/// All public mutators are UI-thread-only; only the sampling worker and timers run elsewhere.
/// </summary>
public sealed class OverlayEngine : IDisposable
{
    private const int HotkeyToggleId = 0x4352;
    private const int HotkeyCycleId = 0x4353;
    private const int VkRButton = 0x02;
    private const int SaveDebounceMs = 450;
    private const int GuardIntervalMs = 1500;
    private const int MaxPresetCount = 40;

    private readonly AppConfig _config;
    private readonly ConfigService _store;
    private readonly Dispatcher _dispatcher;

    private OverlayWindow? _window;
    private Artwork? _artwork;
    private SamplingWorker? _sampler;
    private HotkeySink? _hotkeySink;
    private System.Threading.Timer? _adsTimer;
    private System.Threading.Timer? _guardTimer;
    private System.Threading.Timer? _saveTimer;

    private PrimaryMonitorInfo _monitor;
    private int _windowLeft, _windowTop;
    private int _targetCenterX, _targetCenterY;
    private long _generation;
    private bool _started;
    private volatile bool _disposed;
    private bool _effectiveVisible;
    private bool _timerResolutionRaised;
    private int _adsBusy;
    private int _savePending;
    private bool? _smartBrightApplied;
    private string? _lastSaveErrorNotified;

    private readonly object _adsGate = new();
    private readonly AdsStateMachine _ads = new();

    private HotkeyConfig _activeToggle = new();
    private HotkeyConfig _activeCycle = new();
    private bool _toggleHotkeyRegistered;
    private bool _cycleHotkeyRegistered;

    public AppConfig Config => _config;
    public ConfigService Store => _store;
    public string? LastSaveError { get; private set; }
    public string? HotkeyError { get; private set; }
    public string? LastArtworkError { get; private set; }
    public bool CaptureProtectionEffective { get; private set; }
    public bool EffectiveVisible => _effectiveVisible;
    public bool IsRunning => _started && !_disposed;
    public IntPtr OverlayHandle => _window?.Handle ?? IntPtr.Zero;
    /// <summary>Subpixel phase currently rasterised inside the overlay bitmap (0..1 px).</summary>
    public double RenderPhaseX => _artwork?.PhaseX ?? 0.0;
    public double RenderPhaseY => _artwork?.PhaseY ?? 0.0;
    /// <summary>Diagnostic counters: frames actually applied from the background sampler.</summary>
    public long AppliedSamplingFrames { get; private set; }
    public long AppliedSmartChanges { get; private set; }
    public static bool IsCaptureProtectionSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041);

    public event Action? StateChanged;
    public event Action<string>? UserMessage;

    public OverlayEngine(AppConfig config, ConfigService store, Dispatcher dispatcher)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        if (!DisplayInfo.TryGetPrimary(out _monitor))
            _monitor = new PrimaryMonitorInfo(0, 0, 1920, 1080, 96, 96);
    }

    public PresetConfig CurrentPreset
    {
        get
        {
            var selected = _config.Presets.FirstOrDefault(p => p.Id == _config.SelectedPresetId);
            if (selected != null)
                return selected;
            _config.SelectedPresetId = _config.Presets[0].Id;
            return _config.Presets[0];
        }
    }

    public bool IsRightButtonHidden
    {
        get
        {
            lock (_adsGate)
                return _ads.Hidden;
        }
    }

    // ------------------------------------------------------------------ lifecycle

    public void Start()
    {
        if (_started)
            return;
        if (_disposed)
            throw new ObjectDisposedException(nameof(OverlayEngine));

        _started = true;
        if (!DisplayInfo.TryGetPrimary(out _monitor))
            _monitor = new PrimaryMonitorInfo(0, 0, 1920, 1080, 96, 96);

        var down = IsRightButtonDown();
        lock (_adsGate)
        {
            _ads.SetMode(CurrentPreset.AdsMode, down);
            _ads.Sample(down);
        }

        _saveTimer = new System.Threading.Timer(OnSaveTimer, null, Timeout.Infinite, Timeout.Infinite);
        _hotkeySink = new HotkeySink();
        _hotkeySink.HotkeyPressed += OnHotkeyPressed;
        if (!RegisterHotkeysAtomic(_config.Hotkeys.ToggleOverlay, _config.Hotkeys.CyclePreset, out var hotkeyError))
            HotkeyError = hotkeyError;

        _window = new OverlayWindow();
        _window.DisplayChanged += OnDisplayChanged;
        _sampler = new SamplingWorker(_dispatcher, OnSamplingFrame);

        LoadArtwork();
        _generation++;
        ComputeFrameGeometry();
        var pixels = BuildStaticFrame();
        // Pre-sizes the WPF window in DIPs; native placement is finalised by ShowOverlay().
        _window.SetFrame(
            pixels, _artwork!.Width, _artwork.Height, _monitor.DpiX, _monitor.DpiY,
            _windowLeft, _windowTop, CurrentPreset.OpacityPercent / 100.0, reassertTopmost: false);

        _effectiveVisible = false;
        var shouldShow = _config.Visible && !IsRightButtonHidden;
        if (shouldShow)
        {
            _window.ShowOverlay();
            _effectiveVisible = true;
            ReapplyAffinityOnShow();
            _window.EnsureTopmost();
        }
        PublishJob();

        _timerResolutionRaised = NativeMethods.TimeBeginPeriod(1) == 0;
        _adsTimer = new System.Threading.Timer(OnAdsTick, null, DynamicSampling.AdsPollMs, DynamicSampling.AdsPollMs);
        _guardTimer = new System.Threading.Timer(OnGuardTick, null, GuardIntervalMs, GuardIntervalMs);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        try
        {
            _store.Save(_config);
        }
        catch
        {
            // Best-effort final save during shutdown.
        }

        try { _saveTimer?.Dispose(); } catch { /* ignored */ }
        try { _guardTimer?.Dispose(); } catch { /* ignored */ }
        if (_adsTimer != null)
        {
            try
            {
                using var done = new ManualResetEvent(false);
                if (_adsTimer.Dispose(done))
                    done.WaitOne(500);
            }
            catch
            {
                // ignored
            }
            _adsTimer = null;
        }

        UnregisterActiveHotkeys();
        try { _hotkeySink?.Dispose(); } catch { /* ignored */ }
        _hotkeySink = null;

        _sampler?.SetJob(null);
        _sampler?.Dispose();
        _sampler = null;

        _window?.DisposeOverlay();
        _window = null;
        _artwork = null;

        if (_timerResolutionRaised)
        {
            NativeMethods.TimeEndPeriod(1);
            _timerResolutionRaised = false;
        }
    }

    // ------------------------------------------------------------------ rendering / placement

    private void LoadArtwork()
    {
        var preset = CurrentPreset;
        string? fullPath = null;
        if (preset.Source == CrosshairSource.Png)
            AppPaths.TryResolveAsset(_store.BaseDirectory, preset.ImagePath, out fullPath);

        var phaseX = SubpixelOffset.Phase(preset.OffsetX);
        var phaseY = SubpixelOffset.Phase(preset.OffsetY);
        if (ArtworkRenderer.TryCreate(preset.Source, fullPath, preset.ScalePercent, out var art, out var error, phaseX, phaseY) && art != null)
        {
            _artwork = art;
            LastArtworkError = null;
            return;
        }

        // Never leave the screen blank if an imported file became unreadable at runtime.
        LastArtworkError = error ?? "无法加载准心图形。";
        if (!ArtworkRenderer.TryCreate(CrosshairSource.Classic, null, preset.ScalePercent, out _artwork, out _, phaseX, phaseY))
            throw new InvalidOperationException("无法创建内置准心图形：" + LastArtworkError);
    }

    private void ComputeFrameGeometry()
    {
        var preset = CurrentPreset;
        // A top-level HWND can only be placed on whole physical pixels. Split each floating-point
        // offset into (integer window shift, [0,1) drawing phase). The artwork renderer already
        // holds that phase, so window centre + phaseX == monitor centre + exact offset.
        SubpixelOffset.Split(preset.OffsetX, out var shiftX, out _);
        SubpixelOffset.Split(preset.OffsetY, out var shiftY, out _);
        _windowLeft = _monitor.CenterX + shiftX - _artwork!.AnchorX;
        _windowTop = _monitor.CenterY + shiftY - _artwork.AnchorY;
        // Background sampling works on whole 48x48 pixel blocks; use the nearest physical pixel.
        _targetCenterX = _monitor.CenterX + (int)Math.Round(preset.OffsetX, MidpointRounding.AwayFromZero);
        _targetCenterY = _monitor.CenterY + (int)Math.Round(preset.OffsetY, MidpointRounding.AwayFromZero);
    }

    private byte[] BuildStaticFrame()
    {
        var art = _artwork!;
        var primary = ColorUtil.ParseHex(CurrentPreset.PrimaryColor, ColorUtil.Cyan);
        if (_config.ColorMode == ColorMode.Smart && _smartBrightApplied == true)
            return ArtworkRenderer.ComposeSmartBright(art);
        return ArtworkRenderer.ComposeOriginal(art, primary);
    }

    /// <summary>Rebuilds pixels/placement. Generation is bumped so late sampler frames are ignored.</summary>
    private void RefreshCore(bool reloadArtwork)
    {
        if (_disposed || !_started || _window == null || _artwork == null)
            return;

        if (!DisplayInfo.TryGetPrimary(out var currentMonitor) || !currentMonitor.IsUsable)
            currentMonitor = _monitor;
        _monitor = currentMonitor;

        if (reloadArtwork)
            LoadArtwork();

        _generation++;
        ComputeFrameGeometry();
        var pixels = BuildStaticFrame();
        var preset = CurrentPreset;
        _window.SetFrame(
            pixels, _artwork!.Width, _artwork.Height, _monitor.DpiX, _monitor.DpiY,
            _windowLeft, _windowTop, preset.OpacityPercent / 100.0, reassertTopmost: true);
        PublishJob();
    }

    private void PublishJob()
    {
        if (_sampler == null)
            return;

        bool adsHidden;
        lock (_adsGate)
            adsHidden = _ads.Hidden;

        if (_disposed || !_started || _window == null || _artwork == null ||
            !_effectiveVisible || !_config.Visible || adsHidden || _config.ColorMode == ColorMode.Original)
        {
            _sampler.SetJob(null);
            return;
        }

        _sampler.SetJob(new SamplingJob(
            _generation, _config.ColorMode, _artwork,
            ColorUtil.ParseHex(CurrentPreset.PrimaryColor, ColorUtil.Cyan),
            _windowLeft, _windowTop, _monitor, _targetCenterX, _targetCenterY,
            CaptureProtectionEffective));
    }

    private void OnSamplingFrame(SamplingFrameUpdate frame)
    {
        if (_disposed || !_started || _window == null || _artwork == null || !_effectiveVisible)
            return;
        if (frame.Generation != _generation || frame.Mode != _config.ColorMode)
            return;

        if (frame.Mode == ColorMode.Smart)
        {
            if (_smartBrightApplied == frame.SmartBright)
                return;
            _smartBrightApplied = frame.SmartBright;
            var pixels = BuildStaticFrame();
            var preset = CurrentPreset;
            _window.SetFrame(
                pixels, _artwork.Width, _artwork.Height, _monitor.DpiX, _monitor.DpiY,
                _windowLeft, _windowTop, preset.OpacityPercent / 100.0, reassertTopmost: false);
            AppliedSmartChanges++;
            AppliedSamplingFrames++;
        }
        else if (frame.Mode == ColorMode.Invert && frame.Pixels != null)
        {
            if (_window.SetPixels(frame.Pixels, _artwork.Width, _artwork.Height))
                AppliedSamplingFrames++;
        }
    }

    // ------------------------------------------------------------------ visibility / ADS / capture protection

    private static bool IsRightButtonDown() =>
        (NativeMethods.GetAsyncKeyState(VkRButton) & 0x8000) != 0;

    private void ResetAdsForCurrentPreset()
    {
        var down = IsRightButtonDown();
        lock (_adsGate)
        {
            _ads.SetMode(CurrentPreset.AdsMode, down);
            _ads.Sample(down); // switching to Hold while already held hides immediately
        }
    }

    private void OnAdsTick(object? state)
    {
        if (_disposed)
            return;
        if (Interlocked.Exchange(ref _adsBusy, 1) != 0)
            return;
        try
        {
            var down = IsRightButtonDown();
            bool changed;
            lock (_adsGate)
                changed = _ads.Sample(down);
            if (changed)
                PostToUi(UpdateEffectiveVisibility);
        }
        finally
        {
            Interlocked.Exchange(ref _adsBusy, 0);
        }
    }

    private void UpdateEffectiveVisibility()
    {
        if (_disposed || !_started || _window == null)
            return;

        var shouldShow = _config.Visible && !IsRightButtonHidden;
        if (shouldShow)
        {
            if (!_effectiveVisible)
            {
                _window.ShowOverlay();
                _effectiveVisible = true;
                ReapplyAffinityOnShow();
                _window.EnsureTopmost();
            }
        }
        else
        {
            if (_effectiveVisible)
                _window.HideOverlay();
            _effectiveVisible = false;
        }
        PublishJob();
    }

    private void ReapplyAffinityOnShow()
    {
        if (_window == null || _window.Handle == IntPtr.Zero)
            return;

        if (!_config.CaptureProtection)
        {
            if (CaptureProtectionEffective || !_window.TryApplyCaptureProtection(false, out _))
            {
                _window.TryApplyCaptureProtection(false, out _);
                CaptureProtectionEffective = false;
            }
            return;
        }

        if (!IsCaptureProtectionSupported)
        {
            FailEnableAffinity("当前系统版本低于 Windows 10 2004 (Build 19041)，不支持 WDA_EXCLUDEFROMCAPTURE。");
            return;
        }

        if (!_window.TryApplyCaptureProtection(true, out var error))
        {
            FailEnableAffinity($"开启防截屏失败（Win32 {error}）。准心保持正常显示，但不会被捕获隐藏。");
            return;
        }
        CaptureProtectionEffective = true;
    }

    private void FailEnableAffinity(string message)
    {
        _config.CaptureProtection = false;
        CaptureProtectionEffective = false;
        QueueSave();
        RaiseUserMessage(message);
    }

    public void ToggleVisible() => SetVisible(!_config.Visible);

    public void SetVisible(bool visible)
    {
        if (_disposed || _config.Visible == visible)
            return;
        _config.Visible = visible;
        UpdateEffectiveVisibility();
        QueueSave();
        RaiseStateChanged();
    }

    public bool SetCaptureProtection(bool enabled)
    {
        if (_disposed)
            return false;
        if (enabled && !IsCaptureProtectionSupported)
        {
            RaiseUserMessage("当前系统版本低于 Windows 10 2004 (Build 19041)，不支持防截屏隐藏。");
            return false;
        }

        if (_window != null && _window.Handle != IntPtr.Zero)
        {
            if (!_window.TryApplyCaptureProtection(enabled, out var error))
            {
                if (enabled)
                {
                    _config.CaptureProtection = false;
                    CaptureProtectionEffective = false;
                    _window.TryApplyCaptureProtection(false, out _);
                    QueueSave();
                    RaiseUserMessage($"开启防截屏失败（Win32 {error}）。准心保持正常显示。");
                }
                else
                {
                    RaiseUserMessage($"关闭防截屏失败（Win32 {error}）。");
                }
                RaiseStateChanged();
                return false;
            }
            CaptureProtectionEffective = enabled;
        }

        _config.CaptureProtection = enabled;
        _generation++;
        PublishJob();
        QueueSave();
        RaiseStateChanged();
        return true;
    }

    public void SetAdsMode(AdsMode mode)
    {
        if (_disposed || CurrentPreset.AdsMode == mode)
            return;
        CurrentPreset.AdsMode = mode;
        ResetAdsForCurrentPreset();
        UpdateEffectiveVisibility();
        QueueSave();
        RaiseStateChanged();
    }

    // ------------------------------------------------------------------ presets and appearance

    public bool SelectPreset(string id)
    {
        if (_disposed)
            return false;
        var preset = _config.Presets.FirstOrDefault(p => p.Id == id);
        if (preset == null)
            return false;
        if (_config.SelectedPresetId == id)
            return true;

        _config.SelectedPresetId = id;
        ResetAdsForCurrentPreset();
        _smartBrightApplied = null;
        RefreshCore(reloadArtwork: true);
        UpdateEffectiveVisibility();
        QueueSave();
        RaiseStateChanged();
        return true;
    }

    public void CyclePreset(int delta = 1)
    {
        if (_disposed || _config.Presets.Count == 0)
            return;
        var index = _config.Presets.FindIndex(p => p.Id == _config.SelectedPresetId);
        if (index < 0)
            index = 0;
        var count = _config.Presets.Count;
        var next = ((index + delta) % count + count) % count;
        SelectPreset(_config.Presets[next].Id);
    }

    public void SetColorMode(ColorMode mode)
    {
        if (_disposed || _config.ColorMode == mode)
            return;
        _config.ColorMode = mode;
        _smartBrightApplied = null;
        RefreshCore(reloadArtwork: false);
        QueueSave();
        RaiseStateChanged();
    }

    public bool SetPresetColor(Color color)
    {
        if (_disposed)
            return false;
        var preset = CurrentPreset;
        if (preset.Source == CrosshairSource.Png)
            return false; // imported PNG keeps its own colours
        var hex = ColorUtil.ToHex(color);
        if (preset.PrimaryColor == hex)
            return true;
        preset.PrimaryColor = hex;
        RefreshCore(reloadArtwork: false);
        QueueSave();
        RaiseStateChanged();
        return true;
    }

    public void SetSource(CrosshairSource source)
    {
        if (_disposed)
            return;
        if (source == CrosshairSource.Png)
            return;
        var preset = CurrentPreset;
        if (preset.Source == source && string.IsNullOrEmpty(preset.ImagePath))
            return;
        preset.Source = source;
        preset.ImagePath = string.Empty;
        RefreshCore(reloadArtwork: true);
        QueueSave();
        RaiseStateChanged();
    }

    public void SetScalePercent(double value)
    {
        if (_disposed || double.IsNaN(value) || double.IsInfinity(value))
            return;
        var clamped = Math.Round(Math.Clamp(value, PresetConfig.MinScalePercent, PresetConfig.MaxScalePercent));
        var preset = CurrentPreset;
        if (Math.Abs(preset.ScalePercent - clamped) < 0.001)
            return;
        preset.ScalePercent = clamped;
        RefreshCore(reloadArtwork: true);
        QueueSave();
        RaiseStateChanged();
    }

    public void SetOpacityPercent(double value)
    {
        if (_disposed || double.IsNaN(value) || double.IsInfinity(value))
            return;
        var clamped = Math.Round(Math.Clamp(value, PresetConfig.MinOpacityPercent, PresetConfig.MaxOpacityPercent));
        var preset = CurrentPreset;
        if (Math.Abs(preset.OpacityPercent - clamped) < 0.001)
            return;
        preset.OpacityPercent = clamped;
        _window?.SetOpacity(clamped / 100.0);
        QueueSave();
        RaiseStateChanged();
    }

    public void SetOffset(double x, double y)
    {
        if (_disposed)
            return;
        var preset = CurrentPreset;
        var nx = SubpixelOffset.Normalize(x);
        var ny = SubpixelOffset.Normalize(y);
        if (Math.Abs(preset.OffsetX - nx) < 1e-9 && Math.Abs(preset.OffsetY - ny) < 1e-9)
            return;
        var phaseChanged =
            Math.Abs(SubpixelOffset.Phase(preset.OffsetX) - SubpixelOffset.Phase(nx)) > 1e-9 ||
            Math.Abs(SubpixelOffset.Phase(preset.OffsetY) - SubpixelOffset.Phase(ny)) > 1e-9;
        preset.OffsetX = nx;
        preset.OffsetY = ny;
        // Whole-pixel moves only need a window reposition (plus a fresh frame); any fractional
        // change re-rasterises the vector masks / re-samples the PNG at the new subpixel phase.
        RefreshCore(reloadArtwork: phaseChanged);
        QueueSave();
        RaiseStateChanged();
    }

    public void NudgeOffset(double dx, double dy) => SetOffset(CurrentPreset.OffsetX + dx, CurrentPreset.OffsetY + dy);

    public void ResetOffset() => SetOffset(0, 0);

    private bool NameExists(string name, string? exceptId = null)
    {
        return _config.Presets.Any(p =>
            p.Id != exceptId && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private static bool ValidateName(string? input, out string name, out string? error)
    {
        name = (input ?? string.Empty).Trim();
        error = null;
        if (name.Length == 0)
        {
            error = "预设名称不能为空。";
            return false;
        }
        if (name.Length > 80)
        {
            error = "预设名称不能超过 80 个字符。";
            return false;
        }
        return true;
    }

    /// <summary>Duplicates the current preset's complete look under a new name and selects it.</summary>
    public bool CreatePreset(string? nameInput, out PresetConfig? created, out string? error)
    {
        created = null;
        error = null;
        if (_disposed)
            return false;
        if (!ValidateName(nameInput, out var name, out error))
            return false;
        if (NameExists(name))
        {
            error = "已存在同名预设，请换一个名称。";
            return false;
        }
        if (_config.Presets.Count >= MaxPresetCount)
        {
            error = $"预设数量已达上限（{MaxPresetCount} 个）。";
            return false;
        }

        created = CurrentPreset.Clone(freshId: true);
        created.Name = name;
        _config.Presets.Add(created);
        _config.SelectedPresetId = created.Id;
        ResetAdsForCurrentPreset();
        RefreshCore(reloadArtwork: true);
        UpdateEffectiveVisibility();
        QueueSave();
        RaiseStateChanged();
        return true;
    }

    public bool RenamePreset(string id, string? nameInput, out string? error)
    {
        error = null;
        if (_disposed)
            return false;
        var preset = _config.Presets.FirstOrDefault(p => p.Id == id);
        if (preset == null)
        {
            error = "找不到该预设。";
            return false;
        }
        if (!ValidateName(nameInput, out var name, out error))
            return false;
        if (preset.Name == name)
            return true;
        if (NameExists(name, id))
        {
            error = "已存在同名预设，请换一个名称。";
            return false;
        }
        preset.Name = name;
        QueueSave();
        RaiseStateChanged();
        return true;
    }

    public bool DeletePreset(string id, out string? error)
    {
        error = null;
        if (_disposed)
            return false;
        var index = _config.Presets.FindIndex(p => p.Id == id);
        if (index < 0)
        {
            error = "找不到该预设。";
            return false;
        }
        var preset = _config.Presets[index];
        if (preset.IsBuiltIn)
        {
            error = "内置预设不可删除，可修改其外观或新建自定义预设。";
            return false;
        }

        var wasSelected = _config.SelectedPresetId == id;
        _config.Presets.RemoveAt(index);
        if (wasSelected)
        {
            var next = _config.Presets[Math.Min(index, _config.Presets.Count - 1)];
            _config.SelectedPresetId = next.Id;
            ResetAdsForCurrentPreset();
            _smartBrightApplied = null;
        }
        RefreshCore(reloadArtwork: true);
        UpdateEffectiveVisibility();
        QueueSave();
        RaiseStateChanged();
        return true;
    }

    /// <summary>Validates and copies a transparent PNG into Assets/, then creates and selects a preset for it.</summary>
    public bool ImportPngAsNewPreset(string sourcePath, out string? newPresetId, out string? error)
    {
        newPresetId = null;
        error = null;
        if (_disposed)
            return false;
        if (_config.Presets.Count >= MaxPresetCount)
        {
            error = $"预设数量已达上限（{MaxPresetCount} 个）。";
            return false;
        }

        var imported = _store.ImportPng(sourcePath);
        if (!imported.Success || string.IsNullOrEmpty(imported.RelativePath))
        {
            error = imported.Error ?? "PNG 导入失败。";
            return false;
        }

        var baseName = Path.GetFileNameWithoutExtension(sourcePath).Trim();
        if (baseName.Length == 0)
            baseName = "PNG 准心";
        if (baseName.Length > 64)
            baseName = baseName[..64];
        var name = baseName;
        var suffix = 2;
        while (NameExists(name))
            name = $"{baseName} ({suffix++})";

        var preset = new PresetConfig
        {
            Id = "custom-" + Guid.NewGuid().ToString("N"),
            Name = name,
            Source = CrosshairSource.Png,
            ImagePath = imported.RelativePath,
            PrimaryColor = "#00FFFF",
            OffsetX = 0,
            OffsetY = 0,
            ScalePercent = 100,
            OpacityPercent = 100,
            AdsMode = AdsMode.Disabled
        };
        _config.Presets.Add(preset);
        _config.SelectedPresetId = preset.Id;
        ResetAdsForCurrentPreset();
        _smartBrightApplied = null;
        RefreshCore(reloadArtwork: true);
        UpdateEffectiveVisibility();
        QueueSave();
        RaiseStateChanged();
        newPresetId = preset.Id;
        return true;
    }

    /// <summary>Renders the current base look into a Pbgra32 bitmap for the checkerboard preview.</summary>
    public BitmapSource? CreatePreviewBitmap()
    {
        // Settings can also request a preview before Start() (used by the offscreen UI snapshot harness).
        if (_artwork == null && !_disposed)
        {
            try { LoadArtwork(); }
            catch { return null; }
        }
        if (_artwork == null)
            return null;
        var pixels = BuildStaticFrame();
        return BitmapSource.Create(
            _artwork.Width, _artwork.Height, 96, 96, PixelFormats.Pbgra32, null, pixels, _artwork.Width * 4);
    }

    public (int Width, int Height) CurrentArtworkSize =>
        _artwork == null ? (0, 0) : (_artwork.Width, _artwork.Height);

    // ------------------------------------------------------------------ hotkeys

    private void OnHotkeyPressed(int id)
    {
        if (_disposed)
            return;
        if (id == HotkeyToggleId)
            ToggleVisible();
        else if (id == HotkeyCycleId)
            CyclePreset(1);
    }

    private bool RegisterOne(int id, HotkeyConfig hotkey, out int error)
    {
        error = 0;
        if (hotkey == null || !hotkey.IsEnabled)
            return true;
        if (_hotkeySink == null)
        {
            error = 1400;
            return false;
        }
        var modifiers = (uint)(hotkey.Modifiers & HotkeyConfig.AllowedModifiers) | 0x4000u; // MOD_NOREPEAT
        if (NativeMethods.RegisterHotKey(_hotkeySink.Handle, id, modifiers, (uint)hotkey.Key))
            return true;
        error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
        return false;
    }

    private void UnregisterActiveHotkeys()
    {
        if (_hotkeySink != null)
        {
            if (_toggleHotkeyRegistered)
                NativeMethods.UnregisterHotKey(_hotkeySink.Handle, HotkeyToggleId);
            if (_cycleHotkeyRegistered)
                NativeMethods.UnregisterHotKey(_hotkeySink.Handle, HotkeyCycleId);
        }
        _toggleHotkeyRegistered = false;
        _cycleHotkeyRegistered = false;
    }

    /// <summary>Either both requested hotkeys become active or the previously active pair is restored.</summary>
    private bool RegisterHotkeysAtomic(HotkeyConfig toggle, HotkeyConfig cycle, out string? error)
    {
        error = null;
        UnregisterActiveHotkeys();

        var toggleOk = RegisterOne(HotkeyToggleId, toggle, out var toggleError);
        var cycleOk = RegisterOne(HotkeyCycleId, cycle, out var cycleError);
        if (!toggleOk || !cycleOk)
        {
            error = !toggleOk
                ? $"全局热键“{HotkeyFormatter.Format(toggle)}”注册失败（Win32 {toggleError}），可能已被其他程序占用。"
                : $"全局热键“{HotkeyFormatter.Format(cycle)}”注册失败（Win32 {cycleError}），可能已被其他程序占用。";

            if (toggleOk && _hotkeySink != null)
                NativeMethods.UnregisterHotKey(_hotkeySink.Handle, HotkeyToggleId);
            if (cycleOk && _hotkeySink != null)
                NativeMethods.UnregisterHotKey(_hotkeySink.Handle, HotkeyCycleId);

            // Restore whatever was active before this attempt.
            _toggleHotkeyRegistered = _activeToggle.IsEnabled && RegisterOne(HotkeyToggleId, _activeToggle, out _);
            _cycleHotkeyRegistered = _activeCycle.IsEnabled && RegisterOne(HotkeyCycleId, _activeCycle, out _);
            return false;
        }

        _activeToggle = toggle.Clone();
        _activeCycle = cycle.Clone();
        _toggleHotkeyRegistered = toggle.IsEnabled;
        _cycleHotkeyRegistered = cycle.IsEnabled;
        return true;
    }

    private static bool NormalizeHotkeyForRegistration(HotkeyConfig? source, out HotkeyConfig normalized, out string? error)
    {
        error = null;
        normalized = new HotkeyConfig();
        if (source == null)
            return true;
        if (source.Key < 0 || source.Key > 0xFE)
        {
            error = "热键的按键代码无效。";
            return false;
        }
        normalized.Key = source.Key;
        normalized.Modifiers = source.Key == 0 ? HotkeyModifiers.None : source.Modifiers & HotkeyConfig.AllowedModifiers;
        return true;
    }

    public bool SetHotkeys(HotkeyConfig? toggle, HotkeyConfig? cycle, out string? error)
    {
        error = null;
        if (_disposed || _hotkeySink == null)
        {
            error = "程序尚未就绪。";
            return false;
        }
        if (!NormalizeHotkeyForRegistration(toggle, out var t, out error) ||
            !NormalizeHotkeyForRegistration(cycle, out var c, out error))
            return false;
        if (t.IsEnabled && c.IsEnabled && t.SameCombination(c))
        {
            error = "“显示/隐藏”和“循环切换预设”不能使用同一个组合键。";
            return false;
        }
        if (!RegisterHotkeysAtomic(t, c, out error))
            return false;

        _config.Hotkeys.ToggleOverlay = t;
        _config.Hotkeys.CyclePreset = c;
        HotkeyError = null;
        QueueSave();
        RaiseStateChanged();
        return true;
    }

    // ------------------------------------------------------------------ guard / save / events

    private void OnGuardTick(object? state)
    {
        if (_disposed)
            return;
        PostToUi(GuardTick);
    }

    private void GuardTick()
    {
        if (_disposed || !_started || _window == null)
            return;

        if (DisplayInfo.TryGetPrimary(out var current) && current.IsUsable && current != _monitor)
        {
            _monitor = current;
            RefreshCore(reloadArtwork: false);
        }

        if (_effectiveVisible)
            _window.EnsureTopmost();
    }

    private void OnDisplayChanged()
    {
        if (_disposed || !_started)
            return;
        RefreshCore(reloadArtwork: false);
    }

    private void PostToUi(Action action)
    {
        if (_disposed)
            return;
        try
        {
            _dispatcher.BeginInvoke(action);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Threading.Tasks.TaskCanceledException)
        {
            // Dispatcher is shutting down.
        }
    }

    private void OnSaveTimer(object? state)
    {
        if (_disposed)
            return;
        PostToUi(() =>
        {
            if (!_disposed && Interlocked.Exchange(ref _savePending, 0) == 1)
                SaveNow();
        });
    }

    private void QueueSave()
    {
        if (_disposed || _saveTimer == null)
            return;
        Interlocked.Exchange(ref _savePending, 1);
        try
        {
            _saveTimer.Change(SaveDebounceMs, Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
            // Shutdown raced with a config change.
        }
    }

    /// <summary>Writes config.json immediately (atomic temp-file replace). Returns false and exposes LastSaveError on failure.</summary>
    public bool SaveNow()
    {
        try
        {
            _saveTimer?.Change(Timeout.Infinite, Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
            // ignore
        }
        Interlocked.Exchange(ref _savePending, 0);
        var result = _store.Save(_config);
        if (result.Success)
        {
            LastSaveError = null;
            _lastSaveErrorNotified = null;
            return true;
        }

        LastSaveError = result.Error ?? "未知写入错误";
        if (_lastSaveErrorNotified != LastSaveError)
        {
            _lastSaveErrorNotified = LastSaveError;
            RaiseUserMessage($"配置保存失败：{LastSaveError}");
        }
        return false;
    }

    private void RaiseStateChanged()
    {
        if (_disposed)
            return;
        try
        {
            StateChanged?.Invoke();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("StateChanged handler error: " + ex);
        }
    }

    private void RaiseUserMessage(string message)
    {
        if (_disposed)
            return;
        try
        {
            UserMessage?.Invoke(message);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("UserMessage handler error: " + ex);
        }
    }
}
