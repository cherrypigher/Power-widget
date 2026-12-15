import ctypes
import sys
import time
from ctypes import wintypes

from PIL import ImageGrab

user32 = ctypes.windll.user32
user32.SetProcessDPIAware()
TITLE = "即将注销你的登录"


def find_dialog():
    return user32.FindWindowW(None, TITLE)


def lum():
    im = ImageGrab.grab(bbox=(1944, 64, 2526, 826)).convert("RGB").resize((58, 76))
    px = list(im.get_flattened_data() if hasattr(im, "get_flattened_data") else im.getdata())
    return sum(0.299 * r + 0.587 * g + 0.114 * b for r, g, b in px) / len(px)


def click(x, y):
    user32.SetCursorPos(x, y)
    time.sleep(0.15)
    user32.mouse_event(0x0002, 0, 0, 0, 0)
    time.sleep(0.08)
    user32.mouse_event(0x0004, 0, 0, 0, 0)


deadline = time.time() + float(sys.argv[1]) if len(sys.argv) > 1 else time.time()
hwnd = 0
while time.time() < deadline:
    hwnd = find_dialog()
    if hwnd:
        break
    time.sleep(0.15)
if not hwnd:
    current = lum()
    print("dialog not found; lum=", round(current, 1))
    sys.exit(0 if current > 180 else 4)

rect = wintypes.RECT()
user32.GetWindowRect(hwnd, ctypes.byref(rect))
w = rect.right - rect.left
h = rect.bottom - rect.top
cx = rect.left + round(w * 0.72)
cy = rect.top + round(h * 0.815)
print("dialog hwnd", hwnd, "rect", (rect.left, rect.top, rect.right, rect.bottom), "button", (cx, cy), "lum", round(lum(), 1))
click(cx, cy)
time.sleep(0.9)
still = find_dialog()
after = lum()
print("after click: dialog hwnd =", still, "lum =", round(after, 1))
sys.exit(0 if after > 180 else 3)
