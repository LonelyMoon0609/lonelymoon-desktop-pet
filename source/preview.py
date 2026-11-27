"""Render a small animated preview from the same cels embedded in the app."""
from pathlib import Path
import os

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parent
FONT_PATH = Path(os.environ["WINDIR"]) / "Fonts" / "msyh.ttc"


def main():
    w, h = 420, 228
    base = Image.new("RGB", (w, h))
    base.putdata([
        tuple(round(lo+(hi-lo)*max(0, 1-(((x-275)/350)**2+((y-85)/215)**2)))
              for lo,hi in ((33, 62), (29, 52), (44, 75)))
        for y in range(h) for x in range(w)
    ])
    draw = ImageDraw.Draw(base)
    title = ImageFont.truetype(str(FONT_PATH), 34)
    small = ImageFont.truetype(str(FONT_PATH), 12)
    label = ImageFont.truetype(str(FONT_PATH), 16)
    draw.rounded_rectangle((9, 9, w-10, h-10), radius=16, outline="#736181")
    draw.text((30, 53), "孤月", font=title, fill="#f1e1f0")
    draw.text((33, 105), "L O N E L Y M O O N", font=small, fill="#d4bedb")
    draw.line((32, 141, 116, 141), fill="#9d82aa")
    draw.line((186, 190, 380, 190), fill="#776582")
    for x,y in ((217,59), (359,74), (204,129), (382,112), (265,42), (316,52)):
        draw.point((x, y), fill="#b9a2c1")
    draw.ellipse((365,33,383,51), fill="#dcbddf")
    draw.ellipse((372,29,388,45), fill=base.getpixel((383,37)))

    frames, times = [], []
    for key, name, sequence, delays in (
        ("idle", "安静待机", [0,1,2,3,4,5], [410]*6),
        ("walk", "走一走", [0,1,2,3]*3, [135]*12),
        ("sleep", "趴下睡觉", [0,1,2,3,3,2], [440]*6),
        ("tea", "喝热茶", [0], [1700]),
    ):
        for i, (frame, delay) in enumerate(zip(sequence, delays)):
            art = base.copy()
            ink = ImageDraw.Draw(art)
            ink.text((32, 155), name, font=label, fill="#ead8ec")
            sprite = Image.open(ROOT / "frames" / f"{key}{frame}.png")
            x = 190 + i*7 if key == "walk" else 212
            art.paste(sprite, (x, 56), sprite)
            frames.append(art)
            times.append(delay)
    frames[0].save(ROOT.parent / "孤月预览.gif", save_all=True, append_images=frames[1:],
                   duration=times, loop=0, optimize=True)


if __name__ == "__main__":
    main()
