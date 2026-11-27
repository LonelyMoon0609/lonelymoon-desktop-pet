"""Cut the animation cels from the supplied 1536 × 1024 sprite reference."""
from collections import deque
from pathlib import Path
from statistics import median
import sys

from PIL import Image, ImageDraw, ImageFilter


# Loose cel bounds; the background samples lie outside the silhouettes.
CELS = {
    "idle": [(639, 46, 757, 178), (777, 46, 893, 178),
             (913, 46, 1033, 178), (1054, 46, 1174, 178),
             (1195, 46, 1314, 178), (1335, 46, 1455, 178)],
    "walk": [(614, 233, 712, 352), (722, 233, 820, 352),
             (828, 233, 929, 352), (936, 233, 1033, 352)],
    "run": [(1089, 229, 1187, 352), (1196, 229, 1294, 352),
            (1308, 229, 1406, 352), (1418, 229, 1516, 352)],
    "sit": [(612, 414, 711, 536), (719, 414, 819, 536),
            (820, 428, 921, 536), (922, 427, 1022, 536)],
    "sleep": [(1054, 448, 1180, 536), (1178, 450, 1302, 536),
              (1298, 450, 1417, 536), (1412, 420, 1521, 536)],
    "code": [(615, 600, 762, 734)],
    "tea": [(773, 599, 900, 733)],
    "cat": [(924, 598, 1038, 733)],
    "heart": [(1059, 599, 1194, 733)],
    "music": [(1388, 589, 1516, 733)],
}

# Ignore neighbouring artwork and stray specks in the chart. Coordinates
# are in the original image, so the crop bounds stay easy to adjust.
OMIT = {
    ("idle", 2): [(1013, 46, 1033, 92)],
    ("idle", 3): [(1157, 46, 1174, 73)],
    ("sit", 3): [(995, 427, 1022, 434)],
    ("sleep", 0): [(1178, 484, 1180, 518)],
    ("sleep", 1): [(1178, 517, 1180, 536), (1298, 473, 1302, 520)],
    ("sleep", 2): [(1298, 518, 1302, 536), (1413, 468, 1417, 519)],
    ("sleep", 3): [(1412, 514, 1414, 536)],
    ("heart", 0): [(1059, 599, 1073, 634)],
    ("music", 0): [(1495, 590, 1516, 592)],
}


