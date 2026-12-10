# Custom cursors: gauntlet pointer (default), sword (attack), open hand (grab), closed hand (carrying).
# 16x16 pixel maps (fill only; the dark outline is added around every filled pixel), exported at 2x = 32x32 for
# Cursor.SetCursor, plus a 1px gold rim at export size. Style: steel + gold trim + ruby, dark-brown outline (after the cursor pack the user picked as
# reference; drawn fresh, nothing copied).
#   uv run --with pillow python3 Tools/draw_cursors.py <out dir> [--preview <png>]
import sys
from PIL import Image

PAL = {
    'W': (238, 240, 246),   # steel highlight
    'S': (188, 194, 210),   # steel
    'M': (132, 138, 162),   # steel shade
    'D': (84, 86, 108),     # steel deep
    'G': (242, 198, 98),    # gold
    'O': (178, 114, 46),    # gold shade
    'R': (206, 54, 60),     # ruby
    'H': (255, 160, 150),   # ruby glint
    'r': (128, 28, 40),     # ruby deep
    'L': (132, 80, 54),     # leather grip
    'l': (88, 50, 38),      # leather shade
}
OUTLINE = (40, 18, 16)
RIM = (196, 150, 86)    # 1px warm-gold rim outside the outline at export size: keeps the edge on dark dungeons


CURSORS = {
    # hotspot = fingertip
    'cursor_default': ((2, 1), [   # leaning up-left, hand-drawn (a rotation mushed it at 16px)
        "................",
        "..WS............",
        "..WSM...........",
        "...WSM..........",
        "...WSM..........",
        "....DMD.........",
        "....WSM.WM......",
        ".....WSMSSMWM...",
        "..WM.WSMDMDSSM..",
        "..WSMWSSMWSMDM..",
        "...WSSSSSDMDMM..",
        "....DSSSSSSMMD..",
        ".....DSSSSSMD...",
        ".....OGGGRGGO...",
        "......OGRHRGO...",
        "................",
    ]),
    # hotspot = blade tip
    'cursor_attack': ((1, 1), [
        "................",
        ".W..............",
        ".SW.............",
        ".MSW............",
        "..MSW...........",
        "...MSW..........",
        "....MSW.........",
        ".....MSW........",
        "......MSW..O....",
        ".......MSWGO....",
        "........MGGO....",
        ".......GGGLl....",
        "......OOO..lL...",
        "............HR..",
        "............Rr..",
        "................",
    ]),
    # hotspot = palm. Both hands lean up-left like the pointer: fingers / knuckles step left going up, cuff angled
    'cursor_grab': ((8, 8), [
        "................",
        ".....WM.........",
        "..WM.WM.WM......",
        "..WM.WM.WM......",
        "..WM..WM.WM.WM..",
        "...WM.WM.WM.WM..",
        "...DD.DD.DD.DD..",
        "....WSSSSSSSSM..",
        ".WM.WSSSSSSSMM..",
        "..WMSSSSSSSSMM..",
        "...WSSSSSSSMMD..",
        "....DSSSSSSMMD..",
        ".....OGGGRGGO...",
        "......OGRHRGO...",
        "................",
        "................",
    ]),
    'cursor_carry': ((9, 7), [   # traced from the user's own cursor pack (closed HandGrab), recoloured as the steel glove; wrist + cuff = cursor_grab's
        "................",
        "................",
        "......W.WSM.....",
        ".....WSSWDSDM...",
        ".....DDSSDSSSM..",
        "....WSDSSSSSSM..",
        "....WSDSSSSSSM..",
        "....WSSSSSSSSM..",
        "....WSSSSSSSMM..",
        "....WSSSSSSSMM..",
        "...WSSSSSSSMMD..",
        "....DSSSSSSMMD..",
        ".....OGGGRGGO...",
        "......OGRHRGO...",
        "................",
        "................",
    ]),
}


def render(rows):
    h, w = len(rows), len(rows[0])
    assert all(len(r) == w for r in rows), [len(r) for r in rows]
    im = Image.new('RGBA', (w, h), (0, 0, 0, 0))
    filled = {(x, y) for y, r in enumerate(rows) for x, c in enumerate(r) if c != '.'}
    for y, r in enumerate(rows):
        for x, c in enumerate(r):
            if c != '.':
                im.putpixel((x, y), PAL[c] + (255,))
    for y in range(h):          # outline: 4-neighbours of the fill
        for x in range(w):
            if (x, y) in filled: continue
            if any((x + dx, y + dy) in filled for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1))):
                im.putpixel((x, y), OUTLINE + (255,))
    return im


def add_rim(im):
    w, h = im.size
    px = im.load()
    solid = {(x, y) for y in range(h) for x in range(w) if px[x, y][3]}
    for y in range(h):
        for x in range(w):
            if (x, y) not in solid and any((x + dx, y + dy) in solid for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1))):
                px[x, y] = RIM + (255,)
    return im


def main():
    out = sys.argv[1]
    preview = sys.argv[sys.argv.index('--preview') + 1] if '--preview' in sys.argv else None
    imgs = {}
    for name, (hot, rows) in CURSORS.items():
        im = add_rim(render(rows).resize((32, 32), Image.NEAREST))
        im.save(f"{out}/{name}.png")
        hot = (min(31, int(hot[0] * 2)), min(31, int(hot[1] * 2)))
        imgs[name] = (hot, im)
        print(name, 'hotspot', hot)
    if preview:
        S, PAD = 4, 24                          # 32px cursor at 4x = 128
        cell = 32 * S + PAD * 2
        bgs = [(231, 214, 178), (24, 20, 26)]   # parchment, dungeon
        sheet = Image.new('RGB', (cell * len(imgs), cell * 2 + 32 * 2 + PAD * 2), (60, 44, 40))
        for i, (name, (hot, im)) in enumerate(imgs.items()):
            for j, bg in enumerate(bgs):
                tile = Image.new('RGB', (cell, cell), bg)
                big = im.resize((32 * S, 32 * S), Image.NEAREST)
                tile.paste(big, (PAD, PAD), big)
                hx, hy = PAD + hot[0] * S + S // 2, PAD + hot[1] * S + S // 2   # hotspot marker
                for d in range(-3, 4):
                    tile.putpixel((hx + d, hy), (0, 200, 255)); tile.putpixel((hx, hy + d), (0, 200, 255))
                sheet.paste(tile, (i * cell, j * cell))
            # actual size (32px) on both backgrounds
            y0 = cell * 2 + PAD
            for j, bg in enumerate(bgs):
                tile = Image.new('RGB', (48, 48), bg)
                tile.paste(im, (8, 8), im)
                sheet.paste(tile, (i * cell + PAD + j * 56, y0))
        sheet.save(preview)


if __name__ == '__main__':
    main()
