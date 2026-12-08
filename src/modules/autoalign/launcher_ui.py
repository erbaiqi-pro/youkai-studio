# -*- coding: utf-8 -*-
"""YOUKAI desktop workflow. Worker processes retain all scanning/PS logic."""
import datetime
import json
import os
from pathlib import Path
import subprocess
import tkinter as tk
from tkinter import filedialog, ttk

import win32clipboard
import win32con
from pywintypes import error as ClipboardError

from workspace_style import RoundedFrame
from .folder_drop import FolderDrop

# Mapped from YOUKAI skills/youkai-ui/assets/tokens.css.
COLORS = {
    "background": "#0B0C0E", "surface": "#141619", "raised": "#1C1E22",
    "border": "#2D3139", "accent": "#F9FF00", "text": "#ECECEC",
    "muted": "#A0A6AE", "danger": "#FF3344", "success": "#00FFCC",
}
BODY = "Microsoft YaHei UI"


def normalize_folder_path(text):
    text = text.strip()
    return text[1:-1] if text.startswith('"') and text.endswith('"') else text


def clipboard_folder_path():
    win32clipboard.OpenClipboard()
    try:
        if win32clipboard.IsClipboardFormatAvailable(win32con.CF_HDROP):
            paths = win32clipboard.GetClipboardData(win32con.CF_HDROP)
            return paths[0] if len(paths) == 1 else ""
        if win32clipboard.IsClipboardFormatAvailable(win32con.CF_UNICODETEXT):
            return win32clipboard.GetClipboardData(win32con.CF_UNICODETEXT)
        return ""
    finally:
        win32clipboard.CloseClipboard()


def wrap_label(label, width):
    if str(label.cget("wraplength")) != str(width):
        label.configure(wraplength=width)


