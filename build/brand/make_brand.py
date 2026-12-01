#!/usr/bin/env python3
"""
FrameCore brand generator (2.3.1, airy revision). One geometry, every output:

  the mark      three soft frames (squircles: no straight line, no corner) — CPU orange, GPU blue, RAM purple — woven
                over/under (Borromean, each frame passes over one and under the other), turned 120° apart like a turbine.
                Each frame is a ribbon that swells and thins along its length, so the mark reads light and in motion.
  outputs       Assets/icon.svg + Assets/framecore.png + Assets/framecore.ico (the mark alone on a transparent ground;
                small sizes drawn bolder) · Assets/brand-mark.svg (with its soft glow) · installer/brand-welcome.bmp
                (164×314) · installer/brand-header.bmp (150×57) · docs/brand/banner.png · Infrastructure/BrandGeometry.g.cs
                (same ribbons for the app, so the splash and the side bar draw exactly the icon).

Needs Python 3 + Pillow and rsvg-convert (librsvg). Run from the repository root: python3 build/brand/make_brand.py
"""
import math, json, os, subprocess, io
from PIL import Image

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
ASSETS = os.path.join(ROOT, 'src', 'FrameCore.UI', 'Assets')
COLORS = [("#FFB15C", "#FF4F1F"), ("#6BBBFF", "#2563F0"), ("#C9A6FF", "#7444EE")]   # CPU, GPU, RAM (light → deep)
MARK = dict(half=0.205, n=3.4, dist=0.16, rot=20.0)                                # fractions of the mark box
# Ribbon width (fraction of the box): thinnest → widest, one swell per frame; gap = air around a crossing frame.
AIRY = dict(wmin=0.016, wmax=0.058, gap=0.016)      # large sizes, app, splash, documents
MEDIUM = dict(wmin=0.034, wmax=0.075, gap=0.020)    # icon 32–48 px
BOLD = dict(wmin=0.050, wmax=0.090, gap=0.024)      # icon 16–24 px
INK = "#1C1A17"
N = 720

# ----------------------------------------------------------------------------------------------- geometry
def squircle(cx, cy, half, n, theta, count=N):
    """Superellipse |x|^n + |y|^n = half^n, resampled at equal arc length (the crossing search walks it by index)."""
    raw = []
    for k in range(4000):
        a = 2 * math.pi * k / 4000; c, s = math.cos(a), math.sin(a)
        raw.append((half * math.copysign(abs(c) ** (2 / n), c), half * math.copysign(abs(s) ** (2 / n), s)))
    acc = [0.0]
    for i in range(1, len(raw) + 1): acc.append(acc[-1] + math.dist(raw[i - 1], raw[i % len(raw)]))
    total = acc[-1]; pts = []; j = 0; ct, st = math.cos(theta), math.sin(theta)
    for i in range(count):
        d = total * i / count
        while acc[j + 1] < d: j += 1
        f = (d - acc[j]) / (acc[j + 1] - acc[j]); a = raw[j]; b = raw[(j + 1) % len(raw)]
        x = a[0] + (b[0] - a[0]) * f; y = a[1] + (b[1] - a[1]) * f
        pts.append((cx + x * ct - y * st, cy + x * st + y * ct))
    return pts

def frames():
    out = []
    for i in range(3):
        a = math.radians(-90 + i * 120)
        cx, cy = 0.5 + MARK['dist'] * math.cos(a), 0.5 + MARK['dist'] * math.sin(a)
        th = MARK['rot'] + i * 120
        out.append(dict(cx=cx, cy=cy, half=MARK['half'], theta=th, pts=squircle(cx, cy, MARK['half'], MARK['n'], math.radians(th))))
    return out

def at(loop, t):
    n = len(loop); t %= n; i = int(t); f = t - i; a = loop[i]; b = loop[(i + 1) % n]
    return (a[0] + (b[0] - a[0]) * f, a[1] + (b[1] - a[1]) * f)

