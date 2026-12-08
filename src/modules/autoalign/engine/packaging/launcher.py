# -*- coding: utf-8 -*-
"""Desktop entry and worker dispatch. Alignment and vision live in compiled modules."""
import argparse
import contextlib
import datetime
import json
import os
from pathlib import Path
import subprocess
import sys
import traceback

VERSION = "1.1.1 beta"
FROZEN = getattr(sys, "frozen", False)
APP = Path(sys.executable).parent if FROZEN else Path(__file__).resolve().parent.parent
RESOURCES = Path(getattr(sys, "_MEIPASS", APP))
# Development entry resolves the same source packages as the frozen stage.
if not FROZEN and str(APP) not in sys.path:
    sys.path.insert(0, str(APP))
DATA = Path(os.environ.get("APPDATA", str(Path.home()))) / "YOUKAI"


def command(*args):
    return ([sys.executable] if FROZEN else [sys.executable, str(Path(__file__).resolve())]) + list(args)


@contextlib.contextmanager
def scan_lock(folder):
    import msvcrt
    with (Path(folder) / ".youkai_scan.lock").open("a+b") as lock:
        lock.seek(0)
        try:
            msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)
        except OSError:
            raise RuntimeError("这个素材目录正在扫描，请等待前一次完成。")
        try:
            yield
        finally:
            lock.seek(0)
            msvcrt.locking(lock.fileno(), msvcrt.LK_UNLCK, 1)


def ps_call(probe=False):
    import pythoncom
    import win32com.client
    pythoncom.CoInitialize()
    try:
        try:
            ps = win32com.client.Dispatch("Photoshop.Application")
        except Exception as exc:
            raise RuntimeError("无法连接 Photoshop。请安装并打开 Windows 桌面版 Photoshop，再重试。") from exc
        if probe:
            return {"photoshop": str(ps.Version), "documents": int(ps.Documents.Count)}
        if not ps.Documents.Count:
            raise RuntimeError("Photoshop 已打开。请先打开你的底模 PSD，然后再点击打开铺量面板。")
        script = APP / "YOUKAI_AutoAlign.jsxbin"
        if not FROZEN:
            script = APP / "YOUKAI_AutoAlign.jsx"
        if not script.is_file():
            raise RuntimeError("面板文件缺失，请重新安装 YOUKAI。")
        ps.Visible = True
        ps.DoJavaScriptFile(str(script))
        return {"status": "面板已关闭"}
    finally:
        pythoncom.CoUninitialize()


def configure_offline_models():
    """MediaPipe 0.10 Windows native file access rejects some Unicode paths.

    Each scanner runs in its own process. Read the graph with Python, then
    resolve its ASCII model paths relative to the bundled resources directory.
    No model cache, elevated permission or writable install directory needed.
    """
    if not FROZEN:
        return
    from mediapipe.framework import calculator_pb2
    from mediapipe.python import solution_base
    os.chdir(str(RESOURCES))
    original_init = solution_base.SolutionBase.__init__
    original_set = solution_base.resource_util.set_resource_dir
    def initialize(instance, *args, **kwargs):
        graph_path = kwargs.pop('binary_graph_path', None)
        if graph_path:
            graph = calculator_pb2.CalculatorGraphConfig()
            graph.ParseFromString((RESOURCES / graph_path).read_bytes())
            kwargs['graph_config'] = graph
        return original_init(instance, *args, **kwargs)
    solution_base.SolutionBase.__init__ = initialize
    solution_base.resource_util.set_resource_dir = lambda unused: original_set('.')


