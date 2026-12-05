using System;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using static CampaignFleetManagement.MapPanelSurface;
using static CampaignFleetManagement.PortPickerUi;
using Object = UnityEngine.Object;

namespace CampaignFleetManagement;

internal sealed class ThemeMenu : IDisposable
{
    private const int PageSize = 6;
    private static readonly Rect Window = new(690, 288, 540, 482);
    private static readonly Rect EntryBounds = new(Width - 278, Height - 135, 248, 44);
    private readonly ThemeLibrary _themes;
    private readonly RectTransform _root;
    private readonly RectTransform _dialog;
    private readonly TMP_FontAsset _font;
    private readonly Control _dismiss, _close, _reload, _previous, _next;
    private readonly Control[] _rows = new Control[PageSize];
    private readonly TextMeshProUGUI _status;
    private string[] _folders = Array.Empty<string>();
    private int _page, _revision = -1;

    private sealed record Control(Button Button, Image Background, TextMeshProUGUI Label);

    internal static bool CanShow()
    {
        var game = GameManager.Instance;
        var ui = G.ui;
        return game && game.CurrentState == GameManager.GameState.MainMenu && ui
            && ui.mainMenuUi && ui.mainMenuUi.activeInHierarchy
            && ui.mainMenuButtons && ui.mainMenuButtons.activeInHierarchy
            && !BasePopupWindow.IsAnyPopupActive;
    }

    internal ThemeMenu(ThemeLibrary themes)
    {
        _themes = themes;
        _font = FindFont(G.ui.mainMenuUi);
        var root = new GameObject("CFM_ThemeMenu", Il2CppType.Of<RectTransform>());
        try
        {
            _root = root.transform.Cast<RectTransform>();
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 300;
            var scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(Width, Height);
            scaler.matchWidthOrHeight = .5f;
            root.AddComponent<GraphicRaycaster>();
            MakeControl(_root, "ThemeEntry", EntryBounds, Text("舰队界面主题", "Fleet UI Themes"), Open);

            _dialog = Child(_root, "ThemeDialog");
            Place(_dialog, new Rect(0, 0, Width, Height));
            _dismiss = MakeControl(_dialog, "ThemeBackdrop", new Rect(0, 0, Width, Height), "", Close);
            _dismiss.Background.color = new Color(.018f, .030f, .042f, .72f);
            var frame = Child(_dialog, "ThemeFrame");
            Place(frame, Window);
            frame.gameObject.AddComponent<Image>().color = Line;
            var body = Child(_dialog, "ThemeBody");
            Place(body, Inset(Window, 1));
            body.gameObject.AddComponent<Image>().color = Panel;

            MakeLabel(_dialog, "ThemeTitle", At(21, 13, 380, 46), Text("舰队界面主题", "Fleet UI Themes"), 25).fontStyle = FontStyles.Bold;
            _close = MakeControl(_dialog, "ThemeClose", At(433, 17, 86, 36), Text("关闭", "Close"), Close);
            for (int i = 0; i < _rows.Length; i++)
            {
                int index = i;
                _rows[i] = MakeControl(_dialog, $"ThemeChoice{i}", At(21, 68 + i * 47, 498, 40), "", () => Choose(index), centered: false);
            }
            _status = MakeLabel(_dialog, "ThemeStatus", At(21, 352, 498, 43), "", 16);
            _status.enableWordWrapping = true;
            _status.color = Muted;
            _reload = MakeControl(_dialog, "ThemeReload", At(21, 411, 235, 42), Text("重新加载当前主题", "Reload current theme"),
                () => _themes.Request(_themes.Current));
            _previous = MakeControl(_dialog, "ThemePrevious", At(311, 411, 98, 42), Text("上一页", "Previous"), () => ChangePage(-1));
            _next = MakeControl(_dialog, "ThemeNext", At(421, 411, 98, 42), Text("下一页", "Next"), () => ChangePage(1));
            _dialog.gameObject.SetActive(false);
        }
        catch
        {
            root.SetActive(false);
            Object.Destroy(root);
            throw;
        }
    }

    internal bool Alive => _root;

    internal void Update()
    {
        if (_dialog.gameObject.activeSelf && _revision != _themes.Revision) Refresh();
    }

    private void Open()
    {
        _folders = _themes.Discover();
        _page = 0;
        _dialog.gameObject.SetActive(true);
        Refresh();
    }

    private void Close()
    {
        if (!_themes.Busy) _dialog.gameObject.SetActive(false);
    }

    private void Choose(int row)
    {
        int index = _page * PageSize + row;
        if (index <= _folders.Length && !_themes.Busy)
        {
            _themes.Request(index == 0 ? "" : _folders[index - 1]);
            Refresh();
        }
    }

    private void ChangePage(int delta)
    {
        _page = Math.Clamp(_page + delta, 0, _folders.Length / PageSize);
        Refresh();
    }

    private void Refresh()
    {
        _revision = _themes.Revision;
        bool busy = _themes.Busy;
        for (int i = 0; i < _rows.Length; i++)
        {
            var row = _rows[i];
            int index = _page * PageSize + i;
            row.Button.gameObject.SetActive(index <= _folders.Length);
            if (index > _folders.Length) continue;
            string folder = index == 0 ? "" : _folders[index - 1];
            bool current = string.Equals(folder, _themes.Current, StringComparison.OrdinalIgnoreCase);
            string label = index == 0 ? Text("默认外观", "Default appearance") : folder;
            row.Label.text = current ? Text("当前 · ", "Current · ") + label : label;
            row.Background.color = current ? Active : ControlFill;
            row.Button.interactable = !busy && !current;
        }
        _status.text = _themes.Status;
        _reload.Button.interactable = !busy && _themes.Current.Length > 0;
        bool paged = _folders.Length >= PageSize;
        _previous.Button.gameObject.SetActive(paged);
        _next.Button.gameObject.SetActive(paged);
        _previous.Button.interactable = !busy && _page > 0;
        _next.Button.interactable = !busy && _page < _folders.Length / PageSize;
        _dismiss.Button.interactable = _close.Button.interactable = !busy;
    }

    private Control MakeControl(RectTransform parent, string id, Rect bounds, string caption, Action action, bool centered = true)
    {
        var rect = Child(parent, id);
        Place(rect, bounds);
        var image = rect.gameObject.AddComponent<Image>();
        image.color = ControlFill;
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener((UnityAction)action);
        var label = AddLabel(rect, "Label", _font);
        label.alignment = centered ? TextAlignmentOptions.Center : TextAlignmentOptions.MidlineLeft;
        label.overflowMode = TextOverflowModes.Ellipsis;
        label.fontSize = 19;
        label.text = caption;
        if (!centered)
        {
            label.rectTransform.offsetMin = new Vector2(14, 0);
            label.rectTransform.offsetMax = new Vector2(-14, 0);
        }
        return new Control(button, image, label);
    }

    private TextMeshProUGUI MakeLabel(RectTransform parent, string id, Rect bounds, string caption, int size)
    {
        var rect = Child(parent, id);
        Place(rect, bounds);
        var label = AddLabel(rect, "Label", _font);
        label.fontSize = size;
        label.text = caption;
        return label;
    }

    private static Rect At(float x, float y, float w, float h) => new(Window.x + x, Window.y + y, w, h);

    public void Dispose()
    {
        if (!_root) return;
        _root.gameObject.SetActive(false);
        Object.Destroy(_root.gameObject);
    }
}
