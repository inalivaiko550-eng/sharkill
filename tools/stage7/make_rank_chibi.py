# -*- coding: utf-8 -*-
# Stage 10: chibi Ellen faces for the rank icons (D, C, B, A, S, SS, SSS, ULTRAKILL).
#
# Every face is a circular crop of a DIFFERENT fan-art chibi sticker (sources in rank_faces/src),
# so each rank has its own picture instead of one reworked drawing. Anger escalates with rank:
#
#   D  - calm, happy closed-ish eyes (p01)          "да" vibes, sweet little smile
#   C  - smug smirk, side glance (h3)               confident, slightly teasing
#   B  - content, eyes closed, tiny ^ smile (q041)     happy
#   A  - annoyed, furrowed brows (h2)               "don't push me"
#   S  - displeased side glance, scowling (p08)     open irritation
#   SS - shouting angry, mouth wide open (em1)      red-hot eye glints + red anger spikes
#   SSS- cold furious glare (h17)                   blazing red eyes + stronger red spikes
#   U  - ULTRAKILL, teeth clenched, death glare (h11) golden blazing eyes + orange/red double spikes
#
# Sources: web search "ellen joe chibi" (Pinterest / emoji.gg fan stickers), local personal use only.
# Sources are copied to rank_faces/src/ so the generator is reproducible offline.
#
# Usage: python tools/stage7/make_rank_chibi.py [out_dir]
#        default out_dir: tools/stage7/rank_faces -> writes face_<KEY>.png (128x128 RGBA)
import math
import os
import sys

import numpy as np
from PIL import Image, ImageChops, ImageDraw, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))
SRC_DIR = os.path.join(HERE, 'rank_faces', 'src')
DEFAULT_OUT = os.path.join(HERE, 'rank_faces')

N = 128
INK = (20, 16, 24, 255)

# key -> (source file, cx, cy, half)  circle = (cx-half, cy-half)-(cx+half, cy+half) in source pixels
CIRCLES = {
    'D': ('p01.jpg', 247, 285, 205),
    'C': ('h3.png', 300, 455, 255),
    'B': ('q041.jpg', 400, 355, 250),        # content, closed eyes, tiny smile (same artist as S)
    'A': ('h2.png', 470, 480, 330),
    'S': ('p08.jpg', 318, 380, 215),
    'SS': ('em1.png', 250, 270, 190),
    'SSS': ('h17.jpg', 215, 185, 170),
    'U': ('h11.jpg', 700, 760, 470),
}


def _load(name):
    return Image.open(os.path.join(SRC_DIR, name)).convert('RGBA')


def circle(src, cx, cy, half, size=N, ss=3):
    """Circular crop of the source with a soft antialiased edge."""
    im = _load(src)
    x0, y0, x1, y1 = cx - half, cy - half, cx + half, cy + half
    pad = int(half * 0.1)
    reg = im.crop((x0 - pad, y0 - pad, x1 + pad, y1 + pad))
    w = size * ss
    reg = reg.resize((w, w), Image.LANCZOS)
    m = Image.new('L', (w, w), 0)
    pd = pad * (w / float(x1 - x0 + 2 * pad))
    ImageDraw.Draw(m).ellipse((pd, pd, w - pd, w - pd), fill=255)
    m = m.filter(ImageFilter.GaussianBlur(0.6))
    res = Image.new('RGBA', (w, w), (0, 0, 0, 0))
    res.paste(reg, (0, 0), m)
    return res.resize((size, size), Image.LANCZOS)


