using System.Collections.Generic;
using Il2Cpp;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace CampaignFleetManagement;

internal static class MapPortMarkers
{
    internal static bool Show(HashSet<string> candidates, List<GameObject> markers)
    {
        Clear(markers);
        var graphic = MapPanelSurface.Theme("icon.map.port-candidate");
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

                // 返回值告诉调用方是否至少有一个可点旗标。标记仍按候选 ID 绘制，等待地图显示远处的港口。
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
                var image = marker.AddComponent<Image>();
                image.raycastTarget = false;
                var outline = marker.AddComponent<Outline>();
                outline.effectColor = new Color(0.17f, 0.12f, 0.05f, 1f);
                outline.effectDistance = new Vector2(1.25f, -1.25f);
                Style(image, outline, graphic);
                markers.Add(marker);
            }
        }
        return hasActivePort;
    }

    internal static void RefreshTheme(List<GameObject> markers)
    {
        if (markers.Count == 0) return;
        var graphic = MapPanelSurface.Theme("icon.map.port-candidate");
        foreach (var marker in markers)
            if (marker) Style(marker.GetComponent<Image>(), marker.GetComponent<Outline>(), graphic);
    }

    private static void Style(Image image, Outline outline, ThemeGraphic? graphic)
    {
        MapPanelSurface.ApplyGraphic(image, graphic);
        image.transform.localRotation = graphic.HasValue ? Quaternion.identity : Quaternion.Euler(0f, 0f, 45f);
        image.color = graphic.HasValue ? Color.white : new Color(1f, 0.82f, 0.28f, 1f);
        outline.enabled = !graphic.HasValue;
    }

    internal static void Clear(List<GameObject> markers)
    {
        foreach (var marker in markers)
        {
            if (!marker)
                continue;

            // Unity 在帧末销毁对象。先隐藏，避免切页的这一帧还显示旧标记。
            marker.SetActive(false);
            marker.GetComponent<Image>().sprite = null;
            Object.Destroy(marker);
        }
        markers.Clear();
    }
}
