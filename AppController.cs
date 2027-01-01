// SPDX-License-Identifier: LicenseRef-MITNC-1.1
// Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

using System;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using CrosshairOverlay.Services;
using CrosshairOverlay.Windows;

namespace CrosshairOverlay;

/// <summary>
/// Application-level wiring: single instance, tray, lazy settings window and clean shutdown.
/// The named event is both the single-instance token and the "second launch opens settings" signal.
/// </summary>
public sealed class AppController
{
    private const string SingleInstanceEventName = @"Local\CrosshairOverlay.ShowSettings.v1";

    private readonly Application _application;
    private readonly ConfigService _store;
    private readonly OverlayEngine _engine;
    private readonly EventWaitHandle _showEvent;
    private readonly TrayIconService _tray;
    private readonly DispatcherTimer _trayRefreshTimer;
    private readonly DispatcherTimer _idleTrimTimer;
    private RegisteredWaitHandle? _showRegistration;
    private SettingsWindow? _settings;
    private bool _exiting;
    private bool _disposed;

    private AppController(Application application, ConfigService store, OverlayEngine engine, EventWaitHandle showEvent)
    {
        _application = application;
        _store = store;
        _engine = engine;
        _showEvent = showEvent;

        _tray = new TrayIconService(engine);
        _tray.ShowSettingsRequested += ShowSettings;
        _tray.ExitRequested += Exit;

        _trayRefreshTimer = new DispatcherTimer(DispatcherPriority.Background, application.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(160)
        };
        _trayRefreshTimer.Tick += (_, _) =>
        {
            _trayRefreshTimer.Stop();
            if (!_exiting)
                _tray.RefreshMenu();
        };

        // A tray utility should not keep cold WPF startup pages resident forever.
        _idleTrimTimer = new DispatcherTimer(DispatcherPriority.Background, application.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(2600)
        };
        _idleTrimTimer.Tick += (_, _) =>
        {
            _idleTrimTimer.Stop();
            if (!_exiting && (_settings == null || !_settings.IsVisible))
                NativeMethods.TrimIdleWorkingSet();
        };
    }

    public static AppController? TryCreate(Application application, string[]? args = null)
    {
        StartupTrace.Write("TryCreate begin");
        EventWaitHandle showEvent;
        bool createdNew;
        try
        {
            // EventResetMode.AutoReset: every launch of a second instance signals exactly one wake-up.
            showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, SingleInstanceEventName, out createdNew);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.IO.IOException or WaitHandleCannotBeOpenedException)
        {
            MessageBox.Show("无法初始化单实例组件：" + ex.Message, "Crosshair Overlay", MessageBoxButton.OK, MessageBoxImage.Error);
            return null;
        }

        if (!createdNew)
        {
            StartupTrace.Write("TryCreate: second instance, signaling existing instance");
            // Another instance owns the event: ask it to open its settings window, then leave.
            try
            {
                showEvent.Set();
            }
            catch
            {
                // The first instance may be exiting; nothing else to do.
            }
            showEvent.Dispose();
            return null;
        }

