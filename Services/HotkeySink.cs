// SPDX-License-Identifier: LicenseRef-MITNC-1.1
// Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

using System;
using System.Windows.Interop;

namespace CrosshairOverlay.Services;

/// <summary>
/// A message-only HWND that exists for the whole process lifetime. RegisterHotKey works even
/// when the overlay is hidden at startup, and delivery does not depend on overlay visibility.
/// </summary>
public sealed class HotkeySink : IDisposable
{
    private const int WmHotkey = 0x0312;
    private readonly HwndSource _source;
    private bool _disposed;

    public IntPtr Handle { get; }
    public event Action<int>? HotkeyPressed;

    public HotkeySink()
    {
        var parameters = new HwndSourceParameters("CrosshairOverlayHotkeySink")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = 0,
            ParentWindow = new IntPtr(-3) // HWND_MESSAGE
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
        Handle = _source.Handle;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey)
        {
            handled = true;
            HotkeyPressed?.Invoke(wParam.ToInt32());
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
