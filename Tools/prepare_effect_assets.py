"""Prepare the supplied Turn sprite sequences, retaining the external source files.

Usage: python Tools/prepare_effect_assets.py <特效帧-directory>
Dependencies: Pillow, numpy, scipy, opencv-python.
This is a deterministic texture import pipeline; no frame is repainted/resampled.
"""
import argparse
import hashlib
import json
from pathlib import Path

import cv2
import numpy as np
from PIL import Image
from scipy import ndimage

from prepare_crossbow_burst import prepare as prepare_crossbow

ROOT = Path(__file__).resolve().parents[1]
OUTPUT = ROOT / "Assets/Turn/Art/Resources/Effects"
PADDING = 8


def load(path):
    with Image.open(path) as image:
        return image.convert("RGBA")


def fingerprint(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def significant_mask(mask, minimum=24):
    count, labels, stats, _ = cv2.connectedComponentsWithStats(mask.astype(np.uint8), 8)
    keep = np.zeros(count, dtype=bool)
    keep[1:] = stats[1:, cv2.CC_STAT_AREA] >= minimum
    return keep[labels]


def shark_mouth(rgb, foreground):
    """Retain white teeth inside the head envelope, even where the jaw has a slit.

    White teeth and the white backdrop share RGB values in these flattened PNGs.
    Restrict the inferred envelope to the lower/front head so the body opening
    and the space between tail fragments remain transparent.
    """
    count, labels, stats, _ = cv2.connectedComponentsWithStats(foreground.astype(np.uint8), 8)
    largest = 1 + int(np.argmax(stats[1:, cv2.CC_STAT_AREA]))
    main = labels == largest
    ys, xs = np.nonzero(main)
    nose_x = int(xs.min())
    nose_rows = np.flatnonzero(main[:, nose_x])
    nose_y = int(round(float(nose_rows.mean())))
    head_right = nose_x + int((xs.max() - nose_x) * .28)
    points = np.column_stack((xs[xs <= head_right], ys[xs <= head_right])).astype(np.int32)
    envelope = np.zeros(main.shape, dtype=np.uint8)
    cv2.fillConvexPoly(envelope, cv2.convexHull(points), 1)
    envelope[:nose_y + 35, :] = 0
    return (envelope != 0) & (rgb.min(axis=2) >= 246)


def remove_white(image, kind):
    rgb = np.asarray(image.convert("RGB"))
    difference = 255 - rgb.astype(np.float32)
    distance = difference.max(axis=2)
    if kind == "fullscreen":
        # A blue ink/glow layer reconstructed against white: compositing the
        # result back onto white reproduces the source to quantization error.
        alpha = distance / 255.0
        alpha[distance <= 2] = 0
        support = significant_mask(alpha > 0)
        alpha *= support
        color = np.zeros_like(difference)
        np.divide(difference, alpha[..., None], out=color, where=alpha[..., None] > 0)
        color = 255 - color
        return Image.fromarray(np.dstack((np.clip(color, 0, 255).astype(np.uint8),
                                         np.rint(alpha * 255).astype(np.uint8))))

    candidate = distance > 6
    if kind == "shark":
        # The flattened shark exports also contain gray eraser fringes outside
        # the blue outline. Real blue/teal pixels retain chroma proportional to
        # their distance from white; neutral near-white residue does not.
        chroma = rgb.max(axis=2).astype(np.float32) - rgb.min(axis=2)
        candidate &= chroma > distance * .24
    support = significant_mask(candidate)
    preserved_white = shark_mouth(rgb, support) if kind == "shark" else np.zeros(support.shape, bool)
    support |= preserved_white
    interior = ndimage.binary_erosion(support, iterations=2)
    if not interior.any():
        raise ValueError("No solid foreground found")
    _, nearest = ndimage.distance_transform_edt(~interior, return_indices=True)
    seed = difference[nearest[0], nearest[1]]
    denominator = np.sum(seed * seed, axis=2)
    alpha = np.zeros(distance.shape, np.float32)
    np.divide(np.sum(difference * seed, axis=2), denominator, out=alpha, where=denominator > 0)
    alpha = np.clip(alpha, 0, 1)
    # Retain the original interior colors and recover smooth outer edge alpha.
    alpha[interior] = 1
    alpha[~support] = 0
    alpha[preserved_white] = 1
    color = np.zeros_like(difference)
    np.divide(difference, alpha[..., None], out=color, where=alpha[..., None] > 0)
    color = 255 - color
    color[interior | preserved_white] = rgb[interior | preserved_white]
    color[alpha <= 0] = 0
    return Image.fromarray(np.dstack((np.clip(np.rint(color), 0, 255).astype(np.uint8),
                                     np.rint(alpha * 255).astype(np.uint8))))


def rounded(value):
    return (value + 3) // 4 * 4


def write_group(folder, source_folder, prefix, paths, images, alignment, fps, loop,
                fade=0, default_direction=(1, 0), opaque=False, opacity=1):
    boxes = [image.getbbox() for image in images]
    anchors = []
    if alignment == "nose":
        # Pin the main shark silhouette's leading point; floating particles
        # participate in canvas bounds but cannot move the anchor.
        for image in images:
            mask = np.asarray(image.getchannel("A")) > 128
            count, labels, stats, _ = cv2.connectedComponentsWithStats(mask.astype(np.uint8), 8)
            main = labels == (1 + int(np.argmax(stats[1:, cv2.CC_STAT_AREA])))
            ys, xs = np.nonzero(main)
            x = int(xs.min())
            y = int(round(float(np.flatnonzero(main[:, x]).mean())))
            anchors.append((x, y))
        left = max(a[0] - b[0] for a, b in zip(anchors, boxes))
        right = max(b[2] - a[0] for a, b in zip(anchors, boxes))
        up = max(a[1] - b[1] for a, b in zip(anchors, boxes))
        down = max(b[3] - a[1] for a, b in zip(anchors, boxes))
        size = (rounded(left + right + 2 * PADDING), rounded(2 * (max(up, down) + PADDING)))
        target = (left + PADDING, size[1] // 2)
        offsets = [(target[0] - a[0], target[1] - a[1]) for a in anchors]
        ppu = float(right)
    elif alignment == "screen":
        size = images[0].size
        target = (size[0] / 2, size[1] / 2)
        offsets = [(0, 0)] * len(images)
        ppu = float(size[0])
    else:
        union = (min(b[0] for b in boxes), min(b[1] for b in boxes),
                 max(b[2] for b in boxes), max(b[3] for b in boxes))
        size = (rounded(union[2] - union[0] + 2 * PADDING),
                rounded(union[3] - union[1] + 2 * PADDING))
        offsets = [(PADDING - union[0], PADDING - union[1])] * len(images)
        if alignment == "swing":
            target = (PADDING, PADDING + union[3] - union[1] - 1)
        else:
            target = (size[0] / 2, size[1] / 2)
        ppu = float(union[2] - union[0])

    destination = OUTPUT / folder
    destination.mkdir(parents=True, exist_ok=True)
    frames = []
    for index, (path, image, offset, bbox) in enumerate(zip(paths, images, offsets, boxes), 1):
        canvas = Image.new("RGBA", size, (0, 0, 0, 0))
        # A common crop or a pure integer translation: never resize a frame.
        crop = image.crop(bbox)
        location = (bbox[0] + offset[0], bbox[1] + offset[1])
        assert location[0] >= 0 and location[1] >= 0
        assert location[0] + crop.width <= size[0] and location[1] + crop.height <= size[1]
        canvas.paste(crop, location)
        name = f"{prefix}_{index:02d}"
        canvas.save(destination / (name + ".png"))
        frames.append({"name": name, "source": path.name, "sourceSha256": fingerprint(path),
                       "sourceSize": list(image.size), "sourceVisibleBounds": list(bbox),
                       "offset": list(offset), "outputSha256": fingerprint(destination / (name + ".png"))})
    manifest = {
        "version": 1, "sourceFolder": source_folder, "canvas": list(size),
        "spritePivot": [target[0] / size[0], 1 - target[1] / size[1]],
        "anchorPixelsTopLeft": list(target), "alignment": alignment,
        "pixelsPerUnit": ppu, "defaultDirection": list(default_direction),
        "framesPerSecond": fps, "loop": loop, "fadeOutSeconds": fade,
        "fadeWithinSequence": False, "initialOpacity": opacity, "opaqueBackground": opaque,
        "frames": frames,
    }
    (destination / "manifest.json").write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"{folder}: {len(frames)} frames, {size}, pivot {manifest['spritePivot']}")
    return {"folder": folder, "frameCount": len(frames), "canvas": list(size),
            "resourcePath": f"Effects/{folder}", "loop": loop}


def prepare(root):
    required = {"大招全屏": ("全屏", 3), "弩动态": ("弩", 8),
                "水枪特效": ("水特效", 5), "陌刀": ("陌刀", 6), "鲨臂": ("鲨臂特效", 6)}
    sources = {folder: [root / folder / f"{prefix}{i}.png" for i in range(1, count + 1)]
               for folder, (prefix, count) in required.items()}
    for paths in sources.values():
        for path in paths:
            if not path.is_file(): raise FileNotFoundError(path)
    originals = {str(path): fingerprint(path) for paths in sources.values() for path in paths}
    prepare_crossbow(root / "弩动态")
    crossbow_path = OUTPUT / "CrossbowBurst/manifest.json"
    crossbow = json.loads(crossbow_path.read_text(encoding="utf-8"))
    crossbow.update(version=1, sourceFolder="弩动态", framesPerSecond=20, loop=False,
                    fadeOutSeconds=.1, fadeWithinSequence=True, initialOpacity=.8,
                    opaqueBackground=False, defaultDirection=[1, 0])
    crossbow_path.write_text(json.dumps(crossbow, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    catalog = [{"folder": "CrossbowBurst", "frameCount": 8, "canvas": crossbow["canvas"],
                "resourcePath": "Effects/CrossbowBurst", "loop": False}]

    water_paths = sources["水枪特效"]
    assert load(water_paths[0]).tobytes() == load(water_paths[4]).tobytes(), "Expected duplicate water closing frame"
    water_paths = water_paths[:4]
    catalog.append(write_group("WaterRing", "水枪特效", "water_ring", water_paths,
                   [remove_white(load(p), "water") for p in water_paths], "center", 12, True))
    blade_paths = sources["陌刀"]
    catalog.append(write_group("BladeWave", "陌刀", "blade_wave", blade_paths,
                   [load(p) for p in blade_paths], "swing", 20, False, .12))
    shark_paths = sources["鲨臂"]
    catalog.append(write_group("SharkArm", "鲨臂", "shark_arm", shark_paths,
                   [remove_white(load(p), "shark") for p in shark_paths], "nose", 15, True,
                   default_direction=(-1, 0)))
    screen_paths = sources["大招全屏"]
    catalog.append(write_group("FullscreenSlash", "大招全屏", "fullscreen_slash", screen_paths,
                   [remove_white(load(p), "fullscreen") for p in screen_paths], "screen", 20, False, .12))
    catalog.append(write_group("FullscreenFlash", "大招全屏", "fullscreen_flash", screen_paths,
                   [load(p) for p in screen_paths], "screen", 20, False, .12,
                   opaque=True, opacity=.65))
    assert all(fingerprint(Path(path)) == digest for path, digest in originals.items()), "Source image modified"
    result = {"version": 1, "sourceFileCount": len(originals), "sourceHashes": originals,
              "outputFrameCount": sum(g["frameCount"] for g in catalog), "groups": catalog,
              "duplicateFrames": [{"folder": "水枪特效", "source": "水特效5.png", "sameAs": "水特效1.png"}]}
    (OUTPUT / "effects_catalog.json").write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"Prepared {len(catalog)} sequences / {result['outputFrameCount']} PNGs; all {len(originals)} source hashes unchanged.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    prepare(parser.parse_args().source)
