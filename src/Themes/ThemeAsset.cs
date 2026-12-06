using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using UnityEngine;

namespace CampaignFleetManagement;

internal enum ThemeAssetKind { Background, Border, Button, Icon }

internal sealed record ThemeAsset(string Id, string Path, int Scale, Vector4 Border, ThemeAssetKind Kind)
{
    private static readonly byte[] PngHeader = { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82 };

    private static readonly Dictionary<string, ThemeAssetKind> Slots = new(StringComparer.Ordinal)
    {
        ["fleet.card.background"] = ThemeAssetKind.Background,
        ["fleet.card.border.normal"] = ThemeAssetKind.Border,
        ["fleet.card.border.selected"] = ThemeAssetKind.Border,
        ["fleet.card.border.drop-allowed"] = ThemeAssetKind.Border,
        ["fleet.card.border.drop-denied"] = ThemeAssetKind.Border,
        ["fleet.card.portrait"] = ThemeAssetKind.Icon,
        ["roster.in-service.background"] = ThemeAssetKind.Background,
        ["roster.in-service.border"] = ThemeAssetKind.Border,
        ["roster.construction.background"] = ThemeAssetKind.Background,
        ["roster.construction.border"] = ThemeAssetKind.Border,
        ["roster.detail.background"] = ThemeAssetKind.Background,
        ["roster.detail.border"] = ThemeAssetKind.Border,
        ["roster.detail.portrait"] = ThemeAssetKind.Icon,
        ["roster.row.background.normal"] = ThemeAssetKind.Background,
        ["roster.row.background.selected"] = ThemeAssetKind.Background,
        ["fleet.dock.background"] = ThemeAssetKind.Background,
        ["fleet.dock.border"] = ThemeAssetKind.Border,
        ["fleet.creation.background"] = ThemeAssetKind.Background,
        ["fleet.creation.border"] = ThemeAssetKind.Border,
        ["fleet.creation.portrait"] = ThemeAssetKind.Icon,
        ["command.bar.background"] = ThemeAssetKind.Background,
        ["command.bar.border"] = ThemeAssetKind.Border,
        ["command.info.background.normal"] = ThemeAssetKind.Background,
        ["command.info.background.warning"] = ThemeAssetKind.Background,
        ["button.common.normal"] = ThemeAssetKind.Button,
        ["button.common.active"] = ThemeAssetKind.Button,
        ["button.common.disabled"] = ThemeAssetKind.Button,
        ["button.common.danger"] = ThemeAssetKind.Button,
        ["button.command.normal"] = ThemeAssetKind.Button,
        ["button.command.active"] = ThemeAssetKind.Button,
        ["button.command.disabled"] = ThemeAssetKind.Button,
        ["button.command.warning"] = ThemeAssetKind.Button,
        ["button.create-fleet.normal"] = ThemeAssetKind.Button,
        ["button.create-fleet.active"] = ThemeAssetKind.Button,
        ["button.create-fleet.drop-allowed"] = ThemeAssetKind.Button,
        ["button.create-fleet.drop-denied"] = ThemeAssetKind.Button,
        ["icon.role.collapsed"] = ThemeAssetKind.Icon,
        ["icon.role.expanded"] = ThemeAssetKind.Icon,
        ["icon.map.destination"] = ThemeAssetKind.Icon,
        ["command.page.background"] = ThemeAssetKind.Background,
        ["command.empty.background"] = ThemeAssetKind.Background,
        ["command.metric.background.normal"] = ThemeAssetKind.Background,
        ["command.metric.background.active"] = ThemeAssetKind.Background,
        ["command.metric.background.warning"] = ThemeAssetKind.Background,
        ["command.table.header"] = ThemeAssetKind.Background,
        ["command.table.row"] = ThemeAssetKind.Background,
        ["command.roles.group"] = ThemeAssetKind.Background,
        ["command.roles.member"] = ThemeAssetKind.Background,
        ["command.result.background"] = ThemeAssetKind.Background,
        ["panel.menu.background"] = ThemeAssetKind.Background,
        ["panel.dialog.background"] = ThemeAssetKind.Background,
        ["panel.tooltip.background"] = ThemeAssetKind.Background,
        ["input.search.background"] = ThemeAssetKind.Background,
        ["input.rename.background"] = ThemeAssetKind.Background,
        ["input.creation.background"] = ThemeAssetKind.Background,
        ["roster.status.port"] = ThemeAssetKind.Background,
        ["roster.status.sea"] = ThemeAssetKind.Background,
        ["roster.summary.background"] = ThemeAssetKind.Background,
        ["scroll.horizontal.track"] = ThemeAssetKind.Background,
        ["scroll.horizontal.thumb"] = ThemeAssetKind.Background,
        ["scroll.vertical.track"] = ThemeAssetKind.Background,
        ["scroll.vertical.thumb"] = ThemeAssetKind.Background,
        ["bar.capacity.track"] = ThemeAssetKind.Background,
        ["bar.capacity.fill.normal"] = ThemeAssetKind.Background,
        ["bar.capacity.fill.warning"] = ThemeAssetKind.Background,
        ["drag.insertion.line"] = ThemeAssetKind.Background,
        ["drag.insertion.cap"] = ThemeAssetKind.Background,
        ["drag.preview.background"] = ThemeAssetKind.Background,
        ["drag.preview.stripe"] = ThemeAssetKind.Background,
        ["map.split.range"] = ThemeAssetKind.Background,
        ["map.split.allocation.background"] = ThemeAssetKind.Background,
        ["map.split.allocation.warning"] = ThemeAssetKind.Background,
        ["map.split.hover.background"] = ThemeAssetKind.Background,
        ["map.port-picker.banner"] = ThemeAssetKind.Background,
        ["command.page.border"] = ThemeAssetKind.Border,
        ["command.result.border"] = ThemeAssetKind.Border,
        ["panel.menu.border"] = ThemeAssetKind.Border,
        ["panel.dialog.border"] = ThemeAssetKind.Border,
        ["panel.tooltip.border"] = ThemeAssetKind.Border,
        ["button.fleet-filter.normal"] = ThemeAssetKind.Button,
        ["button.fleet-filter.active"] = ThemeAssetKind.Button,
        ["button.port-picker.normal"] = ThemeAssetKind.Button,
        ["icon.fleet.surface"] = ThemeAssetKind.Icon,
        ["icon.fleet.submarine"] = ThemeAssetKind.Icon,
        ["icon.fleet.pool"] = ThemeAssetKind.Icon,
        ["icon.control.close"] = ThemeAssetKind.Icon,
        ["icon.control.remove"] = ThemeAssetKind.Icon,
        ["icon.create-fleet"] = ThemeAssetKind.Icon,
        ["icon.roster.flagship"] = ThemeAssetKind.Icon,
        ["icon.roster.commander"] = ThemeAssetKind.Icon,
        ["icon.fleet.repair"] = ThemeAssetKind.Icon,
        ["icon.map.port-candidate"] = ThemeAssetKind.Icon,
    };

