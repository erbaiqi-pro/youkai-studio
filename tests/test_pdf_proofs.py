"""Regression tests for review triage, independent of the client's PDF files."""
import io
import json
from pathlib import Path
import tempfile
import unittest

import numpy as np
from PIL import Image, ImageDraw
from openpyxl import Workbook
from test_pdf_core import make_pdf
from pdfcheck.core import Options, compare_pdfs, all_changes
from pdfcheck.proofs import parse_plan, proof_regions, summarize_proofs
from pdfcheck.feedback import read_feedback
from pdfcheck.report import export_report


def pair(old, new, i):
    *_, regions, pixels = proof_regions(old, new)
    return dict(old_page=i, new_page=i, width=old.width, height=old.height,
                changes=[dict(kind="画面", **r) for r in regions], changed_pixels=pixels)


class ProofTests(unittest.TestCase):
    def test_sheet_notes_and_final_exceptions(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder)/"反馈.xlsx"
            book = Workbook()
            sheet = book.active
            sheet.append(["日期","部门","卡号","问题描述","图片","备注"])
            sheet.append([None, None, "所有", "统一字号"])
            sheet.append([None, None, "73SYFT002", "原来要改", None, None, None, None, None, "已确认不修改"])
            sheet.append([None, None, "73SYFT037", "放大\n人物", None, "调色"])
            book.save(path)
            plan = parse_plan(read_feedback(path))
            self.assertEqual(set(plan), {0,2,37})
            self.assertTrue(plan[2]["locked"])
            self.assertIn("调色", plan[37]["note"])

    def test_invalid_mappings_are_not_silent(self):
        for text in ("abc 换图", "00 说明", "AB1 改色\nCD1 修改", "1 已确认不修改\n1 放大", "2"):
            with self.assertRaises(ValueError):
                parse_plan(text)

    def test_feedback_and_out_of_plan(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            a, b = root/"a.pdf", root/"b.pdf"
            make_pdf(a, [{}, {}, {}, {}])
            make_pdf(b, [{}, {"text":"X"}, {"text":"Y"}, {"x":70}])
            plan = "1 变色 <script>\n2 已确认不修改\n3 换图"
            r = compare_pdfs(a,b,root/"out",Options(proof=True, feedback=plan,dpi=100))
            self.assertEqual([p["status"] for p in r["pages"]],["疑似漏改","锁定页变化","有变化待核","表外变化"])
            self.assertTrue(all(c["review"] == "pending" for c in all_changes(r)))
            path = export_report(r, root/"out", root/"核对.html")
            html = path.read_text(encoding="utf8")
            self.assertIn("&lt;script&gt;",html)
            self.assertIn("锁定页变化",html)
            self.assertIn("data:image/jpeg;base64",html)
            self.assertNotIn("_shape", json.dumps(r))
            with self.assertRaises(ValueError):
                compare_pdfs(a,b,root/"bad",Options(proof=True, feedback="6 放大"))
            self.assertFalse((root/"bad/result.json").exists())

    def test_compression_vs_visible_edit(self):
        old = Image.new("RGB", (512,512), (101, 105, 160))
        ink = ImageDraw.Draw(old)
        for x in range(14,500,16):
            ink.line((x,15,x,495), fill=(135,140,170), width=2)
        buf = io.BytesIO()
        old.save(buf, format="JPEG", quality=67)
        new = Image.open(io.BytesIO(buf.getvalue())).convert("RGB")
        self.assertFalse(pair(old,new,1)["changes"])
        ImageDraw.Draw(new).rectangle((35,50,46,66), fill="black")
        self.assertEqual(len(pair(old,new,1)["changes"]),1)

    def test_repetition_does_not_clear_other_changes(self):
        old = Image.new("RGB",(450,300),"white")
        pages = []
        for i in range(1,7):
            new = old.copy()
            draw = ImageDraw.Draw(new)
            draw.rectangle((24,238,123,266),fill="black")
            if i==5:
                draw.rectangle((102,25,122,90), fill="red")
            pages.append(pair(old,new,i))
        result = {"pages":pages, "limitations":"", "document_changes":[]}
        summarize_proofs(result, parse_plan("所有 调整标志\n1 换图\n2 已确认不修改"))
        self.assertEqual(len(result["common"]),1)
        self.assertEqual(result["common"][0]["pages"],list(range(1,7)))
        self.assertEqual([p["status"] for p in pages],["疑似漏改","锁定页","仅共性","仅共性","表外变化","仅共性"])

    def test_color_change_does_not_prove_enlargement(self):
        rng = np.random.default_rng(33)
        old = Image.fromarray(rng.integers(30,175,(320,320,3),dtype=np.uint8))
        new = Image.fromarray(np.asarray(old) + np.array([25,0,0],np.uint8))
        big = old.resize((352,352)).crop((16,16,336,336))
        pages = [pair(old,new,1), pair(old,big,2)]
        result = {"pages":pages, "limitations":"", "document_changes":[]}
        summarize_proofs(result, parse_plan("1 放大并调色\n2 放大"))
        self.assertEqual(pages[0]["status"],"疑似漏改")
        self.assertEqual(pages[1]["status"],"有变化待核")
        self.assertAlmostEqual(pages[1]["changes"][0]["motion"]["scale"],1.1,delta=.02)

    def test_insert_preserves_old_page_plan(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            a,b = root/"a.pdf", root/"b.pdf"
            make_pdf(a,[{"text":"A"},{"text":"B"}])
            make_pdf(b,[{"text":"A"},{"text":"INSERT"},{"text":"B"}])
            r = compare_pdfs(a,b,root/"out",Options(proof=True,feedback="2 放大",pairing="auto",dpi=90))
            self.assertEqual(r["pages"][1]["status"],"页面增删")
            self.assertEqual(r["pages"][2]["status"],"疑似漏改")


if __name__ == "__main__":
    unittest.main()
