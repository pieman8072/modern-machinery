"""The "Realistic" look (1.7.0): the user's Amuse (Stable Diffusion XL) pictures, shrunk to 32x32.

Sources are art/amuse/{paint,steel,rubber,rust}.png (256 px copies of the user's 1024 px originals). The user's
yellow paint is recoloured for every dye colour: its brightness is mapped onto that colour's 5 tones from
vintage_textures.PAINTS, and worn-through (grey, unsaturated) pixels keep their original colour.
Called from gen_assets.py: write_textures(art_dir, out_dir).
"""
import os
import numpy as np
from PIL import Image, ImageEnhance
import vintage_textures as vt

PARTS = ("paint", "steel", "rubber", "rust")


def _small(path):
    im = Image.open(path).convert("RGB").resize((32, 32), Image.LANCZOS)
    return ImageEnhance.Contrast(im).enhance(1.25)


def write_textures(art_dir, out_dir):
    os.makedirs(out_dir, exist_ok=True)
    tex = {k: _small(os.path.join(art_dir, k + ".png")) for k in PARTS}
    for k in ("steel", "rubber", "rust"):
        tex[k].save(os.path.join(out_dir, k + ".png"))
    p = np.asarray(tex["paint"]).astype(float)
    lum = p @ [0.299, 0.587, 0.114]
    sat = p.max(2) - p.min(2)
    lo, hi = np.percentile(lum, 3), np.percentile(lum, 97)
    t = np.clip((lum - lo) / max(hi - lo, 1), 0, 1)
    worn = np.clip((60 - sat) / 40, 0, 1)[..., None]
    for c, levels in vt.PAINTS.items():
        if c == "yellow":
            tex["paint"].save(os.path.join(out_dir, "paint-yellow.png"))
            continue
        L = np.array(levels, float)
        x = t * (len(L) - 1)
        i = np.clip(x.astype(int), 0, len(L) - 2)
        f = (x - i)[..., None]
        img = (L[i] * (1 - f) + L[i + 1] * f) * (1 - worn) + p * worn
        Image.fromarray(np.clip(img, 0, 255).astype(np.uint8)).save(os.path.join(out_dir, f"paint-{c}.png"))
    return ["steel", "rubber", "rust"] + [f"paint-{c}" for c in vt.PAINTS]
