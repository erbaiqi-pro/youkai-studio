"""Report-first PDF workflow embedded in the YOUKAI desktop window."""
from __future__ import annotations

from functools import lru_cache
import os
from pathlib import Path
import sys
import tkinter as tk
from tkinter import font, ttk, messagebox

from PIL import Image, ImageDraw, ImageTk

from .core import LIMITATION
from .proofs import GUIDANCE, parse_plan
from .review import priority, state, local_changes, local_note
from .review_ui import dialog

BG = "#101113"
SURFACE = "#1b1d21"
LINE = "#34373e"
INK = "#f3f4f6"
MUTED = "#a1a7b0"
LIME = "#f9ff00"
MINT = "#86e1b3"
AMBER = "#ffbf85"
FONT = "Microsoft YaHei UI"
PROOF_MODE = "效果图核对（300 DPI）"
MODES = (PROOF_MODE, "印前精细（300 DPI）", "严格检查（300 DPI / 零容差）",
         "快速预览（150 DPI）", "超精细（600 DPI / 零容差）")
PAIRS = ("按页码比较（推荐）", "自动匹配（有插入或删除页）")


def face(size=14, bold=False):
    return (FONT,-size,"bold" if bold else "normal")


def clip(value,size,pixels):
    # Keep revision numbers visible at the end of long Chinese filenames.
    value = str(value).replace("\n"," ")
    f = font.Font(font=face(size,True))
    if f.measure(value)<=pixels:
        return value
    for n in range(min(len(value)//2,90),0,-1):
        item = value[:n]+"…"+value[-n:]
        if f.measure(item)<=pixels:
            return item
    return "…"


@lru_cache(maxsize=48)
def glyph(kind, color, side):
    """Small, antialiased line icons on a 24-unit grid."""
    scale = 10
    img = Image.new("RGBA",(24*scale,24*scale))
    d = ImageDraw.Draw(img)
    def coords(points):
        return tuple(round(v*scale) for v in points)
    def line(*points,width=1.65):
        d.line(coords(points),fill=color,width=round(width*scale),joint="curve")
    def circ(x,y,r,fill=None,outline=color,width=1.6):
        d.ellipse(coords((x-r,y-r,x+r,y+r)),fill=fill,outline=outline,width=round(scale*width))
    if kind in ("file","ready"):
        line(14,2,6,2,4,3.8,4,20,5.6,21.5,13,21.5,width=1.15)
        line(14,1.65,14,7,19,7,19,12,width=1.15)
        line(14,2,19.25,7.25,width=1.15)
        line(7.5,10.7,15.4,10.7,width=1.05)
        line(7.5,14,12,14,width=1.05)
        circ(18.4,18.2,5, MINT if kind=="ready" else LIME,None)
        d2 = ImageDraw.Draw(img)
        points = (15.9,18.1,17.7,19.8,21,16.4) if kind=="ready" else (15.7,18.2,21.1,18.2)
        d2.line(coords(points),fill=BG,width=12,joint="curve")
        if kind=="file":
            d2.line(coords((18.4,15.5,18.4,20.9)),fill=BG,width=12)
    elif kind=="history":
        d.arc(coords((2,2,22,22)),start=160,end=500,fill=color,width=17)
        line(2.7,3,2.7,9,8.7,9)
        line(12,6.8,12,12,15.8,14.3)
    elif kind=="swap":
        line(3,8,20,8,15,3)
        line(21,16,4,16,9,21)
    elif kind=="tune":
        for y,x in ((7,9),(17,15)):
            line(2,y,x-2.5,y)
            line(x+2.5,y,22,y)
            circ(x,y,3.1)
    elif kind=="notes":
        d.rounded_rectangle(coords((4,3,20,21)),radius=22,outline=color,width=17)
        for y in (8,12,16):
            line(7.5,y,13 if y==16 else 16.5,y)
    elif kind=="ai":
        line(10,3,12.6,10.4,20,13,12.6,15.6,10,23,7.4,15.6,.5,13,7.4,10.4,10,3)
        line(19,1,19,8)
        line(15.5,4.5,22.5,4.5)
    elif kind=="check":
        circ(12,12,10)
        line(7.2,12.3,10.6,15.7,17.2,8.8,width=1.9)
    elif kind=="more":
        for x in (5,12,19):
            circ(x,12,1.45,color,None)
    elif kind=="compare":
        d.rounded_rectangle(coords((2,4,22,20)),radius=23,outline=color,width=17)
        line(12,4,12,20)
    elif kind=="plus":
        line(3,12,21,12)
        line(12,3,12,21)
    elif kind=="right":
        line(8,5,15,12,8,19)
    elif kind in ("next","back"):
        line(3,12,21,12)
        line(14,5,21,12,14,19)
        if kind=="back":
            img=img.transpose(Image.Transpose.FLIP_LEFT_RIGHT)
    return img.resize((side,side),Image.Resampling.LANCZOS)


def rounded(canvas,w,h,fill,border,r=10):
    a,b = w-1,h-1
    canvas.create_polygon(1+r,1,a-r,1,a,1,a,1+r,a,b-r,a,b,a-r,b,1+r,b,1,b,1,b-r,
                          1,1+r,1,1,1+r,1,smooth=True,splinesteps=18,fill=fill,outline=border)


class Action(tk.Canvas):
    """Flat, keyboard-operable control. No native white focus borders."""
    def __init__(self,parent,text,command,width,icon="",style="quiet",height=42,bg=BG,**kw):
        super().__init__(parent,width=width,height=height,background=bg,highlightthickness=0,
                         bd=0,takefocus=1,cursor="hand2",**kw)
        self.command,self.text,self.icon,self.style = command,text,icon,style
        self.hover = False
        self.bind("<Configure>",self.paint)
        self.bind("<Enter>",lambda e:self.over(True))
        self.bind("<Leave>",lambda e:self.over(False))
        self.bind("<FocusIn>",self.paint)
        self.bind("<FocusOut>",self.paint)
        self.bind("<ButtonRelease-1>",self.click)
        for key in ("<Return>","<space>"):
            self.bind(key,self.invoke)

    def over(self,hover):
        self.hover = hover
        self.paint()

    def click(self,event):
        if 0<=event.x<self.winfo_width() and 0<=event.y<self.winfo_height():
            self.invoke()

    def invoke(self,event=None):
        if self.winfo_ismapped():
            self.command()
        return "break"

    def icon_at(self,x,y,kind,color=INK,side=19):
        self.img = ImageTk.PhotoImage(glyph(kind,color,side),master=self)
        self.create_image(x,y,image=self.img)

    def paint(self,event=None):
        w,h = self.winfo_width(),self.winfo_height()
        if w<5:
            return
        self.delete("all")
        primary = self.style=="primary"
        fg = BG if primary else INK
        focused = self.focus_get() is self
        if primary:
            fill = "#fcff78" if self.hover else LIME
        else:
            fill = "#2a2e34" if self.hover else SURFACE if self.style=="line" else self["bg"]
        edge = LINE if self.style=="line" else fill
        rounded(self,w,h,fill,"#ffffff" if focused else edge)
        offset = 14 if self.icon and self.text else 0
        if self.text:
            self.create_text(w/2+offset,h/2,text=self.text,fill=fg,font=face(14,primary))
        if self.icon:
            x = (w-font.Font(font=face(14,primary)).measure(self.text)-9)/2 if self.text else w/2
            self.icon_at(x,h/2,self.icon,fg if primary or self.hover else "#c3c8d1")


class FileTile(Action):
    def __init__(self,parent,app,var,role):
        self.var,self.role = var,role
        super().__init__(parent,"",lambda:app.pick(var),width=320,height=226)
        var.trace_add("write",lambda *_:self.paint())
        self.bind("<Delete>",lambda e:var.set(""))
        self.bind("<Control-v>",self.paste)
        self.bind("<Button-3>",self.menu)
        self.app = app
        if sys.platform=="win32":
            from .win_drop import TileDrop
            self.receiver = TileDrop(self)
        else:
            self.receiver = None

    def paste(self,event=None):
        try:
            self.accept(self.clipboard_get().strip().strip('"'))
        except tk.TclError:
            self.app.status.set("请复制 PDF 文件路径，或直接拖入文件。")
        return "break"

    def accept(self,path):
        if self.app.busy or self.app.screen!="setup" or self.grab_current():
            return
        if not path or Path(path).suffix.lower()!=".pdf" or not Path(path).is_file():
            messagebox.showinfo("选择文件","请将一份 PDF 拖到对应的区域。",parent=self.app)
            return
        self.var.set(str(Path(path).resolve()))
        self.app.status.set(self.role+"已选择　"+self.var.get())

    def menu(self,event):
        menu = popup(self)
        menu.add_command(label="选择 PDF",command=self.invoke)
        menu.add_command(label="粘贴文件路径",command=self.paste)
        if self.var.get():
            menu.add_command(label="移除文件",command=lambda:self.var.set(""))
        menu.tk_popup(event.x_root,event.y_root)

    def paint(self,event=None):
        w,h = self.winfo_width(),self.winfo_height()
        if w<10:
            return
        self.delete("all")
        path = self.var.get()
        active = self.hover or self.focus_get() is self
        fill = "#22252a" if active else SURFACE
        rounded(self,w,h,fill,LIME if active else LINE,16)
        self.icon_at(w/2,h/2-34,"ready" if path else "file","#e3e7eb" if path else "#bdc3cf",53)
        self.create_text(w/2,h/2+20,text=clip(Path(path).name,16,w-34) if path else self.role+" PDF",
                         fill=INK,font=face(16,True))
        self.create_text(w/2,h/2+51,text=(self.role+"   ·   点击更换") if path else "点击选择或拖入文件",
                         fill=MUTED,font=face(13))


def popup(parent):
    return tk.Menu(parent,tearoff=False,bg=SURFACE,fg=INK,font=face(),activebackground="#33383f",
                   activeforeground=INK,borderwidth=0,relief="flat")


def center_box(parent,maximum=840):
    host = tk.Frame(parent,bg=BG)
    box = tk.Frame(host,bg=BG)
    def layout(event):
        box.place(relx=.5,rely=.47,width=min(maximum,max(520,event.width-76)),anchor="center")
    host.bind("<Configure>",layout)
    return host,box


def text(parent,value,size=14,color=INK,bold=False,**kw):
    return tk.Label(parent,text=value,bg=parent["bg"],fg=color,font=face(size,bold),
                    borderwidth=0,padx=0,pady=0,anchor="w",**kw)


class Workspace:
    def build_workspace(self):
        self.screen = ""
        self.frames = {}
        self.frames["setup"],box = center_box(self)
        top=tk.Frame(box,bg=BG)
        top.pack(fill="x",pady=(0,20))
        text(top,"选择两版 PDF",25,bold=True).pack(side="left")
        Action(top,"打开已有结果",self.load,142,"history").pack(side="right")
        files = tk.Frame(box,bg=BG)
        files.pack(fill="x")
        self.tiles = [FileTile(files,self,self.old,"旧版"),FileTile(files,self,self.new,"新版")]
        for col,tile in zip((0,2),self.tiles):
            tile.grid(row=0,column=col,sticky="ew")
            files.columnconfigure(col,weight=1,uniform="slots")
        self.swap_button = Action(files,"",self.swap,36,"swap",height=36)
        self.swap_button.grid(row=0,column=1,padx=8)
        footer=tk.Frame(box,bg=BG)
        footer.pack(fill="x",pady=(24,0))
        self.plan_button=Action(footer,"添加反馈",self.edit_plan,129,"notes","line",46)
        self.plan_button.pack(side="left")
        self.settings_button=Action(footer,"核对设置",self.settings,124,"tune",height=46)
        self.settings_button.pack(side="left",padx=(8,0))
        self.start_button=Action(footer,"核对并生成报告",self.start,190,"next","primary",46)
        self.start_button.pack(side="right")
        self.setup_hint = text(box,"",13,MUTED)
        self.setup_hint.pack(fill="x",pady=(14,0))
        self.frames["summary"],self.summary_box = center_box(self)
        self.frames["progress"],progress = center_box(self,530)
        self.task_name=text(progress,"正在核对",23,bold=True)
        self.task_name.pack(anchor="w")
        self.progress = ttk.Progressbar(progress,maximum=100,length=300)
        self.progress.pack(fill="x",pady=(25,18))
        line=tk.Frame(progress,bg=BG)
        line.pack(fill="x")
        self.cancel_button=Action(line,"取消",self.cancel_task,76,style="line",height=36)
        self.cancel_button.pack(side="right")
        self.progress_label=text(line,"",14,MUTED,textvariable=self.status)
        self.progress_label.pack(side="left",fill="x",expand=True)
        self.frames["inspect"]=tk.Frame(self,bg=BG)
        self.setup_labels()
        self.show("setup")

    def setup_labels(self):
        count = len(parse_plan(self.plan))
        self.plan_button.text = "反馈 %d 条" % count if count else "添加反馈"
        self.plan_button.paint()
        setting = self.mode.get().replace("（"," · ").replace("）","")
        pairing = "自动匹配" if "自动" in self.pairing.get() else "按页码"
        hint = setting+"   ·   "+pairing
        if count:
            codes=[r["code"] for r in parse_plan(self.plan).values()]
            hint+="   ·   "+("、".join(codes[:4]) + (" 等" if count>4 else ""))
        if count and self.mode.get()!=PROOF_MODE:
            hint += "   ·   当前模式不使用反馈"
        self.setup_hint.configure(text=hint)

    def show(self,name):
        if self.screen:
            self.frames[self.screen].pack_forget()
        self.screen=name
        self.frames[name].pack(fill="both",expand=True)
        self.focus_set()

    def swap(self):
        if self.busy:
            return
        before = self.old.get()
        self.old.set(self.new.get())
        self.new.set(before)
        self.status.set("新旧版已互换，请确认反馈对应旧版页码。" if self.plan else "新旧版已互换。")

    def settings(self):
        if self.busy:
            return
        win = dialog(self,"核对设置")
        mode,pair = tk.StringVar(value=self.mode.get()),tk.StringVar(value=self.pairing.get())
        for name,var,values in (("核对方式",mode,MODES),("页面对应",pair,PAIRS)):
            ttk.Label(win,text=name).pack(anchor="w",pady=(6,5))
            ttk.Combobox(win,textvariable=var,values=values,state="readonly",width=38).pack(fill="x",pady=(0,12))
        ttk.Label(win,text="效果图模式支持反馈清单。有插页或删页时可选自动匹配。",foreground=MUTED,wraplength=370).pack(anchor="w",pady=(0,14))
        def apply():
            self.mode.set(mode.get())
            self.pairing.set(pair.get())
            self.setup_labels()
            win.destroy()
        ttk.Button(win,text="检测范围",command=lambda:messagebox.showinfo("检测范围",GUIDANCE+"\n\n"+LIMITATION,parent=win)).pack(side="left")
        ttk.Button(win,text="完成",command=apply,style="Accent.TButton").pack(side="right")

    def task_screen(self,title,cancellable=True):
        self.task_name.configure(text=title)
        self.progress["value"]=0
        if cancellable:
            self.progress.configure(mode="determinate")
            self.cancel_button.pack(side="right",before=self.progress_label)
        else:
            self.cancel_button.pack_forget()
            self.progress.configure(mode="indeterminate")
            self.progress.start(15)
        self.return_screen=self.screen
        self.show("progress")

    def cancel_task(self):
        self.cancel.set()
        self.status.set("等待当前步骤结束…")

    def summary_view(self):
        if self.busy or not self.result:
            return
        r = self.result
        box=self.summary_box
        for w in box.winfo_children():
            w.destroy()
        top=tk.Frame(box,bg=BG)
        top.pack(fill="x",pady=(0,16))
        status = text(top,"  核对完成",25,bold=True)
        status.img = ImageTk.PhotoImage(glyph("check",MINT,28),master=self)
        status.configure(image=status.img,compound="left")
        status.pack(side="left")
        Action(top,"新建核对",self.new_check,115,"plus").pack(side="right")
        card=tk.Frame(box,bg=SURFACE,highlightbackground=LINE,highlightthickness=1,padx=26,pady=21)
        card.pack(fill="x")
        self.file_caption = text(card,clip(r["old"]["name"],14,348)+"     →     "+clip(r["new"]["name"],14,348),14,"#c1c6d0")
        self.file_caption.pack(anchor="w")
        pages=r["pages"]
        risks=[i for i,p in enumerate(pages) if priority(p)]
        risks.sort(key=lambda i:state(pages[i]) not in ("人工标疑","疑似漏改","疑似误改","部分完成"))
        metrics=tk.Frame(card,bg=SURFACE)
        metrics.pack(fill="x",pady=(20,4))
        counts=[("核对页数",len(pages)),("优先复核",len(risks)),
                ("单页变化",sum(bool(local_changes(p)) for p in pages))]
        if r["options"].get("proof"):
            counts.append(("共性位置",len(r.get("common",[]))))
        else:
            counts.append(("文档变化",len(r["document_changes"])))
        for col,(name,n) in enumerate(counts):
            metrics.columnconfigure(col,weight=1,uniform="metrics")
            text(metrics,str(n),29,AMBER if col==1 and n else INK,True).grid(row=0,column=col,sticky="w")
            text(metrics,name,13,MUTED).grid(row=1,column=col,sticky="w",pady=(3,0))
        tk.Frame(card,bg=LINE,height=1).pack(fill="x",pady=(19,13))
        if risks:
            for i in risks[:3]:
                p=pages[i]
                row = tk.Frame(card,bg=SURFACE,cursor="hand2")
                row.pack(fill="x",pady=2)
                code = (p.get("feedback") or {}).get("code") or ("P%s" % (p["old_page"] or p["new_page"]))
                text(row,clip(code,14,145),14,bold=True).pack(side="left")
                text(row,state(p),13,AMBER).pack(side="left",padx=16)
                message = next((c["title"] for c in p["changes"] if c["kind"]=="反馈"),"")
                message = message or (p.get("ai") or {}).get("action") or (p.get("feedback") or {}).get("note") or local_note(p)
                text(row,clip(message,13,410),13,MUTED).pack(side="left")
                Action(row,"查看",lambda i=i:self.inspect(i),64,"right",height=32,bg=SURFACE).pack(side="right")
                for link in [row]+[w for w in row.winfo_children() if isinstance(w,tk.Label)]:
                    link.bind("<Button-1>",lambda e,i=i:self.inspect(i))
            if len(risks)>3:
                text(card,"另有 %d 页待重点复核，详见报告。"%(len(risks)-3),13,MUTED).pack(anchor="w",pady=(7,0))
        else:
            text(card,"未发现优先复核项，请在报告中确认修改范围。",14,MUTED).pack(anchor="w",pady=(5,0))
        shifts=[g for g in r.get("common",[]) if g.get("kind")=="stroke_shift"]
        if shifts:
            text(card,"另有 %d 组浅色笔画同向微移，已单列在报告的「共性位置」。"%len(shifts),
                 13,MUTED).pack(anchor="w",pady=(5,0))
        if any(p.get("ai") or p.get("ai_error") for p in pages):
            text(card,"AI 已初审 %d 页，待重试 %d 页"%(sum(bool(p.get("ai")) and not p.get("ai_error") for p in pages),
                 sum(bool(p.get("ai_error")) for p in pages)),13,MUTED).pack(anchor="w",pady=(8,0))
        footer=tk.Frame(box,bg=BG)
        footer.pack(fill="x",pady=(22,0))
        Action(footer,"逐页对照",self.inspect,125,"compare","line",46).pack(side="left")
        Action(footer,"AI 审稿",self.cloud_dialog,110,"ai",height=46).pack(side="left",padx=6)
        self.report_button=Action(footer,"打开报告" if self.report_current() else "生成并打开报告",self.open_report,181,"notes","primary",46)
        self.report_button.pack(side="right")
        self.more_button=Action(footer,"",self.more,45,"more",height=46)
        self.more_button.pack(side="right",padx=9)
        self.show("summary")

    def more(self):
        menu=popup(self)
        menu.add_command(label="另存为 PDF…",command=self.make_pdf)
        menu.add_command(label="导出 HTML…",command=self.export)
        menu.add_command(label="打开结果文件夹",command=lambda:os.startfile(str(self.directory)))
        menu.add_separator()
        menu.add_command(label="调整本次核对",command=lambda:self.new_check(keep=True))
        menu.add_command(label="打开已有结果…",command=self.load)
        b=self.more_button
        menu.tk_popup(b.winfo_rootx(),b.winfo_rooty()+b.winfo_height())

    def new_check(self,keep=False):
        if self.busy:
            return
        self.result=self.directory=None
        self.selected_change=None
        self.preview.clear()
        self.photos.clear()
        self.change_refs=[]
        self.pages.delete(*self.pages.get_children())
        for canvas in self.canvases:
            canvas.delete("all")
        if not keep:
            self.old.set("")
            self.new.set("")
            self.plan,self.refs="",{}
            self.mode.set(PROOF_MODE)
            self.pairing.set(PAIRS[0])
        self.setup_labels()
        self.status.set("本地核对，完成后自动生成 PDF 报告。")
        self.show("setup")

    def inspect(self,index=None):
        if self.busy or not self.result:
            return
        self.show("inspect")
        if index is not None:
            if not self.pages.exists(str(index)):
                self.filter_mode.set("全部页面")
                self.populate_pages()
            self.pages.selection_set(str(index))
            self.pages.see(str(index))
            self.select_page()
        self.after_idle(self.reveal_page)

    def reveal_page(self):
        if self.screen!="inspect":
            return
        self.fit()
        if self.pages.selection():
            self.pages.see(self.pages.selection()[0])

