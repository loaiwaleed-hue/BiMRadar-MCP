#!/usr/bin/env python3
"""Generates the BIMRadar MCP "connect" icon (original flat line-art, drawn with Pillow).

Two plugs facing each other, angled slightly upward: a socket (left) and a male plug with gold pins
(right), short cables, and spark ticks in the gap. At 16 px only the male plug is drawn.

Run from anywhere:  python tools/icons/make_plug_icon.py
Writes:
  src/BIMRadar.Mcp.Revit/Resources/plug16.png   (ribbon Image)
  src/BIMRadar.Mcp.Revit/Resources/plug32.png   (ribbon LargeImage)
  deploy/pyrevit/BIMRadar-MCP.extension/BIMRadar.tab/MCP.panel/Status.pushbutton/icon.png       (96x96)
  deploy/pyrevit/BIMRadar-MCP.extension/BIMRadar.tab/MCP.panel/Status.pushbutton/icon.dark.png  (96x96, light outline)
  docs/assets/plug-icon-preview.png
"""
import os
from PIL import Image, ImageDraw

S = 768  # working canvas; downsampled with LANCZOS (8x for 96 px, 24x for 32 px, 48x for 16 px)
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))

CHARCOAL = (61, 61, 61, 255)
LIGHT_OUTLINE = (230, 230, 230, 255)
MINT = (207, 227, 223, 255)
MINT_LIGHT = (238, 245, 243, 255)
MINT_SHADE = (169, 196, 191, 255)
GOLD = (217, 178, 122, 255)

TILT_DEG = 18      # whole scene rotated counter-clockwise so it points slightly upward
SCENE_SCALE = 0.86  # keeps the rotated scene inside the square


def u(v):
    """Scene coordinates are on a 100-unit grid."""
    return v * S / 100.0


class Pen:
    def __init__(self, draw, outline, lw):
        self.d, self.o, self.lw = draw, outline, lw

    def rrect(self, x0, y0, x1, y1, r, fill, lw=None):
        w = max(1, round(u(lw or self.lw)))
        self.d.rounded_rectangle([u(x0), u(y0), u(x1), u(y1)], radius=u(r), fill=fill, outline=self.o, width=w)

    def stroke(self, pts, lw=None):
        """Polyline with round caps and joins."""
        w = u(lw or self.lw)
        P = [(u(x), u(y)) for x, y in pts]
        self.d.line(P, fill=self.o, width=round(w), joint="curve")
        for x, y in (P[0], P[-1]):
            self.d.ellipse([x - w / 2, y - w / 2, x + w / 2, y + w / 2], fill=self.o)

    def bezier(self, p0, p1, p2, p3, lw=None, n=24):
        pts = []
        for i in range(n + 1):
            t = i / n
            a, b, c, e = (1 - t) ** 3, 3 * (1 - t) ** 2 * t, 3 * (1 - t) * t ** 2, t ** 3
            pts.append((a * p0[0] + b * p1[0] + c * p2[0] + e * p3[0], a * p0[1] + b * p1[1] + c * p2[1] + e * p3[1]))
        self.stroke(pts, lw)


def body(pen, x0, y0, x1, y1, grip_x):
    """Pale mint body with highlight band on top, shade along the bottom, outline and two grip lines."""
    lw = pen.lw
    pen.rrect(x0, y0, x1, y1, 9, MINT)
    d = pen.d
    inset = lw * 0.5 + 1.2
    d.rounded_rectangle([u(x0 + inset), u(y0 + inset), u(x1 - inset), u(y0 + inset + 6.5)], radius=u(3), fill=MINT_LIGHT)
    d.rounded_rectangle([u(x0 + inset), u(y1 - inset - 5.5), u(x1 - inset), u(y1 - inset)], radius=u(3), fill=MINT_SHADE)
    pen.rrect(x0, y0, x1, y1, 9, None)  # re-stroke outline over the bands
    mid = (y0 + y1) / 2
    for dx in (0, 5.5):
        pen.stroke([(grip_x + dx, mid - 6), (grip_x + dx, mid + 6)], lw * 0.62)


def scene_full(pen):
    lw = pen.lw
    # cables first (behind bodies)
    pen.bezier((10, 50), (-1, 50), (-1, 64), (6, 76))
    pen.bezier((90, 50), (101, 50), (101, 36), (94, 24))
    # male pins (gold), behind the right body
    for y0 in (37, 53):
        pen.rrect(49, y0, 66, y0 + 10, 3.5, GOLD, lw * 0.6)
    # right body (male plug)
    body(pen, 64, 31, 90, 69, 77)
    # socket: body + front flange with two slots
    body(pen, 10, 31, 34, 69, 17)
    pen.rrect(32, 28, 45, 72, 4, MINT)
    for y in (42, 58):
        pen.stroke([(36.5, y), (40.5, y)], lw * 0.5)
    # spark ticks in the gap: 3 above, 3 below
    for cx, tilt in ((47, -3.5), (54, 0), (61, 3.5)):
        pen.stroke([(cx + tilt * 0.4, 27), (cx + tilt, 20)], lw * 0.7)
        pen.stroke([(cx + tilt * 0.4, 73), (cx + tilt, 80)], lw * 0.7)


def scene_simple(pen):
    """16 px: just the male plug (gold pins, outlined pale body, short cable)."""
    lw = pen.lw
    pen.bezier((80, 50), (96, 50), (96, 30), (88, 18), lw)
    for y0 in (30, 56):
        pen.rrect(4, y0, 40, y0 + 14, 4, GOLD, lw * 0.55)
    body(pen, 36, 22, 82, 78, 54)


