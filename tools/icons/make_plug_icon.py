#!/usr/bin/env python3
"""Generates the BIMRadar MCP "connect" icon (original flat line-art, drawn with Pillow).

ONE design for every size: two plugs facing each other horizontally, socket on the left and a male plug with
two gold pins on the right, one spark tick above and one below the gap. No cables. The artwork lives on a
32-unit grid and is scaled per size; only stroke widths (and the grip lines at 16 px) change.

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

S = 768  # working canvas (24 work px per grid unit); downsampled with LANCZOS
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))

CHARCOAL = (61, 61, 61, 255)
LIGHT_OUTLINE = (230, 230, 230, 255)
MINT = (207, 227, 223, 255)
MINT_LIGHT = (238, 245, 243, 255)
MINT_SHADE = (169, 196, 191, 255)
GOLD = (217, 178, 122, 255)

# stroke-width multiplier per output size (outline is 2 grid units * multiplier)
STROKE = {96: 0.75, 32: 1.0, 16: 1.3}


def render(size, outline):
    k = S / 32.0
    m = STROKE.get(size, 1.0)
    grips = size > 16
    im = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)

    def rr(x0, y0, x1, y1, r, fill, lw):
        d.rounded_rectangle([x0 * k, y0 * k, x1 * k, y1 * k], radius=r * k, fill=fill, outline=outline, width=round(lw * m * k))

    def line(x0, y0, x1, y1, lw):
        w = lw * m * k
        d.line([(x0 * k, y0 * k), (x1 * k, y1 * k)], fill=outline, width=round(w))
        for x, y in ((x0, y0), (x1, y1)):
            d.ellipse([x * k - w / 2, y * k - w / 2, x * k + w / 2, y * k + w / 2], fill=outline)

    def body(x0, y0, x1, y1, grip_x):
        rr(x0, y0, x1, y1, 3, MINT, 2)
        i = 1.0 * m + 0.4
        d.rounded_rectangle([(x0 + i) * k, (y0 + i) * k, (x1 - i) * k, (y0 + i + 2.2) * k], radius=k, fill=MINT_LIGHT)
        d.rounded_rectangle([(x0 + i) * k, (y1 - i - 2.0) * k, (x1 - i) * k, (y1 - i) * k], radius=k, fill=MINT_SHADE)
        rr(x0, y0, x1, y1, 3, None, 2)
        if grips:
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

    out = im.resize((size, size), Image.LANCZOS)
    if size <= 32:
        # snap alpha so outlines stay crisp at small sizes
        px = out.load()
        for y in range(size):
            for x in range(size):
                r, g, b, a = px[x, y]
                if a >= 170:
                    px[x, y] = (r, g, b, 255)
                elif a < 40:
                    px[x, y] = (r, g, b, 0)
    return out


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
