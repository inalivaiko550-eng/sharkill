# -*- coding: utf-8 -*-
# Stage 7 UI asset generator: builds all Ellen Joe themed UI PNGs into stage7/assets/ui.
# Sources: stage7/art_src (local chibi Ellen art), stage7/orig_ui (original white UI masks
# extracted from the game bundles for shape-preserving recolors), stage7/fonts (game fonts).
# Usage: python tools/stage7/make_ui_assets.py
import os, sys, math, random
import numpy as np
from PIL import Image, ImageDraw, ImageFont, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
S7 = os.path.join(ROOT, 'stage7')
SRC = os.path.join(S7, 'art_src')
ORIG = os.path.join(S7, 'orig_ui')
FONTS = os.path.join(S7, 'fonts')
OUT = os.path.join(S7, 'assets', 'ui')
os.makedirs(OUT, exist_ok=True)

F_DISPLAY = os.path.join(FONTS, 'BowlbyOneSC-Regular.ttf')
F_MONO = os.path.join(FONTS, 'VCR_OSD_MONO_1.001.ttf')

# palette
ICE_TOP = (246, 251, 255)
ICE_BOT = (150, 205, 255)
NAVY_DARK = (7, 14, 26)
NAVY_MID = (16, 36, 62)
NAVY_LIGHT = (30, 66, 104)
RED = (232, 48, 72)
RED_DARK = (150, 20, 40)
TEXT_LIGHT = (222, 238, 255)
TEXT_DIM = (120, 160, 200)


def load(name):
    return Image.open(os.path.join(SRC, name)).convert('RGBA')


def save(img, name):
    img.save(os.path.join(OUT, name + '.png'), optimize=True)
    return name + '.png'


def lerp(c0, c1, t):
    return tuple(int(round(c0[i] + (c1[i] - c0[i]) * t)) for i in range(3))


def vgrad_rgb(h, top, bot):
    t = np.linspace(0.0, 1.0, h)[:, None, None]
    a = np.array(top, dtype=np.float32)[None, None, :]
    b = np.array(bot, dtype=np.float32)[None, None, :]
    return (a + (b - a) * t).astype(np.uint8)


def recolor_mask(src_name, top, bot, dark=None):
    """Recolor a white (or white+black) UI mask keeping its alpha and shape.
    Pure white parts take the vertical ice gradient; if dark is given, black/AA
    parts are mapped from dark -> gradient by luminance."""
    im = Image.open(os.path.join(ORIG, src_name)).convert('RGBA')
    a = np.array(im).astype(np.float32)
    h = a.shape[0]
    lum = a[..., :3].mean(axis=2) / 255.0
    grad = vgrad_rgb(h, top, bot).astype(np.float32)  # (h,1,3)
    if dark is None:
        rgb = grad * lum[..., None]
    else:
        d = np.array(dark, dtype=np.float32)[None, None, :]
        rgb = d + (grad - d) * lum[..., None]
    out = np.empty_like(a)
    out[..., :3] = np.clip(rgb, 0, 255)
    out[..., 3] = a[..., 3]
    save(Image.fromarray(out.astype(np.uint8), 'RGBA'), src_name[:-4].replace(' ', '_'))


