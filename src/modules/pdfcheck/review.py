"""Shared evidence, display and cache rules for the desktop and the PDF renderer."""
from __future__ import annotations

from dataclasses import asdict
import base64
import io
import json
from pathlib import Path
import re

from PIL import Image, ImageOps

from .core import digest_file, all_changes
from .proofs import PRIORITY
from .evidence import PROOF_REVISION


def local_file(directory, name):
    root = Path(directory).resolve()
    if not isinstance(name, str) or not re.fullmatch(r"\d{4,}_(old|new|diff)\.png", name):
        raise ValueError("结果图片名无效，请重新核对。")
    path = (root/name).resolve()
    if path.parent != root or not path.is_file():
        raise ValueError("结果图片丢失或路径无效，请保留完整结果目录。")
    return path


def read_result(directory, verify=False):
    directory = Path(directory)
    data = json.loads((directory/"result.json").read_text(encoding="utf-8"))
    if data.get("version") != 1 or not data.get("complete") or not data.get("pages"):
        raise ValueError("此文件不是完整的比较结果。")
    for c in all_changes(data):
        if c["review"] not in ("pending","expected","unexpected"):
            raise ValueError("复核状态无效。")
    for i, p in enumerate(data["pages"], 1):
        for side in ("old","new","diff"):
            name = p["images"][side]
            if name != "%04d_%s.png" % (i, side):
                raise ValueError("结果图片与页面不匹配。")
            file = local_file(directory, name)
            if verify and digest_file(file) != p.get("image_hashes", {}).get(side):
                raise ValueError("图片校验失败，请重新比较。")
    return data


def find_comparison(parent, old, new, options, refs, cancel):
    """Reuse only a complete, verified snapshot with identical inputs and feedback."""
    if not options.proof or not Path(parent).is_dir():
        return None
    fingerprints = [digest_file(p) for p in (old, new)]
    paths = [str(Path(f).resolve()) for f in (old, new)]
    for file in sorted(Path(parent).glob("*/result.json"), reverse=True)[:60]:
        if cancel():
            return None
        try:
            if file.resolve().parent.parent != Path(parent).resolve():
                continue
            r = json.loads(file.read_text(encoding="utf8"))
            if r.get("proof_revision")!=PROOF_REVISION:
                continue
            if not r.get("complete") or r.get("options") != asdict(options) or r.get("references", {}) != refs:
                continue
            if [r[k]["sha256"] for k in ("old","new")] != fingerprints:
                continue
            if [r[k]["path"] for k in ("old","new")] != paths:
                continue
            verified = read_result(file.parent, verify=True)
            if verified == r and fingerprints == [digest_file(f) for f in (old,new)]:
                return verified, file.parent
        except (OSError, ValueError, KeyError, TypeError, AttributeError):
            continue
    return None


def picture(im, edge=1050, quality=88):
    im = ImageOps.exif_transpose(im)
    im.thumbnail((edge, edge), Image.Resampling.LANCZOS)
    if "A" in im.getbands():
        flat = Image.new("RGB", im.size, "white")
        flat.paste(im, mask=im.getchannel("A"))
        im = flat
    buf = io.BytesIO()
    im.convert("RGB").save(buf, format="JPEG", quality=quality, subsampling=0)
    return "data:image/jpeg;base64," + base64.b64encode(buf.getvalue()).decode("ascii")


def reference_uri(uri):
    if not isinstance(uri, str) or len(uri) > 6000000 or not re.fullmatch(r"data:image/jpeg;base64,[A-Za-z0-9+/]+={0,2}", uri):
        raise ValueError("参考图无效，请重新导入。")
    return uri


def local_changes(page):
    return [c for c in page["changes"] if not c.get("common") and c["kind"] != "反馈"]


def spot_pages(result):
    return set(map(int,re.findall(r"(?<!\d)0\d{2,4}(?!\d)",result.get("global_note",""))))


def shared_area(page):
    """Largest compact recurring change. This is a sample, not a semantic label."""
    w,h = page["width"],page["height"]
    boxes = [c["bbox"] for c in page["changes"] if c.get("common") and c.get("bbox")]
    boxes = [b for b in boxes if b[2]-b[0] < w*.45 and b[3]-b[1] < h*.45]
    return max(boxes,key=lambda b:(b[2]-b[0])*(b[3]-b[1]),default=None)


def focus_area(page, only=None):
    """Expand around the full cluster for context. No project-specific coordinates."""
    w,h = page["width"],page["height"]
    boxes = [only] if only else [c["bbox"] for c in local_changes(page) if c.get("bbox")]
    if not boxes:
        return (0,0,w,h)
    x0, y0, x1, y1 = zip(*boxes)
    left, top, right, bottom = min(x0), min(y0), max(x1), max(y1)
    pad = int(max(min(w,h)*.035, min(max(right-left,bottom-top)*.22,min(w,h)*.085)))
    if not only and re.search("放大|比例|缩小", (page.get("feedback") or {}).get("note","")):
        pad = max(pad, int(.14*min(w,h)))
    return (max(0,left-pad), max(0,top-pad), min(w,right+pad), min(h,bottom+pad))


