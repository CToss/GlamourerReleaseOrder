"""Generate the Glamourer Reforged icon: a gold anvil with a dye-drop sparkle on a deep violet tile."""
import math, sys
from PIL import Image, ImageDraw, ImageFilter

S = 2048  # supersample canvas
OUT = 512

def lerp(a, b, t):
    return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(len(a)))

img = Image.new("RGBA", (S, S), (0, 0, 0, 0))

# Background tile: vertical violet gradient, rounded square.
grad = Image.new("RGBA", (S, S))
gd = ImageDraw.Draw(grad)
top, bot = (88, 44, 140, 255), (24, 14, 48, 255)
for y in range(S):
    gd.line([(0, y), (S, y)], fill=lerp(top, bot, y / S))
mask = Image.new("L", (S, S), 0)
ImageDraw.Draw(mask).rounded_rectangle([40, 40, S - 40, S - 40], radius=380, fill=255)
img.paste(grad, (0, 0), mask)

# Soft glow behind the anvil.
glow = Image.new("RGBA", (S, S), (0, 0, 0, 0))
ImageDraw.Draw(glow).ellipse([360, 620, 1690, 1700], fill=(255, 170, 90, 110))
glow = glow.filter(ImageFilter.GaussianBlur(180))
img = Image.alpha_composite(img, Image.composite(glow, Image.new("RGBA", (S, S)), mask))

d = ImageDraw.Draw(img)

# Anvil silhouette (polygon), centred low in the tile.
anvil = [
    (330, 1010),   # horn tip
    (620, 930),    # horn top
    (1560, 930),   # face top right
    (1720, 930),
    (1720, 1130),  # heel
    (1420, 1130),
    (1300, 1250),  # waist
    (1300, 1430),
    (1520, 1560),  # foot right
    (1520, 1680),
    (530, 1680),   # foot left
    (530, 1560),
    (750, 1430),
    (750, 1250),
    (640, 1130),
    (560, 1090),
]
gold_dark = (150, 92, 24, 255)
d.polygon([(x + 18, y + 26) for x, y in anvil], fill=(10, 6, 20, 160))  # drop shadow
d.polygon(anvil, fill=(222, 160, 58, 255))
# Highlight band on the face.
d.polygon([(620, 930), (1720, 930), (1720, 1000), (600, 1000)], fill=(255, 220, 130, 255))
# Edge darkening on the base.
d.polygon([(530, 1600), (1520, 1600), (1520, 1680), (530, 1680)], fill=gold_dark)
d.polygon([(750, 1250), (1300, 1250), (1300, 1290), (750, 1290)], fill=gold_dark)

# Four-point sparkle (glamour) above the anvil, with dye colours.
def sparkle(cx, cy, r, w, fill):
    pts = []
    for i in range(8):
        a = math.pi / 4 * i - math.pi / 2
        rr = r if i % 2 == 0 else w
        pts.append((cx + rr * math.cos(a), cy + rr * math.sin(a)))
    d.polygon(pts, fill=fill)

sparkle(1180, 560, 400, 95, (255, 255, 255, 255))
sparkle(1180, 560, 300, 60, (255, 236, 250, 255))
sparkle(1640, 330, 150, 38, (120, 230, 255, 255))   # cyan dye
sparkle(620, 470, 120, 30, (255, 120, 200, 255))    # pink dye

# Small sparks flying off the face.
for (x, y, r, c) in [(1800, 820, 34, (255, 200, 90, 255)), (430, 820, 26, (255, 200, 90, 255)),
                     (1880, 640, 20, (255, 230, 150, 255))]:
    d.ellipse([x - r, y - r, x + r, y + r], fill=c)

out = img.resize((OUT, OUT), Image.LANCZOS)
out.save(sys.argv[1])
out.resize((64, 64), Image.LANCZOS).save(sys.argv[2])
