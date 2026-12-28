"""Synthetic tests for feedback matching, sampling and geometry."""
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

from test_pdf_core import make_pdf, Options, compare_pdfs, save_result
import numpy as np
from pdfcheck.card_ids import check_family, validate_codes
from pdfcheck.evidence import consolidate_boxes, classify_sampling
from pdfcheck.proofs import parse_plan, summarize_proofs
from pdfcheck.review import evidence_area, find_comparison, priority


def pair(no,delta=.12):
    return dict(old_page=no,new_page=no,dpi=300,
                changes=[dict(kind="印前", title="纸张框 MediaBox",
                              before=[0,0,600,380],after=[0,0,600,380+delta])])


class Families(unittest.TestCase):
    def setUp(self):
        self.plan=parse_plan("73SYTS002 换图\n73SYTS005 转正")

    def test_multiple_distinct_hits_required(self):
        words={("新版",2): ["73SYTSS002"]*2,("旧版",5): ["73SYTSS005"]}
        self.assertIn("未能",validate_codes(self.plan,words))
        words["新版",5]=["73SYTSS005"]
        with self.assertRaisesRegex(ValueError,"73SYTSS"):
            validate_codes(self.plan,words)
        self.assertIsNone(validate_codes(parse_plan("2 转正\n5 换图"),words))

    def test_matching_number_and_prefix(self):
        words={("新版",2): ["73SYTS002"],("新版",5): ["73SYTS005"]}
        self.assertIn("73SYTS",validate_codes(self.plan,words))
        words["新版",2]=["73SYTS006"]
        self.assertIn("未能",validate_codes(self.plan,words))

    def test_original_numbers_after_insert(self):
        old=[{"text":"73SYTS%03d"%i} for i in range(1,6)]
        new=[{"text":"cover"}]+old
        scan=check_family(self.plan,[(1,2),(4,5)],[old,new],lambda *args:self.fail())
        self.assertIn("新版 73SYTS",scan)

    def test_synthetic_text_cross_family_before_comparison(self):
        with tempfile.TemporaryDirectory() as name:
            d=Path(name)
            for pdf in ["a.pdf","b.pdf"]:
                make_pdf(d/pdf,[{"text":"73SYTSS%03d"%n} for n in range(1,6)])
            with patch("pdfcheck.card_ids.read_sample",return_value=""):
                with self.assertRaisesRegex(ValueError,"73SYTSS"):
                    compare_pdfs(d/"a.pdf",d/"b.pdf",d/"res",Options(proof=True,feedback="73SYTS002 换图\n73SYTS005 转正"))
            self.assertFalse((d/"res/result.json").exists())


class ProofEvidence(unittest.TestCase):
    def test_only_matching_small_all_page_box_changes_consolidated(self):
        for ds,expected in [([.12]*3,1),([.12,.12,.13],0),([.25]*3,0),([.1],0)]:
            r=dict(pages=[pair(i+1,d) for i,d in enumerate(ds)],document_changes=[])
            consolidate_boxes(r)
            self.assertEqual(len(r["document_changes"]),expected)
            self.assertEqual(len(r["pages"][0]["changes"]),1-expected)

    def test_sampling_not_destructive(self):
        a=np.full((50,60,3),255,np.uint8)
        a[5:42,15:19]=a[15:19,8:50]=a[26:32,12:35]=(222,2,4)
        b=a.copy()
        b[a[:,:,1]<10]=(218,13,14)
        def check(im,ratio=2):
            p=dict(source_sizes=[[ratio*60,ratio*50],[60,50]],
                   changes=[dict(kind="画面",pixels=120,bbox=[0,0,60,50])])
            classify_sampling(p,a,im)
            self.assertEqual(len(p["changes"])+len(p.get("sampling",[])),1)
            return bool(p.get("sampling"))
        self.assertTrue(check(b))
        self.assertFalse(check(b,1))
        blue=b.copy()
        blue[26:32,17:21]=(0,0,230)
        self.assertFalse(check(blue))
        b[40:44,37:40]=0
        self.assertFalse(check(b))

    def test_mixed_request_preserves_both_checks(self):
        p=pair(1)
        p["changes"]=[dict(kind="画面",title="微调")]
        p["orientation"]={"degrees":.07}
        r=dict(pages=[p],document_changes=[],limitations="")
        summarize_proofs(r,parse_plan("1 调白，转正并放大"))
        self.assertTrue(priority(dict(p,changes=[dict(c,review="pending") for c in p["changes"]])))
        self.assertIn("转正",p["changes"][0]["title"])
        self.assertIn("放大",p["changes"][0]["title"])

    def test_closeup_does_not_hide_equal_panels(self):
        p=dict(width=1300,height=700,changes=[dict(kind="画面",bbox=[x,50,x+200,500],pixels=500) for x in (50,740)])
        self.assertLess(evidence_area(p)[0],50)
        p["changes"][1]["pixels"]=4000
        self.assertGreater(evidence_area(p)[0],500)
        self.assertEqual(len(p["changes"]),2)

    def test_cache_ignores_legacy_rules(self):
        with tempfile.TemporaryDirectory() as name:
            d=Path(name)
            make_pdf(d/"a.pdf")
            make_pdf(d/"b.pdf",[{"text":"change"}])
            args=d/"a.pdf",d/"b.pdf"
            opt=Options(proof=True,dpi=96)
            r=compare_pdfs(*args,d/"res",opt)
            def find():
                return find_comparison(d,*args,opt,{},lambda:False)
            self.assertTrue(find())
            r.pop("proof_revision")
            save_result(r,d/"res")
            self.assertIsNone(find())

