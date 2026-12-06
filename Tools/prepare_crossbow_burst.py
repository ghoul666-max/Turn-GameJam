"""Pad crossbow frames without resampling; align the arrow tip and central axis.

Usage: python Tools/prepare_crossbow_burst.py <source-directory>
Original files remain untouched. Requires Pillow.
"""
import argparse
import hashlib
import json
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
OUTPUT = ROOT / "Assets/Turn/Art/Resources/Effects/CrossbowBurst"
CANVAS = (2144, 1056)
TIP = (2133, 528)  # Image coordinates, origin at the top left.
EMISSION = (8, 528)


def prepare(source):
    paths = [source / f"弩{i}.png" for i in range(1, 9)]
    if not all(p.is_file() for p in paths):
        raise ValueError("Expected all eight source frames: 弩1.png through 弩8.png")
    prepared = []
    for index, path in enumerate(paths, 1):
        with Image.open(path) as original:
            image = original.convert("RGBA")
        alpha = image.getchannel("A")
        bbox = alpha.getbbox()
        if bbox is None:
            raise ValueError(f"Empty frame: {path}")
        tip_x = bbox[2] - 1
        tip_rows = alpha.crop((tip_x, 0, tip_x + 1, image.height)).getbbox()
        tip_y = (tip_rows[1] + tip_rows[3] - 1) // 2
        offset = (TIP[0] - tip_x, TIP[1] - tip_y)
        if (offset[0] < 0 or offset[1] < 0 or
                offset[0] + image.width > CANVAS[0] or
                offset[1] + image.height > CANVAS[1]):
            raise ValueError(f"Frame would be clipped: {path}")
        canvas = Image.new("RGBA", CANVAS, (0, 0, 0, 0))
        canvas.paste(image, offset)  # No mask: preserve source RGB and alpha exactly.
        assert canvas.crop((*offset, offset[0] + image.width, offset[1] + image.height)).tobytes() == image.tobytes()
        prepared.append((canvas, {
            "name": f"crossbow_burst_{index:02d}",
            "source": path.name,
            "sourceSha256": hashlib.sha256(path.read_bytes()).hexdigest(),
            "sourceSize": list(image.size),
            "sourceTip": [tip_x, tip_y],
            "offset": list(offset),
        }))
    OUTPUT.mkdir(parents=True, exist_ok=True)
    for canvas, info in prepared:
        canvas.save(OUTPUT / (info["name"] + ".png"))
    manifest = {
        "canvas": list(CANVAS), "tipPixelsTopLeft": list(TIP),
        "emissionPixelsTopLeft": list(EMISSION), "pixelsPerUnit": TIP[0] - EMISSION[0],
        "spritePivot": [EMISSION[0] / CANVAS[0], 1 - EMISSION[1] / CANVAS[1]],
        "alignment": "Translate only; tip and axis aligned; no resampling or cropping.",
        "frames": [info for _, info in prepared],
    }
    (OUTPUT / "manifest.json").write_text(json.dumps(manifest, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"Prepared {len(prepared)} RGBA frames, canvas {CANVAS}, tip {TIP}; original pixels verified.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    prepare(parser.parse_args().source)
