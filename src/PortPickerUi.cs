using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using LegacyText = UnityEngine.UI.Text;

namespace CampaignFleetManagement;

/// <summary>管理选港入口、地图上的候选标记和提示，并在离开模式时移除临时界面对象。</summary>
internal sealed class PortPickerUi
{
    private Button? _originalButton;
    private Button? _mapButton;
    private TMP_Text? _mapLabel;
    private LegacyText? _legacyMapLabel;
    private readonly List<GameObject> _markers = new();
    private TMP_FontAsset? _tmpFont;
    private Font? _legacyFont;
    private GameObject? _statusCanvas;
    private TMP_Text? _tmpStatus;
    private LegacyText? _legacyStatus;
    private float _hideStatusAt;
    private FleetMapView? _fleetMap;

    // 临时显示地图期间的界面快照。舰队页或潜艇页的根节点保持激活，原版保留选中行和滚动位置。
    private sealed class FleetMapView
    {
        private readonly GameObject _fleetRoot;
        private readonly CanvasGroup _group;
        private readonly bool _addedGroup;
        private readonly float _alpha;
        private readonly bool _interactable;
        private readonly bool _blocksRaycasts;
        private readonly GameObject? _revealedWindow;

        internal FleetMapView(GameObject fleetRoot, GameObject? revealedWindow)
        {
            _fleetRoot = fleetRoot;
            // 原版可能已经有 CanvasGroup。记录原值和组件归属，退出时只销毁本次添加的组件。
            var group = fleetRoot.GetComponent<CanvasGroup>();
            _addedGroup = !group;
            _group = group ? group : fleetRoot.AddComponent<CanvasGroup>();
            _alpha = _group.alpha;
            _interactable = _group.interactable;
            _blocksRaycasts = _group.blocksRaycasts;
            _revealedWindow = revealedWindow;
        }

        internal void Show()
        {
            // alpha 负责隐藏面板。另行禁用交互和射线阻挡，让鼠标实际命中下方的原版港旗。
            _group.alpha = 0;
            _group.interactable = false;
            _group.blocksRaycasts = false;
            if (_revealedWindow)
                _revealedWindow!.SetActive(true);
        }

        // 根节点被替换或隐藏标记失效时，控制器会取消会话并清理视图。
        internal bool Matches(GameObject root) =>
            _fleetRoot && _fleetRoot == root && root.activeInHierarchy && _group
            && _group.alpha == 0 && !_group.interactable && !_group.blocksRaycasts;

        internal void Restore()
        {
            // 只有由本次会话激活的地图窗口需要复原。原先已激活的地图不在快照中。
            if (_revealedWindow)
                _revealedWindow!.SetActive(false);
            if (!_group)
                return;

            _group.alpha = _alpha;
            _group.interactable = _interactable;
            _group.blocksRaycasts = _blocksRaycasts;
            if (_addedGroup)
                Object.Destroy(_group);
        }
    }

    internal static string Text(string chinese, string english)
    {
        var language = LocalizeManager.CurrentLanguage;
        return language != null && (language.Contains("Chinese", StringComparison.OrdinalIgnoreCase)
            || language.Contains("中文", StringComparison.Ordinal)) ? chinese : english;
    }

    internal void ShowEntry(Button original, Action enter)
    {
        if (_mapButton == null || !_mapButton || _originalButton != original)
        {
            if (_mapButton)
                Object.Destroy(_mapButton!.gameObject);

            _originalButton = original;
            _mapButton = CreateEntry(original, enter);
        }

        var label = Text("在地图上选", "Select on map");
        if (_mapLabel)
            _mapLabel!.text = label;
        if (_legacyMapLabel)
            _legacyMapLabel!.text = label;

        _mapButton.interactable = true;
        _mapButton.gameObject.SetActive(true);
    }

    private Button CreateEntry(Button original, Action enter)
    {
        // 游戏会重新本地化原版按钮。新按钮只复用纹理和字体，标签由 Mod 持有。
        var entry = new GameObject("CampaignFleetManagement_MapSelect", Il2CppType.Of<RectTransform>());
        var originalRect = original.transform.Cast<RectTransform>();
        var rect = entry.transform.Cast<RectTransform>();
        rect.SetParent(originalRect.parent, false);
        rect.anchorMin = originalRect.anchorMin;
        rect.anchorMax = originalRect.anchorMax;
        rect.pivot = originalRect.pivot;
        rect.sizeDelta = originalRect.sizeDelta;
        rect.localScale = originalRect.localScale;
        rect.anchoredPosition = originalRect.anchoredPosition;
        rect.SetSiblingIndex(originalRect.GetSiblingIndex());
        if (!originalRect.parent.GetComponent<LayoutGroup>())
            rect.anchoredPosition += Vector2.left * (Mathf.Max(80f, originalRect.rect.width) + 12f);

        var background = entry.AddComponent<Image>();
        var originalImage = original.image;
        if (originalImage)
        {
            background.sprite = originalImage.sprite;
            background.type = originalImage.type;
            background.color = originalImage.color;
        }

        var button = entry.AddComponent<Button>();
        button.targetGraphic = background;
        button.colors = original.colors;
        button.onClick.AddListener((UnityAction)enter);
        CreateEntryLabel(original, rect);
        return button;
    }

