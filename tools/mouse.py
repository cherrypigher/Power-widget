import ctypes
import ctypes.wintypes as wt
import sys
import time

try:
    ctypes.windll.shcore.SetProcessDpiAwareness(2)
except Exception:
    pass

u = ctypes.windll.user32
LEFTDOWN = 0x0002
LEFTUP = 0x0004
RIGHTDOWN = 0x0008
RIGHTUP = 0x0010


def cursor():
    p = wt.POINT()
    u.GetCursorPos(ctypes.byref(p))
    return p.x, p.y


def move(x, y):
    u.SetCursorPos(int(round(x)), int(round(y)))


def smooth_move(x, y, steps=8, dt=0.03):
    x0, y0 = cursor()
    for i in range(1, steps + 1):
        move(x0 + (x - x0) * i / steps, y0 + (y - y0) * i / steps)
        time.sleep(dt)
    move(x, y)
    time.sleep(0.06)


def left_down():
    u.mouse_event(LEFTDOWN, 0, 0, 0, 0)


def left_up():
    u.mouse_event(LEFTUP, 0, 0, 0, 0)


def rect():
    hwnd = u.FindWindowW(None, "定时关机")
    if not hwnd:
        return None
    r = wt.RECT()
    u.GetWindowRect(hwnd, ctypes.byref(r))
    return (r.left, r.top, r.right, r.bottom)


def report(tag, extra=""):
    x, y = cursor()
    print(f"{tag} cursor=({x},{y}) rect={rect()} {extra}".strip())


def main():
    cmd = sys.argv[1]
    a = sys.argv[2:]
    if cmd == "click":
        x, y = float(a[0]), float(a[1])
        smooth_move(x, y)
        time.sleep(0.12)
        left_down()
        time.sleep(0.09)
        left_up()
        time.sleep(0.25)
        report("click", f"at=({int(x)},{int(y)})")
    elif cmd == "doubleclick":
        x, y = float(a[0]), float(a[1])
        smooth_move(x, y)
        time.sleep(0.1)
        for _ in range(2):
            left_down()
            time.sleep(0.04)
            left_up()
            time.sleep(0.08)
        time.sleep(0.25)
        report("doubleclick", f"at=({int(x)},{int(y)})")
    elif cmd == "rightclick":
        x, y = float(a[0]), float(a[1])
        smooth_move(x, y)
        time.sleep(0.12)
        u.mouse_event(RIGHTDOWN, 0, 0, 0, 0)
        time.sleep(0.06)
        u.mouse_event(RIGHTUP, 0, 0, 0, 0)
        time.sleep(0.45)
        report("rightclick", f"at=({int(x)},{int(y)})")
    elif cmd == "move":
        smooth_move(float(a[0]), float(a[1]))
        time.sleep(0.1)
        report("move")
    elif cmd == "hover":
        smooth_move(float(a[0]), float(a[1]))
        wait = float(a[2]) if len(a) > 2 else 0.35
        time.sleep(wait)
        report("hover", f"at=({int(float(a[0]))},{int(float(a[1]))})")
    elif cmd == "down":
        x, y = float(a[0]), float(a[1])
        smooth_move(x, y)
        time.sleep(0.15)
        left_down()
        time.sleep(0.05)
        report("down", f"at=({int(x)},{int(y)})")
    elif cmd == "up":
        if len(a) >= 2:
            smooth_move(float(a[0]), float(a[1]), steps=6)
            time.sleep(0.05)
        left_up()
        time.sleep(0.25)
        report("up")
    elif cmd == "drag":
        x1, y1, x2, y2 = map(float, a[:4])
        steps = int(a[4]) if len(a) > 4 else 14
        smooth_move(x1, y1, steps=4)
        time.sleep(0.2)
        left_down()
        time.sleep(0.15)
        for i in range(1, steps + 1):
            move(x1 + (x2 - x1) * i / steps, y1 + (y2 - y1) * i / steps)
            time.sleep(0.035)
        time.sleep(0.15)
        left_up()
        time.sleep(0.45)
        report("drag", f"from=({int(x1)},{int(y1)}) to=({int(x2)},{int(y2)})")
    elif cmd == "pos":
        report("pos")
    else:
        raise SystemExit("usage: mouse.py click|move|hover|down|up|drag|pos ...")


if __name__ == "__main__":
    main()
