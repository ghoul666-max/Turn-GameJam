using System;
using System.Collections.Generic;
using Turn.Core;
using UnityEngine;
using UnityEngine.UI;

namespace Turn.View
{
    [Serializable]
    public sealed class EdgeIndicatorSettings
    {
        public bool enabled = true;
        [Range(40f, 120f)] public float diameter = 72f;
        [Range(8f, 80f)] public float margin = 16f;
        [Range(4f, 48f)] public float spacing = 12f;
        [Range(1f, 30f)] public float smoothSpeed = 12f;
        [Range(1f, 20f)] public float fadeSpeed = 8f;
        public EdgeIndicatorSettings Clone() => (EdgeIndicatorSettings)MemberwiseClone();
    }

    /// <summary>只读战斗状态的屏幕边缘纸片徽章；不改锚点、怪物位置或任何模拟数据。</summary>
    [DefaultExecutionOrder(300)]
    [DisallowMultipleComponent]
    public sealed class EdgeIndicatorHud : MonoBehaviour
    {
        [SerializeField] private EdgeIndicatorSettings settings = new EdgeIndicatorSettings();
        public EdgeIndicatorSettings Settings => settings;
        public static EdgeIndicatorSettings Preview { get; set; }
        private EdgeIndicatorSettings _applied;
        private ITurnContext _ctx;
        private Camera _camera;
        private PaperHud _hud;
        private RectTransform _canvas;
        private Canvas _uiCanvas;
        private Camera UiCamera => _uiCanvas != null && _uiCanvas.renderMode != RenderMode.ScreenSpaceOverlay ? _uiCanvas.worldCamera : null;
        private readonly Dictionary<int, Badge> _badges = new Dictionary<int, Badge>();
        private readonly List<Rect> _blocked = new List<Rect>();
        private readonly List<int> _stale = new List<int>();
        private Rect _rail;

        private sealed class Badge
        {
            public RectTransform Root, Arrow;
            public Image Face, Accent, Icon;
            public Text Label;
            public CanvasGroup Fade;
            public bool Seen, Positioned, Anchor;
            public int BossId;
            public float Along;
        }

        public void Bind(ITurnContext ctx, Camera camera, PaperHud hud)
        {
            Unbind(); _ctx = ctx; _camera = camera; _hud = hud;
            var file = TurnTuningStore.Load();
            _applied = (file != null && file.useTuning ? file.values?.edgeIndicators : null)?.Clone() ?? settings.Clone();
            if (_canvas != null) _canvas.gameObject.SetActive(ctx != null);
        }

        public void Unbind()
        {
            _ctx = null; _camera = null; _hud = null;
            foreach (var pair in _badges) if (pair.Value.Root != null) Retire(pair.Value.Root.gameObject);
            _badges.Clear();
            if (_canvas != null) _canvas.gameObject.SetActive(false);
        }

        private void OnDestroy() => Unbind();
        private void OnDisable() { if (_canvas != null) _canvas.gameObject.SetActive(false); }

