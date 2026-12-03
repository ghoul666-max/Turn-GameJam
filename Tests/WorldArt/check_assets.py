"""Read-only asset inventory check; no Unity visual/runtime claims."""
from pathlib import Path
import struct

ROOT = Path(__file__).resolve().parents[2] / "Assets/Turn/Art/Resources"
expected = set()
def add(world, *names):
    expected.update(f"{world}/{name}.png" for name in names)

add("1世界", "地图及其附带立体细节/地图", *[f"地图及其附带立体细节/地图附带立体细节{i}" for i in range(1, 6)])
add("1世界", "地图装饰（平面）/龙骨1", "地图装饰（平面）/龙骨2", *[f"地图装饰（平面）/随机地图装饰{i}" for i in range(1, 5)])
add("1世界", "地图装饰（立体）/龙骨3", "地图装饰（立体）/任务地点")
add("1世界", *[f"怪物系列1/{name}" for name in ("小", "中", "大", "BOSS1")])
add("1世界", *[f"怪物系列2/{name}" for name in ("小毒谭", "中激光", "BOSS2")])
add("1世界", *[f"小怪冲锋/{i}" for i in range(1, 7)], *[f"毒谭爆炸/{i}" for i in range(1, 11)])
add("2世界", "地图及其附带立体细节/地图", *[f"地图及其附带立体细节/地图小装饰{i}" for i in range(1, 6)])
add("2世界", *[f"地图装饰（平面）/{i}" for i in range(1, 8)])
add("2世界", *[f"地图装饰（立体）/{name}" for name in ("地图装饰小", "地图装饰中", "地图装饰大", "任务地点")])
add("2世界", *[f"怪物系列1/{name}" for name in ("小", "中", "大", "BOSS1", "小（暴怒）", "中 （暴怒）", "大（暴怒）")])
actual = {p.relative_to(ROOT).as_posix() for world in ("1世界", "2世界") for p in (ROOT/world).rglob("*.png")}
assert len(expected) == 61, len(expected)
assert actual == expected, {"missing": sorted(expected-actual), "unmapped": sorted(actual-expected)}
for name in sorted(expected):
    with (ROOT/name).open("rb") as image:
        header = image.read(24)
    assert header[:8] == b"\x89PNG\r\n\x1a\n", name
    width, height = struct.unpack(">II", header[16:24])
    assert 0 < width <= 2048 and 0 < height <= 2048, (name, width, height)
for folder, count in (("1世界/小怪冲锋", 6), ("1世界/毒谭爆炸", 10)):
    paths = sorted((ROOT/folder).glob("*.png"), key=lambda p: int(p.stem))
    assert [int(p.stem) for p in paths] == list(range(1,count+1))
assert (ROOT/"2世界/怪物系列1/中 （暴怒）.png").is_file(), "Intentional space in filename must be preserved"
print("World-art inventory checks passed: all61 PNGs mapped; source dimensions <=2048; numeric sequences6/10 contiguous; spaced rage filename verified.")
