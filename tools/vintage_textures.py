"""Pixel-art textures (32x32) for the vintage machines: weathered yellow paint, gunmetal steel, tread rubber, rust,
wooden seat planks and lamp lenses. Deterministic (fixed seeds), so re-running gen_assets.py gives the same files.

Called from gen_assets.py: write_textures(out_dir) -> list of texture names.
"""
import os
import numpy as np
from PIL import Image

N = 32


def _rng(seed):
    return np.random.default_rng(seed)


def _smooth_noise(rng, cells):
    """Low-frequency value noise in 0..1 (bilinear from a coarse grid, wraps so it tiles)."""
    g = rng.random((cells, cells))
    ys, xs = np.mgrid[0:N, 0:N] / N * cells
    x0, y0 = xs.astype(int) % cells, ys.astype(int) % cells
    x1, y1 = (x0 + 1) % cells, (y0 + 1) % cells
    fx, fy = xs - np.floor(xs), ys - np.floor(ys)
    fx, fy = fx * fx * (3 - 2 * fx), fy * fy * (3 - 2 * fy)
    top = g[y0, x0] * (1 - fx) + g[y0, x1] * fx
    bot = g[y1, x0] * (1 - fx) + g[y1, x1] * fx
    return top * (1 - fy) + bot * fy


def _palette(levels, value):
    """Map 0..1 values onto a small palette (pixel-art style banding)."""
    idx = np.clip((value * len(levels)).astype(int), 0, len(levels) - 1)
    pal = np.array(levels, dtype=np.uint8)
    return pal[idx]


# Paint colours (1.6.0): 5 tones dark -> light, plus a scratch and a rivet highlight/shadow colour.
# "yellow" is the original 1.5.0 paint. Keys match the vanilla dye colours, so a dye repaints a machine.
PAINTS = {
    "yellow": [(160, 108, 22), (196, 138, 28), (222, 164, 36), (236, 182, 52), (246, 200, 78)],
    "orange": [(150, 64, 16), (190, 86, 22), (216, 104, 30), (232, 122, 42), (244, 144, 64)],
    "red":    [(112, 26, 22), (146, 34, 28), (170, 44, 34), (188, 58, 44), (204, 80, 62)],
    "green":  [(42, 74, 30), (56, 96, 38), (70, 116, 44), (86, 132, 54), (108, 150, 70)],
    "blue":   [(26, 50, 96), (34, 66, 124), (44, 82, 148), (58, 98, 166), (80, 118, 182)],
    "purple": [(62, 34, 86), (80, 44, 110), (98, 56, 130), (116, 70, 148), (136, 90, 164)],
    "pink":   [(170, 84, 110), (196, 104, 132), (214, 124, 150), (228, 144, 166), (238, 166, 184)],
    "white":  [(170, 168, 160), (196, 194, 186), (214, 212, 204), (228, 226, 218), (240, 238, 232)],
    "gray":   [(84, 86, 88), (102, 104, 106), (118, 120, 122), (134, 136, 138), (152, 154, 156)],
    "black":  [(26, 26, 28), (36, 36, 38), (46, 46, 48), (56, 56, 60), (70, 70, 74)],
    "woad":   [(22, 30, 62), (30, 40, 80), (38, 52, 98), (50, 64, 114), (66, 82, 132)],
}


def _lighten(c, k):
    return tuple(int(v + (255 - v) * k) for v in c)


def paint(color="yellow"):
    levels = PAINTS[color]
    rng = _rng(11)
    # sun-faded mottling + fine grain, banded into 5 tones
    v = 0.55 * _smooth_noise(rng, 4) + 0.3 * _smooth_noise(rng, 8) + 0.15 * rng.random((N, N))
    img = _palette(levels, v)
    scratch = _lighten(levels[3], 0.35)
    rivet_hi, rivet_lo = _lighten(levels[4], 0.3), tuple(int(c * 0.6) for c in levels[0])
    # grime towards the bottom with a few vertical drip streaks
    for y in range(N - 7, N):
        k = (y - (N - 8)) / 8
        img[y] = (img[y] * (1 - 0.35 * k) + np.array([70, 52, 30]) * 0.35 * k).astype(np.uint8)
    for x in rng.choice(N, 3, replace=False):
        top = rng.integers(16, 24)
        for y in range(top, N):
            img[y, x] = (img[y, x] * 0.88).astype(np.uint8)
    # scratches: short light diagonal lines
    for _ in range(2):
        x, y, ln = rng.integers(0, N), rng.integers(2, N - 10), rng.integers(3, 6)
        for i in range(ln):
            img[(y + i) % N, (x + i) % N] = scratch
    # chipped paint showing dark primer, with a rust rim and a rust run below one chip
    for c in range(3):
        cx, cy = rng.integers(1, N - 2), rng.integers(1, N - 9)
        r = 1 if c else 0
        for dy in range(-r - 1, r + 2):
            for dx in range(-r - 1, r + 2):
                d = abs(dx) + abs(dy)
                px, py = (cx + dx) % N, (cy + dy) % N
                if d <= r:
                    img[py, px] = (66, 60, 54)
                elif d == r + 1:
                    img[py, px] = (140, 78, 38)
        if c == 0:
            for y in range(cy + r + 1, min(N, cy + r + 6)):
                img[y, cx] = (128, 74, 36) if (y - cy) % 3 else (150, 90, 44)
    # a row of rivets near the top
    for x in range(3, N, 8):
        img[2, x] = rivet_hi
        img[3, x] = rivet_lo
    return img


