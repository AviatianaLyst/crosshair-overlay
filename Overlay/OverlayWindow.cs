// SPDX-License-Identifier: LicenseRef-MITNC-1.1
// Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CrosshairOverlay.Services;

namespace CrosshairOverlay.Overlay;

/// <summary>
/// The actual reticle window. It is a per-pixel transparent WPF window (AllowsTransparency
/// uses a layered HWND) with WS_EX_TOPMOST | WS_EX_TRANSPARENT | WS_EX_LAYERED |
/// WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW. Pixels are uploaded as native-resolution Pbgra32
/// bitmaps; WPF only composites the small bitmap, it does not draw the reticle geometry.
/// </summary>
public sealed class OverlayWindow : Window
{
    public const int WmDisplayChange = 0x007E;
    public const int WmDpiChanged = 0x02E0;

    private readonly Image _image;
    private HwndSource? _source;
    private IntPtr _hwnd;
    private WriteableBitmap? _bitmap;
    private bool _shownOnce;
    private int _width, _height, _left, _top, _dpiX = 96, _dpiY = 96;

    public IntPtr Handle => _hwnd;

    public event Action? DisplayChanged;

    public OverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        Focusable = false;
        IsHitTestVisible = false;
        SizeToContent = SizeToContent.Manual;
        WindowStartupLocation = WindowStartupLocation.Manual;
        UseLayoutRounding = false;
        SnapsToDevicePixels = false;