    private void CreateEntryLabel(Button original, RectTransform parent)
    {
        var label = new GameObject("MapSelectLabel", Il2CppType.Of<RectTransform>());
        var rect = label.transform.Cast<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(8f, 0f);
        rect.offsetMax = new Vector2(-8f, 0f);

        var tmp = original.GetComponentInChildren<TMP_Text>(true);
        var legacy = original.GetComponentInChildren<LegacyText>(true);
        _mapLabel = null;
        _legacyMapLabel = null;
        _tmpFont = tmp ? tmp.font : null;
        _legacyFont = legacy ? legacy.font : null;
        if (tmp)
        {
            _mapLabel = label.AddComponent<TextMeshProUGUI>();
            _mapLabel.font = _tmpFont;
            _mapLabel.fontSharedMaterial = tmp.fontSharedMaterial;
            _mapLabel.alignment = TextAlignmentOptions.Center;
            _mapLabel.color = tmp.color;
            _mapLabel.fontStyle = tmp.fontStyle;
            _mapLabel.fontSize = tmp.fontSize;
            _mapLabel.fontSizeMax = tmp.fontSize;
            _mapLabel.fontSizeMin = Mathf.Min(tmp.fontSize, 14f);
            _mapLabel.enableAutoSizing = true;
            _mapLabel.raycastTarget = false;
        }
        else
        {
            _legacyMapLabel = label.AddComponent<LegacyText>();
            _legacyMapLabel.font = _legacyFont ? _legacyFont : Resources.GetBuiltinResource<Font>("Arial.ttf");
            _legacyMapLabel.alignment = TextAnchor.MiddleCenter;
            _legacyMapLabel.color = legacy ? legacy.color : Color.white;
            _legacyMapLabel.fontSize = legacy ? legacy.fontSize : 20;
            _legacyMapLabel.resizeTextMaxSize = _legacyMapLabel.fontSize;
            _legacyMapLabel.resizeTextMinSize = Mathf.Min(_legacyMapLabel.fontSize, 14);
            _legacyMapLabel.resizeTextForBestFit = true;
            _legacyMapLabel.raycastTarget = false;
        }
    }

    internal void HideEntry()
    {
        if (_mapButton)
            _mapButton!.gameObject.SetActive(false);
    }

    internal bool TryBeginFleetMap(GameObject fleetRoot, GameObject? worldMapWindow, HashSet<string> candidates)
    {
        if (!fleetRoot || !fleetRoot.activeInHierarchy)
            return false;

        // 地图窗口可以独立激活时，只记录原先关闭的实例。来源页节点内部的窗口交给原版切页。
        GameObject? reveal = null;
        if (worldMapWindow && !worldMapWindow!.activeSelf)
        {
            if (worldMapWindow == fleetRoot || worldMapWindow.transform.IsChildOf(fleetRoot.transform))
                return false;
            reveal = worldMapWindow;
        }

        _fleetMap = new FleetMapView(fleetRoot, reveal);
        _fleetMap.Show();
        // 至少有一个可交互的候选旗标才保留当前页。失败时先复原界面，再让调用方切页。
        if (BeginMap(candidates))
            return true;

        EndMap();
        return false;
    }

    internal bool HasFleetMap(GameObject root) => _fleetMap?.Matches(root) == true;

