import ctypes, ctypes.wintypes as wt, sys

try:
    ctypes.windll.shcore.SetProcessDpiAwareness(2)
except Exception:
    pass

def rect_of(hwnd):
    r = wt.RECT()
    ctypes.windll.user32.GetWindowRect(hwnd, ctypes.byref(r))
    return (r.left, r.top, r.right, r.bottom)

def move_widget(x, y, raise_window=False):
    u = ctypes.windll.user32
    hwnd = u.FindWindowW(None, "定时关机")
    if not hwnd:
        raise SystemExit("window not found")
    SWP_NOSIZE = 0x0001
    SWP_NOZORDER = 0x0004
    SWP_NOACTIVATE = 0x0010
    if raise_window:
        u.SetWindowPos(hwnd, 0, int(x), int(y), 0, 0, SWP_NOSIZE | SWP_NOACTIVATE)
    else:
        u.SetWindowPos(hwnd, 0, int(x), int(y), 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE)
    return rect_of(hwnd)

if __name__ == "__main__":
    x, y = int(sys.argv[1]), int(sys.argv[2])
    do_raise = len(sys.argv) > 3 and sys.argv[3] == "raise"
    print(move_widget(x, y, do_raise))
