#!/usr/bin/env python3
"""Generates the BIMRadar MCP "plug" icon (original artwork, drawn with Pillow).

Run from anywhere:  python tools/icons/make_plug_icon.py
Writes:
  src/BIMRadar.Mcp.Revit/Resources/plug16.png   (ribbon Image)
  src/BIMRadar.Mcp.Revit/Resources/plug32.png   (ribbon LargeImage)
  deploy/pyrevit/BIMRadar-MCP.extension/BIMRadar.tab/MCP.panel/Status.pushbutton/icon.png      (96x96)
  deploy/pyrevit/BIMRadar-MCP.extension/BIMRadar.tab/MCP.panel/Status.pushbutton/icon.dark.png (96x96, light outline)
"""
import os
from PIL import Image, ImageDraw

S = 1024  # work at 1024, then downsample with LANCZOS
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))

BLUE = (37, 99, 235, 255)
BLUE_LIGHT = (96, 165, 250, 255)
BLUE_DARK = (30, 64, 175, 255)
ORANGE = (249, 115, 22, 255)
YELLOW = (253, 224, 71, 255)
CABLE = (55, 65, 81, 255)
CABLE_LIGHT = (107, 114, 128, 255)


def u(v):
    """Coordinates are designed on a 100-unit grid."""
    return v * S / 100.0


def draw_plug(outline=None):
    im = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)

    def rrect(x0, y0, x1, y1, r, fill):
        if outline:
            d.rounded_rectangle([u(x0 - 2), u(y0 - 2), u(x1 + 2), u(y1 + 2)], radius=u(r + 2), fill=outline)
        d.rounded_rectangle([u(x0), u(y0), u(x1), u(y1)], radius=u(r), fill=fill)

    # cable (drawn first, goes behind the neck)
    rrect(43, 76, 57, 99, 5, CABLE)
    d.rounded_rectangle([u(46), u(78), u(50), u(98)], radius=u(2), fill=CABLE_LIGHT)
    # prongs
    for x0 in (30, 58):
        rrect(x0, 6, x0 + 12, 42, 4, ORANGE)
        d.rounded_rectangle([u(x0 + 2), u(8), u(x0 + 5), u(40)], radius=u(1.5), fill=YELLOW)
    # neck + body
    rrect(36, 66, 64, 84, 6, BLUE_DARK)
    rrect(16, 36, 84, 74, 12, BLUE)
    # body highlight band + indicator dot
    d.rounded_rectangle([u(22), u(40), u(78), u(48)], radius=u(4), fill=BLUE_LIGHT)
    d.ellipse([u(44), u(55), u(56), u(67)], fill=YELLOW)
    return im


def save(im, size, path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    im.resize((size, size), Image.LANCZOS).save(path)
    print("wrote", os.path.relpath(path, ROOT))


def main():
    plug = draw_plug()
    res = os.path.join(ROOT, "src", "BIMRadar.Mcp.Revit", "Resources")
    save(plug, 16, os.path.join(res, "plug16.png"))
    save(plug, 32, os.path.join(res, "plug32.png"))
    btn = os.path.join(ROOT, "deploy", "pyrevit", "BIMRadar-MCP.extension", "BIMRadar.tab", "MCP.panel", "Status.pushbutton")
    save(plug, 96, os.path.join(btn, "icon.png"))
    save(draw_plug(outline=(255, 255, 255, 230)), 96, os.path.join(btn, "icon.dark.png"))


if __name__ == "__main__":
    main()
