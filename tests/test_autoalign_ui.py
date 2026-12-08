"""Exercise real Tk controls and worker state transitions without touching PS."""
import json
from pathlib import Path
import sys
import tempfile
import tkinter as tk
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "src/modules"))
from autoalign.launcher_ui import Launcher


class FakeWorker:
    code = None

    def poll(self):
        return self.code


class LauncherTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.path = Path(self.temp.name)
        self.root = tk.Tk()
        self.root.withdraw()
        self.ui = Launcher(self.root, self.path, self.path / "data", "test", lambda *args: ["test.exe"] + list(args))
        self.root.after_cancel(self.ui.poll_id)
        self.root.update_idletasks()

    def tearDown(self):
        self.root.update_idletasks()
        self.ui.close()
        self.temp.cleanup()

    def choose_materials(self):
        materials = self.path / "素材 有空格"
        materials.mkdir()
        (materials / "测试选手.png").write_bytes(b"fixture")
        self.ui.folder.set(str(materials))
        self.ui.refresh_folder()
        return materials

    def start_worker(self, kind):
        worker = FakeWorker()
        with patch("autoalign.launcher_ui.subprocess.Popen", return_value=worker) as launch:
            self.ui.start(kind)
            self.assertEqual(launch.call_count, 1)
            self.ui.start(kind)
            self.assertEqual(launch.call_count, 1, "Concurrent clicks must not launch another process")
        return worker

    def complete(self, kind, worker, code, result):
        job = self.ui.jobs[kind]
        job[2].write_text(json.dumps(result), encoding="utf-8")
        worker.code = code
        self.ui.poll()

    def test_empty_ready_and_review(self):
        self.assertTrue(self.ui.scan_button.instate(["disabled"]))
        self.assertEqual(self.ui.status_title.get(), "等待素材")
        materials = self.choose_materials()
        self.assertFalse(self.ui.scan_button.instate(["disabled"]))
        self.assertEqual(self.ui.material_count.get(), "1 张素材")
        self.assertTrue(self.ui.review_button.instate(["disabled"]))
        (materials / "face_anchor_review").mkdir()
        (materials / "face_anchor_review/校对锚点.html").write_text("fixture")
        self.ui.refresh_folder()
        self.assertFalse(self.ui.review_button.instate(["disabled"]))

    def test_scan_freezes_controls_and_recovers_on_success(self):
        self.choose_materials()
        worker = self.start_worker("scan")
        for control in (self.ui.entry, self.ui.browse_button, self.ui.scan_button, self.ui.review_button, self.ui.ps_button):
            self.assertTrue(control.instate(["disabled"]))
        self.ui.close()
        self.assertTrue(self.root.winfo_exists(), "An active worker must not be orphaned")
        self.complete("scan", worker, 0, {"ok": True})
        self.assertEqual(self.ui.status_title.get(), "扫描完成")
        self.assertFalse(self.ui.entry.instate(["disabled"]))
        self.assertFalse(self.ui.ps_button.instate(["disabled"]))
        self.assertFalse(self.ui.jobs)

    def test_failure_shows_reason_and_allows_retry(self):
        self.choose_materials()
        worker = self.start_worker("scan")
        self.complete("scan", worker, 1, {"ok": False, "error": "素材读取失败"})
        self.assertEqual(self.ui.status_detail.get(), "素材读取失败")
        self.assertTrue(self.ui.details_open)
        self.assertFalse(self.ui.scan_button.instate(["disabled"]))

    def test_partial_scan_is_reviewable(self):
        self.choose_materials()
        worker = self.start_worker("scan")
        self.complete("scan", worker, 2, {"ok": False})
        self.assertEqual(self.ui.status_title.get(), "部分素材需要校对")
        self.assertFalse(self.ui.details_open)

    def test_photoshop_works_without_scan_folder(self):
        worker = self.start_worker("photoshop")
        self.complete("photoshop", worker, 1, {"error": "请先打开底模 PSD"})
        self.assertEqual(self.ui.status_detail.get(), "请先打开底模 PSD")
        self.assertFalse(self.ui.ps_button.instate(["disabled"]))

    def test_minimum_window_and_long_path_fit(self):
        self.root.deiconify()
        self.ui.folder.set("E:/" + "很长的中文目录/" * 30)
        self.ui.refresh_folder()
        self.ui.toggle_details()
        for width, height in ((640, 640), (780, 700), (1100, 800)):
            self.root.geometry("%sx%s" % (width, height))
            self.root.update()
            for control in (self.ui.scan_button, self.ui.review_button, self.ui.ps_button, self.ui.entry, self.ui.details_button):
                x = control.winfo_rootx() - self.root.winfo_rootx()
                y = control.winfo_rooty() - self.root.winfo_rooty()
                self.assertGreaterEqual(x, 0)
                self.assertGreaterEqual(y, 0)
                self.assertLessEqual(x + control.winfo_width(), self.root.winfo_width())
                self.assertLessEqual(y + control.winfo_height(), self.root.winfo_height())


if __name__ == "__main__":
    unittest.main()
