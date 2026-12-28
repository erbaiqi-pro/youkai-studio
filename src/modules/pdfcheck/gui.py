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

from .core import (Cancelled, Options, all_changes, annotated, compare_pdfs,
                   save_result, summary)
from .report import LABELS, export_report
from .proofs import parse_plan
from .feedback import clipboard_screenshot, read_feedback, screenshot_image, sheet_references
from .review import find_comparison, opinion, priority, read_result, state as page_state
from .review_ui import ReviewTools

from .workspace import Action, Workspace, MODES, PAIRS, PROOF_MODE, face, popup
from . import auto_report
from .evidence import PROOF_REVISION


BG, NAVY, INK, MUTED, BLUE = "#101113", "#1c1e22", "#ececec", "#a0a6ae", "#f9ff00"


def app_home():
    return Path(os.environ["YOUKAI_DATA"]) if os.environ.get("YOUKAI_DATA") else Path(sys.executable).parent


class App(Workspace,ReviewTools,tk.Tk):
    def __init__(self):
        super().__init__()
        self.title("PDF 自检 · 效果图核对与审稿")
        self.geometry("1440x940")
        self.minsize(960, 555)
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
        self.auto_fit = True
        self.resize_timer = None
        self.photos = []
        self.old = tk.StringVar()
        self.new = tk.StringVar()
        self.mode = tk.StringVar(value=PROOF_MODE)
        self.plan = ""
        self.filter_mode = tk.StringVar(value="全部页面")
        self.pairing = tk.StringVar(value="按页码比较（推荐）")
        self.view = tk.StringVar(value="双页对照")
        self.status = tk.StringVar(value="本地核对，完成后自动生成 PDF 报告。")
        self.stats = tk.StringVar(value="尚未比较")
        self.init_review()
        self.build()
        self.after(100, self.drain)
        self.protocol("WM_DELETE_WINDOW", self.close)
        self.bind("<F7>", lambda e: self.next_change(-1))
        self.bind("<F8>", lambda e: self.next_change(1))
        self.bind("<Control-e>", lambda e: self.mark("expected"))
        self.bind("<Control-u>", lambda e: self.mark("unexpected"))
        self.bind("<Escape>", lambda e: self.summary_view() if self.screen=="inspect" else None)
        self.bind("<Return>", lambda e: self.start() if self.screen=="setup" and self.old.get() and self.new.get() else None)

    def build(self):
        style = ttk.Style(self)
        style.theme_use("clam")
        style.configure("TFrame", background=BG)
        style.configure("Review.TCheckbutton", background=BG, foreground=INK, font=("Microsoft YaHei UI",10))
        style.map("Review.TCheckbutton", background=[("active", NAVY)])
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
        style.configure("Horizontal.TProgressbar",background=BLUE,troughcolor="#292c32",bordercolor=BG,
                        lightcolor=BLUE,darkcolor=BLUE,thickness=7,borderwidth=0)
        style.configure("TScrollbar", background="#363a41", troughcolor=BG, arrowcolor=INK)
        self.option_add("*TCombobox*Listbox.background", "#191b1f")
        self.option_add("*TCombobox*Listbox.foreground", INK)
        style.configure("Treeview",borderwidth=0,lightcolor=NAVY,darkcolor=NAVY,relief="flat")
        style.layout("Treeview",[("Treeview.treearea",{"sticky":"nswe"})])
        style.configure("TPanedwindow",background=BG)
        style.configure("Sash",sashthickness=4,gripcount=0)
        style.configure("TScrollbar",background="#33373e",borderwidth=0,bordercolor=NAVY,troughcolor=NAVY,
                        arrowcolor=MUTED,darkcolor=NAVY,lightcolor=NAVY,arrowsize=12)
        style.configure("TCombobox",bordercolor="#393e45",lightcolor=NAVY,darkcolor=NAVY)
        style.map("TScrollbar",background=[("disabled",NAVY),("active","#5c6470")],
                  arrowcolor=[("disabled",NAVY)])
        style.configure("TButton",padding=(8,5),borderwidth=0)
        self.build_workspace()
        self.build_inspector(self.frames["inspect"])

    def build_inspector(self,host):
        def card(parent, **kwargs):
            return RoundedFrame(parent, background=BG, surface=NAVY, border="#303238", style="Card.TFrame", **kwargs)

        band = tk.Frame(host,bg=BG)
        band.pack(fill="x",padx=9,pady=(0,10))
        Action(band,"结果概览",self.summary_view,118,"back","line",38).pack(side="left")
        Action(band,"审核意见",self.review_note,119,"notes","line",38).pack(side="right")
        Action(band,"AI 审稿",self.cloud_dialog,108,"ai",height=38).pack(side="right",padx=5)
        tk.Label(band,textvariable=self.stats,fg=MUTED,bg=BG,font=face(13),anchor="w").pack(side="left",padx=18,fill="x",expand=True)
        body = ttk.Panedwindow(host, orient="horizontal")
        body.pack(fill="both", expand=True, padx=10, pady=(0,9))
        side_card = card(body, width=315)
        body.add(side_card, weight=0)
        side = side_card.content
        side.columnconfigure(0, weight=1)
        side.rowconfigure(1, weight=4, minsize=85)
        side.rowconfigure(3, weight=3, minsize=48)
        side.rowconfigure(6, weight=2, minsize=58)
        page_band = ttk.Frame(side, style="Card.TFrame")
        page_band.grid(row=0, column=0, sticky="ew", pady=(0, 3))
        ttk.Label(page_band, text="页面", font=face(15,True), style="Card.TLabel").pack(side="left",padx=7)
        filters = ttk.Combobox(page_band, state="readonly", textvariable=self.filter_mode, width=14,
                               values=("全部页面", "优先复核", "有单页变化", "有反馈", "有共性变化", "有审核意见"))
        filters.pack(side="right")
        filters.bind("<<ComboboxSelected>>", lambda e: self.populate_pages())
        tree_box = ttk.Frame(side, style="Card.TFrame")
        tree_box.grid(row=1, column=0, sticky="nsew")
        self.pages = ttk.Treeview(tree_box, show="headings", columns=("page", "count"), height=2, selectmode="browse")
        self.pages.heading("page", text="页码与状态")
        self.pages.heading("count", text="检查项")
        self.pages.column("page", width=218, stretch=True)
        self.pages.column("count", width=55, stretch=False, anchor="center")
        self.pages.tag_configure("alert", foreground="#ffbb70")
        self.pages.pack(side="left", fill="both", expand=True)
        tree_scroll = ttk.Scrollbar(tree_box, command=self.pages.yview)
        tree_scroll.pack(side="right", fill="y")
        self.pages.configure(yscrollcommand=tree_scroll.set)
        self.pages.bind("<<TreeviewSelect>>", self.select_page)
        ttk.Label(side, text="变化明细", font=face(15,True), style="Card.TLabel").grid(row=2, column=0, sticky="w", padx=7,pady=(9,5))
        list_frame = ttk.Frame(side, style="Card.TFrame")
        list_frame.grid(row=3, column=0, sticky="nsew")
        self.changes = tk.Listbox(list_frame, font=("Microsoft YaHei UI", 10), borderwidth=0, highlightthickness=0, height=2,
                                  bg="#191b1f", fg=INK, selectforeground=BG, selectbackground=BLUE, activestyle="none", exportselection=False, width=36)
        self.changes.pack(side="left", fill="both", expand=True)
        scroll = ttk.Scrollbar(list_frame, command=self.changes.yview)
        scroll.pack(side="right", fill="y")
        self.changes.configure(yscrollcommand=scroll.set)
        self.changes.bind("<<ListboxSelect>>", self.select_change)
        actions = ttk.Frame(side, padding=(0, 4, 0, 0), style="Card.TFrame")
        actions.grid(row=4, column=0, sticky="ew")
        ttk.Button(actions, text="✓ 预期修改", command=lambda: self.mark("expected")).pack(side="left", fill="x", expand=True)
        ttk.Button(actions, text="! 疑似误改", command=lambda: self.mark("unexpected")).pack(side="left", fill="x", expand=True, padx=(5, 0))
        self.mark_bar=actions
        self.more_marks=Action(actions,"",self.mark_options,39,"more",height=34,bg=NAVY)
        self.more_marks.pack(side="right",padx=(5,0))
        self.mark_bar.grid_remove()
        detail_frame = ttk.Frame(side, style="Card.TFrame")
        detail_frame.grid(row=6, column=0, sticky="nsew")
        self.detail = tk.Text(detail_frame, height=2, width=33, wrap="word", font=("Microsoft YaHei UI", 9),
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
        view_combo.bind("<<ComboboxSelected>>", lambda e: self.fit())
        ttk.Button(controls, text="−", width=3, command=lambda: self.change_zoom(0.8)).pack(side="left", padx=(8, 2))
        ttk.Button(controls, text="+", width=3, command=lambda: self.change_zoom(1.25)).pack(side="left")
        ttk.Button(controls, text="适合窗口", command=self.fit).pack(side="left", padx=5)
        ttk.Button(controls, text="100%", command=lambda: self.change_zoom(absolute=1)).pack(side="left")
        ttk.Button(controls, text="下一项 F8",width=10,command=lambda: self.next_change(1)).pack(side="right")
        ttk.Button(controls, text="上一项 F7",width=10,command=lambda: self.next_change(-1)).pack(side="right", padx=4)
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
            canvas = tk.Canvas(frame, bg="#16181b", highlightthickness=0,width=1,height=1)
            canvas.pack(fill="both", expand=True)
            canvas.bind("<MouseWheel>", self.wheel)
            canvas.bind("<Shift-MouseWheel>",lambda e:self.scroll_x("scroll",int(-e.delta/120)*3,"units"))
            canvas.bind("<Control-MouseWheel>", lambda e: self.change_zoom(1.15 if e.delta > 0 else 1/1.15))
            canvas.bind("<ButtonPress-1>", self.drag_start)
            canvas.bind("<B1-Motion>", self.drag_move)
            canvas.bind("<ButtonRelease-1>", self.click_image)
            self.canvases.append(canvas)
            panel.columnconfigure(col, weight=1)
        panel.rowconfigure(0, weight=1)
        self.panel = panel
        panel.bind("<Configure>",self.resize_preview)

    def pick(self, var):
        if self.busy:
            return
        old = var is self.old
        other = self.new.get() if old else self.old.get()
        folder = Path(var.get() or other).parent if var.get() or other else None
        path = filedialog.askopenfilename(parent=self,title="选择旧版 PDF" if old else "选择新版 PDF",
                  initialdir=str(folder) if folder else None,filetypes=[("PDF 文件", "*.pdf")])
        if path:
            self.tiles[0 if old else 1].accept(path)

    def edit_plan(self):
        if self.busy:
            return
        win = tk.Toplevel(self)
        win.title("效果图反馈清单 · 对应旧版页码")
        win.configure(bg=BG, padx=16, pady=14)
        win.geometry("+%d+%d" % (self.winfo_rootx()+40, self.winfo_rooty()+35))
        win.protocol("WM_DELETE_WINDOW",lambda:None if self.busy else win.destroy())
        ttk.Label(win, text="Ctrl+V 粘贴截图或文字",font=("Microsoft YaHei UI",12,"bold")).pack(anchor="w")
        ttk.Label(win, text="文字在本地粘贴。截图经你确认后发给 DeepSeek 识别，可分次追加。\n"
                  "卡号末尾数字对应旧页，顺序不同时请填旧页码。每行一条，可注明“已确认不修改”。",
                  foreground=MUTED).pack(anchor="w",pady=(4,0))
        box = tk.Text(win, bg=NAVY, fg=INK, insertbackground=BLUE, font=("Microsoft YaHei UI", 10), width=74, height=14, undo=True)
        box.pack(fill="both", expand=True, pady=12)
        box.insert("1.0", self.plan)
        refs = dict(self.refs)
        tip = tk.StringVar()
        ttk.Label(win,textvariable=tip,foreground="#9fc3de",wraplength=550).pack(anchor="w",pady=5)
        def replace(value,images,tokens=None,append=False):
            box.edit_separator()
            if append:
                before = box.get("1.0","end-1c")
                box.insert("end", ("\n" if before and not before.endswith("\n") else "") + value)
                for code, pictures in images.items():
                    refs[code] = refs.get(code, []) + pictures
                box.see("end")
            else:
                box.delete("1.0", "end")
                box.insert("1.0", value)
                refs.clear()
                refs.update(images)
            box.edit_separator()
            box.focus_set()
            tip.set(("已载入 %d 张参考图。"%sum(map(len,refs.values())) if refs else "") +
                    ("已识别 %d 行，消耗 %d tokens。请核对卡号和备注。"%(len(value.splitlines()),tokens)
                     if tokens is not None else ""))
            if tokens is not None and sum(map(len,images.values()))<len(value.splitlines()):
                tip.set("已识别 %d 行。部分行定位不可靠，未附对应图片，请检查原表。"%len(value.splitlines()))
            self.status.set(tip.get())
        def recognition_progress(running):
            box.configure(state="disabled" if running else "normal")
            tip.set("正在识别截图，请稍候…" if running else "")
            if not running:
                box.focus_set()
        def screenshot(paste=False):
            if self.busy:
                return
            if not paste:
                path = filedialog.askopenfilename(parent=win,filetypes=[("反馈截图","*.png *.jpg *.jpeg *.webp *.bmp")])
                if not path:
                    return
            try:
                image = clipboard_screenshot() if paste else screenshot_image(path)
            except ValueError as exc:
                tip.set(str(exc))
                return
            except (OSError, RuntimeError, SyntaxError, Image.DecompressionBombError):
                tip.set("无法读取图片，请重新截图或选择其他图片。")
                return
            tip.set("")
            box.focus_set()
            self.cloud_dialog(win,image,lambda data:replace(*data,append=paste),
                              source_name="剪贴板截图" if paste else Path(path).name,append=paste,
                              recognition_progress=recognition_progress)
        def paste_feedback(event):
            if self.busy:
                return "break"
            if event.widget is not box:
                box.focus_set()
                box.event_generate("<<Paste>>")
                return "break"
            # Excel publishes both text and a bitmap. Keep the native Text
            # binding (including selection replacement and undo) for text.
            try:
                if box.clipboard_get():
                    tip.set("")
                    return
            except tk.TclError:
                pass
            screenshot(paste=True)
            return "break"
        box.bind("<<Paste>>",paste_feedback)
        win.bind("<<Paste>>",lambda e:paste_feedback(e) if e.widget is not box else None)
        def read_file():
            if self.busy:
                return
            path = filedialog.askopenfilename(parent=win, filetypes=[("反馈表或 UTF-8 文本", "*.xlsx *.txt *.tsv *.csv")])
            if path:
                try:
                    value = read_feedback(path)
                    images = sheet_references(path)
                except Exception as exc:
                    messagebox.showerror("无法读取反馈表", str(exc), parent=win)
                    return
                replace(value,images)
        def accept():
            if self.busy:
                return
            text = box.get("1.0", "end").strip()
            try:
                rows = parse_plan(text)
            except ValueError as exc:
                messagebox.showerror("检查反馈", str(exc), parent=win)
                return
            self.plan = text
            self.refs = {r["code"]:refs[r["code"]] for r in rows.values() if r["code"] in refs}
            if rows:
                self.mode.set(PROOF_MODE)
            self.setup_labels()
            self.status.set("下次比较使用 %d 条反馈。请确认卡号末尾数字与旧版页码一致。" % len(rows))
            win.destroy()
        ttk.Button(win, text="读取 Excel / 文本", command=read_file).pack(side="left")
        ttk.Button(win, text="粘贴截图",command=lambda:screenshot(paste=True)).pack(side="left",padx=6)
        ttk.Button(win, text="选择图片",command=screenshot).pack(side="left")
        ttk.Button(win, text="清空",width=5, command=lambda: replace("",{}) if not self.busy else None).pack(side="left",padx=6)
        ttk.Button(win, text="保存反馈", style="Accent.TButton", command=accept).pack(side="right")
        win.grab_set()
        box.focus_set()

    def start(self):
        if self.busy:
            return
        old, new = Path(self.old.get()), Path(self.new.get())
        if not old.is_file() or not new.is_file():
            self.pick(self.old if not old.is_file() else self.new)
            if self.old.get() and self.new.get() and Path(self.old.get()).is_file() and Path(self.new.get()).is_file():
                self.start()
            return
        strict = "严格" in self.mode.get() or "600" in self.mode.get()
        proof = self.mode.get() == PROOF_MODE
        opts = Options(dpi=600 if "600" in self.mode.get() else 150 if "150" in self.mode.get() else 300,
                       proof=proof, feedback=self.plan if proof else "",
                       tolerance=0 if strict else 4, min_pixels=1 if strict else 2,
                       pairing="auto" if "自动" in self.pairing.get() else "index")
        folder = app_home() / "自检结果" / (datetime.now().strftime("%Y%m%d_%H%M%S_") + uuid.uuid4().hex[:6])
        refs = dict(self.refs) if proof else {}
        def worker():
            cached = find_comparison(folder.parent,old,new,opts,refs,self.cancel.is_set)
            if self.cancel.is_set():
                raise Cancelled()
            if cached:
                result,directory=cached
                self.task_progress("已恢复结果，正在核实报告…",76)
            else:
                directory=folder
                result=compare_pdfs(old,new,directory,opts,
                         progress=lambda msg,val:self.task_progress(msg,val*.76),
                         cancelled=self.cancel.is_set,references=refs)
            try:
                pdf=auto_report.build(result,directory,lambda msg,val:self.task_progress(msg,76+val*.24),
                                      self.cancel.is_set)
                return result,directory,pdf,None
            except Exception as exc:
                return result,directory,None,exc

        def ready(value):
            result,directory,pdf,error=value
            self.install(result,directory,pdf)
            if isinstance(error,Cancelled):
                self.status.set("已取消生成报告，核对结果已保存。")
            elif error:
                self.status.set("核对已完成，报告生成失败。")
                messagebox.showwarning("已保留核对结果",str(error)+"\n可重试生成报告，或在更多菜单导出 HTML。",parent=self)

        self.background("正在核对两版 PDF",worker,ready)

    def report_current(self):
        return bool(self.report_file and self.report_file.is_file() and
                    self.report_revision==auto_report.revision(self.result))

    def open_report(self):
        if self.busy:
            return
        if self.report_current() and auto_report.existing(self.result,self.directory)==self.report_file:
            try:
                os.startfile(str(self.report_file))
            except OSError as exc:
                messagebox.showerror("无法打开报告",str(exc)+"\n"+str(self.report_file),parent=self)
            return
        self.refresh_pdf(open_after=True)

    def refresh_pdf(self,open_after):
        if self.busy or not self.result:
            return
        def done(path):
            self.report_file=path
            self.report_revision=auto_report.revision(self.result)
            if self.screen=="summary":
                self.summary_view()
            self.status.set("报告已保存　"+str(path))
            if open_after:
                try:
                    os.startfile(str(path))
                except OSError as exc:
                    messagebox.showerror("无法打开报告",str(exc)+"\n"+str(path),parent=self)
        self.background("正在打开报告" if open_after else "正在更新报告",
                        lambda:auto_report.build(self.result,self.directory,self.task_progress,self.cancel.is_set),done)

    def drain(self):
        try:
            for tile in self.tiles:
                if tile.receiver:
                    tile.receiver.dispatch_pending(tile.accept)
            while True:
                event = self.events.get_nowait()
                if event[0] == "progress":
                    self.status.set(event[1]); self.progress["value"] = event[2]
                elif event[0] == "callback":
                    event[1]()
        except queue.Empty:
            pass
        finally:
            self.after(100, self.drain)

    def finish_busy(self):
        self.busy = False
        if self.screen=="progress":
            self.progress.stop()
            self.show(self.return_screen)

    def install(self, result, directory, pdf=None):
        self.result, self.directory = result, Path(directory)
        self.report_file = pdf or auto_report.existing(result,directory)
        self.report_revision = auto_report.revision(result) if self.report_file else ""
        self.preview.clear()
        self.old.set(result["old"]["path"]); self.new.set(result["new"]["path"])
        options=result["options"]
        self.plan=options.get("feedback","")
        self.refs=result.get("references",{})
        self.mode.set(PROOF_MODE if options.get("proof") else MODES[4] if options["dpi"]==600 else
                      MODES[3] if options["dpi"]==150 else MODES[2] if not options["tolerance"] else MODES[1])
        self.pairing.set(PAIRS[1] if options["pairing"]=="auto" else PAIRS[0])
        self.filter_mode.set("全部页面")
        self.view.set("双页对照")
        self.populate_pages()
        self.update_summary()
        self.summary_view()
        self.status.set("报告已保存　"+str(self.report_file) if self.report_file else "核对结果已保存　"+str(directory))
        if result["warnings"]:
            messagebox.showwarning("请留意检测设置", "\n\n".join(result["warnings"][:8]) + ("\n其余提示见报告。" if len(result["warnings"]) > 8 else ""), parent=self)

    def populate_pages(self):
        if not self.result:
            return
        self.pages.delete(*self.pages.get_children())
        result = self.result
        self.pages.insert("", "end", iid="doc", values=("文档与全套要求", len(result["document_changes"])))
        first, best = "doc", 4 if result["document_changes"] else 6
        for i, p in enumerate(result["pages"]):
            state = page_state(p)
            special = priority(p)
            local = any(not c.get("common") for c in p["changes"])
            matches = {"优先复核": special, "有单页变化": local, "有反馈": p.get("feedback"),
                       "有审核意见":bool(opinion(p)), "有共性变化": any(c.get("common") for c in p["changes"])}
            if not matches.get(self.filter_mode.get(), True):
                continue
            label = self.page_title(p)
            self.pages.insert("", "end", iid=str(i), values=(label, len(p["changes"])),
                              tags=("alert",) if special else ())
            score = 0 if state == "疑似漏改" else 1 if special else 2 if local else 5
            if score < best:
                first, best = str(i), score
        self.pages.selection_set(first)
        if self.screen=="inspect":
            self.pages.see(first)
        self.page_index = -1 if first == "doc" else int(first)
        self.selected_change = None
        self.refresh_list()
        if self.screen=="inspect":
            self.after_idle(self.fit)

    @staticmethod
    def page_title(p):
        if p["old_page"]==p["new_page"]:
            return "  P%s     %s" % (p["old_page"],page_state(p))
        return "  P%s → P%s   %s" % (p["old_page"] or "—",p["new_page"] or "—",page_state(p))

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
        self.mark_bar.grid_remove()
        self.change_refs = self.current_changes()
        current = self.selected_change
        self.changes.delete(0, "end")
        for i, c in enumerate(self.change_refs):
            self.changes.insert("end", "  %s   %s" % (LABELS[c["review"]],c["title"]))
            self.changes.itemconfig(i, fg={"pending": INK, "expected": "#85e4b1", "unexpected": "#ffbb70"}[c["review"]])
            if c["id"] == current:
                self.changes.selection_set(i)
                self.mark_bar.grid()
        comments = opinion(self.result["pages"][self.page_index]) if self.page_index>=0 else ""
        self.set_detail((self.feedback_detail() + comments).strip() or "点选变化明细可查看对应位置并标记。")

    def feedback_detail(self):
        if not self.result["options"].get("proof"):
            return ""
        row = self.result["pages"][self.page_index].get("feedback") if self.page_index >= 0 else None
        desc = ("%s  %s\n" % (row["code"], row["note"])) if row else ""
        if self.result.get("global_note"):
            desc += "全套  " + self.result["global_note"] + "\n"
        return desc

    def select_change(self, event=None):
        sel = self.changes.curselection()
        if not sel:
            return
        c = self.change_refs[sel[0]]
        self.selected_change = c["id"]
        self.mark_bar.grid()
        detail = self.feedback_detail() + "%s · %s\n复核状态：%s" % (c["kind"], c["title"], LABELS[c["review"]])
        if c.get("common"):
            detail += "\n位置相似，内容仍需核实。旧页码 " + str(self.result["common"][c["common"]-1]["pages"])
        if "before" in c:
            detail += "\n\n旧版：%s\n\n新版：%s" % (self.format_value(c["before"]), self.format_value(c.get("after")))
        if c.get("bbox"):
            detail += "\n\n像素范围：%s" % c["bbox"]
        self.set_detail(detail)
        if c.get("bbox") and self.result["options"].get("proof"):
            self.auto_fit=False
            x, y, r, b = c["bbox"]
            pane = self.canvases[0]
            self.zoom = min(2, pane.winfo_width() / (r-x+96), pane.winfo_height() / (b-y+96))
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
        if self.page_index>=0 and self.pages.exists(str(self.page_index)):
            p = self.result["pages"][self.page_index]
            label = self.page_title(p)
            self.pages.item(str(self.page_index),values=(label,len(p["changes"])),tags=("alert",) if priority(p) else ())
        if self.result["options"].get("proof"):
            pages = self.result["pages"]
            waiting = [c for c in all_changes(self.result) if c["review"] == "pending"]
            groups = {c["common"] for c in waiting if c.get("common")}
            single = sum(not c.get("common") for c in waiting)
            self.stats.set("%d 组页面  ·  %d 页优先复核  ·  待核 %d 项及 %d 组共性  ·  %d 项疑似误改" % (
                len(pages), sum(priority(p) for p in pages), single, len(groups), s["unexpected"]))
            return
        self.stats.set("%s / %s 组页面有差异    ·    %s 项待复核    ·    %s 项预期修改    ·    %s 项疑似误改" % (
            s["changed_pages"], s["pages"], s["pending"], s["expected"], s["unexpected"]))

    def mark_options(self):
        if not self.changes.curselection():
            return
        menu=popup(self)
        menu.add_command(label="恢复待核",command=lambda:self.mark("pending"))
        if self.change_refs[self.changes.curselection()[0]].get("common"):
            menu.add_command(label="确认本组共性…",command=self.mark_group)
        b=self.more_marks
        menu.tk_popup(b.winfo_rootx(),b.winfo_rooty()+b.winfo_height())

    def mark_group(self):
        if self.busy or not self.changes.curselection():
            return
        group = self.change_refs[self.changes.curselection()[0]].get("common")
        if not group:
            return
        items = [c for c in all_changes(self.result) if c.get("common") == group and c["review"] == "pending"]
        if not items or not messagebox.askyesno("确认本组共性", "已核实第 %d 组的 %d 项待核变化都符合预期？\n已标为疑似误改的项会保留。" % (group, len(items)), parent=self):
            return
        for c in items:
            c["review"] = "expected"
        try:
            save_result(self.result, self.directory)
        except OSError as exc:
            for c in items:
                c["review"] = "pending"
            messagebox.showerror("保存失败", str(exc), parent=self)
        self.refresh_list()
        self.update_summary()
        self.select_change()

    def mark(self, state):
        if self.screen!="inspect" or not self.result or self.busy or not self.changes.curselection():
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
        if self.screen!="inspect" or not self.result:
            return
        refs = [(-1, i) for i in range(len(self.result["document_changes"]))]
        refs += [(p, i) for p, page in enumerate(self.result["pages"]) if self.pages.exists(str(p))
                 for i in range(len(page["changes"]))]
        refs.sort(key=lambda pos: bool(pos[0] >= 0 and self.result["pages"][pos[0]]["changes"][pos[1]].get("common")))
        if not refs:
            return
        cur = (self.page_index, self.changes.curselection()[0]) if self.changes.curselection() else None
        pos = (refs.index(cur) + direction) % len(refs) if cur in refs else (0 if direction > 0 else len(refs)-1)
        p, idx = refs[pos]
        self.pages.selection_set("doc" if p < 0 else str(p))
        self.pages.see("doc" if p < 0 else str(p))
        self.page_index = p
        self.refresh_list()
        self.changes.selection_set(idx); self.changes.see(idx)
        # Tree selection events are queued; apply after page refresh.
        self.after_idle(lambda i=idx: self.focus_index(i))

    def focus_index(self, idx):
        self.changes.selection_clear(0, "end"); self.changes.selection_set(idx)
        self.changes.see(idx); self.select_change()

    def draw(self):
        if self.screen!="inspect" or not self.result:
            return
        if self.page_index < 0:
            self.page_note.configure(text="文档级检查 · 请查看左侧项目和全套要求")
            for canvas in self.canvases:
                canvas.delete("all")
                canvas.create_text(30, 50, text="文档级检查\n请在左侧复核页数、输出意图等变化。", anchor="nw", fill=INK, font=("Microsoft YaHei UI", 12))
            return
        page = self.result["pages"][self.page_index]
        if self.result["options"].get("proof"):
            self.page_note.configure(text="%s · %s DPI · 候选面积约 %.2f%%  %s" % (
                page_state(page), page["dpi"], page["changed_ratio"]*100, "无文字层，细字请看图" if not any(page["text_layer"]) else ""))
        else:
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
        if self.preview.get("page")!=self.page_index:
            self.preview = {"page":self.page_index}
        for key in keys:
            if key not in self.preview:
                with Image.open(self.directory / page["images"][key]) as im:
                    self.preview[key] = im.convert("RGB")
            images.append(self.preview[key])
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
            self.align_preview(canvas,size)
            label.configure(text="%s   ·   %.0f%%" % (title, self.zoom*100))

    def resize_preview(self,event):
        if self.resize_timer:
            self.after_cancel(self.resize_timer)
        self.resize_timer=self.after(95,self.reflow)

    def reflow(self):
        self.resize_timer=None
        if self.screen!="inspect" or not self.result or self.page_index<0:
            return
        if self.auto_fit:
            self.fit()
        else:
            for canvas,img in zip(self.canvases,self.photos):
                self.align_preview(canvas,(img.width(),img.height()))

    @staticmethod
    def align_preview(canvas,size):
        x=max(0,(canvas.winfo_width()-size[0])//2)
        y=max(0,(canvas.winfo_height()-size[1])//2)
        canvas.configure(scrollregion=(-x,-y,size[0]+x,size[1]+y))

    def fit(self):
        if self.screen!="inspect":
            return
        self.auto_fit=True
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
        self.auto_fit=False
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
        def ready(path):
            self.status.set("报告已保存：%s" % path)
            try:
                os.startfile(str(path))
            except OSError as exc:
                messagebox.showerror("无法打开报告",str(exc),parent=self)
        self.background("正在导出 HTML",lambda:export_report(self.result,self.directory,target),ready,cancellable=False)

    def load(self):
        if self.busy:
            return
        path = filedialog.askopenfilename(parent=self, title="打开结果目录中的 result.json", initialdir=str(app_home()/"自检结果"), filetypes=[("比较结果", "result.json")])
        if not path:
            return
        try:
            base = Path(path).parent.resolve()
            if Path(path).name.lower()!="result.json":
                raise ValueError("请选择结果目录中的 result.json。")
            saved=read_result(base)
            if saved["options"].get("proof") and saved.get("proof_revision")!=PROOF_REVISION:
                if messagebox.askyesno("历史核对结果","这份报告使用旧规则，页面框、重采样或重复微移可能逐页报警。\n是否载入原稿和反馈到选稿页，确认后重新核对？\n选“否”将查看历史记录。",parent=self):
                    self.new_check()
                    self.old.set(saved["old"]["path"])
                    self.new.set(saved["new"]["path"])
                    self.plan=saved["options"].get("feedback","")
                    self.refs=saved.get("references",{})
                    # Old screenshot coordinates may point at neighbouring cards.
                    safe={k:[v for v in values if v.get("label")!="反馈表行（定位待核）"]
                          for k,values in self.refs.items()}
                    omitted=safe!=self.refs
                    self.refs={k:v for k,v in safe.items() if v}
                    self.pairing.set(PAIRS[1] if saved["options"].get("pairing")=="auto" else PAIRS[0])
                    self.setup_labels()
                    self.status.set("已载入反馈文字，未带入旧版定位待核的截图行。如需参考图请重新导入。"
                                    if omitted else "已载入历史设置。请检查卡号和反馈再生成新报告。")
                    return
            self.install(saved,base)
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
