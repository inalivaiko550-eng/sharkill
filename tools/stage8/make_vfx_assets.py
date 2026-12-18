# -*- coding: utf-8 -*-
"""Stage 8 VFX asset generator.

Builds the cold-palette (ice blue / ice white / black, with red kept for
enemy reads) textures that the EllenVfx runtime module swaps in on a few
vanilla VFX materials (muzzle flash, spark, smoke, shockwave, fire, blood):

  assets/vfx/vfx_<orig-master-name>.png

Every PNG keeps the alpha silhouette of the vanilla master texture
(extracted from the installed game bundles with UnityPy, read only) and
only changes colour: bright details become ice-white, mid tones become
cold blue, edges fade to deep navy, hot red stays a restrained crimson.

Run:  python tools/stage8/make_vfx_assets.py [--check]
"""
import os
import sys

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
S8 = os.path.join(ROOT, 'stage8')
TEX = os.path.join(S8, 'tex')
OUT = os.path.join(S8, 'assets', 'vfx')

# palette (RGB 0..255)
ICE_WHITE = (236, 246, 255)
ICE_BLUE = (120, 190, 255)
DEEP_BLUE = (24, 70, 150)
NAVY_BLACK = (8, 16, 34)
CRIMSON = (200, 44, 60)

# master texture name (file in stage8/tex) -> asset key
MASTERS = {
    'muzzleflash': 'muzzleflash',
    'muzzleflashwhite': 'muzzleflashwhite',
    'spark': 'spark',
    'smokesprite': 'smokesprite',
    'shockwavetex': 'shockwavetex',
    'flame': 'flame',
    'flamecolorless': 'flamecolorless',
    'blooddrop': 'blooddrop',
}


def load_master(name):
    path = os.path.join(TEX, name + '.png')
    if not os.path.exists(path):
        raise SystemExit('missing master texture: ' + path)
    return Image.open(path).convert('RGBA')


def grade(img, mode):
    """Colour-grade an RGBA image keeping its alpha channel unchanged."""
    arr = np.asarray(img).astype(np.float32) / 255.0
    rgb = arr[..., :3]
    a = arr[..., 3]
    lum = (0.2126 * rgb[..., 0] + 0.7152 * rgb[..., 1] + 0.0722 * rgb[..., 2])
    lum_a = lum * a  # premultiplied luminance drives the gradient
    if mode == 'additive':      # white-hot core, cold blue halo
        t = np.clip(lum_a * 1.25, 0, 1)
        col = np.zeros_like(rgb)
        low = np.array(DEEP_BLUE, np.float32) / 255.0
        mid = np.array(ICE_BLUE, np.float32) / 255.0
        hi = np.array(ICE_WHITE, np.float32) / 255.0
        for i in range(3):
            c1 = low[i] + (mid[i] - low[i]) * np.clip(t / 0.65, 0, 1)
            col[..., i] = c1 + (hi[i] - c1) * np.clip((t - 0.65) / 0.35, 0, 1)
        out = np.concatenate([col, a[..., None]], -1)
    elif mode == 'smoke':       # multiply smoke: deep navy fades to black
        low = np.array((34, 52, 92), np.float32) / 255.0
        mid = np.array((150, 190, 235), np.float32) / 255.0
        t = np.clip(lum, 0, 1)
        col = np.zeros_like(rgb)
        for i in range(3):
            col[..., i] = low[i] + (mid[i] - low[i]) * t
        out = np.concatenate([col, a[..., None]], -1)
    elif mode == 'shockwave':   # concentric ring: ice-white rim, blue interior
        t = np.clip(lum, 0, 1)
        col = np.zeros_like(rgb)
        low = np.array(ICE_BLUE, np.float32) / 255.0
        mid = np.array((200, 232, 255), np.float32) / 255.0
        hi = np.array(ICE_WHITE, np.float32) / 255.0
        for i in range(3):
            c1 = low[i] + (mid[i] - low[i]) * np.clip(t / 0.7, 0, 1)
            col[..., i] = c1 + (hi[i] - c1) * np.clip((t - 0.7) / 0.3, 0, 1)
        out = np.concatenate([col, a[..., None]], -1)
    elif mode == 'blood':       # restrained crimson with a cold dark edge
        t = np.clip(lum, 0, 1)
        hot = np.array((236, 70, 84), np.float32) / 255.0
        cool = np.array(CRIMSON, np.float32) / 255.0
        dark = np.array((70, 14, 30), np.float32) / 255.0
        col = np.zeros_like(rgb)
        for i in range(3):
            c1 = dark[i] + (cool[i] - dark[i]) * np.clip(t / 0.7, 0, 1)
            col[..., i] = c1 + (hot[i] - c1) * np.clip((t - 0.7) / 0.3, 0, 1)
        out = np.concatenate([col, a[..., None]], -1)
    elif mode == 'fire':        # cold flame: ice-white tips, blue body
        t = np.clip(lum, 0, 1)
        low = np.array(DEEP_BLUE, np.float32) / 255.0
        mid = np.array(ICE_BLUE, np.float32) / 255.0
        hi = np.array(ICE_WHITE, np.float32) / 255.0
        col = np.zeros_like(rgb)
        for i in range(3):
            c1 = low[i] + (mid[i] - low[i]) * np.clip(t / 0.55, 0, 1)
            col[..., i] = c1 + (hi[i] - c1) * np.clip((t - 0.55) / 0.45, 0, 1)
        out = np.concatenate([col, a[..., None]], -1)
    else:
        raise ValueError(mode)
    return Image.fromarray((np.clip(out, 0, 1) * 255).astype(np.uint8), 'RGBA')


def main():
    os.makedirs(OUT, exist_ok=True)
    only = [a for a in sys.argv[1:] if not a.startswith('--')]
    report = []
    for master, key in sorted(MASTERS.items()):
        if only and key not in only:
            continue
        if master in ('muzzleflash', 'muzzleflashwhite', 'spark'):
            mode = 'additive'
        elif master.startswith('flame'):
            mode = 'fire'
        elif master == 'smokesprite':
            mode = 'smoke'
        elif master == 'shockwavetex':
            mode = 'shockwave'
        elif master == 'blooddrop':
            mode = 'blood'
        else:
            mode = 'additive'
        img = load_master(master)
        out = grade(img, mode)
        dst = os.path.join(OUT, 'vfx_' + key + '.png')
        out.save(dst)
        a = np.asarray(out).astype(np.float32) / 255.0
        m = a[..., 3] > 0.01
        mean_rgb = (a[m][:, :3].mean(0) * 255).round(1).tolist() if m.any() else [0, 0, 0]
        report.append((key, mode, img.size, round(float(a[..., 3].max()), 3), round(float(a[..., 3].mean()), 3), mean_rgb))
    for r in report:
        print('%-18s %-10s %s alphaMax=%.2f alphaMean=%.3f meanRGB=%s' % r)
    print('written %d -> %s' % (len(report), OUT))


if __name__ == '__main__':
    main()
