using System;
using System.Collections.Generic;
using UnityEngine;
using Turn.Core;

namespace Turn.View
{
    /// <summary>
    /// 火山位面的「熔岩巨石」整套（12/02 第三版）：4 张骨堆贴图 + 按 PNG alpha 生成的占用网格碰撞。
    /// 每块石头的碰撞数据是 64 列 × N 行的 0/1 网格（base64），**行 0 = 图片底部**（与 Unity 纹理/碰撞原点一致）。
    /// 网格紧贴贴图可见边缘（含缺口）；F2 时会画成红色半透明覆盖层，与贴图共用同一坐标系。
    /// 开局读取地图布局参数后重建，使用这4种原尺寸巨石变体随机铺满地图范围。
    /// </summary>
    public static class VolcanoBoulders
    {
        private struct Boulder
        {
            public string Name;
            public string Sprite;
            public Vector2 Position;
            public float Width;
            public int Cols;
            public int Rows;
            public string Cells;
        }

        private static readonly Boulder[] All =
        {
            new Boulder
            {
                Name = "熔岩巨石_1", Sprite = "Obstacles/boulder_1", Position = new Vector2(-11f, 5f), Width = 2.6f,
                Cols = 64, Rows = 68,
                Cells = "AAAfwAAAAAAAA//gAAAAAAAP/+AAAAAAAB//8B4AAAAAH//wP4AAAAA///h/gAAAAH///P/AAAAAf////+AAAAD/////4AAAAf/////wAAAB//////gAAAP//////AAAB//////+AAAH//////4AAA///////wAAH///////gAAf//////+AAD///////8AAP///////4AA////////gAD///////+AAf///////4AB////////gAH///////+AA////////4AD////////gAP///////+AA////////4AD////////gAH////////AAf///////8AA////////wAD////////gAH////////AAP///////+AAf///////4AB////////wAH////////gAf////////AB////////8AH////////4Af////////gA/////////AD////////8AP////////4Af////////wA/////////AB////////+AD////////4AH////////gAP////////AAf///////8AA////////gAB///////+AAD///////wAAP///////AAAf//////4AAB///////AAAB//////8AAAA//////gAAAAP////+AAAAAH////wAAAAAD///AAAAAAAD//4AAAAAAAD//AAAAAAAAD/8AAAAAAAAD/AAAAAAAAADgAAA==",
            },
            new Boulder
            {
                Name = "熔岩巨石_2", Sprite = "Obstacles/boulder_2", Position = new Vector2(9f, -6f), Width = 2.8f,
                Cols = 64, Rows = 43,
                Cells = "AAAA8AAAAAAAAAf/AAAAAAAAH///HAAAAAD/////gAAAB//////AAAA///////AAAf///////AAH////////AAf////////gD/////////wP/////////B/////////+H/////////4//////////z//////////f/////////5//////////n/////////+f/////////x//////////H/////////4P/////////gf////////+B/////////8D/////////wP/////////Af////////+B/////////4H/////////gf////////+A/////////4D/////////AP////////8A/////////gB////////8AD////////wAD///////+AAH///////gAAH//////8AAAD8AD///AAAAAAAB//wAAAAAAAA/8AAAAAAAAA4AAA=",
            },
            new Boulder
            {
                Name = "熔岩巨石_3", Sprite = "Obstacles/boulder_3", Position = new Vector2(14f, 6f), Width = 2.4f,
                Cols = 64, Rows = 63,
                Cells = "AAAAAB/gAAAAAAAAP/wAAAAAAAB//gAAAAAAAP//AAAAAAAB//+AAAAAAAH//4GAAAAAA///h+AAAAAD//8P8AAAAAP//g/4AAAAA//4H/wAAAB//8A//gAAAf//AD/+AAAD//4Af/4AAAf//gB//gAAD///AD//AAAP//+AP/8AAA///8Af/wAAD///4A/+AAAP///gB/4AAA///+AH/AAAH///4DP8AAD////n//gAA////8//8AAH//wAH//AAA///gAf/8AAD///AB//wAAP//8AH//gAA///4AP/+AAD///gAf/4AA////YB//gAP/////z/+AB////////4Af//g/////gD//+AH///8Af//4Af///wB///gA////AP//+AB///4A///4AH///gH///D////8Af//gf////wB//wB////8AP/8AH////AA//gAf///8AD/8AA////wAP/gAD////AAf+AAH///8AA/wAAf///gAA8AAB///8AABgAAD///gAAAAAAP/54AAAAAAA//gAAAAAAAD/+AAAAAAAAP/4AAAAAAAA//gAAAAAAAH/+AAAAAAAAf/4AAAAAAAB//gAAAAAAAH/+AAAAAAAAf/wAAAAAAAA//AAAAAAAAB/4AAAAAAAAD4AAAAAAAAAMAAAAA",
            },
            new Boulder
            {
                Name = "熔岩巨石_4", Sprite = "Obstacles/boulder_4", Position = new Vector2(-4f, -9f), Width = 3f,
                Cols = 64, Rows = 29,
                Cells = "AAOAAAAAAAAAD/AAAAAAAAA//AAAAYAAAP//gH+D4AAD///g//f4AA////P///4AH////////wA/////////wH/////////gf/////////D/////////+P/////////4f/////////h//////////D/////////8D/////////4H/////////gP////////+AP////////4AP////////wAH///////+AAAAA/////4AAAAAAf///AAAAAAD/3/8AAAAAAP+P/AAAAAAAPw/4AAAAAAAAD/AAAAAAAAAHwAAAAAAAAAEAA==",
            },
        };

