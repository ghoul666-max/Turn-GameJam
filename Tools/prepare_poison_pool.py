"""Import the supplied numbered poison-pool frames onto a stable transparent canvas.

Usage: python Tools/prepare_poison_pool.py <source-directory>
The source artwork remains unchanged. Requires Pillow.
"""
import argparse
import hashlib
import json
from pathlib import Path
from PIL import Image


def prepare(source):
    output = Path(__file__).resolve().parents[1] / 'Assets/Turn/Art/Resources/Effects/PoisonPool'
    sources = [source / f'{i}.png' for i in range(1, 10)]
    images = []
    for path in sources:
        with Image.open(path) as image:
            images.append(image.convert('RGBA'))
    # Exports are individually cropped/scaled (especially frame 2). Normalize
    # their footprints so frame changes do not visibly shrink the entire pool.
    width = max(image.width for image in images)
    height = max(image.height for image in images)
    output.mkdir(parents=True, exist_ok=True)
    frames = []
    for index, (path, image) in enumerate(zip(sources, images), 1):
        scale = min(width / image.width, height / image.height)
        resized = image.resize((round(image.width * scale), round(image.height * scale)), Image.Resampling.LANCZOS)
        canvas = Image.new('RGBA', (width + 16, height + 16))
        canvas.paste(resized, ((canvas.width - resized.width) // 2, (canvas.height - resized.height) // 2))
        name = f'poison_pool_{index:02d}'
        canvas.save(output / (name + '.png'))
        frames.append(dict(name=name, source=path.name,
                           sourceSha256=hashlib.sha256(path.read_bytes()).hexdigest()))
    manifest = dict(version=1, canvas=[width + 16, height + 16],
                    spritePivot=[.5, .5], pixelsPerUnit=float(width),
                    framesPerSecond=9, loop=True, fadeOutSeconds=0,
                    initialOpacity=.85, opaqueBackground=False, frames=frames)
    (output / 'manifest.json').write_text(json.dumps(manifest, indent=2) + '\n', encoding='utf-8')
    print(f'Prepared {len(frames)} poison-pool frames: {width + 16} x {height + 16}, alpha retained.')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('source', type=Path)
    prepare(parser.parse_args().source)
