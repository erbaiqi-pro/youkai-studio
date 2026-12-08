import sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "src/modules"))
import os
os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
import tempfile
import io
import unittest
from pathlib import Path
from unittest.mock import patch
import openpyxl
from openpyxl.styles import Font, PatternFill
import pypdf
from pypdf.generic import NameObject, NumberObject
from PySide6.QtWidgets import QApplication, QMessageBox
from PySide6.QtCore import Qt
from remover.pdf_remover_core import ExcelParser, PdfProcessor
from remover.gui_app import MainWindow, WorkerThread

APP = QApplication.instance() or QApplication([])

class SequenceRegressionTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        self.pdf = self.root / '原始.pdf'
        writer = pypdf.PdfWriter()
        for n in range(1, 7):
            page = writer.add_blank_page(595, 842)
            page[NameObject('/TestPageNumber')] = NumberObject(n)
        with self.pdf.open('wb') as f:
            writer.write(f)

    def tearDown(self):
        self.temp.cleanup()

    def excel(self, rows, marked=()):
        path = self.root / '清单.xlsx'
        wb = openpyxl.Workbook()
        for row in rows:
            wb.active.append(row)
        for row in marked:
            wb.active.cell(row, 1).font = Font(strike=True)
        wb.save(path)
        wb.close()
        return path

    def analyze(self, path, mode='seq', offset=0):
        result, errors = [], []
        worker = WorkerThread('analyze', dict(excel_path=str(path), pdf_path=str(self.pdf), match_mode=mode, page_offset=offset))
        worker.done_signal.connect(result.append)
        worker.error_signal.connect(errors.append)
        worker.run()
        self.assertEqual(errors, [])
        self.assertEqual(len(result), 1)
        return result[0]

    def window(self, data):
        window = MainWindow()
        with patch.object(QMessageBox, 'information'):
            window.on_analyze_done(data)
        self.addCleanup(window.close)
        return window

    def test_unmarked_sequence_rows_are_available(self):
        path = self.excel([['序号', '卡号'], [2, 'A'], [4, 'B']])
        result = self.analyze(path)
        self.assertEqual([m['target_page_num'] for m in result['matches']], [2, 4])

    def test_blank_card_ids_keep_distinct_pages(self):
        path = self.excel([['序号'], [2], [4]], marked=(2, 3))
        window = self.window(self.analyze(path))
        self.assertEqual([window.table.item(r, 5).text() for r in range(2)], ['第 2 页', '第 4 页'])

    def test_duplicate_card_ids_keep_distinct_pages(self):
        path = self.excel([['序号', '卡号'], [2, 'SAME'], [4, 'SAME']], marked=(2, 3))
        window = self.window(self.analyze(path))
        self.assertEqual([window.table.item(r, 5).text() for r in range(2)], ['第 2 页', '第 4 页'])
        self.assertEqual(window.selected_pages(), {2, 4})

    def test_sequence_mode_needs_no_pdf_text_extraction(self):
        path = self.excel([['序号'], [2]], marked=(2,))
        with patch.object(PdfProcessor, 'scan_pages', side_effect=AssertionError('should not extract')):
            self.analyze(path)

    def test_unmarked_rows_require_explicit_selection(self):
        path = self.excel([['序号'], [2], [4]], marked=(3,))
        window = self.window(self.analyze(path))
        self.assertEqual(window.table.rowCount(), 2)
        self.assertEqual(window.table.item(0, 0).checkState(), Qt.Unchecked)
        self.assertEqual(window.table.item(1, 0).checkState(), Qt.Checked)
        window.table.item(0, 0).setCheckState(Qt.Checked)
        self.assertEqual(window.selected_pages(), {2, 4})

    def test_only_valid_targets_can_be_selected(self):
        path = self.excel([['序号'], [2], [99], [-1], ['3-5'], ['备注']])
        window = self.window(self.analyze(path))
        window.select_all_items()
        self.assertEqual(window.selected_pages(), {2})
        for row in range(1, 5):
            self.assertFalse(window.table.item(row, 0).flags() & Qt.ItemIsUserCheckable)

    def test_header_only_sequence_column_after_title(self):
        path = self.excel([['待删除名单'], ['序号'], [2], [4]])
        result = self.analyze(path)
        self.assertEqual([m['target_page_num'] for m in result['matches']], [2, 4])

    def test_numeric_sequence_file_without_header(self):
        path = self.excel([[2], [4]])
        result = self.analyze(path)
        self.assertEqual([m['target_page_num'] for m in result['matches']], [2, 4])

    def test_explicit_sequence_formats_and_offsets(self):
        path = self.excel([['页码'], ['002'], [4.0], ['第3页']])
        result = self.analyze(path, offset=1)
        self.assertEqual([m['target_page_num'] for m in result['matches']], [3, 5, 4])

    def test_style_mode_still_filters_marked_rows(self):
        path = self.excel([['序号', '卡号'], [2, 'A'], [4, 'B']], marked=(3,))
        result = self.analyze(path, 'auto')
        self.assertEqual([m['target_page_num'] for m in result['matches']], [4])

    def test_pink_fill_still_matches_and_selects(self):
        path = self.excel([['序号', '卡号'], [2, 'A'], [4, 'B']])
        wb = openpyxl.load_workbook(path)
        wb.active.cell(2, 1).fill = PatternFill(fill_type='solid', fgColor='FFC7CE')
        wb.save(path)
        wb.close()
        window = self.window(self.analyze(path, 'auto'))
        self.assertEqual(window.selected_pages(), {2})

    @unittest.skip('This suite verifies the integrated desktop modules; the Web demo is not shipped.')
    def test_web_api_sequence_mode_matches_all_rows_and_offset(self):
        from web_server import WebRequestHandler
        path = self.excel([['序号'], [2], [4]])
        boundary = 'RegressionBoundary42'
        parts = []
        for name, value, filename in [('mode', b'seq', None), ('page_offset', b'1', None),
                                      ('excel', path.read_bytes(), 'cards.xlsx'), ('pdf', self.pdf.read_bytes(), 'cards.pdf')]:
            disposition = 'Content-Disposition: form-data; name="{}"'.format(name)
            if filename:
                disposition += '; filename="{}"'.format(filename)
            parts.append(('--' + boundary + '\r\n' + disposition + '\r\n\r\n').encode() + value + b'\r\n')
        data = b''.join(parts) + ('--' + boundary + '--\r\n').encode()
        handler = WebRequestHandler.__new__(WebRequestHandler)
        handler.headers = {'content-type': 'multipart/form-data; boundary=' + boundary, 'content-length': str(len(data))}
        handler.rfile = io.BytesIO(data)
        responses = []
        handler.send_json = responses.append
        handler.handle_analyze()
        self.assertTrue(responses[0]['success'], responses[0])
        self.assertEqual([m['target_page_num'] for m in responses[0]['matches']], [3, 5])

    def test_invalid_deletion_pages_are_rejected(self):
        for pages in ({0}, {99}, {-1}, {'2'}, set()):
            with self.subTest(pages=pages), self.assertRaises(ValueError):
                PdfProcessor.execute_delete(str(self.pdf), str(self.root / 'bad.pdf'), pages)

    def test_pdf_change_clears_stale_matches(self):
        path = self.excel([['序号'], [2]], marked=(2,))
        window = self.window(self.analyze(path))
        window.edit_pdf.setText(str(self.root / 'different.pdf'))
        self.assertEqual(window.table.rowCount(), 0)
        self.assertFalse(window.btn_execute.isEnabled())

    def test_strict_content_mode_never_falls_back_to_sequence(self):
        result = PdfProcessor.match_pages_to_delete(str(self.pdf), [{'seq_num': 2, 'card_id': 'A'}], match_mode='content')
        self.assertIsNone(result[0]['target_page_num'])

    def test_delete_keeps_original_order_and_source(self):
        original = self.pdf.read_bytes()
        out = self.root / '结果.pdf'
        PdfProcessor.execute_delete(str(self.pdf), str(out), {2, 4})
        self.assertEqual([int(p['/TestPageNumber']) for p in pypdf.PdfReader(out).pages], [1, 3, 5, 6])
        self.assertEqual(self.pdf.read_bytes(), original)

    def test_original_pdf_cannot_be_output(self):
        original = self.pdf.read_bytes()
        with self.assertRaises(ValueError):
            PdfProcessor.execute_delete(str(self.pdf), str(self.pdf), {2})
        self.assertEqual(self.pdf.read_bytes(), original)

if __name__ == '__main__':
    unittest.main(verbosity=2)
