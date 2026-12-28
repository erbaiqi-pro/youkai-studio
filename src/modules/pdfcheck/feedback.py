"""Translate a local feedback sheet into the editable page plan."""
from __future__ import annotations

import csv
import io
import re
from pathlib import Path

from PIL import Image, ImageGrab, ImageOps


def screenshot_image(source):
    """Freeze the pixels for preview and recognition, without a temporary file."""
    if not isinstance(source, Image.Image):
        with Image.open(source) as image:
            return screenshot_image(image)
    image = ImageOps.exif_transpose(source)
    if "A" in image.getbands() or "transparency" in image.info:
        rgba = image.convert("RGBA")
        page = Image.new("RGB", rgba.size, "white")
        page.paste(rgba, mask=rgba.getchannel("A"))
        return page
    return image if image.mode == "RGB" else image.convert("RGB")


def clipboard_screenshot():
    """Read only on an explicit paste. Pillow returns paths for Explorer copies."""
    content = ImageGrab.grabclipboard()
    if isinstance(content, Image.Image):
        with content:
            return screenshot_image(content)
    if isinstance(content, list) and content:
        if len(content) != 1:
            raise ValueError("请一次粘贴一张截图，可分次追加。")
        path = Path(content[0])
        if path.suffix.lower() in (".png", ".jpg", ".jpeg", ".webp", ".bmp"):
            return screenshot_image(path)
    raise ValueError("剪贴板里没有图片。请先截图或复制一张图片。")


def ruled_rows(image, count):
    """Return pixel spans, None for free-form input, [] for an ambiguous grid.

    Table rows may have very different heights. Require long, continuous
    horizontal rules and vertical separators, and never guess a missing row.
    """
    if count<2 or image.width<80 or image.height<24:
        return None
    import numpy as np
    import cv2
    gray=np.asarray(image.convert("L"))
    dark=(gray<170).astype(np.uint8)
    lines=cv2.morphologyEx(dark,cv2.MORPH_OPEN,np.ones((1,max(20,image.width//3)),np.uint8))
    ys=np.flatnonzero(lines.mean(axis=1)>.48)
    if len(ys)<2 or np.sum(dark.mean(axis=0)>.65)<2:
        return None
    cuts=[int(group.mean()) for group in np.split(ys,np.flatnonzero(np.diff(ys)>2)+1)]
    if len(cuts)<2:
        return None
    if cuts[0]>=10:
        cuts.insert(0,0)
    if image.height-cuts[-1]>=10:
        cuts.append(image.height)
    spans=[(a,b) for a,b in zip(cuts,cuts[1:]) if b-a>=8]
    if len(spans)==count:
        return spans
    # A header is commonly followed by merged date/department cells.
    # Only skip it if the separator clearly changes in width.
    if len(spans)==count+1:
        a,b=spans[0]
        borders=[int(lines[max(0,y-2):y+3].sum(1).max()) for y in cuts[1:-1]]
        if len(borders)>=2 and borders[0]>1.1*np.median(borders[1:]):
            return spans[1:]
    return []


def table_text(rows):
    key = desc = remark = None
    lines = []
    for n, values in enumerate(rows, 1):
        cells = [" ".join(str(v).split()) if v is not None else "" for v in values]
        if not any(cells):
            continue
        if key is None:
            def find(names):
                return next((cells.index(name) for name in names if name in cells), None)
            key = find(("旧版页码", "旧页", "页码", "卡号"))
            desc = find(("问题描述", "修改要求", "反馈", "修改内容", "问题"))
            remark = find(("备注", "说明"))
            if desc is None:
                key = None
            continue
        def cell(i):
            return cells[i] if i is not None and i < len(cells) else ""
        code, text = cell(key), cell(desc)
        note = cell(remark)
        # A late decision can live in an unnamed cell outside the main table.
        lock = any(re.search("已确认不改|已确认不修改|^不修改$|^锁定$", v) for v in cells)
        if not code and not text and not note and not lock:
            continue
        if not code or not (text or note or lock):
            raise ValueError("反馈表第 %d 行缺页码、卡号或描述。可手工粘贴要核对的两列。" % n)
        detail = " ".join(v for v in (text, note) if v)
        if lock and "已确认不修改" not in detail:
            detail += " 已确认不修改"
        lines.append(code + "\t" + detail.strip())
    if not lines:
        raise ValueError("请在工作表中提供“卡号”或“旧版页码”以及“问题描述”表头和内容。")
    return "\n".join(lines)


def read_feedback(path):
    path = Path(path)
    if path.suffix.lower() == ".xlsx":
        from openpyxl import load_workbook
        book = load_workbook(path, read_only=True, data_only=True, keep_links=False)
        try:
            return table_text(book.active.iter_rows(values_only=True))
        finally:
            book.close()
    text = path.read_text(encoding="utf-8-sig")
    if path.suffix.lower() in (".csv", ".tsv"):
        rows = list(csv.reader(text.splitlines(keepends=True), delimiter="," if path.suffix.lower()==".csv" else "\t"))
        if any(set(row) & {"旧版页码", "旧页", "页码", "卡号"} for row in rows[:20]):
            return table_text(rows)
    return text


def sheet_references(path):
    """Embedded images anchored on a feedback row. Never follow links or formulas."""
    if Path(path).suffix.lower() != ".xlsx":
        return {}
    from openpyxl import load_workbook
    from PIL import Image
    from .review import picture
    book = load_workbook(path, data_only=True, keep_links=False)
    refs = {}
    try:
        sheet = book.active
        for n, values in enumerate(sheet.iter_rows(values_only=True), 1):
            headers = [str(v).strip() for v in values]
            key = next((headers.index(k)+1 for k in ("旧版页码","旧页","页码","卡号") if k in headers), None)
            if key and set(headers).intersection(("问题描述","修改要求","反馈","修改内容","问题")):
                break
        else:
            return {}
        for item in sheet._images:
            anchor = getattr(item.anchor, "_from", None)
            if not anchor or anchor.row < n or anchor.col >= len(headers):
                continue
            title = headers[anchor.col]
            if title not in ("图片","原图","参考图","改后修图","修图","修改后","效果图","改后图","备注"):
                continue
            code = str(sheet.cell(anchor.row+1, key).value or "").strip()
            if code:
                with Image.open(io.BytesIO(item._data())) as img:
                    refs.setdefault(code, []).append({"label":title, "image":picture(img, 768)})
        return refs
    finally:
        book.close()
