import ctypes, ctypes.wintypes as wt, sys, time
from PIL import ImageGrab

try:
    ctypes.windll.shcore.SetProcessDpiAwareness(2)
except Exception:
    pass

def window_rect(title="定时关机"):
    u = ctypes.windll.user32
    hwnd = u.FindWindowW(None, title)
    if not hwnd:
        return None
    r = wt.RECT()
    u.GetWindowRect(hwnd, ctypes.byref(r))
    return (r.left, r.top, r.right, r.bottom)

def capture(out, crop=None):
    im = ImageGrab.grab(all_screens=True)
    if crop:
        im = im.crop(crop)
    im.save(out)
    return im.size

if __name__ == "__main__":
    out = sys.argv[1]
    mode = sys.argv[2] if len(sys.argv) > 2 else "window"
    if mode in ("window", "card"):
        rect = window_rect()
        print("rect", rect)
        pad = 0 if mode == "window" else 24
        crop = (max(0, rect[0] + pad), max(0, rect[1] + pad), min(2560, rect[2] - pad), min(1600, rect[3] - pad))
        print("crop", crop)
        print(capture(out, crop))
    else:
        print(capture(out, None))
