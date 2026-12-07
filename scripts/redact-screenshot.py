"""Blacks out regions of a screenshot (names, emails, avatars, company, tenant address) before it goes into the repository.

Usage:
    python scripts/redact-screenshot.py in.png out.png --box 120,40,180,24 [--box ...] [--label "Người A"]

Each --box is x,y,width,height in pixels of the input image. --label (optional) writes a neutral replacement text in every box.
The output is written fresh (no metadata of the input is kept).
"""
import argparse
import sys

from PIL import Image, ImageDraw, ImageFont


def parse_box(text: str) -> tuple[int, int, int, int]:
    try:
        x, y, w, h = (int(v) for v in text.split(","))
    except ValueError as e:
        raise argparse.ArgumentTypeError(f"box must be x,y,w,h: {text}") from e
    if w <= 0 or h <= 0:
        raise argparse.ArgumentTypeError(f"box must have a positive size: {text}")
    return x, y, w, h


def label_font() -> ImageFont.ImageFont | ImageFont.FreeTypeFont:
    """A TrueType font with Vietnamese letters when the system has one (Pillow's built-in bitmap font has no diacritics)."""
    for name in ("arial.ttf", "segoeui.ttf", "DejaVuSans.ttf", "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", "/System/Library/Fonts/Supplemental/Arial.ttf"):
        try:
            return ImageFont.truetype(name, 12)
        except OSError:
            continue
    return ImageFont.load_default()


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("source")
    parser.add_argument("target")
    parser.add_argument("--box", action="append", type=parse_box, required=True)
    parser.add_argument("--label", default=None)
    args = parser.parse_args()

    with Image.open(args.source) as opened:
        image = opened.convert("RGB")
    draw = ImageDraw.Draw(image)
    font = label_font()
    for x, y, w, h in args.box:
        if x + w > image.width or y + h > image.height or x < 0 or y < 0:
            print(f"box {x},{y},{w},{h} is outside the {image.width}x{image.height} image", file=sys.stderr)
            return 1
        draw.rectangle((x, y, x + w - 1, y + h - 1), fill=(40, 40, 40))
        if args.label:
            draw.text((x + 4, y + max(0, (h - 14) // 2)), args.label, fill=(235, 235, 235), font=font)
    # A fresh file: no EXIF or text chunks of the original.
    image.save(args.target, format="PNG")
    print(f"{args.target}: {len(args.box)} region(s) covered")
    return 0


if __name__ == "__main__":
    sys.exit(main())