        private void EnsureCanvas()
        {
            if (_canvas != null) return;
            var go = new GameObject("EdgeIndicatorCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            go.transform.SetParent(transform, false);
            var canvas = go.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _uiCanvas = canvas;
            canvas.sortingOrder = -3; // 纸片 HUD 下方，暂停 / 升级 / 结算页面下方。
            var scaler = go.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(PaperUI.RefW, PaperUI.RefH);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            _canvas = (RectTransform)go.transform;
            // 首次创建时先落实画布中心与缩放，否则首帧投影会使用尚未布局的 Transform。
            Canvas.ForceUpdateCanvases();
        }

        private void LateUpdate()
        {
            EdgeIndicatorSettings s = Preview ?? _applied ?? settings;
            bool visible = _ctx != null && _camera != null && s.enabled &&
                (_hud == null || _hud.isActiveAndEnabled) && _ctx.Session.Phase == RunPhase.Playing && _ctx.Player.State.Alive;
            if (!visible) { if (_canvas != null) _canvas.gameObject.SetActive(false); return; }
            EnsureCanvas(); _canvas.gameObject.SetActive(true);
            if (_canvas.rect.width <= 1f || _canvas.rect.height <= 1f) return;
            float diameter = Mathf.Clamp(s.diameter, 40f, 120f);
            float extent = diameter * (64f / 72f);
            float margin = Mathf.Clamp(s.margin, 8f, 80f) + extent;
            // Screen.safeArea 同时照顾窄屏与移动设备缺口；屏幕坐标转换为画布坐标。
            Rect safe = Screen.safeArea;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvas, safe.min, UiCamera, out Vector2 min);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvas, safe.max, UiCamera, out Vector2 max);
            Rect oldRail = _rail;
            _rail = Rect.MinMaxRect(min.x + margin, min.y + margin, max.x - margin, max.y - margin);
            if (_rail != oldRail) foreach (var pair in _badges) pair.Value.Positioned = false;
            if (_rail.width <= 1f || _rail.height <= 1f) { _canvas.gameObject.SetActive(false); return; }
            _blocked.Clear(); _hud?.CollectIndicatorObstacles(_blocked, _canvas);
            foreach (var pair in _badges) pair.Value.Seen = false;
            // Boss 优先占位，空间锚沿同一条边避让；所有目标均使用稳定实体 ID。
            var monsters = _ctx.Monsters.Active;
            for (int i = 0; i < monsters.Count; i++)
            {
                MonsterEntity m = monsters[i];
                if (m.Alive && m.BossId > 0) Refresh(m.Id, m.Position, false, m, s, diameter, extent);
            }
            var sub = _ctx.SubWeapons;
            if (sub.Kind == SubWeaponKind.SpaceAnchor && sub.Anchors.Count > 0)
                Refresh(-1, sub.Anchors[sub.Anchors.Count - 1], true, null, s, diameter, extent);
            _stale.Clear();
            foreach (var pair in _badges) if (!pair.Value.Seen) _stale.Add(pair.Key);
            for (int i = 0; i < _stale.Count; i++)
            {
                Badge badge = _badges[_stale[i]]; Retire(badge.Root.gameObject); _badges.Remove(_stale[i]);
            }
        }

