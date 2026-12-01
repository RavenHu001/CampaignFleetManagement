using UnityEngine;

namespace CampaignFleetManagement;

internal sealed record PanelScroll(Rect Bounds, Rect Thumb, float Maximum, bool Horizontal)
{
    internal static PanelScroll? Create(Rect bounds, float count, float visible, float offset)
    {
        if (count <= visible) return null;
        bool horizontal = bounds.width > bounds.height;
        float length = horizontal ? bounds.width : bounds.height;
        float thumbLength = Mathf.Min(length, Mathf.Max(20, length * visible / count));
        float maximum = count - visible;
        float position = (length - thumbLength) * Mathf.Clamp(offset, 0, maximum) / maximum;
        var thumb = horizontal
            ? new Rect(bounds.x + position, bounds.y, thumbLength, bounds.height)
            : new Rect(bounds.x, bounds.y + position, bounds.width, thumbLength);
        return new PanelScroll(bounds, thumb, maximum, horizontal);
    }

    internal float Grab(Vector2 at) => Thumb.Contains(at)
        ? Horizontal ? at.x - Thumb.x : at.y - Thumb.y
        : (Horizontal ? Thumb.width : Thumb.height) / 2f;

    internal int Offset(Vector2 at, float grab) => Mathf.RoundToInt(ContinuousOffset(at, grab));

    internal float ContinuousOffset(Vector2 at, float grab)
    {
        float cursor = Horizontal ? at.x - Bounds.x : at.y - Bounds.y;
        float length = Horizontal ? Bounds.width - Thumb.width : Bounds.height - Thumb.height;
        return length > 0 ? Mathf.Clamp01((cursor - grab) / length) * Maximum : 0;
    }
}