        private static readonly List<Vector2> _spots = new List<Vector2>();
        private static readonly List<Rect> _footprints = new List<Rect>();
        public static IReadOnlyList<Vector2> Spots { get { return _spots; } }
        public static IReadOnlyList<Rect> Footprints { get { return _footprints; } }

        public static void Rebuild(MapManager map) { Rebuild(map, new MapLayoutConfig(), 20261202); }

        /// <summary>按本局种子在整个火山边界内摆放；不放大贴图，放不下时跳过。</summary>
        public static void Rebuild(MapManager map, MapLayoutConfig config, int seed)
        {
            _spots.Clear(); _footprints.Clear();
            if (map == null) return;
            GameObject root = map.GetRoot(PlaneId.Volcano);
            if (root == null) return;
            config = config ?? new MapLayoutConfig();
            Transform old = root.transform.Find("VolcanoObstacles");
            if (old != null)
            {
                old.gameObject.SetActive(false);
                old.name = "RetiredVolcanoObstacles";
                if (Application.isPlaying) UnityEngine.Object.Destroy(old.gameObject);
                else UnityEngine.Object.DestroyImmediate(old.gameObject);
            }
            // BoneDecor belongs to the same generated layout and is replaced next. It must not
            // block the new boulder layout for this frame while Destroy remains deferred.
            Transform oldBones = root.transform.Find("BoneDecor");
            if (oldBones != null) oldBones.gameObject.SetActive(false);
            var container = new GameObject("VolcanoObstacles");
            container.transform.SetParent(root.transform, false);
            Rect bounds = map.Bounds != null ? map.Bounds.Rect : new Rect(-20f, -12f, 40f, 24f);
            var blockers = new List<Rect>();
            var obstacles = new List<ObstacleData>();
            map.CollectObstacles(PlaneId.Volcano, obstacles);
            for (int i = 0; i < obstacles.Count; i++) blockers.Add(ObstacleRect(obstacles[i]));
            var rng = new System.Random(seed);
            int count = config.Randomize ? Math.Max(0, config.BoulderCount) : All.Length;
            for (int i = 0; i < count; i++)
            {
                Boulder def = All[config.Randomize ? rng.Next(All.Length) : i];
                float width = def.Width;
                float height = width * def.Rows / def.Cols;
                Rect footprint;
                if (config.Randomize)
                {
                    if (!TryPlace(bounds, rng, width, height, config, blockers, out footprint)) continue;
                }
                else
                {
                    footprint = new Rect(def.Position.x - width * .5f, def.Position.y - height * .5f, width, height);
                    if (!Inside(bounds, footprint) || !Clear(footprint, blockers, config.PropGap)) continue;
                }
                Vector2 position = footprint.center;
                var go = new GameObject(def.Name + "_" + (i + 1));
                go.transform.SetParent(container.transform, false);
                go.transform.position = new Vector3(position.x, position.y, 0f);
                go.transform.localScale = new Vector3(width, width, 1f);
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = Resources.Load<Sprite>(def.Sprite);
                sr.color = Color.white;
                sr.sortingOrder = ViewMath.ObstacleOrder;
                go.AddComponent<Obstacle>().ConfigureGrid(ObstacleKind.Solid, Decode(def), def.Cols, def.Rows);
                _spots.Add(position); _footprints.Add(footprint); blockers.Add(footprint);
            }
        }