def width(w, t):
    """Ribbon width at position t (in points along the frame): one swell, on the outer side of the mark."""
    k = 0.5 + 0.5 * math.cos(2 * math.pi * ((t / N - 0.5) % 1.0))
    return w['wmin'] + (w['wmax'] - w['wmin']) * k

def crossings(loops):
    out = []
    for a in range(3):
        for b in range(a + 1, 3):
            A, B = loops[a], loops[b]
            for i in range(len(A)):
                p1, p2 = A[i], A[(i + 1) % len(A)]
                for j in range(len(B)):
                    p3, p4 = B[j], B[(j + 1) % len(B)]
                    d = (p2[0]-p1[0])*(p4[1]-p3[1]) - (p2[1]-p1[1])*(p4[0]-p3[0])
                    if abs(d) < 1e-15: continue
                    t = ((p3[0]-p1[0])*(p4[1]-p3[1]) - (p3[1]-p1[1])*(p4[0]-p3[0])) / d
                    u = ((p3[0]-p1[0])*(p2[1]-p1[1]) - (p3[1]-p1[1])*(p2[0]-p1[0])) / d
                    if 0 <= t < 1 and 0 <= u < 1: out.append((a, i + t, b, j + u))
    return out

def weave(cr):
    """Alternating over/under along every frame (always solvable for a planar drawing)."""
    on = {L: sorted([(c[1] if c[0] == L else c[3], k) for k, c in enumerate(cr) if L in (c[0], c[2])]) for L in range(3)}
    over = [None] * len(cr); over[0] = cr[0][0]; changed = True
    while changed:
        changed = False
        for L, seq in on.items():
            for i in range(len(seq)):
                for k1, k2 in ((seq[i][1], seq[(i + 1) % len(seq)][1]), (seq[(i + 1) % len(seq)][1], seq[i][1])):
                    if over[k1] is not None and over[k2] is None:
                        c = cr[k2]; other = c[2] if c[0] == L else c[0]
                        over[k2] = L if over[k1] != L else other
                        changed = True
    # every frame must alternate over / under along its length
    for L, seq in on.items():
        for i in range(len(seq)):
            assert (over[seq[i][1]] == L) != (over[seq[(i + 1) % len(seq)][1]] == L), 'weave is not alternating'
    return over

_CACHE = {}
def pieces(w):
    """Visible stretches of each frame (as positions along it): the frame passing under another is interrupted there,
    with `gap` of air on each side of the frame above (whose local width is known)."""
    key = tuple(sorted(w.items()))
    if key in _CACHE: return _CACHE[key]
    F = frames(); loops = [f['pts'] for f in F]; n = len(loops[0])
    cr = crossings(loops); over = weave(cr)
    gaps = {i: [] for i in range(3)}
    for k, c in enumerate(cr):
        top = over[k]; bot = c[2] if c[0] == top else c[0]
        tt = c[1] if c[0] == top else c[3]; tb = c[3] if c[0] == top else c[1]
        T, B = loops[top], loops[bot]; lim = width(w, tt) / 2 + w['gap']
        def dist(pt):
            i0 = int(tt); return min(math.dist(pt, T[(i0 + j) % n]) for j in range(-120, 121))
        lo = tb
        while dist(at(B, lo)) < lim and tb - lo < n / 4: lo -= 0.25
        hi = tb
        while dist(at(B, hi)) < lim and hi - tb < n / 4: hi += 0.25
        gaps[bot].append((lo, hi))
    out = []
    for i in range(3):
        marks = sorted(((g0 % n), (g0 % n) + (g1 - g0)) for g0, g1 in gaps[i]); ps = []
        for k, (g0, g1) in enumerate(marks):
            s = g1; e = marks[(k + 1) % len(marks)][0] + (n if k + 1 == len(marks) else 0)
            ps.append([s] + list(range(math.floor(s) + 1, math.ceil(e))) + [e])
        out.append(ps)
    _CACHE[key] = (F, out)
    return F, out