# ------------------------------------------------------------------ generic masks
GENERIC = [
    # (orig file, top, bottom, dark)
    ('Round_FillLarge.png', (244, 250, 255), (196, 221, 247), None),
    ('Round_FillSmall.png', (244, 250, 255), (196, 221, 247), None),
    ('Background.png', (240, 247, 255), (186, 214, 244), None),
    ('Round_BorderLarge.png', (252, 254, 255), (128, 196, 255), None),
    ('Round_BorderSmall.png', (252, 254, 255), (128, 196, 255), None),
    ('Round_BorderLargeBlack.png', (252, 254, 255), (140, 202, 255), (8, 15, 28)),
    ('Round_DropdownPanel.png', (250, 253, 255), (150, 205, 255), (8, 16, 28)),
    ('Round_VertHandle_Invert.png', (236, 246, 255), (126, 196, 255), None),
    ('Round_VertHandle_Invert_1.png', (236, 246, 255), (126, 196, 255), None),
    ('Round_HorizHandle_Invert.png', (236, 246, 255), (126, 196, 255), None),
    ('Round_HorizHandle.png', (236, 246, 255), (126, 196, 255), None),
    ('Round_SliderFill.png', (236, 246, 255), (126, 196, 255), None),
    ('Round_Meter.png', (232, 245, 255), (110, 186, 255), None),
    ('Round_MeterLeft.png', (232, 245, 255), (110, 186, 255), None),
    ('Round_MeterRight.png', (232, 245, 255), (110, 186, 255), None),
    ('Round_AntiHealth.png', (255, 150, 165), (200, 32, 62), None),
    ('Check.png', (224, 244, 255), (96, 176, 255), None),
    ('checkmark.png', (224, 244, 255), (96, 176, 255), None),
    ('arrow.png', (224, 244, 255), (96, 176, 255), None),
    ('backarrow.png', (224, 244, 255), (96, 176, 255), None),
    ('Knob.png', (232, 246, 255), (110, 186, 255), None),
    ('circle.png', (224, 244, 255), (96, 176, 255), None),
    ('circlethick.png', (224, 244, 255), (96, 176, 255), None),
    ('meter.png', (224, 244, 255), (96, 176, 255), None),
]


def make_generic():
    for f, top, bot, dark in GENERIC:
        recolor_mask(f, top, bot, dark)


# ------------------------------------------------------------------ helpers: gradients, glow, text
def make_bg(w, h, top=(8, 18, 34), bot=(20, 48, 82), grid=True, glow=None, stripes=True):
    """Cold dark background with subtle diagonal stripes and optional radial glow."""
    g = vgrad_rgb(h, top, bot)
    img = np.zeros((h, w, 4), dtype=np.float32)
    img[..., :3] = g
    img[..., 3] = 255.0
    yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
    if stripes:
        # diagonal bands every 46 px, very subtle
        band = ((xx + yy) % 46.0) / 46.0
        line = np.clip(1.0 - np.abs(band - 0.5) * 46.0, 0.0, 1.0)
        img[..., :3] += line[..., None] * np.array([10, 24, 40], dtype=np.float32) * 0.55
    if grid:
        step = 48
        gx = ((xx % step) < 1.2).astype(np.float32)
        gy = ((yy % step) < 1.2).astype(np.float32)
        dots = np.maximum(gx, gy) * 0.35
        img[..., :3] += dots[..., None] * np.array([30, 70, 110], dtype=np.float32) * 0.5
    if glow:
        cx, cy, rad, col, strength = glow
        d = np.sqrt((xx - cx) ** 2 + (yy - cy) ** 2) / float(rad)
        f = np.clip(1.0 - d, 0.0, 1.0) ** 2 * strength
        for c in range(3):
            img[..., c] += f * col[c]
    out = np.clip(img, 0, 255).astype(np.uint8)
    return Image.fromarray(out, 'RGBA')


def add_glow_layer(canvas, cx, cy, rad, col=(80, 150, 255), strength=0.55):
    w, h = canvas.size
    yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
    d = np.sqrt((xx - cx) ** 2 + (yy - cy) ** 2) / float(rad)
    f = np.clip(1.0 - d, 0.0, 1.0) ** 2 * strength
    layer = np.zeros((h, w, 4), dtype=np.uint8)
    layer[..., 0] = col[0]
    layer[..., 1] = col[1]
    layer[..., 2] = col[2]
    layer[..., 3] = np.clip(f * 255.0, 0, 255).astype(np.uint8)
    gl = Image.fromarray(layer, 'RGBA')
    return Image.alpha_composite(canvas, gl)


def fit_resize(art, box_w, box_h):
    w, h = art.size
    s = min(box_w / float(w), box_h / float(h))
    nw, nh = max(1, int(round(w * s))), max(1, int(round(h * s)))
    return art.resize((nw, nh), Image.LANCZOS)


