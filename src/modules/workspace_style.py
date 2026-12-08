"""Rounded card background for Tk workspaces."""
import tkinter as tk
from tkinter import ttk


class RoundedFrame(tk.Frame):
    def __init__(self, parent, *, background, surface, border, style, padding=0, **kwargs):
        super().__init__(parent, bg=background, borderwidth=0, highlightthickness=0, **kwargs)
        self._canvas = tk.Canvas(self, bg=background, borderwidth=0, highlightthickness=0)
        self._canvas.place(x=0, y=0, relwidth=1, relheight=1)
        self._shape = self._canvas.create_polygon((0, 0, 0, 0, 0, 0), fill=surface, outline=border,
                                                  smooth=True, splinesteps=12)
        self._canvas.bind("<Configure>", self._resize_border)
        self.content = ttk.Frame(self, style=style, padding=padding)
        self.content.pack(fill="both", expand=True, padx=4, pady=4)

    def _resize_border(self, event):
        left = top = 1
        right = max(2, event.width - 2)
        bottom = max(2, event.height - 2)
        radius = min(9, (right - left) / 2, (bottom - top) / 2)
        self._canvas.coords(self._shape,
                            left + radius, top, left + radius, top,
                            right - radius, top, right - radius, top, right, top,
                            right, top + radius, right, top + radius,
                            right, bottom - radius, right, bottom - radius, right, bottom,
                            right - radius, bottom, right - radius, bottom,
                            left + radius, bottom, left + radius, bottom, left, bottom,
                            left, bottom - radius, left, bottom - radius,
                            left, top + radius, left, top + radius, left, top)
