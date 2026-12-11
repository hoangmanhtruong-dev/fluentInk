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
        pdf.showPage()
    pdf.save()
    writer = PdfWriter(clone_from=PdfReader(data))
    for index, rotation in {24: 90, 49: 180, 74: 270, 99: 0}.items():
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


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("source", type=Path)
    parser.add_argument("exported", nargs="?", type=Path)
    parser.add_argument("--images", action="store_true")
    arguments = parser.parse_args()
    if arguments.exported is None:
        generate(arguments.source, arguments.images)
    else:
        verify(arguments.source, arguments.exported)
