# -*- coding: utf-8 -*-
"""YOUKAI offline face anchors, version 2. Coordinates are source-canvas pixels."""
import argparse
import json
import os
from pathlib import Path
import sys
import tempfile
import shutil

import cv2
import mediapipe as mp
import numpy as np
from PIL import Image
from src.vision.psd_reader import read_psd_composite

SCHEMA_VERSION = 2
EXTENSIONS = {".psd", ".png", ".tif", ".tiff", ".jpg", ".jpeg"}


def load_material(path):
    path = Path(path)
    if path.suffix.lower() == ".psd":
        return read_psd_composite(path)
    with Image.open(path) as image:
        if image.getexif().get(274, 1) != 1:
            raise ValueError("图片含旋转方向信息，请在 Photoshop 另存 PNG 后扫描，以保持坐标一致")
        return image.convert("RGBA")


def visible_hair_top(image, center_x, forehead_y, chin_y, face_width):
    """Find a substantial opaque silhouette near the head, excluding stray pixels."""
    alpha = np.asarray(image.getchannel("A"))
    if alpha.min() >= 32:
        return None
    face_h = chin_y - forehead_y
    x0 = max(0, int(center_x - face_width * .85))
    x1 = min(image.width, int(center_x + face_width * .85))
    y0 = max(0, int(forehead_y - face_h))
    y1 = min(image.height, int(forehead_y + face_h * .12))
    mask = (alpha[y0:y1, x0:x1] >= 64).astype(np.uint8)
    if not mask.size:
        return None
    _, labels, stats, _ = cv2.connectedComponentsWithStats(mask, 8)
    # A hair component must reach the forehead band. Ignore floating decorations.
    ids = np.unique(labels[max(0, int(forehead_y-y0)-2):])
    ids = [int(i) for i in ids if i and stats[i, cv2.CC_STAT_AREA] > face_width * 2]
    if not ids:
        return None
    component = max(ids, key=lambda i: stats[i, cv2.CC_STAT_AREA])
    rows = (labels == component).sum(axis=1)
    candidates = np.flatnonzero(rows >= max(3, int(face_width * .015)))
    if not len(candidates):
        return None
    top = float(y0 + candidates[0])
    if top <= y0 or not .02 * face_h < forehead_y - top < face_h:
        return None  # cropped head or no credible boundary
    return top


def detect_face_anchors(image, mesh=None):
    owned = mesh is None
    if mesh is None:
        mesh = mp.solutions.face_mesh.FaceMesh(static_image_mode=True, max_num_faces=3,
                                               min_detection_confidence=.5)
    try:
        bbox = image.getchannel("A").getbbox()
        if not bbox:
            return {"detected": False, "reason": "素材完全透明"}
        # Crop only for inference, then map every point back to full canvas pixels.
        x0, y0, x1, y1 = bbox
        crop = image.crop(bbox)
        white = Image.new("RGBA", crop.size, "white")
        white.alpha_composite(crop)
        scale = min(1.0, 1600.0 / max(crop.size))
        thumb = white.convert("RGB").resize((max(1, round(crop.width*scale)),
                                               max(1, round(crop.height*scale))))
        arr = np.asarray(thumb)
        result = mesh.process(arr)
        if not result.multi_face_landmarks:
            result = mesh.process(cv2.cvtColor(cv2.cvtColor(arr, cv2.COLOR_RGB2GRAY), cv2.COLOR_GRAY2RGB))
        faces = result.multi_face_landmarks or []
        if len(faces) != 1:
            return {"detected": False, "reason": "未识别到可靠人脸" if not faces else "检测到多个人脸，请拆成单人素材"}
        landmarks = faces[0].landmark
        def point(index):
            p = landmarks[index]
            return x0 + p.x * crop.width, y0 + p.y * crop.height
        chin_x, chin_y = point(152)
        bridge_x, bridge_y = point(168)
        nose_x, _ = point(1)
        _, forehead_y = point(10)
        face_width = abs(point(454)[0]-point(234)[0])
        if chin_y-forehead_y < 15 or face_width < 15 or not (0 <= bridge_x < image.width and 0 <= chin_y < image.height):
            return {"detected": False, "reason": "人脸过小或锚点超出画布"}
        hair_top = visible_hair_top(image, bridge_x, forehead_y, chin_y, face_width)
        review = hair_top is None
        if review:
            hair_top = max(0, forehead_y - (chin_y-forehead_y)*.35)
        return {
            "detected": True, "engine": "MediaPipe FaceMesh", "quality": "needs_review" if review else "landmarks",
            "reason": "发顶只有比例估计，请在校对页确认" if review else "",
            "chin_y": round(chin_y, 3), "chin_x": round(chin_x, 3),
            "nose_x": round(nose_x, 3), "bridge_y": round(bridge_y, 3),
            "forehead_y": round(forehead_y, 3), "face_width": round(face_width, 3),
            "head_top_y": round(hair_top, 3), "head_top_method": "estimate" if review else "alpha_silhouette",
            "face_center_x": round(bridge_x, 3), "center_method": "nose_bridge_168"
        }
    finally:
        if owned:
            mesh.close()


