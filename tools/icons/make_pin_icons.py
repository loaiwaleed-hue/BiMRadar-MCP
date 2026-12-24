#!/usr/bin/env python3
"""Generates the built-in icons for pinned ribbon buttons (original flat line-art, drawn with Pillow).

Same method as make_plug_icon.py: ONE design per icon for both sizes, drawn on a 32-unit grid and scaled; only the stroke width changes.
Palette is the BIMRadar one: slate #203040 / #607080 / #90a0b0, blue #3080f0, yellow #f0c010, orange #e05000.
The names must match PinIcons.BuiltIn in src/Shared/Pins/PinModel.cs.

Run from anywhere:  python tools/icons/make_pin_icons.py
Writes src/BIMRadar.Mcp.Revit/Resources/pins/pin-<name>16.png and pin-<name>32.png, and docs/assets/pin-icons-preview.png
"""
import os
from PIL import Image, ImageDraw, ImageFont

S = 768
K = S / 32.0
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))

INK = (32, 48, 64, 255)
MID = (96, 112, 128, 255)
SLATE = (144, 160, 176, 255)
PALE = (224, 224, 240, 255)
BLUE = (48, 128, 240, 255)
GOLD = (240, 192, 16, 255)
ORANGE = (224, 80, 0, 255)

STROKE = {32: 1.0, 16: 1.25}


class Pen:
    def __init__(self, m):
        self.m = m
        self.im = Image.new("RGBA", (S, S), (0, 0, 0, 0))
        self.d = ImageDraw.Draw(self.im)

    def w(self, units):
        return max(1, round(units * self.m * K))

    def box(self, x0, y0, x1, y1, r, fill, lw=2.0):
        self.d.rounded_rectangle([x0 * K, y0 * K, x1 * K, y1 * K], radius=r * K, fill=fill, outline=INK if lw else None, width=self.w(lw) if lw else 1)

    def disc(self, cx, cy, r, fill, lw=2.0):
        self.d.ellipse([(cx - r) * K, (cy - r) * K, (cx + r) * K, (cy + r) * K], fill=fill, outline=INK if lw else None, width=self.w(lw) if lw else 1)

    def poly(self, pts, fill, lw=2.0):
        self.d.polygon([(x * K, y * K) for x, y in pts], fill=fill)
        if lw:
            self.line(pts + [pts[0]], lw)

    def line(self, pts, lw, color=INK):
        w = self.w(lw)
        self.d.line([(x * K, y * K) for x, y in pts], fill=color, width=w, joint="curve")
        for x, y in pts:
            self.d.ellipse([x * K - w / 2, y * K - w / 2, x * K + w / 2, y * K + w / 2], fill=color)


def play(p, small):
    p.disc(16, 16, 13.5, BLUE)
    p.poly([(12, 8.5), (12, 23.5), (24, 16)], GOLD, 1.5)


def list_(p, small):
    p.box(5, 2, 27, 30, 3, PALE)
    for y in (9, 16, 23):
        p.disc(10.5, y, 2.2, BLUE, 0)
        p.line([(15, y), (22, y)], 2.4, MID)


def check(p, small):
    p.box(3, 3, 29, 29, 5, PALE)
    p.line([(9, 17), (14, 22), (24, 10)], 6, INK)
    p.line([(9, 17), (14, 22), (24, 10)], 3, BLUE)


def tag(p, small):
    p.poly([(3, 3), (17, 3), (29, 15), (15, 29), (3, 17)], GOLD)
    p.disc(10, 10, 3, PALE, 1.6)


def door(p, small):
    p.box(6, 3, 26, 29, 1.5, SLATE)
    p.poly([(9, 6), (20, 9), (20, 29), (9, 29)], BLUE, 1.6)
    p.disc(16.5, 19, 1.8, GOLD, 0)
    p.line([(3, 29.5), (29, 29.5)], 2)


