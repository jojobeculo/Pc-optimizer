#!/usr/bin/env python3
"""
FrameCore brand generator (2.3.1). One geometry, every output:

  the mark      three rounded frames — CPU orange, GPU blue, RAM purple — woven over/under (Borromean, each frame passes over
                one and under the other) around a glowing core; frames turned 120° apart like a turbine.
  outputs       Assets/icon.svg (tile master) · Assets/brand-mark.svg (no tile) · Assets/framecore.png (256 px tile)
                Assets/framecore.ico (16→256, small sizes drawn bolder) · installer/brand-welcome.bmp (164×314)
                installer/brand-header.bmp (150×57) · docs/brand/banner.png · Infrastructure/BrandGeometry.g.cs (same
                pieces for the app, so the splash and the side bar draw exactly the icon).

Needs Python 3 + Pillow and rsvg-convert (librsvg). Run from the repository root: python3 build/brand/make_brand.py
"""
import math, json, os, subprocess, io
from PIL import Image

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
ASSETS = os.path.join(ROOT, 'src', 'FrameCore.UI', 'Assets')
COLORS = [("#FFA24A", "#FF4F1F"), ("#5AB0FF", "#2563F0"), ("#BE96FF", "#7444EE")]   # CPU, GPU, RAM (light → deep)
MARK = dict(half=0.19, radius=0.70, dist=0.14, rot=20.0)                         # fractions of the mark box
INK = "#1C1A17"

