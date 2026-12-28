from __future__ import annotations

import difflib
import hashlib
import json
import math
import re
import uuid
from concurrent.futures import ThreadPoolExecutor
from dataclasses import asdict, dataclass
from datetime import datetime
from pathlib import Path
from typing import Callable, Optional

import numpy as np
import pypdfium2 as pdfium
from PIL import Image, ImageDraw
from pypdf import PdfReader

from .proofs import image_dimensions, motion_label, parse_plan, proof_regions, summarize_proofs
from .evidence import PROOF_REVISION, classify_sampling, measure_angle, measure_brightness
from .card_ids import check_family


LIMITATION = (
    "画面在 RGB 渲染后比较，不能代替印厂的分色、油墨用量、叠印预览或 PDF/X 合规预检。"
    "专色、ICC 和叠印资源检查只反映资源定义，不能证明每个对象的实际印刷结果一致。"
    "转曲文字和扫描稿仍可比较画面，但不能列出文字替换内容。"
)


class Cancelled(Exception):
    pass


@dataclass
class Options:
    dpi: int = 300
    tolerance: int = 4
    min_pixels: int = 2
    pairing: str = "index"
    max_pixels: int = 24000000
    proof: bool = False
    feedback: str = ""

    def validate(self):
        if self.feedback.strip() and not self.proof:
            raise ValueError("反馈清单仅用于效果图模式。")
        if not 72 <= self.dpi <= 1200:
            raise ValueError("分辨率应为 72 至 1200 DPI。")
        if not 0 <= self.tolerance <= 80 or not 1 <= self.min_pixels <= 10000:
            raise ValueError("颜色容差或最小差异像素设置无效。")
        if self.pairing not in ("auto", "index"):
            raise ValueError("页面匹配方式无效。")
        if self.max_pixels < 100000:
            raise ValueError("单页像素上限过小。")


def digest_file(path):
    h = hashlib.sha256()
    with open(path, "rb") as stream:
        for part in iter(lambda: stream.read(1024 * 1024), b""):
            h.update(part)
    return h.hexdigest()


def resolve(value):
    return value.get_object() if hasattr(value, "get_object") else value


def canonical(value, depth=0):
    value = resolve(value)
    if depth > 14:
        raise ValueError("印前资源嵌套过深，无法完整检查。")
    if hasattr(value, "get_data"):
        return {"sha256": hashlib.sha256(value.get_data()).hexdigest(),
                "N": str(value.get("/N", "")),
                "Alternate": canonical(value.get("/Alternate"), depth + 1)}
    if isinstance(value, dict):
        return {str(k): canonical(v, depth + 1) for k, v in sorted(value.items())
                if str(k) not in ("/Length", "/Filter", "/DecodeParms", "/Metadata")}
    if isinstance(value, (list, tuple)):
        return [canonical(v, depth + 1) for v in value]
    if value is None:
        return None
    return str(value)


def prepress_document(reader):
    root = resolve(reader.trailer["/Root"])
    return {"输出意图 / ICC": canonical(root.get("/OutputIntents", []))}


def prepress_page(page):
    info = {}
    for key, label in (("mediabox", "纸张框 MediaBox"), ("cropbox", "显示框 CropBox"),
                       ("trimbox", "裁切框 TrimBox"), ("bleedbox", "出血框 BleedBox"),
                       ("artbox", "作品框 ArtBox")):
        info[label] = [round(float(n), 4) for n in getattr(page, key)]
    info["旋转角度"] = int(page.get("/Rotate", 0)) % 360
    info["页面单位倍率"] = str(page.get("/UserUnit", 1))
    colors, graphics, groups = set(), set(), set()
    seen = set()

    def collect(resources, depth=0):
        resources = resolve(resources)
        if not resources:
            return
        if depth > 30:
            raise ValueError("印前资源层级过深，无法完整检查。")
        ident = id(resources)
        if ident in seen:
            return
        seen.add(ident)
        for cs in resolve(resources.get("/ColorSpace", {})).values():
            colors.add(json.dumps(canonical(cs), ensure_ascii=False, sort_keys=True))
        for gs in resolve(resources.get("/ExtGState", {})).values():
            gs = resolve(gs)
            vals = {k: canonical(gs[k]) for k in ("/OP", "/op", "/OPM", "/CA", "/ca", "/BM", "/SMask") if k in gs}
            if vals:
                graphics.add(json.dumps(vals, ensure_ascii=False, sort_keys=True))
        for obj in resolve(resources.get("/XObject", {})).values():
            obj = resolve(obj)
            if "/ColorSpace" in obj:
                colors.add(json.dumps(canonical(obj["/ColorSpace"]), ensure_ascii=False, sort_keys=True))
            if "/Group" in obj:
                groups.add(json.dumps(canonical(obj["/Group"]), ensure_ascii=False, sort_keys=True))
            if "/Resources" in obj:
                collect(obj["/Resources"], depth + 1)

    collect(page.get("/Resources"))
    if "/Group" in page:
        groups.add(json.dumps(canonical(page["/Group"]), ensure_ascii=False, sort_keys=True))
    info["色彩空间 / 专色 / ICC 资源"] = sorted(colors)
    info["叠印 / 透明度资源"] = sorted(graphics)
    info["透明度组资源"] = sorted(groups)
    return info