        internal static Rect ObstacleRect(ObstacleData data)
        {
            if (data.Shape == ObstacleShape.Grid && data.Cols > 0 && data.Rows > 0)
                return new Rect(data.Origin.X, data.Origin.Y, data.Cols * data.CellSize, data.Rows * data.CellSize);
            float w = data.Shape == ObstacleShape.Circle ? data.Radius : data.HalfSize.X;
            float h = data.Shape == ObstacleShape.Circle ? data.Radius : data.HalfSize.Y;
            return new Rect(data.Center.X - w, data.Center.Y - h, w * 2f, h * 2f);
        }

        internal static bool TryPlace(Rect bounds, System.Random rng, float width, float height,
            MapLayoutConfig config, List<Rect> blockers, out Rect result)
        {
            result = default(Rect);
            if (width > bounds.width || height > bounds.height) return false;
            float safe = Mathf.Max(0f, config.SpawnSafeRadius);
            for (int attempt = 0; attempt < Math.Max(0, config.PlacementAttempts); attempt++)
            {
                float x = Mathf.Lerp(bounds.xMin, bounds.xMax - width, (float)rng.NextDouble());
                float y = Mathf.Lerp(bounds.yMin, bounds.yMax - height, (float)rng.NextDouble());
                Rect r = new Rect(x, y, width, height);
                Vector2 nearest = new Vector2(Mathf.Clamp(bounds.center.x, r.xMin, r.xMax), Mathf.Clamp(bounds.center.y, r.yMin, r.yMax));
                if (safe > 0f && Vector2.SqrMagnitude(nearest - bounds.center) < safe * safe) continue;
                if (!Clear(r, blockers, config.PropGap)) continue;
                result = r; return true;
            }
            return false;
        }

        internal static bool Inside(Rect bounds, Rect r)
        {
            return r.xMin >= bounds.xMin && r.xMax <= bounds.xMax && r.yMin >= bounds.yMin && r.yMax <= bounds.yMax;
        }
        internal static bool Clear(Rect r, List<Rect> blockers, float gap)
        {
            gap = Mathf.Max(0f, gap);
            Rect grown = new Rect(r.xMin - gap, r.yMin - gap, r.width + gap * 2f, r.height + gap * 2f);
            for (int i = 0; i < blockers.Count; i++) if (grown.Overlaps(blockers[i])) return false;
            return true;
        }

        /// <summary>base64 → 行优先 0/1 网格（行 0 = 底部；每字节 MSB 先的 8 个格子）。</summary>
        private static byte[] Decode(Boulder def)
        {
            byte[] packed = Convert.FromBase64String(def.Cells);
            int total = def.Cols * def.Rows;
            var cells = new byte[total];
            for (int i = 0; i < total; i++)
            {
                int b = i >> 3;
                int bit = 7 - (i & 7);
                if (b < packed.Length) cells[i] = (byte)((packed[b] >> bit) & 1);
            }
            return cells;
        }
    }
}