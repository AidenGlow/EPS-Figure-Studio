# SPDX-License-Identifier: AGPL-3.0-only
"""Create public regression fixtures in a new folder using only PyMuPDF."""
import sys
from pathlib import Path
import pymupdf as pdf

out = Path(sys.argv[1])
out.mkdir()
for name, width in [('left', 128), ('right', 128), ('wide', 132)]:
    pix = pdf.Pixmap(pdf.csRGB, pdf.IRect(0, 0, width, 80), 1)
    pix.clear_with(255)
    for x, delta in zip([1, 2, 3, 77], [1, 10, 30, 31]):
        pix.set_pixel(x, 32, (100 + (delta if name == 'right' else 0), 100, 100, 255))
    pix.set_pixel(79, 33, (0, 0, 0, 240 if name == 'right' else 255))
    pix.set_dpi(96, 96)
    pix.save(out / (name+'.png'))

# Vector title, raster legend and a vector rule, on a 127 mm page.
with pdf.open() as fragment:
    p = fragment.new_page(width=145, height=20)
    p.insert_text((4, 14), "Frequency response", fontsize=6, fontname="helv")
    legend = p.get_pixmap(dpi=576).tobytes("png")
with pdf.open() as doc:
    p = doc.new_page(width=360, height=144)
    p.insert_text((15, 30), "Measured amplitude", fontsize=10, fontname="helv")
    p.draw_line((15, 60), (320, 60), width=.4)
    doc.save(out/"objects.pdf")
    p.insert_image(pdf.Rect(10, 88, 155, 108), stream=legend)
    doc.save(out/"mixed.pdf")
