"""Static, self-contained review sheets printed with the local browser."""
from __future__ import annotations

import html
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

from PIL import Image
from pypdf import PdfReader

from .core import Cancelled, summary
from .review import (evidence_area, focus_area, local_changes, local_file, local_note, opinion, page_label,
                     paired_pictures, picture, priority, state, shared_area, spot_pages)

CSS = """
@page {size:A4;margin:14mm 13mm 16mm;
 @top-left{content:'YOUKAI    /    DESIGN REVIEW';color:#496477;font:700 8pt Arial;letter-spacing:1.6px}
 @top-right{content:'PROOF   ·   版本核对';color:#496477;font:8pt 'Microsoft YaHei'}
 @bottom-left{content:'效果图复核    /    请以最终确认稿为准';color:#637786;font:8pt 'Microsoft YaHei'}
 @bottom-right{content:counter(page)'   /   'counter(pages);color:#223c56;font:700 9pt Arial}
}
*{box-sizing:border-box;-webkit-print-color-adjust:exact}
body{font:10pt/1.55 'Microsoft YaHei',sans-serif;margin:0;color:#203b53;overflow-wrap:anywhere}
header{background:#12334c;padding:9mm 8mm 7mm;color:white;border-radius:4mm}
header span{font:bold 9pt Arial;color:#8ae0d7;letter-spacing:2px}
h1{font-size:24pt;margin:2mm 0 4mm;letter-spacing:1px}
header div{font-size:9.5pt;color:#dfecf4;line-height:1.85}
.metrics{display:flex;gap:3mm;margin:5mm 0 6mm}
.metric{flex:1;padding:4mm;background:#edf4f6;border-radius:2.5mm;color:#537084;font-size:9pt}
.metric b{display:block;font:700 23pt Arial;color:#163c55;margin:0 0 1mm}
.metric:first-child{background:#fff1e6}.metric:first-child b{color:#aa4f24}
h2{font-size:14pt;color:#12334c;margin:5mm 0 3mm;break-after:avoid}
h2 i{font:700 11pt Arial;color:#008377;padding-right:3mm}
h3{font-size:11.5pt;margin:0 0 1.6mm}p{margin:1mm 0 2mm}p:last-child{margin-bottom:0}
small,.muted,figcaption{font-size:8.5pt;color:#547183}
.tag{display:inline-block;border-radius:1.5mm;padding:.65mm 2mm;background:#e2f4f1;font-size:8.5pt;color:#07685f;font-weight:bold;vertical-align:middle}
.risk{background:#ffeadb;color:#a14619}
.row,article,.info,.tile{break-inside:avoid}
.row{padding:2.6mm 0;border-bottom:1px solid #dae4e8}
.info{padding:4mm 5mm;margin:3mm 0;background:#eff5f7;border-left:1.1mm solid #14867f}
.newpage{break-before:page;margin-top:0}
article{border:1px solid #ccdbe2;padding:4mm;border-radius:3mm;margin-bottom:3.6mm}
.flex{display:flex;gap:3mm;align-items:center}
.text{flex:1;min-width:0;font-size:9.5pt}
figure{margin:0;text-align:center;width:49mm}
figure img{width:100%;height:59mm;object-fit:contain;display:block;background:#f2f5f6;border-radius:1.5mm}
figcaption{margin-top:1mm;font-weight:bold}
.group figure{width:51mm}.group img{height:27mm}
.detail{border-top:1px solid #dae4e8;margin-top:3mm;padding-top:2mm;white-space:pre-wrap;font-size:9pt;line-height:1.7}
.tiles{display:grid;grid-template-columns:repeat(5,1fr);gap:3mm}
.tile{background:#edf3f6;padding:1.4mm;border-radius:1.5mm;text-align:center;font-size:8pt}
.tile img{height:26mm;width:100%;object-fit:contain;display:block;margin-bottom:1mm}
.tile strong{display:block;color:#24615f;font-size:8pt}.tile.alert{background:#ffeadb}.tile.alert strong{color:#a14619}
"""


def esc(s):
    return html.escape(str(s if s is not None else "—"))


def tag(p):
    return '<span class="tag%s">%s</span>' % (" risk" if priority(p) else "",esc(state(p)))


def label(p):
    row = p.get("feedback")
    return esc(row["code"] if row else "P%s" % (p["old_page"] or p["new_page"]))


def figures(directory,p,box):
    images = paired_pictures(directory,p,box,760)
    return "".join('<figure><img src="%s"><figcaption>%s</figcaption></figure>' % (img,title)
                   for img,title in zip(images,("旧版   /   BEFORE","新版   /   AFTER")))


def coverage(ids):
    spans = []
    for i in sorted(set(ids)):
        if spans and i==spans[-1][1]+1:
            spans[-1][1] = i
        else:
            spans.append([i,i])
    return "、".join(str(a) if a==b else "%s–%s"%(a,b) for a,b in spans)