def paste_art(canvas, art, x, y, box_w, box_h, anchor='center'):
    r = fit_resize(art, box_w, box_h)
    if anchor == 'center':
        px = int(x + (box_w - r.size[0]) / 2)
        py = int(y + (box_h - r.size[1]) / 2)
    elif anchor == 'bottom':
        px = int(x + (box_w - r.size[0]) / 2)
        py = int(y + box_h - r.size[1])
    else:
        px, py = int(x), int(y)
    canvas.alpha_composite(r, (px, py))
    return px, py, r.size[0], r.size[1]


def text_mask(w, h, text, font_path, size, stroke=0, pos=None, anchor='la', spacing=4):
    m = Image.new('L', (w, h), 0)
    d = ImageDraw.Draw(m)
    f = ImageFont.truetype(font_path, size)
    d.text(pos if pos else (0, 0), text, font=f, fill=255, stroke_width=stroke, stroke_fill=255, anchor=anchor, spacing=spacing)
    return m, f


def fill_mask(mask, top, bot, dark_stroke=None):
    w, h = mask.size
    ma = np.array(mask).astype(np.float32) / 255.0
    grad = vgrad_rgb(h, top, bot).astype(np.float32)
    out = np.zeros((h, w, 4), dtype=np.float32)
    out[..., :3] = grad
    out[..., 3] = ma * 255.0
    return Image.fromarray(np.clip(out, 0, 255).astype(np.uint8), 'RGBA')


def gradient_text(text, font_path, size, top, bot, stroke=0, stroke_col=(6, 12, 24)):
    """Render gradient-filled text on transparent canvas sized to the text bounds."""
    f = ImageFont.truetype(font_path, size)
    tmp = ImageDraw.Draw(Image.new('L', (8, 8)))
    bb = tmp.textbbox((0, 0), text, font=f, stroke_width=stroke)
    tw, th = bb[2] - bb[0], bb[3] - bb[1]
    pad = 4
    w, h = tw + pad * 2, th + pad * 2
    ox, oy = pad - bb[0], pad - bb[1]
    out = Image.new('RGBA', (w, h), (0, 0, 0, 0))
    if stroke > 0:
        sm = Image.new('L', (w, h), 0)
        ImageDraw.Draw(sm).text((ox, oy), text, font=f, fill=255, stroke_width=stroke, stroke_fill=255)
        sc = Image.new('RGBA', (w, h), stroke_col + (0,))
        sc.putalpha(sm)
        out = Image.alpha_composite(out, sc)
    fm = Image.new('L', (w, h), 0)
    ImageDraw.Draw(fm).text((ox, oy), text, font=f, fill=255)
    out = Image.alpha_composite(out, fill_mask(fm, top, bot))
    return out, (tw, th, bb)


def fit_font_size(text, font_path, max_w, max_h, start=200, min_size=8, stroke=0):
    size = start
    tmp = ImageDraw.Draw(Image.new('L', (8, 8)))
    while size > min_size:
        f = ImageFont.truetype(font_path, size)
        bb = tmp.textbbox((0, 0), text, font=f, stroke_width=stroke)
        if (bb[2] - bb[0]) <= max_w and (bb[3] - bb[1]) <= max_h:
            return size
        size -= 1
    return min_size


def draw_wrapped(draw, text, font, x, y, max_w, fill, line_gap=6, max_lines=4):
    words = text.split(' ')
    lines = []
    cur = ''
    for wd in words:
        test = (cur + ' ' + wd).strip()
        if draw.textlength(test, font=font) <= max_w or not cur:
            cur = test
        else:
            lines.append(cur)
            cur = wd
    if cur:
        lines.append(cur)
    if len(lines) > max_lines:
        lines = lines[:max_lines]
        lines[-1] = lines[-1].rstrip('.,') + '...'
    yy = y
    for ln in lines:
        draw.text((x, yy), ln, font=font, fill=fill)
        asc, desc = font.getmetrics()
        yy += asc + desc + line_gap
    return yy


# ------------------------------------------------------------------ wordmark / logo
TITLE_TEXT = 'SHARKILL'   # Stage 7.1: main menu title renamed ELLEN JOE -> SHARKILL


