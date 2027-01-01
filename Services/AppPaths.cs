// SPDX-License-Identifier: LicenseRef-MITNC-1.1
// Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

using System;
using System.IO;

namespace CrosshairOverlay.Services;

public static class AppPaths
{
    public static string DefaultBaseDirectory => AppContext.BaseDirectory;
    public static string ConfigPath => Path.Combine(DefaultBaseDirectory, "config.json");
    public static string AssetsDirectory => Path.Combine(DefaultBaseDirectory, "Assets");

    /// <summary>Resolves a stored Assets/... relative path and rejects traversal and absolute paths.</summary>
    public static bool TryResolveAsset(string baseDirectory, string? relativePath, out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
            return false;

        var normalized = relativePath.Replace('\\', '/');
        if (normalized.Contains("..", StringComparison.Ordinal))
            return false;

        try
        {
            var assetsRoot = Path.GetFullPath(Path.Combine(baseDirectory, "Assets"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var candidate = Path.GetFullPath(Path.Combine(baseDirectory, normalized.Replace('/', Path.DirectorySeparatorChar)));
            if (!candidate.StartsWith(assetsRoot, StringComparison.OrdinalIgnoreCase))
                return false;
            if (!File.Exists(candidate))
                return false;
            fullPath = candidate;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }
}
