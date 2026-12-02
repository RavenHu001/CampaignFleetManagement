# -*- coding: utf-8 -*-
"""生成 UI 布局评审图：现状标注 + 方案 A′ 示意。

输入是游戏内实拍（1920x1080 参考画布），输出两张 1920x1216 的标注图。
只依赖 Pillow。重新生成：python docs/废案/ui-review/render.py
"""
import math
import os

from PIL import Image, ImageDraw, ImageFont

SRC = r"C:\Users\24196\.dsh\attachments\v1\objects\78\78102e0f4603ccec4c70697d9492571b7100cf42e0cb527b448e40f945aeae5a"
OUT = r"E:\Games\UAD\modDelopment\CampaignFleetManagement\docs\废案\ui-review"
W, H, CAP = 1920, 1080, 136


def _pick(paths):
    for path in paths:
        if os.path.exists(path):
            return path
    raise SystemExit("找不到中文字体：" + ", ".join(paths))


REG = _pick([r"C:\Windows\Fonts\msyh.ttc", r"C:\Windows\Fonts\simhei.ttf", r"C:\Windows\Fonts\Deng.ttf"])
BOLD = _pick([r"C:\Windows\Fonts\msyhbd.ttc", r"C:\Windows\Fonts\msyh.ttc", r"C:\Windows\Fonts\simhei.ttf"])

INK = (240, 245, 242, 255)
MUTED = (172, 194, 200, 255)
DIM = (126, 148, 155, 255)
ACCENT = (99, 219, 195, 255)
GOLD = (254, 205, 118, 255)
RED = (226, 104, 82, 255)
GREEN = (126, 214, 156, 255)
PANEL = (12, 22, 28, 252)
CELL = (25, 39, 47, 252)
CELL_ALT = (21, 33, 40, 252)
SEL = (28, 62, 62, 252)
LINE = (58, 79, 90, 255)
BRONZE = (116, 99, 62, 255)

_fonts = {}


def font(size, bold=False):
    key = (size, bold)
    if key not in _fonts:
        _fonts[key] = ImageFont.truetype(BOLD if bold else REG, size)
    return _fonts[key]


def box(d, rect, fill=None, outline=None, width=1, radius=2):
    x0, y0, x1, y1 = rect
    d.rounded_rectangle((x0, y0, x1 - 1, y1 - 1), radius=radius, fill=fill, outline=outline, width=width)


def txt(d, x, y, s, size=15, color=INK, bold=False, anchor="lm"):
    d.text((x, y), s, font=font(size, bold), fill=color, anchor=anchor)


def fit(s, size, width, bold=False):
    f = font(size, bold)
    if f.getlength(s) <= width:
        return s
    while len(s) > 1 and f.getlength(s + "…") > width:
        s = s[:-1]
    return s + "…"


def dashed(d, a, b, color, dash=9, gap=6, width=2):
    x0, y0 = a
    x1, y1 = b
    length = math.hypot(x1 - x0, y1 - y0)
    if length == 0:
        return
    ux, uy = (x1 - x0) / length, (y1 - y0) / length
    t = 0.0
    while t < length:
        e = min(t + dash, length)
        d.line((x0 + ux * t, y0 + uy * t, x0 + ux * e, y0 + uy * e), fill=color, width=width)
        t = e + gap


def dashed_rect(d, rect, color, **kw):
    x0, y0, x1, y1 = rect
    dashed(d, (x0, y0), (x1, y0), color, **kw)
    dashed(d, (x1, y0), (x1, y1), color, **kw)
    dashed(d, (x1, y1), (x0, y1), color, **kw)
    dashed(d, (x0, y1), (x0, y0), color, **kw)


def badge(d, x, y, n, color=RED):
    r = 11
    d.ellipse((x - r, y - r, x + r, y + r), fill=(16, 21, 24, 255), outline=color, width=2)
    txt(d, x, y - 1, str(n), 13, color, True, "mm")


def caption(canvas, title, metrics, line1, line2):
    d = ImageDraw.Draw(canvas)
    d.rectangle((0, H, W, H + CAP), fill=(9, 14, 18, 255))
    d.line((0, H, W, H), fill=(58, 72, 78, 255))
    d.rectangle((28, H + 15, 34, H + 41), fill=ACCENT)
    txt(d, 48, H + 28, title, 25, INK, True)
    txt(d, 48, H + 60, metrics, 17, MUTED)
    txt(d, 48, H + 90, line1, 15, DIM)
    txt(d, 48, H + 112, line2, 15, DIM)


