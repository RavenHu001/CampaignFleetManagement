using System;
using UnityEngine;
using static CampaignFleetManagement.MapPanelSurface;

namespace CampaignFleetManagement;

internal sealed partial class FleetPanel
{
    // 滑块位置和滚轮共用滚动偏移。拖动时保留按下点在滑块内的偏移，
    // 因此按住滑块边缘不会跳行；点击轨道空白则把滑块中心移到点击位置。
    private sealed record ScrollTrack(PanelScroll Scroll, Action<float> Set);
    private float _thumbGrab;

    private void DrawScrollbar(Rect bounds, int count, int visible, int offset, Action<int> set)
    {
        if (PanelScroll.Create(bounds, count, visible, offset) is not { } scroll) return;
        DrawScrollbar(scroll, set);
    }

    private void DrawScrollbar(PanelScroll scroll, Action<int> set) =>
        DrawScrollTrack(scroll, offset => set(Mathf.RoundToInt(offset)));

    private void DrawScrollTrack(PanelScroll scroll, Action<float> set)
    {
        _surface!.Draw(scroll.Bounds, Cell);
        _surface.Draw(Inset(scroll.Thumb, 2), Muted, raycast: false);
        _hits.Add(new Hit(scroll.Bounds, Area.Scroll, null, null, new ScrollTrack(scroll, set)));
    }

    private void ScrollTo(ScrollTrack track, Vector2 p, bool begin)
    {
        if (begin) _thumbGrab = track.Scroll.Grab(p);
        track.Set(track.Scroll.ContinuousOffset(p, _thumbGrab));
        _dirty = true;
    }
}
