"""Pati penguen sprite üretici.
Çalıştır:  python tools/penguin.py   (Pillow gerekir) — ilk 4 satırı üretir; eğlence satırları için ardından: dotnet run --project tools/SpriteGen
Çıktı: src/Penguin/assets/penguin.png  (40x40 kareler, satırlar: idle, walk, sleep, happy)
"""
from PIL import Image, ImageDraw, ImageChops
import os, sys

FW = FH = 40
OUTLINE = (27, 30, 50, 255)
BODY_D  = (36, 48, 82, 255)     # gölge lacivert
BODY    = (55, 75, 122, 255)    # ana lacivert
BODY_L  = (92, 118, 176, 255)   # parlama
BELLY   = (250, 250, 246, 255)
BELLY_S = (208, 218, 236, 255)  # karın gölgesi
EYE     = (20, 20, 30, 255)
SHINE   = (255, 255, 255, 255)
BEAK    = (255, 172, 51, 255)
BEAK_D  = (226, 120, 24, 255)
FEET    = (255, 150, 40, 255)
FEET_D  = (214, 104, 18, 255)
CHEEK   = (255, 138, 170, 255)
ZZZ     = (130, 150, 215, 255)
SHADOW  = (0, 0, 0, 55)


def mask(draw_fn):
    m = Image.new("L", (FW, FH), 0)
    draw_fn(ImageDraw.Draw(m))
    return m


def paint(img, m, color, clip=None):
    if clip is not None:
        m = ImageChops.multiply(m, clip)
    img.paste(Image.new("RGBA", (FW, FH), color), (0, 0), m)


def penguin(dy=0, squash=0, eyes="open", flip_l=0, flip_r=0, raise_flips=False,
            foot_l=0, foot_r=0, z=None, shadow_w=10):
    char = Image.new("RGBA", (FW, FH), (0, 0, 0, 0))
    by = dy + squash  # body top offset

    # --- flippers (behind body) ---
    if raise_flips:
        fl = mask(lambda d: d.ellipse((3, 9 + dy, 10, 21 + dy), 255))
        fr = mask(lambda d: d.ellipse((29, 9 + dy, 36, 21 + dy), 255))
    else:
        fl = mask(lambda d: d.ellipse((6, 18 + dy + flip_l, 11, 30 + dy + flip_l), 255))
        fr = mask(lambda d: d.ellipse((28, 18 + dy + flip_r, 33, 30 + dy + flip_r), 255))
    paint(char, fl, BODY_D)
    paint(char, fr, BODY_D)

    # --- feet ---
    for x0, lift in ((12, foot_l), (21, foot_r)):
        fm = mask(lambda d: d.ellipse((x0, 33 - lift, x0 + 7, 37 - lift), 255))
        paint(char, fm, FEET)
        fd = mask(lambda d: d.rectangle((x0, 36 - lift, x0 + 7, 37 - lift), 255))
        paint(char, fd, FEET_D, clip=fm)

    # --- body ---
    body = mask(lambda d: (d.ellipse((9 - squash, 6 + by, 31 + squash, 35 + dy), 255),
                           d.point([(20, 4 + by), (19, 5 + by), (20, 5 + by), (21, 5 + by)], 255)))
    paint(char, body, BODY_D)
    lit = mask(lambda d: d.ellipse((8 - squash, 5 + by, 28 + squash, 33 + dy), 255))
    paint(char, lit, BODY, clip=body)
    hl = mask(lambda d: (d.arc((12, 8 + by, 24, 20 + by), 190, 250, 255),
                         d.arc((12, 9 + by, 24, 21 + by), 200, 240, 255)))
    paint(char, hl, BODY_L, clip=body)
    paint(char, mask(lambda d: d.point([(20, 4 + by), (21, 5 + by)], 255)), BODY_L)

    # --- belly + heart-shaped face ---
    face_y = 14 + by
    belly = mask(lambda d: (d.ellipse((12 - squash, 15 + by, 28 + squash, 34 + dy), 255),
                            d.ellipse((11, face_y - 5, 20, face_y + 4), 255),
                            d.ellipse((20, face_y - 5, 29, face_y + 4), 255)))
    belly = ImageChops.multiply(belly, body)
    paint(char, belly, BELLY_S)
    bl = mask(lambda d: (d.ellipse((11 - squash, 13 + by, 26 + squash, 32 + dy), 255),
                         d.ellipse((11, face_y - 5, 20, face_y + 4), 255),
                         d.ellipse((20, face_y - 5, 29, face_y + 3), 255)))
    paint(char, bl, BELLY, clip=belly)

    # --- eyes ---
    ex = (14, 23)
    ey = face_y - 2
    d = ImageDraw.Draw(char)
    for x in ex:
        if eyes == "open":
            d.rectangle((x, ey, x + 3, ey + 4), EYE)
            d.point([(x, ey), (x + 3, ey), (x, ey + 4), (x + 3, ey + 4)], BELLY)
            d.point([(x + 1, ey + 1)], SHINE)
        elif eyes == "blink":
            d.line((x, ey + 2, x + 2, ey + 2), EYE)
        elif eyes == "sleep":
            d.point([(x, ey + 1), (x + 1, ey + 2), (x + 2, ey + 2), (x + 3, ey + 1)][:3] if False else
                    [(x, ey + 2), (x + 1, ey + 3), (x + 2, ey + 2)], EYE)
        elif eyes == "happy":
            d.point([(x, ey + 2), (x + 1, ey + 1), (x + 2, ey + 2)], EYE)
            d.point([(x - 1, ey + 3), (x + 3, ey + 3)], EYE)

    # --- cheeks ---
    cy = ey + 4
    d.rectangle((12, cy, 14, cy), CHEEK)
    d.rectangle((26, cy, 28, cy), CHEEK)

    # --- beak ---
    by2 = ey + 3
    d.rectangle((18, by2, 22, by2), BEAK)
    d.rectangle((19, by2 + 1, 21, by2 + 1), BEAK_D)
    d.point([(20, by2 + 2)], BEAK_D)

    # --- automatic outline ---
    alpha = char.getchannel("A").point(lambda a: 255 if a > 0 else 0)
    grown = Image.new("L", (FW, FH), 0)
    for ox, oy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
        grown = ImageChops.lighter(grown, ImageChops.offset(alpha, ox, oy))
    edge = ImageChops.subtract(grown, alpha)

    out = Image.new("RGBA", (FW, FH), (0, 0, 0, 0))
    sh = mask(lambda dd: dd.ellipse((20 - shadow_w, 36, 20 + shadow_w, 39), 255))
    paint(out, sh, SHADOW)
    paint(out, edge, OUTLINE)
    out.alpha_composite(char)

    if z:
        dz = ImageDraw.Draw(out)
        for (x, y, s) in z:
            dz.line((x, y, x + s, y), ZZZ)
            dz.line((x + s, y, x, y + s), ZZZ)
            dz.line((x, y + s, x + s, y + s), ZZZ)
    return out