def _ring_aura(im, color, strength=0.9, rays=14, seed=3, radius=56, length=9, width=0.10, blur=0.8):
    """Spikes radiating from behind the circular face (kept outside the face disc)."""
    size = im.size
    layer = Image.new('RGBA', size, (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    rng = np.random.default_rng(seed)
    c = size[0] / 2.0
    for i in range(rays):
        ang = 2 * np.pi * i / rays + rng.uniform(-0.10, 0.10)
        r0 = radius + rng.uniform(-1.5, 1.5)
        r1 = r0 + length + rng.uniform(-1.5, 2.5)
        hw = width + rng.uniform(-0.02, 0.02)
        p0 = (c + r0 * math.cos(ang - hw), c + r0 * math.sin(ang - hw))
        tip = (c + r1 * math.cos(ang), c + r1 * math.sin(ang))
        p1 = (c + r0 * math.cos(ang + hw), c + r0 * math.sin(ang + hw))
        d.polygon([p0, tip, p1], fill=color + (int(255 * strength),))
    layer = layer.filter(ImageFilter.GaussianBlur(blur))
    keep = Image.new('L', size, 0)
    k = 4
    ImageDraw.Draw(keep).ellipse((k, k, size[0] - k, size[1] - k), fill=255)
    keep = keep.filter(ImageFilter.GaussianBlur(0.8))
    layer.putalpha(ImageChops.multiply(layer.getchannel('A'), ImageChops.invert(keep)))
    out = Image.new('RGBA', size, (0, 0, 0, 0))
    out.alpha_composite(layer)
    out.alpha_composite(im)
    return out


def _tint(im, fn, color, alpha):
    a = np.array(im).astype(np.float32)
    m = fn(a) & (a[..., 3] > 128)
    for c in range(3):
        a[m, c] = a[m, c] * (1 - alpha) + color[c] * alpha
    return Image.fromarray(np.clip(a, 0, 255).astype(np.uint8), 'RGBA')


def _saturated_red(a):
    r, g, b = a[..., 0], a[..., 1], a[..., 2]
    return (r - g > 60) & (r > 140) & (r > b)


def _bright(a):
    return a[..., :3].mean(2) > 165


def make_faces():
    faces = {}
    faces['D'] = circle(*CIRCLES['D'])
    faces['C'] = circle(*CIRCLES['C'])

    faces['B'] = circle(*CIRCLES['B'])
    faces['A'] = circle(*CIRCLES['A'])
    faces['S'] = circle(*CIRCLES['S'])

    # SS: shouting, red-hot eye glints + one ring of red anger spikes
    f = circle(*CIRCLES['SS'])
    f = _tint(f, _saturated_red, (255, 70, 50), 0.45)
    f = _tint(f, _bright, (255, 150, 120), 0.55)
    faces['SS'] = _ring_aura(f, (236, 40, 60), 0.9, rays=12, seed=5, radius=57, length=8, width=0.11)

    # SSS: furious glare, blazing red eyes + stronger red spikes
    f = circle(*CIRCLES['SSS']).resize((N * 4, N * 4), Image.LANCZOS)
    a = np.array(f).astype(np.float32)
    yy, xx = np.mgrid[0:a.shape[0], 0:a.shape[1]]
    k = a.shape[0] / 128.0
    m = (((xx / k - 52) / 11.5) ** 2 + ((yy / k - 82) / 6.5) ** 2 <= 1.0) | \
        (((xx / k - 91) / 11.5) ** 2 + ((yy / k - 82) / 6.5) ** 2 <= 1.0)
    r_, g_, b_ = a[..., 0], a[..., 1], a[..., 2]
    hot = m & (r_ > 150) & (r_ > g_ + 40)
    for c, col in enumerate((255, 60, 40)):
        a[hot, c] = a[hot, c] * 0.35 + col * 0.65
    glint = m & (g_ > 70) & (r_ > 200)
    for c, col in enumerate((255, 210, 170)):
        a[glint, c] = a[glint, c] * 0.30 + col * 0.70
    f = Image.fromarray(np.clip(a, 0, 255).astype(np.uint8), 'RGBA').resize((N, N), Image.LANCZOS)
    faces['SSS'] = _ring_aura(f, (240, 30, 50), 1.0, rays=14, seed=7, radius=57, length=10, width=0.10)

    # U: ULTRAKILL glare, golden blazing eyes + orange/red double spikes
    f = circle(*CIRCLES['U'])
    a = np.array(f).astype(np.float32)
    yy, xx = np.mgrid[0:a.shape[0], 0:a.shape[1]]
    r_, g_, b_ = a[..., 0], a[..., 1], a[..., 2]
    box_l = (xx > 34) & (xx < 58) & (yy > 103) & (yy < 117)
    box_r = (xx > 85) & (xx < 108) & (yy > 102) & (yy < 116)
    white = (box_l | box_r) & (r_ > 225) & (g_ > 225) & (b_ > 225)
    for c, col in enumerate((255, 170, 20)):
        a[white, c] = a[white, c] * 0.45 + col * 0.55
    f = Image.fromarray(np.clip(a, 0, 255).astype(np.uint8), 'RGBA')
    f = _ring_aura(f, (255, 150, 30), 0.95, rays=16, seed=11, radius=56, length=10, width=0.10)
    faces['U'] = _ring_aura(f, (255, 50, 40), 0.6, rays=10, seed=13, radius=56, length=6, width=0.20, blur=1.2)
    return faces


LEVELS = ['D', 'C', 'B', 'A', 'S', 'SS', 'SSS', 'U']


def make_all(out_dir=None):
    out_dir = out_dir or DEFAULT_OUT
    os.makedirs(out_dir, exist_ok=True)
    faces = make_faces()
    for key in LEVELS:
        faces[key].save(os.path.join(out_dir, 'face_%s.png' % key))
    return faces


if __name__ == '__main__':
    out = sys.argv[1] if len(sys.argv) > 1 else DEFAULT_OUT
    fs = make_all(out)
    print('faces:', ', '.join('%s->%s' % (k, os.path.join(out, 'face_%s.png' % k)) for k in LEVELS))
