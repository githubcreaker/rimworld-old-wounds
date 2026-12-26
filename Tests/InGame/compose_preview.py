# /// script
# requires-python = ">=3.14"
# dependencies = ["pillow"]
# ///
"""Compose the plain Workshop preview, which compose_starfield_preview.py builds on, from the screenshot `python3 -I Tests/run.py game --preview DIR --mouse 620,337` saves.

The title goes on the left, in the given font; on the right, the health tab and the tooltip of the wound the mouse is
on, lifted off the map onto a dark background, in the style of Less Rebuff's preview.

    uv run Tests/InGame/compose_preview.py DIR/core/preview-tooltip.png TITLE_FONT.ttf OUT.png
"""

import sys

from PIL import Image, ImageDraw, ImageFilter, ImageFont

WIDTH, HEIGHT = 1280, 720
MARGIN = 40
# The health tab's window in the screenshot (1920 x 1200, the interface at scale 1.5), and its border's color.
WINDOW = (0, 210, 945, 855)
BORDER = (97, 108, 122)
# How large the window is drawn: the interface comes out at about its usual size.
SCALE = 0.62
TITLE = ["old", "wounds"]  # lowercase: the font's capital O is a badge
TITLE_SIZE = 92
TITLE_COLOR = (240, 240, 236)
EDGE_COLOR = (14, 16, 19)


def is_border(pixel):
    return all(abs(a - b) <= 3 for a, b in zip(pixel, BORDER, strict=True))


def background():
    """Warm dark at the top left, fading to near black."""
    image = Image.new("RGB", (WIDTH, HEIGHT))
    pixels = image.load()
    assert pixels is not None
    for y in range(HEIGHT):
        for x in range(WIDTH):
            d = min(1.0, ((x / WIDTH) ** 2 + (y / HEIGHT) ** 2 * 0.6) ** 0.5 / 1.05)
            pixels[x, y] = (round(36 - 19 * d), round(32 - 16 * d), round(25 - 10 * d))
    return image


def lift_window(shot):
    """The window, and the tooltip that reaches out past its right edge, on a transparent layer."""
    left, top, right, bottom = WINDOW
    edges = [(right - 2, bottom - 55), (500, top), (500, bottom - 2)]
    if not all(is_border(shot.getpixel(p)) for p in edges):
        sys.exit("The health tab isn't where it was: check the screenshot, and WINDOW.")
    # The tooltip's top and bottom where it crosses x = right + 55, then its sides halfway down.
    column = [
        y for y in range(top, bottom) if is_border(shot.getpixel((right + 55, y)))
    ]
    if len(column) < 2:
        sys.exit(
            "No tooltip reaches out of the health tab: check the screenshot, and --mouse."
        )
    middle = (column[0] + column[-1]) // 2
    row = [
        x
        for x in range(right - 345, right + 450)
        if is_border(shot.getpixel((x, middle)))
    ]
    tooltip = (row[0], column[0], row[-1] + 1, column[-1] + 1)
    layer = Image.new("RGBA", (tooltip[2] - left, bottom - top), (0, 0, 0, 0))
    for box in (WINDOW, tooltip):
        layer.paste(shot.crop(box).convert("RGBA"), (box[0] - left, box[1] - top))
    size = (round(layer.width * SCALE), round(layer.height * SCALE))
    return layer.convert("RGBa").resize(size, Image.Resampling.LANCZOS).convert("RGBA")


def main(shot_path, font_path, out_path):
    shot = Image.open(shot_path).convert("RGB")
    if shot.size != (1920, 1200):
        sys.exit(
            f"The screenshot is {shot.size[0]} x {shot.size[1]}, not the 1920 x 1200 python3 -I Tests/run.py game --preview makes."
        )
    image = background()

    window = lift_window(shot)
    x = WIDTH - MARGIN - window.width
    y = (HEIGHT - window.height) // 2
    shadow = Image.new("L", image.size, 0)
    shadow.paste(window.getchannel("A"), (x + 6, y + 10))
    shadow = shadow.filter(ImageFilter.GaussianBlur(14)).point(lambda a: a * 0.7)
    image = Image.composite(Image.new("RGB", image.size, (4, 4, 4)), image, shadow)
    image.paste(window, (x, y), window)

    font = ImageFont.truetype(font_path, TITLE_SIZE)
    draw = ImageDraw.Draw(image)
    boxes = [draw.textbbox((0, 0), line, font=font) for line in TITLE]
    gap = 18
    ty = (HEIGHT - sum(b[3] - b[1] for b in boxes) - gap * (len(TITLE) - 1)) // 2
    places = []
    for box in boxes:
        places.append((48 - box[0], ty - box[1]))
        ty += box[3] - box[1] + gap
    if max(p[0] + b[2] for p, b in zip(places, boxes, strict=True)) > x - MARGIN:
        sys.exit("The title runs into the window: make TITLE_SIZE or SCALE smaller.")
    # A dark glow behind the title, then the title with a dark edge.
    mask = Image.new("L", image.size, 0)
    for line, place in zip(TITLE, places, strict=True):
        ImageDraw.Draw(mask).text(place, line, font=font, fill=255)
    glow = (
        mask.filter(ImageFilter.MaxFilter(11))
        .filter(ImageFilter.GaussianBlur(8))
        .point(lambda a: a * 0.85)
    )
    image = Image.composite(Image.new("RGB", image.size, (12, 13, 15)), image, glow)
    draw = ImageDraw.Draw(image)
    for line, place in zip(TITLE, places, strict=True):
        draw.text(
            place,
            line,
            font=font,
            fill=TITLE_COLOR,
            stroke_width=4,
            stroke_fill=EDGE_COLOR,
        )

    image.save(out_path, optimize=True)


if __name__ == "__main__":
    if len(sys.argv) != 4:
        sys.exit(__doc__)
    main(*sys.argv[1:])
