"""Host the existing Qt PDF remover as the fourth embedded workspace."""
import argparse
import ctypes
from ctypes import wintypes
import json
import os
from pathlib import Path
import sys
import traceback

sys.path.insert(0, str(Path(__file__).resolve().parent / 'modules'))


def run(args):
    from PySide6.QtWidgets import QApplication
    from PySide6.QtCore import Qt, QTimer
    from PySide6.QtGui import QFont, QFontDatabase, QShortcut, QKeySequence
    from remover.gui_app import MainWindow
    app = QApplication([])
    QFontDatabase.addApplicationFont(str(Path(os.environ.get('WINDIR', r'C:\Windows')) / 'Fonts/msyh.ttc'))
    app.setFont(QFont('Microsoft YaHei', 9))
    window = MainWindow()
    window.setWindowFlags(Qt.FramelessWindowHint)
    user = ctypes.windll.user32
    user.SetParent.argtypes = [wintypes.HWND, wintypes.HWND]
    user.SetParent.restype = wintypes.HWND
    user.IsWindow.argtypes = [wintypes.HWND]
    user.GetClientRect.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.RECT)]
    user.MoveWindow.argtypes = [wintypes.HWND, ctypes.c_int, ctypes.c_int, ctypes.c_int, ctypes.c_int, wintypes.BOOL]
    user.SetWindowLongW.argtypes = [wintypes.HWND, ctypes.c_int, ctypes.c_long]
    user.GetAncestor.argtypes = [wintypes.HWND, ctypes.c_uint]
    user.GetAncestor.restype = wintypes.HWND
    user.PostMessageW.argtypes = [wintypes.HWND, ctypes.c_uint, wintypes.WPARAM, wintypes.LPARAM]
    home = QShortcut(QKeySequence('Ctrl+Home'), window)
    home.activated.connect(lambda: user.PostMessageW(user.GetAncestor(args.parent, 2), 0x8036, 0, 0))
    hwnd = int(window.winId())
    user.SetParent(hwnd, args.parent)
    user.SetWindowLongW(hwnd, -16, 0x50000000 | 0x02000000 | 0x04000000)
    user.SetWindowLongW(hwnd, -20, 0)
    window.show()
    state_path = Path(args.session)
    previous_size = None

    def monitor():
        nonlocal previous_size
        if not user.IsWindow(args.parent):
            if not window._busy:
                window.close()
                app.quit()
                return
        else:
            rect = wintypes.RECT()
            user.GetClientRect(args.parent, ctypes.byref(rect))
            size = max(1, rect.right), max(1, rect.bottom)
            if size != previous_size:
                user.MoveWindow(hwnd, 0, 0, size[0], size[1], True)
                previous_size = size
        status = '正在处理，请稍候…' if window._busy else window.lbl_table_summary.text()
        temp = state_path.with_suffix('.tmp')
        temp.write_text(json.dumps(dict(hwnd=hwnd, busy=window._busy, status=status, pid=os.getpid()), ensure_ascii=False), encoding='utf-8')
        os.replace(str(temp), str(state_path))
    timer = QTimer()
    timer.timeout.connect(monitor)
    timer.start(250)
    monitor()
    app.exec()
    state_path.write_text('{"closed":true}', encoding='utf-8')


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--module')
    parser.add_argument('--parent', type=int, required=True)
    parser.add_argument('--data', required=True)
    parser.add_argument('--session', required=True)
    parser.add_argument('--engine')
    args = parser.parse_args()
    try:
        run(args)
    except Exception:
        error = traceback.format_exc()
        Path(args.session).write_text(json.dumps(dict(error=error)), encoding='utf-8')
        Path(args.data, 'remover-error.log').write_text(error, encoding='utf-8')
        raise