def evidence_area(page):
    """Show the dominant panel at a readable size in the printed proof.

    Full-page evidence and the crops used by AI keep all panels. If equally
    important changes appear in separate columns, keep both here as well.
    """
    w,h=page["width"],page["height"]
    edits=sorted((c for c in local_changes(page) if c["kind"]=="画面" and c.get("bbox")),
                 key=lambda c:c["bbox"][0])
    if not edits or w<=h:
        return focus_area(page)
    panels=[]
    right=0
    for c in edits:
        x,_,r,_=c["bbox"]
        if not panels or x-right>.07*w:
            panels.append([])
        panels[-1].append(c)
        right=max(right,r)
    def weight(group):
        return sum(c.get("pixels",0) for c in group)
    main=max(panels,key=weight)
    if weight(main)<=.58*weight(edits):
        return focus_area(page)
    if page.get("tone") and any(c["bbox"]==page["tone"]["bbox"] for c in main):
        main=[c for c in main if c["bbox"]==page["tone"]["bbox"]]
    l,t,r,b=focus_area(dict(page,changes=main))
    if len(panels)>1 and b-t>.6*h:
        # Keep page furniture out of a tall panel without cutting into evidence.
        pad=round(.034*h)
        l=max(l,min(c["bbox"][0] for c in main)-pad)
        t=max(t,min(c["bbox"][1] for c in main)-pad)
        r=min(r,max(c["bbox"][2] for c in main)+pad)
        b=min(b,max(c["bbox"][3] for c in main)+pad)
    # Include nearby facial or type features for small retouches.
    xpad=max(0,(int(.27*h)-(r-l))//2)
    ypad=max(0,(int(.27*h)-(b-t))//2)
    return max(0,l-xpad),max(0,t-ypad),min(w,r+xpad),min(h,b+ypad)


def paired_pictures(directory, page, crop=None, edge=900):
    for side in ("old", "new"):
        with Image.open(local_file(directory, page["images"][side])) as src:
            yield picture(src.crop(crop) if crop else src, edge)


def page_label(page):
    return "旧 P%s → 新 P%s" % (page["old_page"] or "—", page["new_page"] or "—")


def state(page):
    if any(c["review"] == "unexpected" for c in page["changes"]):
        return "人工标疑"
    if page.get("ai_error"):
        return "AI 待重试"
    auto = page.get("ai",{}).get("status")
    local = page.get("status", "有变化待核" if page["changes"] else "无明显变化")
    if auto in ("疑似漏改","部分完成","疑似误改"):
        return auto
    return local if local in PRIORITY else auto or local


def priority(page):
    return state(page) in PRIORITY + ("AI 待重试","疑似误改","部分完成","人工标疑","待确认")


def local_note(page):
    changes = local_changes(page)
    reason = [c["title"].rstrip("。")+"。" for c in page["changes"] if c["kind"] == "反馈"]
    motions = list(dict.fromkeys(c["title"] for c in changes if c.get("motion")
                                 and not c["title"].startswith("局部比例约")))
    if motions:
        reason.append("、".join(motions[:3])+"。")
    tone=page.get("tone")
    if tone:
        reason.append("局部暖色区亮度差中位数 %+.1f（0–255），需对照肤色。"%tone["median"])
    if not changes:
        reason.append("未检出单页变化，仍需核实全套要求。" if page["changes"] else "当前精度下未检出明显变化。")
    else:
        reason.append("检出 %d 处单页变化。" % len(changes))
    if page.get("sampling"):
        reason.append("另有 %d 处疑似采样差异。"%len(page["sampling"]))
    if (page.get("feedback") or {}).get("locked"):
        reason.append("已标记不修改，请确认仅有预期的全套调整。")
    if page.get("source_sizes") and all(page["source_sizes"]) and page["source_sizes"][0]!=page["source_sizes"][1]:
        if re.search("清晰|像素|锐度", (page.get("feedback") or {}).get("note","")):
            reason.append("导出像素尺寸不同，清晰度需看同规格素材。")
    return " ".join(reason)


def opinion(page):
    lines = []
    if page.get("audit_note"):
        lines.append("图像复核　" + page["audit_note"])
    if page.get("manual"):
        lines.append("人工意见　" + page["manual"])
    if page.get("ai_error"):
        lines.append("AI 待重试　" + page["ai_error"])
    if page.get("ai"):
        ai = page["ai"]
        lines.append(("上次初审（本次失败）　" if page.get("ai_error") else "DeepSeek 初审　") + ai["status"])
        for item in ai["checks"]:
            lines.append("· %s [%s] %s" % (item["task"],item["status"],item["evidence"]))
        if ai.get("extra"):
            lines.append("其他变化　"+ai["extra"])
        if ai.get("action"):
            lines.append("建议　"+ai["action"])
    return "\n".join(lines)


def references(result, page):
    refs = result.get("references", {})
    code = (page.get("feedback") or {}).get("code")
    return [item for k in ("所有", "全部", "全套", "*", code) for item in refs.get(k, [])]

