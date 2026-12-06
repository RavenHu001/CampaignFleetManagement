using System;
using System.Collections.Generic;
using System.Globalization;
using Il2CppInterop.Runtime;
using Il2Cpp;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace CampaignFleetManagement;

/// <summary>大地图面板的 UGUI 控件。所有尺寸使用 1920×1080 参考画布上的左上角坐标。</summary>
internal class MapPanelSurface
{
    internal const float Width = 1920, Height = 1080;
    internal const float ReferencePixelsPerUnit = 100;
    internal static readonly Color Panel = new(.050f, .090f, .118f, .98f);
    internal static readonly Color Cell = new(.112f, .166f, .207f);
    internal static readonly Color Active = new(.058f, .302f, .316f);
    internal static readonly Color Warning = new(.480f, .192f, .145f);
    internal static readonly Color Ink = new(.950f, .964f, .952f);
    internal static readonly Color Muted = new(.695f, .775f, .800f);
    internal static readonly Color Accent = new(.388f, .860f, .766f);
    internal static readonly Color Line = new(.252f, .331f, .361f);
    internal static readonly Color ControlFill = new(.175f, .247f, .276f);
    internal static Color FleetTint(FleetViewFilter filter) => filter == FleetViewFilter.Submarine
        ? new(.66f, .72f, 1f) : Accent;

    internal void DrawFleetFilterStrip(Rect bounds, FleetViewFilter filter)
    {
        if (filter != FleetViewFilter.All)
            Draw(new Rect(bounds.x + 1, bounds.y + 1, 4, bounds.height - 2), FleetTint(filter), raycast: false);
    }
    protected readonly RectTransform _root;
    private readonly TMP_FontAsset _font;
    private readonly List<(Image Image, string Slot, Color? Fallback)> _themeImages = new();
    private readonly System.Collections.Generic.List<Tile> _tiles = new();
    private readonly Dictionary<(string Text, int Size, int Width, bool Bold, int Lines), (string Text, bool Truncated)> _fittedLabels = new();
    private int _used;
    private RectTransform? _clipRoot;
    private Rect? _clipBounds;
    internal readonly TMP_InputField Search;

    // 菜单临时收起时保留已分配的行控件。只有第一次打开和超过上次使用量时才创建 Unity 对象。
    private sealed class Tile
    {
        internal readonly RectTransform Rect;
        internal readonly Image Background;
        internal TextMeshProUGUI? Label;
        internal ThemeGraphic? Graphic;
        internal bool Clipped, Rotated;

        internal Tile(RectTransform rect)
        {
            Rect = rect;
            Background = rect.gameObject.AddComponent<Image>();
        }
    }

    internal MapPanelSurface(string name, int sortingOrder, string searchHint)
    {
        // 当前游戏裁剪掉了创建系统字体的托管入口。优先复用地图 HUD 的 TMP 字体及其
        // 回退字库；其他语言的 HUD 可能用西文字体，因此再在已加载的 TMP 字库中找汉字。
        _font = FindFont();
        var root = new GameObject(name, Il2CppType.Of<RectTransform>());
        try
        {
            root.SetActive(false);
            _root = root.transform.Cast<RectTransform>();
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            var scale = root.AddComponent<CanvasScaler>();
            scale.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scale.referenceResolution = new Vector2(Width, Height);
            scale.matchWidthOrHeight = .5f;
            scale.referencePixelsPerUnit = ReferencePixelsPerUnit;
            root.AddComponent<GraphicRaycaster>();
            Search = MakeInput("ShipSearch", searchHint, "input.search.background");
        }
        catch
        {
            // 构造器抛出时控制器拿不到本实例。直接回收根节点和已建立的所有控件，
            // 即使之后重试，屏幕上也不会残留吞掉地图输入的画布。
            root.SetActive(false);
            Object.Destroy(root);
            throw;
        }
    }

    internal static TMP_FontAsset FindFont(GameObject? preferred = null)
    {
        var hud = preferred ? preferred : G.ui?.WorldMapWindow;
        var label = hud ? hud!.GetComponentInChildren<TMP_Text>(true) : null;
        var hudFont = label ? label!.font : null;
        if (SupportsRoster(hudFont)) return hudFont!;
        var loaded = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
        foreach (var font in loaded)
            if (SupportsRoster(font)) return font;
        // 项目默认字体还可通过 TMP 的全局 fallback 表补字。没有 HUD 标签时也可建栏。
        var fallback = hudFont ? hudFont : TMP_Settings.defaultFontAsset;
        return fallback ? fallback! : throw new System.InvalidOperationException("战役地图的文字资源尚未就绪。");
    }

