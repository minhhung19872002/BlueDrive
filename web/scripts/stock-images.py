"""BlueDrive's own background pictures for page headers and heroes (SP-092). Drawn here from numbers, so nobody holds rights in them.
Run: python web/scripts/stock-images.py  -> web/public/stock/<name>.webp (1920x1080) and <name>-s.webp (320x180)."""
import os
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

W, H = 1920, 1080
Y, X = np.mgrid[0:H, 0:W].astype(np.float32)
U, V = X / W, Y / H


def rgb(h):
    return np.array([int(h[i:i + 2], 16) for i in (1, 3, 5)], np.float32)


def ramp(t, *stops):
    """Colours along t (0..1)."""
    t = np.clip(t, 0, 1)[..., None] * (len(stops) - 1)
    cols = np.stack([rgb(s) for s in stops])
    i = np.clip(t.astype(int), 0, len(stops) - 2)[..., 0]
    f = t - i[..., None]
    return cols[i] * (1 - f) + cols[i + 1] * f


def noise(seed, cells):
    """Smooth random field 0..1."""
    g = .2 + .6 * np.random.default_rng(seed).random((cells * 9 // 16 + 2, cells + 1))  # room for the overshoot of the smoothing
    return np.asarray(Image.fromarray(g.astype(np.float32)).resize((W, H), Image.BICUBIC), np.float32)


def ridge(seed, base, height, rough=6):
    """Top edge of a hill for every x."""
    r = np.random.default_rng(seed)
    y = np.zeros(W, np.float32)
    x = np.arange(W) / W
    for k in range(1, rough + 1):
        y += np.sin(2 * np.pi * (x * k * r.uniform(.6, 1.4) + r.random())) / k ** 1.25
    return (base - height * (y - y.min()) / (np.ptp(y) + 1e-6)) * H


def over(img, mask, color):
    m = np.clip(mask, 0, 1)[..., None]
    return img * (1 - m) + (color if isinstance(color, np.ndarray) and color.ndim == 3 else rgb(color)) * m


def edge(d, soft=1.2):
    return np.clip(d / soft + .5, 0, 1)


def glow(img, x, y, r, color, k=1.0):
    d = np.hypot(X - x * W, Y - y * H) / (r * H)
    return over(img, np.exp(-d * d * 2) * k, color)


def disc(img, x, y, r, color):
    return over(img, edge(r * H - np.hypot(X - x * W, Y - y * H)), color)


def hills(sky, layers, seed, sun=None):
    img = ramp(V * 1.35, *sky)
    if sun:
        img = glow(img, sun[0], sun[1], sun[2] * 4, sun[3], .7)
        img = disc(img, *sun)
    for i, (base, h, color) in enumerate(layers):
        img = over(img, edge(Y - ridge(seed + i, base, h)[None, :]), color)
    return img


def waves(a, b, colors, seed):
    img = ramp((U + V) / 2, a, b)
    r = np.random.default_rng(seed)
    for i, c in enumerate(colors):
        p = r.random(3) * 6.28
        y = (.38 + .15 * i + .07 * np.sin(U[0] * 5 + p[0]) + .05 * np.sin(U[0] * 9 + p[1])) * H
        img = over(img, edge(Y - y[None, :]) * .62, c)
    return img


def mesh(seed, *colors):
    img = np.ones((H, W, 3), np.float32) * rgb(colors[0])
    r = np.random.default_rng(seed)
    for c in colors[1:] * 2:
        img = glow(img, r.random(), r.random(), r.uniform(.45, .85), c, .85)
    return img


def draw(img, paint, blur=0):
    big = Image.new('RGBA', (W, H), (0, 0, 0, 0))
    paint(ImageDraw.Draw(big))
    if blur:
        big = big.filter(ImageFilter.GaussianBlur(blur))
    a = np.asarray(big, np.float32)
    return over(img, a[..., 3] / 255, a[..., :3])


def city(sky, far, near, light, seed):
    img = ramp(V * 1.2, *sky)
    r = np.random.default_rng(seed)

    def row(color, base, lo, hi, lit):
        def paint(d):
            x = -20
            while x < W:
                w, h = int(r.integers(60, 150)), int(r.integers(lo, hi))
                d.rectangle([x, base - h, x + w, H], fill=color)
                if lit:
                    for wy in range(base - h + 18, H, 34):
                        for wx in range(x + 12, x + w - 16, 26):
                            if r.random() < .33:
                                d.rectangle([wx, wy, wx + 9, wy + 14], fill=light)
                x += w + int(r.integers(0, 14))
        return paint
    img = draw(img, row(far, 1000, 240, 620, False), 1)
    return draw(img, row(near, 1080, 160, 520, True))


def triangles(seed, *stops):
    r = np.random.default_rng(seed)
    n, m = 14, 8
    px = np.linspace(-.08, 1.08, n + 1)[None, :] + r.uniform(-.028, .028, (m + 1, n + 1))
    py = np.linspace(-.1, 1.1, m + 1)[:, None] + r.uniform(-.045, .045, (m + 1, n + 1))
    img = Image.new('RGB', (W, H))
    d = ImageDraw.Draw(img)
    for j in range(m):
        for i in range(n):
            q = [(px[a, b] * W, py[a, b] * H) for a, b in ((j, i), (j, i + 1), (j + 1, i + 1), (j + 1, i))]
            for tri in ((q[0], q[1], q[2]), (q[0], q[2], q[3])):
                t = (sum(p[0] for p in tri) / 3 / W + sum(p[1] for p in tri) / 3 / H) / 2 + r.uniform(-.07, .07)
                d.polygon(tri, fill=tuple(int(c) for c in ramp(np.array([[t]], np.float32), *stops)[0, 0]))
    return np.asarray(img, np.float32)


def dots(bg, fg, seed):
    img = ramp((U * .6 + V * .4), *bg)
    n = noise(seed, 7)
    step = 40
    cx, cy = (X // step + .5) * step, (Y // step + .5) * step
    s = (n[np.clip(cy, 0, H - 1).astype(int), np.clip(cx, 0, W - 1).astype(int)] - .2) / .6
    return over(img, edge(2 + s * 12 - np.hypot(X - cx, Y - cy)) * .55, fg)


def contour(bg, line, seed):
    img = ramp(V, *bg)
    n = noise(seed, 6) * 22
    g = np.hypot(*np.gradient(n)) + 1e-4
    return over(img, np.clip(1.4 - np.abs(n - np.round(n)) / g, 0, 1) * .6, line)


def network(bg, line, seed):
    img = ramp((U + V) / 2, *bg)
    r = np.random.default_rng(seed)
    p = r.random((70, 2)) * [W * 1.1, H * 1.1] - [W * .05, H * .05]

    def paint(d):
        for i in range(len(p)):
            for j in range(i):
                q = np.hypot(*(p[i] - p[j]))
                if q < 260:
                    d.line([*p[i], *p[j]], fill=(*line, int(150 * (1 - q / 260))), width=2)
        for x, y in p:
            s = r.integers(4, 10)
            d.ellipse([x - s, y - s, x + s, y + s], fill=(*line, 230))
    return draw(img, paint)


def leaves(bg, colors, seed):
    img = ramp(V, *bg)
    r = np.random.default_rng(seed)

    def paint(d):
        for k in range(46):
            side = k % 2
            x, y = (r.uniform(-.05, .24) if side else r.uniform(.76, 1.05)) * W, r.random() * H * 1.1
            a, l = r.uniform(-1.1, 1.1) + (0 if side else np.pi), r.uniform(150, 330)
            t = np.linspace(0, 1, 24)
            wd = np.sin(np.pi * t) * l * .17
            up = [(x + np.cos(a) * l * q - np.sin(a) * w, y + np.sin(a) * l * q + np.cos(a) * w) for q, w in zip(t, wd)]
            dn = [(x + np.cos(a) * l * q + np.sin(a) * w, y + np.sin(a) * l * q - np.cos(a) * w) for q, w in zip(t, wd)]
            c = tuple(int(v) for v in rgb(colors[k % len(colors)]))
            d.polygon(up + dn[::-1], fill=(*c, 235))
            d.line([up[0], up[-1]], fill=(255, 255, 255, 70), width=3)
    return draw(img, paint)


def confetti(bg, colors, seed):
    img = ramp(V, *bg)
    r = np.random.default_rng(seed)

    def paint(d):
        for k in range(260):
            x, y = r.random() * W, r.random() ** 1.6 * H
            c = tuple(int(v) for v in rgb(colors[k % len(colors)]))
            s, a = r.uniform(8, 20), r.random() * 6.28
            if k % 3 == 0:
                d.ellipse([x - s / 2, y - s / 2, x + s / 2, y + s / 2], fill=(*c, 255))
            else:
                dx, dy = np.cos(a) * s, np.sin(a) * s
                d.polygon([(x - dx - dy * .4, y - dy + dx * .4), (x + dx - dy * .4, y + dy + dx * .4), (x + dx + dy * .4, y + dy - dx * .4), (x - dx + dy * .4, y - dy - dx * .4)], fill=(*c, 255))
    return draw(img, paint)


PICTURES = {
    'mountains-morning': lambda: hills(('#8ec5e8', '#cfe6f2', '#fdeedd'), [(.72, .34, '#9db9cf'), (.8, .3, '#6f94b3'), (.92, .28, '#44698b'), (1.04, .22, '#24435f')], 3, (.68, .3, .055, '#fff6df')),
    'mountains-sunset': lambda: hills(('#3b2a5c', '#b4476b', '#f59b62', '#fcd9a0'), [(.74, .32, '#8c4a72'), (.84, .28, '#5f3563'), (.94, .24, '#3c244c'), (1.05, .2, '#211533')], 11, (.35, .52, .07, '#ffe9b8')),
    'hills-green': lambda: hills(('#9ed8f0', '#e3f5f7', '#f7fbe9'), [(.7, .2, '#a9cf9a'), (.8, .22, '#7bb274'), (.92, .22, '#4d9158'), (1.04, .18, '#2c6b41')], 23, (.8, .2, .05, '#fffbe6')),
    'dunes': lambda: hills(('#f3c892', '#fbe3c0', '#fff3df'), [(.72, .2, '#e9b277'), (.84, .24, '#d8935a'), (.96, .22, '#bb7140'), (1.06, .16, '#94522b')], 31, (.22, .26, .06, '#fff8e8')),
    'night-peaks': lambda: hills(('#0b1433', '#1c2c5e', '#4a5d9a'), [(.74, .34, '#33457d'), (.86, .3, '#202e5b'), (1.0, .26, '#111a3a')], 45, (.75, .22, .04, '#f4f1dc')),
    'waves-blue': lambda: waves('#dff1fb', '#a9d6f2', ['#7cc0ea', '#4a9fd8', '#2478b8', '#0f5490'], 5),
    'waves-teal': lambda: waves('#e2f7f2', '#aee5d8', ['#79d0bf', '#3fb09d', '#1b8778', '#0b5c54'], 9),
    'waves-violet': lambda: waves('#f3e9fb', '#d9c1f0', ['#bb97e0', '#9267c6', '#6b41a3', '#46267a'], 14),
    'mesh-dawn': lambda: mesh(2, '#fde4cf', '#ffb5a7', '#fcd5ce', '#a2d2ff', '#ffc8dd'),
    'mesh-ocean': lambda: mesh(6, '#0b3c5d', '#328cc1', '#1d8f8a', '#0a2540', '#5fc3e4'),
    'mesh-berry': lambda: mesh(8, '#4a154b', '#a4245e', '#e2725b', '#6b2fa0', '#2b1055'),
    'mesh-mint': lambda: mesh(12, '#d8f3dc', '#95d5b2', '#b7e4c7', '#e9f5db', '#74c69d'),
    'city-day': lambda: city(('#bfe0f3', '#e9f4f8', '#fdf3e3'), '#b2c9d8', '#5b7f99', '#dcecf5', 4),
    'city-night': lambda: city(('#0d1730', '#233766', '#6b5b8f'), '#26375f', '#0f1a35', '#ffd98a', 7),
    'triangles-blue': lambda: triangles(3, '#0b2e59', '#1766ad', '#4aa3df', '#bfe3f7'),
    'triangles-warm': lambda: triangles(5, '#7a1f3d', '#c8443c', '#f08a4b', '#fbd68a'),
    'dots-slate': lambda: dots(('#25303d', '#41566c'), '#a9c4dc', 3),
    'dots-light': lambda: dots(('#f6f8fb', '#dfe8f3'), '#5b8cc0', 8),
    'contours-green': lambda: contour(('#12433a', '#1f6a57'), '#a8dcc5', 4),
    'contours-paper': lambda: contour(('#fbf6ec', '#f1e6d2'), '#b08d57', 9),
    'network-blue': lambda: network(('#0a1f3c', '#15508a'), (150, 208, 255), 5),
    'network-light': lambda: network(('#ffffff', '#dcebf8'), (60, 120, 180), 11),
    'leaves': lambda: leaves(('#f4f9ef', '#e3f0da'), ['#5f9e63', '#87b879', '#3d7a4d', '#a9cd94'], 6),
    'confetti': lambda: confetti(('#173a6b', '#2660a8'), ['#ffd166', '#ef6f6c', '#7bdcb5', '#f8f9fa', '#b39ddb'], 10),
}

if __name__ == '__main__':
    out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), '..', 'public', 'stock')
    os.makedirs(out, exist_ok=True)
    for name, make in PICTURES.items():
        a = make()
        a = a + np.random.default_rng(1).normal(0, 1.1, (H, W, 1))  # a little grain: no bands in the gradients
        im = Image.fromarray(np.clip(a, 0, 255).astype(np.uint8))
        im.save(os.path.join(out, name + '.webp'), quality=80, method=6)
        im.resize((320, 180), Image.LANCZOS).save(os.path.join(out, name + '-s.webp'), quality=78, method=6)
