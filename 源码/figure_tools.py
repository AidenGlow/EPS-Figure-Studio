# SPDX-License-Identifier: AGPL-3.0-only
# Copyright (C) 2026 AidenGlow
"""Local PDF/SVG operations for the Windows reader."""
import base64
import math
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

import pymupdf as pdf


def length(value, default):
    match = re.fullmatch(r"\s*([+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?)\s*(px|pt|pc|in|cm|mm|q)?\s*", value or "")
    if not match:
        return default
    factors = {"px": .75, "pt": 1, "pc": 12, "in": 72, "cm": 72 / 2.54, "mm": 72 / 25.4, "q": 72 / 101.6}
    return float(match[1]) * factors[match[2] or "px"]


def read_svg():
    xml = Path("source.svg").read_bytes()
    if b"<!ENTITY" in xml.upper():
        raise ValueError("SVG 含有外部或自定义实体，请先将图片嵌入 SVG。")
    root = ET.fromstring(xml)
    if root.tag.split("}")[-1] != "svg":
        raise ValueError("SVG 文档缺少根元素。")
    for element in root.iter():
        for key, value in element.attrib.items():
            if key.split("}")[-1] == "href" and element.tag.split("}")[-1] in ("image", "use"):
                if not value.lstrip().lower().startswith(("#", "data:image/")):
                    raise ValueError("请先将外部图片嵌入 SVG，再打开文件。")
    view = [float(n) for n in root.get("viewBox", "").replace(",", " ").split()]
    w = length(root.get("width"), None)
    h = length(root.get("height"), None)
    if len(view) == 4 and min(view[2:]) > 0:
        w = w or (h * view[2] / view[3] if h else view[2] * .75)
        h = h or w * view[3] / view[2]
    else:
        w, h = w or 225, h or 112.5
        root.set("viewBox", f"0 0 {w / .75} {h / .75}")
    if not (0 < w <= 1e6 and 0 < h <= 1e6):
        raise ValueError("SVG 画布尺寸无效。")
    # MuPDF's SVG viewport is measured in points. Keep user units in the viewBox.
    root.set("width", str(w))
    root.set("height", str(h))
    ET.register_namespace("", "http://www.w3.org/2000/svg")
    ET.register_namespace("xlink", "http://www.w3.org/1999/xlink")
    with pdf.open(stream=ET.tostring(root, encoding="utf-8"), filetype="svg") as svg:
        return pdf.open(stream=svg.convert_to_pdf(), filetype="pdf")


def prepare(kind):
    with read_svg() if kind == "svg" else pdf.open("source.pdf") as doc:
        if doc.needs_pass:
            raise ValueError("请先解锁加密的 PDF。")
        if not doc.page_count:
            raise ValueError("文件中没有可读取的页面。")
        count = doc.page_count
        if count > 1:
            doc.select([0])
        doc.bake()
        page = doc[0]
        if page.rotation:
            page.remove_rotation()
        rect = page.rect
        if not (0 < rect.width <= 1e6 and 0 < rect.height <= 1e6):
            raise ValueError("页面尺寸超出范围。")
        doc.save("page.pdf", garbage=1)
        Path("size.txt").write_text(f"{rect.width} {rect.height} {count}", encoding="ascii")


def layout(x, y, width, height, scale):
    with pdf.open("page.pdf") as src, pdf.open() as out:
        page = out.new_page(width=width * scale, height=height * scale)
        clip = pdf.Rect(x, y, x + width, y + height) & src[0].rect
        if not clip.is_empty and src[0].get_contents():
            target = pdf.Rect(0, 0, clip.width * scale, clip.height * scale)
            target += ((clip.x0 - x) * scale, (clip.y0 - y) * scale) * 2
            page.show_pdf_page(target, src, 0, clip=clip, keep_proportion=False)
        out.save("output.pdf", garbage=3, deflate=True)


def bitmap(width, height, pad=0):
    with pdf.open() as out:
        page = out.new_page(width=width, height=height)
        page.insert_image(pdf.Rect(pad, pad, width - pad, height - pad), filename="pixels.png", keep_proportion=False)
        out.save("output.pdf", deflate=True)