    private static bool SupportsRoster(TMP_FontAsset? font) =>
        font && font!.HasCharacter('舰', true, true) && font.HasCharacter('队', true, true);

    internal bool Alive => _root;
    internal void SetVisible(bool visible)
    {
        if (_root && _root.gameObject.activeSelf != visible) _root.gameObject.SetActive(visible);
    }

    internal static RectTransform Child(Transform parent, string name)
    {
        var node = new GameObject(name, Il2CppType.Of<RectTransform>());
        var rect = node.transform.Cast<RectTransform>();
        rect.SetParent(parent, false);
        return rect;
    }

    internal static void Place(RectTransform rect, Rect area)
    {
        rect.anchorMin = new Vector2(area.xMin / Width, 1 - area.yMax / Height);
        rect.anchorMax = new Vector2(area.xMax / Width, 1 - area.yMin / Height);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    protected TextMeshProUGUI AddLabel(RectTransform rect, string name) => AddLabel(rect, name, _font);

    internal static TextMeshProUGUI AddLabel(RectTransform rect, string name, TMP_FontAsset font)
    {
        var child = Child(rect, name);
        child.anchorMin = Vector2.zero;
        child.anchorMax = Vector2.one;
        child.offsetMin = new Vector2(4, 0);
        child.offsetMax = new Vector2(-4, 0);
        var label = child.gameObject.AddComponent<TextMeshProUGUI>();
        label.font = font;
        label.color = Ink;
        label.richText = false; // 玩家可在舰名中使用括号、尖括号或其他普通文本。
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.enableWordWrapping = false;
        // Truncate 在部分战役字体上会因整行的排版高度而把该行全部删除。保留文字网格，
        // 仅由父 RectMask2D 裁出边界，既能显示舰名，又不会让长名称盖到邻接列。
        label.overflowMode = TextOverflowModes.Overflow;
        label.raycastTarget = false;
        return label;
    }

    internal TMP_InputField MakeInput(string name, string hint, string slot)
    {
        var rect = Child(_root, name);
        var image = rect.gameObject.AddComponent<Image>();
        BindThemeImage(image, slot, new Color(.165f, .222f, .252f));
        var viewport = Child(rect, "Text Area");
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = viewport.offsetMax = Vector2.zero;
        viewport.gameObject.AddComponent<RectMask2D>();
        var text = AddLabel(viewport, "Value");
        text.fontSize = 16;
        var placeholder = AddLabel(viewport, "Placeholder");
        placeholder.fontSize = 15;
        placeholder.color = new Color(.66f,.73f,.76f);
        placeholder.text = hint;
        var field = rect.gameObject.AddComponent<TMP_InputField>();
        field.targetGraphic = image;
        field.textViewport = viewport;
        field.textComponent = text;
        field.placeholder = placeholder;
        field.lineType = TMP_InputField.LineType.SingleLine;
        field.characterLimit = 80;
        rect.gameObject.SetActive(false);
        return field;
    }

    internal void Input(TMP_InputField field, Rect area, string? slot = null)
    {
        // 输入控件始终复用。光标、中文 IME 和未结束的组合输入不受其他行刷新影响。
        if (slot != null)
        {
            var image = field.targetGraphic.Cast<Image>();
            int index = _themeImages.FindIndex(binding => binding.Image == image);
            if (index >= 0 && _themeImages[index].Slot != slot)
            {
                var binding = _themeImages[index];
                _themeImages[index] = (image, slot, binding.Fallback);
                PaintThemeImage(image, Theme(slot), binding.Fallback);
            }
        }
        var rect = field.transform.Cast<RectTransform>();
        Place(rect, area);
        rect.SetAsLastSibling();
        field.gameObject.SetActive(true);
    }

    internal void Begin()
    {
        _used = 0;
        _clipBounds = null;
    }

    internal void BeginClip(Rect bounds)
    {
        // 视口只提供裁切，复用槽会按本次绘制移进或移出它。固定在视口外的按钮和滚动条
        // 仍挂在画布根节点，面板另外登记与实际可见矩形一致的命中范围。
        if (!_clipRoot)
        {
            _clipRoot = Child(_root, "PanelViewport");
            _clipRoot.gameObject.AddComponent<RectMask2D>();
        }
        _clipBounds = bounds;
        Place(_clipRoot!, bounds);
        _clipRoot!.SetAsLastSibling();
    }

    internal void EndClip() => _clipBounds = null;

    internal static ThemeGraphic? Theme(string id) => Mod.Instance?.Themes?.Find(id);

    // 返回底纹或立绘是否实际绘制，供调用方将随底纹变化的标签改成透明底。
    internal bool Frame(Rect bounds, string? theme = null, Color? fill = null, Color? edge = null, string borderVariant = "",
        Rect? portraitBounds = null, bool raycast = true)
    {
        var background = theme == null ? null : Theme(theme + ".background");
        var border = theme == null ? null : Theme(theme + ".border" + borderVariant);
        bool themedFill = background.HasValue;
        Draw(bounds, border.HasValue ? Color.clear : edge ?? Line, raycast: raycast);
        Draw(Inset(bounds, 1), background.HasValue ? Color.white : fill ?? Panel, raycast: raycast, graphic: background);
        if (theme != null && portraitBounds is { } portraitRect && Theme(theme + ".portrait") is { } portrait)
        {
            Draw(portraitRect, Color.white, raycast: false, graphic: portrait);
            themedFill = true;
        }
        if (border.HasValue) Draw(bounds, Color.white, raycast: false, graphic: border);
        return themedFill;
    }

    // 用于普通文字层与背景同色的行和信息格。主题素材存在时让文字层透出底图。
    internal Color DrawBackground(Rect bounds, Color fill, string theme)
    {
        var graphic = Theme(theme);
        Draw(bounds, graphic.HasValue ? Color.white : fill, graphic: graphic);
        return graphic.HasValue ? Color.clear : fill;
    }

    internal bool DrawSkin(Rect bounds, Color fallback, string slot, string label = "", int size = 16, bool center = false,
        Color? ink = null, bool raycast = true, bool bold = false, bool wrap = false, bool right = false, int maxLines = 0)
    {
        var graphic = Theme(slot);
        return Draw(bounds, graphic.HasValue ? Color.white : fallback, label, size, center, ink, raycast,
            bold, wrap, right, maxLines, graphic);
    }

    internal bool DrawIcon(Rect bounds, string slot, Color? tint = null)
    {
        if (Theme(slot) is not { } graphic) return false;
        Draw(bounds, tint ?? Color.white, raycast: false, graphic: graphic);
        return true;
    }

    internal void DrawIconLabel(Rect bounds, Color fill, string label, string text, string slot, int size, Color? ink = null,
        bool center = false, bool bold = false, float iconSize = 14)
    {
        if (Theme(slot) is not { } icon)
        {
            Draw(bounds, fill, label, size, center, ink: ink, bold: bold);
            return;
        }
        Draw(bounds, fill);
        Draw(new Rect(bounds.x + 4, bounds.center.y - iconSize / 2, iconSize, iconSize), Color.white, raycast: false, graphic: icon);
        Draw(new Rect(bounds.x + iconSize + 4, bounds.y, bounds.width - iconSize - 4, bounds.height), Color.clear,
            text, size, center, ink: ink, bold: bold);
    }

    internal void DrawScrollbar(PanelScroll scroll)
    {
        string slot = scroll.Horizontal ? "scroll.horizontal" : "scroll.vertical";
        DrawSkin(scroll.Bounds, Cell, slot + ".track");
        DrawSkin(Inset(scroll.Thumb, 2), Muted, slot + ".thumb", raycast: false);
    }

    internal void ButtonFace(Rect bounds, string text, bool active = false, bool enabled = true, bool danger = false,
        string? icon = null)
    {
        string state = active ? "active" : !enabled ? "disabled" : danger ? "danger" : "normal";
        var graphic = Theme("button.common." + state);
        Draw(bounds, graphic.HasValue ? Color.white : active ? Accent : Line, graphic: graphic);
        var fill = graphic.HasValue ? Color.clear : active ? Active : !enabled ? Cell : danger ? Warning : ControlFill;
        bool withIcon = icon != null && Theme(icon).HasValue;
        Draw(Inset(bounds, 1), fill, withIcon ? "" : text, 15, true, ink: enabled ? Ink : Muted, bold: active);
        if (withIcon)
            DrawIcon(new Rect(bounds.center.x - 7, bounds.center.y - 7, 14, 14), icon!, enabled ? Color.white : Muted);
    }

    internal (Rect Field, Rect Save, Rect Cancel) RenameDialog(Rect bounds, string title)
    {
        bool themed = Frame(bounds, "panel.dialog");
        float x = bounds.x + 9, y = bounds.y, width = bounds.width - 18;
        Draw(new Rect(x, y + 3, width, 28), themed ? Color.clear : Panel, title, 16, bold: true);
        float half = (width - 6) / 2;
        return (new Rect(x, y + 34, width, 34), new Rect(x, y + 76, half, 34),
            new Rect(x + half + 6, y + 76, half, 34));
    }

    internal PanelScroll? DrawVesselNames(Rect bounds, IReadOnlyList<string> names, int visible, int offset)
    {
        var track = new Rect(bounds.xMax - 12, bounds.y, 12, bounds.height);
        var scroll = PanelScroll.Create(track, names.Count, visible, offset);
        float height = bounds.height / visible;
        for (int index = 0; index < visible && offset + index < names.Count; index++)
            Draw(new Rect(bounds.x, bounds.y + index * height, bounds.width - (scroll == null ? 0 : 17), height - 4),
                Cell, names[offset + index], 14);
        return scroll;
    }

    internal static Rect Inset(Rect bounds, float margin) =>
        new(bounds.x + margin, bounds.y + margin, bounds.width - 2 * margin, bounds.height - 2 * margin);

    // 有行数限制且实际省略文字时返回 true。调用方可在此时才提供全文悬停提示。
    internal bool Draw(Rect area, Color background, string label = "", int size = 16, bool center = false,
        Color? ink = null, bool raycast = true, bool bold = false, bool wrap = false, bool right = false, int maxLines = 0,
        ThemeGraphic? graphic = null)
    {
        if (_used == _tiles.Count)
        {
            var rect = Child(_root, "FleetPanelItem");
            _tiles.Add(new Tile(rect));
        }
        var tile = _tiles[_used++];
        if (tile.Rotated)
        {
            tile.Rect.localRotation = Quaternion.identity;
            tile.Rotated = false;
        }
        if (tile.Clipped != _clipBounds.HasValue)
        {
            tile.Clipped = _clipBounds.HasValue;
            tile.Rect.SetParent(tile.Clipped ? _clipRoot! : _root, false);
        }
        tile.Rect.gameObject.SetActive(true);
        tile.Rect.SetAsLastSibling();
        // 调用方始终用画布坐标。裁切区域内保留卡片原始布局，只把坐标转换到视口。
        if (_clipBounds is { } clip)
            Place(tile.Rect, new Rect((area.x - clip.x) * Width / clip.width, (area.y - clip.y) * Height / clip.height,
                area.width * Width / clip.width, area.height * Height / clip.height));
        else Place(tile.Rect, area);
        SetGraphic(tile, graphic);
        tile.Background.color = background;
        tile.Background.raycastTarget = raycast;
        // 描边、复选框和状态条只用 Image。某个复用槽首次承载文字时才分配字网格与裁剪器。
        if (label.Length == 0)
        {
            if (tile.Label) tile.Label!.gameObject.SetActive(false);
            return false;
        }
        if (!tile.Label)
        {
            tile.Rect.gameObject.AddComponent<RectMask2D>();
            tile.Label = AddLabel(tile.Rect, "Label");
        }
        var text = tile.Label!;
        text.gameObject.SetActive(true);
        text.color = ink ?? Ink;
        text.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        text.fontSize = size;
        text.enableAutoSizing = maxLines == 0;
        text.fontSizeMin = System.Math.Max(10, size - 3);
        text.fontSizeMax = size;
        text.enableWordWrapping = wrap;
        text.alignment = right ? TextAlignmentOptions.MidlineRight
            : center ? TextAlignmentOptions.Center : TextAlignmentOptions.MidlineLeft;
        var fitted = maxLines == 0 ? (label, false) : FitLabel(text, label, size, bold, maxLines);
        text.text = fitted.Item1;
        return fitted.Item2;
    }

    private (string Text, bool Truncated) FitLabel(TextMeshProUGUI text, string label, int size, bool bold, int lines)
    {
        int width = Mathf.FloorToInt(text.rectTransform.rect.width);
        if (width <= 0) return (label, false);
        var key = (label, size, width, bold, lines);
        if (_fittedLabels.TryGetValue(key, out var saved)) return saved;

        // 手动测宽，保留原有遮罩。TMP 的 Truncate 在个别战役字体上会丢掉整行。
        // 按文字元素测量可保留代理对与组合字符。中间行优先在单词之间断开，只有末行补省略号。
        string remaining = label.Replace('\r', ' ').Replace('\n', ' ').Trim();
        var fitted = new List<string>(lines);
        bool truncated = false;
        for (int line = 0; line < lines && remaining.Length > 0; line++)
        {
            if (Fits(remaining))
            {
                fitted.Add(remaining);
                break;
            }

            string suffix = line == lines - 1 ? "…" : "";
            var starts = StringInfo.ParseCombiningCharacters(remaining);
            int low = 0, high = starts.Length - 1;
            while (low < high)
            {
                int mid = (low + high + 1) / 2;
                if (Fits(remaining[..starts[mid]].TrimEnd() + suffix)) low = mid;
                else high = mid - 1;
            }
            int cut = starts[low];
            if (suffix.Length > 0)
            {
                fitted.Add(remaining[..cut].TrimEnd() + suffix);
                truncated = true;
                break;
            }

            int wordBreak = remaining.LastIndexOf(' ', cut);
            if (wordBreak >= cut / 2 && wordBreak > 0) cut = wordBreak;
            if (cut == 0) cut = starts.Length > 1 ? starts[1] : remaining.Length;
            fitted.Add(remaining[..cut].TrimEnd());
            remaining = remaining[cut..].TrimStart();
        }

        if (_fittedLabels.Count >= 512) _fittedLabels.Clear();
        return _fittedLabels[key] = (string.Join("\n", fitted), truncated);

        bool Fits(string value) => text.GetPreferredValues(value).x <= width;
    }

    internal void MapSegment(Vector2 from, Vector2 to, Color color, ThemeGraphic? graphic = null)
    {
        var delta = to - from;
        var adjusted = new Vector2(delta.x, delta.y * (Screen.height / Height) / (Screen.width / Width));
        float length = adjusted.magnitude;
        if (length < 1) return;
        var middle = (from + to) * .5f;
        Draw(new Rect(middle.x - length * .5f, middle.y - 1, length, 2),
            graphic.HasValue ? Color.white : color, raycast: false, graphic: graphic);
        var tile = _tiles[_used - 1];
        tile.Rect.localRotation = Quaternion.Euler(0, 0, -Mathf.Atan2(adjusted.y, adjusted.x) * Mathf.Rad2Deg);
        tile.Rotated = true;
    }

    internal virtual void End()
    {
        for (int i = _used; i < _tiles.Count; i++) _tiles[i].Rect.gameObject.SetActive(false);
    }

    internal void ClearTheme()
    {
        if (!_root) return;
        foreach (var tile in _tiles) SetGraphic(tile, null);
        foreach (var (image, _, fallback) in _themeImages)
            if (image) PaintThemeImage(image, null, fallback);
    }

    internal void RefreshTheme()
    {
        ClearTheme();
        foreach (var (image, slot, fallback) in _themeImages)
            if (image) PaintThemeImage(image, Theme(slot), fallback);
    }

    protected void BindThemeImage(Image image, string slot, Color? fallback = null)
    {
        _themeImages.Add((image, slot, fallback));
        PaintThemeImage(image, Theme(slot), fallback);
    }

    private static void PaintThemeImage(Image image, ThemeGraphic? graphic, Color? fallback)
    {
        ApplyGraphic(image, graphic);
        if (fallback.HasValue) image.color = graphic.HasValue ? Color.white : fallback.Value;
    }

    private static void SetGraphic(Tile tile, ThemeGraphic? graphic)
    {
        if (tile.Graphic == graphic) return;
        ApplyGraphic(tile.Background, graphic);
        tile.Graphic = graphic;
    }

    internal static void ApplyGraphic(Image image, ThemeGraphic? graphic)
    {
        image.sprite = graphic?.Sprite;
        image.type = graphic is { Sliced: true } ? Image.Type.Sliced : Image.Type.Simple;
        image.preserveAspect = graphic is { PreserveAspect: true };
        image.fillCenter = graphic is not { FillCenter: false };
    }

    internal static Rect ScreenBounds(RectTransform rect)
    {
        var canvas = rect.GetComponentInParent<Canvas>();
        var camera = canvas && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        var area = rect.rect;
        Vector2 Corner(float x, float y) => FromScreen(RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(x, y, 0)));
        var a = Corner(area.xMin, area.yMin);
        var b = Corner(area.xMin, area.yMax);
        var c = Corner(area.xMax, area.yMin);
        var d = Corner(area.xMax, area.yMax);
        var min = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d));
        var max = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));
        return Rect.MinMaxRect(Mathf.Round(min.x), Mathf.Round(min.y), Mathf.Round(max.x), Mathf.Round(max.y));
    }

    internal static Vector2 Pointer()
    {
        var p = UnityEngine.Input.mousePosition;
        return FromScreen(p);
    }

    internal static Vector2 FromScreen(Vector2 point) => new(point.x * Width / Mathf.Max(1, Screen.width),
        (Screen.height - point.y) * Height / Mathf.Max(1, Screen.height));

    internal void Dispose()
    {
        if (!_root) return;
        ClearTheme();
        Object.Destroy(_root.gameObject);
    }
}
