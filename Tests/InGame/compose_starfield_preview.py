# /// script
# requires-python = ">=3.14"
# dependencies = ["pillow"]
# ///
"""Compose the Workshop preview, About/Preview.png: compose_preview.py's, with generated stars behind it and a shaded title.

    uv run Tests/InGame/compose_starfield_preview.py DIR/core/preview-tooltip.png TITLE_FONT.ttf "Old Wounds/About/Preview.png"

--background night, the default, puts the stars on dark blue in place of the gradient. --background gradient puts them
on compose_preview.py's own gradient. One --seed always gives the same stars.
"""

import argparse
import math
import random
import sys

import compose_preview as plain
from PIL import Image, ImageDraw, ImageFilter, ImageFont

WIDTH, HEIGHT = plain.WIDTH, plain.HEIGHT
# Chosen from a few thousand: its bright stars keep clear of the title.
SEED = 1436
STARS = 815
NIGHT = (0, 1, 19)
STAR_COLOR = (255, 255, 255)
# A star's radius and the strength of its center, from the faintest to the brightest. Most are near the faintest.
RADIUS = (0.85, 1.6)
STRENGTH = (0.4, 1.5)
FAINTNESS = 3
# Each line of the title fades from the first color at its top to the second at its foot, as RimWorld's own titles do.
TITLE_COLORS = ((250, 250, 250), (165, 165, 168))
# The title's edge and the glow behind it, each darker than its background.
EDGES = {
    "night": ((0, 0, 6), (0, 0, 8)),
    "gradient": (plain.EDGE_COLOR, (12, 13, 15)),
}


def stars(seed):
    """Each star's place, radius and strength.

    Only random() is used: of the generator's methods, it is the one Python promises to keep the same for a seed.
    """
    draw = random.Random(seed).random
    for _ in range(STARS):
        x, y = draw() * WIDTH, draw() * HEIGHT
        size = draw() ** FAINTNESS
        yield (
            x,
            y,
            RADIUS[0] + (RADIUS[1] - RADIUS[0]) * size,
            STRENGTH[0] + (STRENGTH[1] - STRENGTH[0]) * size,
        )


def add_stars(image, seed):
    """Light each star on the image: solid at the center if it is bright, and soft at the edge."""
    pixels = image.load()
    assert pixels is not None
    for x, y, radius, strength in stars(seed):
        reach = math.ceil(radius * 3)
        for py in range(max(0, int(y) - reach), min(HEIGHT, int(y) + reach + 1)):
            for px in range(max(0, int(x) - reach), min(WIDTH, int(x) + reach + 1)):
                distance = math.hypot(px + 0.5 - x, py + 0.5 - y)
                light = min(1.0, strength * math.exp(-((distance / radius) ** 2)))
                pixels[px, py] = mix(pixels[px, py], STAR_COLOR, light)


def mix(first, second, share):
    """The color this share of the way from the first to the second."""
    return tuple(round(a + (b - a) * share) for a, b in zip(first, second, strict=True))


def add_window(image, shot_path):
    """The health tab and the tooltip on the right, with a shadow. Returns the left edge."""
    shot = Image.open(shot_path).convert("RGB")
    if shot.size != (1920, 1200):
        sys.exit(f"The screenshot is {shot.size[0]} x {shot.size[1]}, not 1920 x 1200.")
    window = plain.lift_window(shot)
    x = WIDTH - plain.MARGIN - window.width
    y = (HEIGHT - window.height) // 2
    shadow = Image.new("L", image.size, 0)
    shadow.paste(window.getchannel("A"), (x + 6, y + 10))
    shadow = shadow.filter(ImageFilter.GaussianBlur(14)).point(lambda a: a * 0.7)
    image.paste((4, 4, 4), mask=shadow)
    image.paste(window, (x, y), window)
    return x


def add_title(image, font_path, right, edge, glow):
    """The title on the left, ending before right, each line shaded from top to foot."""
    font = ImageFont.truetype(font_path, plain.TITLE_SIZE)
    boxes = [ImageDraw.Draw(image).textbbox((0, 0), t, font=font) for t in plain.TITLE]
    gap = 18
    top = (HEIGHT - sum(b[3] - b[1] for b in boxes) - gap * (len(boxes) - 1)) // 2
    letters = Image.new("L", image.size, 0)
    edges = Image.new("L", image.size, 0)
    colors = Image.new("RGB", image.size)
    for line, box in zip(plain.TITLE, boxes, strict=True):
        place, height = (48 - box[0], top - box[1]), box[3] - box[1]
        if place[0] + box[2] > right:
            sys.exit(
                "The title runs into the window: make TITLE_SIZE or SCALE smaller."
            )
        ImageDraw.Draw(letters).text(place, line, font=font, fill=255)
        ImageDraw.Draw(edges).text(place, line, font=font, fill=255, stroke_width=4)
        for row in range(height):
            color = mix(*TITLE_COLORS, row / (height - 1))
            ImageDraw.Draw(colors).line((0, top + row, WIDTH, top + row), fill=color)
        top += height + gap
    halo = letters.filter(ImageFilter.MaxFilter(11)).filter(ImageFilter.GaussianBlur(8))
    image.paste(glow, mask=halo.point(lambda a: a * 0.85))
    image.paste(edge, mask=edges)
    image.paste(colors, mask=letters)


def main():
    parser = argparse.ArgumentParser(
        description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter
    )
    parser.add_argument("shot")
    parser.add_argument("font")
    parser.add_argument("out")
    parser.add_argument("--background", choices=tuple(EDGES), default="night")
    parser.add_argument("--seed", type=int, default=SEED)
    options = parser.parse_args()

    if options.background == "gradient":
        image = plain.background()
    else:
        image = Image.new("RGB", (WIDTH, HEIGHT), NIGHT)
    add_stars(image, options.seed)
    left = add_window(image, options.shot)
    add_title(image, options.font, left - plain.MARGIN, *EDGES[options.background])
    image.save(options.out, optimize=True)


if __name__ == "__main__":
    main()
