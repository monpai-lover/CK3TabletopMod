"""Bake an original pixel-art training field, shield infantry and dust.
Run with Python 3 + Pillow. All positions are given from the top left.
The actor's off-ground position comes from CK3RidingExercise, not the atlas.
"""

from math import cos, sin, pi
import math
import random
from pathlib import Path

from PIL import Image, ImageDraw

W, H = 244, 96
air = 0.76
INK = "#201c30"
IRON = "#37435a"
SILVER = "#aed1c9"
LIGHT = "#fff5d8"
BRONZE = "#ca7740"
GOLD = "#ffcc64"


def mix(a, b, t):
    a0 = bytes.fromhex(a[1:])
    b0 = bytes.fromhex(b[1:])
    return tuple(round(v + t * (u - v)) for v, u in zip(a0, b0))


rng = random.Random(28393)


def poly(d, pts, c, b=None):
    d.polygon(pts, c, b)


def rr(d, x, y, w, h, c):
    if w > 0 and h > 0:
        d.rectangle((x, y, x + w - 1, y + h - 1), fill=c)


def sky():
    im = Image.new("RGB", (W, H), "#f1ca89")
    p = ImageDraw.Draw(im)
    for y in range(56):
        col = mix("#78a5b0", "#ffd294", min(1, round((y / 42) * 13) / 13))
        rr(p, 0, y, W, 1, col)
        if y % 4 == 1:
            for j in range(6):
                rr(p, rng.randint(0, W - 1), y - 1, rng.randint(3, 34), 1, col)
    cx, cy = 172, 26
    for r, c in [(15, "#f9d69b"), (12, "#ffecb8"), (9, "#fff3c6")]:
        p.ellipse((cx - r, cy - r, cx + r, cy + r), c)
    for i in range(13):
        x = rng.randrange(-30, W + 10)
        y = rng.randint(8, 34)
        pl = rng.randint(12, 30)
        col = mix("#edcfa3", "#f6d999", y / 34)
        if x < 173 and x + pl > 165 and y < 32:
            continue
        rr(p, x - 4, y, pl + 7, 1, col)
        for q in range(rng.randint(3, 6)):
            cx1 = x + rng.randrange(pl)
            rr(p, cx1 - 3, y - 1, rng.randrange(4, 10), 2, mix("#d2b9a6", "#f5c28b", y / 34))
            rr(p, cx1 - 1, y - rng.randint(2, 4), 5, 2, col)
        rr(p, x, y + 1, pl + 3, 1, "#ffdfaa")
        rr(p, x + pl + 5, y + 1, 5, 1, "#ffe3aa")
    rr(p, 158, 31, 19, 1, "#ffe8a8")
    rr(p, 170, 32, 23, 1, "#ffdb97")
    return im