def render(page, dpi):
    bitmap = page.render(scale=dpi / 72, draw_annots=True,
                         may_draw_forms=True, fill_color=(255, 255, 255, 255))
    try:
        return bitmap.to_pil().convert("RGB")
    finally:
        bitmap.close()


def load_full_page(document, index):
    page = document[index]
    # Include the full physical sheet, including bleed outside the display CropBox.
    # This changes only the in-memory renderer document, never the source file.
    page.set_cropbox(*page.get_mediabox())
    return page


def page_descriptor(page, thumbnail=True):
    textpage = page.get_textpage()
    try:
        text = textpage.get_text_bounded().replace("\r\n", "\n").replace("\r", "\n")
    finally:
        textpage.close()
    if not thumbnail:
        return {"text": text, "size": tuple(page.get_size())}
    im = render(page, 24)
    # Matching thumbnails are only hints; all paired pages are compared at full resolution.
    im.thumbnail((64, 64))
    thumb = Image.new("RGB", (64, 64), "white")
    thumb.paste(im, ((64 - im.width) // 2, (64 - im.height) // 2))
    return {"text": text, "size": tuple(page.get_size()), "thumb": np.asarray(thumb).copy()}


def page_similarity(a, b):
    visual = max(0., 1. - float(np.abs(a["thumb"].astype(np.int16) - b["thumb"].astype(np.int16)).mean()) / 65.)
    ta, tb = re.sub(r"\s+", "", a["text"]), re.sub(r"\s+", "", b["text"])
    if ta and tb:
        ratio = difflib.SequenceMatcher(None, ta[:10000], tb[:10000]).ratio()
        return 0.65 * ratio + 0.35 * visual
    return visual


def pair_pages(old, new, mode):
    if mode == "index":
        return [(i if i < len(old) else None, i if i < len(new) else None)
                for i in range(max(len(old), len(new)))]
    n, m = len(old), len(new)
    if n * m > 250000:
        raise ValueError("自动匹配最多支持约 500 × 500 页；请改用按页码比较。")
    scores = np.zeros((n + 1, m + 1), dtype=np.float32)
    moves = np.zeros((n + 1, m + 1), dtype=np.uint8)
    gap = 0.48
    scores[:, 0] = np.arange(n + 1) * gap
    scores[0, :] = np.arange(m + 1) * gap
    moves[1:, 0], moves[0, 1:] = 1, 2
    for i in range(1, n + 1):
        for j in range(1, m + 1):
            cost = 1 - page_similarity(old[i - 1], new[j - 1])
            values = (scores[i - 1, j - 1] + cost, scores[i - 1, j] + gap,
                      scores[i, j - 1] + gap)
            move = int(np.argmin(values))
            scores[i, j], moves[i, j] = values[move], move
    pairs, i, j = [], n, m
    while i or j:
        move = moves[i, j]
        if move == 0:
            pairs.append((i - 1, j - 1)); i -= 1; j -= 1
        elif move == 1:
            pairs.append((i - 1, None)); i -= 1
        else:
            pairs.append((None, j - 1)); j -= 1
    return list(reversed(pairs))


def difference_regions(a, b, tolerance, min_pixels):
    """RGB comparison with no blur, resize, erosion, registration or gray conversion."""
    w, h = max(a.width, b.width), max(a.height, b.height)
    ca, cb = Image.new("RGB", (w, h), "white"), Image.new("RGB", (w, h), "white")
    ca.paste(a, (0, 0)); cb.paste(b, (0, 0))
    mask = np.zeros((h, w), dtype=bool)
    aa, bb = np.asarray(ca), np.asarray(cb)
    for y in range(0, h, 128):
        delta = np.abs(aa[y:y+128].astype(np.int16) - bb[y:y+128].astype(np.int16))
        mask[y:y+128] = np.max(delta, axis=2) > tolerance
    total = int(mask.sum())
    # Group occupied small tiles, retaining every above-threshold pixel.
    # No large-area cutoff: a one-character change must remain visible.
    tile = 8
    gh, gw = math.ceil(h / tile), math.ceil(w / tile)
    padded = np.zeros((gh * tile, gw * tile), dtype=bool)
    padded[:h, :w] = mask
    counts = padded.reshape(gh, tile, gw, tile).sum(axis=(1, 3))
    occupied = counts > 0
    regions = []
    for sy, sx in zip(*np.where(occupied)):
        if not occupied[sy, sx]:
            continue
        stack = [(int(sy), int(sx))]
        occupied[sy, sx] = False
        x0 = x1 = int(sx); y0 = y1 = int(sy); count = 0
        while stack:
            y, x = stack.pop()
            count += int(counts[y, x])
            x0, x1, y0, y1 = min(x0, x), max(x1, x), min(y0, y), max(y1, y)
            for ny in range(max(0, y-1), min(gh, y+2)):
                for nx in range(max(0, x-1), min(gw, x+2)):
                    if occupied[ny, nx]:
                        occupied[ny, nx] = False; stack.append((ny, nx))
        if count >= min_pixels:
            # Tight bounds from the actual pixel mask, not the grouping tiles.
            px, py, ex, ey = x0 * tile, y0 * tile, min(w, (x1+1)*tile), min(h, (y1+1)*tile)
            yy, xx = np.where(mask[py:ey, px:ex])
            regions.append({"bbox": [int(px+xx.min()), int(py+yy.min()),
                                      int(px+xx.max()+1), int(py+yy.max()+1)], "pixels": count})
    regions.sort(key=lambda r: (r["bbox"][1] // 20, r["bbox"][0]))
    preview = Image.blend(ca, cb, 0.5)
    # Highlight the actual changed pixels, while retaining the page for context.
    preview_arr = np.asarray(preview).copy()
    preview_arr[mask] = (230, 38, 95)
    return ca, cb, Image.fromarray(preview_arr), regions, total


def text_changes(a, b):
    if a == b:
        return []
    # Long/repetitive paths are compared by line to avoid unbounded quadratic work.
    by_line = max(len(a), len(b)) > 16000
    aa, bb = (a.splitlines(keepends=True), b.splitlines(keepends=True)) if by_line else (a, b)
    changes = []
    for op, i, j, k, l in difflib.SequenceMatcher(None, aa, bb, autojunk=by_line).get_opcodes():
        if op != "equal":
            before, after = "".join(aa[i:j]), "".join(bb[k:l])
            changes.append({"kind": "文字", "title": "文字内容变化", "before": before,
                            "after": after, "bbox": None})
    return changes


def value_changes(a, b, scope="印前"):
    return [{"kind": scope, "title": key, "before": a.get(key), "after": b.get(key), "bbox": None}
            for key in sorted(set(a) | set(b)) if a.get(key) != b.get(key)]


def save_result(result, directory):
    target = Path(directory) / "result.json"
    temp = target.with_suffix(".json.tmp")
    temp.write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
    temp.replace(target)


def _save_png(path, image):
    image.save(path, compress_level=1)
    return digest_file(path)


def compare_pdfs(old_path, new_path, directory, options=None,
                 progress: Optional[Callable] = None, cancelled: Optional[Callable] = None, references=None):
    options = options or Options()
    options.validate()
    plan = parse_plan(options.feedback)
    old_path, new_path, directory = Path(old_path).resolve(), Path(new_path).resolve(), Path(directory).resolve()
    if not old_path.is_file() or not new_path.is_file():
        raise ValueError("请选择存在的两个 PDF 文件。")
    if old_path.suffix.lower() != ".pdf" or new_path.suffix.lower() != ".pdf":
        raise ValueError("此程序仅接受 PDF 文件。")
    if (directory / "result.json").exists():
        raise ValueError("结果目录已包含其他比较，请使用一个新的目录。")
    directory.mkdir(parents=True, exist_ok=True)

    def tick(message, value):
        if cancelled and cancelled():
            raise Cancelled("比较已取消，未完成结果不能作为检查结论。")
        if progress:
            progress(message, value)

    result = {"version": 1, "id": uuid.uuid4().hex,
              "created": datetime.now().astimezone().isoformat(timespec="seconds"),
              "options": asdict(options), "limitations": LIMITATION, "warnings": [], "pages": [],
              "document_changes": [], "complete": False}
    if options.proof:
        result["proof_revision"]=PROOF_REVISION
    if references:
        result["references"] = references
    for role, path in (("old", old_path), ("new", new_path)):
        if cancelled and cancelled():
            raise Cancelled()
        result[role] = {"path": str(path), "name": path.name, "sha256": digest_file(path), "bytes": path.stat().st_size}
    docs, readers = [], []
    writers = ThreadPoolExecutor(max_workers=3) if options.proof else None
    pending = []

    def flush_images():
        for page_item, suffix, job in pending:
            page_item.setdefault("image_hashes", {})[suffix] = job.result()
        pending.clear()
    try:
        for path in (old_path, new_path):
            try:
                reader = PdfReader(str(path), strict=False)
                readers.append(reader)
                if reader.is_encrypted:
                    raise ValueError("文件已加密，请先用 PDF 软件另存为未加密的 PDF。")
                doc = pdfium.PdfDocument(str(path))
                doc.init_forms()
                docs.append(doc)
            except ValueError:
                raise
            except Exception as exc:
                raise ValueError("无法读取 PDF：%s\n%s" % (path.name, exc)) from exc
        if not len(docs[0]) or not len(docs[1]):
            raise ValueError("PDF 没有可比较的页面。")
        if plan and max(plan) > len(docs[0]):
            raise ValueError("反馈中的旧页码 %d 超出总页数 %d，请检查卡号与页码对应关系。" % (max(plan), len(docs[0])))
        descriptors = [[], []]
        num_pages = sum(len(doc) for doc in docs)
        scanned = 0
        for side, doc in enumerate(docs):
            for i in range(len(doc)):
                tick("读取%s：第 %s / %s 页" % ("旧版" if side == 0 else "新版", i+1, len(doc)), scanned / num_pages * 20)
                page = load_full_page(doc, i)
                try:
                    descriptors[side].append(page_descriptor(page, options.pairing == "auto"))
                finally:
                    page.close()
                scanned += 1
        result["document_changes"] = value_changes(prepress_document(readers[0]), prepress_document(readers[1]))
        if len(docs[0]) != len(docs[1]):
            result["document_changes"].insert(0, {"kind": "页数", "title": "总页数变化", "before": len(docs[0]),
                                                   "after": len(docs[1]), "bbox": None})
        if options.pairing == "auto":
            result["warnings"].append("启用了自动页面匹配，请核对每组旧版 / 新版页码。重排页面可能显示为删除与新增。")
        pairs = pair_pages(*descriptors, options.pairing)
        if plan:
            tick("在本地抽查卡号系列与反馈",20)
            def preview(side,index):
                page=load_full_page(docs[side],index)
                try:
                    w,h=page.get_size()
                    return render(page,min(144,72*min(1090/w,577/h)))
                finally:
                    page.close()
            result["code_check"]=check_family(plan,pairs,descriptors,preview)
            tick("核对反馈页码",20)
        for index, (oi, ni) in enumerate(pairs):
            tick("比较第 %s / %s 组页面" % (index+1, len(pairs)), 20 + index / len(pairs) * 77)
            changes = []
            da = descriptors[0][oi] if oi is not None else None
            db = descriptors[1][ni] if ni is not None else None
            sizes = [d["size"] for d in (da, db) if d is not None]
            w, h = max(s[0] for s in sizes), max(s[1] for s in sizes)
            effective_dpi = min(options.dpi, max(1, int(math.sqrt(options.max_pixels / (w*h)) * 72)))
            warning = ""
            if effective_dpi < options.dpi:
                warning = "本组页面过大，实际比较为 %s DPI（请求 %s DPI）；细小变化建议提高像素上限后重查。" % (effective_dpi, options.dpi)
                result["warnings"].append("第 %s 组：%s" % (index+1, warning))
            images = []
            for side, idx in ((0, oi), (1, ni)):
                if idx is None:
                    images.append(Image.new("RGB", (max(1, math.ceil(w*effective_dpi/72)), max(1, math.ceil(h*effective_dpi/72))), "white"))
                else:
                    page = load_full_page(docs[side], idx)
                    try:
                        images.append(render(page, effective_dpi))
                    finally:
                        page.close()
            if options.proof:
                a, b, diff, regions, pixels = proof_regions(*images)
            else:
                a, b, diff, regions, pixels = difference_regions(*images, options.tolerance, options.min_pixels)
            if oi is None or ni is None:
                changes.append({"kind": "页面", "title": "新增页面" if oi is None else "删除页面",
                                "before": oi+1 if oi is not None else None, "after": ni+1 if ni is not None else None,
                                "bbox": [0, 0, a.width, a.height]})
            else:
                for r in regions:
                    title = "画面变化（%s 个像素）" % r["pixels"]
                    if options.proof:
                        title = motion_label(r.get("motion")) or "局部变化 · 约 %s px" % r["pixels"]
                    changes.append({"kind": "画面", "title": title, **r})
                if not options.proof and pixels and not regions:
                    result["warnings"].append("第 %s 组存在 %s 个超过容差的像素，但被最小像素设置过滤；请用严格模式复查。" % (index+1, pixels))
                elif pixels > sum(r["pixels"] for r in regions):
                    result["warnings"].append("第 %s 组有零星像素被最小像素设置过滤。" % (index+1))
                changes.extend(text_changes(da["text"], db["text"]))
                changes.extend(value_changes(prepress_page(readers[0].pages[oi]), prepress_page(readers[1].pages[ni])))
            prefix = "%04d" % (index+1)
            item = {"old_page": oi+1 if oi is not None else None, "new_page": ni+1 if ni is not None else None,
                    "width": a.width, "height": a.height, "dpi": effective_dpi, "changed_pixels": pixels,
                    "changed_ratio": round(pixels / (a.width * a.height), 8), "warning": warning,
                    "images": {s: prefix + "_" + s + ".png" for s in ("old", "new", "diff")}, "changes": changes,
                    "text_layer": [bool(d and d["text"].strip()) for d in (da, db)]}
            # Only PNG encoding runs in parallel. PDFium is kept on the comparison thread.
            flush_images()
            for suffix, im in (("old", a), ("new", b), ("diff", diff)):
                path = directory / item["images"][suffix]
                if writers:
                    pending.append((item, suffix, writers.submit(_save_png, path, im)))
                else:
                    im.save(path, compress_level=6)
            if options.proof and oi is not None and ni is not None:
                item["source_sizes"] = [image_dimensions(readers[0].pages[oi]), image_dimensions(readers[1].pages[ni])]
                classify_sampling(item,a,b)
                measure_angle(item,a,b,diff,plan.get(oi+1))
                measure_brightness(item,a,b,plan.get(oi+1))
            if not any(item["text_layer"]):
                item["warning"] += " 无可提取文字层：本组仍已比较画面；转曲字无法生成文字替换清单。"
            result["pages"].append(item)
        flush_images()
        if options.proof:
            tick("归纳共性区域并对照反馈清单", 97)
            summarize_proofs(result, plan)
        # Detect files being replaced during a run. Never label a mixed snapshot as complete.
        for role, path in (("old", old_path), ("new", new_path)):
            if digest_file(path) != result[role]["sha256"]:
                raise ValueError("比较期间源文件发生变化，请关闭导出任务后重新比较。")
        for idx, change in enumerate(all_changes(result)):
            change["id"], change["review"] = "change-%06d" % idx, "pending"
        tick("正在保存完整结果。", 99)
        result["complete"] = True
        save_result(result, directory)
        if progress:
            progress("比较完成，请逐项复核。", 100)
        return result
    finally:
        if writers:
            writers.shutdown(wait=True)
        for doc in reversed(docs):
            doc.close()
        for reader in readers:
            if hasattr(reader, "close"):
                reader.close()


def all_changes(result):
    yield from result["document_changes"]
    for page in result["pages"]:
        yield from page["changes"]


def summary(result):
    changes = list(all_changes(result))
    return {"pages": len(result["pages"]), "changed_pages": sum(bool(p["changes"]) for p in result["pages"]),
            "changes": len(changes), "pending": sum(c["review"] == "pending" for c in changes),
            "expected": sum(c["review"] == "expected" for c in changes),
            "unexpected": sum(c["review"] == "unexpected" for c in changes)}


def annotated(image, changes, selected=None):
    image = image.copy()
    draw = ImageDraw.Draw(image)
    for change in changes:
        box = change.get("bbox")
        if box:
            color = {"pending": "#f43f5e", "expected": "#10b981", "unexpected": "#f59e0b"}[change["review"]]
            draw.rectangle(box, outline=color, width=5 if change["id"] == selected else 2)
    return image
