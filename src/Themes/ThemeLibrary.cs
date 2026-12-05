using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MelonLoader;
using MelonLoader.Utils;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CampaignFleetManagement;

internal sealed class ThemeLibrary : IDisposable
{
    private readonly string _root = Path.Combine(MelonEnvironment.ModsDirectory, "CampaignFleetManagement", "Themes");
    private readonly MelonPreferences_Category _preferences;
    private readonly MelonPreferences_Entry<string> _selection;
    private readonly MelonLogger.Instance _log;
    private ThemeImages _current = new();
    private ThemeImages? _candidate;
    private Queue<ThemeAsset>? _assets;
    private string? _requested;
    private string _loading = "";
    private bool _saveSelection;
    private int _skipped;

    internal ThemeLibrary(MelonPreferences_Category preferences, MelonLogger.Instance log)
    {
        _preferences = preferences;
        _selection = preferences.CreateEntry("Theme", "", description: "Fleet interface theme selected from the title screen.");
        _log = log;
        if (!string.IsNullOrEmpty(_selection.Value)) _requested = _selection.Value;
    }

    internal string Current { get; private set; } = "";
    internal bool Busy => _requested != null || _candidate != null;
    internal string Status { get; private set; } = "";
    internal int Revision { get; private set; }
    internal ThemeGraphic? Find(string id) => _current.Find(id);

    internal string[] Discover()
    {
        try
        {
            if (!Directory.Exists(_root)) return Array.Empty<string>();
            return Directory.EnumerateDirectories(_root)
                .Where(folder => (File.GetAttributes(folder) & FileAttributes.ReparsePoint) == 0
                    && File.Exists(Path.Combine(folder, "theme.json")))
                .Select(Path.GetFileName)
                .OfType<string>()
                .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
        }
        catch (Exception error) when (ThemeAsset.IsFileError(error))
        {
            SetStatus(PortPickerUi.Text("无法读取主题目录。", "Could not read the themes folder."));
            _log.Warning($"Could not list fleet themes: {error.Message}");
            return Array.Empty<string>();
        }
    }

    internal void Request(string folder)
    {
        if (Busy) return;
        _requested = folder;
        _saveSelection = true;
        SetStatus(PortPickerUi.Text("正在加载主题…", "Loading theme…"));
    }

    // 由 Mod 在游戏线程推进。每帧最多解码一张 PNG，整套准备好后才替换当前资源。
    internal ThemeImages? Update()
    {
        if (_requested is { } requested)
        {
            _requested = null;
            _loading = requested;
            _skipped = 0;
            if (_loading.Length == 0) return Publish(new ThemeImages());
            try
            {
                _assets = new Queue<ThemeAsset>(ThemeAsset.ReadManifest(_root, _loading, Skip));
                _candidate = new ThemeImages();
                SetStatus(PortPickerUi.Text("正在加载主题…", "Loading theme…"));
            }
            catch (Exception error) when (ThemeAsset.IsFileError(error) || error is JsonException or FormatException)
            {
                SetStatus(PortPickerUi.Text("主题加载失败。请检查 theme.json 和主题目录。",
                    "Theme could not be loaded. Check theme.json and the theme folder."));
                _log.Warning($"Could not load fleet theme '{_loading}': {error.Message}");
                _saveSelection = false;
                return null;
            }
        }

        if (_candidate == null || _assets == null) return null;
        if (_assets.TryDequeue(out var asset))
        {
            try { _candidate.Add(asset); }
            catch (Exception error) { Skip(asset.Id, error.Message); }
            if (_assets.Count > 0) return null;
        }

        var ready = _candidate;
        _candidate = null;
        _assets = null;
        return Publish(ready);
    }

    private ThemeImages Publish(ThemeImages ready)
    {
        var previous = _current;
        _current = ready;
        Current = _loading;
        SetStatus(_skipped > 0
            ? PortPickerUi.Text("主题已应用，部分贴图使用默认样式。", "Theme applied with some default textures.")
            : PortPickerUi.Text("已应用。", "Applied."));
        _log.Msg($"Fleet theme applied: {(Current.Length == 0 ? "(default)" : Current)} ({ready.Count} textures, {_skipped} skipped).");
        if (_saveSelection)
        {
            try
            {
                _selection.Value = Current;
                _preferences.SaveToFile(false);
            }
            catch (Exception error)
            {
                SetStatus(PortPickerUi.Text("主题已应用，但未能保存选择。", "Theme applied. The choice could not be saved."));
                _log.Warning($"Could not save fleet theme preference: {error.Message}");
            }
        }
        _saveSelection = false;
        return previous;
    }

    private void SetStatus(string value)
    {
        Status = value;
        Revision++;
    }

    private void Skip(string id, string error)
    {
        _skipped++;
        _log.Warning($"Fleet theme '{_loading}' skipped '{id}': {error}");
    }

    public void Dispose()
    {
        _candidate?.Dispose();
        _current.Dispose();
    }
}

internal sealed class ThemeImages : IDisposable
{
    private const long PixelBudget = 16L * 1024 * 1024;
    private readonly Dictionary<string, ThemeGraphic> _graphics = new(StringComparer.Ordinal);
    private long _pixels;

    internal int Count => _graphics.Count;
    internal ThemeGraphic? Find(string id) => _graphics.TryGetValue(id, out var graphic) ? graphic : null;

    internal void Add(ThemeAsset asset)
    {
        var bytes = ThemeAsset.ReadFile(asset.Path, 16 * 1024 * 1024);
        var (width, height) = asset.ValidatePng(bytes);
        long pixels = (long)width * height;
        if (_pixels + pixels > PixelBudget) throw new FormatException("The theme exceeds its texture pixel budget.");
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        Sprite? sprite = null;
        try
        {
            // 标题页加载的资源要跨越原版载入战役时的 UnloadUnusedAssets。
            texture.hideFlags = HideFlags.DontUnloadUnusedAsset;
            var data = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>(bytes);
            if (!ImageConversion.LoadImage(texture, data, true) || texture.width != width || texture.height != height)
                throw new FormatException("PNG decoding failed.");
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            sprite = Sprite.Create(texture, new Rect(0, 0, width, height), new Vector2(.5f, .5f),
                MapPanelSurface.ReferencePixelsPerUnit * asset.Scale, 0, SpriteMeshType.FullRect, asset.Border);
            if (!sprite) throw new InvalidOperationException("Unity did not create a sprite.");
            sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
            sprite.name = $"CFM_{asset.Id}";
            _graphics.Add(asset.Id, new ThemeGraphic(sprite, asset.Border != Vector4.zero,
                asset.Kind == ThemeAssetKind.Icon, asset.Kind != ThemeAssetKind.Border));
            _pixels += pixels;
        }
        catch
        {
            if (sprite) Object.Destroy(sprite);
            Object.Destroy(texture);
            throw;
        }
    }

    public void Dispose()
    {
        foreach (var graphic in _graphics.Values)
        {
            var sprite = graphic.Sprite;
            if (!sprite) continue;
            var texture = sprite.texture;
            Object.Destroy(sprite);
            if (texture) Object.Destroy(texture);
        }
        _graphics.Clear();
    }
}

internal readonly record struct ThemeGraphic(Sprite Sprite, bool Sliced, bool PreserveAspect, bool FillCenter);