def vector_svg():
    with pdf.open("export.pdf") as doc:
        svg = doc[0].get_svg_image(text_as_path=True)
    # MuPDF writes dimensions in points, but unqualified SVG lengths mean CSS px.
    header, rest = svg.split(">", 1)
    header = re.sub(r' (width|height)="([0-9.eE+-]+)"', r' \1="\2pt"', header)
    Path("output.svg").write_text(header + ">" + rest, encoding="utf-8")


def bitmap_svg(width, height, pad):
    # Keep the original pixel grid, alpha channel and exact print dimensions.
    with open("output.svg", "wb") as out, open("pixels.png", "rb") as src:
        out.write((f'<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" '
                   f'width="{width}pt" height="{height}pt" viewBox="0 0 {width} {height}">'
                   f'<image x="{pad}" y="{pad}" width="{width - 2*pad}" height="{height - 2*pad}" '
                   'preserveAspectRatio="none" xlink:href="data:image/png;base64,').encode("ascii"))
        while block := src.read(3 * 65536):
            out.write(base64.b64encode(block))
        out.write(b'"/></svg>')


def image_stats(page, images):
    # Union of visible image bounding rectangles on a small grid, excluding overlap.
    grid = 256
    coverage = bytearray(grid * grid)
    densities = []
    colors = set()
    for image in images:
        rect = pdf.Rect(image["bbox"]) * page.rotation_matrix & page.rect
        if rect.is_empty or not rect.is_valid:
            continue
        a, b, c, d = image["transform"][:4]
        if math.hypot(a, b) and math.hypot(c, d):
            densities.append((rect.get_area(), min(image["width"] * 72 / math.hypot(a, b),
                                                   image["height"] * 72 / math.hypot(c, d))))
        colors.add(str(image.get("cs-name") or "未知色彩空间"))
        x0, y0, x1, y1 = (round(v * grid / size) for v, size in zip(
            rect, (page.rect.width, page.rect.height) * 2))
        for y in range(y0, y1):
            coverage[y * grid + x0:y * grid + x1] = b"\1" * (x1 - x0)
    if not densities:
        resolution = "无可测位图"
    elif len(densities) == 1:
        resolution = f"约 {densities[0][1]:.0f} DPI"
    else:
        largest = max(densities, key=lambda t: t[0])[1]
        lowest = min(d for _, d in densities)
        resolution = f"最大面积位图约 {largest:.0f} DPI · 最低约 {lowest:.0f} DPI"
    return sum(coverage) * 100 / grid ** 2, resolution, colors, min((d for _, d in densities), default=None)


def rescaled_fonts(page):
    # Match a unique source font by its bounds. Only compensate a verified
    # power-of-ten matrix change, never all Type 3 fonts on the page.
    source = Path("type3-boxes.txt")
    scales = {}
    if not source.exists():
        return scales
    boxes = {}
    for line in source.read_text(encoding="utf-8-sig").splitlines():
        scale, *bbox = line.split()
        boxes.setdefault(tuple(bbox), []).append(scale)
    if not boxes:
        return scales
    for xref, _, kind, *_ in page.get_fonts():
        if kind != "Type3" or not xref:
            continue
        matrix = page.parent.xref_get_key(xref, "FontMatrix")[1].strip("[]").split()
        bbox = page.parent.xref_get_key(xref, "FontBBox")[1].strip("[]").split()
        matches = boxes.get(tuple(bbox), [])
        if len(matrix) != 6 or len(matches) != 1:
            continue
        try:
            a, b, c, d, _, _ = map(float, matrix)
            ratio = a / float(matches[0])
        except (ValueError, ZeroDivisionError):
            continue
        if a == d and not b and not c:
            for factor in (.01, .1, 10, 100):
                if abs(ratio / factor - 1) < .0001:
                    scales[f"Type3 ({xref} 0 R)"] = factor
    return scales