        _image = new Image
        {
            Stretch = Stretch.None,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
            Focusable = false,
            SnapsToDevicePixels = false
        };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.NearestNeighbor);
        RenderOptions.SetEdgeMode(_image, EdgeMode.Aliased);
        Content = _image;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        _source = HwndSource.FromHwnd(_hwnd);
        _source?.AddHook(WndProc);
        ApplyOverlayExtendedStyles();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmDisplayChange || msg == WmDpiChanged)
        {
            // Let WPF finish its own DPI/display handling first, then let the engine re-layout.
            Dispatcher.BeginInvoke(new Action(() => DisplayChanged?.Invoke()));
        }
        return IntPtr.Zero;
    }

    private void ApplyOverlayExtendedStyles()
    {
        if (_hwnd == IntPtr.Zero)
            return;
        var style = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        style |= NativeMethods.WS_EX_TRANSPARENT
                 | NativeMethods.WS_EX_LAYERED
                 | NativeMethods.WS_EX_TOOLWINDOW
                 | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(style));
    }

    /// <summary>
    /// Sets the complete bitmap and its physical-pixel position. Before the first Show() this
    /// pre-sizes the WPF window in DIPs so it appears at the right place immediately; after the
    /// HWND exists every move/size is done in physical pixels via SetWindowPos.
    /// </summary>
    public void SetFrame(
        byte[] pixels, int width, int height, int dpiX, int dpiY,
        int left, int top, double opacity, bool reassertTopmost)
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        if (pixels.Length < width * height * 4)
            throw new ArgumentException("Pixel buffer is smaller than width*height*4.", nameof(pixels));

        var bitmapChanged = _bitmap == null || _bitmap.PixelWidth != width || _bitmap.PixelHeight != height ||
                            _bitmap.DpiX != dpiX || _bitmap.DpiY != dpiY;
        if (bitmapChanged)
        {
            _bitmap = new WriteableBitmap(width, height, dpiX, dpiY, PixelFormats.Pbgra32, null);
            _image.Source = _bitmap;
            _image.Width = width * 96.0 / dpiX;
            _image.Height = height * 96.0 / dpiY;
        }
        _bitmap!.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
        _image.Opacity = Math.Clamp(opacity, 0.0, 1.0);

        var placementChanged = _hwnd == IntPtr.Zero || left != _left || top != _top || width != _width || height != _height ||
                               dpiX != _dpiX || dpiY != _dpiY;
        _width = width;
        _height = height;
        _left = left;
        _top = top;
        _dpiX = dpiX;
        _dpiY = dpiY;

        if (_hwnd == IntPtr.Zero)
        {
            // DPI-aware WPF coordinate space: on the primary monitor at its effective DPI.
            Left = left * 96.0 / dpiX;
            Top = top * 96.0 / dpiY;
            Width = width * 96.0 / dpiX;
            Height = height * 96.0 / dpiY;
        }
        else if (placementChanged || reassertTopmost)
        {
            PlaceNative();
        }
    }

    /// <summary>Writes a new Pbgra32 frame of the same logical size (30 FPS invert mode).</summary>
    public bool SetPixels(byte[] pixels, int width, int height)
    {
        if (_bitmap == null || _bitmap.PixelWidth != width || _bitmap.PixelHeight != height)
            return false;
        if (pixels.Length < width * height * 4)
            return false;
        _bitmap.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
        return true;
    }

    /// <summary>Shows the overlay without activation and re-applies styles, z-order and placement.</summary>
    public void ShowOverlay()
    {
        if (!_shownOnce)
        {
            _shownOnce = true;
            Show();
        }
        else if (!IsVisible)
        {
            Show();
        }

        if (_hwnd == IntPtr.Zero && IsVisible)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            if (_source == null && _hwnd != IntPtr.Zero)
            {
                _source = HwndSource.FromHwnd(_hwnd);
                _source?.AddHook(WndProc);
            }
        }
        ApplyOverlayExtendedStyles();
        PlaceNative();
    }

    public void HideOverlay()
    {
        if (IsVisible)
            Hide();
    }

    public void SetOpacity(double opacity)
    {
        _image.Opacity = Math.Clamp(opacity, 0.0, 1.0);
    }

    private void PlaceNative()
    {
        if (_hwnd == IntPtr.Zero)
            return;
        // HWND_TOPMOST + SWP_NOACTIVATE keeps the overlay above normal windows without ever
        // taking foreground focus. The same flag combination is used by the 1.5 s guard.
        NativeMethods.SetWindowPos(
            _hwnd, NativeMethods.HWND_TOPMOST, _left, _top, _width, _height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER | NativeMethods.SWP_NOCOPYBITS);
    }

    /// <summary>Silent top-most reassertion used by the guard timer; does not move, resize or activate.</summary>
    public bool EnsureTopmost()
    {
        if (_hwnd == IntPtr.Zero)
            return false;
        return NativeMethods.SetWindowPos(
            _hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE |
            NativeMethods.SWP_NOOWNERZORDER | NativeMethods.SWP_NOSENDCHANGING);
    }

    /// <summary>
    /// Applies WDA_EXCLUDEFROMCAPTURE (0x11) or WDA_NONE (0x00) only to this overlay HWND.
    /// Returns false with the Win32 error if Windows refuses; the overlay itself is never hidden.
    /// </summary>
    public bool TryApplyCaptureProtection(bool enabled, out int win32Error)
    {
        win32Error = 0;
        if (_hwnd == IntPtr.Zero)
        {
            win32Error = 1400; // ERROR_INVALID_WINDOW_HANDLE
            return false;
        }
        var requested = enabled ? NativeMethods.WDA_EXCLUDEFROMCAPTURE : NativeMethods.WDA_NONE;
        if (!NativeMethods.SetWindowDisplayAffinity(_hwnd, requested))
        {
            win32Error = Marshal.GetLastWin32Error();
            return false;
        }
        // Read back: some older builds accept the call but do not apply the exclusion flag.
        if (!NativeMethods.GetWindowDisplayAffinity(_hwnd, out var actual) || actual != requested)
        {
            win32Error = 31; // ERROR_GEN_FAILURE
            return false;
        }
        return true;
    }

    public void DisposeOverlay()
    {
        try
        {
            _source?.RemoveHook(WndProc);
        }
        catch
        {
            // The HWND may already be gone during shutdown.
        }
        _source = null;
        try
        {
            Close();
        }
        catch
        {
            // Nothing useful can be done while the dispatcher is shutting down.
        }
    }
}
