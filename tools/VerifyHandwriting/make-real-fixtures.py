"""Prepare research QA fixtures from real handwriting and recorded pen paths."""
import argparse
import io
import json
import sys
import urllib.parse
import urllib.request
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import numpy as np
from PIL import Image, ImageOps

from importlib.util import module_from_spec, spec_from_file_location

sys.dont_write_bytecode = True
spec = spec_from_file_location("synthetic_fixtures", Path(__file__).with_name("make-fixtures.py"))
fixtures = module_from_spec(spec)
spec.loader.exec_module(fixtures)

# Deliberate small QA sample. Keep the IDs stable between before/after runs.
VIETNAMESE_ROWS = (1, 2, 4, 16, 61, 121)
MYSCRIPT = "https://raw.githubusercontent.com/MyScript/iinkJS/5e55c677617f56edde2877cf4c31231cf970c790/test/lib/"


def read(url):
    with urllib.request.urlopen(url, timeout=30) as response:
        return response.read()


def trace(image):
    gray = ImageOps.grayscale(image)
    # Preserve the relative size of detached dots and accents when normalizing the line.
    ink = gray.point(lambda value: 255 if value < 155 else 0)
    gray = gray.crop(ink.getbbox())
    gray = gray.resize((round(gray.width * 65 / gray.height), 65), Image.Resampling.LANCZOS)
    pixels = fixtures.thin(np.asarray(gray) < 155)
    remaining = {tuple(map(int, point)) for point in np.argwhere(pixels)}
    paths = []
    steps = ((0, 1), (1, 0), (0, -1), (-1, 0), (1, 1), (1, -1), (-1, 1), (-1, -1))
    while remaining:
        point = min(remaining, key=lambda point: (point[1], point[0]))
        path = []
        while point in remaining:
            remaining.remove(point)
            y, x = point
            path.append([x, y])
            point = next(((y + dy, x + dx) for dy, dx in steps
                          if (y + dy, x + dx) in remaining), None)
        paths.append(path)
    return paths


def vietnamese(index):
    dataset = "vklinhhh/2_vnondb_line"
    query = urllib.parse.urlencode(dict(dataset=dataset, config="default", split="test", offset=index, length=1))
    row = json.loads(read("https://datasets-server.huggingface.co/rows?" + query))["rows"][0]
    assert row["row_idx"] == index
    values = row["row"]
    with Image.open(io.BytesIO(read(values["image"]["src"]))) as image:
        return dict(Language="Vietnamese", Expected=values["label"], Paths=trace(image),
                    Source=f"{dataset}/test#{index}")


def english():
    # Apache-2.0 fixtures retain the author's pen path and stroke order.
    # The package's old expected string is longer than the recording. Transcribe the actual visible strokes.
    welcome = ("Welcome and thanks for using MyScript Cloud! You are ready to discover an invaluable "
               "companion for the effective use of your digital writing. Make the most of your handwritten notes.")
    for filename, label in (("hello", "hello"), ("helloHowAreYou", "hello how are you?"),
                            ("welcome_en_US", welcome)):
        paths = [list(zip(stroke["x"], stroke["y"])) for stroke in
                 json.loads(read(MYSCRIPT + "inks/" + filename + ".json").decode("utf-8"))]
        min_x = min(x for path in paths for x, _ in path)
        min_y = min(y for path in paths for _, y in path)
        paths = [[[x - min_x, y - min_y] for x, y in path] for path in paths]
        yield dict(Language="English", Expected=label, Paths=paths, Source=f"MyScript/iinkJS/{filename}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    with ThreadPoolExecutor(max_workers=6) as pool:
        future = pool.submit(lambda: list(english()))
        cases = list(pool.map(vietnamese, VIETNAMESE_ROWS)) + future.result()
    args.output.write_text(json.dumps(cases, ensure_ascii=False), encoding="utf-8")
