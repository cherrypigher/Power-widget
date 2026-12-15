import ctypes, ctypes.wintypes as wt

try:
    ctypes.windll.shcore.SetProcessDpiAwareness(2)
except Exception:
    pass

u = ctypes.windll.user32
h = u.FindWindowW(None, '定时关机')
if not h:
    print('NO_WINDOW')
else:
    r = wt.RECT()
    u.GetWindowRect(h, ctypes.byref(r))
    print((r.left, r.top, r.right, r.bottom))
