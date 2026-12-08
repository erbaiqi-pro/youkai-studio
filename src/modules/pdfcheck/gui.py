from __future__ import annotations

import json
import os
import queue
import sys
import threading
import uuid
from datetime import datetime
from pathlib import Path
import tkinter as tk
from tkinter import filedialog, messagebox, ttk

from PIL import Image, ImageTk

from workspace_style import RoundedFrame

from .core import (Cancelled, LIMITATION, Options, all_changes, annotated, compare_pdfs,
                   save_result, summary)
from .report import LABELS, export_report


BG, NAVY, INK, MUTED, BLUE = "#101113", "#1c1e22", "#ececec", "#a0a6ae", "#f9ff00"


def app_home():
    return Path(os.environ["YOUKAI_DATA"]) if os.environ.get("YOUKAI_DATA") else Path(sys.executable).parent


class App(tk.Tk):
    def __init__(self):
        super().__init__()
        self.title("PDF 印前自检 · 本地比较")
        self.geometry("1440x940")
        self.minsize(1100, 670)
        self.configure(bg=BG)
        self.result = None
        self.directory = None
        self.events = queue.Queue()
        self.cancel = threading.Event()
        self.busy = False
        self.page_index = 0
        self.change_refs = []
        self.selected_change = None
        self.zoom = 1.0
        self.photos = []
        self.old = tk.StringVar()
        self.new = tk.StringVar()
        self.mode = tk.StringVar(value="印前精细（300 DPI）")
        self.pairing = tk.StringVar(value="按页码比较（推荐）")
        self.view = tk.StringVar(value="双页对照")
        self.status = tk.StringVar(value="选择旧版和新版 PDF，开始检查两次导出之间的变化。")
        self.stats = tk.StringVar(value="尚未比较")
        self.build()
        self.after(100, self.drain)
        self.protocol("WM_DELETE_WINDOW", self.close)
        self.bind("<F7>", lambda e: self.next_change(-1))
        self.bind("<F8>", lambda e: self.next_change(1))
        self.bind("<Control-e>", lambda e: self.mark("expected"))
        self.bind("<Control-u>", lambda e: self.mark("unexpected"))

    def build(self):
        style = ttk.Style(self)
        style.theme_use("clam")
        style.configure("TFrame", background=BG)
        style.configure("TLabel", background=BG, foreground=INK, font=("Microsoft YaHei UI", 10))
        style.configure("Card.TFrame", background=NAVY)
        style.configure("Card.TLabel", background=NAVY, foreground=INK)
        style.configure("TButton", font=("Microsoft YaHei UI", 10), padding=(10, 6))
        style.configure("Accent.TButton", background=BLUE, foreground=BG)
        style.map("Accent.TButton", background=[("active", "#ffffff")])
        style.configure("Treeview", font=("Microsoft YaHei UI", 10), rowheight=30, foreground=INK, fieldbackground="#191b1f", background="#191b1f")
        style.configure("Treeview.Heading", font=("Microsoft YaHei UI", 10, "bold"))
        style.configure("TCombobox", padding=5, fieldbackground="#191b1f", background="#25282e", foreground=INK, arrowcolor=INK)
        style.map("TCombobox", fieldbackground=[("readonly", "#191b1f")], foreground=[("readonly", INK)])
        style.configure("TEntry", fieldbackground="#191b1f", foreground=INK, insertcolor=BLUE, bordercolor="#363a41", padding=6)
        style.configure("TButton", background="#25282e", foreground=INK, bordercolor="#363a41", lightcolor="#25282e", darkcolor="#25282e", focuscolor=BLUE)
        style.map("TButton", background=[("active", "#363a41"), ("disabled", "#191b1f")], foreground=[("disabled", "#686d75")])
        style.configure("Accent.TButton", background=BLUE, foreground=BG, lightcolor=BLUE, darkcolor=BLUE)
        style.map("Accent.TButton", background=[("active", "#ffffff"), ("disabled", "#363a41")], foreground=[("!disabled", BG)])
        style.configure("Treeview.Heading", background="#25282e", foreground=INK, relief="flat")
        style.map("Treeview", background=[("selected", "#484b1a")], foreground=[("selected", "#f9ff00")])
        style.configure("Horizontal.TProgressbar", background=BLUE, troughcolor="#25282e", borderwidth=0)
        style.configure("TScrollbar", background="#363a41", troughcolor=BG, arrowcolor=INK)
        self.option_add("*TCombobox*Listbox.background", "#191b1f")
        self.option_add("*TCombobox*Listbox.foreground", INK)
        top = tk.Frame(self, bg=NAVY, padx=22, pady=15)
        # The host supplies the page header.
        top.destroy()
        def card(parent, **kwargs):
            return RoundedFrame(parent, background=BG, surface=NAVY, border="#34373e", style="Card.TFrame", **kwargs)

        input_card = card(self)
        input_card.pack(fill="x", padx=8)
        files = ttk.Frame(input_card.content, padding=(8, 8, 8, 12), style="Card.TFrame")
        files.pack(fill="x")
        for row, (label, var) in enumerate((("旧版 · 已确认的稿件", self.old), ("新版 · 本次导出稿件", self.new))):
            ttk.Label(files, text=label, width=21, style="Card.TLabel").grid(row=row, column=0, sticky="w", pady=4)
            ttk.Entry(files, textvariable=var).grid(row=row, column=1, sticky="ew", padx=8)
            ttk.Button(files, text="选择 PDF", command=lambda v=var: self.pick(v)).grid(row=row, column=2)
        files.columnconfigure(1, weight=1)
        settings = ttk.Frame(input_card.content, padding=(8, 0, 8, 6), style="Card.TFrame")
        settings.pack(fill="x")
        ttk.Combobox(settings, state="readonly", textvariable=self.mode, width=25,
                     values=("印前精细（300 DPI）", "严格检查（300 DPI / 零容差）", "快速预览（150 DPI）", "超精细（600 DPI / 零容差）")).pack(side="left")
        ttk.Combobox(settings, state="readonly", textvariable=self.pairing, width=24,
                     values=("按页码比较（推荐）", "自动匹配（有插入或删除页）")).pack(side="left", padx=8)
        self.start_button = ttk.Button(settings, text="开始自检", style="Accent.TButton", command=self.start)
        self.start_button.pack(side="left", padx=5)
        self.cancel_button = ttk.Button(settings, text="取消", command=self.cancel.set, state="disabled")
        self.cancel_button.pack(side="left")
        ttk.Button(settings, text="打开已有结果", command=self.load).pack(side="right")
        self.export_button = ttk.Button(settings, text="导出复核报告", command=self.export, state="disabled")
        self.export_button.pack(side="right", padx=8)
        band_card = card(self, padding=(10, 6))
        band_card.pack(fill="x", padx=8)
        band = band_card.content
        tk.Label(band, textvariable=self.stats, fg=INK, bg="#1c1e22", font=("Microsoft YaHei UI", 11, "bold")).pack(side="left")
        ttk.Button(band, text="检测范围", command=lambda: messagebox.showinfo("检测范围", LIMITATION + "\n\n默认不自动对齐，不忽略出血和页边距。比较后请复核预期修改之外的差异。\n严格模式可检查标准模式容差以内的微小颜色变化。", parent=self)).pack(side="right")
        body = ttk.Panedwindow(self, orient="horizontal")
        body.pack(fill="both", expand=True, padx=18, pady=12)
        side_card = card(body, width=315)
        body.add(side_card, weight=0)
        side = side_card.content
        ttk.Label(side, text="01  页面映射", font=("Microsoft YaHei UI", 11, "bold"), style="Card.TLabel").pack(anchor="w", pady=(0, 6))
        self.pages = ttk.Treeview(side, show="headings", columns=("page", "count"), height=6, selectmode="browse")
        self.pages.heading("page", text="旧版 → 新版")
        self.pages.heading("count", text="检查项")
        self.pages.column("page", width=205, stretch=True)
        self.pages.column("count", width=65, stretch=False, anchor="center")
        self.pages.pack(fill="x")
        self.pages.bind("<<TreeviewSelect>>", self.select_page)
        ttk.Label(side, text="02  逐项复核", font=("Microsoft YaHei UI", 11, "bold"), style="Card.TLabel").pack(anchor="w", pady=(14, 5))
        list_frame = ttk.Frame(side, style="Card.TFrame")
        list_frame.pack(fill="both", expand=True)
        self.changes = tk.Listbox(list_frame, font=("Microsoft YaHei UI", 10), borderwidth=0,
                                  bg="#191b1f", fg=INK, selectforeground=BG, selectbackground=BLUE, activestyle="none", exportselection=False, width=36)
        self.changes.pack(side="left", fill="both", expand=True)
        scroll = ttk.Scrollbar(list_frame, command=self.changes.yview)
        scroll.pack(side="right", fill="y")
        self.changes.configure(yscrollcommand=scroll.set)
        self.changes.bind("<<ListboxSelect>>", self.select_change)
        actions = ttk.Frame(side, padding=(0, 8, 0, 0), style="Card.TFrame")
        actions.pack(fill="x")
        ttk.Button(actions, text="✓ 预期修改", command=lambda: self.mark("expected")).pack(side="left", fill="x", expand=True)
        ttk.Button(actions, text="! 疑似误改", command=lambda: self.mark("unexpected")).pack(side="left", fill="x", expand=True, padx=(5, 0))
        ttk.Button(side, text="恢复为待复核", command=lambda: self.mark("pending")).pack(fill="x", pady=5)
        detail_frame = ttk.Frame(side, style="Card.TFrame")
        detail_frame.pack(fill="x")
        self.detail = tk.Text(detail_frame, height=7, width=33, wrap="word", font=("Microsoft YaHei UI", 9),
                              bg="#191b1f", fg=INK, insertbackground=BLUE, relief="flat", padx=9, pady=9, state="disabled")
        self.detail.pack(side="left", fill="both", expand=True)
        detail_scroll = ttk.Scrollbar(detail_frame, command=self.detail.yview)
        detail_scroll.pack(side="right", fill="y")
        self.detail.configure(yscrollcommand=detail_scroll.set)
        right = ttk.Frame(body, padding=(12, 0, 0, 0))
        body.add(right, weight=1)
        controls = ttk.Frame(right)
        controls.pack(fill="x", pady=(0, 7))
        view_combo = ttk.Combobox(controls, state="readonly", textvariable=self.view, width=14,
                                  values=("双页对照", "半透明叠加", "差异像素"))
        view_combo.pack(side="left")
        view_combo.bind("<<ComboboxSelected>>", lambda e: self.draw())
        ttk.Button(controls, text="−", width=3, command=lambda: self.change_zoom(0.8)).pack(side="left", padx=(8, 2))
        ttk.Button(controls, text="+", width=3, command=lambda: self.change_zoom(1.25)).pack(side="left")
        ttk.Button(controls, text="适合窗口", command=self.fit).pack(side="left", padx=5)
        ttk.Button(controls, text="100%", command=lambda: self.change_zoom(absolute=1)).pack(side="left")
        ttk.Button(controls, text="下一项 F8", command=lambda: self.next_change(1)).pack(side="right")
        ttk.Button(controls, text="上一项 F7", command=lambda: self.next_change(-1)).pack(side="right", padx=4)
        self.page_note = ttk.Label(right, text="粉框：待复核  ·  绿框：预期修改  ·  橙框：疑似误改", foreground=MUTED)
        self.page_note.pack(anchor="w", pady=(0, 5))
        preview_card = card(right)
        preview_card.pack(fill="both", expand=True)
        panel = preview_card.content
        self.canvases = []
        self.canvas_labels = []
        self.canvas_frames = []
        for col, title in enumerate(("旧版 · 基准", "新版 · 本次导出")):
            frame = ttk.Frame(panel, style="Card.TFrame")
            frame.grid(row=0, column=col, sticky="nsew", padx=(0, 6) if col == 0 else (0, 0))
            self.canvas_frames.append(frame)
            label = ttk.Label(frame, text=title, anchor="center", style="Card.TLabel")
            label.pack(fill="x", pady=(0, 5))
            self.canvas_labels.append(label)
            canvas = tk.Canvas(frame, bg="#222429", highlightthickness=0)
            canvas.pack(fill="both", expand=True)
            sb = ttk.Scrollbar(frame, orient="horizontal", command=lambda *args: self.scroll_x(*args))
            sb.pack(fill="x")
            canvas.configure(xscrollcommand=sb.set)
            canvas.bind("<MouseWheel>", self.wheel)
            canvas.bind("<Control-MouseWheel>", lambda e: self.change_zoom(1.15 if e.delta > 0 else 1/1.15))
            canvas.bind("<ButtonPress-1>", self.drag_start)
            canvas.bind("<B1-Motion>", self.drag_move)
            canvas.bind("<ButtonRelease-1>", self.click_image)
            canvas.create_text(170, 150, text="选择两份 PDF 后开始比较", fill=MUTED, font=("Microsoft YaHei UI", 13))
            self.canvases.append(canvas)
            panel.columnconfigure(col, weight=1)
        panel.rowconfigure(0, weight=1)
        self.panel = panel
        bar = ttk.Frame(self, padding=(20, 0, 20, 12))
        bar.pack(fill="x")
        ttk.Label(bar, textvariable=self.status).pack(side="left", fill="x", expand=True)
        self.progress = ttk.Progressbar(bar, length=230, maximum=100)
        self.progress.pack(side="right")

    def pick(self, var):
        path = filedialog.askopenfilename(parent=self, title="选择 PDF", filetypes=[("PDF 文件", "*.pdf")])
        if path:
            var.set(path)

    def start(self):
        if self.busy:
            return
        old, new = Path(self.old.get()), Path(self.new.get())
        if not old.is_file() or not new.is_file():
            messagebox.showerror("请选择文件", "请先选择旧版和新版 PDF。", parent=self); return
        strict = "严格" in self.mode.get() or "600" in self.mode.get()
        opts = Options(dpi=600 if "600" in self.mode.get() else 150 if "150" in self.mode.get() else 300,
                       tolerance=0 if strict else 4, min_pixels=1 if strict else 2,
                       pairing="auto" if "自动" in self.pairing.get() else "index")
        folder = app_home() / "自检结果" / (datetime.now().strftime("%Y%m%d_%H%M%S_") + uuid.uuid4().hex[:6])
        self.busy = True
        self.cancel.clear()
        self.start_button.configure(state="disabled")
        self.export_button.configure(state="disabled")
        self.cancel_button.configure(state="normal")
        self.status.set("准备比较…")
        self.progress["value"] = 0

        def worker():
            try:
                result = compare_pdfs(old, new, folder, opts,
                                      progress=lambda msg, val: self.events.put(("progress", msg, val)),
                                      cancelled=self.cancel.is_set)
                self.events.put(("done", result, folder))
            except Exception as exc:
                self.events.put(("error", exc))
        threading.Thread(target=worker, daemon=True).start()

    def drain(self):
        try:
            while True:
                event = self.events.get_nowait()
                if event[0] == "progress":
                    self.status.set(event[1]); self.progress["value"] = event[2]
                elif event[0] == "done":
                    self.finish_busy()
                    self.install(event[1], event[2])
                elif event[0] == "error":
                    self.finish_busy()
                    self.status.set("比较已取消。" if isinstance(event[1], Cancelled) else "比较失败，未生成完整检查结论。")
                    if not isinstance(event[1], Cancelled):
                        messagebox.showerror("比较失败", str(event[1]), parent=self)
        except queue.Empty:
            pass
        self.after(100, self.drain)

    def finish_busy(self):
        self.busy = False
        self.start_button.configure(state="normal")
        self.cancel_button.configure(state="disabled")
        if self.result:
            self.export_button.configure(state="normal")

    def install(self, result, directory):
        self.result, self.directory = result, Path(directory)
        self.old.set(result["old"]["path"]); self.new.set(result["new"]["path"])
        self.export_button.configure(state="normal")
        self.pages.delete(*self.pages.get_children())
        self.pages.insert("", "end", iid="doc", values=("文档级检查", len(result["document_changes"])))
        for i, p in enumerate(result["pages"]):
            self.pages.insert("", "end", iid=str(i), values=("P%s  →  P%s" % (p["old_page"] or "—", p["new_page"] or "—"), len(p["changes"])))
        first = "doc" if result["document_changes"] else str(next((i for i,p in enumerate(result["pages"]) if p["changes"]), 0))
        self.pages.selection_set(first)
        self.page_index = -1 if first == "doc" else int(first)
        self.refresh_list()
        self.after(100, self.fit)
        self.update_summary()
        self.status.set("结果已保存在：%s" % directory)
        if result["warnings"]:
            messagebox.showwarning("比较完成，请留意检测设置", "\n\n".join(result["warnings"][:8]) + ("\n其余提示见导出报告。" if len(result["warnings"]) > 8 else ""), parent=self)

    def select_page(self, event=None):
        if not self.result or not self.pages.selection():
            return
        sel = self.pages.selection()[0]
        next_index = -1 if sel == "doc" else int(sel)
        if next_index == self.page_index:
            return
        self.page_index = next_index
        self.selected_change = None
        self.refresh_list()
        self.fit()

    def current_changes(self):
        if not self.result:
            return []
        return self.result["document_changes"] if self.page_index < 0 else self.result["pages"][self.page_index]["changes"]

    def refresh_list(self):
        self.change_refs = self.current_changes()
        current = self.selected_change
        self.changes.delete(0, "end")
        for i, c in enumerate(self.change_refs):
            self.changes.insert("end", "%s · %s · %s" % (LABELS[c["review"]], c["kind"], c["title"]))
            self.changes.itemconfig(i, fg={"pending": INK, "expected": "#85e4b1", "unexpected": "#ffbb70"}[c["review"]])
            if c["id"] == current:
                self.changes.selection_set(i)
        self.set_detail("点击差异项查看说明；可点击画面中的差异框定位。\n\nCtrl+E：预期修改\nCtrl+U：疑似误改\n滚轮：同步滚动；拖动：平移\nCtrl+滚轮：缩放")

    def select_change(self, event=None):
        sel = self.changes.curselection()
        if not sel:
            return
        c = self.change_refs[sel[0]]
        self.selected_change = c["id"]
        detail = "%s · %s\n复核状态：%s" % (c["kind"], c["title"], LABELS[c["review"]])
        if "before" in c:
            detail += "\n\n旧版：%s\n\n新版：%s" % (self.format_value(c["before"]), self.format_value(c.get("after")))
        if c.get("bbox"):
            detail += "\n\n像素范围：%s" % c["bbox"]
        self.set_detail(detail)
        self.draw()
        if c.get("bbox"):
            self.center(c["bbox"])

    @staticmethod
    def format_value(value):
        return json.dumps(value, ensure_ascii=False, indent=2) if isinstance(value, (dict, list)) else ("（无）" if value is None else str(value))

    def set_detail(self, value):
        self.detail.configure(state="normal")
        self.detail.delete("1.0", "end"); self.detail.insert("1.0", value)
        self.detail.configure(state="disabled")

    def update_summary(self):
        s = summary(self.result)
        self.stats.set("%s / %s 组页面有差异    ·    %s 项待复核    ·    %s 项预期修改    ·    %s 项疑似误改" % (
            s["changed_pages"], s["pages"], s["pending"], s["expected"], s["unexpected"]))

    def mark(self, state):
        if not self.result or self.busy or not self.changes.curselection():
            return
        idx = self.changes.curselection()[0]
        old_state = self.change_refs[idx]["review"]
        self.change_refs[idx]["review"] = state
        try:
            save_result(self.result, self.directory)
        except OSError as exc:
            self.change_refs[idx]["review"] = old_state
            messagebox.showerror("保存失败", str(exc), parent=self); return
        self.refresh_list(); self.changes.selection_set(idx)
        self.update_summary(); self.select_change()

    def next_change(self, direction):
        if not self.result:
            return
        refs = [(-1, i) for i in range(len(self.result["document_changes"]))]
        refs += [(p, i) for p, page in enumerate(self.result["pages"]) for i in range(len(page["changes"]))]
        if not refs:
            return
        cur = (self.page_index, self.changes.curselection()[0]) if self.changes.curselection() else None
        pos = (refs.index(cur) + direction) % len(refs) if cur in refs else (0 if direction > 0 else len(refs)-1)
        p, idx = refs[pos]
        self.pages.selection_set("doc" if p < 0 else str(p))
        self.page_index = p
        self.refresh_list()
        self.changes.selection_set(idx); self.changes.see(idx)
        # Tree selection events are queued; apply after page refresh.
        self.after_idle(lambda i=idx: self.focus_index(i))

    def focus_index(self, idx):
        self.changes.selection_clear(0, "end"); self.changes.selection_set(idx)
        self.changes.see(idx); self.select_change()

    def draw(self):
        if not self.result:
            return
        if self.page_index < 0:
            for canvas in self.canvases:
                canvas.delete("all")
                canvas.create_text(30, 50, text="文档级检查\n请在左侧复核页数、输出意图等变化。", anchor="nw", fill=INK, font=("Microsoft YaHei UI", 12))
            return
        page = self.result["pages"][self.page_index]
        self.page_note.configure(text="%s DPI · 差异面积 %.5f%%  %s" % (page["dpi"], page["changed_ratio"]*100, page["warning"][:65]))
        double = self.view.get() == "双页对照"
        if double:
            self.canvas_frames[1].grid()
            self.panel.columnconfigure(1, weight=1)
        else:
            self.canvas_frames[1].grid_remove()
            self.panel.columnconfigure(1, weight=0)
        self.photos = []
        images = []
        keys = ("old", "new") if double else (("diff",) if self.view.get() == "差异像素" else ("old", "new"))
        for key in keys:
            with Image.open(self.directory / page["images"][key]) as im:
                images.append(im.convert("RGB"))
        if self.view.get() == "半透明叠加":
            images = [Image.blend(images[0], images[1], 0.5)]
        labels = ("旧版 P%s" % (page["old_page"] or "—"), "新版 P%s" % (page["new_page"] or "—")) if double else (self.view.get(),)
        for canvas, label, im, title in zip(self.canvases, self.canvas_labels, images, labels):
            im = annotated(im, page["changes"], self.selected_change)
            size = (max(1, int(im.width*self.zoom)), max(1, int(im.height*self.zoom)))
            # Display is bounded; comparison and cached images retain full precision.
            if size[0]*size[1] > 45000000:
                self.zoom *= (45000000/(size[0]*size[1]))**0.5
                size = (max(1, int(im.width*self.zoom)), max(1, int(im.height*self.zoom)))
            photo = ImageTk.PhotoImage(im.resize(size, Image.Resampling.LANCZOS))
            self.photos.append(photo)
            canvas.delete("all")
            canvas.create_image(0, 0, image=photo, anchor="nw")
            canvas.configure(scrollregion=(0, 0, *size))
            label.configure(text="%s   ·   %.0f%%" % (title, self.zoom*100))

    def fit(self):
        if not self.result or self.page_index < 0:
            self.draw(); return
        page = self.result["pages"][self.page_index]
        self.update_idletasks()
        available = self.panel.winfo_width() / (2 if self.view.get() == "双页对照" else 1) - 18
        self.zoom = max(0.03, min(available/page["width"], (self.canvases[0].winfo_height()-12)/page["height"]))
        self.draw()
        for canvas in self.canvases:
            canvas.xview_moveto(0); canvas.yview_moveto(0)

    def change_zoom(self, factor=1, absolute=None):
        self.zoom = min(4, max(0.03, absolute if absolute is not None else self.zoom*factor))
        self.draw()

    def center(self, bbox):
        page = self.result["pages"][self.page_index]
        x, y = (bbox[0]+bbox[2])/2*self.zoom, (bbox[1]+bbox[3])/2*self.zoom
        for canvas in self.canvases:
            canvas.xview_moveto(max(0, (x-canvas.winfo_width()/2)/(page["width"]*self.zoom)))
            canvas.yview_moveto(max(0, (y-canvas.winfo_height()/2)/(page["height"]*self.zoom)))

    def wheel(self, event):
        for canvas in self.canvases:
            canvas.yview_scroll(int(-event.delta/120)*3, "units")
        return "break"

    def scroll_x(self, *args):
        for canvas in self.canvases:
            canvas.xview(*args)

    def drag_start(self, event):
        self.drag_origin = (event.x_root, event.y_root)
        for canvas in self.canvases:
            canvas.scan_mark(event.x, event.y)

    def drag_move(self, event):
        for canvas in self.canvases:
            canvas.scan_dragto(event.x, event.y, gain=1)

    def click_image(self, event):
        if not self.result or self.page_index < 0 or not hasattr(self, "drag_origin"):
            return
        if abs(event.x_root-self.drag_origin[0]) + abs(event.y_root-self.drag_origin[1]) > 6:
            return
        canvas = event.widget
        x, y = canvas.canvasx(event.x)/self.zoom, canvas.canvasy(event.y)/self.zoom
        for i, c in enumerate(self.current_changes()):
            b = c.get("bbox")
            if b and b[0]-5 <= x <= b[2]+5 and b[1]-5 <= y <= b[3]+5:
                self.focus_index(i); return

    def export(self):
        if not self.result or self.busy:
            return
        target = filedialog.asksaveasfilename(parent=self, title="保存本地复核报告", initialfile="PDF自检报告.html", defaultextension=".html", filetypes=[("HTML 报告", "*.html")])
        if not target:
            return
        try:
            self.status.set("正在生成报告…"); self.update_idletasks()
            path = export_report(self.result, self.directory, target)
            self.status.set("报告已保存：%s" % path)
            os.startfile(str(path))
        except Exception as exc:
            messagebox.showerror("导出失败", str(exc), parent=self)

    def load(self):
        if self.busy:
            return
        path = filedialog.askopenfilename(parent=self, title="打开结果目录中的 result.json", initialdir=str(app_home()/"自检结果"), filetypes=[("比较结果", "result.json")])
        if not path:
            return
        try:
            result = json.loads(Path(path).read_text(encoding="utf-8"))
            if result.get("version") != 1 or not result.get("complete"):
                raise ValueError("此文件不是完整的比较结果。")
            base = Path(path).parent.resolve()
            for c in all_changes(result):
                if c["review"] not in LABELS:
                    raise ValueError("复核状态无效。")
            for p in result["pages"]:
                for name in p["images"].values():
                    image_path = (base / name).resolve()
                    if image_path.parent != base or not image_path.is_file():
                        raise ValueError("结果图片丢失或路径无效，请保留完整结果目录。")
            self.install(result, base)
        except Exception as exc:
            messagebox.showerror("读取失败", str(exc), parent=self)

    def close(self):
        if self.busy:
            self.status.set("请先取消比较，等待当前任务结束后再退出。")
            return
        self.destroy()


def run():
    if sys.platform == "win32":
        try:
            import ctypes
            ctypes.windll.shcore.SetProcessDpiAwareness(1)
        except (AttributeError, OSError):
            pass
    App().mainloop()
