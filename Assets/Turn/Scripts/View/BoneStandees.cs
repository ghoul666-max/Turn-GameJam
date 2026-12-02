using System.Collections.Generic;
using UnityEngine;
using Turn.Core;

namespace Turn.View
{
    /// <summary>
    /// 火山位面的龙骨立牌生成器（12/03 优化版）：
    /// · 纯装饰：没有 Obstacle、没有碰撞体，不挡玩家也不挡弹幕；
    /// · 用 <see cref="StandUpSprite"/> 在倾斜相机时立起来，<see cref="BoneDecor"/> 处理「单位到背面 → 55% 透明」；
    /// · 尺寸 = 基础随机宽 × 每张图的倍率 × 全局缩放，等比缩放，图片比例不变；
    /// · 摆放按「占位矩形」做拒绝采样：大的先放、互相不重叠、避开四块熔岩巨石、不出地图。
    /// 随机用固定种子，同一个位面每次开局布局一致（想每次不同就把 Seed 去掉）。
    /// </summary>
    public static class BoneStandees
    {
        /// <summary>每个位面撒几块。</summary>
        public const int PerPlane = 6;

        private const string ContainerName = "BoneDecor";
        private const int Seed = 20261202;

        /// <summary>基础宽度范围（世界单位）。</summary>
        private const float BaseMin = 1.5f;
        private const float BaseMax = 2.6f;

        /// <summary>全局缩放：在倍率之后再统一乘这个值。</summary>
        private const float GlobalScale = 0.5f;

        /// <summary>占位矩形之间至少留出的空隙。</summary>
        private const float Gap = 0.35f;

        /// <summary>离熔岩巨石中心至少这么远。</summary>
        private const float BoulderClearance = 2.2f;

        private static readonly string[] Sprites =
        {
            "Bones/bone_1", "Bones/bone_2", "Bones/bone_3",
        };

        /// <summary>三张图各自的倍率：1 → ×4，2 → ×6，3 → ×2。</summary>
        private static readonly float[] ScaleFactors = { 4f, 6f, 2f };

        private struct Item
        {
            public int Index;
            public Sprite Sprite;
            public float Width;
            public float Height;
            public bool Flip;
        }

        /// <summary>重新生成火山位面的龙骨立牌（重复调用会先删掉旧的）。</summary>
        public static void Spawn(MapManager map)
        {
            if (map == null) return;
            GameObject root = map.GetRoot(PlaneId.Volcano);
            if (root == null) return;

            Transform old = root.transform.Find(ContainerName);
            if (old != null)
            {
                if (Application.isPlaying) Object.Destroy(old.gameObject);
                else Object.DestroyImmediate(old.gameObject);
            }

            var container = new GameObject(ContainerName);
            container.transform.SetParent(root.transform, false);

            Rect bounds = map.Bounds != null ? map.Bounds.Rect : new Rect(-18f, -10f, 36f, 20f);
            var rng = new System.Random(Seed);

            // 1) 先算出所有候选（含尺寸），按占位面积从大到小排序：大的先摆，小件去填空
            var items = new List<Item>(PerPlane);
            for (int i = 0; i < PerPlane; i++)
            {
                int index = i % Sprites.Length;
                Sprite sprite = Resources.Load<Sprite>(Sprites[index]);
                if (sprite == null) continue;

                float baseWidth = Mathf.Lerp(BaseMin, BaseMax, (float)rng.NextDouble());
                float width = baseWidth * ScaleFactors[index] * GlobalScale;
                float aspect = sprite.bounds.size.x > 0.001f ? sprite.bounds.size.y / sprite.bounds.size.x : 1f;
                items.Add(new Item
                {
                    Index = index,
                    Sprite = sprite,
                    Width = width,
                    Height = width * aspect,
                    Flip = rng.Next(2) == 0,
                });
            }
            items.Sort((a, b) => (b.Width * b.Height).CompareTo(a.Width * a.Height));

            // 2) 逐个找不重叠的位置
            var placed = new List<Rect>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                Item item = items[i];
                Rect footprint = PickSpot(bounds, rng, item.Width, item.Height, placed);
                placed.Add(footprint);

                var go = new GameObject("龙骨_" + (i + 1));
                go.transform.SetParent(container.transform, false);
                go.transform.position = new Vector3(footprint.center.x, footprint.yMin, 0f);
                go.transform.localScale = new Vector3(item.Width, item.Width, 1f);

                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = item.Sprite;
                sr.color = Color.white;
                sr.sortingOrder = ViewMath.ObstacleOrder + 1;
                sr.flipX = item.Flip;

                // 位置 / 缩放先设好再挂组件：StandUpSprite 在 Awake 里记基准姿态
                go.AddComponent<StandUpSprite>();
                go.AddComponent<BoneDecor>();
            }
        }

