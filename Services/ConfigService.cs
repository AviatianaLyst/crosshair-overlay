// SPDX-License-Identifier: LicenseRef-MITNC-1.1
// Rights-Reserved: TDM reserved under EU 2019/790 Art. 4(3), subject to LICENSE

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using CrosshairOverlay.Models;
using ColorMode = CrosshairOverlay.Models.ColorMode;

namespace CrosshairOverlay.Services;

public readonly record struct SaveResult(bool Success, string? Error);
public readonly record struct ImportPngResult(bool Success, string? RelativePath, string? Error, int Width, int Height);

/// <summary>
/// Loads, normalizes and atomically saves config.json; also validates and copies imported PNGs.
/// The store is deliberately independent from WPF so it can be unit tested.
/// </summary>
public sealed class ConfigService
{
    private readonly object _saveGate = new();
    private readonly JsonSerializerOptions _jsonOptions;

    public string BaseDirectory { get; }
    public string ConfigPath { get; }
    public string AssetsDirectory { get; }
    public string? LastLoadWarning { get; private set; }

    public ConfigService(string? baseDirectory = null)
    {
        BaseDirectory = Path.GetFullPath(baseDirectory ?? AppPaths.DefaultBaseDirectory);
        ConfigPath = Path.Combine(BaseDirectory, "config.json");
        AssetsDirectory = Path.Combine(BaseDirectory, "Assets");
        _jsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            Converters = { new JsonStringEnumConverter() }
        };
    }

    public AppConfig Load()
    {
        LastLoadWarning = null;
        if (!File.Exists(ConfigPath))
            return AppConfig.CreateDefault();

        try
        {
            var json = File.ReadAllText(ConfigPath, Encoding.UTF8);
            var loaded = JsonSerializer.Deserialize<AppConfig>(json, _jsonOptions);
            if (loaded == null)
                throw new JsonException("config.json 内容为空或不是对象。");

            var warnings = Normalize(loaded);
            if (warnings.Count > 0)
                LastLoadWarning = "配置已自动修正：" + string.Join("；", warnings.Take(4));
            return loaded;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            LastLoadWarning = "config.json 无法读取，已恢复默认配置。";
            TryBackupBrokenConfig();
            return AppConfig.CreateDefault();
        }
    }

    private void TryBackupBrokenConfig()
    {
        try
        {
            var backup = Path.Combine(BaseDirectory, $"config.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json");
            File.Move(ConfigPath, backup, overwrite: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Read-only installations simply fall back to defaults in memory.
        }
    }

    /// <summary>
    /// Repairs arbitrary or older JSON so the rest of the program can trust every field.
    /// Returns human-readable warnings for anything that had to be changed.
    /// </summary>
    public List<string> Normalize(AppConfig config)
    {
        var warnings = new List<string>();
        config.Version = AppConfig.CurrentVersion;
        config.ColorMode = Enum.IsDefined(typeof(ColorMode), config.ColorMode) ? config.ColorMode : ColorMode.Original;
        config.Hotkeys ??= new HotkeySettings();
        config.Hotkeys.ToggleOverlay = NormalizeHotkey(
            config.Hotkeys.ToggleOverlay, HotkeySettings.DefaultToggleKey, HotkeySettings.DefaultModifiers);
        config.Hotkeys.CyclePreset = NormalizeHotkey(
            config.Hotkeys.CyclePreset, HotkeySettings.DefaultCycleKey, HotkeySettings.DefaultModifiers);

        if (config.Hotkeys.ToggleOverlay.IsEnabled &&
            config.Hotkeys.CyclePreset.IsEnabled &&
            config.Hotkeys.ToggleOverlay.SameCombination(config.Hotkeys.CyclePreset))
        {
            warnings.Add("两个全局热键冲突，已清除“循环切换预设”热键");
            config.Hotkeys.CyclePreset = new HotkeyConfig();
        }

        config.Presets ??= new List<PresetConfig>();
        config.Presets.RemoveAll(p => p == null);

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var builtinIds = new HashSet<string>(
            AppConfig.CreateBuiltInPresets().Select(p => p.Id),
            StringComparer.Ordinal);

        foreach (var preset in config.Presets)
        {
            if (string.IsNullOrWhiteSpace(preset.Id) || seenIds.Contains(preset.Id))
            {
                preset.Id = "custom-" + Guid.NewGuid().ToString("N");
                warnings.Add("发现缺失或重复的预设标识，已重新分配");
            }
            else if (preset.Id.StartsWith("builtin-", StringComparison.Ordinal) && !builtinIds.Contains(preset.Id))
            {
                preset.Id = "custom-" + Guid.NewGuid().ToString("N");
            }
            seenIds.Add(preset.Id);
            NormalizePreset(preset, warnings);
        }

        // Built-ins are permanent: restore any that are missing, and keep them at the top in fixed order.
        var defaults = AppConfig.CreateBuiltInPresets();
        var ordered = new List<PresetConfig>();
        foreach (var template in defaults)
        {
            var existing = config.Presets.FirstOrDefault(p => p.Id == template.Id);
            if (existing == null)
            {
                existing = template.Clone();
                warnings.Add($"已恢复缺失的内置预设“{template.Name}”");
            }
            else
            {
                NormalizePreset(existing, warnings, template);
            }
            ordered.Add(existing);
        }
        ordered.AddRange(config.Presets.Where(p => !p.IsBuiltIn));
        config.Presets = ordered;

        if (string.IsNullOrWhiteSpace(config.SelectedPresetId) ||
            config.Presets.All(p => p.Id != config.SelectedPresetId))
        {
            config.SelectedPresetId = config.Presets[0].Id;
        }

        return warnings;
    }

    private static HotkeyConfig NormalizeHotkey(HotkeyConfig? hotkey, int fallbackKey, HotkeyModifiers fallbackModifiers)
    {
        if (hotkey == null)
            return new HotkeyConfig { Key = fallbackKey, Modifiers = fallbackModifiers };
        var key = hotkey.Key;
        if (key < 0 || key > 0xFE)
            key = 0;
        var modifiers = hotkey.Modifiers & HotkeyConfig.AllowedModifiers;
        if (key == 0)
            modifiers = HotkeyModifiers.None;
        return new HotkeyConfig { Key = key, Modifiers = modifiers };
    }

    private void NormalizePreset(PresetConfig preset, List<string> warnings, PresetConfig? template = null)
    {
        if (!Enum.IsDefined(typeof(CrosshairSource), preset.Source))
        {
            preset.Source = template?.Source ?? CrosshairSource.Classic;
            warnings.Add("已修正无效的准心款式");
        }

        if (!Enum.IsDefined(typeof(AdsMode), preset.AdsMode))
            preset.AdsMode = template?.AdsMode ?? AdsMode.Disabled;

        if (string.IsNullOrWhiteSpace(preset.Name))
            preset.Name = template?.Name ?? "自定义预设";
        preset.Name = preset.Name.Trim();
        if (preset.Name.Length > 80)
            preset.Name = preset.Name[..80];

        var fallbackColor = template != null
            ? ColorUtil.ParseHex(template.PrimaryColor, ColorUtil.Cyan)
            : preset.Source == CrosshairSource.Chevron ? ColorUtil.Yellow : ColorUtil.Cyan;
        if (!ColorUtil.TryParseHex(preset.PrimaryColor, out var parsed))
        {
            parsed = fallbackColor;
            warnings.Add("已修正无效的主色值");
        }
        // Black, white, cyan and bright yellow stay byte-exact. More precise rounding is irrelevant for colours.
        preset.PrimaryColor = ColorUtil.ToHex(parsed);

        if (!double.IsFinite(preset.OffsetX) || preset.OffsetX < PresetConfig.MinOffset || preset.OffsetX > PresetConfig.MaxOffset)
        {
            warnings.Add("X 偏移超出 ±300px，已限制到范围内");
        }
        if (!double.IsFinite(preset.OffsetY) || preset.OffsetY < PresetConfig.MinOffset || preset.OffsetY > PresetConfig.MaxOffset)
        {
            warnings.Add("Y 偏移超出 ±300px，已限制到范围内");
        }
        preset.OffsetX = SubpixelOffset.Normalize(preset.OffsetX);
        preset.OffsetY = SubpixelOffset.Normalize(preset.OffsetY);

        preset.ScalePercent = ClampNumber(preset.ScalePercent, PresetConfig.MinScalePercent, PresetConfig.MaxScalePercent, 100);
        preset.OpacityPercent = ClampNumber(preset.OpacityPercent, PresetConfig.MinOpacityPercent, PresetConfig.MaxOpacityPercent, 100);

        if (preset.Source == CrosshairSource.Png)
        {
            if (!AppPaths.TryResolveAsset(BaseDirectory, preset.ImagePath, out _))
            {
                warnings.Add($"预设“{preset.Name}”的 PNG 文件不存在，已改用经典十字");
                preset.Source = template?.Source ?? CrosshairSource.Classic;
                preset.ImagePath = string.Empty;
                if (template != null)
                    preset.PrimaryColor = ColorUtil.ToHex(fallbackColor);
            }
            else
            {
                preset.ImagePath = preset.ImagePath.Replace('\\', '/');
            }
        }
        else
        {
            preset.ImagePath = string.Empty;
        }
    }

    private static double ClampNumber(double value, double min, double max, double fallback)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return fallback;
        return Math.Clamp(value, min, max);
    }

    public SaveResult Save(AppConfig config)
    {
        lock (_saveGate)
        {
            try
            {
                Directory.CreateDirectory(BaseDirectory);
                var json = JsonSerializer.Serialize(config, _jsonOptions);
                var temp = ConfigPath + ".tmp";
                File.WriteAllText(temp, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                File.Move(temp, ConfigPath, overwrite: true);
                return new SaveResult(true, null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                return new SaveResult(false, ex.Message);
            }
        }
    }

    /// <summary>Validates a PNG, copies it into Assets/ under a safe generated name and returns its relative path.</summary>
    public ImportPngResult ImportPng(string sourcePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
                return new ImportPngResult(false, null, "找不到所选文件。", 0, 0);
            if (!string.Equals(Path.GetExtension(sourcePath), ".png", StringComparison.OrdinalIgnoreCase))
                return new ImportPngResult(false, null, "请选择 .png 图片（需自带 Alpha 透明通道）。", 0, 0);
            var info = new FileInfo(sourcePath);
            if (info.Length <= 0 || info.Length > 64L * 1024 * 1024)
                return new ImportPngResult(false, null, "PNG 文件为空或超过 64 MB。", 0, 0);

            var bytes = File.ReadAllBytes(sourcePath);
            var signature = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
            if (bytes.Length < signature.Length || !bytes.AsSpan(0, signature.Length).SequenceEqual(signature))
                return new ImportPngResult(false, null, "文件内容不是有效的 PNG。", 0, 0);

            int width, height;
            using (var stream = new MemoryStream(bytes, writable: false))
            using (var image = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: true))
            {
                if (image.RawFormat.Guid != ImageFormat.Png.Guid)
                    return new ImportPngResult(false, null, "文件不是 PNG 格式。", 0, 0);
                width = image.Width;
                height = image.Height;
            }

            if (width < 1 || height < 1 || width > PresetConfig.MaxPngSide || height > PresetConfig.MaxPngSide)
            {
                return new ImportPngResult(
                    false,
                    null,
                    $"PNG 尺寸为 {width}×{height}px，单边不能超过 {PresetConfig.MaxPngSide}px。请先裁切或缩放后再导入。",
                    width,
                    height);
            }

            Directory.CreateDirectory(AssetsDirectory);
            var fileName = $"custom-{Guid.NewGuid():N}.png";
            File.WriteAllBytes(Path.Combine(AssetsDirectory, fileName), bytes);
            return new ImportPngResult(true, "Assets/" + fileName, null, width, height);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OutOfMemoryException or ArgumentException or ExternalException)
        {
            return new ImportPngResult(false, null, "PNG 读取失败：" + ex.Message, 0, 0);
        }
    }
}
