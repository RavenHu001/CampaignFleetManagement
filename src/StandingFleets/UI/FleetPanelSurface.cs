using UnityEngine;
using UnityEngine.UI;
using Il2CppTMPro;

namespace CampaignFleetManagement;

internal sealed class FleetPanelSurface : MapPanelSurface
{
    internal readonly TMP_InputField Name;

    internal FleetPanelSurface() : base("CFM_StandingFleetPanel", 160, "舰名 / 舰级 / 舰种")
    {
        try { Name = MakeInput("FleetName", "输入名称", "input.rename.background"); }
        catch { Dispose(); throw; }
    }

    internal override void End()
    {
        base.End();
        KeepDragCardOnTop();
    }

    private RectTransform? _dragCard;
    private TextMeshProUGUI? _dragName, _dragHint;
    private Image? _dragStripe;
    private const float DragWidth = 300, DragHeight = 64;

    /// <summary>专用的拖动预览始终画在本面板最前方。舰艇原牌留在名册中，直到松手确认转隶。</summary>
    internal void MoveDragCard(Vector2 pointer, string title, string detail, Color stripe)
    {
        if (!_dragCard)
        {
            _dragCard = Child(_root, "CFM_DraggedVessels");
            var backdrop = _dragCard.gameObject.AddComponent<Image>();
            BindThemeImage(backdrop, "drag.preview.background", Panel);
            backdrop.raycastTarget = false;
            _dragCard.gameObject.AddComponent<RectMask2D>();
            // 双重隔离：预览不注册为 Hit；它和所有子图形也不参加原版 EventSystem 的射线检测。
            var group = _dragCard.gameObject.AddComponent<CanvasGroup>();
            group.interactable = false;
            group.blocksRaycasts = false;
            var edge = Child(_dragCard, "DropStatus");
            edge.anchorMin = Vector2.zero;
            edge.anchorMax = new Vector2(.018f, 1f);
            edge.offsetMin = edge.offsetMax = Vector2.zero;
            _dragStripe = edge.gameObject.AddComponent<Image>();
            _dragStripe.raycastTarget = false;
            BindThemeImage(_dragStripe, "drag.preview.stripe");
            _dragName = AddDragLabel("VesselName", .46f, 1f, 18f);
            _dragHint = AddDragLabel("Destination", 0f, .46f, 14f);
        }
        var card = _dragCard!;
        if (!card.gameObject.activeSelf) card.gameObject.SetActive(true);
        // 普通面板只在内容改变时重排。鼠标移动只改这一张牌的位置，靠近屏幕边缘时将牌
        // 翻到光标另一侧，从而仍然能看到光标和它所指的目标。
        const float gap = 14;
        var x = pointer.x + gap;
        var y = pointer.y + gap;
        if (x + DragWidth > Width) x = pointer.x - gap - DragWidth;
        if (y + DragHeight > Height) y = pointer.y - gap - DragHeight;
        Place(card, new Rect(Mathf.Clamp(x, 0, Width - DragWidth),
            Mathf.Clamp(y, 0, Height - DragHeight), DragWidth, DragHeight));
        KeepDragCardOnTop();
        if (_dragName!.text != title) _dragName.text = title;
        if (_dragHint!.text != detail) _dragHint.text = detail;
        _dragStripe!.color = stripe;
    }

    private TextMeshProUGUI AddDragLabel(string name, float bottom, float top, float size)
    {
        var text = AddLabel(_dragCard!, name);
        var bounds = text.rectTransform;
        bounds.anchorMin = new Vector2(0, bottom);
        bounds.anchorMax = new Vector2(1, top);
        bounds.offsetMin = new Vector2(12f, 0);
        bounds.offsetMax = new Vector2(-6f, 0);
        text.fontSize = size;
        return text;
    }

    internal void HideDragCard()
    {
        if (_dragCard && _dragCard!.gameObject.activeSelf) _dragCard.gameObject.SetActive(false);
    }

    private void KeepDragCardOnTop()
    {
        if (_dragCard && _dragCard!.gameObject.activeSelf && _dragCard.GetSiblingIndex() != _root.childCount - 1)
            _dragCard.SetAsLastSibling();
    }
}
