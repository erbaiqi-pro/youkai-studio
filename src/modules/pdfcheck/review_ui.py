"""Optional tools embedded in YOUKAI's PDF workspace. Tk is touched only on its own thread."""
from __future__ import annotations

import base64
import io
import os
from pathlib import Path
import threading
import tkinter as tk
from tkinter import filedialog, messagebox, ttk
from tkinter.scrolledtext import ScrolledText

from PIL import Image, ImageTk

from . import deepseek
from .core import Cancelled, save_result
from .pdf_report import export_pdf
from .review import local_note, opinion, page_label, references, reference_uri

BG, PANEL, FG, ACCENT = "#101113", "#1c1e22", "#ececec", "#f9ff00"


def dialog(parent, title):
    win = tk.Toplevel(parent)
    win.title(title)
    win.configure(bg=BG, padx=18, pady=14)
    win.geometry("+%d+%d" % (parent.winfo_rootx()+26,parent.winfo_rooty()+24))
    win.grab_set()
    return win


def text_box(parent, value, height, readonly=False):
    box = ScrolledText(parent, bg=PANEL, fg=FG, insertbackground=ACCENT, padx=8, pady=6,
                       font=("Microsoft YaHei UI",10), width=65, height=height, wrap="word", undo=True)
    box.pack(fill="both",expand=True,pady=7)
    box.insert("1.0",value)
    if readonly:
        box.configure(state="disabled")
    return box