# ----------------------------------------------------------------------------------------------- geometry
def rounded_square(cx, cy, half, r, theta, n):
    side = 2 * (half - r); arc = math.pi * r / 2; per = 4 * side + 4 * arc
    corners = [(half - r, half - r), (-(half - r), half - r), (-(half - r), -(half - r)), (half - r, -(half - r))]
    seg = [side / 2, arc, side, arc, side, arc, side, arc, side / 2]
    ct, st = math.cos(theta), math.sin(theta); pts = []
    for i in range(n):
        d = per * i / n; k = 0
        while d > seg[k]: d -= seg[k]; k += 1
        if k == 0: x, y = half, d
        elif k % 2 == 1:
            c = corners[(k - 1) // 2]; a = (k - 1) // 2 * math.pi / 2 + d / r
            x, y = c[0] + r * math.cos(a), c[1] + r * math.sin(a)
        elif k == 2: x, y = half - r - d, half
        elif k == 4: x, y = -half, half - r - d
        elif k == 6: x, y = -(half - r) + d, -half
        else: x, y = half, -(half - r) + d
        pts.append((cx + x * ct - y * st, cy + x * st + y * ct))
    return pts

def frames(n=480):
    out = []
    for i in range(3):
        a = math.radians(-90 + i * 120)
        cx, cy = 0.5 + MARK['dist'] * math.cos(a), 0.5 + MARK['dist'] * math.sin(a)
        th = MARK['rot'] + i * 120
        out.append(dict(cx=cx, cy=cy, half=MARK['half'], r=MARK['half'] * MARK['radius'], theta=th,
                        pts=rounded_square(cx, cy, MARK['half'], MARK['half'] * MARK['radius'], math.radians(th), n)))
    return out

def at(loop, t):
    n = len(loop); t %= n; i = int(t); f = t - i; a = loop[i]; b = loop[(i + 1) % n]
    return (a[0] + (b[0] - a[0]) * f, a[1] + (b[1] - a[1]) * f)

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

def pieces(size_stroke, gap):
    """Visible pieces of each frame: the frame passing under another is interrupted there."""
    F = frames(); loops = [f['pts'] for f in F]; n = len(loops[0])
    cr = crossings(loops); over = weave(cr)
    gaps = {i: [] for i in range(3)}
    for k, c in enumerate(cr):
        top = over[k]; bot = c[2] if c[0] == top else c[0]
        tt = c[1] if c[0] == top else c[3]; tb = c[3] if c[0] == top else c[1]
        T, B = loops[top], loops[bot]; lim = size_stroke / 2 + gap
        def dist(pt):
            i0 = int(tt); return min(math.dist(pt, T[(i0 + j) % n]) for j in range(-80, 81))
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
            pts = [at(loops[i], s)]; j = math.floor(s) + 1
            while j < e: pts.append(at(loops[i], j)); j += 1
            pts.append(at(loops[i], e)); ps.append(pts)
        out.append(ps)
    return F, out

# ----------------------------------------------------------------------------------------------- SVG
def path_d(pts, s, ox=0, oy=0, closed=False):
    d = 'M' + ' L'.join(f'{ox + x * s:.2f},{oy + y * s:.2f}' for x, y in pts)
    return d + (' Z' if closed else '')

def grad_ends(f):
    ang = math.radians(f['theta'] + 90); L = f['half'] * 1.3
    return (f['cx'] - math.cos(ang) * L, f['cy'] - math.sin(ang) * L, f['cx'] + math.cos(ang) * L, f['cy'] + math.sin(ang) * L)

def mark_svg(s, ox=0, oy=0, stroke=0.072, gap=0.022, glow=True, core=True, uid='m'):
    """The mark alone, drawn in an s×s box at (ox, oy)."""
    F, P = pieces(stroke, gap); o = ['<defs>']
    for i, f in enumerate(F):
        x1, y1, x2, y2 = grad_ends(f)
        o.append(f'<linearGradient id="{uid}g{i}" gradientUnits="userSpaceOnUse" x1="{ox+x1*s:.1f}" y1="{oy+y1*s:.1f}" x2="{ox+x2*s:.1f}" y2="{oy+y2*s:.1f}"><stop offset="0" stop-color="{COLORS[i][0]}"/><stop offset="1" stop-color="{COLORS[i][1]}"/></linearGradient>')
    o.append(f'<filter id="{uid}blur" x="-50%" y="-50%" width="200%" height="200%"><feGaussianBlur stdDeviation="{s*0.03:.1f}"/></filter>')
    o.append(f'<radialGradient id="{uid}core"><stop offset="0" stop-color="#FFFFFF"/><stop offset="0.35" stop-color="#FFF1D6"/><stop offset="0.7" stop-color="#FFB35A" stop-opacity="0.5"/><stop offset="1" stop-color="#FF6B2C" stop-opacity="0"/></radialGradient>')
    o.append('</defs>')
    if glow:
        for i, f in enumerate(F):
            o.append(f'<path d="{path_d(f["pts"], s, ox, oy, True)}" fill="none" stroke="url(#{uid}g{i})" stroke-width="{s*stroke*1.5:.1f}" opacity="0.4" filter="url(#{uid}blur)" transform="translate(0,{s*0.02:.1f})"/>')
    if core:
        o.append(f'<circle cx="{ox+s/2:.1f}" cy="{oy+s/2:.1f}" r="{s*0.11:.1f}" fill="url(#{uid}core)"/>')
    for i in range(3):
        for pc in P[i]:
            o.append(f'<path d="{path_d(pc, s, ox, oy)}" fill="none" stroke="url(#{uid}g{i})" stroke-width="{s*stroke:.1f}" stroke-linejoin="round"/>')
    return '\n'.join(o)

BLOBS = [(0.20, 0.16, 0.20, "#FF8A3D", 0.36), (0.88, 0.40, 0.19, "#4D94FF", 0.32), (0.34, 0.94, 0.22, "#A57BFF", 0.32), (0.92, 0.94, 0.13, "#12A89A", 0.2)]

def blobs(w, h, uid, items=BLOBS, scale=None, blur=0.085):
    sc = scale or min(w, h)
    # Filter region = the whole canvas (a box around each circle would clip the blur into visible rectangles).
    o = [f'<defs><filter id="{uid}soft" filterUnits="userSpaceOnUse" x="{-w}" y="{-h}" width="{3*w}" height="{3*h}"><feGaussianBlur stdDeviation="{sc*blur:.1f}"/></filter></defs>']
    for x, y, r, col, op in items:
        o.append(f'<circle cx="{x*w:.0f}" cy="{y*h:.0f}" r="{r*sc:.0f}" fill="{col}" opacity="{op}" filter="url(#{uid}soft)"/>')
    return '\n'.join(o)

def tile_svg(size=512, small=False):
    s = size; m = s * 0.03; rx = s * 0.23
    o = [f'<svg xmlns="http://www.w3.org/2000/svg" width="{s}" height="{s}" viewBox="0 0 {s} {s}">',
         f'<defs><clipPath id="tile"><rect x="{m}" y="{m}" width="{s-2*m}" height="{s-2*m}" rx="{rx}"/></clipPath></defs>',
         f'<g clip-path="url(#tile)"><rect width="{s}" height="{s}" fill="#FFFFFF"/>']
    if not small: o.append(blobs(s, s, 't'))
    o.append('</g>')
    o.append(f'<rect x="{m+0.5}" y="{m+0.5}" width="{s-2*m-1}" height="{s-2*m-1}" rx="{rx}" fill="none" stroke="#3A2A1A" stroke-opacity="{0.14 if small else 0.07}" stroke-width="{max(1, s/256):.1f}"/>')
    if small:
        o.append(mark_svg(s * 1.08, -s * 0.04, -s * 0.03, stroke=0.1, gap=0.034, glow=False, core=False))
    else:
        o.append(mark_svg(s, 0, 0))
    o.append('</svg>')
    return '\n'.join(o)

def rsvg(svg_text, w, h=None):
    args = ['rsvg-convert', '-w', str(w)] + (['-h', str(h)] if h else [])
    return Image.open(io.BytesIO(subprocess.run(args, input=svg_text.encode(), capture_output=True, check=True).stdout)).convert('RGBA')

def wordmark(x, y, size, fill=INK, anchor='start'):
    return (f'<text x="{x}" y="{y}" font-family="Inter" font-weight="700" font-size="{size}" letter-spacing="{-size*0.02:.2f}" '
            f'fill="{fill}" text-anchor="{anchor}">FrameCore</text>')

# ----------------------------------------------------------------------------------------------- outputs
def main():
    os.makedirs(os.path.join(ROOT, 'docs', 'brand'), exist_ok=True)
    open(os.path.join(ASSETS, 'icon.svg'), 'w').write(tile_svg(512))
    open(os.path.join(ASSETS, 'brand-mark.svg'), 'w').write(
        f'<svg xmlns="http://www.w3.org/2000/svg" width="512" height="512" viewBox="0 0 512 512">\n{mark_svg(512)}\n</svg>')
    rsvg(tile_svg(512), 256).save(os.path.join(ASSETS, 'framecore.png'))
    # Windows icon: bold drawing up to 24 px, full drawing above.
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    imgs = [rsvg(tile_svg(512, small=s <= 24), s) for s in sizes]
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
    F, P = pieces(0.072, 0.022)
    cs = ['// <auto-generated> by build/brand/make_brand.py — do not edit by hand. </auto-generated>',
          'namespace FrameCore.UI.Infrastructure;', '',
          '/// <summary>The FrameCore mark in a 100×100 box: three woven frames (CPU, GPU, RAM).</summary>',
          'public static class BrandGeometry', '{',
          '    public const double Stroke = 7.2;',
          '    public static readonly (string Light, string Deep)[] Colors = [' + ', '.join(f'("{a}", "{b}")' for a, b in COLORS) + '];',
          '    /// <summary>Gradient start/end of each frame (same box).</summary>',
          '    public static readonly (double X1, double Y1, double X2, double Y2)[] Gradients = [' + ', '.join('({:.2f}, {:.2f}, {:.2f}, {:.2f})'.format(*(v * 100 for v in grad_ends(f))) for f in F) + '];',
          '    /// <summary>Centre of each frame (it turns and flies around this point in the splash).</summary>',
          '    public static readonly (double X, double Y)[] Centers = [' + ', '.join(f'({f["cx"]*100:.2f}, {f["cy"]*100:.2f})' for f in F) + '];',
          '    /// <summary>Visible pieces (path markup): the frame passing under another is interrupted there.</summary>',
          '    public static readonly string[] Pieces = [']
    for i in range(3):
        cs.append('        "' + ' '.join(path_d([(x, y) for x, y in pc[::2] + [pc[-1]]], 100) for pc in P[i]) + '",')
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
