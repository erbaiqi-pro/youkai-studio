"""Report-first flow, without a browser or network access."""
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
from test_pdf_core import make_pdf
from pdfcheck.core import Cancelled
from pdfcheck import auto_report


class AutoReports(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.folder=Path(tmp.name)
        self.result={"pages":[{"manual":"initial"}],"options":{"proof":True}}
        self.render=patch.object(auto_report,"export_pdf",side_effect=self.render_pdf)
        self.renderer=self.render.start()
        self.addCleanup(self.render.stop)

    @staticmethod
    def render_pdf(r,directory,target,progress,cancel):
        make_pdf(target)
        return target

    def generate(self):
        return auto_report.build(self.result,self.folder,None,lambda:False)

    def test_reuse_and_update(self):
        report=self.generate()
        self.assertEqual(self.generate(),report)
        self.assertEqual(self.renderer.call_count,1)
        self.result["pages"][0]["manual"]="new"
        self.assertIsNone(auto_report.existing(self.result,self.folder))
        changed=self.generate()
        self.assertNotEqual(report,changed)
        self.assertTrue(report.is_file())
        self.assertEqual(self.renderer.call_count,2)
        self.result["pages"][0]["ai"]={"status":"待确认"}
        self.assertNotEqual(changed,self.generate())

    def test_manually_changed_and_non_generated_reports_survive(self):
        manual=self.folder/"核对报告.pdf"
        manual.write_bytes(b"manual")
        new=self.generate()
        self.assertNotEqual(new,manual)
        self.assertEqual(manual.read_bytes(),b"manual")
        new.write_bytes(b"manual update")
        self.assertNotEqual(self.generate(),new)
        self.assertEqual(new.read_bytes(),b"manual update")

    def test_cancel_does_not_export(self):
        with self.assertRaises(Cancelled):
            auto_report.build(self.result,self.folder,None,lambda:True)
        self.renderer.assert_not_called()

    def test_missing_report_or_broken_index(self):
        report=self.generate()
        report.unlink()
        self.assertIsNone(auto_report.existing(self.result,self.folder))
        self.generate()
        (self.folder/"report-index.json").write_text("invalid")
        self.assertIsNone(auto_report.existing(self.result,self.folder))
        self.assertNotEqual(self.generate(),report)

    def test_failure_preserves_results(self):
        saved = self.folder/"result.json"
        saved.write_bytes(b"original")
        self.renderer.side_effect=OSError("printing failed")
        with self.assertRaises(OSError):
            self.generate()
        self.assertEqual(saved.read_bytes(),b"original")
        self.assertFalse((self.folder/"report-index.json").exists())