def extract(image, rect, omit, extras):
    left, top, right, bottom = rect
    crop = image.crop(rect)
    w, h = crop.size
    raw = list(crop.get_flattened_data())
    edges = [[raw[y*w+x] for y in range(h) for x in pos]
             for pos in (range(0, 3), range(w-3, w))]
    bases = [tuple(median(p[c] for p in section) for c in range(3)) for section in edges]
    dist = lambda a, b: sum(abs(x-y) for x,y in zip(a,b))
    if dist(*bases) > 20:
        top_band = raw[:w*4]
        bases = [tuple(median(p[c] for p in top_band) for c in range(3))] * 2
    scores = []
    for y in range(h):
        # Interpolate between the local chart background on the two sides.
        sample = lambda pos: [raw[yy*w+xx] for yy in range(max(0, y-4), min(h, y+5))
                              for xx in pos]
        extremes = [sample(range(0, 3)), sample(range(w-3, w))]
        sides = [tuple(median(p[c] for p in section) for c in range(3))
                 for section in extremes]
        sides = [s if dist(s,b) <= 13 else b for s,b in zip(sides,bases)]
        for x in range(w):
            t = x / (w - 1)
            bg = [a + (b-a)*t for a, b in zip(*sides)]
            r, g, b = raw[y*w+x]
            # Strong dark ink and lavender highlights both differ from the
            # chart; texture in the background is comparatively faint.
            scores.append(0 if any(a <= x+left < c and b0 <= y+top < d
                                   for a,b0,c,d in omit)
                          else abs(r-bg[0])+abs(g-bg[1])+abs(b-bg[2]))

    solid = Image.new("L", (w, h))
    solid.putdata([255 if v >= 23 else 0 for v in scores])
    closed = solid.filter(ImageFilter.MaxFilter(3)).filter(ImageFilter.MinFilter(3))
    wall = list(closed.get_flattened_data())
    exterior = bytearray(w*h)

    def neighbors(i):
        x, y = i % w, i // w
        if x > 0: yield i-1
        if x < w-1: yield i+1
        if y > 0: yield i-w
        if y < h-1: yield i+w

    def flood(start, state, visit, can_enter):
        pending = deque(start)
        while pending:
            i = pending.popleft()
            if state[i] or not can_enter(i):
                continue
            state[i] = 1
            visit.append(i)
            pending.extend(neighbors(i))

    flood([i for i in range(w*h) if i%w in (0,w-1) or i//w in (0,h-1)],
          exterior, [], lambda i: not wall[i])
    visited = bytearray(w*h)
    groups = []
    for i in range(w*h):
        if exterior[i] or visited[i]:
            continue
        group = []
        flood([i], visited, group, lambda j: not exterior[j])
        groups.append(group)

    alpha = bytearray(w*h)
    main = max(groups, key=len)
    for group in groups:
        strong = sum(scores[i] >= 21 for i in group)
        if len(group) < 9 or strong < 7:
            continue
        if group is not main and not any(
            extras(i%w + left, i//w + top) for i in group
        ):
            continue
        for i in group:
            x, y = i % w + left, i // w + top
            if any(a <= x < c and b <= y < d for a,b,c,d in omit):
                continue
            alpha[i] = 255 if not any(exterior[j] for j in neighbors(i)) or scores[i] > 26 else int(min(255, max(0, (scores[i]-8)*14)))
    result = crop.convert("RGBA")
    result.putalpha(Image.frombytes("L", crop.size, bytes(alpha)))
    return result.crop(result.getbbox())


def main():
    root = Path(__file__).resolve().parent
    image = Image.open(sys.argv[1]).convert("RGB")
    if image.size != (1536, 1024):
        raise ValueError("Expected the 1536 × 1024 reference image.")
    out = root / "frames"
    out.mkdir(exist_ok=True)
    board = Image.new("RGB", (840, 764), "#ddd6e0")
    ink = ImageDraw.Draw(board)
    for row, keys in enumerate([("idle",), ("walk",), ("run",), ("sit",),
                                ("sleep",), ("code", "tea", "cat", "heart", "music")]):
        col = 0
        for key in keys:
            for i, rect in enumerate(CELS[key]):
                def extras(x, y):
                    return (key in ("idle", "code") and x > rect[2]-34 and y >= rect[3]-31
                            or key in ("code", "tea") and x < rect[0]+34 and y > rect[1]+38
                            or key in ("heart", "music") and x > rect[2]-35 and y < rect[1]+36
                            or key == "sleep" and i == 3 and y < 470)
                sprite = extract(image, rect, OMIT.get((key,i), []), extras)
                frame = Image.new("RGBA", (150, 140))
                frame.alpha_composite(sprite, ((150-sprite.width)//2, 134-sprite.height))
                frame.save(out / f"{key}{i}.png", optimize=True)
                if key == "idle" and i == 0:
                    icon = sprite.crop((0, 0, min(sprite.width, 104), min(sprite.height, 80)))
                    icon.thumbnail((232, 232), Image.Resampling.NEAREST)
                    canvas = Image.new("RGBA", (256, 256))
                    icon = icon.resize((232, round(232*icon.height/icon.width)), Image.Resampling.NEAREST)
                    canvas.alpha_composite(icon, ((256-icon.width)//2, (256-icon.height)//2))
                    canvas.save(root / "moon.ico", sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (256, 256)])
                # Alternate light and dark colours to reveal edge artefacts.
                x = 14 + col*137
                y = 5 + row*126
                ink.rectangle((x, y+17, x+127, y+122), fill="#f5eff8" if col%2==0 else "#888392")
                thumb = sprite.copy()
                thumb.thumbnail((125, 104), Image.Resampling.NEAREST)
                board.paste(thumb, (x+(128-thumb.width)//2, y+121-thumb.height), thumb)
                ink.text((x+4,y+3), f"{key} {i+1}", fill="#41384c")
                col += 1
    if len(sys.argv) > 2:
        board.save(sys.argv[2])


if __name__ == "__main__":
    main()
