from __future__ import annotations

import base64
import html
import io
import json
import re
from pathlib import Path

from PIL import Image

from .core import summary
from .review import local_changes, opinion, priority as needs_review, state


LABELS = {"pending": "待复核", "expected": "预期修改", "unexpected": "疑似误改"}


def escaped(value):
    if isinstance(value, (dict, list)):
        value = json.dumps(value, ensure_ascii=False, indent=2)
    return html.escape("（无）" if value is None else str(value))


def image_uri(path, proof=False):
    with Image.open(path) as source:
        im = source.convert("RGB")
        im.thumbnail((1200, 1500) if proof else (1800, 2400))
        out = io.BytesIO()
        if proof:
            im.save(out, format="JPEG", quality=89)
            return "data:image/jpeg;base64," + base64.b64encode(out.getvalue()).decode("ascii")
        im.save(out, format="PNG", optimize=True)
    return "data:image/png;base64," + base64.b64encode(out.getvalue()).decode("ascii")


def export_report(result, directory, target):
    if not result.get("complete"):
        raise ValueError("未完成的比较不能导出为检查报告。")
    target, directory = Path(target), Path(directory)
    if target.suffix.lower() != ".html":
        target = target.with_suffix(".html")
    s = summary(result)
    proof = result["options"].get("proof", False)
    rows = []
    links = []

    def change_card(c):
        detail = ""
        if "before" in c or "after" in c:
            detail = '<div class="values"><pre>旧版\n%s</pre><pre>新版\n%s</pre></div>' % (escaped(c.get("before")), escaped(c.get("after")))
        return '<li class="change %s"><span class="tag">%s</span> <b>%s · %s</b>%s</li>' % (
            c["review"], LABELS[c["review"]], escaped(c["kind"]), escaped(c["title"]), detail)

    if proof:
        for key in ("code_check","audit_summary"):
            if result.get(key):
                rows.append('<section>'+escaped(result[key]).replace("\n","<br>")+'</section>')
        groups = ["<li>共性 %d%s · 旧版第 %s 页</li>" % (n, " · "+escaped(g["label"]) if g.get("label") else "", escaped("、".join(map(str, g["pages"]))))
                  for n, g in enumerate(result["common"], 1)]
        priority = ['<a href="#p%d">旧 P%s → 新 P%s · %s</a>' %
                    (i, p["old_page"] or "—", p["new_page"] or "—", escaped(state(p)))
                    for i, p in enumerate(result["pages"]) if needs_review(p)]
        rows.append('<section><h2>优先复核</h2><nav>%s</nav><h2>共性位置</h2><ul>%s</ul></section>' %
                    ("".join(priority) or "没有优先提示，仍需逐项确认。", "".join(groups) or "未发现重复区域。"))
    if result["document_changes"]:
        rows.append('<section><h2>文档级变化</h2><ul>%s</ul></section>' % "".join(change_card(c) for c in result["document_changes"]))
    for idx, page in enumerate(result["pages"]):
        label = '旧版 P%s → 新版 P%s' % (page["old_page"] or "—", page["new_page"] or "—")
        if proof:
            label += ' · ' + escaped(state(page))
        links.append('<a href="#p%s">%s · %s 项</a>' % (idx, label, len(page["changes"])))
        row = page.get("feedback")
        if row:
            label += '<br><small>反馈 %s · %s</small>' % (escaped(row["code"]), escaped(row["note"]))
        if opinion(page):
            label += '<br><small>%s</small>' % escaped(opinion(page)).replace("\n","<br>")
        if page.get("sampling"):
            label += '<br><small>疑似采样差异，保留复查　%s</small>' % escaped("、".join(str(c["bbox"]) for c in page["sampling"]))
        if not page["changes"] and not page.get("sampling"):
            rows.append('<section id="p%s"><h2>%s</h2><p>当前设置下未检出差异 · %s DPI</p></section>' % (idx, label, page["dpi"]))
            continue
        pics = []
        for key, name in (("old", "旧版"), ("new", "新版"), ("diff", "候选区域（粉色）" if proof else "差异像素（粉色）")):
            uri = image_uri(directory / page["images"][key], proof)
            boxes = ""
            for num, c in enumerate(page["changes"]):
                box = c.get("bbox")
                if box:
                    x, y, xx, yy = box
                    color = {"pending": "#f43f5e", "expected": "#10b981", "unexpected": "#f59e0b"}[c["review"]]
                    boxes += '<span class="box" title="%s" style="left:%.5f%%;top:%.5f%%;width:%.5f%%;height:%.5f%%;border-color:%s"></span>' % (
                        escaped(c["title"]), x/page["width"]*100, y/page["height"]*100,
                        (xx-x)/page["width"]*100, (yy-y)/page["height"]*100, color)
            pics.append('<figure><figcaption>%s</figcaption><div class="sheet"><img loading="lazy" src="%s" alt="%s">%s</div></figure>' % (name, uri, name, boxes))
        warning = '<p class="warning">%s</p>' % escaped(page["warning"]) if page["warning"] else ""
        area = "候选面积约" if proof else "差异面积"
        rows.append('<section id="p%s"><h2>%s</h2><p>%s DPI · %s %s px · 页面占比 %.5f%%</p>%s<div class="pictures">%s</div><ul>%s</ul></section>' % (
            idx, label, page["dpi"], area, page["changed_pixels"], page["changed_ratio"]*100, warning, "".join(pics),
            "".join(change_card(c) for c in page["changes"])))
    warnings = "".join('<li>%s</li>' % escaped(w) for w in result["warnings"])
    status = "请复核待确认项"
    if not s["changes"]:
        status = "当前检测范围内未检出差异"
    elif not s["pending"]:
        status = "复核完成，存在疑似误改" if s["unexpected"] else "复核完成，已检出项均为预期修改"
    source_info = "".join('<p><b>%s</b> %s<br><small>SHA-256 %s</small></p>' % (
        label, escaped(result[key]["name"]), result[key]["sha256"]) for key, label in (("old", "旧版"), ("new", "新版")))
    template = '''<!doctype html><html lang="zh-CN"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>PDF 印前自检报告</title><style>
*{box-sizing:border-box}body{margin:0;background:#f3f5f8;color:#17263c;font:15px/1.65 "Microsoft YaHei",sans-serif}
header{background:#142c48;color:white;padding:34px max(5vw,24px)}h1{margin:0;font-size:30px}header p{color:#cedded}
main{max-width:1500px;margin:auto;padding:25px}section{background:white;padding:25px;margin:22px 0;border-radius:12px;border:1px solid #dde4eb}
h2{font-size:20px;margin-top:0}.stats{display:flex;gap:14px;flex-wrap:wrap}.stat{background:#fff;border:1px solid #d9e3ed;padding:16px 26px;border-radius:10px}.stat b{font-size:28px;display:block}
.pictures{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:16px}figure{margin:0}figcaption{padding:8px 0;font-weight:700}.sheet{position:relative;border:1px solid #d8dfe9;background:#fff}.sheet img{display:block;width:100%;height:auto}.box{position:absolute;border:2px solid;pointer-events:none;min-width:3px;min-height:3px}
ul{padding:0;list-style:none}.change{border-left:4px solid #ef476f;background:#f8f9fc;padding:13px 16px;margin:12px 0}.change.expected{border-color:#10b981}.change.unexpected{border-color:#f59e0b}.tag{font-size:12px;border:1px solid #cbd5e1;border-radius:5px;padding:3px 7px;margin-right:8px}
.values{display:grid;grid-template-columns:1fr 1fr;gap:12px}pre{font:13px/1.7 "Microsoft YaHei",sans-serif;white-space:pre-wrap;word-break:break-all;background:white;padding:12px;border:1px solid #e4e9ee;max-height:300px;overflow:auto}.warning{color:#80501a;background:#fff6df;padding:12px;border-radius:7px}nav{display:flex;gap:10px;flex-wrap:wrap}nav a{color:#2466ab;text-decoration:none;background:#eaf1f9;padding:5px 12px;border-radius:5px}small{overflow-wrap:anywhere;color:#67778a}.toolbar{display:flex;gap:10px;align-items:center;margin-top:15px}button{border:0;border-radius:6px;background:#2d6eb3;color:white;padding:9px 14px;cursor:pointer}.hide-boxes .box{display:none}@media(max-width:850px){.pictures,.values{grid-template-columns:1fr}}@media print{body{background:white}section{break-inside:avoid}.toolbar,nav{display:none}pre{max-height:none}main{padding:0}.pictures{grid-template-columns:repeat(3,minmax(0,1fr))}}
</style><header><h1>PDF 印前自检报告</h1><p>%(status)s · %(date)s</p></header><main>
<div class="stats"><div class="stat"><b>%(changed_pages)s / %(pages)s</b>有差异的页面组</div><div class="stat"><b>%(changes)s</b>全部检查项</div><div class="stat"><b>%(pending)s</b>待复核</div><div class="stat"><b>%(expected)s</b>预期修改</div><div class="stat"><b>%(unexpected)s</b>疑似误改</div></div>
<section>%(sources)s<p>设置：%(settings)s。预览图已缩小，精确像素与坐标保存在 JSON；细小变化请回到程序放大核对。</p><p class="warning">%(limitations)s</p><ul>%(warnings)s</ul><div class="toolbar"><button onclick="document.body.classList.toggle('hide-boxes')">显示 / 隐藏差异框</button><button onclick="window.print()">打印 / 另存为 PDF</button></div></section>
<nav>%(links)s</nav>%(rows)s<footer><small>原始 PDF 未被修改 · 初审建议需人工确认 · 报告包含文件画面，请按原稿的保密要求保存。</small></footer></main></html>'''
    fields = {
        **s, "status": status, "date": escaped(result["created"]), "sources": source_info,
        "settings": escaped("%s DPI / RGB 通道容差 %s / 最少 %s 像素 / %s" % (
            result["options"]["dpi"], result["options"]["tolerance"], result["options"]["min_pixels"],
            "按页码比较" if result["options"]["pairing"] == "index" else "自动匹配页面")),
        "limitations": escaped(result["limitations"]), "warnings": warnings, "links": "".join(links), "rows": "".join(rows)}
    if proof:
        fields.update(changed_pages=sum(bool(local_changes(p)) for p in result["pages"]),
                      priority_pages=len(priority),shared=len(groups))
        template=template.replace("有差异的页面组","单页变化").replace(
            "%(changes)s</b>全部检查项","%(priority_pages)s</b>优先复核页").replace(
            "%(pending)s</b>待复核","%(shared)s</b>共性位置")
        fields["settings"] = "效果图核对 · %s DPI · %s" % (
            result["options"]["dpi"], "按页码比较" if result["options"]["pairing"] == "index" else "自动匹配页面")
        template = template.replace("PDF 印前自检报告", "PDF 效果图核对报告").replace("精确像素与坐标", "候选面积与坐标")
    document = re.sub(r"%\((\w+)\)s", lambda match: str(fields[match.group(1)]), template)
    temp = target.with_suffix(".html.tmp")
    temp.write_text(document, encoding="utf-8")
    temp.replace(target)
    target.with_suffix(".json").write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
    return target
