using System.Collections.Generic;
using Turn.Core;
using UnityEngine;

namespace Turn.View
{
    /// <summary>世界根节点下的拼接边框（或旧三层立牌）。只生成 Sprite，不注册障碍、碰撞或刷怪数据。</summary>
    [DefaultExecutionOrder(190)] // 相机更新后、立牌姿态更新前重建，避免预览改变宽度时出现平铺的一帧。
    [DisallowMultipleComponent]
    public sealed class MapBorderView : MonoBehaviour
    {
        // 原文件名的世界编号与画面不同，这里按用户确认的外观分组：蘑菇=世界1，树干=世界2。
        private static readonly string[][] Paths =
        {
            new[] { "MapBorders/World2/MushroomTallA", "MapBorders/World2/MushroomTallB", "MapBorders/World2/MushroomBase" },
            new[] { "MapBorders/World1/Trunk", "MapBorders/World1/Stump" },
        };
        private readonly GameObject[] _roots = new GameObject[2];
        private readonly Sprite[][] _art = new Sprite[2][];
        private readonly Sprite[][] _strips = new Sprite[2][];
        private readonly List<Sprite> _ownedSprites = new List<Sprite>();
        private readonly List<Sprite> _stripSprites = new List<Sprite>();
        private ITurnContext _ctx;
        private MapManager _map;
        private CameraFollow _camera;
        private MapBorderConfig _settings;
        private float _padding = -1f;
        private float _coverage = -1f;
        private Rect _bounds;

        public void Bind(ITurnContext ctx, MapManager map, CameraFollow camera, MapBorderConfig settings)
        {
            Unbind();
            _ctx = ctx; _map = map; _camera = camera;
            _settings = MapBorderConfig.Snapshot(settings);
            if (ctx == null || map == null || camera == null) return;
            ctx.Events.Subscribe<PlaneSwitchedEvent>(OnPlaneSwitched);
            Rebuild();
        }

        public void Unbind()
        {
            if (_ctx != null) _ctx.Events.Unsubscribe<PlaneSwitchedEvent>(OnPlaneSwitched);
            ClearRoots();
            if (_camera != null) _camera.SetBoundaryBackdrop(null);
            for (int i = 0; i < _ownedSprites.Count; i++) Retire(_ownedSprites[i]);
            _ownedSprites.Clear(); _art[0] = _art[1] = null;
            _strips[0] = _strips[1] = null;
            _ctx = null; _map = null; _camera = null; _settings = null; _padding = _coverage = -1f;
        }

        private void OnDestroy() => Unbind();
        private void OnDisable()
        {
            for (int i = 0; i < _roots.Length; i++) if (_roots[i] != null) _roots[i].SetActive(false);
            if (_camera != null) _camera.SetBoundaryBackdrop(null);
        }
        private void OnEnable()
        {
            for (int i = 0; i < _roots.Length; i++) if (_roots[i] != null) _roots[i].SetActive(true);
            ApplyBackdrop();
        }

        private void LateUpdate()
        {
            if (_ctx == null || _map == null || _map.Bounds == null || _camera == null) return;
            // F1 投影参数和窗口宽高比变化时也重新计算覆盖范围；角色移动不触发重建。
            if (!Mathf.Approximately(_padding, _camera.VisualEdgePadding) || _bounds != _map.Bounds.Rect ||
                !Mathf.Approximately(_coverage, _camera.BoundaryArtPadding(_map.Bounds.Rect))) Rebuild();
        }

        private void Rebuild()
        {
            ClearRoots();
            if (_map == null || _map.Bounds == null || _camera == null || _settings == null) return;
            _padding = _camera.VisualEdgePadding; _bounds = _map.Bounds.Rect;
            _coverage = _camera.BoundaryArtPadding(_bounds);
            if (_settings.Enabled && (_padding > 0f || (_settings.UseStripArt && _coverage > 0f)))
            {
                BuildPlane(0, PlaneId.Volcano);
                BuildPlane(1, PlaneId.Ocean);
            }
            ApplyBackdrop();
        }

