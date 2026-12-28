"""Keep content changes visible when neighbouring artwork shifts in many proofs."""
import unittest
from test_pdf_core import Image
import cv2
import numpy as np
from pdfcheck.evidence import stroke_shift, classify_sampling, measure_brightness
from pdfcheck.proofs import summarize_proofs, parse_plan
from pdfcheck.feedback import ruled_rows
from pdfcheck.deepseek import read_screenshot
from test_pdf_review import service


def artwork():
    a=np.full((72,160,3),(50,72,103),np.uint8)
    cv2.putText(a,"R17",(15,47),cv2.FONT_HERSHEY_DUPLEX,1.2,(255,255,255),2)
    return a


class ShiftTests(unittest.TestCase):
    def test_shift_cannot_hide_missing_or_new_ink(self):
        a=artwork()
        b=np.roll(a,-2,axis=0)
        self.assertEqual(stroke_shift(a,b)["dy"],-2)
        self.assertIsNone(stroke_shift(a,np.roll(a,-4,axis=0)))
        for col in ((0,0,0),(255,255,255),(255,0,0),(20,155,10)):
            v=b.copy()
            v[22:27,125:130]=col
            self.assertIsNone(stroke_shift(a,v))
            self.assertIsNone(stroke_shift(v,a))
        v=b.copy()
        v[:,60:83]=a[0,0]
        self.assertIsNone(stroke_shift(a,v))

    def test_unrelated_isolated_and_locked_not_grouped(self):
        pages=[]
        for i in range(1,9):
            a=artwork()
            b=np.roll(a,2 if i==4 else -2,axis=0)
            if i==5:
                b[25:32,115:125]=255
            if i==6:
                a,b=[np.pad(v,((110,0),(0,0),(0,0))) for v in (a,b)]
            y=110 if i==6 else 0
            p=dict(old_page=i,new_page=i,width=1600,height=1000,
                   source_sizes=[[1600,1000] if i==8 else [3200,2000],[1600,1000]],
                   changes=[dict(kind="画面",title="局部变化",pixels=168,bbox=[0,y,160,y+72])])
            classify_sampling(p,a,b)
            pages.append(p)
        r=dict(pages=pages,document_changes=[],limitations="")
        summarize_proofs(r,parse_plan("7 已确认不修改"))
        self.assertEqual(len(r["common"]),1)
        self.assertEqual(r["common"][0]["pages"],[1,2,3])
        self.assertEqual([p["status"] for p in pages],["仅共性"]*3+["表外变化"]*3+["锁定页变化","表外变化"])
        self.assertTrue(all(len(p["changes"])==1 and "_stroke" not in p["changes"][0] for p in pages))

    def test_brightness_checks_direction_not_only_change(self):
        for delta,expected in ((8,"有变化待核"),(-8,"调色待核")):
            a=np.full((300,320,3),(212,179,155),np.uint8)
            b=a.copy()
            b[:90,:80]=a[:90,:80].astype(int)+delta
            p=dict(old_page=1,new_page=1,changes=[dict(kind="画面",bbox=[0,0,80,90],title="局部变化")])
            plan=parse_plan("1 调整肤色稍白一些")
            measure_brightness(p,Image.fromarray(a),Image.fromarray(b),plan[1])
            self.assertEqual(p["tone"]["median"],delta)
            summarize_proofs(dict(pages=[p],document_changes=[],limitations=""),plan)
            self.assertEqual(p["status"],expected)

    def test_reduced_resolution_is_not_proof_of_retouched_pores(self):
        page=dict(old_page=1,new_page=1,source_sizes=[[3200,2000],[1600,1000]],
                  changes=[dict(kind="画面",bbox=[0,0,80,90],title="局部变化")])
        summarize_proofs(dict(pages=[page],document_changes=[],limitations=""),parse_plan("1 脸部毛孔磨皮"))
        self.assertEqual(page["status"],"细节待核")


class TableTests(unittest.TestCase):
    def test_uneven_rows_overrule_model_estimates(self):
        a=np.full((145,520,3),255,np.uint8)
        a[:,[40,160,400]]=0
        a[[0,48,72,144],40:]=0
        im=Image.fromarray(a)
        self.assertEqual(ruled_rows(im,3),[(0,48),(48,72),(72,144)])
        def transport(*args):
            return service({"rows":[{"code":str(i+1),"note":"换图","top":i*330,"bottom":(i+1)*330}
                                    for i in range(3)]})
        text,refs,_=read_screenshot(im,"test",transport)
        self.assertIn("按表格线",refs["2"][0]["label"])
        self.assertEqual(len(text.splitlines()),3)
        self.assertEqual(ruled_rows(im,5),[])
        self.assertIsNone(ruled_rows(Image.new("RGB",(500,100),"white"),3))

    def test_mismatched_grid_keeps_text_without_wrong_pictures(self):
        a=np.full((175,520,3),255,np.uint8)
        a[:,[40,160,400]]=0
        a[[0,47,71,115,174],40:]=0
        def transport(*args):
            return service({"rows":[{"code":str(i+1),"note":"调色","top":i*490,"bottom":(i+1)*490}
                                    for i in range(2)]})
        text,refs,_=read_screenshot(Image.fromarray(a),"test",transport)
        self.assertEqual(text,"1\t调色\n2\t调色")
        self.assertEqual(refs,{})

