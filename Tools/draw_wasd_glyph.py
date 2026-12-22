"""WASD keycap glyph (29×23) in the LMB glyph's palette, for the camera tutorial cue (TutorialManager).
uv run --with pillow python3 Tools/draw_wasd_glyph.py <out.png>"""
import sys
from PIL import Image

K, FACE, SHADE = (38, 24, 18, 255), (214, 200, 176, 255), (168, 152, 128, 255)
GLYPH = {
    'W': ["X...X", "X...X", "X.X.X", "X.X.X", ".X.X."],
    'A': [".XXX.", "X...X", "XXXXX", "X...X", "X...X"],
    'S': [".XXXX", "X....", ".XXX.", "....X", "XXXX."],
    'D': ["XXXX.", "X...X", "X...X", "X...X", "XXXX."],
}
KW, KH = 9, 11   # key: outline, face rows 1-7 (letter on 2-6), shade rows 8-9

def key(im, x0, y0, ch):
    for y in range(KH):
        for x in range(KW):
            edge = x in (0, KW - 1) or y in (0, KH - 1)
            corner = x in (0, KW - 1) and y in (0, KH - 1)
            if corner: continue
            im.putpixel((x0 + x, y0 + y), K if edge else SHADE if y >= 8 else FACE)
    for r, row in enumerate(GLYPH[ch]):
        for c, v in enumerate(row):
            if v == 'X': im.putpixel((x0 + 2 + c, y0 + 2 + r), K)

im = Image.new('RGBA', (3 * KW + 2, 2 * KH + 1), (0, 0, 0, 0))
key(im, KW + 1, 0, 'W')
for i, ch in enumerate('ASD'): key(im, i * (KW + 1), KH + 1, ch)
im.save(sys.argv[1])
