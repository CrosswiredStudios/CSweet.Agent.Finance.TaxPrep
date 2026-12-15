"""Render an anonymous, fixed Windows OCR test specimen from IRS 2025 W-2 Copy C.

Usage: python scripts/build-linked-specimen.py path/to/fw2--2025.pdf
Source: https://www.irs.gov/pub/irs-prior/fw2--2025.pdf
Requires pypdf, pypdfium2, Pillow and reportlab only for fixture regeneration.
"""
import argparse
import hashlib
import io
from pathlib import Path

from pypdf import PdfReader, PdfWriter
import pypdfium2
from reportlab.pdfgen import canvas

DIGEST = "6a52ad63693de54220a3326b22c4d0fb34f4c25084366537087312975a55ae96"


def render(source):
    raw = source.read_bytes()
    if hashlib.sha256(raw).hexdigest() != DIGEST:
        raise ValueError("Use the reviewed 2025 blank only")
    page = PdfReader(io.BytesIO(raw)).pages[5]
    ink = io.BytesIO()
    sheet = canvas.Canvas(ink, pagesize=(612, 792), invariant=True)
    sheet.setFont("Helvetica-Bold", 10)
    # Box 1, 2, 3, 4, 5, 6, 15, 16 and 17. No real names or identifiers.
    for slot, text in [(8, "120000.00"), (9, "16500.00"), (10, "120000.00"), (11, "7440.00"),
                       (12, "120000.00"), (13, "1740.00"), (31, "CA"), (35, "120000.00"), (37, "1800.00")]:
        x, y, _, _ = map(float, page["/Annots"][slot].get_object()["/Rect"])
        sheet.drawString(x+2, y+2, text)
    sheet.setFillColorRGB(.55, .12, .06)
    sheet.drawString(48, 672, "SYNTHETIC TEST DOCUMENT")
    sheet.drawString(48, 654, "No taxpayer data. Do not file.")
    sheet.save()
    del page["/Annots"]
    page.merge_page(PdfReader(io.BytesIO(ink.getvalue())).pages[0])
    writer = PdfWriter()
    writer.add_page(page)
    output = io.BytesIO()
    writer.write(output)
    with pypdfium2.PdfDocument(output.getvalue()) as pdf:
        return pdf[0].render(scale=2, crop=(24, 380, 24, 22)).to_pil().copy()


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("blank", type=Path)
    args = cli.parse_args()
    fixture = Path(__file__).resolve().parents[1] / "tests/CSweet.Agent.Finance.TaxPrep.Tests/synthetic-wages-linked-2025.png"
    render(args.blank).save(fixture)
