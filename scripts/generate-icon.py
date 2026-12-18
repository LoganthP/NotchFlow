"""Generates assets/NotchFlow.ico and assets/notchflow-1024.png (the original NotchFlow mark).

The mark: a dark rounded tile with a glowing pill (the island) near the top edge and a soft
violet-to-mint accent. Drawn at 1024 px and downsampled for each icon size.

Usage:  python scripts/generate-icon.py
"""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parent.parent
SIZE = 1024


def lerp(a, b, t):
    return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(len(a)))


def draw_mark() -> Image.Image:
    img = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))

    # Tile
    tile = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    ImageDraw.Draw(tile).rounded_rectangle((48, 48, SIZE - 48, SIZE - 48), radius=220, fill=(12, 12, 16, 255))
    img.alpha_composite(tile)

    # Accent glow below the island
    glow = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    ImageDraw.Draw(glow).ellipse((250, 250, 774, 560), fill=(124, 92, 255, 150))
    img.alpha_composite(glow.filter(ImageFilter.GaussianBlur(90)))

    # Island pill with a horizontal violet -> mint gradient
    pill_box = (232, 300, 792, 440)
    gradient = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    gd = ImageDraw.Draw(gradient)
    for x in range(pill_box[0], pill_box[2] + 1):
        t = (x - pill_box[0]) / (pill_box[2] - pill_box[0])
        gd.line([(x, pill_box[1]), (x, pill_box[3])], fill=lerp((124, 92, 255, 255), (94, 242, 194, 255), t))
    mask = Image.new("L", (SIZE, SIZE), 0)
    ImageDraw.Draw(mask).rounded_rectangle(pill_box, radius=70, fill=255)
    img.paste(gradient, (0, 0), mask)

    # Inner black slot: the "notch" reading as an island with a status dot
    ImageDraw.Draw(img).rounded_rectangle((262, 330, 762, 410), radius=40, fill=(6, 6, 9, 255))
    ImageDraw.Draw(img).ellipse((680, 350, 720, 390), fill=(94, 242, 194, 255))

    # Flow lines under the island
    d = ImageDraw.Draw(img)
    for i, (w, a) in enumerate([(420, 200), (300, 140), (180, 90)]):
        y = 560 + i * 90
        d.rounded_rectangle((512 - w // 2, y, 512 + w // 2, y + 36), radius=18, fill=(255, 255, 255, a))
    return img


def main() -> None:
    mark = draw_mark()
    out_dir = ROOT / "assets"
    out_dir.mkdir(exist_ok=True)
    mark.save(out_dir / "notchflow-1024.png")
    sizes = [(s, s) for s in (16, 20, 24, 32, 40, 48, 64, 128, 256)]
    mark.save(out_dir / "NotchFlow.ico", sizes=sizes)
    app_assets = ROOT / "src" / "NotchFlow.App" / "Assets"
    app_assets.mkdir(parents=True, exist_ok=True)
    mark.save(app_assets / "NotchFlow.ico", sizes=sizes)
    print("wrote", out_dir / "NotchFlow.ico")


if __name__ == "__main__":
    main()