def inspect():
    with pdf.open("page.pdf") as doc:
        page = doc[0]
        has_paths = False
        line = None
        text = [span for span in page.get_texttrace() if span["type"] != 3 and span["chars"]]
        scaled = rescaled_fonts(page)
        for span in text:
            if span["font"] in scaled:
                span["size"] *= scaled[span["font"]]
        images = page.get_image_info()
        coverage, dpi, colors, density = image_stats(page, images)
        # Keep the smallest objects when complex plots exceed the overlay budget.
        import heapq
        w, h = page.rect.width, page.rect.height
        rotation = page.rotation_matrix
        with open("regions.tsv", "w", encoding="utf-8") as out:
            if density is not None:
                print("D", density*w/72, sep="\t", file=out)

            def objects(items, size_key, bounds_key):
                for item in items:
                    size = item.get(size_key)
                    if size is None or size < 0 or not math.isfinite(size):
                        continue
                    if size_key == "width" and "s" not in item["type"]:
                        continue
                    if size_key == "size" and (not size or not item.get("opacity", 1)):
                        continue
                    # Transform endpoints explicitly, including zero-height lines.
                    x, y, u, v = item[bounds_key]
                    a = pdf.Point(x, y) * rotation
                    b = pdf.Point(u, v) * rotation
                    l, t = max(0, min(a.x,b.x)), max(0, min(a.y,b.y))
                    r, bot = min(w, max(a.x,b.x)), min(h, max(a.y,b.y))
                    if r >= l and bot >= t:
                        yield size/w, l/w, t/h, (r-l)/w, (bot-t)/h

            targets = Path("substitutions.txt")
            if targets.exists():
                names = set(targets.read_text(encoding="utf-8-sig").splitlines())
                affected = (s for s in text if s["font"].split("+")[-1] in names)
                for i, (ratio, x, y, dx, dy) in enumerate(objects(affected, "size", "bbox")):
                    if i == 256:
                        print("P", file=out)
                        break
                    print("F", x, y, dx, dy, ratio, sep="\t", file=out)

            # Discard each path's control points after extracting its bounds.
            # Keep the same ordering and 2048-region limit as the text audit.
            thin = []
            def visit(drawing):
                nonlocal line, has_paths
                has_paths = True
                for component in ("fill", "color"):
                    color = drawing.get(component)
                    if color:
                        colors.add({1: "Gray", 3: "RGB", 4: "CMYK"}.get(len(color), "其他"))
                width = drawing.get("width")
                if width is None or "s" not in drawing["type"] or not math.isfinite(width) or width < 0:
                    return
                if line is None or width < line:
                    line = width
                if len(thin) == 2049 and width / w > -thin[0][0]:
                    return
                for ratio, x, y, dx, dy in objects((drawing,), "width", "rect"):
                    key = (-ratio, -x, -y, -dx, -dy)
                    if len(thin) < 2049:
                        heapq.heappush(thin, key)
                    else:
                        heapq.heappushpop(thin, key)

            page.get_cdrawings(callback=visit)
            strokes = ((-r, -x, -y, -dx, -dy) for r, x, y, dx, dy in thin)
            for kind, records in (("T", objects(text, "size", "bbox")), ("L", strokes)):
                regions = heapq.nsmallest(2049, records)
                if len(regions) > 2048:
                    print("P", file=out)
                for ratio, x, y, dx, dy in regions[:2048]:
                    print(kind, x, y, dx, dy, ratio, sep="\t", file=out)
        for span in text:
            colors.add({1: "Gray", 3: "RGB", 4: "CMYK"}.get(span.get("colorspace"), "其他"))
        fonts = {f[0]: f for f in page.get_fonts(full=True)}
        missing = sorted({f[3] for f in fonts.values() if f[1] == "n/a" and f[2] != "Type3"})
        size = min((s["size"] for s in text if s["size"] > 0), default=None)
        vector = bool(has_paths or text or any(t[0] == "fill-shade" for t in page.get_bboxlog()))
        kind = ("矢量与位图混合" if vector else "位图内容") if images else ("矢量内容" if vector else "未检测到绘图对象")
        stats = [
            ("图像构成", kind),
            ("位图覆盖", f"约 {coverage:.1f}% · {len(images)} 个图像对象"),
            ("位图有效分辨率", dpi),
            ("字体资源", (f"共 {len(fonts)} 项，未嵌入或未知 " + "、".join(missing[:6])) if missing else
             (f"{len(fonts)} 项已嵌入或内置字形" if fonts else "未检测到字体资源")),
            ("最小字号", f"约 {size:.2f} pt" if size else "无可测文字，可能已转曲"),
            ("最细描边", ("发丝线（0 pt）" if line == 0 else f"约 {line:.3g} pt") if line is not None else "无可测描边"),
            ("解析色彩", " / ".join(sorted(colors)) or "未知"),
        ]
        Path("stats.txt").write_text("\n".join(k + "\t" + " ".join(v.split()) for k, v in stats), encoding="utf-8")


