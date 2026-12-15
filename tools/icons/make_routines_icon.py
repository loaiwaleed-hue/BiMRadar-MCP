#!/usr/bin/env python3
"""Generates the BIMRadar "Routines" dropdown icon and the small "Manage" icon (original flat line-art, drawn with Pillow).

Same method as make_plug_icon.py: ONE design for every size, drawn on a 32-unit grid and scaled per size; only the
stroke width changes (thicker at 16 px). Palette is the BIMRadar one: slate #203040 / #607080 / #90a0b0, blue #3080f0,
yellow #f0c010, orange #e05000.

  Routines : a list card (three rows, blue bullets) with a gold "run" badge and an orange play triangle in front.
  Manage   : three slider tracks with a blue, a yellow and an orange knob.

Run from anywhere:  python tools/icons/make_routines_icon.py
Writes:
  src/BIMRadar.Mcp.Revit/Resources/routines16.png, routines32.png   (the Routines dropdown: Image / LargeImage)
  src/BIMRadar.Mcp.Revit/Resources/manage16.png, manage32.png       (the Manage item)
  docs/assets/routines-icon-preview.png
"""
import os
from PIL import Image, ImageDraw

S = 768  # working canvas (24 work px per grid unit); downsampled with LANCZOS
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))

CHARCOAL = (32, 48, 64, 255)          # dark slate outline #203040
LIGHT_OUTLINE = (230, 230, 230, 255)  # outline for the dark preview
SLATE = (144, 160, 176, 255)          # card body #90a0b0
SLATE_SHADE = (96, 112, 128, 255)     # #607080
SLATE_LIGHT = (224, 224, 240, 255)    # highlight #e0e0f0
BLUE = (48, 128, 240, 255)            # #3080f0
GOLD = (240, 192, 16, 255)            # #f0c010
ORANGE = (224, 80, 0, 255)            # #e05000

STROKE = {32: 1.0, 16: 1.15}          # outline width multiplier per output size


def canvas():
    im = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    return im, ImageDraw.Draw(im)


def finish(im, size):
    out = im.resize((size, size), Image.LANCZOS)
    if size <= 32:
        px = out.load()  # snap alpha so outlines stay crisp at small sizes
        for y in range(size):
            for x in range(size):
                r, g, b, a = px[x, y]
                if a >= 170:
                    px[x, y] = (r, g, b, 255)
                elif a < 40:
                    px[x, y] = (r, g, b, 0)
    return out


def routines(size, outline):
    k = S / 32.0
    m = STROKE.get(size, 1.0)
    im, d = canvas()

    def lw(units):
        return max(1, round(units * m * k))

    def ellipse(cx, cy, r, fill, width=2.0):
        d.ellipse([(cx - r) * k, (cy - r) * k, (cx + r) * k, (cy + r) * k], fill=fill, outline=outline, width=lw(width))

    # list card
    d.rounded_rectangle([2 * k, 2 * k, 22 * k, 29 * k], radius=3 * k, fill=SLATE, outline=outline, width=lw(2))
    i = 1.0 * m + 0.4
    d.rounded_rectangle([(2 + i) * k, (2 + i) * k, (22 - i) * k, (2 + i + 2.4) * k], radius=k, fill=SLATE_LIGHT)
    d.rounded_rectangle([(2 + i) * k, (29 - i - 2.2) * k, (22 - i) * k, (29 - i) * k], radius=k, fill=SLATE_SHADE)
    d.rounded_rectangle([2 * k, 2 * k, 22 * k, 29 * k], radius=3 * k, outline=outline, width=lw(2))
    small = size <= 16
    # three rows: blue bullet + a line (at 16 px: the bullets only, bigger, in the free upper part of the card)
    for y in (8.5, 14.5, 20.5) if small else (9.5, 15.5, 21.5):
        ellipse(8.2 if small else 7.2, y, 2.3 if small else 1.7, BLUE, 1.0 if small else 1.2)
        if small:
            continue
        w = lw(1.8)
        d.line([(11.2 * k, y * k), (18 * k, y * k)], fill=outline, width=w)
        for x in (11.2, 18):
            d.ellipse([x * k - w / 2, y * k - w / 2, x * k + w / 2, y * k + w / 2], fill=outline)
    # run badge in front, bottom right: gold disc, orange play triangle
    if small:
        ellipse(22.6, 22.2, 9.0, GOLD, 1.6)
        tri = [(19.2, 16.6), (19.2, 27.8), (28.4, 22.2)]
    else:
        ellipse(23.2, 22.6, 8.2, GOLD, 2)
        tri = [(20.6, 17.9), (20.6, 27.3), (28.2, 22.6)]
    d.polygon([(x * k, y * k) for x, y in tri], fill=ORANGE)
    if not small:
        d.line([(x * k, y * k) for x, y in tri + [tri[0]]], fill=outline, width=lw(1.5), joint="curve")
    return finish(im, size)


def manage(size, outline):
    k = S / 32.0
    m = STROKE.get(size, 1.0)
    im, d = canvas()

    def lw(units):
        return max(1, round(units * m * k))

    small = size <= 16
    # tracks
    for y in (7.5, 16, 24.5):
        w = lw(2.2 if small else 2.6)
        d.line([(3.5 * k, y * k), (28.5 * k, y * k)], fill=outline, width=w)
        for x in (3.5, 28.5):
            d.ellipse([x * k - w / 2, y * k - w / 2, x * k + w / 2, y * k + w / 2], fill=outline)
    # knobs
    for (cx, cy, color) in ((11, 7.5, BLUE), (21.5, 16, GOLD), (14, 24.5, ORANGE)):
        r = 5.0 if small else 4.0
        d.ellipse([(cx - r) * k, (cy - r) * k, (cx + r) * k, (cy + r) * k], fill=color, outline=outline, width=lw(1.6 if small else 2))
    return finish(im, size)


def save(im, path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    im.save(path)
    print("wrote", os.path.relpath(path, ROOT))


def preview(path):
    from PIL import ImageFont
    panels = [((243, 243, 243, 255), CHARCOAL), ((38, 40, 44, 255), LIGHT_OUTLINE)]
    items = [(routines, 32, 6), (routines, 16, 10), (manage, 32, 6), (manage, 16, 10)]
    w = sum(s * z for _, s, z in items) + 20 * (len(items) + 1)
    h = 32 * 6 + 40
    sheet = Image.new("RGBA", (w, h * 2), (255, 255, 255, 255))
    font = ImageFont.load_default()
    for row, (bg, outline) in enumerate(panels):
        panel = Image.new("RGBA", (w, h), bg)
        pd = ImageDraw.Draw(panel)
        x = 20
        for fn, size, zoom in items:
            ic = fn(size, outline).resize((size * zoom, size * zoom), Image.NEAREST)
            panel.paste(ic, (x, 10), ic)
            pd.text((x, 10 + size * zoom + 4), "%s %d px" % (fn.__name__, size), fill=outline, font=font)
            x += size * zoom + 20
        sheet.paste(panel, (0, row * h))
    save(sheet, path)


def main():
    res = os.path.join(ROOT, "src", "BIMRadar.Mcp.Revit", "Resources")
    for size in (16, 32):
        save(routines(size, CHARCOAL), os.path.join(res, "routines%d.png" % size))
        save(manage(size, CHARCOAL), os.path.join(res, "manage%d.png" % size))
    preview(os.path.join(ROOT, "docs", "assets", "routines-icon-preview.png"))


if __name__ == "__main__":
    main()