def write_json_atomic(path, data):
    fd, temp = tempfile.mkstemp(prefix=".youkai-", suffix=".json", dir=str(path.parent))
    try:
        with os.fdopen(fd, "w", encoding="utf-8") as output:
            json.dump(data, output, ensure_ascii=False, indent=2, allow_nan=False)
        os.replace(temp, path)
    finally:
        if os.path.exists(temp):
            os.unlink(temp)


def process_material_folder(folder_path):
    folder = Path(folder_path).resolve()
    if not folder.is_dir():
        raise ValueError("素材目录不存在: " + str(folder))
    files = sorted((p for p in folder.iterdir() if p.is_file() and p.suffix.lower() in EXTENSIONS
                    and not p.name.startswith("._")), key=lambda p: p.name.lower())
    if not files:
        raise ValueError("目录中没有支持的素材")
    records = {}
    index_path = folder / "face_anchors.json"
    previous = {}
    if index_path.exists():
        try:
            old = json.loads(index_path.read_text(encoding="utf-8-sig"))
            if old.get("schema_version") == SCHEMA_VERSION:
                previous = old.get("files", {})
        except (ValueError, AttributeError):
            print("原索引无法解析；写入新版前会备份为 face_anchors.previous.json")
    review_dir = folder / "face_anchor_review"
    review_dir.mkdir(exist_ok=True)
    with mp.solutions.face_mesh.FaceMesh(static_image_mode=True, max_num_faces=3, min_detection_confidence=.5) as mesh:
        for i, path in enumerate(files):
            print("[{}/{}] {}".format(i+1, len(files), path.name), flush=True)
            stat = path.stat()
            try:
                image = load_material(path)
                source = {"width": image.width, "height": image.height,
                          "file_size": stat.st_size, "mtime_ms": int(stat.st_mtime*1000),
                          "coordinate_space": "source_canvas_px"}
                old_record = previous.get(path.name, {})
                if old_record.get("quality") == "manual" and old_record.get("source") == source:
                    record = dict(old_record)  # Preserve user corrections for unchanged files.
                else:
                    record = detect_face_anchors(image, mesh)
                record["source"] = source
                if path.stat().st_size != stat.st_size or path.stat().st_mtime_ns != stat.st_mtime_ns:
                    raise ValueError("扫描期间素材发生变化，请保存后重新扫描")
                thumb = image.copy()
                thumb.thumbnail((650,850))
                thumb.save(review_dir / (str(i)+".png"))
                record["review_image"] = str(i)+".png"
            except Exception as exc:
                record = {"detected": False, "reason": str(exc)}
            records[path.name] = record
            if record.get("quality") == "manual":
                print("  已保留本张人工校对")
            else:
                print("  " + ("已提取，请目视校对" if record.get("quality") == "landmarks" else record.get("reason", "需校对")))
    data = {"schema_version": SCHEMA_VERSION, "generator": "YOUKAI 1.1", "files": records}
    if index_path.exists():
        shutil.copy2(index_path, folder / "face_anchors.previous.json")
    write_json_atomic(index_path, data)
    resources = Path(getattr(sys, "_MEIPASS", Path(__file__).parent))
    template = resources / "src" / "vision" / "review_template.html"
    # JSON embedded in script: escape '<' to prevent filenames closing the element.
    payload = json.dumps(data, ensure_ascii=False).replace("<", "\\u003c")
    (review_dir / "校对锚点.html").write_text(template.read_text(encoding="utf-8").replace("__ANCHOR_DATA__", payload), encoding="utf-8")
    good = sum(r.get("quality") in ("landmarks", "manual") for r in records.values())
    print("完成：可用 {}/{}。请打开 face_anchor_review/校对锚点.html 检查三根线。".format(good, len(files)))
    return good == len(files)


def main():
    for stream in (sys.stdout, sys.stderr):
        if hasattr(stream, "reconfigure"):
            stream.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description="YOUKAI 离线人脸扫描")
    parser.add_argument("--folder", help="素材目录")
    parser.add_argument("--request-file", help="由 Photoshop 写入的 UTF-8 目录请求文件")
    args = parser.parse_args()
    folder = args.folder
    if args.request_file:
        folder = json.loads(Path(args.request_file).read_text(encoding="utf-8-sig"))["folder"]
    if not folder:
        import tkinter as tk
        from tkinter import filedialog
        root = tk.Tk(); root.withdraw()
        folder = filedialog.askdirectory(title="选择选手素材目录")
        root.destroy()
    if not folder:
        return 1
    try:
        return 0 if process_material_folder(folder) else 2
    except Exception as exc:
        print("扫描失败：" + str(exc), file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