def render_html(r,directory,tick=lambda *a:None):
    pages = r["pages"]
    groups = r.get("common",[])
    risks = [p for p in pages if priority(p)]
    ai = sum(bool(p.get("ai")) and not p.get("ai_error") for p in pages)
    spot = spot_pages(r)
    details = sorted([p for p in pages if p.get("feedback") or local_changes(p) or opinion(p) or priority(p) or p["old_page"] in spot],
                     key=lambda p:not priority(p))
    s = summary(r)
    out = ['<!doctype html><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="default-src \'none\'; img-src data:; style-src \'unsafe-inline\'">',
           '<title>YOUKAI · 效果图复核</title><style>'+CSS+'</style>',
           '<header><span>YOUKAI　/　PROOF REVIEW</span><h1>效果图版本核对报告</h1>',
           '<div>旧版　%s<br>新版　%s</div></header>' % (esc(r["old"]["name"]),esc(r["new"]["name"])),
           '<div class="metrics">']
    for k,v in (("优先复核页",len(risks)),("对照页组",len(pages)),
                ("单页反馈",sum(bool(p.get("feedback")) for p in pages)),("共性位置",len(groups))):
        out.append('<div class="metric"><b>%02d</b>%s</div>'%(v,k))
    out += ['</div><h2><i>01</i> 优先复核</h2>']
    for p in risks:
        out.append('<div class="row">%s　<b>%s</b>　%s<p>%s</p></div>'%(tag(p),label(p),esc(page_label(p)),esc(local_note(p))))
    if not risks:
        out.append('<p>当前设置下没有优先提示。请核实反馈完成度、全套调整和表外变化。</p>')
    if r.get("audit_summary"):
        out.append('<div class="info">'+esc(r["audit_summary"]).replace("\n","<br>")+'</div>')
    out.append('<h2><i>02</i> 全套要求与文档变化</h2>')
    if r.get("global_note"):
        out.append('<div class="info"><b>全套反馈</b>　%s</div>'%esc(r["global_note"]))
    for c in r["document_changes"]:
        mark = {"pending":"待核","unexpected":"人工标疑","expected":"预期"}[c["review"]]
        out.append('<div class="row"><b>%s</b>　<small>%s</small><p>%s</p></div>'%(
            esc(c["title"]),mark,esc(c["after"]) if c["kind"]=="反馈" else esc(c.get("before"))+"　→　"+esc(c.get("after"))))
    if not r["document_changes"]:
        out.append("<p>未检出文档级变化。</p>")
    out.append('<h2><i>03</i> 核对范围</h2>')
    if r.get("code_check"):
        out.append('<p>'+esc(r["code_check"])+'</p>')
    mode = "效果图降噪" if r["options"].get("proof") else "像素与印前"
    out.append('<p>%s　·　目标 %s DPI　·　%s</p>'%(mode,esc(r["options"]["dpi"]),esc(r["created"][:16].replace("T"," "))))
    if r["options"].get("proof"):
        extra="，反馈外变化 %d 页"%sum(p.get("status")=="表外变化" for p in pages) if r["options"].get("feedback") else ""
        out.append('<p>检出单页变化 %d 页%s。共性位置及导出差异单列。</p>'%(
            sum(bool(local_changes(p)) for p in pages),extra))
    if s["expected"] or s["unexpected"] or not r["options"].get("proof"):
        out.append('<p>人工已标预期 %d 项，疑似误改 %d 项，待复核 %d 项（含重复位置）。</p>'%(s["expected"],s["unexpected"],s["pending"]))
    if ai or any(p.get("ai_error") for p in pages):
        out.append('<p>DeepSeek 初审 %d / %d 页，%d 页待重试。初审仅供参考，以人工复核为准。</p>'%(
            ai,len(pages),sum(bool(p.get("ai_error")) for p in pages)))
    elif r.get("audit_summary"):
        out.append('<p>本地检测　·　附图像复核意见，未调用 DeepSeek。请以原稿及最终确认为准。</p>')
    else:
        out.append('<p>本地报告　·　未使用 AI 初审。画面有变化并不代表已完成全部修图要求。</p>')
    out.append('<p class="muted">局部比例由特征点估计。共性按位置与形态归组，需核查例外页。细字、清晰度与裁切边缘请放大原稿复核。逐项坐标和像素记录请打开配套自检结果。</p>')
    for text in r["warnings"]:
        out.append('<p class="muted">'+esc(text)+'</p>')
    if groups:
        out.append('<h2 class="newpage"><i>04</i> 共性位置　<small>每组展示一页样本，页码按旧版列出</small></h2>')
    for i,g in enumerate(groups,1):
        tick("生成共性位置样本",i*10/len(groups))
        p = next(x for x in pages if x["old_page"]==g.get("sample",g["pages"][0]))
        subtitle='<p><b>'+esc(g["label"])+'</b></p>' if g.get("label") else ""
        out.append('<article class="group"><div class="flex"><div class="text"><h3>共性 %02d　·　%d 页</h3>%s<p>检出于 P%s</p><small>样本　%s</small></div>%s</div></article>'%(
            i,len(g["pages"]),subtitle,coverage(g["pages"]),esc(page_label(p)),figures(directory,p,focus_area(p,g["bbox"]))))
    if any(g.get("kind")=="stroke_shift" for g in groups):
        out.append('<div class="info">相近区域的浅色笔画出现同向微移。以上页码仅列出达到检测阈值的页，原位置与候选框仍可逐项查看。请核实是否接受该位移，并检查补字、漏字或错字。</div>')
    section = 5 if groups else 4
    if details:
        out.append('<h2 class="%s"><i>%02d</i> 逐页复核　<small>优先项在前，展示主要改动区域，完整画面见结果目录</small></h2>'%(
            "" if len(groups)==1 else "newpage",section))
        section += 1
    for i,p in enumerate(details):
        tick("生成逐页证据　"+page_label(p),10+45*i/len(details))
        row = p.get("feedback") or {}
        c = p["changes"]
        targeted = p["old_page"] in spot and not row and not local_changes(p)
        note = "全套抽查　"+r["global_note"] if targeted else row.get("note","核对反馈之外的画面变化")
        area = shared_area(p) if targeted else None
        text = "展示共性位置样本。请对照两版及相邻款，确认是否符合全套要求。" if area else local_note(p)
        out.append('<article><div class="flex"><div class="text"><h3>%s　%s</h3><small>%s</small><p><b>%s</b></p><p>%s</p>'%(
            label(p),tag(p),esc(page_label(p)),esc(note),esc(text)))
        out.append('<small>人工标疑 %d　·　已标预期 %d</small></div>'%(
            sum(x["review"]=="unexpected" for x in c),sum(x["review"]=="expected" for x in c)))
        crop=focus_area(p,area) if area or not r["options"].get("proof") else evidence_area(p)
        out.append(figures(directory,p,crop)+'</div>')
        notes = opinion(p)
        if notes:
            out.append('<div class="detail">'+esc(notes)+'</div>')
        out.append('</article>')
    for start in range(0,len(pages),25):
        out.append('<h2 class="newpage"><i>%02d</i> 新版全册索引　<small>%02d – %02d / %02d　·　橙色为优先复核</small></h2><div class="tiles">'%(
            section,start+1,min(start+25,len(pages)),len(pages)))
        for j,p in enumerate(pages[start:start+25]):
            tick("生成全册缩略图　"+page_label(p),55+33*(start+j)/len(pages))
            with Image.open(local_file(directory,p["images"]["new" if p["new_page"] else "old"])) as im:
                thumb = picture(im,320,83)
            out.append('<div class="tile%s"><img src="%s">旧 %s → 新 %s<strong>%s</strong></div>'%(
                " alert" if priority(p) else "",thumb,p["old_page"] or "—",p["new_page"] or "—",esc(state(p))))
        out.append('</div>')
    return "".join(out)


