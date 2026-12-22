#!/usr/bin/env python3
"""Generates the BIMRadar MCP "Settings" icon (original flat line-art, drawn with Pillow): two on/off switches, the upper one on (blue), the lower one off (slate).

Run from anywhere:  python tools/icons/make_settings_icon.py
Writes:
  src/BIMRadar.Mcp.Revit/Resources/settings16.png, settings32.png
  deploy/pyrevit/BIMRadar-MCP.extension/BIMRadar.tab/MCP.panel/Settings.pushbutton/icon.png and icon.dark.png (96x96)
"""
import os
from PIL import Image, ImageDraw

S = 768
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
CHARCOAL = (32, 48, 64, 255)          # #203040
LIGHT_OUTLINE = (230, 230, 230, 255)  # outline for dark themes
SLATE = (144, 160, 176, 255)          # #90a0b0
BLUE = (48, 128, 240, 255)            # #3080f0
GOLD = (240, 192, 16, 255)            # #f0c010
WHITE = (255, 255, 255, 255)
STROKE = {96: 0.75, 32: 1.0, 16: 1.3}


def render(size, outline):
    k = S / 32.0
    lw = round(2 * STROKE.get(size, 1.0) * k)
    im = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    for y, fill, knob_x, knob in ((3, BLUE, 23, WHITE), (18, SLATE, 9, GOLD)):
        d.rounded_rectangle([2 * k, y * k, 30 * k, (y + 11) * k], radius=5.5 * k, fill=fill, outline=outline, width=lw)
        d.ellipse([(knob_x - 4.5) * k, (y + 1) * k, (knob_x + 4.5) * k, (y + 10) * k], fill=knob, outline=outline, width=lw)
    out = im.resize((size, size), Image.LANCZOS)
    if size <= 32:
        px = out.load()
        for yy in range(size):
            for xx in range(size):
                r, g, b, a = px[xx, yy]
                if a >= 170:
                    px[xx, yy] = (r, g, b, 255)
                elif a < 40:
                    px[xx, yy] = (r, g, b, 0)
    return out


def save(im, path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    im.save(path)
    print("wrote", os.path.relpath(path, ROOT))


def main():
    res = os.path.join(ROOT, "src", "BIMRadar.Mcp.Revit", "Resources")
    save(render(16, CHARCOAL), os.path.join(res, "settings16.png"))
    save(render(32, CHARCOAL), os.path.join(res, "settings32.png"))
    btn = os.path.join(ROOT, "deploy", "pyrevit", "BIMRadar-MCP.extension", "BIMRadar.tab", "MCP.panel", "Settings.pushbutton")
    save(render(96, CHARCOAL), os.path.join(btn, "icon.png"))
    save(render(96, LIGHT_OUTLINE), os.path.join(btn, "icon.dark.png"))


if __name__ == "__main__":
    main()