        var store = new ConfigService(AppPaths.DefaultBaseDirectory);
        StartupTrace.Write("TryCreate: loading config");
        var config = store.Load();
        StartupTrace.Write("TryCreate: creating engine");
        var engine = new OverlayEngine(config, store, application.Dispatcher);
        StartupTrace.Write("TryCreate: creating controller");
        var controller = new AppController(application, store, engine, showEvent);
        StartupTrace.Write("TryCreate: initializing controller");
        controller.Initialize();
        StartupTrace.Write("TryCreate: controller initialized");
        controller.ScheduleSmokeExitIfRequested(args);
        return controller;
    }

    /// <summary>
    /// Optional packaging/CI switch: "--smoke-test [milliseconds]" runs the real application
    /// (tray, overlay, hotkeys, config) and then exits cleanly through the normal Exit path.
    /// It is never needed for normal use.
    /// </summary>
    private void ScheduleSmokeExitIfRequested(string[]? args)
    {
        if (args == null || args.Length == 0)
            return;
        var index = Array.FindIndex(args, a => string.Equals(a, "--smoke-test", StringComparison.OrdinalIgnoreCase));
        if (index < 0)
            return;
        var milliseconds = 3000;
        if (index + 1 < args.Length && int.TryParse(args[index + 1], out var parsed))
            milliseconds = Math.Clamp(parsed, 300, 60000);
        var timer = new DispatcherTimer(DispatcherPriority.Background, _application.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(milliseconds)
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Exit();
        };
        timer.Start();
    }

    private void Initialize()
    {
        StartupTrace.Write("Initialize: wiring engine events");
        _engine.StateChanged += OnEngineStateChanged;
        _engine.UserMessage += OnEngineUserMessage;

        StartupTrace.Write("Initialize: engine.Start");
        _engine.Start();
        StartupTrace.Write("Initialize: tray.Initialize");
        _tray.Initialize();
        StartupTrace.Write("Initialize: tray initialized");
        _showRegistration = ThreadPool.RegisterWaitForSingleObject(
            _showEvent, OnShowSignal, null, Timeout.Infinite, executeOnlyOnce: false);
        StartupTrace.Write("Initialize: wait registered");

        if (!string.IsNullOrEmpty(_store.LastLoadWarning))
            _tray.ShowMessage(_store.LastLoadWarning!, warning: true);
        if (!string.IsNullOrEmpty(_engine.HotkeyError))
            _tray.ShowMessage("全局热键未生效：" + _engine.HotkeyError, warning: true);
        if (!string.IsNullOrEmpty(_engine.LastArtworkError))
            _tray.ShowMessage("准心图形加载异常：" + _engine.LastArtworkError, warning: true);

        // Persist a default config.json on first run and persist any auto-repairs immediately.
        _engine.SaveNow();
        StartupTrace.Write("Initialize: first save done");
        _idleTrimTimer.Start();
    }

    private void OnShowSignal(object? state, bool timedOut)
    {
        if (_exiting || _disposed)
            return;
        try
        {
            _application.Dispatcher.BeginInvoke(new Action(ShowSettings));
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Threading.Tasks.TaskCanceledException)
        {
            // Application is shutting down.
        }
    }

    private void OnEngineStateChanged()
    {
        if (_exiting || _disposed)
            return;
        _trayRefreshTimer.Stop();
        _trayRefreshTimer.Start();
    }

    private void OnEngineUserMessage(string message)
    {
        if (_exiting || _disposed)
            return;
        if (!_application.Dispatcher.CheckAccess())
        {
            _application.Dispatcher.BeginInvoke(new Action<string>(OnEngineUserMessage), message);
            return;
        }
        _tray.ShowMessage(message, warning: true);
    }

    public void ShowSettings()
    {
        if (_exiting || _disposed)
            return;
        try
        {
            if (_settings == null)
            {
                _settings = new SettingsWindow(_engine);
                _settings.ExitRequested += Exit;
                _settings.IsVisibleChanged += (_, _) =>
                {
                    if (_exiting)
                        return;
                    if (_settings != null && _settings.IsVisible)
                    {
                        _idleTrimTimer.Stop();
                    }
                    else
                    {
                        _idleTrimTimer.Stop();
                        _idleTrimTimer.Start();
                    }
                };
            }
            if (!_settings.IsVisible)
                _settings.Show();
            if (_settings.WindowState == WindowState.Minimized)
                _settings.WindowState = WindowState.Normal;
            _settings.Activate();
            _settings.Focus();
        }
        catch (Exception ex)
        {
            _tray.ShowMessage("无法打开设置窗口：" + ex.Message, warning: true);
        }
    }

    public void Exit()
    {
        if (_exiting)
            return;
        _exiting = true;
        DisposeCore();
        _application.Shutdown(0);
    }

    /// <summary>Idempotent cleanup, called from Exit() and again from Application.OnExit as a safety net.</summary>
    public void DisposeCore()
    {
        if (_disposed)
            return;
        _disposed = true;
        _exiting = true;
        _trayRefreshTimer.Stop();
        _idleTrimTimer.Stop();

        try { _showRegistration?.Unregister(null); } catch { /* ignored */ }
        _showRegistration = null;

        _engine.StateChanged -= OnEngineStateChanged;
        _engine.UserMessage -= OnEngineUserMessage;

        if (_settings != null)
        {
            try
            {
                _settings.AllowCloseForExit();
                _settings.Close();
            }
            catch
            {
                // Window may already be closed.
            }
            _settings = null;
        }

        try { _engine.Dispose(); } catch { /* best effort during shutdown */ }
        try { _tray.Dispose(); } catch { /* ignored */ }
        try { _showEvent.Dispose(); } catch { /* ignored */ }
    }
}
