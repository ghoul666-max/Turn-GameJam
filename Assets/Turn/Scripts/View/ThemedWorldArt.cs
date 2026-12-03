using System;
using System.Collections.Generic;
using Turn.Core;
using UnityEngine;

namespace Turn.View
{
    /// <summary>两世界主题地面及道具。开局先生成，再由TurnConfigReader收集碰撞；不改变玩法层边界。</summary>
    public static class ThemedWorldArt
    {
        private const string ContainerName = "ThemedWorldProps";
        private static readonly Dictionary<MapManager, MapLayoutConfig> Prepared = new Dictionary<MapManager, MapLayoutConfig>();
        private static readonly string[] FlatOne =
        {
            "地图装饰（平面）/龙骨1", "地图装饰（平面）/龙骨2", "地图装饰（立体）/龙骨3",
            "地图装饰（平面）/随机地图装饰1", "地图装饰（平面）/随机地图装饰2",
            "地图装饰（平面）/随机地图装饰3", "地图装饰（平面）/随机地图装饰4",
        };
        private static readonly string[] FlatTwo =
        {
            "地图装饰（平面）/1", "地图装饰（平面）/2", "地图装饰（平面）/3", "地图装饰（平面）/4",
            "地图装饰（平面）/5", "地图装饰（平面）/6", "地图装饰（平面）/7",
        };
        private static readonly string[] StandingOne = new string[0];
        private static readonly string[] StandingTwo = { "地图装饰（立体）/地图装饰小", "地图装饰（立体）/地图装饰中", "地图装饰（立体）/地图装饰大" };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache() { Prepared.Clear(); }

        private static string Prefix(PlaneId plane)
        {
            return plane == PlaneId.Volcano ? "1世界/" : plane == PlaneId.Ocean ? "2世界/" : null;
        }
        public static bool HasThemeAssets() { return HasThemeAssets(PlaneId.Volcano) || HasThemeAssets(PlaneId.Ocean); }
        public static bool HasThemeAssets(PlaneId plane)
        {
            string prefix = Prefix(plane);
            return prefix != null && WorldArtResources.Load(prefix + "地图及其附带立体细节/地图") != null;
        }

        /// <summary>等比平铺：一张图的横向覆盖TileWorldSize单位，纵向按图片原比例，不将整图拉伸。</summary>
        public static bool ApplyGround(MapManager map, PlaneId plane)
        {
            if (map == null || map.Bounds == null) return false;
            string prefix = Prefix(plane);
            if (prefix == null) return false;
            Sprite sprite = WorldArtResources.Load(prefix + "地图及其附带立体细节/地图");
            SpriteRenderer ground = map.GetGround(plane);
            if (sprite == null || ground == null || sprite.bounds.size.x <= 0f) return false;
            MapLayoutConfig config;
            if (!Prepared.TryGetValue(map, out config)) config = map.LayoutSettings;
            float tileWidth = Mathf.Max(0.1f, config != null ? config.TileWorldSize : 20f);
            float scale = tileWidth / sprite.bounds.size.x;
            ground.sprite = sprite;
            ground.color = Color.white;
            ground.drawMode = SpriteDrawMode.Tiled;
            ground.tileMode = SpriteTileMode.Continuous;
            ground.transform.rotation = Quaternion.identity;
            ground.transform.localScale = new Vector3(scale, scale, 1f);
            ground.size = map.Bounds.Size / scale;
            // Sprite pivot need not be centered; align its renderer rectangle with the real map.
            Vector2 normalizedPivot = new Vector2(sprite.pivot.x / sprite.rect.width, sprite.pivot.y / sprite.rect.height);
            Vector2 center = map.Bounds.Center + Vector2.Scale(normalizedPivot - Vector2.one * .5f, map.Bounds.Size);
            ground.transform.position = new Vector3(center.x, center.y, 0f);
            ground.sortingOrder = ViewMath.GroundOrder;
            return true;
        }

        public static void PrepareLayout(MapManager map, MapLayoutConfig config, int seed)
        {
            if (map == null) return;
            config = config ?? new MapLayoutConfig();
            Prepared[map] = config;
            PreparePlane(map, PlaneId.Volcano, config, seed);
            PreparePlane(map, PlaneId.Ocean, config, seed ^ 0x2A73);
        }