class ReviewTools:
    def init_review(self):
        self.refs = {}
        self.preview = {}
        self.secret = tk.StringVar(value=os.getenv("DEEPSEEK_API_KEY","").strip())

    def task_progress(self,msg,value):
        self.events.put(("progress",msg,value))

    def background(self,title,job,success,refresh=False,parent=None,on_error=None,cancellable=True):
        if self.busy:
            return
        self.busy = True
        self.cancel.clear()
        if parent is None:
            self.task_screen(title,cancellable)
        self.status.set(title+"…")
        self.progress["value"] = 0

        def finish(value,error):
            self.finish_busy()
            if refresh:
                pos = self.page_index
                self.populate_pages()
                if self.pages.exists(str(pos)):
                    self.pages.selection_set(str(pos))
                    self.pages.see(str(pos))
                    self.select_page()
                self.update_summary()
                if self.screen=="summary":
                    self.summary_view()
            if error:
                self.status.set(title+"已停止。"+("已保存的逐页意见可继续使用。" if refresh else ""))
                if on_error:
                    on_error(str(error))
                if not isinstance(error,Cancelled):
                    messagebox.showerror(title+"未完成",str(error),parent=parent or self)
            else:
                self.progress["value"] = 100
                success(value)

        def run():
            try:
                value = job()
            except Exception as exc:
                self.events.put(("callback",lambda err=exc:finish(None,err)))
            else:
                self.events.put(("callback",lambda:finish(value,None)))
        threading.Thread(target=run,daemon=True).start()

    def report_path(self,parent=None):
        return filedialog.asksaveasfilename(parent=parent or self,title="保存精排 PDF 核对报告",
                    initialfile=Path(self.result["new"]["name"]).stem+"_核对报告.pdf",
                    defaultextension=".pdf",filetypes=[("PDF 核对报告","*.pdf")])

    def make_pdf(self,target=None):
        if self.busy or not self.result:
            return
        target = target or self.report_path()
        if not target:
            return
        def success(path):
            self.status.set("PDF 已保存到 "+str(path))
            if messagebox.askyesno("报告已保存",str(path)+"\n现在打开报告？",parent=self):
                os.startfile(str(path))
        self.background("生成 PDF",lambda:export_pdf(self.result,self.directory,target,
                         self.task_progress,self.cancel.is_set),success)

    def review_note(self):
        if self.busy or not self.result:
            return
        if self.page_index<0:
            messagebox.showinfo("审核意见","请先选中左侧的一组页面。",parent=self)
            return
        p = self.result["pages"][self.page_index]
        win = dialog(self,"审核意见　·　"+page_label(p))
        ttk.Label(win,text="本地核对与 DeepSeek 初审",font=("Microsoft YaHei UI",12,"bold")).pack(anchor="w")
        text_box(win,self.feedback_detail()+local_note(p)+"\n\n"+opinion(dict(p,manual="")),9,True)
        refs = references(self.result,p)
        if refs:
            previews = {}
            row = ttk.Frame(win)
            row.pack(fill="x")
            label = ttk.Label(row)
            label.pack(side="right")
            def show_ref(index):
                if index not in previews:
                    data = reference_uri(refs[index]["image"]).split(",",1)[1]
                    with Image.open(io.BytesIO(base64.b64decode(data))) as img:
                        img.thumbnail((440,110))
                        previews[index] = ImageTk.PhotoImage(img)
                label.configure(image=previews[index])
            select = ttk.Combobox(row,state="readonly",values=["%d  %s"%(i+1,r["label"]) for i,r in enumerate(refs)],width=16)
            select.pack(side="left")
            select.current(0)
            select.bind("<<ComboboxSelected>>",lambda e:show_ref(select.current()))
            show_ref(0)
        ttk.Label(win,text="人工意见　·　与初审分开保存，优先显示在报告中").pack(anchor="w")
        box = text_box(win,p.get("manual",""),4)
        def commit():
            old = p.get("manual","")
            p["manual"] = box.get("1.0","end").strip()
            try:
                save_result(self.result,self.directory)
            except OSError as exc:
                p["manual"] = old
                messagebox.showerror("保存失败",str(exc),parent=win)
                return
            win.destroy()
            self.refresh_list()
            self.status.set("人工意见已保存　"+page_label(p))
        ttk.Button(win,text="保存意见",command=commit,style="Accent.TButton").pack(side="right")
        box.focus_set()

    def cloud_dialog(self,parent=None,screenshot=None,received=None,source_name="",append=False,
                     recognition_progress=None):
        if self.busy:
            return
        parent = parent or self
        r = self.result
        if not screenshot and r:
            paths = [str(Path(x.get()).resolve()) for x in (self.old,self.new)]
            if paths!=[r[k]["path"] for k in ("old","new")] or (r["options"].get("proof") and
                    (r["options"]["feedback"]!=self.plan or r.get("references",{})!=self.refs)):
                messagebox.showinfo("请先自检","文件或反馈已切换，请先重新自检再送审。",parent=parent)
                return
        return_focus = parent.focus_get() if screenshot else None
        win = dialog(parent,"DeepSeek　/　"+("识别反馈表" if screenshot else "视觉审稿"))
        def close():
            if not self.busy:
                win.destroy()
                if parent is not self:
                    parent.grab_set()
                    if return_focus is not None and return_focus.winfo_exists():
                        return_focus.focus_set()
        win.protocol("WM_DELETE_WINDOW",close)
        ttk.Label(win,text="DeepSeek  ·  "+deepseek.MODEL,font=("Microsoft YaHei UI",14,"bold")).pack(anchor="w")
        ttk.Label(win,text="API Key 仅在本次运行中使用，也可从 DEEPSEEK_API_KEY 读取。").pack(anchor="w",pady=(6,2))
        row = ttk.Frame(win)
        row.pack(fill="x")
        key_entry = ttk.Entry(row,show="●",textvariable=self.secret,width=41)
        key_entry.pack(side="left",fill="x",expand=True)
        notice = tk.StringVar(value="测试连接只查询模型列表。")
        def check():
            if self.busy:
                return
            key = self.secret.get().strip()
            notice.set("正在检查账户模型列表…")
            def ready(msg):
                notice.set(msg)
                self.status.set(msg)
            self.background("测试连接",lambda:deepseek.test_key(key),ready,parent=win,on_error=notice.set)
        ttk.Button(row,text="测试连接",command=check).pack(side="left",padx=6)
        ttk.Button(row,text="清除",command=lambda:self.secret.set("")).pack(side="left")
        ttk.Label(win,textvariable=notice,foreground="#9fc3de",wraplength=560).pack(anchor="w",pady=5)
        if not r and not screenshot:
            ttk.Label(win,text="先在本地比较两份 PDF，即可选择送审页。识别截图请进入“反馈清单”。").pack(anchor="w",pady=8)
            ttk.Button(win,text="返回自检",command=close).pack(side="right")
            return
        refs = tk.BooleanVar(value=False)
        choices = {}
        if screenshot:
            description = "将发送整张截图，包含备注和缩略图。请核对识别后的卡号和锁定项。"
            action = "追加到反馈清单" if append else "替换反馈清单"
            ttk.Label(win,text="%s　·　%d × %d　·　识别后%s" % (
                source_name, screenshot.width, screenshot.height, action),wraplength=550).pack(anchor="w",pady=(3,6))
            thumb = screenshot.copy()
            thumb.thumbnail((500, max(72,min(158,win.winfo_screenheight()-510))), Image.Resampling.LANCZOS)
            preview = ttk.Label(win)
            preview.image = ImageTk.PhotoImage(thumb, master=win)
            preview.configure(image=preview.image)
            preview.pack()
        else:
            description = ("发送选中页的新旧整页预览、局部图、全套及对应页反馈和测量值。"
                           "不会发送 PDF 文件、原始路径或人工意见。相同输入复用已有初审。")
            picked = deepseek.candidates(r)
            if picked:
                choices["反馈、点名抽查与表外变化　·　%d 页"%len(picked)] = picked
            if self.page_index>=0 and self.screen=="inspect":
                choices["仅当前页　·　"+page_label(r["pages"][self.page_index])] = [self.page_index]
            choices["全部页面　·　%d 页"%len(r["pages"])] = list(range(len(r["pages"])))
            scope = ttk.Combobox(win,state="readonly",values=list(choices),width=48)
            scope.pack(fill="x",pady=5)
            current = next((i for i,label in enumerate(choices) if label.startswith("仅当前页")),0)
            scope.current(current)
            if r.get("references"):
                ttk.Checkbutton(win,text="一并发送对应参考图（含表格截图行，可能带相邻内容）",variable=refs,style="Review.TCheckbutton").pack(anchor="w",pady=3)
            ttk.Label(win,text="初审完成后会自动更新本地报告。",foreground="#9fc3de").pack(anchor="w",pady=3)
        ttk.Label(win,text=description+"\n请仅发送获准外发的素材。调用由 DeepSeek 按用量计费。",wraplength=550,foreground="#ffcb89").pack(anchor="w",pady=10)
        def submit():
            if self.busy:
                return
            try:
                key = deepseek.checked_key(self.secret.get().strip())
            except ValueError as exc:
                notice.set(str(exc))
                return
            send_refs = refs.get()
            if screenshot:
                confirm = "向 api.deepseek.com 发送这张反馈表截图进行识别？"
            else:
                indices = choices[scope.get()]
                ids = [str(r["pages"][i]["old_page"] or "新增") for i in indices]
                confirm = ("将送审 %d 组，按旧页码列出\n%s\n%s\n继续调用 DeepSeek？"%
                        (len(ids),"、".join(ids[:60])+("…" if len(ids)>60 else ""),
                         "包含对应参考图。" if send_refs else "不包含额外参考图。"))
            if not messagebox.askyesno("确认发送并计费",confirm,parent=win,default="no"):
                return
            close()
            if screenshot:
                def progress(active):
                    if recognition_progress:
                        recognition_progress(active)
                def ready(data):
                    progress(False)
                    received(data)
                progress(True)
                self.background("识别截图",lambda:deepseek.read_screenshot(screenshot,key),ready,
                                parent=parent,on_error=lambda error:progress(False))
            else:
                def success(msg):
                    self.status.set(msg)
                    self.refresh_pdf(open_after=False)
                self.background("DeepSeek 初审",lambda:deepseek.review_batch(r,self.directory,indices,key,
                    send_refs,self.task_progress,self.cancel.is_set),success,refresh=True)
        win.bind("<Escape>",lambda event:close())
        ttk.Button(win,text="取消",command=close).pack(side="left")
        ttk.Button(win,text="发送截图识别" if screenshot else "确认送审范围",command=submit,style="Accent.TButton").pack(side="right")
        if screenshot:
            key_entry.focus_set()

