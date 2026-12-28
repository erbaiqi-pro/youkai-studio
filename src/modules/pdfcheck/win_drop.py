"""Reuse the existing Windows Explorer drop adapter without claiming the entire workspace."""
from autoalign.folder_drop import FolderDrop


class TileDrop(FolderDrop):
    def __init__(self, tile):
        self.target = tile.winfo_id()
        super().__init__(tile)

    def _register(self, hwnd):
        if hwnd == self.target:
            super()._register(hwnd)

