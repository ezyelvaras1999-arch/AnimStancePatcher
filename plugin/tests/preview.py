"""Rebuilds a picture of the panel from the vertices the real render.cpp sent to the (fake) device.
Text is drawn with a stand-in font, so widths differ slightly from Segoe UI in the game."""
import sys, glob
from PIL import Image, ImageDraw, ImageFont
FONT = next(iter(glob.glob('/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf') + glob.glob('/usr/share/fonts/**/*.ttf', recursive=True)), None)
def render(path, out):
    lines = open(path).read().split('\n')
    W, H = map(int, lines[0].split())
    verts = [tuple(map(float, l.split()[:4])) + (int(l.split()[4]),) for l in lines[1:] if l.strip()]
    base = Image.new('RGBA', (W, H), (52, 58, 48, 255))                       # stand-in for the game scene
    d0 = ImageDraw.Draw(base)
    for y in range(0, H, 40): d0.line([(0, y), (W, y)], fill=(60, 66, 56, 255))
    fonts = {}
    def font(px):
        px = max(6, int(round(px)))
        if px not in fonts: fonts[px] = ImageFont.truetype(FONT, px)
        return fonts[px]
    i = 0; stats = {'rects': 0, 'glyphs': 0, 'tris': 0}
    while i + 6 <= len(verts):
        g = verts[i:i + 6]
        pts = {(round(v[0], 2), round(v[1], 2)) for v in g}
        xs = sorted({p[0] for p in pts}); ys = sorted({p[1] for p in pts})
        col = g[0][4]; a, r, gg, b = (col >> 24) & 255, (col >> 16) & 255, (col >> 8) & 255, col & 255
        layer = Image.new('RGBA', (W, H), (0, 0, 0, 0)); d = ImageDraw.Draw(layer)
        if len(pts) == 4 and len(xs) == 2 and len(ys) == 2:                   # an axis-aligned quad
            u0 = min(v[2] for v in g); v0 = min(v[3] for v in g)
            col_i, row_i = round(u0 * 16), round(v0 * 16)
            cell = row_i * 16 + col_i
            x0, x1, y0, y1 = xs[0] + .5, xs[1] + .5, ys[0] + .5, ys[1] + .5
            if abs(g[0][2] - g[1][2]) < 1e-6 and abs(g[0][3] - g[2][3]) < 1e-6:   # constant UV = the solid cell
                d.rectangle([x0, y0, x1 - 1, y1 - 1], fill=(r, gg, b, a)); stats['rects'] += 1
            else:
                k = (y1 - y0) / 32.0
                d.text((x0 + 4 * k, y0 + 2 * k), chr(cell), font=font(24 * k), fill=(r, gg, b, a)); stats['glyphs'] += 1
            i += 6
        else:                                                                 # two triangles (pointer)
            for t in (g[:3], g[3:]):
                c2 = t[0][4]
                d.polygon([(v[0] + .5, v[1] + .5) for v in t], fill=((c2 >> 16) & 255, (c2 >> 8) & 255, c2 & 255, (c2 >> 24) & 255)); stats['tris'] += 1
            i += 6
        base = Image.alpha_composite(base, layer)
    base.convert('RGB').save(out); print(out, stats)
for name in sys.argv[1:]:
    render(f'/tmp/prev_{name}.txt', f'/tmp/prev_{name}.png')