def ribbon(loop, ts, w):
    """Closed outline of one visible stretch: the centre line offset by ± half the local width."""
    left, right = [], []
    for t in ts:
        a, b = at(loop, t - 0.5), at(loop, t + 0.5)
        dx, dy = b[0] - a[0], b[1] - a[1]; L = math.hypot(dx, dy); nx, ny = -dy / L, dx / L
        h = width(w, t) / 2; x, y = at(loop, t)
        left.append((x + nx * h, y + ny * h)); right.append((x - nx * h, y - ny * h))
    return left + right[::-1]

# ----------------------------------------------------------------------------------------------- SVG
def path_d(pts, s, ox=0, oy=0, closed=False):
    d = 'M' + ' L'.join(f'{ox + x * s:.2f},{oy + y * s:.2f}' for x, y in pts)
    return d + (' Z' if closed else '')

def grad_ends(f):
    ang = math.radians(f['theta'] + 90); L = f['half'] * 1.3
    return (f['cx'] - math.cos(ang) * L, f['cy'] - math.sin(ang) * L, f['cx'] + math.cos(ang) * L, f['cy'] + math.sin(ang) * L)

def mark_svg(s, ox=0, oy=0, w=AIRY, glow=True, core=True, uid='m'):
    """The mark alone, drawn in an s×s box at (ox, oy)."""
    F, P = pieces(w); o = ['<defs>']
    for i, f in enumerate(F):
        x1, y1, x2, y2 = grad_ends(f)
        o.append(f'<linearGradient id="{uid}g{i}" gradientUnits="userSpaceOnUse" x1="{ox+x1*s:.1f}" y1="{oy+y1*s:.1f}" x2="{ox+x2*s:.1f}" y2="{oy+y2*s:.1f}"><stop offset="0" stop-color="{COLORS[i][0]}"/><stop offset="1" stop-color="{COLORS[i][1]}"/></linearGradient>')
    o.append(f'<filter id="{uid}blur" x="-50%" y="-50%" width="200%" height="200%"><feGaussianBlur stdDeviation="{s*0.035:.1f}"/></filter>')
    o.append(f'<radialGradient id="{uid}core"><stop offset="0" stop-color="#FFFFFF"/><stop offset="0.4" stop-color="#FFF4E3" stop-opacity="0.8"/><stop offset="1" stop-color="#FFD2A6" stop-opacity="0"/></radialGradient>')
    o.append('</defs>')
    if glow:
        for i, f in enumerate(F):
            o.append(f'<path d="{path_d(f["pts"][::3], s, ox, oy, True)}" fill="none" stroke="url(#{uid}g{i})" stroke-width="{s*w["wmax"]*1.2:.1f}" opacity="0.28" filter="url(#{uid}blur)" transform="translate(0,{s*0.025:.1f})"/>')
    if core:
        o.append(f'<circle cx="{ox+s/2:.1f}" cy="{oy+s/2:.1f}" r="{s*0.1:.1f}" fill="url(#{uid}core)"/>')
    for i in range(3):
        for ts in P[i]:
            o.append(f'<path d="{path_d(ribbon(F[i]["pts"], ts, w), s, ox, oy, True)}" fill="url(#{uid}g{i})"/>')
    return '\n'.join(o)

def bounds(w=AIRY):
    F, P = pieces(w); xs, ys = [], []
    for i in range(3):
        for ts in P[i]:
            for x, y in ribbon(F[i]['pts'], ts, w): xs.append(x); ys.append(y)
    return min(xs), min(ys), max(xs), max(ys)

BLOBS = [(0.20, 0.16, 0.20, "#FF8A3D", 0.36), (0.88, 0.40, 0.19, "#4D94FF", 0.32), (0.34, 0.94, 0.22, "#A57BFF", 0.32), (0.92, 0.94, 0.13, "#12A89A", 0.2)]

def blobs(w, h, uid, items=BLOBS, scale=None, blur=0.085):
    sc = scale or min(w, h)
    # Filter region = the whole canvas (a box around each circle would clip the blur into visible rectangles).
    o = [f'<defs><filter id="{uid}soft" filterUnits="userSpaceOnUse" x="{-w}" y="{-h}" width="{3*w}" height="{3*h}"><feGaussianBlur stdDeviation="{sc*blur:.1f}"/></filter></defs>']
    for x, y, r, col, op in items:
        o.append(f'<circle cx="{x*w:.0f}" cy="{y*h:.0f}" r="{r*sc:.0f}" fill="{col}" opacity="{op}" filter="url(#{uid}soft)"/>')
    return '\n'.join(o)