class Launcher:
    def __init__(self, root, app, data, version, command, initial_folder=""):
        self.root, self.app, self.data = root, Path(app), Path(data)
        self.command, self.jobs, self.last_log = command, {}, None
        self.folder_refresh = None
        self.folder_drop = None
        self.data.joinpath("logs").mkdir(parents=True, exist_ok=True)
        root.title("YOUKAI 自动铺量 · " + version)
        icon = self.app / 'youkai.ico'
        if not icon.is_file():
            icon = self.app / 'packaging/assets/youkai.ico'
        if icon.is_file():
            root.iconbitmap(default=str(icon))
        root.geometry("780x700")
        root.minsize(640, 640)
        root.configure(bg=COLORS["background"])
        self.configure_styles()
        self.folder = tk.StringVar(value=initial_folder)
        self.status_title = tk.StringVar()
        self.status_detail = tk.StringVar()
        self.material_count = tk.StringVar(value="未选择目录")
        self.details_open = False

        outer = ttk.Frame(root, style="YK.TFrame", padding=24)
        outer.pack(fill="both", expand=True)
        outer.columnconfigure(0, weight=1)
        outer.rowconfigure(4, weight=1)
        header = ttk.Frame(outer, style="YK.TFrame")
        header.grid(row=0, column=0, sticky="ew", pady=(0, 16))
        header.columnconfigure(0, weight=1)
        ttk.Label(header, text="YOUKAI", style="Brand.YK.TLabel").grid(row=0, column=0, sticky="w")
        badge = tk.Canvas(header, width=98, height=25, bg=COLORS["background"], highlightthickness=0)
        badge.grid(row=0, column=1, sticky="e")
        badge.create_polygon(5, 0, 98, 0, 93, 25, 0, 25, fill=COLORS["accent"], outline="")
        badge.create_text(49, 12, text="AUTO-ALIGN", fill=COLORS["background"], font=("Arial", 9, "bold"))
        ttk.Label(header, text="自动铺量  /  Photoshop", style="Muted.YK.TLabel").grid(row=1, column=0, sticky="w", pady=(2, 10))
        ttk.Label(header, text=version, style="Muted.YK.TLabel").grid(row=1, column=1, sticky="e", pady=(2, 10))
        tk.Frame(header, bg=COLORS["accent"], height=2).grid(row=2, column=0, columnspan=2, sticky="ew")

        scan = self.card(outer, 1, "01", "扫描素材", "拖入素材文件夹，扫描后校对发顶、下巴与鼻梁。")
        path_row = ttk.Frame(scan, style="Card.YK.TFrame")
        path_row.pack(fill="x", pady=(12, 10))
        self.entry = ttk.Entry(path_row, textvariable=self.folder, style="YK.TEntry", font=(BODY, 10))
        self.entry.pack(side="left", fill="x", expand=True, ipady=5)
        self.entry.bind("<Button-1>", self.focus_path)
        for shortcut in ("<Control-Key-v>", "<Control-Key-V>", "<Shift-Insert>", "<<Paste>>"):
            self.entry.bind(shortcut, self.paste_path)
        self.path_menu = tk.Menu(self.entry, tearoff=False)
        self.path_menu.add_command(label="粘贴路径", command=self.paste_path)
        self.entry.bind("<Button-3>", self.show_path_menu)
        self.paste_button = ttk.Button(path_row, text="粘贴路径", style="YK.TButton", command=self.paste_path)
        self.paste_button.pack(side="left", padx=(8, 0))
        self.browse_button = ttk.Button(path_row, text="选择目录", style="YK.TButton", command=self.browse)
        self.browse_button.pack(side="left", padx=(8, 0))
        actions = ttk.Frame(scan, style="Card.YK.TFrame")
        actions.pack(fill="x")
        self.scan_button = ttk.Button(actions, text="开始扫描", style="Primary.YK.TButton", command=lambda: self.start("scan"))
        self.scan_button.pack(side="left")
        self.review_button = ttk.Button(actions, text="打开锚点校对", style="YK.TButton", command=self.review)
        self.review_button.pack(side="left", padx=8)
        ttk.Label(actions, textvariable=self.material_count, style="CardMuted.YK.TLabel").pack(side="right")

        ps = self.card(outer, 2, "02", "试铺与导出", "在 Photoshop 打开底模 PSD，试铺确认后再批量导出。")
        self.ps_button = ttk.Button(ps, text="打开 Photoshop 铺量面板  →", style="YK.TButton", command=lambda: self.start("photoshop"))
        self.ps_button.pack(fill="x", pady=(12, 0))

        status_card = RoundedFrame(outer, background=COLORS["background"], surface=COLORS["raised"],
                                   border=COLORS["border"], style="Status.YK.TFrame")
        status_card.grid(row=3, column=0, sticky="ew", pady=(0, 10))
        status_box = status_card.content
        self.status_label = tk.Label(status_box, textvariable=self.status_title, anchor="w", bg=COLORS["raised"], font=(BODY, 10, "bold"))
        self.status_label.pack(fill="x", padx=9, pady=(7, 2))
        self.detail_label = tk.Label(status_box, textvariable=self.status_detail, anchor="w", justify="left", bg=COLORS["raised"], fg=COLORS["muted"], font=(BODY, 9), wraplength=680)
        self.detail_label.pack(fill="x", padx=9, pady=(0, 7))
        status_box.bind("<Configure>", lambda event: wrap_label(self.detail_label, max(200, event.width - 20)))
        self.progress = ttk.Progressbar(status_box, style="YK.Horizontal.TProgressbar", mode="indeterminate")

        details = ttk.Frame(outer, style="YK.TFrame")
        details.grid(row=4, column=0, sticky="nsew")
        details.columnconfigure(0, weight=1)
        details.rowconfigure(1, weight=1)
        self.details_button = ttk.Button(details, text="＋ 查看运行记录", style="Link.YK.TButton", command=self.toggle_details)
        self.details_button.grid(row=0, column=0, sticky="w")
        self.log_frame = ttk.Frame(details, style="YK.TFrame")
        self.log_frame.grid(row=1, column=0, sticky="nsew", pady=(6, 0))
        self.log_frame.columnconfigure(0, weight=1)
        self.log_frame.rowconfigure(0, weight=1)
        self.logbox = tk.Text(self.log_frame, height=4, bg=COLORS["surface"], fg=COLORS["muted"], insertbackground=COLORS["accent"], relief="flat", borderwidth=0, highlightthickness=1, highlightbackground=COLORS["border"], highlightcolor=COLORS["accent"], font=(BODY, 9), wrap="word", state="disabled", padx=10, pady=8)
        self.logbox.grid(row=0, column=0, sticky="nsew")
        scrollbar = ttk.Scrollbar(self.log_frame, orient="vertical", command=self.logbox.yview)
        scrollbar.grid(row=0, column=1, sticky="ns")
        self.logbox.configure(yscrollcommand=scrollbar.set)
        self.log_frame.grid_remove()

        footer = ttk.Frame(outer, style="YK.TFrame")
        footer.grid(row=5, column=0, sticky="ew", pady=(12, 0))
        ttk.Button(footer, text="使用说明", style="Link.YK.TButton", command=self.help).pack(side="left")
        ttk.Button(footer, text="日志目录", style="Link.YK.TButton", command=lambda: self.open_path(self.data / "logs")).pack(side="left", padx=(8, 0))
        ttk.Label(footer, text="本地处理 · 源文件保留", style="Muted.YK.TLabel").pack(side="right")
        header.grid_remove()
        self.folder.trace_add("write", self.folder_changed)
        self.refresh_folder()
        root.protocol("WM_DELETE_WINDOW", self.close)
        self.poll_id = root.after(400, self.poll)

    def configure_styles(self):
        c, style = COLORS, ttk.Style(self.root)
        style.theme_use("clam")
        style.configure("YK.TFrame", background=c["background"])
        style.configure("Card.YK.TFrame", background=c["surface"])
        style.configure("Status.YK.TFrame", background=c["raised"])
        for name, bg, fg, size, weight in [
            ("YK.TLabel", c["background"], c["text"], 10, "normal"),
            ("Muted.YK.TLabel", c["background"], c["muted"], 9, "normal"),
            ("CardTitle.YK.TLabel", c["surface"], c["text"], 12, "bold"),
            ("CardMuted.YK.TLabel", c["surface"], c["muted"], 9, "normal"),
            ("Step.YK.TLabel", c["surface"], c["accent"], 12, "bold"),
        ]:
            style.configure(name, background=bg, foreground=fg, font=(BODY, size, weight))
        style.configure("Brand.YK.TLabel", background=c["background"], foreground=c["text"], font=("Impact", 28))
        style.configure("YK.TButton", background=c["raised"], foreground=c["text"], bordercolor=c["border"], lightcolor=c["raised"], darkcolor=c["raised"], focuscolor=c["accent"], focusthickness=1, borderwidth=1, padding=(12, 8), font=(BODY, 9, "bold"))
        style.map("YK.TButton", background=[("disabled", c["surface"]), ("active", c["border"])], foreground=[("disabled", c["muted"])], bordercolor=[("focus", c["accent"]), ("active", c["accent"])])
        style.configure("Primary.YK.TButton", background=c["accent"], foreground=c["background"], bordercolor=c["accent"], lightcolor=c["accent"], darkcolor=c["accent"], focuscolor=c["background"])
        style.map("Primary.YK.TButton", background=[("disabled", c["border"]), ("active", "#FFFFFF")], foreground=[("disabled", c["muted"]), ("!disabled", c["background"])], bordercolor=[("disabled", c["border"]), ("active", "#FFFFFF"), ("!disabled", c["accent"])], lightcolor=[("disabled", c["border"]), ("!disabled", c["accent"])], darkcolor=[("disabled", c["border"]), ("!disabled", c["accent"])])
        style.configure("Link.YK.TButton", background=c["background"], foreground=c["muted"], borderwidth=0, padding=(4, 4), font=(BODY, 9), lightcolor=c["background"], darkcolor=c["background"])
        style.map("Link.YK.TButton", background=[("active", c["raised"])], foreground=[("active", c["text"])])
        style.configure("YK.TEntry", fieldbackground=c["background"], foreground=c["text"], insertcolor=c["accent"], bordercolor=c["border"], lightcolor=c["border"], darkcolor=c["border"], padding=5)
        style.map("YK.TEntry", bordercolor=[("focus", c["accent"])], fieldbackground=[("disabled", c["raised"])], foreground=[("disabled", c["muted"])])
        style.configure("YK.Horizontal.TProgressbar", background=c["accent"], troughcolor=c["surface"], borderwidth=0, thickness=3)

    def card(self, parent, position, step, title, detail):
        frame = RoundedFrame(parent, background=COLORS["background"], surface=COLORS["surface"],
                             border=COLORS["border"], style="Card.YK.TFrame", padding=11)
        frame.grid(row=position, column=0, sticky="ew", pady=(0, 12))
        card = frame.content
        heading = ttk.Frame(card, style="Card.YK.TFrame")
        heading.pack(fill="x")
        ttk.Label(heading, text=step, style="Step.YK.TLabel").pack(side="left", padx=(0, 10))
        ttk.Label(heading, text=title, style="CardTitle.YK.TLabel").pack(side="left")
        label = ttk.Label(card, text=detail, style="CardMuted.YK.TLabel", wraplength=670)
        label.pack(fill="x", pady=(6, 0))
        card.bind("<Configure>", lambda event: wrap_label(label, max(200, event.width - 26)))
        return card

    def set_status(self, title, detail, tone="accent"):
        self.status_title.set(title)
        self.status_detail.set(detail)
        self.status_label.configure(fg=COLORS[tone])

    def folder_changed(self, *unused):
        if self.folder_refresh:
            self.root.after_cancel(self.folder_refresh)
        self.folder_refresh = self.root.after(150, self.refresh_folder)

    def refresh_folder(self):
        if self.folder_refresh:
            self.root.after_cancel(self.folder_refresh)
        self.folder_refresh = None
        if self.jobs:
            return
        target = normalize_folder_path(self.folder.get())
        count, valid, review = 0, False, False
        try:
            path = Path(target)
            valid = bool(target) and path.is_dir()
            if valid:
                count = sum(p.is_file() and not p.name.startswith("._") and p.suffix.lower() in (".psd", ".png", ".jpg", ".jpeg", ".tif", ".tiff") for p in path.iterdir())
                review = (path / "face_anchor_review/校对锚点.html").is_file()
        except (OSError, ValueError):
            valid = False
        self.material_count.set(str(count) + " 张素材" if valid else "未选择目录")
        self.scan_button.configure(state="normal" if valid and count else "disabled")
        self.review_button.configure(state="normal" if review else "disabled")
        if valid and count:
            self.set_status("就绪", "找到 %s 张素材。扫描后请校对锚点，再进入 Photoshop 试铺。" % count)
        elif valid:
            self.set_status("目录为空", "此目录没有 PSD、PNG、JPG 或 TIF 素材，请选择素材所在目录。")
        elif target:
            self.set_status("目录不可用", "请检查路径，或通过“选择目录”重新选择素材。", "danger")
        else:
            self.set_status("等待素材", "拖入素材文件夹，或点击“选择目录”。扫描在本机完成，无需联网。")

    def focus_path(self, event):
        if self.entry.instate(("!disabled",)):
            self.entry.focus_force()

    def show_path_menu(self, event):
        if self.entry.instate(("!disabled",)):
            try:
                self.path_menu.tk_popup(event.x_root, event.y_root)
            finally:
                self.path_menu.grab_release()

    def paste_path(self, event=None):
        if not self.entry.instate(("!disabled", "!readonly")):
            return "break"
        try:
            path = normalize_folder_path(clipboard_folder_path())
        except (ClipboardError, OSError):
            self.set_status("无法读取剪贴板", "请重新复制素材文件夹或目录路径，再试一次。", "danger")
            return "break"
        if not path or "\n" in path or "\r" in path:
            self.set_status("未找到可粘贴的路径", "请复制一个素材文件夹或它的目录路径。", "danger")
            return "break"
        self.set_folder_path(path)
        return "break"

    def enable_folder_drop(self):
        self.folder_drop = FolderDrop(self.root)

    def drop_folder(self, path):
        if not self.entry.instate(("!disabled", "!readonly")):
            return
        try:
            if path and Path(path).is_dir():
                self.set_folder_path(path)
                return
        except OSError:
            pass
        self.set_status("无法使用拖入内容", "请拖入一个可访问的素材文件夹。", "danger")

    def set_folder_path(self, path):
        self.folder.set(path)
        self.entry.icursor(tk.END)
        self.entry.xview(tk.END)

    def browse(self):
        chosen = filedialog.askdirectory(parent=self.root, title="选择选手素材目录")
        if chosen:
            self.set_folder_path(chosen)

    def open_path(self, path):
        try:
            os.startfile(str(Path(path).resolve()))
        except OSError as exc:
            self.set_status("无法打开", str(exc), "danger")

    def help(self):
        path = self.app / "使用说明.html"
        if not path.is_file():
            path = self.app / "packaging/使用说明.html"
        self.open_path(path)

    def review(self):
        path = Path(normalize_folder_path(self.folder.get())) / "face_anchor_review/校对锚点.html"
        if path.is_file():
            self.open_path(path)
        else:
            self.set_status("尚无校对页", "请先完成扫描，再打开锚点校对。")

    def toggle_details(self):
        self.details_open = not self.details_open
        if self.details_open:
            self.log_frame.grid()
        else:
            self.log_frame.grid_remove()
        self.details_button.configure(text="－ 收起运行记录" if self.details_open else "＋ 查看运行记录")

    def display(self, text):
        self.logbox.configure(state="normal")
        self.logbox.delete("1.0", "end")
        self.logbox.insert("end", text[-12000:])
        self.logbox.see("end")
        self.logbox.configure(state="disabled")

    def start(self, kind):
        if self.jobs:
            return
        target = normalize_folder_path(self.folder.get())
        if kind == "scan" and (not target or not Path(target).is_dir()):
            self.set_status("目录不可用", "请选择存在的素材目录。", "danger")
            self.entry.focus_set()
            return
        stamp = datetime.datetime.now().strftime("%Y%m%d-%H%M%S-%f")
        log = self.data / "logs" / (kind + "-" + stamp + ".log")
        result = log.with_suffix(".json")
        try:
            proc = subprocess.Popen(self.command("--worker", kind, "--folder", target, "--log", str(log), "--result", str(result)), creationflags=subprocess.CREATE_NO_WINDOW)
        except OSError as exc:
            self.set_status("无法启动", str(exc), "danger")
            return
        self.jobs[kind] = (proc, log, result, target)
        self.last_log = None
        self.display("")
        for button in (self.scan_button, self.browse_button, self.paste_button, self.review_button, self.ps_button, self.entry):
            button.configure(state="disabled")
        self.progress.pack(fill="x", padx=12, pady=(0, 10))
        self.progress.start(15)
        if kind == "scan":
            self.scan_button.configure(text="正在扫描…")
            self.set_status("扫描中", "正在识别人脸锚点。完成后可以打开校对页。")
        else:
            self.ps_button.configure(text="Photoshop 面板使用中…")
            self.set_status("请切换到 Photoshop", "正在请求打开铺量面板；关闭 PS 面板后，此处恢复可用。")

    def poll(self):
        if self.folder_drop is not None:
            self.folder_drop.dispatch_pending(self.drop_folder)
        for kind, (proc, log, result, target) in list(self.jobs.items()):
            if log.exists():
                try:
                    content = log.read_text(encoding="utf-8", errors="replace")
                    if content != self.last_log:
                        self.display(content)
                        self.last_log = content
                except OSError:
                    pass
            code = proc.poll()
            if code is None:
                continue
            del self.jobs[kind]
            data = {}
            try:
                data = json.loads(result.read_text(encoding="utf-8"))
            except (OSError, ValueError):
                pass
            self.progress.stop()
            self.progress.pack_forget()
            self.scan_button.configure(text="开始扫描")
            self.ps_button.configure(text="打开 Photoshop 铺量面板  →", state="normal")
            self.browse_button.configure(state="normal")
            self.paste_button.configure(state="normal")
            self.entry.configure(state="normal")
            self.refresh_folder()
            if kind == "scan" and code in (0, 2):
                self.set_status("扫描完成" if code == 0 else "部分素材需要校对", "打开锚点校对页，确认发顶、下巴与鼻梁后再试铺。", "success" if code == 0 else "accent")
            elif kind == "photoshop" and code == 0:
                self.set_status("面板已关闭", "可以再次打开铺量面板，或选择另一批素材。", "success")
            else:
                self.set_status("扫描失败" if kind == "scan" else "未能打开 Photoshop 面板", data.get("error") or "任务中断，请查看运行记录或日志目录后重试。", "danger")
                if not self.details_open:
                    self.toggle_details()
        self.poll_id = self.root.after(400, self.poll)

    def close(self):
        if self.jobs:
            self.set_status("任务尚未结束", "请等待扫描完成，或关闭 Photoshop 铺量面板后再退出。")
            return
        self.root.after_cancel(self.poll_id)
        if self.folder_refresh:
            self.root.after_cancel(self.folder_refresh)
        self.root.destroy()


def run_desktop(app, data, version, command, initial_folder="", start_scan=False):
    root = tk.Tk()
    ui = Launcher(root, app, data, version, command, initial_folder)
    root.after_idle(ui.enable_folder_drop)
    if start_scan and initial_folder:
        root.after(500, lambda: ui.start("scan"))
    root.mainloop()
    return 0
