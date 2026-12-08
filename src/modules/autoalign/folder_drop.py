"""Accept an Explorer folder drop on the native windows of the Tk workspace."""
from collections import deque
import ctypes
from ctypes import wintypes
import tkinter as tk


WM_DROPFILES = 0x0233
WM_NCDESTROY = 0x0082
SUBCLASS_PROC = ctypes.WINFUNCTYPE(ctypes.c_ssize_t, wintypes.HWND, wintypes.UINT,
                                  wintypes.WPARAM, wintypes.LPARAM, ctypes.c_size_t, ctypes.c_size_t)

controls = ctypes.WinDLL("comctl32")
controls.SetWindowSubclass.argtypes = [wintypes.HWND, SUBCLASS_PROC, ctypes.c_size_t, ctypes.c_size_t]
controls.SetWindowSubclass.restype = wintypes.BOOL
controls.RemoveWindowSubclass.argtypes = [wintypes.HWND, SUBCLASS_PROC, ctypes.c_size_t]
controls.RemoveWindowSubclass.restype = wintypes.BOOL
controls.DefSubclassProc.argtypes = [wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM]
controls.DefSubclassProc.restype = ctypes.c_ssize_t

shell = ctypes.WinDLL("shell32")
shell.DragAcceptFiles.argtypes = [wintypes.HWND, wintypes.BOOL]
shell.DragAcceptFiles.restype = None
shell.DragQueryFileW.argtypes = [wintypes.HANDLE, wintypes.UINT, wintypes.LPWSTR, wintypes.UINT]
shell.DragQueryFileW.restype = wintypes.UINT
shell.DragFinish.argtypes = [wintypes.HANDLE]
shell.DragFinish.restype = None

windows = ctypes.WinDLL("user32")
windows.GetParent.argtypes = [wintypes.HWND]
windows.GetParent.restype = wintypes.HWND
windows.GetWindowThreadProcessId.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.DWORD)]
windows.GetWindowThreadProcessId.restype = wintypes.DWORD


class FolderDrop:
    def __init__(self, root):
        self._pending = deque()
        # Keep the callback alive until the last registered Tk window is destroyed.
        self._callback = SUBCLASS_PROC(self._window_proc)
        root_window = root.winfo_id()
        wrapper = windows.GetParent(root_window)
        if wrapper and windows.GetWindowThreadProcessId(wrapper, None) == windows.GetWindowThreadProcessId(root_window, None):
            self._register(wrapper)
        pending = [root]
        while pending:
            widget = pending.pop()
            if isinstance(widget, tk.Menu):
                continue
            self._register(widget.winfo_id())
            pending.extend(widget.winfo_children())

    def _register(self, hwnd):
        if controls.SetWindowSubclass(hwnd, self._callback, 1, 0):
            shell.DragAcceptFiles(hwnd, True)

    def dispatch_pending(self, on_drop):
        while self._pending:
            on_drop(self._pending.popleft())

    def _window_proc(self, hwnd, message, wparam, lparam, subclass_id, ref_data):
        if message == WM_DROPFILES:
            path = None
            try:
                if shell.DragQueryFileW(wparam, 0xFFFFFFFF, None, 0) == 1:
                    length = shell.DragQueryFileW(wparam, 0, None, 0)
                    if length:
                        buffer = ctypes.create_unicode_buffer(length + 1)
                        if shell.DragQueryFileW(wparam, 0, buffer, len(buffer)):
                            path = buffer.value
            finally:
                shell.DragFinish(wparam)
            # This callback runs inside native event dispatch. Even after_idle
            # enters Tcl, so leave all Tk calls to the launcher's timer.
            self._pending.append(path)
            return 0
        if message == WM_NCDESTROY:
            controls.RemoveWindowSubclass(hwnd, self._callback, subclass_id)
        return controls.DefSubclassProc(hwnd, message, wparam, lparam)