def icon_svg(size=512, w=AIRY, margin=0.02):
    """The mark alone on a transparent ground, filling the icon box (taskbar, desktop, installer, window)."""
    x0, y0, x1, y1 = bounds(w); span = max(x1 - x0, y1 - y0)
    s = size * (1 - 2 * margin) / span
    ox = (size - (x1 - x0) * s) / 2 - x0 * s; oy = (size - (y1 - y0) * s) / 2 - y0 * s
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{size}" height="{size}" viewBox="0 0 {size} {size}">'
            + mark_svg(s, ox, oy, w=w, glow=False, core=False, uid='i') + '</svg>')

def rsvg(svg_text, w, h=None):
    args = ['rsvg-convert', '-w', str(w)] + (['-h', str(h)] if h else [])
    return Image.open(io.BytesIO(subprocess.run(args, input=svg_text.encode(), capture_output=True, check=True).stdout)).convert('RGBA')

def wordmark(x, y, size, fill=INK, anchor='start'):
    return (f'<text x="{x}" y="{y}" font-family="Inter" font-weight="600" font-size="{size}" letter-spacing="{-size*0.015:.2f}" '
            f'fill="{fill}" text-anchor="{anchor}">FrameCore</text>')

# ----------------------------------------------------------------------------------------------- outputs
def main():
    os.makedirs(os.path.join(ROOT, 'docs', 'brand'), exist_ok=True)
    open(os.path.join(ASSETS, 'icon.svg'), 'w').write(icon_svg(512))
    open(os.path.join(ASSETS, 'brand-mark.svg'), 'w').write(
        f'<svg xmlns="http://www.w3.org/2000/svg" width="512" height="512" viewBox="0 0 512 512">\n{mark_svg(512)}\n</svg>')
    rsvg(icon_svg(512), 256).save(os.path.join(ASSETS, 'framecore.png'))
    # Windows icon, transparent: bolder ribbons where pixels are few (taskbar 24–32 px), the airy drawing above.
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    imgs = [rsvg(icon_svg(512, BOLD if s <= 24 else MEDIUM if s <= 48 else AIRY), s) for s in sizes]
    imgs[-1].save(os.path.join(ASSETS, 'framecore.ico'), sizes=[(s, s) for s in sizes], append_images=imgs[:-1])

    # Installer, welcome/finish side image (164×314) and header (150×57): white, colour clouds, the mark.
    W, H = 164, 314
    welcome = (f'<svg xmlns="http://www.w3.org/2000/svg" width="{W*4}" height="{H*4}" viewBox="0 0 {W} {H}"><rect width="{W}" height="{H}" fill="#FFFFFF"/>'
               + blobs(W, H, 'w', [(0.12, 0.14, 0.42, "#FF8A3D", 0.34), (0.98, 0.42, 0.40, "#4D94FF", 0.28), (0.20, 0.90, 0.45, "#A57BFF", 0.28), (0.95, 0.98, 0.28, "#12A89A", 0.2)], scale=W, blur=0.16)
               + mark_svg(120, 22, 70, uid='w') + wordmark(W / 2, 222, 21, anchor='middle')
               + f'<text x="{W/2}" y="244" font-family="Inter" font-weight="500" font-size="9.5" fill="#57514A" text-anchor="middle">Optimisation Windows pour le jeu</text></svg>')
    rsvg(welcome, W * 4, H * 4).resize((W, H), Image.LANCZOS).convert('RGB').save(os.path.join(ROOT, 'installer', 'brand-welcome.bmp'))
    W, H = 150, 57
    header = (f'<svg xmlns="http://www.w3.org/2000/svg" width="{W*4}" height="{H*4}" viewBox="0 0 {W} {H}"><rect width="{W}" height="{H}" fill="#FFFFFF"/>'
              + blobs(W, H, 'h', [(0.85, 0.2, 0.5, "#FF8A3D", 0.22), (1.0, 0.9, 0.5, "#4D94FF", 0.2)], scale=H)
              + mark_svg(50, 96, 3, uid='h') + '</svg>')
    rsvg(header, W * 4, H * 4).resize((W, H), Image.LANCZOS).convert('RGB').save(os.path.join(ROOT, 'installer', 'brand-header.bmp'))

    # Banner (README, docs): the mark, the name, a line of colour clouds.
    W, H = 1600, 480
    banner = (f'<svg xmlns="http://www.w3.org/2000/svg" width="{W}" height="{H}" viewBox="0 0 {W} {H}"><rect width="{W}" height="{H}" fill="#F6F3EE"/>'
              + blobs(W, H, 'b', [(0.10, 0.22, 0.30, "#FF8A3D", 0.34), (0.40, 0.98, 0.28, "#A57BFF", 0.24), (0.94, 0.22, 0.32, "#4D94FF", 0.28), (0.80, 0.98, 0.22, "#12A89A", 0.18)], scale=H, blur=0.16)
              + mark_svg(340, 110, 70, uid='b') + wordmark(500, 262, 112)
              + f'<text x="506" y="322" font-family="Inter" font-weight="500" font-size="34" fill="#57514A">Optimisation Windows 11 pour le jeu, mesurée et réversible.</text></svg>')
    open(os.path.join(ROOT, 'docs', 'brand', 'banner.svg'), 'w').write(banner)
    rsvg(banner, W).convert('RGB').save(os.path.join(ROOT, 'docs', 'brand', 'banner.png'))

    # Geometry for the app (0..100 box): the visible pieces of each frame and its full outline (glow, flight).
    F, P = pieces(AIRY)
    cs = ['// <auto-generated> by build/brand/make_brand.py — do not edit by hand. </auto-generated>',
          'namespace FrameCore.UI.Infrastructure;', '',
          '/// <summary>The FrameCore mark in a 100×100 box: three woven frames (CPU, GPU, RAM).</summary>',
          'public static class BrandGeometry', '{',
          f'    /// <summary>Widest part of a ribbon (glow stroke under the mark).</summary>',
          f'    public const double Stroke = {AIRY["wmax"]*100:.1f};',
          '    public static readonly (string Light, string Deep)[] Colors = [' + ', '.join(f'("{a}", "{b}")' for a, b in COLORS) + '];',
          '    /// <summary>Gradient start/end of each frame (same box).</summary>',
          '    public static readonly (double X1, double Y1, double X2, double Y2)[] Gradients = [' + ', '.join('({:.2f}, {:.2f}, {:.2f}, {:.2f})'.format(*(v * 100 for v in grad_ends(f))) for f in F) + '];',
          '    /// <summary>Centre of each frame (it turns and flies around this point in the splash).</summary>',
          '    public static readonly (double X, double Y)[] Centers = [' + ', '.join(f'({f["cx"]*100:.2f}, {f["cy"]*100:.2f})' for f in F) + '];',
          '    /// <summary>Visible pieces (filled path markup, ribbons): the frame passing under another is interrupted there.</summary>',
          '    public static readonly string[] Pieces = [']
    for i in range(3):
        rib = [ribbon(F[i]['pts'], ts[::3] + [ts[-1]], AIRY) for ts in P[i]]
        cs.append('        "' + ' '.join(path_d(r, 100, closed=True) for r in rib) + '",')
    cs.append('    ];')
    cs.append('    /// <summary>Full outlines (glow under the mark).</summary>')
    cs.append('    public static readonly string[] Outlines = [')
    for f in F:
        cs.append('        "' + path_d(f['pts'][::3], 100, closed=True) + '",')
    cs.append('    ];')
    cs.append('}')
    open(os.path.join(ROOT, 'src', 'FrameCore.UI', 'Infrastructure', 'BrandGeometry.g.cs'), 'w').write('\n'.join(cs) + '\n')
    print('brand assets written')

if __name__ == '__main__':
    main()
