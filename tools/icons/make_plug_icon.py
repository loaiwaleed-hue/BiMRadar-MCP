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
  src/BIMRadar.Mcp.Revit/Resources/stop16.png, stop32.png        (Stop button: same artwork, orange-red male plug, no sparks)
  .../MCP.panel/Start.pushbutton and Stop.pushbutton icon.png / icon.dark.png
  docs/assets/plug-icon-preview.png
  src/BIMRadar.Mcp.Navisworks/Ribbon/Images/{clashes,start,stop,status}{16,32}.png   (only these with --navisworks)
"""
import os
import sys
from PIL import Image, ImageDraw

S = 768  # working canvas (24 work px per grid unit); downsampled with LANCZOS
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))

# Palette matched to the other BIMRadar icons (flat Revit-style colours)
CHARCOAL = (32, 48, 64, 255)          # dark slate outline #203040
LIGHT_OUTLINE = (230, 230, 230, 255)  # outline for dark themes
SLATE = (144, 160, 176, 255)          # socket body #90a0b0
SLATE_SHADE = (96, 112, 128, 255)     # #607080
SLATE_LIGHT = (224, 224, 240, 255)    # highlight #e0e0f0
BLUE = (48, 128, 240, 255)            # male plug body #3080f0
BLUE_SHADE = (16, 64, 208, 255)       # #1040d0
BLUE_LIGHT = (144, 192, 250, 255)     # highlight (lightened accent blue)
GOLD = (240, 192, 16, 255)            # pins, yellow #f0c010
SPARK = (224, 80, 0, 255)             # sparks, orange #e05000
STOP_FILL = (224, 80, 0, 255)         # "stop" variant: male plug turns orange-red
STOP_SHADE = (160, 48, 0, 255)
STOP_LIGHT = (244, 160, 112, 255)
STATUS_SHADE = (64, 80, 96, 255)      # "status" variant (Navisworks): male plug turns slate

# stroke-width multiplier per output size (outline is 2 grid units * multiplier)
STROKE = {96: 0.75, 32: 1.0, 16: 1.3}


def render(size, outline, variant="plug"):
    k = S / 32.0
    m = STROKE.get(size, 1.0)
    grips = size > 16
    im = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)

    def rr(x0, y0, x1, y1, r, fill, lw):
        d.rounded_rectangle([x0 * k, y0 * k, x1 * k, y1 * k], radius=r * k, fill=fill, outline=outline, width=round(lw * m * k))

    def line(x0, y0, x1, y1, lw, color=None):
        color = color or outline
        w = lw * m * k
        d.line([(x0 * k, y0 * k), (x1 * k, y1 * k)], fill=color, width=round(w))
        for x, y in ((x0, y0), (x1, y1)):
            d.ellipse([x * k - w / 2, y * k - w / 2, x * k + w / 2, y * k + w / 2], fill=color)

    def body(x0, y0, x1, y1, grip_x, fill, light, shade):
        rr(x0, y0, x1, y1, 3, fill, 2)
        i = 1.0 * m + 0.4
        d.rounded_rectangle([(x0 + i) * k, (y0 + i) * k, (x1 - i) * k, (y0 + i + 2.2) * k], radius=k, fill=light)
        d.rounded_rectangle([(x0 + i) * k, (y1 - i - 2.0) * k, (x1 - i) * k, (y1 - i) * k], radius=k, fill=shade)
        rr(x0, y0, x1, y1, 3, None, 2)
        if grips:
            mid = (y0 + y1) / 2
            line(grip_x, mid - 2.8, grip_x, mid + 2.8, 1.6)

    # gold pins (behind the male body); tips at x=16, socket lip ends at x=14.5
    for y0 in (10.5, 17.5):
        rr(16, y0, 22.5, y0 + 4, 1.2, GOLD, 1.0)
    if variant == "stop":
        body(21, 7, 31, 25, 26, STOP_FILL, STOP_LIGHT, STOP_SHADE)
    elif variant == "status":
        body(21, 7, 31, 25, 26, SLATE_SHADE, SLATE, STATUS_SHADE)
    else:
        body(21, 7, 31, 25, 26, BLUE, BLUE_LIGHT, BLUE_SHADE)      # male plug
    body(1, 7, 11.5, 25, 6, SLATE, SLATE_LIGHT, SLATE_SHADE)      # socket body
    rr(10.5, 5.5, 14.5, 26.5, 1.5, SLATE, 1.6)  # socket lip
    # one spark tick above and one below the gap
    if variant != "stop":  # the stop variant has no sparks: the connection is cut
        line(15.5, 1.8, 15.5, 4.2, 2.0, SPARK)
        line(15.5, 27.8, 15.5, 30.2, 2.0, SPARK)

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


def render_clashes(size):
    """The Clashes button: two elements crossing, the slate one and the blue one, with the clash in orange."""
    k = S / 32.0
    m = STROKE.get(size, 1.0)
    im = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)

    def rr(x0, y0, x1, y1, r, fill, lw):
        d.rounded_rectangle([x0 * k, y0 * k, x1 * k, y1 * k], radius=r * k, fill=fill,
                            outline=CHARCOAL if lw else None, width=round(lw * m * k))

    rr(2, 11, 30, 21, 2.5, BLUE, 2)     # the run (a duct or pipe)
    rr(11, 2, 21, 30, 2.5, SLATE, 2)    # the element it goes through
    rr(11, 11, 21, 21, 1.5, SPARK, 2)   # where they clash
    if size > 16:
        rr(14.3, 14.3, 17.7, 17.7, 1.2, GOLD, 0)

    out = im.resize((size, size), Image.LANCZOS)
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


def navisworks():
    """Ribbon icons of the Navisworks plugin: Clashes, Start (blue), Stop (orange), Status (slate)."""
    folder = os.path.join(ROOT, "src", "BIMRadar.Mcp.Navisworks", "Ribbon", "Images")
    for size in (16, 32):
        save(render_clashes(size), os.path.join(folder, "clashes%d.png" % size))
    for name, variant in (("start", "plug"), ("stop", "stop"), ("status", "status")):
        for size in (16, 32):
            save(render(size, CHARCOAL, variant), os.path.join(folder, "%s%d.png" % (name, size)))


def main():
    res = os.path.join(ROOT, "src", "BIMRadar.Mcp.Revit", "Resources")
    save(render(16, CHARCOAL), os.path.join(res, "plug16.png"))
    save(render(32, CHARCOAL), os.path.join(res, "plug32.png"))
    btn = os.path.join(ROOT, "deploy", "pyrevit", "BIMRadar-MCP.extension", "BIMRadar.tab", "MCP.panel", "Status.pushbutton")
    save(render(96, CHARCOAL), os.path.join(btn, "icon.png"))
    save(render(96, LIGHT_OUTLINE), os.path.join(btn, "icon.dark.png"))

    # Stop variant (add-in resources) and the pyRevit Start / Stop buttons
    save(render(16, CHARCOAL, "stop"), os.path.join(res, "stop16.png"))
    save(render(32, CHARCOAL, "stop"), os.path.join(res, "stop32.png"))
    panel = os.path.dirname(btn)
    for name, variant in (("Start", "plug"), ("Stop", "stop")):
        folder = os.path.join(panel, name + ".pushbutton")
        save(render(96, CHARCOAL, variant), os.path.join(folder, "icon.png"))
        save(render(96, LIGHT_OUTLINE, variant), os.path.join(folder, "icon.dark.png"))
    preview(os.path.join(ROOT, "docs", "assets", "plug-icon-preview.png"))


if __name__ == "__main__":
    if "--navisworks" in sys.argv[1:]:
        navisworks()  # only the Navisworks icons; the Revit and pyRevit files are left alone
    else:
        main()
        navisworks()