def self_test():
    import youkai_ai_detector as detector
    from src.vision import psd_reader
    import mediapipe as mp
    import numpy as np
    import tkinter as tk
    import tempfile
    from PIL import Image
    tk.Tcl().eval("info patchlevel")
    from src.ui.launcher_ui import Launcher
    with tempfile.TemporaryDirectory(prefix='youkai-ui-check-') as ui_data:
        ui_root, ui = tk.Tk(), None
        ui_root.withdraw()
        try:
            ui = Launcher(ui_root, APP, ui_data, VERSION, command)
            ui_root.update_idletasks()
            if not ui.scan_button.instate(['disabled']) or ui.ps_button.instate(['disabled']):
                raise RuntimeError("桌面控件初始状态异常")
        finally:
            if ui is not None:
                ui.close()
            else:
                ui_root.destroy()
    # Runs the packaged graph and models; no network or system Python needed.
    with mp.solutions.face_mesh.FaceMesh(static_image_mode=True, max_num_faces=1) as mesh:
        mesh.process(np.zeros((128, 128, 3), dtype=np.uint8))
    detector.visible_hair_top(Image.new("RGBA", (100, 200)), 50, 70, 120, 40)
    required = [RESOURCES / "src/vision/review_template.html", APP / "使用说明.html", APP / "YOUKAI_AutoAlign.jsxbin"]
    if FROZEN and not all(p.is_file() for p in required):
        raise RuntimeError("安装文件不完整")
    compiled = all(str(m.__file__).lower().endswith('.pyd') for m in (detector, psd_reader))
    if FROZEN and not compiled:
        raise RuntimeError("扫描模块未编译，禁止分发此构建")
    return {"ok": True, "version": VERSION, "frozen": FROZEN, "compiled_core": compiled,
            "detector": str(detector.__file__), "reader": str(psd_reader.__file__),
            "offline_models": "ok", "desktop_ui": "ok"}


def worker(args):
    log = Path(args.log) if args.log else DATA / "logs" / (datetime.datetime.now().strftime("%Y%m%d-%H%M%S") + "-" + str(os.getpid()) + ".log")
    log.parent.mkdir(parents=True, exist_ok=True)
    result = None
    code = 0
    with log.open("w", encoding="utf-8", buffering=1) as output, contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
        try:
            if args.worker in ('scan', 'self-test'):
                configure_offline_models()
            if args.worker == "scan":
                import youkai_ai_detector
                if not args.folder or not Path(args.folder).is_dir():
                    raise ValueError("请选择存在的素材目录。")
                with scan_lock(args.folder):
                    ok = youkai_ai_detector.process_material_folder(args.folder)
                code = 0 if ok else 2
                result = {"ok": ok, "review": str(Path(args.folder) / "face_anchor_review/校对锚点.html")}
            elif args.worker == "photoshop":
                result = ps_call()
            elif args.worker == "probe":
                result = ps_call(True)
            else:
                result = self_test()
            print(json.dumps(result, ensure_ascii=False), flush=True)
        except Exception as exc:
            code = 1
            result = {"ok": False, "error": str(exc)}
            print("操作失败：" + str(exc), flush=True)
            traceback.print_exc()
    if args.result:
        Path(args.result).write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
    return code


def desktop(initial_folder="", start_scan=False):
    from src.ui.launcher_ui import run_desktop
    return run_desktop(APP, DATA, VERSION, command, initial_folder, start_scan)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--worker", choices=["scan", "photoshop", "self-test", "probe"])
    parser.add_argument("--folder", default="")
    parser.add_argument("--log")
    parser.add_argument("--result")
    args = parser.parse_args()
    if args.worker:
        return worker(args)
    folder = args.folder
    requested = Path(sys.executable).stem.lower() == "youkai_scan"
    if requested:
        request = DATA / "scan_request.json"
        try:
            # Only a recent request can launch a scan. The user can see the folder.
            age = datetime.datetime.now().timestamp() - request.stat().st_mtime
            if 0 <= age < 120:
                folder = json.loads(request.read_text(encoding="utf-8-sig"))["folder"]
        except (OSError, ValueError, KeyError):
            pass
    return desktop(folder, requested)


if __name__ == "__main__":
    sys.exit(main())