def render32(outline):
    """32 px variant: horizontal (no tilt), no cables, one spark tick above and one below the gap.
    Drawn at 8x (1 px = 8 work px) and downscaled with LANCZOS; outline alpha is then snapped for crisp edges."""
    k = 8
    W = 32 * k
    im = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)

    def rr(x0, y0, x1, y1, r, fill, lw):
        d.rounded_rectangle([x0 * k, y0 * k, x1 * k, y1 * k], radius=r * k, fill=fill, outline=outline, width=round(lw * k))

    def line(x0, y0, x1, y1, lw):
        w = lw * k
        d.line([(x0 * k, y0 * k), (x1 * k, y1 * k)], fill=outline, width=round(w))
        for x, y in ((x0, y0), (x1, y1)):
            d.ellipse([x * k - w / 2, y * k - w / 2, x * k + w / 2, y * k + w / 2], fill=outline)

    def body(x0, y0, x1, y1, grip_x):
        rr(x0, y0, x1, y1, 3, MINT, 2)
        i = 1.0 + 0.4
        d.rounded_rectangle([(x0 + i) * k, (y0 + i) * k, (x1 - i) * k, (y0 + i + 2.2) * k], radius=1 * k, fill=MINT_LIGHT)
        d.rounded_rectangle([(x0 + i) * k, (y1 - i - 2.0) * k, (x1 - i) * k, (y1 - i) * k], radius=1 * k, fill=MINT_SHADE)
        rr(x0, y0, x1, y1, 3, None, 2)
        mid = (y0 + y1) / 2
        line(grip_x, mid - 2.8, grip_x, mid + 2.8, 1.6)

    # gold pins (behind the male body); tips at x=16, socket lip ends at x=14.5
    for y0 in (10.5, 17.5):
        rr(16, y0, 22.5, y0 + 4, 1.2, GOLD, 1.0)
    body(21, 7, 31, 25, 26)      # male plug
    body(1, 7, 11.5, 25, 6)      # socket body
    rr(10.5, 5.5, 14.5, 26.5, 1.5, MINT, 1.6)  # socket lip
    # one spark tick above and one below the gap
    line(15.5, 1.8, 15.5, 4.2, 2.0)
    line(15.5, 27.8, 15.5, 30.2, 2.0)

    out = im.resize((32, 32), Image.LANCZOS)
    # snap the outline's alpha so edges stay crisp (fills keep their anti-aliasing)
    px = out.load()
    for y in range(32):
        for x in range(32):
            r, g, b, a = px[x, y]
            if a >= 170:
                px[x, y] = (r, g, b, 255)
            elif a < 40:
                px[x, y] = (r, g, b, 0)
    return out


def render(size, outline):
    if size == 32:
        return render32(outline)
    simple = size <= 16
    lw = {96: 4.8, 32: 6.8, 16: 9.5}.get(size, 5.5)
    im = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    pen = Pen(ImageDraw.Draw(im), outline, lw)
    (scene_simple if simple else scene_full)(pen)
    im = im.rotate(TILT_DEG, resample=Image.BICUBIC, center=(S / 2, S / 2))
    n = round(S * SCENE_SCALE)
    inner = im.resize((n, n), Image.LANCZOS)
    out = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    out.paste(inner, ((S - n) // 2, (S - n) // 2), inner)
    return out.resize((size, size), Image.LANCZOS)


def save(im, path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    im.save(path)
    print("wrote", os.path.relpath(path, ROOT))


def preview(path):
    from PIL import ImageFont
    panels = [((243, 243, 243, 255), CHARCOAL), ((38, 40, 44, 255), LIGHT_OUTLINE)]
    items = [(96, 3), (32, 6), (16, 10)]  # (size, zoom)
    w = sum(s * z for s, z in items) + 20 * (len(items) + 1)
    h = 96 * 3 + 40
    sheet = Image.new("RGBA", (w, h * 2), (255, 255, 255, 255))
    font = ImageFont.load_default()
    for row, (bg, outline) in enumerate(panels):
        panel = Image.new("RGBA", (w, h), bg)
        pd = ImageDraw.Draw(panel)
        x = 20
        for size, zoom in items:
            ic = render(size, outline).resize((size * zoom, size * zoom), Image.NEAREST)
            panel.paste(ic, (x, 10), ic)
            pd.text((x, 10 + size * zoom + 4), "%d px" % size, fill=outline, font=font)
            x += size * zoom + 20
        sheet.paste(panel, (0, row * h))
    save(sheet, path)


def main():
    res = os.path.join(ROOT, "src", "BIMRadar.Mcp.Revit", "Resources")
    save(render(16, CHARCOAL), os.path.join(res, "plug16.png"))
    save(render(32, CHARCOAL), os.path.join(res, "plug32.png"))
    btn = os.path.join(ROOT, "deploy", "pyrevit", "BIMRadar-MCP.extension", "BIMRadar.tab", "MCP.panel", "Status.pushbutton")
    save(render(96, CHARCOAL), os.path.join(btn, "icon.png"))
    save(render(96, LIGHT_OUTLINE), os.path.join(btn, "icon.dark.png"))
    preview(os.path.join(ROOT, "docs", "assets", "plug-icon-preview.png"))


if __name__ == "__main__":
    main()