def steel():
    rng = _rng(23)
    v = 0.45 * _smooth_noise(rng, 4) + 0.55 * rng.random((N, N))
    v = 0.6 * v + 0.4 * np.repeat(rng.random((N, 1)), N, axis=1)     # horizontal brushing
    img = _palette([(52, 54, 58), (66, 68, 72), (80, 82, 86), (94, 96, 100)], v)
    for _ in range(6):                                              # scuffs
        x, y, ln = rng.integers(0, N), rng.integers(0, N), rng.integers(3, 8)
        for i in range(ln):
            img[y, (x + i) % N] = (126, 128, 130)
    cx, cy = 22, 20                                                 # oil stain
    for y in range(N):
        for x in range(N):
            if (x - cx) ** 2 + ((y - cy) * 1.4) ** 2 < 18:
                img[y, x] = (img[y, x] * 0.7).astype(np.uint8)
    for bx, by in ((3, 3), (27, 3), (3, 27), (27, 27)):            # bolt heads
        img[by:by + 2, bx:bx + 2] = (130, 132, 134)
        img[by + 2, bx:bx + 2] = (34, 35, 38)
        img[by:by + 2, bx + 2] = (34, 35, 38)
    return img


def rubber():
    rng = _rng(37)
    v = 0.5 * rng.random((N, N)) + 0.5 * _smooth_noise(rng, 6)
    img = _palette([(26, 25, 24), (34, 33, 31), (40, 39, 36)], v)
    # chevron tread lugs, repeating every 8 rows
    for y in range(N):
        for x in range(N):
            k = (y + abs(x - N // 2) // 2) % 8
            if k in (0, 1, 2):
                img[y, x] = (56, 54, 50) if k == 0 else (48, 46, 43)
            elif k == 3:
                img[y, x] = (18, 17, 16)
    # dried mud in a few grooves
    for _ in range(14):
        x, y = rng.integers(0, N), rng.integers(0, N)
        img[y, x] = (92, 70, 46)
    return img


def rust():
    rng = _rng(41)
    v = 0.4 * _smooth_noise(rng, 5) + 0.35 * _smooth_noise(rng, 10) + 0.25 * rng.random((N, N))
    img = _palette([(84, 40, 22), (110, 56, 28), (138, 74, 34), (164, 96, 44), (186, 122, 62)], v)
    for _ in range(10):                                             # flakes of old paint
        x, y = rng.integers(0, N - 1), rng.integers(0, N - 1)
        img[y, x] = (196, 146, 46)
    return img


def wood():
    rng = _rng(53)
    img = np.zeros((N, N, 3), np.uint8)
    for y in range(N):
        plank = y // 8
        base = [(116, 76, 42), (104, 68, 38), (124, 84, 48), (110, 72, 40)][plank % 4]
        for x in range(N):
            g = np.sin((x + plank * 7) * 0.45 + np.sin(y * 0.9 + plank) * 1.4)
            f = 0.9 + 0.12 * g + 0.06 * rng.random()
            img[y, x] = np.clip(np.array(base) * f, 0, 255)
        if y % 8 == 7:
            img[y] = (58, 38, 22)                                   # gap between planks
    for x, y in ((5, 3), (22, 12), (12, 27)):                       # knots
        img[y, x] = (70, 44, 24)
        img[y, x + 1] = (84, 54, 30)
    return img


def glass():
    """Lamp lens: warm glow in the middle, amber edge, steel rim, a highlight."""
    img = np.zeros((N, N, 3), np.uint8)
    c = (N - 1) / 2
    for y in range(N):
        for x in range(N):
            d = ((x - c) ** 2 + (y - c) ** 2) ** 0.5 / c
            if d > 0.98 or x in (0, N - 1) or y in (0, N - 1):
                img[y, x] = (70, 72, 76)
            else:
                t = min(1.0, d)
                img[y, x] = (int(255 - 50 * t), int(246 - 100 * t), int(196 - 150 * t))
    img[7:11, 8:12] = (255, 255, 240)
    img[11:13, 12:14] = (255, 252, 220)
    return img


TEXTURES = {"paint": paint, "steel": steel, "rubber": rubber, "rust": rust, "glass": glass}


def write_textures(out_dir):
    os.makedirs(out_dir, exist_ok=True)
    for name, fn in TEXTURES.items():
        Image.fromarray(fn(), "RGB").save(os.path.join(out_dir, name + ".png"))
    for color in PAINTS:
        Image.fromarray(paint(color), "RGB").save(os.path.join(out_dir, "paint-" + color + ".png"))
    return list(TEXTURES)


if __name__ == "__main__":
    import sys
    write_textures(sys.argv[1])