        private static void PreparePlane(MapManager map, PlaneId plane, MapLayoutConfig config, int seed)
        {
            if (!HasThemeAssets(plane)) return;
            GameObject root = map.GetRoot(plane);
            if (root == null || map.Bounds == null) return;
            Retire(root.transform.Find(ContainerName));
            Retire(root.transform.Find("VolcanoObstacles"));
            Retire(root.transform.Find("BoneDecor"));
            SpriteRenderer ground = map.GetGround(plane);
            // Disable only old obstacle components and their visuals, not arbitrary parents containing ground/terrain.
            Obstacle[] oldObstacles = root.GetComponentsInChildren<Obstacle>(true);
            for (int i = 0; i < oldObstacles.Length; i++)
            {
                Obstacle obstacle = oldObstacles[i];
                obstacle.enabled = false;
                SpriteRenderer[] visuals = obstacle.GetComponentsInChildren<SpriteRenderer>(true);
                for (int j = 0; j < visuals.Length; j++)
                    if (visuals[j] != ground && visuals[j].GetComponent<TerrainGrid>() == null) visuals[j].enabled = false;
            }
            SpriteRenderer[] oldDecor = root.GetComponentsInChildren<SpriteRenderer>(true);
            for (int i = 0; i < oldDecor.Length; i++)
            {
                SpriteRenderer r = oldDecor[i];
                if (r == ground) continue;
                if (r.name.StartsWith("Border", StringComparison.Ordinal) || r.name.StartsWith("Decor", StringComparison.Ordinal)) r.enabled = false;
            }
            var container = new GameObject(ContainerName);
            container.transform.SetParent(root.transform, false);
            Rect bounds = map.Bounds.Rect;
            int layoutSeed = config.Randomize ? (config.Seed != 0 ? config.Seed ^ (int)plane : seed) : 20261202 ^ (int)plane;
            var rng = new System.Random(layoutSeed);
            var occupied = new List<Rect>();
            string prefix = Prefix(plane);
            PlaceGroup(container.transform, bounds, occupied, rng, config, prefix,
                plane == PlaneId.Volcano ? FlatOne : FlatTwo, Mathf.Max(0, config.BoulderCount),
                config.PropMinWidth, config.PropMaxWidth, false, "Flat");
            PlaceGroup(container.transform, bounds, occupied, rng, config, prefix,
                plane == PlaneId.Volcano ? StandingOne : StandingTwo, Mathf.Max(0, config.BoneCount),
                config.StandingMinWidth, config.StandingMaxWidth, true, "Standing");
            var details = new string[5];
            for (int i = 0; i < details.Length; i++)
                details[i] = "地图及其附带立体细节/" + (plane == PlaneId.Volcano ? "地图附带立体细节" : "地图小装饰") + (i + 1);
            PlaceGroup(container.transform, bounds, occupied, rng, config, prefix, details,
                Mathf.Max(0, config.DetailCount), config.DetailMinWidth, config.DetailMaxWidth, true, "Detail");
            ApplyGround(map, plane);
        }

        private static void PlaceGroup(Transform parent, Rect bounds, List<Rect> occupied, System.Random rng,
            MapLayoutConfig config, string prefix, string[] names, int count, float minWidth, float maxWidth,
            bool standing, string group)
        {
            var sprites = new List<Sprite>();
            for (int i = 0; i < names.Length; i++)
            {
                Sprite sprite = WorldArtResources.Load(prefix + names[i]);
                if (sprite != null && sprite.bounds.size.x > 0f && sprite.bounds.size.y > 0f) sprites.Add(sprite);
            }
            if (sprites.Count == 0) return;
            float min = Mathf.Max(.05f, Mathf.Min(minWidth, maxWidth));
            float max = Mathf.Max(min, Mathf.Max(minWidth, maxWidth));
            for (int i = 0; i < count; i++)
            {
                Sprite sprite = sprites[rng.Next(sprites.Count)];
                float width = Mathf.Lerp(min, max, (float)rng.NextDouble());
                float height = width * sprite.bounds.size.y / sprite.bounds.size.x;
                Rect visual;
                if (!VolcanoBoulders.TryPlace(bounds, rng, width, height, config, occupied, out visual)) continue;
                occupied.Add(visual);
                var item = new GameObject(group + "_" + i + "_" + sprite.name);
                item.transform.SetParent(parent, false);
                item.transform.position = new Vector3(visual.center.x, standing ? visual.yMin : visual.center.y, 0f);
                float depth = standing ? Mathf.Max(.05f, height * Mathf.Clamp(config.BoneGroundDepthRatio, .01f, 1f)) : height;
                var obstacle = item.AddComponent<Obstacle>();
                obstacle.Configure(ObstacleKind.Solid, ObstacleShape.Box, .5f, new Vector2(width, depth));
                // Move the independent ground collider to the bottom footprint for standing art.
                if (standing) item.transform.position += new Vector3(0f, depth * .5f, 0f);
                var art = new GameObject("Art");
                art.transform.SetParent(item.transform, false);
                if (standing) art.transform.localPosition = new Vector3((sprite.pivot.x / sprite.rect.width - .5f) * width, -depth * .5f, 0f);
                else
                {
                    float px = sprite.pivot.x / sprite.rect.width - .5f;
                    float py = sprite.pivot.y / sprite.rect.height - .5f;
                    art.transform.localPosition = new Vector3(px * width, py * height, 0f);
                }
                float scale = width / sprite.bounds.size.x;
                art.transform.localScale = new Vector3(scale, scale, 1f);
                var renderer = art.AddComponent<SpriteRenderer>();
                renderer.sprite = sprite; renderer.color = Color.white;
                renderer.sortingOrder = standing ? ViewMath.ObstacleOrder : ViewMath.GroundOrder + 2;
                if (standing) art.AddComponent<StandUpSprite>();
            }
        }

        private static void Retire(Transform old)
        {
            if (old == null) return;
            old.gameObject.SetActive(false);
            old.name = "Retired_" + old.name;
            if (Application.isPlaying) UnityEngine.Object.Destroy(old.gameObject);
            else UnityEngine.Object.DestroyImmediate(old.gameObject);
        }
    }
}
