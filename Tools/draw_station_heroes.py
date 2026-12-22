"""Workshop panel heroes, each station's wall tile and the shared glow, in the guild interior's station palette
(1e1a1a outline, the bench woods and irons, the arcane desk's plum wood, purple cloth and cyan crystal).

    uv run --with pillow python3 Tools/draw_station_heroes.py <out dir>

Writes, frame 0 cold (station not owned) + 1..4 the lit loop:
  anvil_hero_*     Forging Station, 40x48: anvil on a stump, a bar in tongs; lit = the bar glows, sparks pop off it
  armourer_hero_*  Armourer (the Smithy station), 36x48: plate on an armour stand; lit = a glint sweeps down the steel
  arcane_hero_*    Arcane Workshop, 36x48: crystal over a draped plinth; lit = it floats and bobs, sparkles orbit
  armourer_wall.png (32x32 soot-dark vertical timber), arcane_wall.png (32x32 plum wallpaper, lattice + stars)
  station_glow.png  64x64 white halo in stepped alpha bands, tinted per station by WorkshopPanel.uss (UITK has no
                    radial gradient). The Forging Station's wall is the stone tile in Sprites/UI/Workshop.
Shown at 10x (heroes) / 3x (walls) by WorkshopPanel.uss.
"""
import os
import sys

from PIL import Image

OUT = (0x1e, 0x1a, 0x1a)

# irons, darkest → lightest
I0, I1, I2, I3, I4, I5 = (0x2c, 0x2e, 0x34), (0x48, 0x4c, 0x54), (0x60, 0x64, 0x6c), (0x70, 0x74, 0x7c), \
    (0x80, 0x84, 0x8c), (0xaa, 0xaa, 0xa6)
# woods
W0, W1, W2, W3, W4 = (0x28, 0x20, 0x1e), (0x46, 0x34, 0x34), (0x60, 0x3c, 0x22), (0x86, 0x58, 0x30), (0xa8, 0x76, 0x46)
# fire
F0, F1, F2, F3 = (0x78, 0x1e, 0x14), (0xc8, 0x46, 0x1e), (0xf0, 0x96, 0x28), (0xfc, 0xdc, 0x5a)
# arcane
P0, P1, P2, P3 = (0x28, 0x1c, 0x22), (0x3e, 0x2c, 0x32), (0x5c, 0x44, 0x48), (0x7a, 0x5e, 0x60)   # plum wood
C0, C1, C2 = (0x3a, 0x22, 0x4a), (0x58, 0x34, 0x6c), (0x78, 0x4c, 0x8c)                         # cloth
GOLD, GOLD_HI = (0xc8, 0xa0, 0x46), (0xfc, 0xdc, 0x5a)
K0, K1, K2, K3, K4 = (0x24, 0x38, 0x64), (0x32, 0x96, 0xb4), (0x6e, 0xdc, 0xe6), (0xbe, 0xfa, 0xfa), (0xff, 0xff, 0xff)
D0, D1, D2, D3 = (0x2e, 0x34, 0x44), (0x4a, 0x58, 0x6a), (0x6c, 0x7c, 0x8c), (0x9a, 0xa8, 0xb2)   # crystal, unlit


class Canvas:
    def __init__(self, w, h):
        self.im = Image.new("RGBA", (w, h))
        self.px = self.im.load()
        self.w, self.h = w, h

    def put(self, x, y, c):
        if 0 <= x < self.w and 0 <= y < self.h:
            self.px[x, y] = c + (255,) if len(c) == 3 else c

    def rect(self, x0, y0, x1, y1, c):   # inclusive
        for y in range(y0, y1 + 1):
            for x in range(x0, x1 + 1):
                self.put(x, y, c)

    def hline(self, x0, x1, y, c):
        self.rect(x0, y, x1, y, c)

    def outline(self):
        """1 px OUT ring outside the current silhouette (4-neighbour)."""
        solid = {(x, y) for y in range(self.h) for x in range(self.w) if self.px[x, y][3]}
        for x, y in solid:
            for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                n = (x + dx, y + dy)
                if n not in solid:
                    self.put(*n, OUT)


# ── Forging Station: anvil on a stump, a bar held in tongs, a hammer leaning on the stump ──────────────────────────────────

