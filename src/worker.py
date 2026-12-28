"""Embedded Python workspaces. All design processing stays in the original engines."""
import argparse
import ctypes
from ctypes import wintypes
import json
import os
from pathlib import Path
import sys
import traceback

MODULES = Path(__file__).resolve().parent / "modules"
if str(MODULES) not in sys.path:
    sys.path.insert(0, str(MODULES))


def embed(root, parent):
    user = ctypes.windll.user32
    user.GetParent.argtypes = [wintypes.HWND]
    user.GetParent.restype = wintypes.HWND
    user.SetParent.argtypes = [wintypes.HWND, wintypes.HWND]
    user.SetParent.restype = wintypes.HWND
    user.IsWindow.argtypes = [wintypes.HWND]
    user.GetClientRect.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.RECT)]
    user.MoveWindow.argtypes = [wintypes.HWND, ctypes.c_int, ctypes.c_int, ctypes.c_int, ctypes.c_int, wintypes.BOOL]
    user.SetWindowLongW.argtypes = [wintypes.HWND, ctypes.c_int, ctypes.c_long]
    root.withdraw()
    root.overrideredirect(True)
    root.update_idletasks()
    hwnd = user.GetParent(root.winfo_id()) or root.winfo_id()
    user.SetParent(hwnd, parent)
    root.deiconify()
    user.SetWindowLongW(hwnd, -16, 0x50000000 | 0x02000000 | 0x04000000)
    user.SetWindowLongW(hwnd, -20, 0)
    rect = wintypes.RECT()
    if user.GetClientRect(parent, ctypes.byref(rect)):
        user.MoveWindow(hwnd, 0, 0, max(1, rect.right), max(1, rect.bottom), True)
    return user, hwnd


def run(args):
    data = Path(args.data).resolve()
    data.mkdir(parents=True, exist_ok=True)
    os.environ["YOUKAI_DATA"] = str(data)
    state_path = Path(args.session)
    try:
        if args.module == "pdf":
            from pdfcheck.gui import App
            root = App()
            ui = root
            is_busy = lambda: ui.busy
            get_status = lambda: ui.status.get()
        else:
            import tkinter as tk
            from autoalign.launcher_ui import Launcher
            engine = Path(args.engine).resolve()
            root = tk.Tk()
            ui = Launcher(root, engine.parent, data / "自动铺量", "1.1.1 beta", lambda *parts: [str(engine)] + list(parts))
            is_busy = lambda: bool(ui.jobs)
            get_status = lambda: ui.status_title.get() + " · " + ui.status_detail.get()
        user, hwnd = embed(root, args.parent)
        if args.module == "autoalign":
            ui.enable_folder_drop()
        user.GetAncestor.argtypes = [wintypes.HWND, ctypes.c_uint]
        user.GetAncestor.restype = wintypes.HWND
        user.PostMessageW.argtypes = [wintypes.HWND, ctypes.c_uint, wintypes.WPARAM, wintypes.LPARAM]
        root.bind('<Control-Home>', lambda event: user.PostMessageW(user.GetAncestor(args.parent, 2), 0x8036, 0, 0))
        previous_state = None

        def monitor():
            nonlocal previous_state
            if not user.IsWindow(args.parent):
                # Do not interrupt processing if the host exits unexpectedly.
                if not is_busy():
                    root.destroy()
                    return
            # The shell forwards canvas resize events to the embedded window.
            state = {"hwnd": int(hwnd), "busy": is_busy(), "status": get_status(), "module": args.module, "pid": os.getpid()}
            if state != previous_state:
                temp = state_path.with_suffix(".tmp")
                temp.write_text(json.dumps(state, ensure_ascii=False), encoding="utf-8")
                try:
                    os.replace(str(temp), str(state_path))
                except PermissionError:
                    # The shell may be reading the status file. Retry on the next tick.
                    pass
                else:
                    previous_state = state
            root.after(250, monitor)

        monitor()
        root.mainloop()
        state_path.write_text(json.dumps({"closed": True}), encoding="utf-8")
    except Exception:
        error = traceback.format_exc()
        state_path.write_text(json.dumps({"error": error}), encoding="utf-8")
        (data / (args.module + "-error.log")).write_text(error, encoding="utf-8")
        raise


if __name__ == "__main__":
    if sys.argv[1:2] == ["--proof-check"]:
        # Non-interactive local batch entry, also used for packaged engine regression tests.
        from pdfcheck.core import Options, compare_pdfs
        from pdfcheck.feedback import read_feedback, sheet_references
        parser = argparse.ArgumentParser()
        parser.add_argument("--proof-check", nargs=3, required=True, metavar=("OLD", "NEW", "OUTPUT"))
        parser.add_argument("--feedback")
        parser.add_argument("--pdf",action="store_true")
        parser.add_argument("--auto", action="store_true")
        batch = parser.parse_args()
        old, new, folder = batch.proof_check
        if Path(folder).exists():
            sys.exit(2)
        plan = read_feedback(batch.feedback) if batch.feedback else ""
        refs = sheet_references(batch.feedback) if batch.feedback else {}
        result = compare_pdfs(old, new, folder, Options(proof=True, feedback=plan, pairing="auto" if batch.auto else "index"),references=refs)
        if batch.pdf:
            from pdfcheck.pdf_report import export_pdf
            export_pdf(result,folder,Path(folder)/"核对报告.pdf")
        sys.exit(0)
    parser = argparse.ArgumentParser()
    parser.add_argument("--module", choices=("pdf", "autoalign"), required=True)
    parser.add_argument("--parent", type=int, required=True)
    parser.add_argument("--data", required=True)
    parser.add_argument("--session", required=True)
    parser.add_argument("--engine", default="")
    run(parser.parse_args())