def ruler(p, small):
    p.poly([(3, 22), (22, 3), (29, 10), (10, 29)], GOLD)
    for x, y in ((9, 16), (13, 12), (17, 8)) if small else ((7, 18), (11, 14), (15, 10), (19, 6)):
        p.line([(x, y), (x + 3.5, y + 3.5)], 1.6)


def sheet(p, small):
    p.poly([(6, 2), (20, 2), (26, 8), (26, 30), (6, 30)], PALE)
    p.poly([(20, 2), (20, 8), (26, 8)], SLATE, 1.6)
    p.box(10, 13, 22, 20, 0.5, BLUE, 1.4)
    p.line([(10, 25), (22, 25)], 2.2, MID)


def export(p, small):
    p.box(3, 14, 25, 29, 3, SLATE)
    p.line([(13, 21), (25, 9)], 6.5)
    p.line([(13, 21), (25, 9)], 3, ORANGE)
    p.poly([(17, 3), (30, 3), (30, 16)], ORANGE, 1.8)


def search(p, small):
    p.line([(19, 19), (28, 28)], 6.5)
    p.line([(19, 19), (27, 27)], 2.5, GOLD)
    p.disc(13, 13, 10.5, PALE, 2.6)
    p.disc(13, 13, 5.5, BLUE, 0)


def brush(p, small):
    p.line([(28, 4), (17, 15)], 6.5)
    p.line([(28, 4), (17, 15)], 3, GOLD)
    p.poly([(12, 13), (19, 20), (16, 23), (9, 16)], SLATE, 1.8)
    p.poly([(9, 16), (16, 23), (12, 29), (3, 29), (3, 21)], BLUE, 1.8)


def warning(p, small):
    p.poly([(16, 3), (30, 28), (2, 28)], GOLD)
    p.line([(16, 12), (16, 19)], 3.6)
    p.disc(16, 24, 2, INK, 0)


def star(p, small):
    p.poly([(16, 2), (20.2, 11.4), (30.4, 12.4), (22.7, 19.2), (25, 29.2), (16, 24), (7, 29.2), (9.3, 19.2), (1.6, 12.4), (11.8, 11.4)], ORANGE, 1.8)


ICONS = [("play", play), ("list", list_), ("check", check), ("tag", tag), ("door", door), ("ruler", ruler),
         ("sheet", sheet), ("export", export), ("search", search), ("brush", brush), ("warning", warning), ("star", star)]


def render(fn, size):
    p = Pen(STROKE[size])
    fn(p, size <= 16)
    out = p.im.resize((size, size), Image.LANCZOS)
    px = out.load()  # snap alpha so outlines stay crisp at small sizes
    for y in range(size):
        for x in range(size):
            r, g, b, a = px[x, y]
            if a >= 170:
                px[x, y] = (r, g, b, 255)
            elif a < 40:
                px[x, y] = (r, g, b, 0)
    return out


def main():
    folder = os.path.join(ROOT, "src", "BIMRadar.Mcp.Revit", "Resources", "pins")
    os.makedirs(folder, exist_ok=True)
    sheet_ = Image.new("RGBA", (len(ICONS) * 140, 320), (243, 243, 243, 255))
    d = ImageDraw.Draw(sheet_)
    font = ImageFont.load_default()
    for i, (name, fn) in enumerate(ICONS):
        for size in (16, 32):
            im = render(fn, size)
            im.save(os.path.join(folder, "pin-%s%d.png" % (name, size)), dpi=(96, 96))
            big = im.resize((128, 128), Image.NEAREST)
            sheet_.paste(big, (i * 140 + 6, 10 if size == 32 else 160), big)
        d.text((i * 140 + 6, 300), name, fill=INK, font=font)
    out = os.path.join(ROOT, "docs", "assets", "pin-icons-preview.png")
    sheet_.save(out)
    print("wrote", len(ICONS) * 2, "icons and", os.path.relpath(out, ROOT))


if __name__ == "__main__":
    main()