def ridge(p, base, lo, hi, period, color, shade, lit, seed, crags=False):
    r = random.Random(seed)
    tx = -20
    ty = base - r.randint(lo, hi)
    while tx < W + 6:
        nx = tx + r.randint(period // 2, period)
        peakx = int(tx + (nx - tx) * r.uniform(0.33, 0.64))
        peaky = base - r.randint(lo, hi)
        ny = base - r.randint(0, lo)
        poly(p, [(tx, base + 5), (tx, ty), (peakx, peaky), (nx, ny), (nx, base + 5)], color)
        poly(
            p,
            [
                (peakx, peaky),
                (nx, ny),
                (nx + 2, base + 5),
                (peakx + (nx - peakx) // 3, base + 5),
                (peakx + 2, peaky + 6),
                (peakx - 1, peaky + 7),
                (peakx + 1, peaky + 3),
            ],
            shade,
        )
        if crags:
            poly(
                p,
                [
                    (peakx - 8, peaky + 7),
                    (peakx, peaky),
                    (peakx + 8, peaky + 6),
                    (peakx + 2, peaky + 4),
                    (peakx + 1, peaky + 6),
                    (peakx - 1, peaky + 3),
                ],
                lit,
            )
            for j in range(2):
                p.line((peakx - 5 - j * 2, peaky + 6 + j, peakx - 8 - j * 2, peaky + 10 + j), fill=lit)
        tx = nx
        ty = ny


def tower(p, x, b, w, h):
    y = b - h
    rr(p, x, y, w, h, "#626978")
    rr(p, x + w - 3, y, 3, h, "#b58b73")
    rr(p, x - 1, y, w + 2, 2, "#474f64")
    rr(p, x + w - 3, y, 4, 2, "#936766")
    poly(p, [(x - 2, y - 1), (x + w // 2, y - 8), (x + w + 1, y - 1)], "#4b566d")
    poly(p, [(x + w // 2, y - 7), (x + w + 1, y - 1), (x + w - 2, y - 1)], "#a4675b")
    rr(p, x + w // 2, y - 11, 1, 5, "#4e5566")
    rr(p, x + w // 2 + 1, y - 11, 4, 2, "#af5e50")
    for yy in [y + 4, y + 9]:
        rr(p, x + 1, yy, 1, 2, "#39485a")
        rr(p, x + w - 3, yy, 1, 2, "#ecc982")


def distant(p):
    for x in range(10, 65, 6):
        b = 58 - int(4 * math.sin((x - 18) / 23))
        h = rng.randint(3, 7)
        y = b - h
        rr(p, x, y, 6, h, "#847c77")
        rr(p, x + 4, y, 2, h, "#d6a076")
        poly(p, [(x - 1, y), (x + 3, y - 4), (x + 6, y)], "#976562")
    tower(p, 32, 54, 8, 16)
    tower(p, 40, 54, 6, 10)
    tower(p, 25, 55, 5, 12)
    rr(p, 16, 50, 39, 6, "#606672")
    for x in range(16, 57, 3):
        rr(p, x, 49, 2, 1, "#5a606b")
    tower(p, 14, 58, 6, 9)
    tower(p, 53, 55, 5, 8)


def bush(p, x, y, r, shade, mid, top, seed):
    q = random.Random(seed)
    for j in range(4):
        v = q.randint(max(1, r // 2), r)
        cx = x + q.randint(-r, r)
        cy = y + q.randint(-r // 2, r // 2)
        p.ellipse((cx - v, cy - v, cx + v, cy + v), fill=shade)
        p.ellipse((cx - v + 1, cy - v, cx + v - 1, cy + v // 2), fill=mid)
        rr(p, cx - 1, cy - v, 3, 1, top)
        rr(p, cx + 1, cy - v + 1, 2, 1, top)
        if r >= 4:
            rr(p, cx - 2, cy + v // 2, 3, 1, shade)


def landscape():
    im = sky()
    p = ImageDraw.Draw(im)
    ridge(p, 49, 9, 25, 41, "#94959a", "#aa9990", "#e0bf9c", 484, True)
    ridge(p, 59, 7, 21, 35, "#788590", "#839292", "#aab4a4", 11, False)
    ridge(p, 65, 5, 17, 65, "#758785", "#5d767e", "#60727d", 2387)
    distant(p)
    for x in range(-2, W + 12, 3):
        y = 56 + int(3 * sin(x / 26.3) + 3 * sin(x / 10.0 + 3))
        bush(p, x, y, 3, "#637a73", "#728571", "#92975f", x + 500)
    poly(
        p,
        [
            (0, 59),
            (50, 54),
            (74, 57),
            (101, 62),
            (145, 59),
            (192, 54),
            (216, 51),
            (244, 49),
            (244, 70),
            (0, 70),
        ],
        "#a4ab68",
    )
    for x in range(-8, W + 10, 6):
        ht = round(3 + 2 * sin(x / 9 + 3))
        base = 61 + int(1.5 * sin(x / 29))
        if 62 < x < 184 and x % 5:
            continue
        bush(p, x, base - ht, ht, "#436460", "#658056", "#8e9d54", x + 200)
    for x in [2, 8, 12, 224, 227, 233, 241]:
        ht = rng.randint(13, 25)
        b = rng.randint(60, 65)
        rr(p, x, b - ht, 1, ht, "#534a45")
        for dy in range(ht - 3):
            r = max(1, int(3 * sin(dy / (ht - 3) * pi * 0.8)))
            rr(p, x - r, b - ht + dy, r * 2 + 1, 1, "#3a6055")
            rr(p, x + r - 1, b - ht + dy, 2, 1, "#58744d")
            if dy % 3 == 2:
                rr(p, x + r, b - ht + dy, 1, 1, "#80914f")
    # Countryside and the rutted road.
    for y, c in [
        (61, "#8d9b55"),
        (66, "#c1b668"),
        (69, "#aaa958"),
        (72, "#baa856"),
        (75, "#d1ab6d"),
        (77, "#eabd77"),
        (83, "#dfad68"),
        (86, "#bb9553"),
        (88, "#949343"),
        (89, "#6f7c3e"),
        (94, "#365348"),
    ]:
        rr(p, 0, y, W, H - y, c)
    for i in range(270):
        x = rng.randrange(W)
        y = rng.randrange(61, 89)
        col = (
            rng.choice(["#9b9f57", "#7e944e", "#e3c06e"])
            if y < 75
            else rng.choice(["#c59654", "#ebc57c", "#ffcf83", "#b6884d"])
        )
        rr(p, x, y, rng.randrange(1, 7), 1, col)
    for i in range(125):
        x = rng.randrange(W)
        y = rng.choice([68, 70, 71, 72, 73, 74, 87, 88, 89])
        rr(p, x, y, rng.randrange(1, 3), 1, rng.choice(["#e2c156", "#919248", "#7a773c"]))
        if i % 2 == 0:
            p.line((x, y, x + rng.choice([-2, 1]), y - rng.randrange(1, 3)), "#7d803d")
    # Low fence posts behind the track.
    for base in [-16, 194]:
        for x in range(base, base + 68, 12):
            rr(p, x, 66, 13, 1, "#815843")
            rr(p, x, 68, 13, 1, "#885a41")
            rr(p, x, 64, 2, 7, "#5b4a39")
            rr(p, x + 1, 64, 1, 6, "#ae8354")
    for x in range(2, W + 6, 4):
        y = 94 + rng.randint(-1, 2)
        r = rng.choice([1, 2, 2, 3, 4])
        bush(p, x, y, r, "#2c4b43", "#46623e", "#849541", x * 2 + 19)
        if x % 3:
            rr(p, x, 89, 1, 3, "#435937")
            rr(p, x, 88, 1, 1, "#dd9b40" if x % 5 else "#ffda75")
    return im


def banner(p, x, y, t, flag):
    main, edge, deep = flag
    rr(p, x - 1, y, 2, 72 - y, "#543533")
    rr(p, x, y, 1, 72 - y, "#ad7441")
    rr(p, x - 1, y - 1, 2, 2, GOLD)
    rr(p, x - 1, y - 2, 1, 1, BRONZE)
    rr(p, x - 1, y + 3, 2, 2, "#e2ac52")
    rr(p, x - 1, y + 16, 2, 1, "#e2ac52")
    for i in range(1, 17):
        dy = round(sin(i / 3 + 5 * t) * i * 0.13)
        inset = max(0, i - 11)
        rr(p, x - i - 1, y + 3 + dy + inset, 1, 13 - 2 * inset, deep)
        rr(p, x - i - 1, y + 4 + dy + inset, 1, 10 - 2 * inset, main if sin(i / 3 + 5 * t) > 0.1 else edge)
        if abs(i - 7) < 4:
            rr(p, x - i - 1, y + 6 + abs(i - 7) + dy, 1, 7 - 2 * abs(i - 7), GOLD)
        if abs(i - 7) < 2:
            rr(p, x - i - 1, y + 8 + abs(i - 7) + dy, 1, 3 - 2 * abs(i - 7), edge)
    rr(p, x - 3, 71, 6, 1, "#8e7236")


def soldier(p, x, y, age, t):
    # local coordinates pivot at the pelvis, showing a bent knee instead of stretching a single flat sprite.
    f = max(0, age)
    if age < 0:
        theta = -0.04 + 0.025 * math.sin(t * 5)
    elif f < air:
        theta = 1.38 * (1 - (1 - min(1, f / air)) ** 2) + 0.06
    elif f < air + 0.28:
        theta = 1.44 - 0.12 * sin(pi * (f - air) / 0.28)
    elif f < air + 0.93:
        theta = 1.44 - (f - air - 0.28) / 0.65 * 1.62
    else:
        theta = -0.18 + 0.04 * sin(4 * t)
    lift = 8 if f < 0.28 else max(3, round(7 * cos(theta) + 2 * sin(theta)))
    if age < 0:
        lift = 8
    if f >= 1.6:
        lift = 8
    foot = y
    y = foot - lift

    def pt(a, b):
        return (
            round(x + a * cos(theta) - b * sin(theta)),
            min(foot, round(y + a * sin(theta) + b * cos(theta))),
        )

    def pol(c, *pts, outline=INK):
        poly(p, [pt(*q) for q in pts], c, outline)

    def line(c, *pts, width=1):
        p.line([pt(*q) for q in pts], fill=c, width=width, joint="curve")

    def dot(c, *pts):
        for q in pts:
            p.point(pt(*q), fill=c)

    # boots and bent knees
    tuck = 3 * sin(f * pi / air) if 0 < f < air else 0
    for side in (1, -1):
        k = (2 * side - 1 - tuck * 0.5, 3 - tuck * 0.27)
        toe = (3 * side - tuck, 7 - tuck)
        line(INK, (side, 0), k, toe, width=3)
        line(IRON, (side, 1), k, toe)
        line(INK, toe, (toe[0] - 2, toe[1]))
        dot(SILVER, k)
    # split tabard and chain hauberk
    pol("#8d3035", (2, -5), (4, -2), (4, 3), (-4, 2), (-2, -4))
    pol(IRON, (-2, -5), (1, -6), (3, -3), (2, 0), (-3, 0))
    line("#778190", (1, -4), (2, -1))
    line(BRONZE, (-2, 0), (2, 0))
    # sword behind the shield
    grip = (-3 - tuck, -2)
    tip = (-8 - tuck, -10 - tuck + max(0, 5 - age * 3) if age >= 0 else -9)
    line(INK, (1, -3), grip, width=3)
    line("#994532", (1, -3), grip)
    line(INK, tip, grip, width=3)
    line("#d6e9d6", tip, grip)
    line(GOLD, (grip[0] - 2, grip[1]), (grip[0] + 1, grip[1] - 2))
    # crested kettle helm and nasal
    pol("#465268", (-3, -5), (-3, -8), (-1, -10), (1, -10), (3, -8), (3, -5), (1, -4), (-2, -4))
    line(SILVER, (-2, -8), (-1, -9), (1, -9))
    line("#9f2f39", (0, -10), (1, -11), (4, -11), (5, -10))
    dot("#dd6740", (1, -12), (3, -11), (5, -10))
    line(GOLD, (-3, -7), (3, -7))
    line(INK, (-3, -6), (-1, -6))
    dot(LIGHT, (-2, -6))
    line("#bb7761", (-2, -5), (0, -5))
    # brass rim, wooden shield, silver boss
    sx = -4 if age < 0 else -4 - round(tuck * 0.5)
    sy = -1 if age >= 0 or t < 2.4 else -2
    pol(
        "#83333c",
        (sx - 3, sy - 3),
        (sx, sy - 4),
        (sx + 2, sy - 3),
        (sx + 2, sy + 1),
        (sx, sy + 4),
        (sx - 2, sy + 2),
    )
    line("#d57748", (sx - 2, sy - 2), (sx, sy - 3), (sx + 1, sy - 2))
    line("#dc8b47", (sx - 2, sy - 2), (sx - 1, sy + 2))
    line("#f4c56f", (sx, sy - 2), (sx, sy + 2))
    line(SILVER, (sx - 1, sy), (sx + 1, sy))
    dot(LIGHT, (sx, sy))


def dust(i):
    im = Image.new("RGBA", (48, 32))
    p = ImageDraw.Draw(im)
    if i < 8:
        # A trailing puff. Use four staggered beats over a stride.
        for j in range(22):
            k = ((i * 3 + j * 7) % 24) / 24
            x = round(43 - k * 35)
            y = round(28 - 3 * k - 8 * sin(pi * k) * (j % 4) / 4)
            r = max(1, round(1 + 3 * sin(pi * k)))
            rr(p, x, y, r, 1, ["#ffe899", "#cb8b4b", "#946741", "#ffedb4"][j % 4])
    else:
        # Two outward fronts as the target lands.
        k = (i - 8) / 8
        for j in range(24):
            x = round(23 + cos(j) * 22 * k)
            y = round(27 - (3 + j % 8) * sin(pi * k))
            rr(p, x, y, 1 + round((1 - k) * 2), 1, ["#e2b468", "#956039", "#fff0a2"][j % 3])
    return im


def bake():
    rng.seed(28393)
    atlas = Image.new("RGBA", (512, 256))
    field = landscape()
    p = ImageDraw.Draw(field)
    banner(p, 17, 36, 1, ("#1e786f", "#176059", "#233846"))
    banner(p, 236, 34, 1.3, ("#bc4140", "#88323b", "#5f2e35"))
    for j in range(4):
        x = 105 + j * 6
        y = 19 - j % 3 * 3
        a = 1 - j % 3
        p.line(((x - 2, y + a), (x, y), (x + 2, y + a)), fill="#746468")
    atlas.paste(field, (0, 0))
    p = ImageDraw.Draw(atlas)
    p.ellipse((244, 0, 275, 3), fill="#a47b46")
    rr(p, 245, 2, 30, 1, "#85583b")
    # Only displayed on the training field. Combat uses the native projectile.
    for y, dots in enumerate(("rrr.........dd..", ".rrrGGGGGGGGdssw", ".dddddddddddddss", "rrr.........dd..")):
        for x, dot in enumerate(dots):
            if dot != ".":
                p.point((276 + x, y), {"r": "#ae3941", "d": INK, "G": GOLD, "s": SILVER, "w": LIGHT}[dot])
    for i in range(42):
        frame = Image.new("RGBA", (32, 32))
        age = (i - 1) * 0.04 if i else -1
        soldier(ImageDraw.Draw(frame), 16, 28, age, age + 3.4)
        x, y, r, b = frame.getbbox()
        assert x > 0 and y > 0 and r < 32 and b < 32, (i, frame.getbbox())
        atlas.paste(frame, (i % 16 * 32, 96 + i // 16 * 32))
    for i in range(16):
        atlas.paste(dust(i), (i % 8 * 48, 192 + i // 8 * 32))
    return atlas


if __name__ == "__main__":
    bake().save(Path(__file__).resolve().parents[1] / "Data" / "CK3Practice.png", optimize=True)
