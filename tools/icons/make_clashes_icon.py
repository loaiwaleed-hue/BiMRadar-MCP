"""Draws the Clashes icon: a red and a green box running into each other, the overlap in yellow.

Writes the Navisworks and Revit ribbon icons (16, 32) and the pyRevit button icon (96). Needs Pillow.
"""
import os
from PIL import Image, ImageDraw

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
SLATE, RED, GREEN, YELLOW = (0x20, 0x30, 0x40, 255), (0xE1, 0x23, 0x3C, 255), (0x28, 0xB4, 0x46, 255), (0xF0, 0xC0, 0x10, 255)


def draw(size, dark=False):
    """Coordinates are on a 32 x 32 grid; drawn at 16 times and scaled down."""
    k = 16
    im = Image.new("RGBA", (32 * k, 32 * k), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    line = (0xF0, 0xF4, 0xF8, 255) if dark else SLATE
    width = int(k * (2.0 if size <= 16 else 1.5))

    def box(x0, y0, x1, y1, fill):
        d.rectangle([x0 * k, y0 * k, x1 * k, y1 * k], fill=fill, outline=line, width=width)

    box(2, 2, 20, 20, RED)
    box(12, 12, 30, 30, GREEN)
    box(12, 12, 20, 20, YELLOW)
    return im.resize((size, size), Image.LANCZOS)


def main():
    for folder in (("src", "BIMRadar.Mcp.Navisworks", "Ribbon", "Images"), ("src", "BIMRadar.Mcp.Revit", "Resources")):
        for size in (16, 32):
            draw(size).save(os.path.join(ROOT, *folder, "clashes%d.png" % size))
    button = os.path.join(ROOT, "deploy", "pyrevit", "BIMRadar-MCP.extension", "BIMRadar.tab", "MCP.panel", "Clashes.pushbutton")
    draw(96).save(os.path.join(button, "icon.png"))
    draw(96, True).save(os.path.join(button, "icon.dark.png"))


if __name__ == "__main__":
    main()
