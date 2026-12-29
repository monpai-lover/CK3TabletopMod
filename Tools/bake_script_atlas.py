"""Render the game's parallel readers with shaping independent of an installed game font.

Run from any directory with Python 3, Pillow (libraqm), fontTools and Debian's
fonts-noto-core and fonts-noto-cjk. The PNG is shipped, no dependencies at runtime.
"""
import argparse
from pathlib import Path
import re

from fontTools.ttLib import TTFont
from PIL import Image, ImageDraw, ImageFont, features

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "Code/CK3LanguageExamples.cs"
ATLAS = ROOT / "Data/Script/Readings.png"
# Native Han copybook uses traditional glyphs. Language lessons and the
# simplified edition use the original (simplified) text at index zero.
TRADITIONAL = 8
MONGOLIAN = 5
FONTS = [
    ("SerifCJK", 2), ("Serif", 0), ("Serif", 0), ("NaskhArabic", 0),
    ("SerifCJK", 0), ("SansMongolian", 0), ("SerifDevanagari", 0),
    ("SerifKhmer", 0), ("SerifCJK", 3)
]
# Matches CK3ScriptWorkshop.Inscription. Leave 2px gutters to avoid bleeding.
FULL, WORD, ROW, COLUMN = 496, 176, 60, 188
TOPICS = int(re.search(r"const int TopicCount = (\d+);", SOURCE.read_text("utf-8"))[1])
STRIP_WIDTH = FULL + 3 * WORD
STRIP_HEIGHT = TOPICS * (TRADITIONAL * ROW + COLUMN)
SPLIT = MONGOLIAN * TOPICS * ROW + COLUMN


def load_examples():
    rows = re.findall(r'new Phrase\("([^"]+)", "([^"]+)", "([^"]+)",', SOURCE.read_text("utf-8"))
    if len(rows) != TRADITIONAL * TOPICS:
        raise ValueError(f"Expected {TRADITIONAL * TOPICS} groups of words from CK3LanguageExamples")
    # These substitutions are specific to the transcribed phrases, e.g.
    # 发 in 分发 is 發 and 谷 in 谷物 is 穀.
    table = str.maketrans("国护运谷携来书发骑赶敌", "國護運穀攜來書發騎趕敵")
    return rows + [tuple(s.translate(table) for s in words) for words in rows[:TOPICS]]


def render(font_path, index, text, width, height, rtl=False, max_size=56):
    direction = "rtl" if rtl else "ltr"
    for size in range(max_size, 12, -1):
        font = ImageFont.truetype(str(font_path), size, index=index)
        x0, y0, x1, y1 = font.getbbox(text, direction=direction)
        if x1 - x0 <= width - 4 and y1 - y0 <= height - 4:
            mask = Image.new("L", (x1 - x0, y1 - y0))
            ImageDraw.Draw(mask).text((-x0, -y0), text, font=font, fill=255, direction=direction)
            return mask.crop(mask.getbbox())
    raise ValueError(f"Text too long: {text}")


def center(dst, mask, x, y, width, height):
    assert mask.width <= width - 4 and mask.height <= height - 4
    dst.paste(mask, (x + (width - mask.width) // 2, y + (height - mask.height) // 2))


def bake(font_root):
    if not features.check("raqm"):
        raise RuntimeError("Pillow requires libraqm for correct shaping")
    rows = load_examples()
    alpha = Image.new("L", (STRIP_WIDTH, STRIP_HEIGHT))
    y = 0
    for style, (name, index) in enumerate(FONTS):
        filename = f"Noto{name}-Regular." + ("ttc" if name == "SerifCJK" else "ttf")
        font_path = next(font_root.rglob(filename), None)
        if not font_path:
            raise FileNotFoundError(filename)
        with TTFont(font_path, fontNumber=index) as font:
            cmap = font.getBestCmap()
        for words in rows[style * TOPICS:(style + 1) * TOPICS]:
            if any(ord(c) not in cmap and c not in "\u180e\u202f" for c in "".join(words)):
                raise ValueError(f"Missing glyphs for {words} in {font_path}")
            if style == MONGOLIAN:
                # The Noto Sans Mongolian outlines are horizontal. Shape
                # connected words first, then lay out columns left to right.
                for size in range(52, 12, -1):
                    probe = ImageFont.truetype(str(font_path), size, index=index)
                    if max(probe.getbbox(word, direction="ltr")[2] for word in words) <= COLUMN - 4:
                        break
                for i, word in enumerate(words):
                    col = render(font_path, index, word, COLUMN, 66, max_size=size).transpose(Image.Transpose.ROTATE_270)
                    center(alpha, col, FULL + i * WORD, y, WORD, COLUMN)
                    alpha.paste(col, (FULL // 2 - 99 + i * 66 + (66 - col.width) // 2, y + 3))
                y += COLUMN
                continue
            sep = "" if style in (0, 4, 7, TRADITIONAL) else " "
            for i, text in enumerate((sep.join(words), *words)):
                width = FULL if i == 0 else WORD
                mask = render(font_path, index, text, width, ROW, rtl=style == 3)
                center(alpha, mask, 0 if i == 0 else FULL + (i - 1) * WORD, y, width, ROW)
            y += ROW
    assert y == alpha.height
    # Two side-by-side strips keep even the five vertical samples at their
    # full original resolution on devices with a 2048px texture limit.
    pages = Image.new("L", (2 * STRIP_WIDTH, max(SPLIT, STRIP_HEIGHT - SPLIT)))
    if max(pages.size) > 2048:
        raise ValueError("Repack the atlas before adding more readers")
    pages.paste(alpha.crop((0, 0, STRIP_WIDTH, SPLIT)), (0, 0))
    pages.paste(alpha.crop((0, SPLIT, STRIP_WIDTH, STRIP_HEIGHT)), (STRIP_WIDTH, 0))
    texture = Image.new("RGBA", pages.size, "white")
    texture.putalpha(pages)
    return texture


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--font-root", type=Path, default=Path("/usr/share/fonts"))
    parser.add_argument("--check", action="store_true", help="Verify the shipped pixels without rewriting the PNG")
    args = parser.parse_args()
    result = bake(args.font_root)
    if args.check:
        with Image.open(ATLAS) as current:
            if current.size != result.size or current.convert("RGBA").tobytes() != result.tobytes():
                raise SystemExit("Atlas differs from the examples or the local font versions")
    else:
        ATLAS.parent.mkdir(exist_ok=True)
        result.save(ATLAS, optimize=True)
    print(f"{'Checked' if args.check else 'Wrote'} {len(FONTS) * TOPICS * 4} readings in {ATLAS} ({result.width}x{result.height})")
