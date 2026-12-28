"""No network or client originals required. The transport is an in-process fixture."""
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from PIL import Image
from openpyxl import Workbook
from openpyxl.drawing.image import Image as SheetImage
from test_pdf_core import make_pdf
from pdfcheck.core import Cancelled, Options, compare_pdfs, save_result
from pdfcheck.deepseek import (MODEL, ServiceError, candidates, decode, evidence, read_screenshot,
                               request, review_batch, test_key as check_key, validate)
from pdfcheck.feedback import sheet_references
from pdfcheck.pdf_report import export_pdf, render_html
from pdfcheck.proofs import parse_plan
from pdfcheck.report import export_report
from pdfcheck.review import find_comparison, opinion, picture, priority, read_result, state


def service(data, reason="stop"):
    return {"choices":[{"message":{"content":json.dumps(data)},"finish_reason":reason}],
            "usage":{"prompt_tokens":1200,"completion_tokens":200}}


GOOD = {"checks":[{"task":"放大","status":"疑似漏改","evidence":"肩线未变"},
                  {"task":"去蓝光","status":"符合","evidence":"蓝光减弱"}],"extra":"","action":"核实比例"}


class TestReview(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.tmp = tempfile.TemporaryDirectory()
        cls.root = Path(cls.tmp.name)
        cls.old, cls.new = cls.root/"old.pdf", cls.root/"new.pdf"
        make_pdf(cls.old,[{},{},{}])
        make_pdf(cls.new,[{},{},{"text":"X"}])
        cls.options = Options(dpi=100,proof=True,feedback="所有 重点核对002\n001 放大去蓝光")
        cls.result = compare_pdfs(cls.old,cls.new,cls.root/"sample",cls.options)

    @classmethod
    def tearDownClass(cls):
        cls.tmp.cleanup()

    def setUp(self):
        self.r = json.loads(json.dumps(self.result))
        self.folder = self.root/"sample"
        save_result(self.r,self.folder)

    def test_cache_and_image_validation(self):
        def lookup(options=self.options):
            return find_comparison(self.root,self.old,self.new,options,{},lambda:False)
        self.assertTrue(lookup())
        self.assertFalse(lookup(Options(dpi=101,proof=True)))
        filename = self.folder/self.r["pages"][0]["images"]["diff"]
        saved = filename.read_bytes()
        try:
            filename.write_bytes(saved+b"bad")
            self.assertFalse(lookup())
        finally:
            filename.write_bytes(saved)
        self.r["pages"][0]["images"]["old"]="../0001_old.png"
        save_result(self.r,self.folder)
        with self.assertRaises(ValueError):
            read_result(self.folder)

    def test_names_key_and_manual_text_never_sent(self):
        p = self.r["pages"][0]
        p["manual"]="SECRET_manual"
        p["changes"][0]["review"]="unexpected"
        self.assertEqual(candidates(self.r),[0,1,2])
        calls = []
        def fake(key,body):
            calls.append(body)
            self.assertEqual(body["model"],MODEL)
            raw = json.dumps(body)
            for forbidden in ("old.pdf","new.pdf","SECRET_manual","sk-secret","https://"):
                self.assertNotIn(forbidden,raw)
            self.assertIn("data:image/jpeg;base64",raw)
            return service(GOOD)
        for _ in range(2):
            report = review_batch(self.r,self.folder,[0],"sk-secret",transport=fake)
        self.assertIn("复用 1 页",report)
        self.assertEqual(len(calls),1)
        self.assertEqual(p["ai"]["status"],"部分完成")
        self.assertEqual(p["ai"]["tokens"],1400)
        self.assertEqual(state(p),"人工标疑")
        self.assertIn("SECRET_manual",opinion(p))
        self.assertNotIn("sk-secret",(self.folder/"result.json").read_text(encoding="utf8"))
        p["feedback"]["note"]+=" 再核实"
        review_batch(self.r,self.folder,[0],"sk-secret",transport=fake)
        self.assertEqual(len(calls),2)

    def test_error_then_resume(self):
        calls = []
        def fake(key,body):
            calls.append(body)
            return service(GOOD) if len(calls)!=2 else service({})
        with self.assertRaises(ServiceError):
            review_batch(self.r,self.folder,[0,1,2],"key",transport=fake)
        partial = read_result(self.folder)
        self.assertTrue(priority(partial["pages"][1]))
        self.assertIn("ai_error",partial["pages"][1])
        self.assertNotIn("ai",partial["pages"][2])
        review_batch(partial,self.folder,[0,1,2],"key",transport=fake)
        self.assertEqual(len(calls),4)
        self.assertTrue(all(p.get("ai") and not p.get("ai_error") for p in partial["pages"]))

    def test_cancel_keeps_successful_pages(self):
        def fake(*_):
            return service(GOOD)
        with self.assertRaises(Cancelled):
            review_batch(self.r,self.folder,[0,1,2],"key",cancel=lambda:"ai" in self.r["pages"][0],transport=fake)
        self.assertIn("ai",read_result(self.folder)["pages"][0])
        self.assertNotIn("ai",self.r["pages"][1])

    def test_schema_failure_does_not_imply_acceptance(self):
        for r in (service(GOOD,"length"),{},service([]),{"choices":[]}):
            with self.assertRaises(ServiceError):
                decode(r)
        for obj in ({"checks":[]},{"checks":[{}]},{"checks":[dict(GOOD["checks"][0],status="已验收")]}):
            with self.assertRaises(ServiceError):
                validate(obj)
        p = self.r["pages"][0]
        p["ai"] = validate({"checks":[GOOD["checks"][1]]})
        self.assertEqual(state(p),"疑似漏改")
        self.assertTrue(priority(p))

    def test_feedback_screenshot_requires_editable_verification(self):
        source = self.root/"shot.png"
        Image.new("RGB",(200,100),"blue").save(source)
        def fake(*args):
            return service({"rows":[dict(code="001",note="原须修图，已确认不修改",top=110,bottom=310)]})
        text,refs,tokens = read_screenshot(source,"fake",fake)
        self.assertTrue(parse_plan(text)[1]["locked"])
        self.assertEqual(tokens,1400)
        self.r["references"]=refs
        p = self.r["pages"][0]
        ref = refs["001"][0]["image"]
        self.assertNotIn(ref,json.dumps(evidence(self.r,self.folder,p,False)))
        self.assertIn(ref,json.dumps(evidence(self.r,self.folder,p,True)))

    def test_xlsx_embedded_image_position(self):
        book = Workbook()
        sheet = book.active
        sheet.append(["卡号","问题描述","改后修图","其他"])
        sheet.append(["001","放大"])
        source = self.root/"small.png"
        Image.new("RGB",(42,80),"white").save(source)
        for anchor in ("C2","D2"):
            sheet.add_image(SheetImage(str(source)),anchor)
        name = self.root/"反馈表.xlsx"
        book.save(name)
        book.close()
        refs = sheet_references(name)
        self.assertEqual(len(refs["001"]),1)
        self.assertEqual(refs["001"][0]["label"],"改后修图")

    def test_pdf_original_protection_and_escaped_notes(self):
        with self.assertRaises(ValueError):
            export_pdf(self.r,self.folder,self.old)
        p = self.r["pages"][0]
        p["manual"]="<img src=x>"
        p["ai"]=validate(GOOD)
        for document in (render_html(self.r,self.folder),
                         export_report(self.r,self.folder,self.root/"review.html").read_text(encoding="utf8")):
            self.assertIn("蓝光减弱",document)
            self.assertIn("&lt;img src=x&gt;",document)
            self.assertNotIn("<img src=x>",document)

    @patch("pdfcheck.deepseek.http.client.HTTPSConnection")
    def test_fixed_host_no_redirects_or_raw_errors(self,connection):
        conn = connection.return_value
        response = conn.getresponse.return_value
        response.status=200
        response.read.return_value=json.dumps({"data":[{"id":MODEL}]}).encode()
        check_key("fake-test-key")
        self.assertEqual(connection.call_args[0][0],"api.deepseek.com")
        self.assertEqual(conn.request.call_args[0],("GET","/models"))
        for status in (301,401,402,429,500):
            response.status=status
            with self.assertRaises(ServiceError) as error:
                request("fake-test-key",{"body":"test"})
            self.assertNotIn("fake-test-key",str(error.exception))
        self.assertEqual(conn.request.call_count,6)


if __name__=="__main__":
    unittest.main()

