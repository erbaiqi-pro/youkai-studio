from __future__ import annotations

import json
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "dev_dependencies/pdfium-python"))
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "src/modules"))

from PIL import Image
from pypdf import PdfWriter
from pypdf.generic import (ArrayObject, BooleanObject, DecodedStreamObject, DictionaryObject,
                           FloatObject, NameObject, NumberObject, TextStringObject)

from pdfcheck.core import (Cancelled, Options, all_changes, compare_pdfs,
                           difference_regions, save_result, summary)
from pdfcheck.report import export_report


def make_pdf(path, pages=None, metadata="", output_intent=None):
    writer = PdfWriter()
    for config in pages or [{}]:
        width, height = config.get("size", (288, 216))
        page = writer.add_blank_page(width, height)
        font = DictionaryObject({NameObject("/Type"): NameObject("/Font"), NameObject("/Subtype"): NameObject("/Type1"),
                                 NameObject("/BaseFont"): NameObject("/Helvetica")})
        resources = DictionaryObject({NameObject("/Font"): DictionaryObject({NameObject("/F1"): writer._add_object(font)})})
        if "spot" in config:
            transform = DictionaryObject({NameObject("/FunctionType"): NumberObject(2),
                                         NameObject("/Domain"): ArrayObject([NumberObject(0), NumberObject(1)]),
                                         NameObject("/C0"): ArrayObject([NumberObject(0)]*4),
                                         NameObject("/C1"): ArrayObject([NumberObject(0), NumberObject(1), NumberObject(0), NumberObject(0)]),
                                         NameObject("/N"): NumberObject(1)})
            resources[NameObject("/ColorSpace")] = DictionaryObject({NameObject("/CS1"): ArrayObject([
                NameObject("/Separation"), NameObject("/" + config["spot"]), NameObject("/DeviceCMYK"), transform])})
        if "overprint" in config:
            resources[NameObject("/ExtGState")] = DictionaryObject({NameObject("/GS1"): DictionaryObject({
                NameObject("/OP"): BooleanObject(config["overprint"]), NameObject("/op"): BooleanObject(config["overprint"])})})
        page[NameObject("/Resources")] = resources
        if "trim" in config:
            page[NameObject("/TrimBox")] = ArrayObject([FloatObject(x) for x in config["trim"]])
        if "crop" in config:
            page[NameObject("/CropBox")] = ArrayObject([FloatObject(x) for x in config["crop"]])
        if "bleed" in config:
            page[NameObject("/BleedBox")] = ArrayObject([FloatObject(x) for x in config["bleed"]])
        if "rotate" in config:
            page[NameObject("/Rotate")] = NumberObject(config["rotate"])
        text = config.get("text", "PROOF 100").replace("\\", "\\\\").replace("(", "\\(").replace(")", "\\)")
        rgb = config.get("rgb", "0.1 0.4 0.6")
        x = config.get("x", 30)
        content = "q %s rg %s 40 80 60 re f Q\nBT /F1 15 Tf %s 130 Td %s Tr (%s) Tj ET" % (rgb, x, x, 3 if config.get("hidden") else 0, text)
        stream = DecodedStreamObject(); stream.set_data(content.encode("ascii"))
        page[NameObject("/Contents")] = writer._add_object(stream)
    if metadata:
        writer.add_metadata({"/Title": metadata})
    if output_intent:
        writer._root_object[NameObject("/OutputIntents")] = ArrayObject([DictionaryObject({
            NameObject("/Type"): NameObject("/OutputIntent"), NameObject("/S"): NameObject("/GTS_PDFX"),
            NameObject("/OutputConditionIdentifier"): TextStringObject(output_intent)})])
    with open(path, "wb") as stream:
        writer.write(stream)


class EngineTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.root = Path(self.tmp.name)
        self.a, self.b = self.root / "旧版.pdf", self.root / "新版.pdf"
        self.counter = 0

    def tearDown(self):
        self.tmp.cleanup()

    def run_diff(self, aa=None, bb=None, options=None):
        make_pdf(self.a, aa); make_pdf(self.b, bb)
        self.counter += 1
        self.out = self.root / ("result-%s" % self.counter)
        return compare_pdfs(self.a, self.b, self.out, options or Options(dpi=100))

    def test_identical_and_source_untouched(self):
        result = self.run_diff()
        self.assertTrue(result["complete"])
        self.assertEqual(summary(result)["changes"], 0)
        self.assertEqual(result["old"]["sha256"], result["new"]["sha256"])

    def test_one_digit_and_text(self):
        result = self.run_diff([{"text": "PROOF 100"}], [{"text": "PROOF 101"}])
        self.assertTrue(any(c["kind"] == "画面" for c in all_changes(result)))
        tc = [c for c in all_changes(result) if c["kind"] == "文字"]
        self.assertTrue(any("0" in c["before"] and "1" in c["after"] for c in tc))

    def test_hidden_text_still_flagged(self):
        result = self.run_diff([{"text": "ORIGINAL", "hidden": True}], [{"text": "ALTERED", "hidden": True}])
        self.assertTrue(any(c["kind"] == "文字" for c in all_changes(result)))

    def test_equal_gray_color_detected(self):
        a, b = Image.new("RGB", (40, 30), (255, 0, 0)), Image.new("RGB", (40, 30), (0, 130, 0))
        _, _, _, boxes, pixels = difference_regions(a, b, 4, 2)
        self.assertEqual(pixels, 1200)
        self.assertEqual(len(boxes), 1)

    def test_single_pixel_and_tolerance(self):
        a = Image.new("RGB", (20, 20), "white"); b = a.copy(); b.putpixel((8, 9), (254, 255, 255))
        self.assertEqual(difference_regions(a, b, 0, 1)[4], 1)
        self.assertEqual(len(difference_regions(a, b, 0, 1)[3]), 1)
        self.assertEqual(difference_regions(a, b, 4, 2)[4], 0)

    def test_rgb_change(self):
        result = self.run_diff([{"rgb": "1 0 0"}], [{"rgb": "0 0.51 0"}])
        self.assertGreater(result["pages"][0]["changed_pixels"], 100)

    def test_movement_not_auto_aligned(self):
        result = self.run_diff([{"x": 30}], [{"x": 31}])
        self.assertTrue(any(c["kind"] == "画面" for c in all_changes(result)))

    def test_size_not_rescaled(self):
        result = self.run_diff([{}], [{"size": (300, 216)}])
        self.assertTrue(any(c["title"] == "纸张框 MediaBox" for c in all_changes(result)))
        self.assertEqual(result["pages"][0]["width"], 417)

    def test_trim_bleed_spot_and_overprint(self):
        result = self.run_diff([{"spot": "PANTONE_100", "overprint": False}],
                               [{"spot": "PANTONE_101", "overprint": True, "trim": (5,5,280,210), "bleed": (2,2,286,214)}])
        titles = {c["title"] for c in all_changes(result)}
        for expected in ("裁切框 TrimBox", "出血框 BleedBox", "色彩空间 / 专色 / ICC 资源", "叠印 / 透明度资源"):
            self.assertIn(expected, titles)

    def test_artwork_outside_crop_is_compared(self):
        result = self.run_diff([{"crop": (120,120,280,210), "rgb": "1 0 0"}],
                               [{"crop": (120,120,280,210), "rgb": "0 0 1"}])
        self.assertGreater(result["pages"][0]["changed_pixels"], 100)
        self.assertEqual(result["pages"][0]["width"], 400)

    def test_insert_auto_and_delete_index(self):
        result = self.run_diff([{"text": "PAGE A"}, {"text": "PAGE B"}],
                               [{"text": "PAGE A"}, {"text": "INSERT NEW"}, {"text": "PAGE B"}],
                               Options(dpi=72, pairing="auto"))
        self.assertEqual([(p["old_page"], p["new_page"]) for p in result["pages"]], [(1,1), (None,2), (2,3)])
        self.assertIn("新增页面", {c["title"] for c in all_changes(result)})
        result = self.run_diff([{}, {"text": "DELETE"}], [{}])
        self.assertIn("删除页面", {c["title"] for c in all_changes(result)})

    def test_metadata_only_ignored(self):
        make_pdf(self.a, metadata="before"); make_pdf(self.b, metadata="after")
        result = compare_pdfs(self.a, self.b, self.root/"meta", Options(dpi=72))
        self.assertEqual(summary(result)["changes"], 0)

    def test_output_intent(self):
        make_pdf(self.a, output_intent="FOGRA39"); make_pdf(self.b, output_intent="FOGRA51")
        result = compare_pdfs(self.a, self.b, self.root/"icc", Options(dpi=72))
        self.assertEqual(result["document_changes"][0]["title"], "输出意图 / ICC")

    def test_cancel_and_corrupt_no_complete_result(self):
        make_pdf(self.a); make_pdf(self.b)
        out = self.root/"cancel"
        with self.assertRaises(Cancelled):
            compare_pdfs(self.a, self.b, out, cancelled=lambda: True)
        self.assertFalse((out/"result.json").exists())
        self.b.write_bytes(b"invalid pdf")
        with self.assertRaises(ValueError):
            compare_pdfs(self.a, self.b, self.root/"bad")

    def test_encrypted_rejected(self):
        make_pdf(self.a)
        w = PdfWriter(); w.add_blank_page(100,100); w.encrypt("secret")
        with open(self.b, "wb") as f:
            w.write(f)
        with self.assertRaisesRegex(ValueError, "加密"):
            compare_pdfs(self.a, self.b, self.root/"encrypted")

    def test_effective_dpi_warning(self):
        result = self.run_diff(options=Options(dpi=600, max_pixels=200000))
        self.assertLess(result["pages"][0]["dpi"], 600)
        self.assertTrue(result["warnings"])

    def test_report_and_saved_review(self):
        result = self.run_diff([{}], [{"text": "<script>ALERT</script>"}])
        first = next(all_changes(result)); first["review"] = "expected"
        save_result(result, self.out)
        self.assertEqual(json.loads((self.out/"result.json").read_text(encoding="utf-8"))["pages"][0]["changes"][0]["review"], "expected")
        target = export_report(result, self.out, self.root/"报告.html")
        text = target.read_text(encoding="utf-8")
        self.assertIn("data:image/png;base64,", text)
        self.assertIn("&lt;", text)
        self.assertTrue(target.with_suffix(".json").exists())


if __name__ == "__main__":
    unittest.main(verbosity=2)