def make_wordmark(name, w, h, text=TITLE_TEXT):
    canvas = Image.new('RGBA', (w, h), (0, 0, 0, 0))
    margin_x = int(w * 0.03)
    margin_y = int(h * 0.08)
    bar_h = max(2, int(h * 0.055))
    size = fit_font_size(text, F_DISPLAY, w - 2 * margin_x, h - 2 * margin_y - bar_h - int(h * 0.06), start=int(h * 1.2), stroke=0)
    gt, (tw, th, bb) = gradient_text(text, F_DISPLAY, size, (255, 255, 255), (150, 208, 255), stroke=0)
    gx = (w - tw) // 2 - 4
    gy = int(h * 0.06)
    canvas.alpha_composite(gt, (gx, gy))
    # red accent bar under the wordmark, slanted cut on the right
    bar_y = gy + th + int(h * 0.05)
    bar_x0 = gx + 4
    bar_x1 = gx + tw - 4
    bar = Image.new('RGBA', (w, h), (0, 0, 0, 0))
    bd = ImageDraw.Draw(bar)
    slant = max(2, int(bar_h * 0.8))
    bd.polygon([(bar_x0, bar_y), (bar_x1, bar_y), (bar_x1 - slant, bar_y + bar_h), (bar_x0, bar_y + bar_h)], fill=RED + (255,))
    # brighter red tip
    bd.polygon([(bar_x1 - int((bar_x1 - bar_x0) * 0.18), bar_y), (bar_x1, bar_y), (bar_x1 - slant, bar_y + bar_h), (bar_x1 - int((bar_x1 - bar_x0) * 0.18) - slant, bar_y + bar_h)], fill=(255, 96, 112, 255))
    canvas = Image.alpha_composite(canvas, bar)
    save(canvas, name)


def make_logos():
    make_wordmark('art_logo', 2048, 339)
    make_wordmark('art_logo_wide', 2048, 329)
    # small versions from the 2048x339 wordmark
    big = Image.open(os.path.join(OUT, 'art_logo.png')).convert('RGBA')
    save(big.resize((399, 64), Image.LANCZOS), 'art_logo_smaller')
    save(big.resize((200, 32), Image.LANCZOS), 'art_logo_smallest')