        private void Refresh(int id, Vec2 target, bool anchor, MonsterEntity monster, EdgeIndicatorSettings s, float diameter, float extent)
        {
            Vector3 screen = _camera.WorldToScreenPoint(ViewMath.ToWorld(target));
            Rect viewport = _camera.pixelRect;
            bool onScreen = screen.z > 0f && viewport.Contains(new Vector2(screen.x, screen.y));
            if (!_badges.TryGetValue(id, out Badge badge))
            {
                if (onScreen) return;
                badge = Create(anchor, monster); _badges.Add(id, badge);
            }
            badge.Seen = true;
            badge.Fade.alpha = Mathf.MoveTowards(badge.Fade.alpha, onScreen ? 0f : 1f,
                Mathf.Clamp(s.fadeSpeed, 1f, 20f) * Time.unscaledDeltaTime);
            if (badge.Fade.alpha <= 0f) { badge.Root.gameObject.SetActive(false); badge.Positioned = false; return; }
            badge.Root.gameObject.SetActive(true);
            SetSize(badge, diameter);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvas, screen, UiCamera, out Vector2 localTarget);
            Vector2 direction = localTarget - _rail.center;
            if (screen.z <= 0f) direction = -direction;
            if (direction.sqrMagnitude < .001f) direction = Vector2.up;
            float wanted = Perimeter(Project(_rail, direction), _rail);
            float length = 2f * (_rail.width + _rail.height);
            float selected = wanted;
            bool found = false;
            float step = Mathf.Max(8f, diameter * .25f);
            int limit = Mathf.CeilToInt(length / step) * 2 + 1;
            for (int i = 0; i < limit; i++)
            {
                float offset = ((i + 1) / 2) * step * (i % 2 == 0 ? -1f : 1f);
                float candidate = Mathf.Repeat(wanted + offset, length);
                if (Blocked(At(candidate, _rail), extent, s.spacing)) continue;
                selected = candidate; found = true; break;
            }
            if (!found) { badge.Root.gameObject.SetActive(false); badge.Positioned = false; return; }
            if (!badge.Positioned) { badge.Along = selected; badge.Positioned = true; }
            float delta = Mathf.Repeat(selected - badge.Along + length * .5f, length) - length * .5f;
            badge.Along = Mathf.Repeat(badge.Along + delta * (1f - Mathf.Exp(-Mathf.Clamp(s.smoothSpeed, 1f, 30f) * Time.unscaledDeltaTime)), length);
            Vector2 position = At(badge.Along, _rail);
            if (Blocked(position, extent, s.spacing)) { badge.Along = selected; position = At(selected, _rail); }
            badge.Root.anchoredPosition = position;
            // 沿矩形边缘转弯，不能用直线插值抄过画面中央。
            Vector2 pointing = screen.z > 0f ? localTarget - position : direction;
            if (pointing.sqrMagnitude < .001f) pointing = direction;
            pointing.Normalize();
            badge.Arrow.anchoredPosition = pointing * 47f;
            badge.Arrow.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(pointing.y, pointing.x) * Mathf.Rad2Deg - 90f);
            // 向下指时把名称放到圆圈上方，避免方向三角压住文字。
            badge.Label.rectTransform.anchoredPosition = new Vector2(-12f, pointing.y < -.35f ? 27f : -75f);
            _blocked.Add(Rect.MinMaxRect(position.x - extent, position.y - extent, position.x + extent, position.y + extent));
        }

        private bool Blocked(Vector2 point, float extent, float spacing)
        {
            float radius = extent + Mathf.Clamp(spacing, 4f, 48f) * .5f;
            Rect area = Rect.MinMaxRect(point.x - radius, point.y - radius, point.x + radius, point.y + radius);
            for (int i = 0; i < _blocked.Count; i++) if (area.Overlaps(_blocked[i])) return true;
            return false;
        }

        private Badge Create(bool anchor, MonsterEntity monster)
        {
            Color accent = anchor ? PaperUI.Purple : PaperUI.Hex("A5353B");
            var root = PaperUI.Node(anchor ? "LatestSpaceAnchor" : "Boss_" + monster.Id, _canvas);
            root.anchorMin = root.anchorMax = root.pivot = Vector2.one * .5f;
            var badge = new Badge { Root = root, Anchor = anchor, BossId = anchor ? 0 : monster.BossId };
            badge.Fade = root.gameObject.AddComponent<CanvasGroup>(); badge.Fade.alpha = 0f;
            badge.Fade.blocksRaycasts = false; badge.Fade.interactable = false;
            PaperUI.Img(root, "Shadow", PaperUI.Prim("circle_fill"), PaperUI.Kraft, 2, 4, 72, 72);
            badge.Face = PaperUI.Img(root, "Paper", PaperUI.Prim("circle_fill"), PaperUI.Paper, 0, 0, 72, 72);
            PaperUI.Img(root, "Outline", PaperUI.Prim("circle_line"), PaperUI.Ink, 0, 0, 72, 72);
            badge.Accent = PaperUI.Img(root, "Accent", PaperUI.Prim("circle_line"), accent, 5, 5, 62, 62);
            Sprite icon = anchor ? PaperUI.UI("Subs/SpaceAnchor") : null;
            if (!anchor)
            {
                Sprite[] frames = WorldMonsterArt.BodyFrames(monster.Form, monster.Kind, monster.Rank, monster.BossId);
                if (frames != null && frames.Length > 0) icon = frames[0];
            }
            badge.Icon = PaperUI.Img(root, "TargetIcon", icon, Color.white, 13, 13, 46, 46);
            badge.Icon.preserveAspect = true; badge.Icon.enabled = icon != null;
            badge.Label = PaperUI.Txt(root, "Label", anchor ? "空间锚" : "Boss " + monster.BossId,
                15, accent, false, TextAnchor.MiddleCenter, -12, 75, 96, 24);
            badge.Arrow = PaperUI.Node("Direction", root);
            badge.Arrow.anchorMin = badge.Arrow.anchorMax = badge.Arrow.pivot = Vector2.one * .5f;
            badge.Arrow.sizeDelta = new Vector2(20, 19);
            var outline = badge.Arrow.gameObject.AddComponent<EdgeIndicatorTriangle>(); outline.color = PaperUI.Ink; outline.raycastTarget = false;
            RectTransform inner = PaperUI.Node("Fill", badge.Arrow);
            inner.anchorMin = inner.anchorMax = inner.pivot = Vector2.one * .5f;
            inner.sizeDelta = new Vector2(14, 12); inner.anchoredPosition = new Vector2(0, -1);
            var fill = inner.gameObject.AddComponent<EdgeIndicatorTriangle>(); fill.color = accent; fill.raycastTarget = false;
            return badge;
        }

        private static void SetSize(Badge badge, float diameter)
        {
            // 按同一设计稿缩放整个徽章，保持字体、描边、图标的比例。
            badge.Root.sizeDelta = new Vector2(72, 72);
            badge.Root.localScale = Vector3.one * (diameter / 72f);
            // 箭头距离按徽章自身局部坐标计算，避免直径预览时双重缩放。
        }

        public static Vector2 Project(Rect rail, Vector2 direction)
        {
            if (direction.sqrMagnitude < .0001f) direction = Vector2.up;
            float tx = Mathf.Abs(direction.x) > .00001f ? rail.width * .5f / Mathf.Abs(direction.x) : float.PositiveInfinity;
            float ty = Mathf.Abs(direction.y) > .00001f ? rail.height * .5f / Mathf.Abs(direction.y) : float.PositiveInfinity;
            return rail.center + direction * Mathf.Min(tx, ty);
        }

        public static float Perimeter(Vector2 p, Rect r)
        {
            if (Mathf.Abs(p.y - r.yMin) < .01f) return p.x - r.xMin;
            if (Mathf.Abs(p.x - r.xMax) < .01f) return r.width + p.y - r.yMin;
            if (Mathf.Abs(p.y - r.yMax) < .01f) return r.width + r.height + r.xMax - p.x;
            return 2f * r.width + r.height + r.yMax - p.y;
        }

        public static Vector2 At(float along, Rect r)
        {
            float t = Mathf.Repeat(along, 2f * (r.width + r.height));
            if (t <= r.width) return new Vector2(r.xMin + t, r.yMin);
            t -= r.width; if (t <= r.height) return new Vector2(r.xMax, r.yMin + t);
            t -= r.height; if (t <= r.width) return new Vector2(r.xMax - t, r.yMax);
            return new Vector2(r.xMin, r.yMax - (t - r.width));
        }

        private static void Retire(GameObject obj)
        { if (obj == null) return; if (Application.isPlaying) Destroy(obj); else DestroyImmediate(obj); }
    }

    /// <summary>纸片徽章的小三角，原生 UI 几何，不生成或覆盖美术文件。</summary>
    [ExecuteAlways]
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class EdgeIndicatorTriangle : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear(); Rect r = rectTransform.rect;
            vh.AddVert(new Vector3(r.center.x, r.yMax), color, Vector2.zero);
            vh.AddVert(new Vector3(r.xMin, r.yMin), color, Vector2.zero);
            vh.AddVert(new Vector3(r.xMax, r.yMin), color, Vector2.zero);
            vh.AddTriangle(0, 1, 2);
        }
    }
}
