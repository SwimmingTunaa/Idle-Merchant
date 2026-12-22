"""Duty board art in the top-nav sign's palette (wooden board.png):
board_planks.png  32x16 tile, two horizontal planks with grain + a butt joint (background-repeat)
board_frame.png   16x16 9-slice frame (slice 5): black outline, rounded corners, dark rim, nails; centre clear
contract_card.png 24x24 9-slice charter (slice 7): vellum, rolled scroll ends top + bottom, ruled red border with corner diamonds
chain.png         5x8 tile (background-repeat y): an oval link face-on over a side-on link, iron in the nails' steel (main menu signs)
uv run --with pillow python3 Tools/draw_duty_board.py Assets/Sprites/UI/DutyBoard"""
import os
import sys
from PIL import Image

OUT = sys.argv[1] if len(sys.argv) > 1 else "."
os.makedirs(OUT, exist_ok=True)

INK = (6, 6, 8, 255)
WOOD = (113, 65, 59, 255)
GRAIN = (91, 49, 56, 255)
HI = (134, 82, 70, 255)
SEAM = (66, 34, 40, 255)
NAIL = (139, 147, 175, 255)
NAIL_HI = (218, 224, 234, 255)
CLEAR = (0, 0, 0, 0)

# ── planks tile ──
p = Image.new("RGBA", (32, 16), WOOD)
for y0 in (0, 8):
    for x in range(32):
        p.putpixel((x, y0), HI)          # top edge catches the light
        p.putpixel((x, y0 + 7), SEAM)    # gap under the plank
for (x0, x1, y) in ((2, 6, 2), (9, 13, 4), (11, 14, 1), (18, 23, 3), (27, 30, 5), (1, 4, 10), (7, 12, 12), (13, 15, 11), (19, 22, 13), (25, 30, 10)):
    for x in range(x0, x1 + 1):
        p.putpixel((x, y), GRAIN)
for y in range(9, 15):
    p.putpixel((10, y), SEAM)            # butt joints, staggered between the planks
for y in range(1, 7):
    p.putpixel((25, y), SEAM)
p.save(os.path.join(OUT, "board_planks.png"))

# ── frame (9-slice, border 5) ──
f = Image.new("RGBA", (16, 16), CLEAR)
for y in range(16):
    for x in range(16):
        edge = min(x, y, 15 - x, 15 - y)
        if edge == 0:
            f.putpixel((x, y), INK)
        elif edge in (1, 2, 3):
            f.putpixel((x, y), GRAIN)
        elif edge == 4:
            f.putpixel((x, y), SEAM)
# light along the rim's top / left, like the sign's bevel
for i in range(1, 15):
    f.putpixel((i, 1), HI)
    f.putpixel((1, i), HI)
# rounded corners: knock out the outer corner pixel, ink the next one in
for (cx, cy, dx, dy) in ((0, 0, 1, 1), (15, 0, -1, 1), (0, 15, 1, -1), (15, 15, -1, -1)):
    f.putpixel((cx, cy), CLEAR)
    f.putpixel((cx + dx, cy + dy), INK)
# nails in each corner of the rim
for (nx, ny) in ((2, 2), (12, 2), (2, 12), (12, 12)):
    f.putpixel((nx, ny), NAIL_HI)
    f.putpixel((nx + 1, ny), NAIL)
    f.putpixel((nx, ny + 1), NAIL)
    f.putpixel((nx + 1, ny + 1), NAIL)
f.save(os.path.join(OUT, "board_frame.png"))

# ── contract charter (9-slice, border 7) ──
VEL = (238, 226, 196, 255)
VEL_SH = (214, 196, 160, 255)
ROLL = (196, 172, 130, 255)
RULE = (150, 52, 46, 255)
c = Image.new("RGBA", (24, 24), VEL)
for x in range(24):
    for y in (0, 23):
        c.putpixel((x, y), INK)
    for y in (1, 2, 21, 22):            # rolled ends: a darker curl top and bottom
        c.putpixel((x, y), ROLL)
    c.putpixel((x, 3), VEL_SH)
    c.putpixel((x, 20), VEL_SH)
for y in range(24):
    c.putpixel((0, y), INK)
    c.putpixel((23, y), INK)
    c.putpixel((1, y), VEL_SH if 3 <= y <= 20 else ROLL)
    c.putpixel((22, y), VEL_SH if 3 <= y <= 20 else ROLL)
for x in range(5, 19):                  # ruled border, inset
    c.putpixel((x, 5), RULE)
    c.putpixel((x, 18), RULE)
for y in range(5, 19):
    c.putpixel((5, y), RULE)
    c.putpixel((18, y), RULE)
for (dx, dy) in ((5, 5), (18, 5), (5, 18), (18, 18)):   # corner diamonds
    for (ox, oy) in ((0, -1), (-1, 0), (1, 0), (0, 1)):
        c.putpixel((dx + ox, dy + oy), RULE)
    c.putpixel((dx, dy), VEL)
for (cx, cy) in ((0, 0), (23, 0), (0, 23), (23, 23)):    # clipped corners
    c.putpixel((cx, cy), CLEAR)
c.save(os.path.join(OUT, "contract_card.png"))
# ── chain tile: oval link face-on, then the next link side-on ──
IRON = (58, 52, 62, 255)
ch = Image.new("RGBA", (5, 8), CLEAR)
for x in (1, 2, 3):
    ch.putpixel((x, 0), INK)
    ch.putpixel((x, 4), INK)
for y in (1, 2, 3):
    ch.putpixel((0, y), INK)
    ch.putpixel((1, y), NAIL)
    ch.putpixel((3, y), IRON)
    ch.putpixel((4, y), INK)
ch.putpixel((2, 5), INK)
ch.putpixel((2, 6), NAIL_HI)
ch.putpixel((2, 7), INK)
ch.save(os.path.join(OUT, "chain.png"))
print("wrote", OUT)
