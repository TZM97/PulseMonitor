from PIL import Image, ImageDraw, ImageFilter
import os
import math

S = 1024
img = Image.new("RGBA", (S, S), (0, 0, 0, 0))

# Rounded-square (squircle-like) background with a blue -> indigo gradient.
radius = int(S * 0.225)
bg = Image.new("RGBA", (S, S), (0, 0, 0, 0))
bd = ImageDraw.Draw(bg)
top = (61, 155, 255)      # #3D9BFF
bottom = (94, 92, 230)    # #5E5CE6
for y in range(S):
    t = y / float(S - 1)
    # Ease the blend so most of the top half stays vivid blue.
    t = t * t * (3 - 2 * t)
    color = tuple(int(top[i] + (bottom[i] - top[i]) * t) for i in range(3))
    bd.line([(0, y), (S, y)], fill=color + (255,))

mask = Image.new("L", (S, S), 0)
ImageDraw.Draw(mask).rounded_rectangle([0, 0, S - 1, S - 1], radius=radius, fill=255)
bg.putalpha(mask)
img.alpha_composite(bg)

# Soft diagonal sheen along the top-left edge.
sheen = Image.new("RGBA", (S, S), (0, 0, 0, 0))
sd = ImageDraw.Draw(sheen)
for i in range(0, 420, 2):
    alpha = int(26 * (1 - i / 420.0))
    sd.rounded_rectangle([i, i, S - 1 - i, S - 1 - i],
                         radius=max(1, radius - i // 3),
                         outline=(190, 225, 255, alpha), width=3)
sheen.putalpha(Image.composite(sheen.getchannel("A"), Image.new("L", (S, S), 0), mask))
img.alpha_composite(sheen)

# Pulse line, matching the mark used in the window title bar.
pts = []
for x in range(150, 890, 2):
    t = (x - 150) / 740.0
    y = 500.0
    if 0.30 < t < 0.40:
        y -= 46 * math.sin((t - 0.30) / 0.10 * math.pi)
    if 0.48 < t < 0.61:
        u = (t - 0.48) / 0.13
        if u < 0.24:
            y += 140 * (u / 0.24)
        elif u < 0.45:
            y -= 300 * ((u - 0.24) / 0.21)
        elif u < 0.70:
            y += 230 * ((u - 0.45) / 0.25)
        else:
            y += 16 * ((u - 0.70) / 0.30)
    if 0.72 < t < 0.80:
        y -= 32 * math.sin((t - 0.72) / 0.08 * math.pi)
    pts.append((x, y))

line = Image.new("RGBA", (S, S), (0, 0, 0, 0))
ld = ImageDraw.Draw(line)
for width, alpha in ((38, 30), (26, 55), (18, 90)):
    ld.line(pts, fill=(200, 235, 255, alpha), width=width, joint="curve")
line = line.filter(ImageFilter.GaussianBlur(2))
img.alpha_composite(line)

d = ImageDraw.Draw(img)
d.line(pts, fill=(248, 251, 255, 255), width=22, joint="curve")

# Scale down with high quality, then let Pillow build every icon size.
out = img.resize((256, 256), Image.LANCZOS)
ico_path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "pulse.ico")
out.save(ico_path, format="ICO", sizes=[(16, 16), (24, 24), (32, 32), (48, 48),
                                        (64, 64), (128, 128), (256, 256)])
print("wrote", ico_path)
