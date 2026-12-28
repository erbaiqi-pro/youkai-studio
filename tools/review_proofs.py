"""Local, repeatable PDF visual comparison. Input PDFs are read-only."""
import argparse
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(ROOT/"src/modules"), str(ROOT/"dev_dependencies/pdfium-python")]

from pdfcheck.core import Options, compare_pdfs
from pdfcheck.feedback import read_feedback, sheet_references
from pdfcheck.pdf_report import export_pdf
from pdfcheck.report import export_report


def main():
    parser = argparse.ArgumentParser(description="按旧版页码核对两版效果图，生成可用 YOUKAI 复核的结果。")
    parser.add_argument("old", type=Path)
    parser.add_argument("new", type=Path)
    parser.add_argument("output", type=Path, help="新结果目录")
    parser.add_argument("--feedback", type=Path, help="Excel 活动工作表，或 UTF-8 旧页码或卡号 + Tab + 反馈")
    parser.add_argument("--auto", action="store_true", help="存在插页、删页时尝试自动匹配")
    parser.add_argument("--html", action="store_true", help="同时生成独立 HTML 报告")
    parser.add_argument("--pdf", action="store_true", help="同时生成本地 PDF 核对报告")
    args = parser.parse_args()
    if args.output.exists():
        parser.error("请指定尚不存在的结果目录。")
    feedback = read_feedback(args.feedback) if args.feedback else ""
    opts = Options(proof=True, feedback=feedback, pairing="auto" if args.auto else "index")
    refs = sheet_references(args.feedback) if args.feedback else {}
    result = compare_pdfs(args.old, args.new, args.output, opts, progress=lambda msg, pct: print(msg, flush=True),references=refs)
    for p in result["pages"]:
        print(p["old_page"], "→", p["new_page"], p["status"],
              " / ".join(c["title"] for c in p["changes"] if not c.get("common")))
    if args.html:
        export_report(result, args.output, args.output/"核对报告.html")
    if args.pdf:
        export_pdf(result,args.output,args.output/"核对报告.pdf")
    print(args.output.resolve()/"result.json")


if __name__ == "__main__":
    main()
