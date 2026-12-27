# SPDX-License-Identifier: GPL-3.0-only
"""Capture only this isolated lab window on the Windows CI desktop."""

import ctypes as c
from ctypes import wintypes as w
from pathlib import Path
import tkinter as tk

import cv2
import numpy as np

from dashboard import Dashboard


def capture(app, path):
    """Render the Tk client area using a private GDI bitmap, never the desktop."""
    for _ in range(3):
        app.update_idletasks()
        app.update()
        app.after(80)
    user = c.WinDLL("user32")
    gdi = c.WinDLL("gdi32")
    hwnd = w.HWND(app.winfo_id())
    width, height = app.winfo_width(), app.winfo_height()
    user.GetDC.restype = gdi.CreateCompatibleDC.restype = c.c_void_p
    gdi.CreateCompatibleBitmap.restype = gdi.SelectObject.restype = c.c_void_p
    src = w.HDC(user.GetDC(hwnd))
    mem = w.HDC(gdi.CreateCompatibleDC(src))
    bitmap = w.HBITMAP(gdi.CreateCompatibleBitmap(src, width, height))
    old = c.c_void_p(gdi.SelectObject(mem, bitmap))
    try:
        if not user.PrintWindow(hwnd, mem, 3):
            raise RuntimeError("Cannot render test window")
        gdi.SelectObject(mem, old)
        header = (c.c_int32 * 10)(40, width, -height, 1 + (32 << 16))
        buf = np.zeros((height, width, 4), dtype=np.uint8)
        if gdi.GetDIBits(mem, bitmap, 0, height, c.c_void_p(buf.ctypes.data), header, 0) != height:
            raise RuntimeError("Incomplete render")
        if np.ptp(buf[:, :, 0]) < 30 or not cv2.imwrite(str(path), buf[:, :, :3]):
            raise RuntimeError("Blank preview")
    finally:
        gdi.SelectObject(mem, old)
        gdi.DeleteObject(bitmap)
        gdi.DeleteDC(mem)
        user.ReleaseDC(hwnd, src)


if __name__ == "__main__":
    root = tk.Tk()
    dashboard = Dashboard(root)
    out = Path("lab-preview")
    out.mkdir(exist_ok=True)
    for name, draw in [("compare", dashboard.setup), ("sweep", dashboard.sweep), ("decoder", dashboard.decoder),
                       ("sender", dashboard.sender), ("paired", dashboard.paired), ("client", dashboard.client)]:
        draw()
        capture(root, out / (name + ".png"))
    dashboard.close()