frames = {
    "idle": [penguin(), penguin(squash=1), penguin(), penguin(eyes="blink")],
    "walk": [
        penguin(dy=0, foot_l=2, flip_l=-1, flip_r=1),
        penguin(dy=-1),
        penguin(dy=0, foot_r=2, flip_l=1, flip_r=-1),
        penguin(dy=-1),
    ],
    "sleep": [
        penguin(eyes="sleep", squash=1, dy=1, z=[(29, 7, 3)]),
        penguin(eyes="sleep", squash=2, dy=1, z=[(29, 7, 3), (34, 1, 4)]),
    ],
    "happy": [
        penguin(eyes="happy", squash=2),
        penguin(eyes="happy", dy=-3, raise_flips=True, shadow_w=8),
        penguin(eyes="happy", dy=-4, raise_flips=True, shadow_w=7),
        penguin(eyes="happy", squash=1),
    ],
}
ORDER = ["idle", "walk", "sleep", "happy"]

if __name__ == "__main__":
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    out_dir = os.path.join(root, "src", "Penguin", "assets")
    os.makedirs(out_dir, exist_ok=True)
    sheet = Image.new("RGBA", (FW * 4, FH * len(ORDER)), (0, 0, 0, 0))
    for r, name in enumerate(ORDER):
        for c, f in enumerate(frames[name]):
            sheet.paste(f, (c * FW, r * FH))
    sheet.save(os.path.join(out_dir, "penguin.png"))

    if len(sys.argv) > 1:  # önizleme klasörü
        pv = sys.argv[1]
        S, bg = 6, (232, 238, 248, 255)
        def big(f):
            c = Image.new("RGBA", (FW, FH), bg); c.alpha_composite(f)
            return c.resize((FW * S, FH * S), Image.NEAREST)
        seq = [("idle", 3, 260), ("walk", 4, 140), ("happy", 2, 120), ("idle", 1, 260), ("sleep", 4, 600)]
        imgs, durs = [], []
        for name, loops, dur in seq:
            for _ in range(loops):
                for f in frames[name]:
                    imgs.append(big(f).convert("P", palette=Image.ADAPTIVE)); durs.append(dur)
        imgs[0].save(os.path.join(pv, "penguen.gif"), save_all=True, append_images=imgs[1:],
                     duration=durs, loop=0, disposal=2)
        prev = Image.new("RGBA", sheet.size, bg); prev.alpha_composite(sheet)
        prev.resize((sheet.width * S, sheet.height * S), Image.NEAREST).save(os.path.join(pv, "penguen_kareler.png"))
    print("ok")
