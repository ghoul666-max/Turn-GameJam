using System.Collections.Generic;
using UnityEngine;
using Turn.Core;

namespace Turn.View
{
    /// <summary>火山龙骨立牌：保留原始美术尺寸，开局在全图拒绝采样并附带地面占位碰撞。</summary>
    public static class BoneStandees
    {
        private const string ContainerName = "BoneDecor";
        private const float BaseMin = 1.5f, BaseMax = 2.6f, GlobalScale = 0.5f;
        private static readonly string[] Sprites = { "Bones/bone_1", "Bones/bone_2", "Bones/bone_3" };
        private static readonly float[] ScaleFactors = { 4f, 6f, 2f };
        private struct Item
        {
            public Sprite Sprite;
            public float Width, Height;
            public bool Flip;
        }

        public static void Spawn(MapManager map) { Spawn(map, new MapLayoutConfig(), 20261202); }

        public static void Spawn(MapManager map, MapLayoutConfig config, int seed)
        {
            if (map == null) return;
            GameObject root = map.GetRoot(PlaneId.Volcano);
            if (root == null) return;
            config = config ?? new MapLayoutConfig();
            Transform old = root.transform.Find(ContainerName);
            if (old != null)
            {
                old.gameObject.SetActive(false);
                old.name = "RetiredBoneDecor";
                if (Application.isPlaying) Object.Destroy(old.gameObject);
                else Object.DestroyImmediate(old.gameObject);
            }
            var container = new GameObject(ContainerName);
            container.transform.SetParent(root.transform, false);
            Rect bounds = map.Bounds != null ? map.Bounds.Rect : new Rect(-20f, -12f, 40f, 24f);
            var rng = new System.Random(config.Randomize ? seed ^ 0x4B0E : 20261202);
            int count = config.Randomize ? Mathf.Max(0, config.BoneCount) : 6;
            var items = new List<Item>(count);
            for (int i = 0; i < count; i++)
            {
                int index = i % Sprites.Length;
                Sprite sprite = Resources.Load<Sprite>(Sprites[index]);
                if (sprite == null) continue;
                float width = Mathf.Lerp(BaseMin, BaseMax, (float)rng.NextDouble()) * ScaleFactors[index] * GlobalScale;
                float aspect = sprite.bounds.size.x > .001f ? sprite.bounds.size.y / sprite.bounds.size.x : 1f;
                items.Add(new Item { Sprite = sprite, Width = width, Height = width * aspect, Flip = rng.Next(2) == 0 });
            }
            items.Sort((a, b) => (b.Width * b.Height).CompareTo(a.Width * a.Height));
            var blockers = new List<Rect>();
            var obstacles = new List<ObstacleData>();
            map.CollectObstacles(PlaneId.Volcano, obstacles);
            for (int i = 0; i < obstacles.Count; i++) blockers.Add(VolcanoBoulders.ObstacleRect(obstacles[i]));
            for (int i = 0; i < items.Count; i++)
            {
                Item item = items[i];
                // Full visual footprint keeps art inside the map and other props apart.
                Rect visual;
                if (!VolcanoBoulders.TryPlace(bounds, rng, item.Width, item.Height, config, blockers, out visual)) continue;
                blockers.Add(visual);
                var go = new GameObject("龙骨_" + (i + 1));
                go.transform.SetParent(container.transform, false);
                go.transform.position = new Vector3(visual.center.x, visual.yMin, 0f);
                go.transform.localScale = new Vector3(item.Width, item.Width, 1f);
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = item.Sprite; sr.color = Color.white;
                sr.sortingOrder = ViewMath.ObstacleOrder + 1; sr.flipX = item.Flip;
                // Collider is a dedicated child so standing/turning effects cannot distort it.
                var collision = new GameObject("GroundCollision");
                collision.transform.SetParent(container.transform, false);
                float depth = Mathf.Max(.1f, item.Height * Mathf.Clamp(config.BoneGroundDepthRatio, 0.01f, 1f));
                collision.transform.position = new Vector3(visual.center.x, visual.yMin + depth * .5f, 0f);
                collision.AddComponent<Obstacle>().Configure(ObstacleKind.Solid, ObstacleShape.Box, .5f, new Vector2(item.Width, depth));
                go.AddComponent<StandUpSprite>();
                go.AddComponent<BoneDecor>();
            }
        }
    }
}