    internal bool BeginMap(HashSet<string> candidates)
    {
        HideEntry();
        var map = CampaignMap.UI;
        var hasActivePort = false;
        if (map)
        {
            var elements = map.portElements;
            for (var index = 0; index < elements.Count; index++)
            {
                var element = elements[index];
                if (!element || !candidates.Contains(element.Id))
                    continue;

                var icon = element.GetComponentInChildren<PortUI>(true);
                if (!icon || !icon.PortButton)
                    continue;

                // 按钮状态只用于判断整张地图能否在保留舰队页时使用。标记仍按原版候选 ID 绘制。
                hasActivePort |= icon.PortButton.isActiveAndEnabled && icon.PortButton.IsInteractable();
                // FoF/TAF 地图上有些港口只显示旗标。用额外的金色菱形标记避免依赖港口原图和颜色。
                // 标记跟随原始图标定位与缩放，并将点击留给下方的原版港口按钮。
                var anchor = icon.Flag && icon.Flag.enabled ? icon.Flag.transform : icon.PortButton.transform;
                var marker = new GameObject("CampaignFleetManagement_PortMarker", Il2CppType.Of<RectTransform>());
                var rect = marker.transform.Cast<RectTransform>();
                rect.SetParent(anchor, false);
                rect.anchorMin = new Vector2(1f, 1f);
                rect.anchorMax = rect.anchorMin;
                rect.anchoredPosition = new Vector2(1.5f, 1.5f);
                rect.sizeDelta = new Vector2(9f, 9f);
                rect.localRotation = Quaternion.Euler(0f, 0f, 45f);
                var image = marker.AddComponent<Image>();
                image.color = new Color(1f, 0.82f, 0.28f, 1f);
                image.raycastTarget = false;
                var outline = marker.AddComponent<Outline>();
                outline.effectColor = new Color(0.17f, 0.12f, 0.05f, 1f);
                outline.effectDistance = new Vector2(1.25f, -1.25f);
                _markers.Add(marker);
            }
        }

        SetStatus(Text("点击高亮港口 · Esc 返回", "Select a highlighted port · Esc to return"));
        return hasActivePort;
    }

    internal void SetStatus(string message)
    {
        _hideStatusAt = 0;
        if (_statusCanvas == null || !_statusCanvas)
            CreateStatusCanvas();

        if (_tmpStatus)
            _tmpStatus!.text = message;
        if (_legacyStatus)
            _legacyStatus!.text = message;
    }

    internal void Notify(string message)
    {
        SetStatus(message);
        _hideStatusAt = Time.unscaledTime + 5f;
    }

    internal void Update()
    {
        if (_hideStatusAt > 0f && Time.unscaledTime >= _hideStatusAt)
            RemoveStatus();
    }

    internal void EndMap()
    {
        // 先交还界面快照。提交、取消和异常都可复用这段清理，重复调用时快照只复原一次。
        var fleetMap = _fleetMap;
        _fleetMap = null;
        fleetMap?.Restore();
        foreach (var marker in _markers)
        {
            if (!marker)
                continue;

            // Unity 在帧末销毁对象。先隐藏，避免切页的这一帧还显示旧标记。
            marker.SetActive(false);
            Object.Destroy(marker);
        }
        _markers.Clear();
        RemoveStatus();
    }

    private void RemoveStatus()
    {
        if (_statusCanvas)
        {
            _statusCanvas!.SetActive(false);
            Object.Destroy(_statusCanvas);
        }

        _statusCanvas = null;
        _tmpStatus = null;
        _legacyStatus = null;
        _hideStatusAt = 0;
    }

    private void CreateStatusCanvas()
    {
        _statusCanvas = new GameObject("CampaignFleetManagement_MapStatus", Il2CppType.Of<RectTransform>());
        // 独立的提示层可以覆盖地图或舰队页。标签和背景不接收射线，避免抢占港口输入。
        var canvas = _statusCanvas.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 1000;

        var banner = new GameObject("Status", Il2CppType.Of<RectTransform>());
        var rect = banner.transform.Cast<RectTransform>();
        rect.SetParent(canvas.transform, false);
        rect.anchorMin = new Vector2(0.5f, 1f);
        rect.anchorMax = rect.anchorMin;
        rect.pivot = new Vector2(0.5f, 1f);
        rect.anchoredPosition = new Vector2(0f, -60f);
        rect.sizeDelta = new Vector2(540f, 43f);
        var background = banner.AddComponent<Image>();
        background.color = new Color(0.06f, 0.09f, 0.12f, 0.92f);
        background.raycastTarget = false;

        var label = new GameObject("Label", Il2CppType.Of<RectTransform>());
        var labelRect = label.transform.Cast<RectTransform>();
        labelRect.SetParent(rect, false);
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = new Vector2(8f, 0f);
        labelRect.offsetMax = new Vector2(-8f, 0f);

        if (_tmpFont)
        {
            _tmpStatus = label.AddComponent<TextMeshProUGUI>();
            _tmpStatus.font = _tmpFont;
            _tmpStatus.fontSize = 22f;
            _tmpStatus.alignment = TextAlignmentOptions.Center;
            _tmpStatus.color = Color.white;
            _tmpStatus.raycastTarget = false;
        }
        else
        {
            _legacyStatus = label.AddComponent<LegacyText>();
            _legacyStatus.font = _legacyFont ? _legacyFont : Resources.GetBuiltinResource<Font>("Arial.ttf");
            _legacyStatus.fontSize = 20;
            _legacyStatus.alignment = TextAnchor.MiddleCenter;
            _legacyStatus.color = Color.white;
            _legacyStatus.raycastTarget = false;
        }
    }
}
