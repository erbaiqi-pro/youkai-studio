"""Offline, multiscale visual review. Strict print comparison is a separate path."""
from __future__ import annotations

import math
import re
from collections import defaultdict

import numpy as np
from PIL import Image
from .evidence import ANGLE,consolidate_boxes,group_stroke_shifts


GUIDANCE = ("效果图模式会降低压缩噪声和边缘采样的影响。粉色表示候选区域，面积按检测网格估算。"
            "微小、低对比或只改变锐度的细节可能漏报。局部运动估计不代表整个人物。"
            "共性只代表位置和差异形态相似。请对照原图，细字和印前细节用严格模式复查。")


def parse_plan(text):
    """One row per old page, or an explicit all-pages note. Never silently drop a row."""
    plan = {}
    for n, line in enumerate(text.splitlines(), 1):
        line = line.strip().lstrip("\ufeff")
        if not line:
            continue
        fields = re.split(r"[\s,，:：]+", line, maxsplit=1)
        if fields[0] in ("卡号", "页码", "旧页", "旧版页码"):
            continue
        if len(fields) != 2 or not fields[1].strip():
            raise ValueError("反馈第 %d 行缺少说明，请用空格或 Tab 分隔页码和反馈。" % n)
        code, note = fields
        if code in ("所有", "全部", "全套", "*"):
            page = 0
        else:
            match = re.fullmatch(r"(?:[a-zA-Z0-9_.-]*?[^0-9\s])?(\d+)", code)
            if not match or not int(match[1]) or not re.fullmatch(r"[a-zA-Z0-9_.-]+", code):
                raise ValueError("反馈第 %d 行页码无效。卡号末尾与旧页码不一致时，请直接填旧页码。" % n)
            page = int(match[1])
        locked = bool(re.search(r"确认不修改|确认不改|不修改|保持原样|^锁定|^不改(?:\s|$)", note))
        if page in plan:
            row = plan[page]
            if row["code"] != code or row["locked"] != locked:
                raise ValueError("第 %d 行与同页的卡号或锁定状态冲突，请检查映射。" % n)
            row["note"] += " / " + note
        else:
            plan[page] = {"code": code, "note": note.strip(), "locked": locked}
    return plan


def image_dimensions(page):
    """Only report the source matrix. A page can place an image at any physical size."""
    resources = page.get("/Resources")
    if not resources:
        return None
    objects = resources.get_object().get("/XObject")
    if not objects or len(objects.get_object()) != 1:
        return None
    obj = next(iter(objects.get_object().values())).get_object()
    if obj.get("/Subtype") == "/Image":
        return [int(obj["/Width"]), int(obj["/Height"])]
    return None


def _motion(old, new, mask, box):
    """Estimate movement near a candidate, without changing the images used for comparison."""
    import cv2
    x, y, right, bottom = box
    if min(right-x, bottom-y) < 44:
        return None
    a, b = [cv2.cvtColor(v[y:bottom, x:right], cv2.COLOR_RGB2GRAY) for v in (old, new)]
    nearby = cv2.dilate(mask[y:bottom, x:right], np.ones((17, 17), np.uint8))
    p = cv2.goodFeaturesToTrack(a, 600, .003, 5, mask=nearby)
    if p is None or len(p) < 16:
        return None
    q, ok, err = cv2.calcOpticalFlowPyrLK(a, b, p, None, winSize=(21, 21), maxLevel=3)
    back, valid, _ = cv2.calcOpticalFlowPyrLK(b, a, q, None, winSize=(21, 21), maxLevel=3)
    keep = ((ok.ravel() > 0) & (valid.ravel() > 0) & (err.ravel() < 22)
            & (np.linalg.norm((back-p).reshape(-1, 2), axis=1) < 1.3))
    if keep.sum() < max(14, .16*len(p)):
        return None
    apts, bpts = p[keep, 0], q[keep, 0]
    mat, inliers = cv2.estimateAffinePartial2D(apts, bpts, ransacReprojThreshold=1.3)
    if mat is None or inliers.sum() < max(13, .52*len(apts)):
        return None
    points = apts[inliers.ravel() > 0]
    if max(np.ptp(points, axis=0)) < .32*max(a.shape):
        return None
    scale = float(np.hypot(*mat[0, :2]))
    center = np.array([a.shape[1]/2, a.shape[0]/2])
    shift = 2 * (mat[:, :2] @ center + mat[:, 2] - center)
    return {"scale": round(scale, 4), "dx": round(float(shift[0]), 1),
            "dy": round(float(shift[1]), 1), "inliers": len(points)}


