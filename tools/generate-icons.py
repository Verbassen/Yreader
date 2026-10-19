from __future__ import annotations

from pathlib import Path
from PIL import Image, ImageDraw


ROOT = Path(__file__).resolve().parents[1]
ASSET_DIR = ROOT / "src" / "Yreader.App" / "Assets"
SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]


def draw_icon(size: int, monochrome: bool = False) -> Image.Image:
    scale = size / 256
    image = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    draw = ImageDraw.Draw(image)
    radius = max(2, round(52 * scale))
    background = (23, 37, 58, 255) if not monochrome else (36, 50, 71, 255)
    foreground = (100, 142, 181, 255) if not monochrome else (255, 255, 255, 255)
    inset = max(1, round(8 * scale))
    draw.rounded_rectangle((inset, inset, size - inset - 1, size - inset - 1), radius=radius, fill=background)

    points = [(54, 58), (96, 58), (128, 104), (160, 58), (202, 58), (148, 136), (148, 200), (108, 200), (108, 136)]
    points = [(round(x * scale), round(y * scale)) for x, y in points]
    draw.polygon(points, fill=foreground)
    return image


def main() -> None:
    ASSET_DIR.mkdir(parents=True, exist_ok=True)
    images = [draw_icon(size) for size in SIZES]
    for size, image in zip(SIZES, images, strict=True):
        image.save(ASSET_DIR / f"Yreader-{size}.png")
    images[-1].save(ASSET_DIR / "Yreader.ico", format="ICO", sizes=[(size, size) for size in SIZES], append_images=images[:-1])
    draw_icon(32, monochrome=True).save(ASSET_DIR / "Yreader-tray.png")


if __name__ == "__main__":
    main()

