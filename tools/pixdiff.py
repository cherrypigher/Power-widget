import sys
import numpy as np
from PIL import Image, ImageChops


def main():
    a_path, b_path = sys.argv[1], sys.argv[2]
    threshold = 20
    circle = 0.0
    args = sys.argv[3:]
    i = 0
    while i < len(args):
        if args[i] == "--threshold":
            threshold = int(args[i + 1])
            i += 2
        elif args[i] == "--circle":
            circle = float(args[i + 1])
            i += 2
        else:
            raise SystemExit("unknown arg " + args[i])

    a = Image.open(a_path).convert("RGB")
    b = Image.open(b_path).convert("RGB")
    if a.size != b.size:
        raise SystemExit(f"size mismatch {a.size} vs {b.size}")
    diff = np.array(ImageChops.difference(a, b)).astype(np.int32).sum(axis=2)
    mask = np.ones_like(diff, dtype=bool)
    if circle > 0:
        h, w = diff.shape
        cx, cy = (w - 1) / 2.0, (h - 1) / 2.0
        yy, xx = np.mgrid[0:h, 0:w]
        mask = (xx - cx) ** 2 + (yy - cy) ** 2 <= circle * circle
    changed = (diff > threshold) & mask
    count = int(changed.sum())
    max_diff = int(diff[mask].max()) if mask.any() else 0
    ys, xs = np.where(changed)
    bbox = (int(xs.min()), int(ys.min()), int(xs.max()), int(ys.max())) if count else None
    print(f"size={a.size[0]}x{a.size[1]} threshold={threshold} circle={circle}")
    print(f"changed_pixels={count} max_diff={max_diff} bbox={bbox}")


if __name__ == "__main__":
    main()
