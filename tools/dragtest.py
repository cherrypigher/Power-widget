import ctypes, ctypes.wintypes as wt, sys, time

try:
    ctypes.windll.shcore.SetProcessDpiAwareness(2)
except Exception:
    pass

u = ctypes.windll.user32

def rect():
    hwnd = u.FindWindowW(None, "定时关机")
    if not hwnd:
        raise SystemExit("window not found")
    r = wt.RECT()
    u.GetWindowRect(hwnd, ctypes.byref(r))
    return (r.left, r.top, r.right, r.bottom)

def drag(x1, y1, x2, y2, steps=14):
    u.SetCursorPos(int(x1), int(y1))
    time.sleep(0.2)
    u.mouse_event(0x0002, 0, 0, 0, 0)
    time.sleep(0.15)
    for i in range(1, steps + 1):
        x = x1 + (x2 - x1) * i / steps
        y = y1 + (y2 - y1) * i / steps
        u.SetCursorPos(int(round(x)), int(round(y)))
        time.sleep(0.035)
    time.sleep(0.15)
    u.mouse_event(0x0004, 0, 0, 0, 0)
    time.sleep(0.4)

if __name__ == "__main__":
    x1, y1, x2, y2 = map(int, sys.argv[1:5])
    before = rect()
    drag(x1, y1, x2, y2)
    after = rect()
    print("drag_before", before)
    print("drag_after ", after)
    print("delta", (after[0] - before[0], after[1] - before[1]))