def motion_label(motion):
    if not motion:
        return ""
    if "angle" in motion:
        return "局部特征%s旋转约 %.1f°"%("顺时针" if motion["angle"]>0 else "逆时针",abs(motion["angle"]))
    scale = motion["scale"]
    if abs(scale-1) >= .015:
        return "局部%s约 %.1f%%" % ("放大" if scale > 1 else "缩小", abs(scale-1)*100)
    x, y = motion["dx"], motion["dy"]
    if max(abs(x), abs(y)) >= 3:
        return "局部位移约 " + "、".join(label + str(round(abs(value))) + " px"
            for label, value in (("向右" if x > 0 else "向左", x), ("向下" if y > 0 else "向上", y))
            if abs(value) >= 3)
    return "局部比例约 %.1f%%" % (scale * 100)


def _residual(a, b, sigma, floor, edge):
    import cv2
    left, right = [cv2.GaussianBlur(v, (0, 0), sigma) for v in (a, b)]
    delta = cv2.absdiff(left, right).max(axis=2)
    middle = cv2.addWeighted(left, .5, right, .5, 0)
    gradient = cv2.morphologyEx(middle, cv2.MORPH_GRADIENT, np.ones((3, 3), np.uint8)).max(axis=2)
    return delta > floor + edge * gradient, delta


def proof_regions(a, b):
    import cv2
    w, h = max(a.width, b.width), max(a.height, b.height)
    def pad(im):
        if im.size == (w, h):
            return im
        canvas = Image.new("RGB", (w, h), "white")
        canvas.paste(im, (0, 0))
        return canvas

    a, b = pad(a), pad(b)
    old, new = [cv2.pyrDown(np.asarray(im)) for im in (a, b)]
    fine, strength = _residual(old, new, .85, 15, .38)
    broad, _ = _residual(old, new, 3, 8, .52)
    candidate = fine | broad
    # Grow only the grouping mask. Counts and the highlight come from undilated cells.
    binary = candidate.astype(np.uint8)
    groups = cv2.dilate(binary, np.ones((17, 17), np.uint8))
    n, idx, stats, _ = cv2.connectedComponentsWithStats(groups)
    counts = np.bincount(idx[candidate], minlength=n)
    strong = np.bincount(idx[fine & (strength > 55)], minlength=n)
    keep = (counts >= 24) | (strong >= 4)
    keep[0] = False
    regions = []
    for i in np.flatnonzero(keep):
        x, y, width, height = map(int, stats[i, :4])
        box = (x, y, x+width, y+height)
        part = (idx[y:y+height, x:x+width] == i) & candidate[y:y+height, x:x+width]
        shape = cv2.resize(part.astype(np.float32), (8, 8), interpolation=cv2.INTER_AREA)
        colors = np.concatenate([v[y:y+height, x:x+width][part].mean(axis=0) for v in (old, new)])
        region = {"bbox": [2*x, 2*y, min(w, 2*(x+width)), min(h, 2*(y+height))],
                  "pixels": int(counts[i])*4, "_shape": shape.ravel(), "_colors": colors}
        if counts[i] >= 400:
            region["motion"] = _motion(old, new, binary, box)
        regions.append(region)
    regions.sort(key=lambda r: -r["pixels"])
    mask = np.repeat(np.repeat(keep[idx] & candidate, 2, axis=0), 2, axis=1)[:h, :w]
    preview = np.asarray(Image.blend(a, b, .5)).copy()
    preview[mask] = (230, 38, 95)
    return a, b, Image.fromarray(preview), regions, int(mask.sum())


def _common(pages):
    # Compare shapes within small spatial buckets. Never suppress the original regions.
    buckets = defaultdict(list)
    for page in pages:
        for c in page["changes"]:
            shape = c.pop("_shape", None)
            colors = c.pop("_colors", None)
            if shape is None or c.get("_stroke"):
                continue
            x, y, r, b = c["bbox"]
            size = (page["width"], page["height"])
            col, row = (x+r)//96, (y+b)//96
            nearby = (entry for cx in range(col-1, col+2) for cy in range(row-1, row+2)
                      for entry in buckets.get((size, cx, cy), ()))
            for ref, pattern, color_ref, members in nearby:
                if np.max(np.abs(color_ref-colors)) > 18:
                    continue
                if max(abs(v-u) for v,u in zip(ref["bbox"], c["bbox"])) > 18:
                    continue
                if abs(c["pixels"]-ref["pixels"]) > .35 * ref["pixels"]:
                    continue
                if np.linalg.norm(pattern-shape) <= .5*np.linalg.norm(pattern):
                    members.append((page["old_page"], c))
                    break
            else:
                buckets[size, col, row].append((c, shape, colors, [(page["old_page"], c)]))
    shared = []
    for bucket in buckets.values():
        for ref, _, _, members in bucket:
            ids = sorted(set(no for no, _ in members))
            if len(ids) < max(3, math.ceil(.1*len(pages))):
                continue
            shared.append({"pages": ids, "bbox": ref["bbox"]})
            for _, c in members:
                c["common"] = len(shared)
                c["title"] = "共性 %d · %d 页同位置" % (len(shared), len(ids))
    return shared


