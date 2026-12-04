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
        private enum PropKind { LargeStanding, SmallStanding, SmallFlat, LargeFlat }

        private sealed class PropDefinition
        {
            public readonly string Id, Path;
            public readonly PropKind Kind;
            public readonly Func<MapLayoutConfig, int> Count;

            public PropDefinition(string id, string path, PropKind kind, Func<MapLayoutConfig, int> count)
            {
                Id = id;
                Path = path;
                Kind = kind;
                Count = count;
            }
        }

        private static readonly PropDefinition[] Props =
        {
            new PropDefinition("1-01", "1世界/地图装饰（立体）/龙骨3", PropKind.LargeStanding, c => c.VolcanoLargeStandingCount),
            new PropDefinition("1-02", "1世界/地图及其附带立体细节/地图附带立体细节5", PropKind.SmallStanding, c => c.World1Prop02Count),
            new PropDefinition("1-03", "1世界/地图及其附带立体细节/地图附带立体细节1", PropKind.SmallStanding, c => c.World1Prop03Count),
            new PropDefinition("1-04", "1世界/地图及其附带立体细节/地图附带立体细节2", PropKind.SmallStanding, c => c.World1Prop04Count),
            new PropDefinition("1-05", "1世界/地图及其附带立体细节/地图附带立体细节3", PropKind.SmallStanding, c => c.World1Prop05Count),
            new PropDefinition("1-06", "1世界/地图及其附带立体细节/地图附带立体细节4", PropKind.SmallStanding, c => c.World1Prop06Count),
            new PropDefinition("1-07", "1世界/地图装饰（平面）/随机地图装饰4", PropKind.SmallFlat, c => c.World1Prop07Count),
            new PropDefinition("1-08", "1世界/地图装饰（平面）/随机地图装饰1", PropKind.SmallFlat, c => c.World1Prop08Count),
            new PropDefinition("1-09", "1世界/地图装饰（平面）/随机地图装饰2", PropKind.SmallFlat, c => c.World1Prop09Count),
            new PropDefinition("1-10", "1世界/地图装饰（平面）/随机地图装饰3", PropKind.SmallFlat, c => c.World1Prop10Count),
            new PropDefinition("1-11", "1世界/地图装饰（平面）/龙骨2", PropKind.LargeFlat, c => c.World1Prop11Count),
            new PropDefinition("1-12", "1世界/地图装饰（平面）/龙骨1", PropKind.LargeFlat, c => c.World1Prop12Count),
            new PropDefinition("2-01", "2世界/地图装饰（立体）/地图装饰中", PropKind.LargeStanding, c => c.World2Prop01Count),
            new PropDefinition("2-02", "2世界/地图装饰（立体）/地图装饰大", PropKind.LargeStanding, c => c.World2Prop02Count),
            new PropDefinition("2-03", "2世界/地图装饰（立体）/地图装饰小", PropKind.LargeStanding, c => c.World2Prop03Count),
            new PropDefinition("2-04", "2世界/地图及其附带立体细节/地图小装饰5", PropKind.SmallStanding, c => c.World2Prop04Count),
            new PropDefinition("2-05", "2世界/地图及其附带立体细节/地图小装饰1", PropKind.SmallStanding, c => c.World2Prop05Count),
            new PropDefinition("2-06", "2世界/地图及其附带立体细节/地图小装饰2", PropKind.SmallStanding, c => c.World2Prop06Count),
            new PropDefinition("2-07", "2世界/地图及其附带立体细节/地图小装饰3", PropKind.SmallStanding, c => c.World2Prop07Count),
            new PropDefinition("2-08", "2世界/地图及其附带立体细节/地图小装饰4", PropKind.SmallStanding, c => c.World2Prop08Count),
            new PropDefinition("2-09", "2世界/地图装饰（平面）/7", PropKind.SmallFlat, c => c.World2Prop09Count),
            new PropDefinition("2-10", "2世界/地图装饰（平面）/1", PropKind.SmallFlat, c => c.World2Prop10Count),
            new PropDefinition("2-11", "2世界/地图装饰（平面）/2", PropKind.SmallFlat, c => c.World2Prop11Count),
            new PropDefinition("2-12", "2世界/地图装饰（平面）/3", PropKind.SmallFlat, c => c.World2Prop12Count),
            new PropDefinition("2-13", "2世界/地图装饰（平面）/4", PropKind.SmallFlat, c => c.World2Prop13Count),
            new PropDefinition("2-14", "2世界/地图装饰（平面）/5", PropKind.SmallFlat, c => c.World2Prop14Count),
            new PropDefinition("2-15", "2世界/地图装饰（平面）/6", PropKind.SmallFlat, c => c.World2Prop15Count),
        };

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

        internal static Transform FindPropsContainer(Transform root) => root.Find(ContainerName);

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
            bool hasTheme = HasThemeAssets(plane);
            if (!hasTheme) return;
            GameObject root = map.GetRoot(plane);
            if (root == null || map.Bounds == null) return;
            Retire(FindPropsContainer(root.transform));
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
            ApplyGround(map, plane);
            var container = new GameObject(ContainerName);
            container.transform.SetParent(root.transform, false);
            Rect bounds = map.Bounds.Rect;
            int layoutSeed = config.Randomize ? (config.Seed != 0 ? config.Seed ^ (int)plane : seed) : 20261202 ^ (int)plane;
            var rng = new System.Random(layoutSeed);
            var occupied = new List<Rect>();
            // Place large footprints first so small decorations cannot consume their space.
            PropKind[] order = { PropKind.LargeFlat, PropKind.LargeStanding, PropKind.SmallFlat, PropKind.SmallStanding };
            foreach (PropKind kind in order)
            {
                foreach (PropDefinition prop in Props)
                {
                    if (prop.Kind != kind || !prop.Path.StartsWith(Prefix(plane), StringComparison.Ordinal)) continue;
                    PlaceProp(container.transform, bounds, occupied, rng, config, prop);
                }
            }
        }

        private static void PlaceProp(Transform parent, Rect bounds, List<Rect> occupied, System.Random rng,
            MapLayoutConfig config, PropDefinition prop)
        {
            int count = Mathf.Max(0, prop.Count(config));
            if (count == 0) return;
            Sprite sprite = WorldArtResources.Load(prop.Path);
            if (sprite == null)
            {
                Debug.LogWarning("[Turn] 缺少地图素材 " + prop.Id + ": " + prop.Path);
                return;
            }
            bool standing = prop.Kind == PropKind.LargeStanding || prop.Kind == PropKind.SmallStanding;
            bool solid = prop.Kind != PropKind.SmallStanding;
            Vector2 widths;
            switch (prop.Kind)
            {
                case PropKind.LargeStanding: widths = new Vector2(config.StandingMinWidth, config.StandingMaxWidth); break;
                case PropKind.SmallStanding: widths = new Vector2(config.DetailMinWidth, config.DetailMaxWidth); break;
                case PropKind.LargeFlat: widths = new Vector2(config.LargeFlatMinWidth, config.LargeFlatMaxWidth); break;
                default: widths = new Vector2(config.PropMinWidth, config.PropMaxWidth); break;
            }
            float min = Mathf.Max(.05f, Mathf.Min(widths.x, widths.y));
            float max = Mathf.Max(min, Mathf.Max(widths.x, widths.y));
            WorldPropMask mask = WorldPropMask.Load(sprite);
            int placed = 0;
            for (int i = 0; i < count; i++)
            {
                float width = Mathf.Lerp(min, max, (float)rng.NextDouble());
                float height = width * sprite.bounds.size.y / sprite.bounds.size.x;
                Rect visual;
                if (!VolcanoBoulders.TryPlace(bounds, rng, width, height, config, occupied, out visual)) continue;
                occupied.Add(visual);
                var item = new GameObject(prop.Id + "_" + (i + 1) + "_" + sprite.name);
                item.transform.SetParent(parent, false);
                float depth = standing ? Mathf.Max(.05f, height * Mathf.Clamp(config.BoneGroundDepthRatio, .01f, 1f)) : height;
                item.transform.position = new Vector3(visual.center.x, standing ? visual.yMin + depth * .5f : visual.center.y, 0f);
                if (solid)
                {
                    var obstacle = item.AddComponent<Obstacle>();
                    if (standing)
                        obstacle.Configure(ObstacleKind.Solid, ObstacleShape.Box, .5f, new Vector2(width, depth));
                    else
                    {
                        // Grid's scale is its world width. Keep art scale independent of collision scale.
                        item.transform.localScale = new Vector3(width, width, 1f);
                        obstacle.ConfigureGrid(ObstacleKind.Solid, mask.Cells, mask.Columns, mask.Rows);
                    }
                }
                var art = new GameObject("Art");
                art.transform.SetParent(item.transform, false);
                Vector2 pivot = new Vector2(sprite.pivot.x / sprite.rect.width - .5f, sprite.pivot.y / sprite.rect.height - .5f);
                art.transform.position = new Vector3(visual.center.x + pivot.x * width,
                    (standing ? visual.yMin : visual.center.y) + (standing ? 0f : pivot.y * height), 0f);
                float scale = width / sprite.bounds.size.x;
                art.transform.localScale = new Vector3(scale / item.transform.localScale.x, scale / item.transform.localScale.y, 1f);
                var renderer = art.AddComponent<SpriteRenderer>();
                renderer.sprite = sprite;
                renderer.sortingOrder = standing ? ViewMath.ObstacleOrder : ViewMath.GroundOrder + 2;
                if (standing)
                {
                    art.AddComponent<StandUpSprite>();
                    art.AddComponent<StandingObstacleFade>().Configure(renderer, mask, config.OccludedStandingOpacity);
                }
                placed++;
            }
            if (placed < count)
                Debug.LogWarning("[Turn] " + prop.Id + " 摆放 " + placed + "/" + count + "，请检查地图大小、间距和出生安全区。");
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