def base_image(dim_alpha=0):
    shot = Image.open(SRC).convert("RGB").resize((W, H), Image.LANCZOS)
    canvas = Image.new("RGBA", (W, H + CAP), (8, 12, 16, 255))
    canvas.paste(shot, (0, 0))
    if dim_alpha:
        veil = Image.new("RGBA", (W, H), (4, 7, 9, dim_alpha))
        canvas.alpha_composite(veil, (0, 0))
    return canvas


def erase_region(canvas, rect, fill=(6, 10, 13, 214), hatch=(126, 214, 156, 34), step=13):
    """把旧界面涂成"已清空"的斜线底纹，比模糊更容易读懂。"""
    x0, y0, x1, y1 = rect
    w, h = x1 - x0, y1 - y0
    tile = Image.new("RGBA", (w, h), fill)
    td = ImageDraw.Draw(tile)
    for k in range(-h, w + h, step):
        td.line((k, h, k + h, 0), fill=hatch, width=1)
    canvas.alpha_composite(tile, (x0, y0))


def layer(canvas):
    img = Image.new("RGBA", canvas.size, (0, 0, 0, 0))
    return img, ImageDraw.Draw(img)


def note(d, x, y, s, color, size=14, pad=8):
    """深底小标签，压在浅色地图上也看得清。"""
    w = int(font(size, True).getlength(s))
    h = size + 12
    box(d, (x - pad, y - h // 2, x + w + pad, y + h // 2), (10, 16, 20, 235), None, 0)
    d.rectangle((x - pad, y - h // 2, x - pad + 2, y + h // 2), fill=color)
    txt(d, x + 2, y, s, size, color, True)
    return w + 2 * pad


def button(d, rect, label, active=False, enabled=True, size=13, primary=False):
    x0, y0, x1, y1 = rect
    fill = (26, 60, 58, 252) if primary else (30, 45, 53, 252) if enabled else (20, 30, 36, 252)
    edge = ACCENT if primary else (LINE if enabled else (44, 58, 66, 255))
    ink = INK if enabled else (110, 128, 136, 255)
    if active:
        fill, edge = (26, 58, 56, 252), ACCENT
    box(d, rect, fill, edge, 1)
    txt(d, (x0 + x1) / 2, (y0 + y1) / 2 + 1, fit(label, size, (x1 - x0) - 10), size, ink, primary or active, "mm")


# ---------------------------------------------------------------- 现状
def draw_current():
    canvas = base_image()
    ov, d = layer(canvas)

    roster = (18, 332, 514, 750)
    command = (418, 881, 1560, 918)
    info = (418, 922, 1560, 959)
    dock = (418, 963, 1560, 1071)
    for rect, color in ((roster, (226, 104, 82, 30)), (command, (226, 104, 82, 26)),
                        (info, (226, 104, 82, 26)), (dock, (226, 104, 82, 30))):
        d.rectangle(rect, fill=color, outline=(238, 124, 100, 240), width=2)

    # 左列实际可用的竖直缝隙：小地图下沿 303，日志上沿 745。
    dashed(d, (6, 303), (6, 745), (238, 124, 100, 200), dash=7, gap=6, width=2)
    dashed(d, (6, 303), (16, 303), (238, 124, 100, 200), width=2)
    dashed(d, (6, 745), (16, 745), (238, 124, 100, 200), width=2)

    canvas.alpha_composite(ov)

    d = ImageDraw.Draw(canvas)
    badge(d, 16, 330, 1)
    badge(d, 416, 879, 2)
    badge(d, 416, 920, 3)
    badge(d, 416, 961, 4)
    badge(d, 1359, 965, 5)
    badge(d, 16, 752, 6)

    note(d, 44, 318, "左列可用缝隙只有 442px", RED, 14)
    note(d, 548, 774, "名册 4 行 / 7 艘，其余要翻页", RED, 14)
    d.line((548, 774, 516, 742), fill=(238, 124, 100, 220), width=1)

    caption(
        canvas,
        "现状 · 空闲 123,336 px²（5.9%）｜选中舰队 415,172 px²（20.0%）",
        "名册、命令条、信息条都只在选中舰队时出现｜空闲底栏 108px、选中 190px｜名册 4 行，只用了 418/442px",
        "① 名册 496×418（选中态）  ② 命令条 1142×37  ③ 信息条 1142×37  ④ 舰队栏 1142×108（卡 197×85）",
        "⑤ 第 5 队被视口裁切  ⑥ 名册被小地图（下沿 303）与日志（上沿 745）夹住，只用了 418/442px",
    )
    canvas.convert("RGB").save(os.path.join(OUT, "current.png"), optimize=True)


# ---------------------------------------------------------------- 方案 A′
LEFT = (18, 306, 514, 742)      # 496×436，用满小地图与日志之间的 442px
DOCK = (418, 987, 1560, 1071)   # 1142×84

ROWS = [
    ("Lodi", "CL", "在途 · 北大西洋", "制海", "0%", "100%", "94%", "382/382", "$150.4k", True, False, True),
    ("Potenza", "CA", "在途 · 北大西洋", "制海", "0%", "100%", "99%", "1,701/1,701", "$43.8m", False, False, False),
    ("Giovanni di Verazzano", "DD", "在途 · 北大西洋", "制海", "0%", "100%", "98%", "267/267", "$18.1m", False, False, False),
    ("Giovanni di Verazzano", "DD", "在途 · 北大西洋", "制海", "0%", "100%", "98%", "267/267", "$18.1m", False, False, False),
    ("Artigliere", "CA", "在港 · 塔兰托", "制海", "0%", "100%", "100%", "1,215/1,215", "$63.9k", False, False, False),
    ("Vittorio Veneto", "BB", "在港 · 那不勒斯", "制海", "12%", "100%", "100%", "1,930/1,930", "$128.7k", False, False, True),
    ("Zara", "CA", "维修 · 拉斯佩齐亚", "待核对", "34%", "80%", "62%", "1,102/1,215", "$71.2k", False, False, True),
]


def draw_left_panel(d):
    box(d, LEFT, PANEL, BRONZE, 1)
    d.rectangle((19, 307, 139, 309), fill=ACCENT)

    # 选择头：名称 + 编制/归队目标（原来信息条的内容并到这里）
    txt(d, 28, 323, "测试舰队1", 19, INK, True)
    txt(d, 28, 344, "水面舰队 · 7 艘 · 4,967/21,000 人 · 归队 斯卡帕湾 · 3 艘在途", 11, MUTED)
    button(d, (376, 314, 440, 340), "排序", size=12)
    button(d, (446, 314, 504, 340), "管理", size=12)

    # 筛选行
    box(d, (28, 357, 190, 381), (20, 32, 39, 252), LINE, 1)
    txt(d, 36, 369, "搜索舰名 / 舰级 / 舰种", 11, (116, 136, 144, 255))
    button(d, (196, 357, 264, 381), "舰种", size=12)
    button(d, (270, 357, 338, 381), "港口", size=12)
    button(d, (344, 357, 398, 381), "详情", size=12, active=True)
    button(d, (404, 357, 464, 381), "清选", size=12)

    # 元信息行（不是假表头：两行行的列语义在行内已经固定）
    d.line((28, 386, 504, 386), fill=LINE)
    txt(d, 34, 396, "7 艘 · 已选 1 艘 · 按 舰级 排序", 10, DIM)
    txt(d, 504, 396, "双击定位 · 右键更多", 10, DIM, False, "rm")

    # 7 行 × 40px，两行信息
    for i, (name, cls, loc, role, dmg, ammo, fuel, crew, cost, selected, _, warning) in enumerate(ROWS):
        y = 408 + i * 40
        d.rectangle((28, y, 504, y + 38), fill=SEL if selected else (CELL if i % 2 == 0 else CELL_ALT))
        if selected:
            d.rectangle((28, y, 30, y + 37), fill=ACCENT)
        if i:
            d.line((28, y, 504, y), fill=(33, 48, 56, 255))
        lead = "◆ " if i == 0 else ""
        txt(d, 36, y + 12, fit(lead + name, 13, 142, True), 13, ACCENT if selected else INK, True)
        txt(d, 184, y + 12, cls, 11, MUTED)
        txt(d, 504, y + 12, cost, 11, ACCENT, False, "rm")
        txt(d, 36, y + 29, fit(f"{loc} · {role}", 11, 236), 11, MUTED)
        stats = f"损 {dmg}   弹 {ammo}   油 {fuel}   员 {crew}"
        txt(d, 504, y + 29, stats, 11, GOLD if warning else DIM, False, "rm")
        if i == 0:
            box(d, (28, y, 504, y + 38), None, ACCENT, 1)

    # 命令行并入名册底部
    y = 692
    button(d, (28, y + 3, 124, y + 33), "移动整队", primary=True, size=12)
    button(d, (130, y + 3, 214, y + 33), "智能归港", size=12)
    button(d, (220, y + 3, 284, y + 33), "职责", size=12)
    button(d, (290, y + 3, 400, y + 33), "修后归队 · 开", size=12, active=True)
    button(d, (406, y + 3, 450, y + 33), "更多", size=12)
    txt(d, 458, y + 18, "已选 1", 11, MUTED)


def draw_dock(d):
    box(d, DOCK, PANEL, BRONZE, 1)
    d.rectangle((419, 988, 539, 990), fill=ACCENT)

    x = 428
    for name, count, selected, width in (("测试舰队1", 7, True, 132), ("第2舰队", 3, False, 112),
                                         ("第3舰队", 1, False, 112), ("第5舰队", 1, False, 112),
                                         ("第6舰队", 1, False, 112)):
        rect = (x, 997, x + width, 1039)
        box(d, rect, SEL if selected else CELL, ACCENT if selected else LINE, 1)
        if selected:
            d.rectangle((x + 1, 998, x + 4, 1038), fill=ACCENT)
            txt(d, x + 12, 1018, fit(name, 14, width - 52, True), 14, INK, True)
            txt(d, x + width - 12, 1018, str(count), 14, ACCENT, True, "rm")
        else:
            txt(d, x + 10, 1018, fit(name, 13, width - 42, True), 13, INK, True)
            txt(d, x + width - 10, 1018, str(count), 13, ACCENT, False, "rm")
        x += width + 6

    box(d, (x, 997, x + 42, 1039), (30, 44, 50, 252), LINE, 1)
    txt(d, x + 21, 1018, "+", 20, ACCENT, False, "mm")

    txt(d, 1104, 1018, "5 队 · 3 艘在途 · 58 艘未编组", 11, DIM)

    box(d, (1436, 997, 1548, 1039), (30, 44, 50, 252), (78, 96, 104, 255), 1)
    txt(d, 1446, 1018, "未编组", 13, MUTED, True)
    txt(d, 1538, 1018, "58", 13, MUTED, False, "rm")

    # 信息条降级为底栏里的一行状态/提示
    txt(d, 428, 1055, "已更名为「测试舰队1」。", 12, ACCENT)
    txt(d, 1548, 1055, "拖动排序 · 双击定位 · 右键管理", 11, (116, 136, 144, 255), False, "rm")


def draw_proposal():
    canvas = base_image(dim_alpha=165)
    erase_region(canvas, (14, 300, 520, 758))
    erase_region(canvas, (414, 872, 1564, 1076))
    ov, d = layer(canvas)

    # 归还给地图的区域：原来命令条 + 信息条所在的一整条
    released = (418, 881, 1560, 987)
    dashed_rect(d, released, (126, 214, 156, 190), dash=10, gap=7, width=2)
    txt(d, 989, 934, "释放 106px 高度 · 还给地图", 16, GREEN, True, "mm")

    draw_left_panel(d)
    draw_dock(d)

    canvas.alpha_composite(ov)

    d = ImageDraw.Draw(canvas)
    badge(d, 16, 304, 1, ACCENT)
    badge(d, 16, 386, 2, ACCENT)
    badge(d, 16, 690, 3, ACCENT)
    badge(d, 416, 985, 4, ACCENT)
    badge(d, 1556, 883, 5, ACCENT)

    caption(
        canvas,
        "方案 A′ · 左栏内联 + 底栏单行（空闲 95,928 px²，4.6%；选中 15.1%）",
        "名册只在选中舰队时展开｜4→7 行｜选中态底栏 190→84px｜中心区不新增遮挡｜原命令条/信息条位置归还地图",
        "① 左栏用满小地图与日志之间的 442px  ② 40px 两行行高 + 固定列  ③ 命令行并入名册底部",
        "④ 底栏：芯片 + 状态行（信息条降级为一行提示）  ⑤ 释放 106px 高度，中心区完全不动",
    )
    canvas.convert("RGB").save(os.path.join(OUT, "proposal.png"), optimize=True)


if __name__ == "__main__":
    os.makedirs(OUT, exist_ok=True)
    draw_current()
    draw_proposal()
    print("ok", OUT)
