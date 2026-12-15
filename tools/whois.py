import ctypes
import ctypes.wintypes as wt
import sys

try:
    ctypes.windll.shcore.SetProcessDpiAwareness(2)
except Exception:
    pass

u = ctypes.windll.user32
u.WindowFromPoint.argtypes = [wt.POINT]
u.WindowFromPoint.restype = wt.HWND
u.GetAncestor.argtypes = [wt.HWND, ctypes.c_uint]
u.GetAncestor.restype = wt.HWND
u.GetForegroundWindow.restype = wt.HWND


def info(h, tag):
    if not h:
        print(tag, "null")
        return
    buf = ctypes.create_unicode_buffer(256)
    cls = ctypes.create_unicode_buffer(256)
    u.GetClassNameW(h, cls, 256)
    u.GetWindowTextW(h, buf, 256)
    pid = wt.DWORD()
    tid = u.GetWindowThreadProcessId(h, ctypes.byref(pid))
    r = wt.RECT()
    u.GetWindowRect(h, ctypes.byref(r))
    print(f"{tag} hwnd=0x{h:X} cls=[{cls.value}] text=[{buf.value}] pid={pid.value} tid={tid} rect=({r.left},{r.top},{r.right},{r.bottom})")


if sys.argv[1] == 'hit':
    # hit X Y prefix...: exit 0 when the topmost window at (X,Y) is a window whose class starts with any prefix
    prefixes = sys.argv[4:]
    h = u.WindowFromPoint(wt.POINT(int(sys.argv[2]), int(sys.argv[3])))
    root = u.GetAncestor(h, 2) or h
    cls_h = ctypes.create_unicode_buffer(256)
    cls_r = ctypes.create_unicode_buffer(256)
    u.GetClassNameW(h, cls_h, 256)
    u.GetClassNameW(root, cls_r, 256)
    ok = any(cls_h.value.startswith(p) or cls_r.value.startswith(p) for p in prefixes)
    print(f"hit=({int(sys.argv[2])},{int(sys.argv[3])}) cls=[{cls_h.value}] root=[{cls_r.value}] ok={ok}")
    sys.exit(0 if ok else 1)

x, y = int(sys.argv[1]), int(sys.argv[2])
p = wt.POINT(x, y)
h = u.WindowFromPoint(p)
info(h, f"WindowFromPoint({x},{y})")
root = u.GetAncestor(h, 2)
info(root, "  root")
if len(sys.argv) > 3:
    x2, y2 = int(sys.argv[3]), int(sys.argv[4])
    h2 = u.WindowFromPoint(wt.POINT(x2, y2))
    info(h2, f"WindowFromPoint({x2},{y2})")
info(u.GetForegroundWindow(), "Foreground")
cp = wt.POINT()
u.GetCursorPos(ctypes.byref(cp))
print(f"cursor=({cp.x},{cp.y})")
