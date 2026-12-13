"""Generate a mixed-geometry 100-page fixture or verify the exported PDF."""
import argparse
from io import BytesIO
from pathlib import Path
from random import Random

import pymupdf
from pypdf import PdfReader, PdfWriter
from reportlab.pdfgen import canvas
from reportlab.lib.utils import ImageReader
from PIL import Image


def generate(path, images):
    data = BytesIO()
    pdf = canvas.Canvas(data, pagesize=(600, 820), pageCompression=1)
    random = Random(313)
    rotations = {24: 90, 49: 180, 74: 270, 99: 0}
    for page in range(1, 101):
        if images:
            image = Image.frombytes("RGB", (600, 440), random.randbytes(600 * 440 * 3))
            jpeg = BytesIO()
            image.save(jpeg, "JPEG", quality=90)
            pdf.drawImage(ImageReader(jpeg), 120, 110, width=360, height=145)
        pdf.setFillColorRGB(.1, .15, .18)
        pdf.setFont("Helvetica-Bold", 18)
        pdf.drawCentredString(300, 410, f"Source page {page:03}")
        pdf.setStrokeColorRGB(.3, .5, .6)
        pdf.rect(90, 85, 420, 645)
        if page == 1:
            pdf.linkURL("https://example.com/", (90, 85, 140, 105))
        index = page - 1
        if index == 0 or index in rotations:
            left, bottom, width, height = (0, 0, 600, 820) if index == 0 else (66, 78, 466, 666)
            pdf.setFillColorRGB(0, .2, .95)
            for v in (.3, .6):
                u = .45
                x, y = {0: (u, 1-v), 90: (v, u), 180: (1-u, v), 270: (1-v, 1-u)}[rotations.get(index, 0)]
                pdf.rect(left + x * width - 4, bottom + y * height - 4, 8, 8, fill=1, stroke=0)
        pdf.showPage()
    pdf.save()
    writer = PdfWriter(clone_from=PdfReader(data))
    for index, rotation in rotations.items():
        page = writer.pages[index]
        page.cropbox.lower_left = (66, 78)
        page.cropbox.upper_right = (532, 744)
        page.rotate(rotation)
    with path.open("wb") as output:
        writer.write(output)


def verify(source, exported):
    original = pymupdf.open(source)
    result = pymupdf.open(exported)
    assert len(original) == 100 and len(result) == 102
    marked = {0, 24, 49, 74, 99}
    for index, before in enumerate(original):
        after = result[index + (index >= 50) + (index >= 75)]
        assert before.get_text() == after.get_text(), index
        assert before.rotation == after.rotation and before.cropbox == after.cropbox, index
        assert len(after.get_images()) == len(before.get_images()), index
        for stream in before.get_contents():
            assert original.xref_stream(stream) in [
                result.xref_stream(xref) for xref in after.get_contents()
            ], index
        draws = after.get_drawings()
        if index in marked:
            assert len(draws) == len(before.get_drawings()) + 2, index
            verify_ink(after, draws[-2:])
            if index == 0:
                assert draws[-1]["fill"][1] < .01, "Expected recolored stroke from reopened project"
        else:
            assert before.get_pixmap().samples == after.get_pixmap().samples, index
    assert result[0].get_links()[0]["uri"] == "https://example.com/"
    assert not result[50].get_text() and not result[50].get_images()
    verify_ink(result[50], result[50].get_drawings())
    assert not result[76].get_text() and not result[76].get_drawings()
    print("100 original pages, 95 untouched and pixel-identical, original link intact")
    print("Two inserted A4 pages, vector ink and opacity aligned on all 6 inked pages")


def verify_ink(page, drawings):
    marker, pen = drawings
    assert abs(marker["fill_opacity"] - .6) < .01
    assert pen["fill"][0] > .8
    for item, normalized_y in ((marker, .3), (pen, .6)):
        rect = item["rect"] * page.rotation_matrix
        assert abs((rect.y0 + rect.y1) / 2 - page.rect.height * normalized_y) < 4, (page.number, rect)
        assert abs(rect.x0 - page.rect.width * .2) < 14, (page.number, rect)
        assert abs(rect.x1 - page.rect.width * .7) < 14, (page.number, rect)


