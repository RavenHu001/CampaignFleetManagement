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
    private readonly List<GameObject> _markers = new();
    private TMP_FontAsset? _tmpFont;
    private Font? _legacyFont;
    private GameObject? _statusCanvas;
    private TMP_Text? _tmpStatus;
    private LegacyText? _legacyStatus;
    private float _hideStatusAt;

    internal static string Text(string chinese, string english)
    {
        var language = LocalizeManager.CurrentLanguage;
        return language != null && (language.Contains("Chinese", StringComparison.OrdinalIgnoreCase)
            || language.Contains("中文", StringComparison.Ordinal)) ? chinese : english;
    }

    internal void ShowEntry(Button original, Action enter)
    {
        // 原版会复用弹窗。每个确认按钮只挂一个地图入口，原组件重建时再换新。
        if (_mapButton == null || !_mapButton || _originalButton != original)
        {
            if (_mapButton)
                Object.Destroy(_mapButton!.gameObject);

            _originalButton = original;
            var originalObject = original.gameObject;
            var copy = Object.Instantiate(originalObject, original.transform.parent, false);
            copy.name = "CampaignFleetManagement_MapSelect";
            _mapButton = copy.GetComponent<Button>();
            // 克隆只复用外观。换掉复制来的事件对象，避免地图入口直接触发原版确认。
            _mapButton.onClick = new Button.ButtonClickedEvent();
            _mapButton.onClick.AddListener((UnityAction)enter);
            copy.transform.SetSiblingIndex(original.transform.GetSiblingIndex());

            // 有布局组时交给游戏排列。固定坐标的弹窗把入口放到确认按钮左侧。
            if (!original.transform.parent.GetComponent<LayoutGroup>()
                && original.transform.TryCast<RectTransform>() is { } originalRect
                && copy.transform.TryCast<RectTransform>() is { } copyRect)
            {
                copyRect.anchoredPosition = originalRect.anchoredPosition
                    + Vector2.left * (Mathf.Max(80f, originalRect.rect.width) + 12f);
            }
        }

        var label = Text("在地图上选", "Select on map");
        // 复用原版标签字体和字库，让地图提示与弹窗采用同一套字体资源。
        var tmp = _mapButton!.GetComponentInChildren<TMP_Text>(true);
        var legacy = _mapButton.GetComponentInChildren<LegacyText>(true);
        if (tmp)
        {
            _tmpFont = tmp.font;
            tmp.text = label;
        }
        else if (legacy)
        {
            _legacyFont = legacy.font;
            legacy.text = label;
        }

        _mapButton.interactable = true;
        _mapButton.gameObject.SetActive(true);
    }

    internal void HideEntry()
    {
        if (_mapButton)
            _mapButton!.gameObject.SetActive(false);
    }

    internal void BeginMap(HashSet<string> candidates)
    {
        EndMap();
        HideEntry();
        var map = CampaignMap.UI;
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