def browser():
    for var in ("ProgramFiles","ProgramFiles(x86)","LOCALAPPDATA"):
        if os.getenv(var):
            for name in ("Google/Chrome/Application/chrome.exe","Microsoft/Edge/Application/msedge.exe"):
                path = Path(os.environ[var])/name
                if path.is_file():
                    return path
    raise ValueError("需要本机的 Chrome 或 Edge 来生成 PDF。仍可导出 HTML。")


def export_pdf(result,directory,target,progress=None,cancel=lambda:False):
    if not result.get("complete"):
        raise ValueError("未完成的比较不能导出报告。")
    target = Path(target).resolve()
    if target.suffix.lower()!=".pdf" or any(target==Path(result[k]["path"]).resolve() or
            (target.exists() and Path(result[k]["path"]).exists() and target.samefile(result[k]["path"])) for k in ("old","new")):
        raise ValueError("请另选 PDF 文件名，不能覆盖任一原稿。")
    def tick(msg,pct):
        if cancel():
            raise Cancelled()
        if progress:
            progress(msg,pct)
    exe = browser()
    with tempfile.TemporaryDirectory(prefix="yk-proof-") as folder:
        source = Path(folder)/"report.html"
        output = Path(folder)/"review.pdf"
        source.write_text(render_html(result,directory,tick),encoding="utf-8")
        tick("正在本机排版 PDF…",90)
        args = [str(exe),"--headless","--disable-gpu","--disable-background-networking","--disable-extensions",
                "--disable-sync","--no-first-run","--no-default-browser-check","--no-pdf-header-footer",
                "--user-data-dir="+str(Path(folder)/"profile"),"--print-to-pdf="+str(output),source.as_uri()]
        try:
            subprocess.run(args,check=True,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,
                           creationflags=getattr(subprocess,"CREATE_NO_WINDOW",0),timeout=120)
            if not output.is_file() or not len(PdfReader(str(output)).pages):
                raise ValueError("没有生成有效页面。")
        except (subprocess.SubprocessError, OSError) as exc:
            raise ValueError("浏览器打印失败，请检查本机 Chrome 或 Edge。") from exc
        tick("正在保存 PDF…",99)
        with tempfile.NamedTemporaryFile(dir=target.parent,suffix=".tmp",delete=False) as f:
            tmp = Path(f.name)
        try:
            shutil.copyfile(output,tmp)
            tmp.replace(target)
        finally:
            tmp.unlink(missing_ok=True)
    return target