SPARKS = [   # per lit frame: (x, y, colour) — popping off the bar's middle and arcing out
    [(19, 13, F3), (22, 12, F3)],
    [(17, 10, F3), (24, 9, F2), (21, 12, F3)],
    [(15, 8, F2), (26, 7, F1), (20, 10, F3), (23, 13, F3)],
    [(13, 9, F1), (28, 8, F0), (19, 8, F2), (25, 10, F2)],
]


def anvil(frame):
    cv = Canvas(40, 48)
    # stump: bark sides, ring top, roots flaring at the foot
    cv.rect(10, 33, 29, 45, W2)
    for x in (12, 15, 19, 23, 26):
        cv.rect(x, 35, x, 44, W1)
    cv.rect(10, 33, 11, 45, W1)
    cv.rect(28, 33, 29, 45, W1)
    cv.hline(8, 31, 46, W1)
    cv.hline(9, 30, 45, W2)
    cv.rect(11, 31, 28, 32, W4)
    cv.hline(13, 26, 32, W3)
    cv.hline(16, 23, 31, W3)
    # anvil: foot, waist, body, horn (left), heel (right); lit from the top
    cv.rect(13, 28, 26, 30, I1)
    cv.hline(13, 26, 28, I2)
    cv.rect(16, 24, 23, 27, I1)
    cv.rect(16, 24, 17, 27, I2)
    cv.rect(6, 18, 33, 23, I2)
    cv.hline(6, 33, 18, I4)
    cv.hline(6, 33, 19, I3)
    cv.hline(7, 33, 23, I1)
    cv.rect(2, 19, 5, 20, I3)
    cv.hline(1, 1, 19, I3)
    cv.hline(3, 5, 21, I2)
    cv.put(2, 19, I4)
    cv.put(3, 19, I4)
    cv.rect(31, 20, 33, 22, I2)
    cv.put(30, 20, I0)   # hardy hole
    # tongs: two jaws over the bar, handles out to the right past the heel
    for i in range(12):
        cv.put(26 + i, 15 + i // 3, I3)
        cv.put(26 + i, 16 + i // 3, I1)
    # the bar on the face
    hot = frame > 0
    cv.rect(11, 16, 25, 17, (F2 if hot else I3))
    cv.hline(12, 24, 16, (F3 if hot and frame % 2 else F2) if hot else I4)
    # hammer leaning on the stump's right side: head up top, handle down to the ground
    for y, x in ((46, 33), (45, 33), (44, 34), (43, 34), (42, 34), (41, 35), (40, 35), (39, 35), (38, 36)):
        cv.put(x, y, W4)
    cv.rect(33, 33, 39, 37, I2)
    cv.hline(33, 39, 33, I4)
    cv.rect(37, 34, 39, 37, I1)
    cv.outline()
    if hot:
        cv.hline(12, 24, 15, F1)   # heat haze over the bar, outside the outline
        for x, y, c in SPARKS[frame - 1]:
            cv.put(x, y, c)
    return cv.im


# ── Armourer: a suit of plate on an armour stand, a glint of lamplight sweeping down the steel ─────────────────────

GLINT = (0xee, 0xf2, 0xf4)
PLUME, PLUME_HI = (0xa0, 0x2c, 0x2c), (0xc8, 0x46, 0x3c)


def armourer(frame):
    cv = Canvas(36, 48)
    steel = set()

    def plate(x0, y0, x1, y1, c):
        cv.rect(x0, y0, x1, y1, c)
        steel.update((x, y) for x in range(x0, x1 + 1) for y in range(y0, y1 + 1))

    # stand: cross foot + pole
    cv.hline(7, 28, 46, W2)
    cv.hline(8, 27, 45, W3)
    cv.rect(16, 30, 19, 44, W2)
    cv.rect(16, 30, 16, 44, W3)
    cv.rect(19, 30, 19, 44, W1)
    # mail skirt: chain checker, scalloped hem
    for y in range(27, 34):
        for x in range(10, 26):
            cv.put(x, y, I3 if (x + y) % 2 else I1)
    for x in range(10, 26, 2):
        cv.put(x, 34, I1)
    # breastplate: tapers to the waist, lit from the left, a ridge down the middle
    for y in range(13, 27):
        inset = 0 if y < 21 else (y - 20) // 2 + 1
        plate(9 + inset, y, 26 - inset, y, I3)
        plate(9 + inset, y, 11 + inset, y, I4)
        plate(24 - inset, y, 26 - inset, y, I1)
    plate(17, 14, 18, 25, I5)
    cv.hline(12, 23, 26, W2)          # belt
    cv.rect(17, 26, 18, 26, GOLD)
    for x in (11, 24):                 # gold rivets at the armholes
        cv.put(x, 15, GOLD)
    # pauldrons: two lames each side, rims lit
    for x0, x1, hi in ((4, 11, I4), (24, 31, I2)):
        plate(x0 + 1, 11, x1 - 1, 11, hi)
        plate(x0, 12, x1, 14, I3)
        plate(x0, 15, x1, 17, I2)
        cv.hline(x0, x1, 15, hi)
    # gorget + helmet (great helm, visor slit, red plume)
    plate(14, 10, 21, 12, I1)
    plate(13, 2, 22, 9, I3)
    plate(14, 1, 21, 1, I4)
    plate(13, 2, 14, 9, I4)
    plate(21, 2, 22, 9, I1)
    cv.hline(14, 21, 6, OUT)
    for x in (15, 17, 19):
        cv.put(x, 8, I0)               # breaths
    for y, (x0, x1) in enumerate(((16, 19), (15, 20), (16, 20))):   # plume on the crown
        for x in range(x0, x1 + 1):
            cv.put(x, y, PLUME if x > 16 else PLUME_HI)
            steel.discard((x, y))
    cv.outline()
    if frame > 0:   # diagonal band of light across every steel pixel, moving down-right
        c = (18, 28, 38, 48)[frame - 1]
        for x, y in steel:
            if c - 1 <= x + y <= c + 1:
                cv.put(x, y, GLINT if x + y == c else I5)
        top = min((p for p in steel if p[0] + p[1] == c), default=None, key=lambda p: p[1])
        if top:   # a twinkle where the band first catches the steel
            x, y = top
            cv.put(x, y, (0xff, 0xff, 0xff))
            for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                cv.put(x + dx, y + dy, GLINT)
    return cv.im


# ── Arcane Workshop: a crystal floating over a draped plinth, sparkles orbiting ──────────────────────────────────

BOB = [0, -1, -2, -1]   # crystal lift per lit frame (on top of its float height)
ORBIT = [                # per lit frame: sparkle centres, (x, y, big)
    [(6, 14, True), (29, 22, False), (27, 8, False)],
    [(8, 9, False), (30, 16, True), (24, 24, False)],
    [(12, 6, False), (28, 11, False), (7, 21, True)],
    [(5, 18, False), (25, 5, True), (30, 20, False)],
]


def crystal(cv, top, lit):
    """Hexagonal prism, pointed both ends, 10 wide x 19 tall, columns 13..22."""
    a, b, c, d = (K1, K2, K3, K4) if lit else (D0, D1, D2, D3)
    edge = K0 if lit else D0
    rows = [(17, 18), (16, 19), (15, 20), (14, 21)] + [(13, 22)] * 11 + [(14, 21), (15, 20), (16, 19), (17, 18)]
    for i, (x0, x1) in enumerate(rows):
        y = top + i
        for x in range(x0, x1 + 1):
            col = b
            if x <= 14:
                col = c          # lit left face
            elif x >= 20:
                col = a          # shaded right face
            elif x == 16 and 3 <= i <= 14:
                col = d          # the long glint down the front
            cv.put(x, y, col)
        if 4 <= i <= 14:
            cv.put(17, y, edge)  # facet line
    cv.put(15, top + 3, d)


def arcane(frame):
    cv = Canvas(36, 48)
    lit = frame > 0
    # plinth: base, column, top slab (plum wood)
    cv.rect(7, 44, 28, 47, P1)
    cv.hline(7, 28, 44, P2)
    cv.rect(11, 34, 24, 43, P1)
    cv.rect(11, 34, 12, 43, P2)
    cv.rect(23, 34, 24, 43, P0)
    cv.rect(6, 30, 29, 32, P1)
    cv.hline(6, 29, 30, P3)
    cv.hline(6, 29, 31, P2)
    # cloth over the slab, hanging to a point in front, gold hem + a gold lozenge
    for y in range(31, 40):
        inset = max(0, (y - 35)) * 2
        cv.hline(8 + inset, 27 - inset, y, C1)
    cv.hline(8, 27, 31, C2)
    for y in range(32, 40):
        inset = max(0, (y - 35)) * 2
        cv.put(8 + inset, y, C0)
        cv.put(27 - inset, y, C0)
    for y in range(35, 40):
        inset = (y - 35) * 2
        cv.put(8 + inset, y, GOLD)
        cv.put(27 - inset, y, GOLD)
    cv.put(17, 40, GOLD)
    cv.put(18, 40, GOLD)
    for dx, dy in ((0, -1), (-1, 0), (1, 0), (0, 1)):
        cv.put(17 + (dx > 0) + dx, 34 + dy, GOLD)
    cv.put(17, 34, GOLD_HI)
    cv.put(18, 34, GOLD_HI)
    # crystal: resting on the cloth when cold, floating and bobbing when lit
    crystal(cv, 6 + BOB[frame - 1] if lit else 12, lit)   # 19 tall: cold it sits on the cloth (row 31)
    cv.outline()
    if lit:
        for x, y, big in ORBIT[frame - 1]:
            cv.put(x, y, K4)
            for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                cv.put(x + dx, y + dy, K2 if big else K1)
            if big:
                for dx, dy in ((2, 0), (-2, 0), (0, 2), (0, -2)):
                    cv.put(x + dx, y + dy, K1)
        cv.hline(14, 21, 29, K1)   # glow pooling on the cloth under the crystal
    return cv.im


# ── Walls ───────────────────────────────────────────────────────────────────────────────────────────────────────

SOOT, SOOT_HI, SOOT_GAP, SOOT_GRAIN = (0x2e, 0x28, 0x2a), (0x3c, 0x34, 0x35), (0x1a, 0x16, 0x17), (0x26, 0x21, 0x22)


def armourer_wall():
    """Soot-blackened timber: darker and cooler than the board's red planks so the board stands off it."""
    cv = Canvas(32, 32)
    seams = [9, 25, 3, 17]   # each plank's end-joint row, staggered
    for p in range(4):
        x0 = p * 8
        cv.rect(x0, 0, x0 + 7, 31, SOOT)
        cv.rect(x0 + 1, 0, x0 + 1, 31, SOOT_HI)   # lit left edge
        cv.rect(x0 + 7, 0, x0 + 7, 31, SOOT_GAP)                    # gap
        cv.hline(x0, x0 + 6, seams[p], SOOT_GAP)
        for gy in ((seams[p] + 6) % 32, (seams[p] + 14) % 32):  # grain dashes
            cv.rect(x0 + 3 + p % 2, gy, x0 + 3 + p % 2, (gy + 3) % 32, SOOT_GRAIN)
        cv.put(x0 + 3, (seams[p] + 2) % 32, I1)               # nail heads just under the joint
        cv.put(x0 + 5, (seams[p] + 2) % 32, I1)
    return cv.im


def arcane_wall():
    cv = Canvas(32, 32)
    cv.rect(0, 0, 31, 31, (0x2a, 0x1d, 0x34))
    for i in range(32):   # diamond lattice, 16 px cells
        for x in (i % 16, 15 - i % 16):
            cv.put(x, i, (0x36, 0x26, 0x44))
            cv.put(x + 16, i, (0x36, 0x26, 0x44))
    for x, y in ((0, 0), (16, 0), (8, 8), (24, 8), (0, 16), (16, 16), (8, 24), (24, 24)):   # lattice knots
        cv.put(x, y, (0x4c, 0x36, 0x5e))
    for x, y in ((8, 16), (24, 0), (24, 16), (8, 0)):   # a small star in each cell's middle
        cv.put(x, y, (0x6a, 0x4c, 0x8a))
        for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            cv.put((x + dx) % 32, (y + dy) % 32, (0x40, 0x2e, 0x54))
    return cv.im


def glow():
    n = 64
    im = Image.new("RGBA", (n, n))
    px = im.load()
    for y in range(n):
        for x in range(n):
            d = ((x + 0.5 - n / 2) ** 2 + (y + 0.5 - n / 2) ** 2) ** 0.5 / (n / 2)
            band = int((1 - d) * 5)   # 5 hard steps out from the centre
            if band > 0:
                px[x, y] = (255, 255, 255, 18 * band)
    return im


def main(out):
    os.makedirs(out, exist_ok=True)
    for f in range(5):
        anvil(f).save(os.path.join(out, f"anvil_hero_{f}.png"))
        armourer(f).save(os.path.join(out, f"armourer_hero_{f}.png"))
        arcane(f).save(os.path.join(out, f"arcane_hero_{f}.png"))
    armourer_wall().save(os.path.join(out, "armourer_wall.png"))
    glow().save(os.path.join(out, "station_glow.png"))
    arcane_wall().save(os.path.join(out, "arcane_wall.png"))
    print("wrote", out)


if __name__ == "__main__":
    main(sys.argv[1])