def summarize_proofs(result, plan):
    pages = result["pages"]
    consolidate_boxes(result)
    result["common"] = _common(pages)
    group_stroke_shifts(pages,result["common"],plan)
    result["global_note"] = plan.get(0, {}).get("note", "")
    dimensions = defaultdict(list)
    for page in pages:
        old, new = page.get("source_sizes", [None, None])
        if old and new and old != new:
            dimensions[tuple(old), tuple(new)].append(page["old_page"])
        page["changes"].sort(key=lambda c: bool(c.get("common")))
        row = plan.get(page["old_page"])
        page["feedback"] = row
        local = [c for c in page["changes"] if not c.get("common")]
        reason = ""
        if page["new_page"] is None or page["old_page"] is None:
            status = "页面增删"
        elif row and row["locked"]:
            status = "锁定页变化" if local else "锁定页"
        elif row:
            visual = [c for c in local if c["kind"] in ("画面", "文字")]
            status = "有变化待核"
            if not visual:
                status, reason = "疑似漏改", "未检出单页画面或文字变化，需对照反馈复核"
            elif ANGLE.search(row["note"]):
                orient=page.get("orientation")
                if not orient:
                    status,reason="角度待核","已见画面变化，特征不足，无法确认是否转正"
                elif abs(orient["degrees"])<.3:
                    status,reason="角度待核","已见画面变化，局部角度变化不足 0.3°，请单独核实转正要求"
            if visual and re.search(r"放大|调大|增大", row["note"]):
                motions = [c["motion"] for c in visual if c.get("motion")]
                if not any(m["scale"] >= 1.015 for m in motions):
                    status = "疑似漏改" if motions else "比例待核"
                    scale_note = "未测到明显放大，需单独核实比例" if motions else "缺少可靠特征，需手动核实放大幅度"
                    reason = "。".join(filter(None,(reason,scale_note)))
            if visual and page.get("tone") and (page["tone"]["median"]<2 or page["tone"]["brighter_fraction"]<.6):
                if not reason:
                    status="调色待核"
                reason="。".join(filter(None,(reason,"暖色区域未见一致提亮，请核对实际肤色")))
            if visual and old and new and min(new[0]/old[0],new[1]/old[1])<.75 and re.search("磨皮|毛孔|皮肤纹理",row["note"]):
                if not reason:
                    status="细节待核"
                reason="。".join(filter(None,(reason,"局部已有变化，新版像素尺寸下降，磨皮程度请看同规格原图")))
        elif local:
            status = "表外变化" if plan else "单页变化"
        else:
            status = "仅共性" if page["changes"] else "仅采样候选" if page.get("sampling") else "无明显变化"
        if reason:
            page["changes"].insert(0, {"kind":"反馈", "title":reason, "bbox":None,
                                       "before":row["note"], "after":"待人工确认"})
        page["status"] = status
    for (old, new), ids in dimensions.items():
        result["document_changes"].append({
            "kind": "导出", "title": "单图像素尺寸变化 · %d 页" % len(ids),
            "before": "%d × %d px" % old, "after": "%d × %d px" % new,
            "pages": ids, "bbox": None})
    samples=[p for p in pages if p.get("sampling")]
    if samples:
        result["document_changes"].append({
            "kind":"导出","title":"细字与线条的采样候选 · %d 页"%len(samples),
            "before":"共 %d 处浅底边缘，双向核对笔画轮廓相近。"%sum(len(p["sampling"]) for p in samples),
            "after":"单列供复核，不计为独立改图。坐标见 HTML 及结果文件。",
            "pages":[p["old_page"] for p in samples],"bbox":None})
    if result["global_note"]:
        result["document_changes"].append({
            "kind":"反馈", "title":"全套要求需逐页确认", "before":result["global_note"],
            "after":"识别到 %d 组共性位置，仍需核查覆盖页和例外页。" % len(result["common"]), "bbox":None})
    result["limitations"] = GUIDANCE + result["limitations"]


PRIORITY = ("疑似漏改", "锁定页变化", "表外变化", "页面增删", "比例待核", "角度待核", "调色待核", "细节待核")