        private void BuildPlane(int world, PlaneId plane)
        {
            GameObject parent = _map.GetRoot(plane);
            if (parent == null) return;
            if (_settings.UseStripArt && BuildStrips(world, plane, parent.transform)) return;
            Sprite[] art = LoadArt(world);
            if (art == null) return; // 缺图时保留原黑边，不留下半套边缘。
            var aspects = new float[art.Length];
            for (int i = 0; i < art.Length; i++) aspects[i] = art[i].rect.width / art[i].rect.height;
            var pieces = MapBorderLayout.Build(_map.Bounds.ToData(), plane, _padding, _settings, aspects, Mathf.Max(.2f, Mathf.Cos(CameraRig.Pitch * Mathf.Deg2Rad)));
            if (pieces.Count == 0) return;
            var container = new GameObject("MapEdgeArt_B");
            container.transform.SetParent(parent.transform, false);
            _roots[world] = container;
            string[] layerNames = { "Far", "Middle", "Near" };
            var layers = new Transform[3];
            for (int i = 0; i < layers.Length; i++)
            {
                var go = new GameObject(layerNames[i]); go.transform.SetParent(container.transform, false); layers[i] = go.transform;
            }
            foreach (var piece in pieces)
            {
                Sprite sprite = art[piece.Art];
                var foot = new GameObject((piece.Corner ? "Corner_" : "MapEdge_") + piece.Side);
                foot.transform.SetParent(layers[piece.Layer], false);
                foot.transform.position = ViewMath.ToWorld(piece.Foot);
                var body = new GameObject("Art"); body.transform.SetParent(foot.transform, false);
                float scale = piece.Width / sprite.bounds.size.x;
                body.transform.localScale = new Vector3(scale, scale, 1f);
                var renderer = body.AddComponent<SpriteRenderer>();
                renderer.sprite = sprite; renderer.flipX = piece.Flip;
                float brightness = _settings.Layer(piece.Layer).Brightness;
                renderer.color = new Color(brightness, brightness, brightness, 1f);
                renderer.sortingOrder = ViewMath.DecorOrder - 3 + piece.Layer;
                // 远、中层固定排在角色后；近层和实体使用同一套脚底景深排序。
                body.AddComponent<StandUpSprite>().ConfigureDepthSort(piece.Layer == 2);
                // 边缘始终保持原图透明度，不因玩家接触或遮挡而淡化。
                if (_settings.ShadowOpacity > 0f) AddShadow(foot.transform, sprite, piece, scale);
            }
        }

        private bool BuildStrips(int world, PlaneId plane, Transform parent)
        {
            if (_strips[world] == null)
            {
                string folder = "MapBorders/Precomposed/World" + (world + 1) + "/";
                string[] names = world == 0 ? new[] { "Horizontal", "Vertical", "Corner" }
                    : new[] { "Horizontal", "Vertical", "Corner", "HorizontalB" };
                var loaded = new Sprite[names.Length];
                for (int i = 0; i < names.Length; i++)
                {
                    loaded[i] = WorldArtResources.Load(folder + names[i]);
                    if (loaded[i] == null)
                    { Debug.LogWarning("[Turn] 拼接边缘缺图：" + folder + names[i] + "，回退原三层立牌。", this); return false; }
                }
                _strips[world] = loaded;
            }
            var pieces = MapBorderLayout.BuildStrips(_map.Bounds.ToData(), plane, _coverage, _settings);
            if (pieces.Count == 0) return false;
            var container = new GameObject("MapEdgeStrips");
            container.transform.SetParent(parent, false); _roots[world] = container;
            Rect fill = _bounds;
            foreach (var piece in pieces)
            {
                fill = Rect.MinMaxRect(Mathf.Min(fill.xMin, piece.Center.X - piece.Width * .5f),
                    Mathf.Min(fill.yMin, piece.Center.Y - piece.Height * .5f),
                    Mathf.Max(fill.xMax, piece.Center.X + piece.Width * .5f),
                    Mathf.Max(fill.yMax, piece.Center.Y + piece.Height * .5f));
                Sprite original = _strips[world][piece.Art];
                Rect rect = original.rect;
                rect.width *= piece.CropX; rect.height *= piece.CropY;
                // 使用原纹理 UV 裁短末片；不改 PNG、不拉伸纹理，也不依赖原导入轴心。
                Sprite sprite = Sprite.Create(original.texture, rect, new Vector2(.5f, .5f), original.pixelsPerUnit, 0, SpriteMeshType.FullRect);
                sprite.name = original.name + "_Strip"; _stripSprites.Add(sprite);
                var go = new GameObject(piece.Art == 2 ? "Corner" : piece.Art == 1 ? "Vertical" : "Horizontal");
                go.transform.SetParent(container.transform, false);
                go.transform.position = ViewMath.ToWorld(piece.Center);
                go.transform.localScale = new Vector3(piece.Width / sprite.bounds.size.x, piece.Height / sprite.bounds.size.y, 1f);
                var renderer = go.AddComponent<SpriteRenderer>(); renderer.sprite = sprite;
                renderer.flipX = piece.FlipX; renderer.flipY = piece.FlipY;
                // 整条图已带地面背景与阴影，平铺在地图平面，不再添加立牌旋转或重复接触阴影。
                renderer.sortingOrder = ViewMath.DecorOrder + (piece.Art == 2 ? 1 : 0);
            }
            AddGroundExtension(container.transform, plane, fill);
            return true;
        }

