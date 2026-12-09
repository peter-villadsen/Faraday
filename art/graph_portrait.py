"""Michael Faraday's portrait drawn as a graph: nodes where the engraving is dark, edges to near neighbours.

Usage, from the repository root (needs numpy, scipy and Pillow; fonts from C:/Windows/Fonts):
    python art/graph_portrait.py src/Faraday.App/Resources/Images/faraday_portrait.png art

The engraving is public domain (after a photograph by Dixon & Son, Project Gutenberg eText 13103). The seed is
fixed, so the same images come out every run.
"""
import sys
import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont
from scipy.spatial import cKDTree, Delaunay

src, out_dir = sys.argv[1], sys.argv[2]
rng = np.random.default_rng(1791)          # Faraday's birth year: the same picture every run

NAVY = (15, 27, 45)
EDGE = (141, 184, 240)                      # the app's light blue
NODE_COLOURS = [(247, 151, 103), (201, 144, 192), (229, 83, 75), (255, 196, 84), (76, 142, 218)]  # Person, Org, Location, Event, Object

gray = np.asarray(Image.open(src).convert("L").filter(ImageFilter.GaussianBlur(1.2)), dtype=np.float32) / 255.0
h, w = gray.shape
darkness = np.clip(1.0 - gray, 0, 1) ** 1.6
darkness[gray > 0.93] = 0                    # the white paper stays empty

def sample(n):
    p = darkness.ravel() / darkness.sum()
    idx = rng.choice(darkness.size, size=n, replace=False, p=p)
    ys, xs = np.divmod(idx, w)
    pts = np.column_stack([xs, ys]).astype(np.float64) + rng.random((n, 2))
    return pts, darkness.ravel()[idx]

def render(pts, weight, scale, size, offset, edge_alpha, k, ss=3):
    W, H = size[0] * ss, size[1] * ss
    img = Image.new("RGB", (W, H), NAVY)
    layer = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    P = (pts * scale + offset) * ss

    # Edges: Delaunay gives a clean planar mesh; keep only short ones so the features stay sharp.
    tri = Delaunay(pts)
    edges = set()
    for a, b, c in tri.simplices:
        for u, v in ((a, b), (b, c), (a, c)):
            edges.add((min(u, v), max(u, v)))
    tree = cKDTree(pts)
    dists, _ = tree.query(pts, k=k + 1)
    local = dists[:, -1]
    for u, v in edges:
        length = np.linalg.norm(pts[u] - pts[v])
        if length > 1.6 * min(local[u], local[v]):
            continue
        strength = (weight[u] + weight[v]) / 2
        alpha = int(edge_alpha * (0.35 + 0.65 * strength))
        d.line([tuple(P[u]), tuple(P[v])], fill=EDGE + (alpha,), width=max(1, int(0.9 * ss)))

    # Nodes: brighter and larger where the engraving is darkest; a few in the app's entity colours.
    for i, (x, y) in enumerate(P):
        r = (0.7 + 2.2 * weight[i]) * ss * scale / 3.2
        if rng.random() < 0.06 and weight[i] > 0.35:
            col = NODE_COLOURS[rng.integers(len(NODE_COLOURS))] + (255,)
            r *= 1.9
        else:
            col = (235, 242, 255, int(150 + 105 * weight[i]))
        d.ellipse([x - r, y - r, x + r, y + r], fill=col)

    img = Image.alpha_composite(img.convert("RGBA"), layer)
    return img.resize(size, Image.LANCZOS)

# 1. The portrait as a graph, square for avatars and slides.
pts, weight = sample(5200)
scale = 1400 / h
square = render(pts, weight, scale, (1500, 1500), np.array([(1500 - w * scale) / 2, 50]), 150, 6)
square.convert("RGB").save(f"{out_dir}/faraday-graph-portrait.png")

# 2. A poster: the same graph portrait with the name and tagline.
poster_w, poster_h = 1200, 1800
p_scale = 1180 / h
poster = render(pts, weight, p_scale, (poster_w, poster_h), np.array([(poster_w - w * p_scale) / 2, 90]), 150, 6)
d = ImageDraw.Draw(poster)
fonts = "C:/Windows/Fonts/"
title = ImageFont.truetype(fonts + "OpenSans-SemiBold.ttf", 120)
tag = ImageFont.truetype(fonts + "OpenSans-Regular.ttf", 46)
small = ImageFont.truetype(fonts + "OpenSans-Italic.ttf", 26)
def centred(text, font, y, fill):
    x0, _, x1, _ = d.textbbox((0, 0), text, font=font)
    d.text(((poster_w - (x1 - x0)) / 2, y), text, font=font, fill=fill)
centred("Faraday", title, 1330, (255, 255, 255))
centred("Your memory, as a graph", tag, 1490, EDGE)
centred("Michael Faraday (1791–1867), drawn as a graph from an engraving after Dixon & Son", small, 1690, (154, 167, 186))
poster.convert("RGB").save(f"{out_dir}/faraday-poster.png")

# 3. A wide banner for the README / GitHub social preview (1280 x 640).
bw, bh = 1280, 640
b_scale = 600 / h
banner = render(pts, weight, b_scale, (bw, bh), np.array([70, 20]), 160, 6)
d = ImageDraw.Draw(banner)
d.text((560, 200), "Faraday", font=ImageFont.truetype(fonts + "OpenSans-SemiBold.ttf", 110), fill=(255, 255, 255))
d.text((566, 350), "Your memory, as a graph", font=ImageFont.truetype(fonts + "OpenSans-Regular.ttf", 40), fill=EDGE)
d.text((566, 410), "Neo4j Agent Memory  ·  relate  ·  .NET MAUI", font=ImageFont.truetype(fonts + "OpenSans-Regular.ttf", 26), fill=(154, 167, 186))
banner.convert("RGB").save(f"{out_dir}/faraday-banner.png")
print("ok", len(pts), "nodes")