# ------------------------------------------------------------------ circuit texture (tileable)
def make_circuit():
    W, H = 1215, 795
    rnd = random.Random(20261217)
    img = Image.new('RGBA', (W, H), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    step = 45

    def wrap_pts(pts):
        xs = [p[0] for p in pts]
        ys = [p[1] for p in pts]
        for dx in (-W, 0, W):
            for dy in (-H, 0, H):
                if max(xs) + dx < -20 or min(xs) + dx > W + 20 or max(ys) + dy < -20 or min(ys) + dy > H + 20:
                    continue
                yield [(p[0] + dx, p[1] + dy) for p in pts]

    # faint grid dots
    for gy in range(0, H, step):
        for gx in range(0, W, step):
            d.ellipse((gx - 1, gy - 1, gx + 1, gy + 1), fill=(130, 190, 240, 60))
    # traces
    for i in range(34):
        x = rnd.randrange(0, W // step) * step
        y = rnd.randrange(0, H // step) * step
        pts = [(x, y)]
        horiz = rnd.random() < 0.5
        segs = rnd.randint(2, 5)
        for s in range(segs):
            ln = rnd.randint(1, 5) * step
            if horiz:
                x += ln * rnd.choice((-1, 1))
            else:
                y += ln * rnd.choice((-1, 1))
            pts.append((x, y))
            horiz = not horiz
        red = rnd.random() < 0.16
        col = (255, 84, 104, 245) if red else (150, 208, 255, 235)
        pad = (255, 130, 145, 255) if red else (196, 232, 255, 255)
        for wp in wrap_pts(pts):
            d.line(wp, fill=col, width=3, joint='curve')
            for p in (wp[0], wp[-1]):
                d.ellipse((p[0] - 6, p[1] - 6, p[0] + 6, p[1] + 6), fill=pad)
        # bright core pixel at end
    save(img, 'tex_circuit')


# ------------------------------------------------------------------ main menu / difficulty chibi figure
def make_textmode_v1():
    W, H = 1741, 2048
    canvas = Image.new('RGBA', (W, H), (0, 0, 0, 0))
    canvas = add_glow_layer(canvas, W * 0.52, H * 0.56, W * 0.52, (70, 140, 240), 0.50)
    canvas = add_glow_layer(canvas, W * 0.52, H * 0.56, W * 0.30, (140, 200, 255), 0.30)
    art = load('ellen-05.png')
    # subtle ice rim-light: duplicate art tinted light blue offset behind
    paste_art(canvas, art, 70, 180, W - 140, H - 240, anchor='bottom')
    save(canvas, 'art_textmode_v1')


# ------------------------------------------------------------------ level tiles
TILES = [
    '0-1 Into the Fire', '0-2 The Meatgrinder', '0-3 Double Down', '0-4 A One-Machine Army',
    '0-5 Cerberus', '0-E This Heat This Evil Heat',
    '1-1 Heart of the Sunrise', '1-2 The Burning World', '1-3 Halls of Sacred Remains',
    '1-4 Clair de Lune', '1-E And Then Fell the Ashes', '1-S The Witless',
    '2-1 In the Air Tonight', '2-2 Death at 20,000 Volts', '2-3 Sheer Heart Attack',
    '2-4 Court of the Corpse King', '2-S All-Imperfect Love Song',
    '3-1 Belly of the Beast', '3-1 Belly of the Beast Alternate', '3-2 In the Flesh',
    '4-1 Slaves to Power', '4-2 God Damn the Sun', '4-3 A Shot in the Dark', '4-4 Clair de Soleil',
    '4-S Clash of the Brandicoot',
    '5-1 In the Wake of Poseidon', '5-2 Waves of the Starless Sea', '5-3 Ship of Fools',
    '5-4 Leviathan', '5-S I Only Say Morning',
    '6-1 Cry for the Weeper', '6-2 Aesthetics of Hate',
    '7-1 Garden of Forking Paths', '7-2 Light Up the Night', '7-3 No Sound No Memory',
    '7-4 Like Antennas to Heaven', '7-S Hell Bath No Fury',
    'P-1 Soul Survivor', 'P-2 Wait of the World', 'Developer Museum',
]

# asset key mapping used by the plugin (tile_<code>[_alt]) and the display code
TILE_KEYS = {
    '3-1 Belly of the Beast Alternate': 'tile_3-1_alt',
    'P-1 Soul Survivor': 'tile_P-1',
    'P-2 Wait of the World': 'tile_P-2',
    'Developer Museum': 'tile_museum',
}


def tile_key(name):
    if name in TILE_KEYS:
        return TILE_KEYS[name]
    code = name.split(' ')[0]
    return 'tile_' + code


def make_tile(name, chibi):
    W, H = 640, 480
    img = make_bg(W, H, top=(8, 17, 32), bot=(21, 50, 86), grid=False,
                  glow=(470, 300, 300, (60, 130, 235), 0.55))
    d = ImageDraw.Draw(img)
    # diagonal cold bands
    for i in range(-4, 12):
        x0 = i * 72
        d.polygon([(x0, H), (x0 + 36, H), (x0 + 36 + 230, 0), (x0 + 230, 0)], fill=(255, 255, 255, 7))
    # frame corners
    d.rectangle((0, 0, W - 1, H - 1), outline=(120, 185, 255, 60), width=2)
    # red top-left accent
    d.rectangle((0, 0, 120, 6), fill=RED + (255,))
    # parse code/title
    if name == 'Developer Museum':
        code, title, alt = 'MUSEUM', 'Developer Museum', False
    else:
        code = name.split(' ')[0]
        title = name[len(code) + 1:]
        alt = 'Alternate' in title
    # chibi on the right
    paste_art(img, chibi, 322, 96, 318, 384, anchor='bottom')
    # code text
    max_code_w = 330
    size = fit_font_size(code, F_DISPLAY, max_code_w, 104, start=108, stroke=0)
    gt, (tw, th, bb) = gradient_text(code, F_DISPLAY, size, (255, 255, 255), (140, 200, 255), stroke=0)
    img.alpha_composite(gt, (30, 34))
    # red bar under code
    bar_y = 34 + th + 14
    d = ImageDraw.Draw(img)
    d.polygon([(34, bar_y), (34 + tw + 8, bar_y), (34 + tw, bar_y + 9), (34, bar_y + 9)], fill=RED + (255,))
    # title
    f_title = ImageFont.truetype(F_MONO, 29)
    draw_wrapped(d, title.upper(), f_title, 34, bar_y + 30, 300, TEXT_LIGHT + (255,), line_gap=4, max_lines=5)
    # footer
    f_foot = ImageFont.truetype(F_MONO, 17)
    d.text((34, H - 34), 'ELLEN JOE // ZZZ', font=f_foot, fill=(120, 165, 210, 235))
    if alt:
        f_tag = ImageFont.truetype(F_MONO, 18)
        tw2 = d.textlength('ALTERNATE', font=f_tag)
        d.rectangle((W - tw2 - 34, 16, W - 16, 44), fill=RED_DARK + (230,))
        d.text((W - tw2 - 25, 21), 'ALTERNATE', font=f_tag, fill=(255, 230, 235, 255))
    save(img, tile_key(name))


def make_tiles():
    chibi = load('ellen-05.png')
    for t in TILES:
        make_tile(t, chibi)


# ------------------------------------------------------------------ intermission / backgrounds
def make_intermission():
    W, H = 1920, 1080
    img = make_bg(W, H, top=(6, 13, 26), bot=(16, 40, 70), grid=True, glow=(1180, 560, 560, (60, 130, 235), 0.5))
    paste_art(img, load('ellen-03.png'), 980, 120, 820, 900, anchor='bottom')
    logo = Image.open(os.path.join(OUT, 'art_logo.png')).convert('RGBA')
    logo = logo.resize((760, int(760 * logo.size[1] / logo.size[0])), Image.LANCZOS)
    img.alpha_composite(logo, (110, H - logo.size[1] - 110))
    d = ImageDraw.Draw(img)
    f = ImageFont.truetype(F_MONO, 34)
    d.text((116, H - logo.size[1] - 160), 'INTERMISSION', font=f, fill=(150, 205, 255, 255))
    save(img, 'art_intermission')


def make_school_bg():
    img = make_bg(2048, 996, top=(7, 15, 30), bot=(19, 46, 80), grid=True, glow=(1500, 520, 520, (60, 130, 235), 0.45))
    paste_art(img, load('ellen-04.png'), 1280, 140, 560, 760, anchor='bottom')
    logo = Image.open(os.path.join(OUT, 'art_logo.png')).convert('RGBA')
    logo = logo.resize((720, int(720 * logo.size[1] / logo.size[0])), Image.LANCZOS)
    img.alpha_composite(logo, (110, 150))
    save(img, 'art_school_bg')
    save(img.resize((800, 450), Image.LANCZOS), 'art_school_test')


def make_vn_intro():
    W, H = 2048, 1535
    img = make_bg(W, H, top=(6, 12, 25), bot=(18, 44, 78), grid=True, glow=(1300, 800, 760, (60, 130, 235), 0.5))
    paste_art(img, load('ellen-03.png'), 760, 140, 1180, 1360, anchor='bottom')
    logo = Image.open(os.path.join(OUT, 'art_logo.png')).convert('RGBA')
    logo = logo.resize((900, int(900 * logo.size[1] / logo.size[0])), Image.LANCZOS)
    img.alpha_composite(logo, (100, H - logo.size[1] - 120))
    d = ImageDraw.Draw(img)
    f = ImageFont.truetype(F_MONO, 40)
    d.text((106, H - logo.size[1] - 180), 'PROLOGUE', font=f, fill=(150, 205, 255, 255))
    save(img, 'art_vn_intro')


# ------------------------------------------------------------------ locked cards
def make_locked():
    specs = [('card_locked', 'Locked', (150, 205, 255), False),
             ('card_locked2', 'Locked2', (90, 200, 235), False),
             ('card_locked3', 'Locked3', RED, True)]
    face = load('voice_emote_ellen.png')
    for key, _, accent, red in specs:
        W, H = 320, 240
        img = make_bg(W, H, top=(7, 15, 29), bot=(19, 44, 76), grid=False, glow=(240, 160, 180, (60, 130, 235), 0.45))
        d = ImageDraw.Draw(img)
        for i in range(-2, 8):
            x0 = i * 54
            d.polygon([(x0, H), (x0 + 26, H), (x0 + 26 + 130, 0), (x0 + 130, 0)], fill=(255, 255, 255, 6))
        # chibi face dimmed/cool tinted
        fc = fit_resize(face, 120, 120)
        fa = np.array(fc).astype(np.float32)
        fa[..., 0] *= 0.72
        fa[..., 1] *= 0.86
        fa[..., 2] = np.clip(fa[..., 2] * 1.12 + 12, 0, 255)
        img.alpha_composite(Image.fromarray(fa.astype(np.uint8), 'RGBA'), (W - 128, H - 128))
        # lock glyph
        lx, ly = 34, 58
        d.rounded_rectangle((lx, ly + 26, lx + 46, ly + 72), radius=6, fill=accent + (255,))
        d.arc((lx + 9, ly, lx + 37, ly + 44), start=180, end=360, fill=accent + (255,), width=6)
        d.ellipse((lx + 19, ly + 42, lx + 27, ly + 50), fill=(10, 18, 32, 255))
        d.rectangle((lx + 21, ly + 46, lx + 25, ly + 60), fill=(10, 18, 32, 255))
        # LOCKED text
        size = fit_font_size('LOCKED', F_DISPLAY, 190, 42, start=46)
        gt, (tw, th, bb) = gradient_text('LOCKED', F_DISPLAY, size, (255, 255, 255) if not red else (255, 190, 200), (150, 205, 255) if not red else RED, stroke=0)
        img.alpha_composite(gt, (lx + 58, ly + 8))
        d = ImageDraw.Draw(img)
        d.rectangle((lx, ly + 88, lx + 230, ly + 92), fill=accent + (200,))
        f = ImageFont.truetype(F_MONO, 15)
        d.text((lx, ly + 102), 'ELLEN JOE // LOCKED', font=f, fill=(130, 170, 210, 235))
        save(img, key)


# ------------------------------------------------------------------ ranks
RANKS = [
    ('RankD', 'D', (214, 226, 238), (140, 160, 184)),
    ('RankC', 'C', (180, 244, 250), (86, 190, 214)),
    ('RankB', 'B', (196, 230, 255), (96, 160, 255)),
    ('RankA', 'A', (255, 255, 255), (120, 170, 255)),
    ('RankS', 'S', (255, 196, 204), (255, 86, 110)),
    ('RankSS', 'SS', (255, 170, 184), (240, 52, 84)),
    ('RankSSS', 'SSS', (255, 140, 160), (226, 24, 62)),
    ('RankU', 'ULTRAKILL', (255, 236, 160), (255, 150, 40)),
]
# Stage 10: chibi Ellen faces per rank. D/B are the happy ellen-05 chibi, C..U come from
# the voice emote with growing anger (brows -> frown -> glowing eyes -> red / gold aura).
# Regenerate with tools/stage7/make_rank_chibi.py (pure numpy + pillow; bundled 128x128 PNGs).
RANK_FACES = os.path.join(HERE, 'rank_faces')


def rank_face(key):
    return Image.open(os.path.join(RANK_FACES, 'face_%s.png' % key)).convert('RGBA')


def make_ranks():
    for name, text, top, bot in RANKS:
        orig = Image.open(os.path.join(ORIG, name + '.png')).convert('RGBA')
        W, H = orig.size
        img = Image.new('RGBA', (W, H), (0, 0, 0, 0))
        face0 = rank_face('U' if name == 'RankU' else text)
        face_sz = H - 4
        face = fit_resize(face0, face_sz, face_sz)
        fx = W - face.size[0] - 2
        fy = (H - face.size[1]) // 2
        # subtle dark plate behind face for contrast
        d = ImageDraw.Draw(img)
        d.rounded_rectangle((fx - 4, fy - 2, fx + face.size[0] + 2, fy + face.size[1] + 2), radius=10, fill=(8, 16, 30, 200), outline=top + (140,), width=1)
        img.alpha_composite(face, (fx, fy))
        # letter(s) on the left
        avail = fx - 8
        size = fit_font_size(text, F_DISPLAY, avail, H - 8, start=H + 6, stroke=2)
        gt, (tw, th, bb) = gradient_text(text, F_DISPLAY, size, top, bot, stroke=2, stroke_col=(8, 14, 28))
        gx = max(2, (avail - tw) // 2)
        gy = (H - th) // 2 - 4
        img.alpha_composite(gt, (gx, gy))
        # red accent tick between letter and face
        d = ImageDraw.Draw(img)
        d.polygon([(fx - 10, H - 16), (fx - 4, H - 16), (fx - 9, H - 6), (fx - 15, H - 6)], fill=RED + (230,))
        save(img, 'rank_' + ('U' if name == 'RankU' else text))


# ------------------------------------------------------------------ chibi poses (v1-chan / school / vn variants)
POSES = [
    ('v1-chan-paint-pose1', 'pose_chan_1', 'ellen-05.png'),
    ('v1-chan-paint-pose2', 'pose_chan_2', 'ellen-03.png'),
    ('v1-chan-paint-pose3', 'pose_chan_3', 'ellen-04.png'),
    ('v1-chan-paint-pose4', 'pose_chan_4', 'ellen-01.webp'),
    ('v1-chan-paint-pose5', 'pose_chan_5', 'ellen-02.webp'),
    ('v1-chan-paint-pose6', 'pose_chan_6', 'ellen-05.png'),
    ('v1-chan-paint-pose7', 'pose_chan_7', 'ellen-03.png'),
    ('v1schoolpose1', 'pose_school_1', 'ellen-05.png'),
    ('v1schoolpose2', 'pose_school_2', 'ellen-04.png'),
    ('v1schoolpose3', 'pose_school_3', 'ellen-03.png'),
    ('v1schoolpose4', 'pose_school_4', 'ellen-01.webp'),
    ('v1schoolpose5', 'pose_school_5', 'ellen-02.webp'),
    ('v1schoolpose6', 'pose_school_6', 'ellen-05.png'),
    ('v1schoolpose7', 'pose_school_7', 'ellen-03.png'),
]

# canvas sizes taken from the original sprites (textures.bundle): key -> (w, h)
POSE_SIZES = {
    'pose_chan_1': (1414, 2048), 'pose_chan_2': (1414, 2048), 'pose_chan_3': (1414, 2048),
    'pose_chan_4': (1414, 2048), 'pose_chan_5': (1414, 2048), 'pose_chan_6': (1896, 2048),
    'pose_chan_7': (1365, 2048),
    'pose_school_1': (568, 1200), 'pose_school_2': (588, 1200), 'pose_school_3': (867, 1200),
    'pose_school_4': (498, 1200), 'pose_school_5': (630, 1200), 'pose_school_6': (645, 1200),
    'pose_school_7': (432, 1200),
}


def make_poses():
    for orig_name, key, art_name in POSES:
        W, H = POSE_SIZES[key]
        img = Image.new('RGBA', (W, H), (0, 0, 0, 0))
        art = load(art_name)
        if key in ('pose_chan_6', 'pose_chan_7'):
            art = art.transpose(Image.FLIP_LEFT_RIGHT)
        paste_art(img, art, int(W * 0.04), int(H * 0.04), int(W * 0.92), int(H * 0.92), anchor='center')
        save(img, key)


def main():
    make_generic()
    make_logos()
    make_circuit()
    make_textmode_v1()
    make_tiles()
    make_intermission()
    make_school_bg()
    make_vn_intro()
    make_locked()
    make_ranks()
    make_poses()
    files = sorted(os.listdir(OUT))
    total = sum(os.path.getsize(os.path.join(OUT, f)) for f in files)
    print('generated %d files, %.2f MB' % (len(files), total / 1048576.0))
    for f in files:
        print(' ', f, os.path.getsize(os.path.join(OUT, f)))


if __name__ == '__main__':
    main()
