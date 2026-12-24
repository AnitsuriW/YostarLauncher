"""Generate blank action button backgrounds (action.png / action-hover.png) from start*.png.

Leaves start.png and start-hover.png completely untouched and preserves the original alpha channel.
"""
from pathlib import Path
import cv2
import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
ASSETS = ROOT / "assets"


def inpaint_region(src_path: Path, dst_path: Path, box, mask_fn, dilate_px: int, radius: int):
    im = Image.open(src_path).convert("RGBA")
    arr = np.array(im, dtype=np.uint8)
    rgb = arr[:, :, :3]
    alpha = arr[:, :, 3]
    x0, y0, x1, y1 = box
    h, w = rgb.shape[:2]
    x0, y0 = max(0, x0), max(0, y0)
    x1, y1 = min(w, x1), min(h, y1)

    mask = np.zeros((h, w), dtype=np.uint8)
    yy, xx = np.mgrid[y0:y1, x0:x1]
    roi = rgb[y0:y1, x0:x1]
    roi_alpha = alpha[y0:y1, x0:x1]
    local_mask = mask_fn(roi, roi_alpha, xx, yy)
    mask[y0:y1, x0:x1] = (local_mask.astype(np.uint8)) * 255

    if dilate_px > 0:
        k = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (dilate_px * 2 + 1, dilate_px * 2 + 1))
        dilated = cv2.dilate(mask, k, iterations=1)
        # Keep strictly inside target box
        clipped = np.zeros_like(mask)
        clipped[y0:y1, x0:x1] = dilated[y0:y1, x0:x1]
        mask = clipped

    bgr = cv2.cvtColor(rgb, cv2.COLOR_RGB2BGR)
    out_bgr = cv2.inpaint(bgr, mask, radius, cv2.INPAINT_TELEA)
    out_rgb = cv2.cvtColor(out_bgr, cv2.COLOR_BGR2RGB)
    out = np.dstack([out_rgb, alpha])
    Image.fromarray(out, mode="RGBA").save(dst_path)
    print(f"Generated {dst_path.relative_to(ROOT)} ({w}x{h}, masked={int((mask > 0).sum())}px)")


def main():
    specs = [
        # AZUPRO_JP (264x72)
        (
            "AZUPRO_JP", "start.png", "action.png", (108, 20, 200, 52),
            lambda roi, a, xx, yy: (roi.max(axis=2) > 105) & ~((xx >= 176) & (yy <= 27)),
            3, 4,
        ),
        (
            "AZUPRO_JP", "start-hover.png", "action-hover.png", (110, 23, 198, 49),
            lambda roi, a, xx, yy: ((roi[:, :, 2] > 140) | (roi.max(axis=2) > 120))
            & ~((xx >= 175) & (yy <= 27)),
            3, 4,
        ),
        # Arknights_JP (264x72)
        (
            "Arknights_JP", "start.png", "action.png", (30, 10, 148, 48),
            lambda roi, a, xx, yy: roi[:, :, 2] < 185,
            2, 3,
        ),
        (
            "Arknights_JP", "start-hover.png", "action-hover.png", (30, 10, 148, 48),
            lambda roi, a, xx, yy: roi[:, :, 2] > 85,
            2, 3,
        ),
        # StellaSora_JP (264x72)
        (
            "StellaSora_JP", "start.png", "action.png", (62, 14, 202, 58),
            lambda roi, a, xx, yy: roi[:, :, :2].min(axis=2) < 205,
            2, 4,
        ),
        (
            "StellaSora_JP", "start-hover.png", "action-hover.png", (62, 14, 202, 58),
            lambda roi, a, xx, yy: roi[:, :, 0] > 95,
            2, 4,
        ),
        # BlueArchive_JP (264x72)
        (
            "BlueArchive_JP", "start.png", "action.png", (76, 16, 190, 56),
            lambda roi, a, xx, yy: roi[:, :, 0] < 220,
            2, 4,
        ),
        (
            "BlueArchive_JP", "start-hover.png", "action-hover.png", (76, 16, 190, 56),
            lambda roi, a, xx, yy: roi[:, :, 2] < 212,
            2, 4,
        ),
        # MajSoul_JP (292x104)
        (
            "MajSoul_JP", "start.png", "action.png", (74, 30, 218, 74),
            lambda roi, a, xx, yy: (roi[:, :, 0] < 205) | (roi[:, :, 1] < 180) | (roi[:, :, 2] < 145),
            5, 6,
        ),
    ]

    for game_id, src_name, dst_name, box, mask_fn, dilate_px, radius in specs:
        src = ASSETS / game_id / src_name
        if not src.is_file():
            print(f"Skipping missing {src.relative_to(ROOT)}")
            continue
        dst = ASSETS / game_id / dst_name
        inpaint_region(src, dst, box, mask_fn, dilate_px, radius)


if __name__ == "__main__":
    main()
