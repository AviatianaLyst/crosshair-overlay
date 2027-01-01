using System;
using System.IO;

namespace CrosshairOverlay.Services;

/// <summary>Opt-in startup diagnostics: set CROSSHAIR_TRACE_FILE to append a few stage markers.</summary>
internal static class StartupTrace
{
    public static void Write(string message)
    {
        var path = Environment.GetEnvironmentVariable("CROSSHAIR_TRACE_FILE");
        if (string.IsNullOrWhiteSpace(path))
            return;
        try
        {
            File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}");
        }
        catch
        {
            // Diagnostics must never affect startup.
        }
    }
}