        private void AddGroundExtension(Transform parent, PlaneId plane, Rect fill)
        {
            SpriteRenderer source = _map.GetGround(plane);
            if (source == null || source.sprite == null) return;
            Sprite sprite = source.sprite;
            Vector3 scale = source.transform.lossyScale;
            float tileWidth = sprite.bounds.size.x * Mathf.Abs(scale.x);
            float tileHeight = sprite.bounds.size.y * Mathf.Abs(scale.y);
            if (tileWidth <= .001f || tileHeight <= .001f) return;
            // 与原地图共用平铺起点，只向外截取完整 / 部分格。纹理相位保持一致，接缝处不会跳图。
            Vector2 origin = source.bounds.min;
            Vector2 min = new Vector2(origin.x + Mathf.Floor((fill.xMin - origin.x) / tileWidth) * tileWidth,
                origin.y + Mathf.Floor((fill.yMin - origin.y) / tileHeight) * tileHeight);
            Vector2 max = new Vector2(origin.x + Mathf.Ceil((fill.xMax - origin.x) / tileWidth) * tileWidth,
                origin.y + Mathf.Ceil((fill.yMax - origin.y) / tileHeight) * tileHeight);
            Vector2 size = max - min;
            Vector2 pivot = new Vector2(sprite.pivot.x / sprite.rect.width, sprite.pivot.y / sprite.rect.height);
            var go = new GameObject("GroundSeamFill"); go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(min.x + size.x * pivot.x, min.y + size.y * pivot.y, source.transform.position.z);
            go.transform.localScale = new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), 1f);
            var renderer = go.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite; renderer.color = source.color;
            renderer.flipX = source.flipX; renderer.flipY = source.flipY;
            renderer.drawMode = SpriteDrawMode.Tiled; renderer.tileMode = SpriteTileMode.Continuous;
            renderer.size = new Vector2(size.x / Mathf.Abs(scale.x), size.y / Mathf.Abs(scale.y));
            renderer.sortingLayerID = source.sortingLayerID;
            renderer.sortingOrder = Mathf.Min(source.sortingOrder, ViewMath.GroundOrder) - 1;
            if (source.sharedMaterial != null) renderer.sharedMaterial = source.sharedMaterial;
        }

        private void AddShadow(Transform foot, Sprite sprite, MapBorderPiece piece, float scale)
        {
            var shadow = new GameObject("ContactShadow"); shadow.transform.SetParent(foot, false);
            shadow.transform.localPosition = new Vector3(piece.Side == MapBorderSide.Left ? .15f : -.15f, -.12f, 0f);
            shadow.transform.localScale = new Vector3(scale, _settings.ShadowDepth / sprite.bounds.size.y, 1f);
            // 根部朝边界外伸展，投影不依赖角色时钟、不生成碰撞。
            var renderer = shadow.AddComponent<SpriteRenderer>(); renderer.sprite = sprite; renderer.flipX = piece.Flip;
            renderer.color = new Color(0f, 0f, 0f, _settings.ShadowOpacity * _settings.Layer(piece.Layer).Brightness);
            renderer.sortingOrder = ViewMath.DecorOrder - 4;
        }

        private Sprite[] LoadArt(int world)
        {
            if (_art[world] != null) return _art[world];
            var sprites = new Sprite[Paths[world].Length];
            for (int i = 0; i < sprites.Length; i++)
            {
                sprites[i] = WorldArtResources.Load(Paths[world][i]);
                if (sprites[i] == null)
                {
                    Debug.LogWarning("[Turn] 地图边缘缺少素材：" + Paths[world][i] + "，该世界沿用原黑边。", this);
                    return null;
                }
            }
            for (int i = 0; i < sprites.Length; i++)
            {
                Sprite source = sprites[i];
                // 同时兼容首次导入前 Texture 的中心轴回退。只创建运行时 Sprite，不改源图。
                if (Mathf.Abs(source.pivot.y) > .01f || Mathf.Abs(source.pivot.x / source.rect.width - .5f) > .001f)
                {
                    source = Sprite.Create(source.texture, source.rect, new Vector2(.5f, 0f), source.pixelsPerUnit, 0, SpriteMeshType.FullRect);
                    source.name = "MapEdge_" + i; _ownedSprites.Add(source);
                }
                sprites[i] = source;
            }
            _art[world] = sprites;
            return sprites;
        }

        private void OnPlaneSwitched(PlaneSwitchedEvent evt) => ApplyBackdrop();
        private void ApplyBackdrop()
        {
            if (_camera == null) return;
            int world = _ctx != null && _ctx.Plane.Active == PlaneId.Volcano ? 0
                : _ctx != null && _ctx.Plane.Active == PlaneId.Ocean ? 1 : -1;
            if (!isActiveAndEnabled || _settings == null || !_settings.Enabled || world < 0 || _roots[world] == null)
            { _camera.SetBoundaryBackdrop(null); return; }
            _camera.SetBoundaryBackdrop(world == 0
                ? new Color(_settings.World1Red, _settings.World1Green, _settings.World1Blue, 1f)
                : new Color(_settings.World2Red, _settings.World2Green, _settings.World2Blue, 1f));
        }

        private void ClearRoots()
        {
            for (int i = 0; i < _roots.Length; i++)
            {
                if (_roots[i] == null) continue;
                _roots[i].SetActive(false); Retire(_roots[i]); _roots[i] = null;
            }
            for (int i = 0; i < _stripSprites.Count; i++) Retire(_stripSprites[i]);
            _stripSprites.Clear();
        }
        private static void Retire(Object item)
        { if (item == null) return; if (Application.isPlaying) Destroy(item); else DestroyImmediate(item); }
    }
}
