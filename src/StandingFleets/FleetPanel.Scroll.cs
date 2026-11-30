using System;
using UnityEngine;
using static CampaignFleetManagement.FleetPanelSurface;

namespace CampaignFleetManagement;

internal sealed partial class FleetPanel
{
    // 滑块位置和滚轮都映射到同一个首项下标。拖动时保留按下点在滑块内的偏移，
    // 因此按住滑块边缘不会跳行；点击轨道空白则把滑块中心移到点击位置。
    private sealed record ScrollTrack(Rect Bounds, Rect Thumb, int Maximum, bool Horizontal, Action<int> Set);
    private float _thumbGrab;

    private void DrawScrollbar(Rect bounds, int count, int visible, int offset, Action<int> set)
    {
        if (count <= visible) return;
        bool horizontal = bounds.width > bounds.height;
        float length = horizontal ? bounds.width : bounds.height;
        float thumbLength = Mathf.Max(20, length * visible / count);
        int maximum = count - visible;
        float position = (length - thumbLength) * Mathf.Clamp(offset, 0, maximum) / maximum;
        var thumb = horizontal
            ? new Rect(bounds.x + position, bounds.y, thumbLength, bounds.height)
            : new Rect(bounds.x, bounds.y + position, bounds.width, thumbLength);
        _surface!.Draw(bounds, Cell);
        _surface.Draw(Inset(thumb, 2), Muted, raycast: false);
        _hits.Add(new Hit(bounds, Area.Scroll, null, null, new ScrollTrack(bounds, thumb, maximum, horizontal, set)));
    }

    private void ScrollTo(ScrollTrack track, Vector2 p, bool begin)
    {
        float cursor = track.Horizontal ? p.x : p.y;
        float thumbSize = track.Horizontal ? track.Thumb.width : track.Thumb.height;
        float start = track.Horizontal ? track.Bounds.x : track.Bounds.y;
        float length = track.Horizontal ? track.Bounds.width : track.Bounds.height;
        if (begin)
        {
            float thumbStart = track.Horizontal ? track.Thumb.x : track.Thumb.y;
            _thumbGrab = track.Thumb.Contains(p) ? cursor - thumbStart : thumbSize / 2;
        }
        float fraction = Mathf.Clamp01((cursor - start - _thumbGrab) / (length - thumbSize));
        track.Set(Mathf.RoundToInt(fraction * track.Maximum));
        _dirty = true;
    }
}