        /// <summary>
        /// 拒绝采样：随机取点，要求占位矩形不与已摆的矩形相交、不压到熔岩巨石、不出地图。
        /// 300 次都失败时退回到「离巨石最远、和已有重叠最少」的那个点，保证一定会摆出去。
        /// </summary>
        private static Rect PickSpot(Rect bounds, System.Random rng, float width, float height, List<Rect> placed)
        {
            float half = width * 0.5f;
            float minX = bounds.xMin + half + 0.4f;
            float maxX = bounds.xMax - half - 0.4f;
            float minY = bounds.yMin + 0.6f;
            float maxY = bounds.yMax - height - 0.6f;
            if (maxX < minX) { float mid = bounds.center.x; minX = mid; maxX = mid; }
            if (maxY < minY) { maxY = minY; }

            Rect best = new Rect(minX - half, minY, width, height);
            float bestScore = float.MinValue;

            for (int attempt = 0; attempt < 300; attempt++)
            {
                float x = Mathf.Lerp(minX, maxX, (float)rng.NextDouble());
                float y = Mathf.Lerp(minY, maxY, (float)rng.NextDouble());
                var footprint = new Rect(x - half, y, width, height);

                if (HitsBoulder(footprint)) continue;
                if (Overlaps(footprint, placed)) continue;
                return footprint;

                // 走到这里说明重叠了：记下「离其它占位最远」的一个兜底
            }

            for (int attempt = 0; attempt < 120; attempt++)
            {
                float x = Mathf.Lerp(minX, maxX, (float)rng.NextDouble());
                float y = Mathf.Lerp(minY, maxY, (float)rng.NextDouble());
                var footprint = new Rect(x - half, y, width, height);
                if (HitsBoulder(footprint)) continue;

                float score = NearestGap(footprint, placed);
                if (score > bestScore) { bestScore = score; best = footprint; }
            }
            return best;
        }

        private static bool Overlaps(Rect r, List<Rect> placed)
        {
            Rect grown = new Rect(r.xMin - Gap, r.yMin - Gap, r.width + Gap * 2f, r.height + Gap * 2f);
            for (int i = 0; i < placed.Count; i++)
            {
                if (placed[i].Overlaps(grown)) return true;
            }
            return false;
        }

        /// <summary>占位矩形与已摆矩形的最近间距（越大越好，用于兜底挑点）。</summary>
        private static float NearestGap(Rect r, List<Rect> placed)
        {
            float best = 99f;
            for (int i = 0; i < placed.Count; i++)
            {
                Rect o = placed[i];
                float dx = Mathf.Max(0f, Mathf.Max(o.xMin - r.xMax, r.xMin - o.xMax));
                float dy = Mathf.Max(0f, Mathf.Max(o.yMin - r.yMax, r.yMin - o.yMax));
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                if (d < best) best = d;
            }
            return best;
        }

        private static bool HitsBoulder(Rect r)
        {
            for (int b = 0; b < VolcanoBoulders.Spots.Length; b++)
            {
                Vector2 spot = VolcanoBoulders.Spots[b];
                float qx = Mathf.Clamp(spot.x, r.xMin, r.xMax);
                float qy = Mathf.Clamp(spot.y, r.yMin, r.yMax);
                if (Vector2.Distance(spot, new Vector2(qx, qy)) < BoulderClearance) return true;
            }
            return false;
        }
    }
}