def verify_summary(path):
    summary = pymupdf.open(path)
    labels = [line for page in summary for line in page.get_text().splitlines()]
    expected = [1, 25, 50, 51, 76, 102]
    assert labels == [f"Trang {index}" for index in expected for _ in range(2)], labels
    outlines = [entry[1] for entry in summary.get_toc()]
    assert [int(label.split()[1]) for label in outlines] == [
        index for index in expected for _ in range(2)
    ], outlines
    assert len(summary) < len(expected)
    ink = [draw for page in summary for draw in page.get_drawings() if draw["fill"]]
    assert len(ink) == 12, len(ink)
    assert sum(abs(draw["fill_opacity"] - .6) < .01 for draw in ink) == 6
    images = [img for page in summary for img in page.get_image_info()]
    assert len(images) == 10, len(images)
    # Every background crop should contain source content, including the rotated fixture pages.
    for xref in {item[0] for page in summary for item in page.get_images()}:
        image = Image.open(BytesIO(summary.extract_image(xref)["image"])).convert("RGB")
        center = image.crop((image.width * .4, 0, image.width * .6, image.height))
        samples = center.tobytes()
        assert any(b > 160 and r < 60 and g < 120 for r, g, b in zip(samples[::3], samples[1::3], samples[2::3])), xref
    for page in summary:
        assert page.get_pixmap().width > 0
    long_path = path.with_suffix("").with_suffix(".summary-long.pdf")
    with pymupdf.open(long_path) as long_summary:
        assert len(long_summary) > 1
        assert [line for page in long_summary for line in page.get_text().splitlines()] == [
            f"Trang {index}" for index in range(1, 31)
        ]
    print("Summary preserves project page order, includes inserted inked page, skips unmarked pages")
    print("Five source-page backgrounds, six vector highlights at 60% opacity and six vector pen strokes")
    print("Thirty annotation blocks retain their order across summary sheets")


def verify_layers(source, exported):
    def colored(draw, color):
        fill = draw["fill"]
        return fill is not None and all(abs(a - b / 255) < .005 for a, b in zip(fill, color))

    visible, hidden = (15, 184, 59), (204, 26, 199)
    with pymupdf.open(source) as original, pymupdf.open(exported) as result:
        assert len(original) == len(result) == 100
        for index, before in enumerate(original):
            after = result[index]
            assert before.get_text() == after.get_text()
            assert before.rotation == after.rotation and before.cropbox == after.cropbox
            assert {original.xref_stream(xref) for xref in before.get_contents()} <= {
                result.xref_stream(xref) for xref in after.get_contents()
            }
            drawings = after.get_drawings()
            assert sum(colored(draw, visible) for draw in drawings) == (index in (0, 99)), index
            assert not any(colored(draw, hidden) for draw in drawings), index
    with pymupdf.open(exported.with_suffix(".summary.pdf")) as summary:
        assert [line for page in summary for line in page.get_text().splitlines()] == ["Trang 1", "Trang 100"]
        drawings = [draw for page in summary for draw in page.get_drawings()]
        assert sum(colored(draw, visible) for draw in drawings) == 2
        assert not any(colored(draw, hidden) for draw in drawings)
    print("100 original pages and source streams retained; visible layer on pages 1 and 100")
    print("Hidden-layer paths excluded from the annotated PDF and its summary")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("source", type=Path)
    parser.add_argument("exported", nargs="?", type=Path)
    parser.add_argument("--images", action="store_true")
    parser.add_argument("--summary", type=Path)
    parser.add_argument("--layers", action="store_true")
    arguments = parser.parse_args()
    if arguments.exported is None:
        generate(arguments.source, arguments.images)
    elif arguments.layers:
        verify_layers(arguments.source, arguments.exported)
    else:
        verify(arguments.source, arguments.exported)
    if arguments.summary:
        verify_summary(arguments.summary)