def raster(width, height, dpi, alpha, placed):
    """Use the tile matrix for the overview, comparison and PNG export."""
    if not (0 < width <= 32767 and 0 < height <= 32767 and width * height <= 120000000):
        raise ValueError("Invalid raster size")
    with pdf.open("output.pdf" if placed else "page.pdf") as doc:
        page = doc[0]
        matrix = pdf.Matrix(width / page.rect.width, height / page.rect.height)
        pix = page.get_pixmap(matrix=matrix, colorspace=pdf.csRGB, alpha=bool(alpha))
        if pix.width < width or pix.height < height:
            raise ValueError("Incomplete page")
        if (pix.width, pix.height) != (width, height):
            # MuPDF may round the transformed right/bottom edge up by one.
            exact = pdf.Pixmap(pdf.csRGB, pdf.IRect(0, 0, width, height), alpha)
            exact.copy(pix, exact.irect)
            pix = exact
        pix.set_dpi(dpi, dpi)
        pix.save("render.png")


def serve_tiles():
    """One prepared page per reader. Binary responses never include file paths."""
    output = sys.stdout.buffer
    pdf.TOOLS.mupdf_display_errors(False)
    pdf.TOOLS.mupdf_display_warnings(False)
    with pdf.open("page.pdf") as doc:
        page = doc[0]
        rect = page.rect
        for index, request in enumerate(sys.stdin.buffer, 1):
            w, h, x, y, tw, th = map(int, request.split())
            if not (0 < w <= 1000000 and 0 < h <= 1000000 and 0 < tw <= 1024 and
                    0 < th <= 1024 and 0 <= x <= w - tw and 0 <= y <= h - th):
                raise ValueError("Invalid tile bounds")
            sx, sy = w / rect.width, h / rect.height
            # Clip in page space, but keep exactly the same matrix on all tiles.
            guard = 16
            clip = pdf.Rect((x-guard)/sx, (y-guard)/sy, (x+tw+guard)/sx, (y+th+guard)/sy)
            pix = page.get_pixmap(matrix=pdf.Matrix(sx, sy), clip=clip, colorspace=pdf.csRGB, alpha=False)
            if pix.x > x or pix.y > y or pix.x + pix.width < x+tw or pix.y + pix.height < y+th:
                raise ValueError("Incomplete viewport")
            offset = (y-pix.y)*pix.stride + (x-pix.x)*3
            samples = pix.samples_mv
            output.write(b"TILE")
            for row in range(th):
                output.write(samples[offset:offset+tw*3])
                offset += pix.stride
            output.flush()
            del samples, pix
            if index % 12 == 0:
                pdf.TOOLS.store_shrink(50)


if __name__ == "__main__":
    try:
        cmd, *args = sys.argv[1:]
        if cmd == "prepare":
            prepare(args[0])
        elif cmd in ("extract", "split"):
            with pdf.open("source.pdf") as doc:
                if doc.needs_pass:
                    raise ValueError("无法读取加密 PDF。")
                pages = range(len(doc)) if cmd == "split" else [int(args[0])]
                for index in pages:
                    if not 0 <= index < len(doc):
                        raise ValueError("PDF 页码超出范围。")
                    with pdf.open() as output:
                        output.insert_pdf(doc, from_page=index, to_page=index)
                        output.save(f"page-{index+1:04d}.pdf", garbage=3, deflate=True)
        elif cmd == "layout":
            layout(*map(float, args))
        elif cmd == "bitmap":
            bitmap(*map(float, args))
        elif cmd == "svg":
            vector_svg()
        elif cmd == "bitmap-svg":
            bitmap_svg(*map(float, args))
        elif cmd == "inspect":
            inspect()
        elif cmd == "raster":
            raster(*map(int, args))
        elif cmd == "tiles":
            serve_tiles()
        else:
            raise ValueError("未知图片操作。")
    except Exception as exc:
        Path("error.txt").write_text(str(exc)[:600], encoding="utf-8")
        sys.exit(1)
