"""Build synthetic vector strokes from locally installed handwriting fonts and hand-authored pen paths."""
import argparse
import json
import os
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont


def thin(pixels):
    """Zhang-Suen thinning turns the rendered font into one-pixel pen paths."""
    image = np.pad(pixels.astype(np.uint8), 1)
    while True:
        changes = 0
        for step in range(2):
            center = image[1:-1, 1:-1]
            p = [
                image[:-2, 1:-1], image[:-2, 2:],
                image[1:-1, 2:], image[2:, 2:],
                image[2:, 1:-1], image[2:, :-2],
                image[1:-1, :-2], image[:-2, :-2],
            ]
            count = sum(p)
            transitions = sum((p[i] == 0) & (p[(i + 1) % 8] == 1) for i in range(8))
            a, b = ((0, 2, 4), (2, 4, 6)) if step == 0 else ((0, 2, 6), (0, 4, 6))
            erase = (center == 1) & (count >= 2) & (count <= 6) & (transitions == 1)
            erase &= (p[a[0]] * p[a[1]] * p[a[2]] == 0) & (p[b[0]] * p[b[1]] * p[b[2]] == 0)
            changes += int(erase.sum())
            center[erase] = 0
        if not changes:
            return image


def font_paths(text, font):
    box = font.getbbox(text)
    bitmap = Image.new("L", (box[2] - box[0] + 8, box[3] - box[1] + 8), 255)
    ImageDraw.Draw(bitmap).text((4 - box[0], 4 - box[1]), text, font=font, fill=0)
    image = thin(np.asarray(bitmap) < 128)
    remaining = {tuple(map(int, point)) for point in np.argwhere(image)}
    paths = []
    while remaining:
        point = min(remaining)
        remaining.remove(point)
        run = [point]
        while True:
            y, x = point
            neighbors = [(y + dy, x + dx) for dy, dx in
                         [(0, 1), (1, 0), (0, -1), (-1, 0), (1, 1), (1, -1), (-1, 1), (-1, -1)]
                         if (y + dy, x + dx) in remaining]
            if not neighbors:
                break
            point = neighbors[0]
            remaining.remove(point)
            run.append(point)
        paths.append([[x, y] for y, x in run])
    return paths


def english_paths(text):
    letters = {
        "h": [[(1, 0), (1, 33)], [(1, 25), (6, 17), (12, 14), (17, 17), (19, 23), (19, 33)]],
        "e": [[(2, 23), (17, 22), (18, 18), (15, 14), (10, 13), (5, 16), (2, 22),
               (2, 27), (5, 32), (11, 34), (18, 30)]],
        "l": [[(3, 0), (2, 23), (3, 31), (6, 34), (9, 32)]],
        "o": [[(16, 17), (12, 13), (6, 14), (2, 19), (1, 26), (4, 32), (11, 34),
               (17, 31), (20, 24), (19, 20), (16, 17)]],
        "i": [[(4, 14), (4, 28), (5, 33), (8, 33)], [(4, 5), (4.5, 5.5)]],
        "n": [[(2, 14), (2, 33)], [(2, 23), (7, 15), (13, 14), (18, 17), (19, 23), (19, 33)]],
        "k": [[(2, 0), (2, 33)], [(18, 12), (4, 24), (19, 33)]],
        "t": [[(9, 4), (8, 25), (9, 32), (13, 34), (18, 31)], [(1, 15), (18, 14)]],
    }
    paths = []
    for row, line in enumerate(text.splitlines()):
        advance = 0
        for char in line:
            if char == " ":
                advance += 16
                continue
            for stroke in letters[char]:
                paths.append([[x + advance,y + row * 56] for x, y in stroke])
            advance += 12 if char in "li" else 24
    return paths


def build():
    fonts = Path(os.environ["WINDIR"]) / "Fonts"
    print_font = ImageFont.truetype(str(fonts / "segoepr.ttf"), 58)
    script_font = ImageFont.truetype(str(fonts / "segoesc.ttf"), 58)
    samples = [{"Language": "English", "Expected": phrase, "Paths": english_paths(phrase)}
               for phrase in ("hello", "ink note", "hello\nink")]
    for phrase, font in (("Tiếng Việt", print_font), ("cà phê", script_font),
                         ("Bản nháp", print_font), ("Tiếng Việt\ncà phê", script_font)):
        paths = []
        for row, line in enumerate(phrase.splitlines()):
            paths.extend([[[x, y + row * 90] for x, y in stroke] for stroke in font_paths(line, font)])
        samples.append({"Language":"Vietnamese", "Expected":phrase, "Paths":paths,
                        "MaxEdits": 1 if "\n" in phrase else 0})
    return samples


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    args.output.write_text(json.dumps(build(), ensure_ascii=False), encoding="utf-8")
