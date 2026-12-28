"""Exercise screenshot input without modifying the system clipboard or using the API."""
import io
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from test_pdf_core import Image
from pdfcheck.feedback import clipboard_screenshot, screenshot_image
from pdfcheck.deepseek import read_screenshot


class ClipboardImages(unittest.TestCase):
    def test_empty_or_ambiguous(self):
        for data in (None, [], ["a.pdf"], ["a.png","b.png"]):
            with self.subTest(data=data), patch("PIL.ImageGrab.grabclipboard",return_value=data):
                with self.assertRaises(ValueError):
                    clipboard_screenshot()

    def test_alpha_is_white_and_preview_is_independent(self):
        source=Image.new("RGBA",(90,30),(15,20,30,0))
        source.putpixel((8,10),(10,200,11,255))
        with patch("PIL.ImageGrab.grabclipboard",return_value=source):
            image=clipboard_screenshot()
        self.assertEqual(image.mode,"RGB")
        self.assertEqual(image.getpixel((8,10)),(10,200,11))
        self.assertEqual(image.getpixel((0,0)),(255,255,255))
        self.assertEqual(image.size,(90,30))

    def test_single_copied_file_is_loaded_before_confirmation(self):
        with tempfile.TemporaryDirectory() as scratch:
            path=Path(scratch)/"截图.png"
            Image.new("RGB",(130,80),"red").save(path)
            with patch("PIL.ImageGrab.grabclipboard",return_value=[str(path)]):
                snapshot=clipboard_screenshot()
            Image.new("RGB",(130,80),"green").save(path)
            self.assertEqual(snapshot.getpixel((0,0)),(255,0,0))
            self.assertNotEqual(screenshot_image(path).getpixel((0,0)),(255,0,0))

    @unittest.skipUnless(hasattr(Image.core,"grabclipboard_win32"),"Windows clipboard")
    def test_windows_bitmap_and_png_bytes(self):
        for fmt in ("png","DIB"):
            raw=io.BytesIO()
            Image.new("RGB",(60,42),"yellow").save(raw,format=fmt.upper())
            with patch.object(Image.core,"grabclipboard_win32",return_value=(fmt,raw.getvalue())):
                result=clipboard_screenshot()
            self.assertEqual(result.size,(60,42))
            self.assertEqual(result.getpixel((10,10)),(255,255,0))

    def test_same_payload_and_row_crops_as_file(self):
        payloads=[]
        def mock_request(key,body):
            payloads.append(body)
            rows={"rows":[{"code":"73SYTSS012","note":"调白","top":30,"bottom":420}]}
            return {"choices":[{"finish_reason":"stop","message":{"content":json.dumps(rows)}}]}
        with tempfile.TemporaryDirectory() as scratch:
            path=Path(scratch)/"样例.png"
            sample=Image.new("RGB",(220,160),"blue")
            sample.save(path)
            with patch("PIL.ImageGrab.grabclipboard",return_value=sample):
                result=read_screenshot(clipboard_screenshot(),"test",mock_request)
            self.assertEqual(result,read_screenshot(path,"test",mock_request))
            self.assertEqual(payloads[0],payloads[1])
            self.assertEqual(result[0],"73SYTSS012\t调白")
            self.assertIn("73SYTSS012",result[1])