    internal static List<ThemeAsset> ReadManifest(string root, string folder, Action<string, string> skip)
    {
        if (folder is "." or ".." || folder.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
            throw new FormatException("A theme must be identified by its folder name.");
        var directory = System.IO.Path.Combine(root, folder);
        var manifest = Resolve(directory, "theme.json");
        using var json = JsonDocument.Parse(ReadFile(manifest, 256 * 1024));
        var top = json.RootElement;
        if (top.ValueKind != JsonValueKind.Object || !top.TryGetProperty("schemaVersion", out var version)
            || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int schema) || schema != 1)
            throw new FormatException("Expected theme schema version 1.");
        if (!top.TryGetProperty("assets", out var entries) || entries.ValueKind != JsonValueKind.Object)
            throw new FormatException("Expected an assets object.");
        var assets = new List<ThemeAsset>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries.EnumerateObject())
        {
            if (!Slots.TryGetValue(entry.Name, out var kind)) continue;
            if (!seen.Add(entry.Name)) throw new FormatException($"Duplicate asset ID '{entry.Name}'.");
            try { assets.Add(ReadAsset(directory, entry.Name, entry.Value, kind)); }
            catch (Exception error) when (IsFileError(error) || error is FormatException)
            { skip(entry.Name, error.Message); }
        }
        return assets;
    }

    private static ThemeAsset ReadAsset(string directory, string id, JsonElement entry, ThemeAssetKind kind)
    {
        if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("file", out var file)
            || file.ValueKind != JsonValueKind.String || file.GetString() is not { Length: > 0 } name
            || !name.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("Expected a relative PNG filename.");
        int scale = entry.TryGetProperty("scale", out _) ? ReadNonnegative(entry, "scale") : 1;
        if (scale is not (1 or 2)) throw new FormatException("Scale must be 1 or 2.");
        Vector4 border = Vector4.zero;
        if (entry.TryGetProperty("borderPx", out var edges))
        {
            if (edges.ValueKind != JsonValueKind.Object) throw new FormatException("Expected a borderPx object.");
            border = new Vector4(ReadNonnegative(edges, "left"), ReadNonnegative(edges, "bottom"),
                ReadNonnegative(edges, "right"), ReadNonnegative(edges, "top"));
        }
        if (kind is ThemeAssetKind.Border or ThemeAssetKind.Button && border == Vector4.zero)
            throw new FormatException("This texture requires nine-slice borders.");
        if (kind == ThemeAssetKind.Icon && border != Vector4.zero)
            throw new FormatException("Icon textures use their original aspect ratio.");
        return new ThemeAsset(id, Resolve(directory, name), scale, border, kind);
    }

    private static int ReadNonnegative(JsonElement entry, string key)
    {
        if (entry.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out int result) && result >= 0) return result;
        throw new FormatException($"Expected a nonnegative integer for '{key}'.");
    }

    private static string Resolve(string directory, string filename)
    {
        if (System.IO.Path.IsPathRooted(filename))
            throw new FormatException("Asset paths must be relative to the theme folder.");
        string path = System.IO.Path.GetFullPath(filename, directory);
        string relative = System.IO.Path.GetRelativePath(directory, path);
        char separator = System.IO.Path.DirectorySeparatorChar;
        if (relative == ".." || relative.StartsWith(".." + separator, StringComparison.Ordinal)
            || System.IO.Path.IsPathRooted(relative))
            throw new FormatException("Asset path is outside the theme folder.");
        string child = directory;
        CheckLink(child);
        foreach (var part in relative.Split(separator))
        {
            child = System.IO.Path.Combine(child, part);
            CheckLink(child);
        }
        return path;

        static void CheckLink(string part)
        {
            if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0)
                throw new FormatException("Linked files or directories are outside the theme asset format.");
        }
    }

    internal static byte[] ReadFile(string filename, int limit)
    {
        using var file = new FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length > limit) throw new FormatException("Theme file exceeds the size limit.");
        using var reader = new BinaryReader(file);
        return reader.ReadBytes((int)file.Length);
    }

    internal (int Width, int Height) ValidatePng(byte[] data)
    {
        if (data.Length < 33 || !data.AsSpan(0, PngHeader.Length).SequenceEqual(PngHeader))
            throw new FormatException("Invalid PNG header.");
        int width = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16, 4));
        int height = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(20, 4));
        if (width is <= 0 or > 4096 || height is <= 0 or > 4096)
            throw new FormatException("PNG dimensions must be between 1 and 4096 pixels.");
        if (Border.x + Border.z >= width || Border.y + Border.w >= height)
            throw new FormatException("Nine-slice margins leave no center.");
        return (width, height);
    }

    internal static bool IsFileError(Exception error) =>
        error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;
}
