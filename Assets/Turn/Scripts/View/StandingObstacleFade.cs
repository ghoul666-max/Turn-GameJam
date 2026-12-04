using System.Collections.Generic;
using UnityEngine;

namespace Turn.View
{
    /// <summary>立牌遮住玩家、怪物或弹幕时降低立牌透明度，LateUpdate 在竖立姿态更新之后运行。</summary>
    [DefaultExecutionOrder(300)]
    public sealed class StandingObstacleFade : MonoBehaviour
    {
        private struct Target
        {
            public Bounds Bounds;
            public Rect ScreenRect;
        }

        private static readonly List<Target> Targets = new List<Target>();
        private static int _targetFrame = -1;
        private SpriteRenderer _renderer;
        private WorldPropMask _mask;
        private float _opacity;
        private Color _baseColor;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache()
        {
            Targets.Clear();
            _targetFrame = -1;
        }

        public void Configure(SpriteRenderer renderer, WorldPropMask mask, float opacity)
        {
            _renderer = renderer;
            _mask = mask;
            _opacity = Mathf.Clamp01(opacity);
            _baseColor = renderer.color;
        }

        private void LateUpdate()
        {
            if (_renderer == null || _mask == null) return;
            Camera camera = Camera.main;
            bool occluding = false;
            if (camera != null && CameraRig.Standing)
            {
                RefreshTargets(camera);
                Bounds spriteBounds = _renderer.sprite.bounds;
                var plane = new Plane(transform.forward, transform.position);
                Rect screenRect = ProjectBounds(camera, _renderer.bounds);
                for (int i = 0; i < Targets.Count && !occluding; i++)
                {
                    if (!screenRect.Overlaps(Targets[i].ScreenRect)) continue;
                    Bounds target = Targets[i].Bounds;
                    // Sample body center and four sides to include partial cover.
                    occluding = Covers(camera, plane, spriteBounds, target.center)
                        || Covers(camera, plane, spriteBounds, target.center + Vector3.right * target.extents.x)
                        || Covers(camera, plane, spriteBounds, target.center - Vector3.right * target.extents.x)
                        || Covers(camera, plane, spriteBounds, target.center + Vector3.up * target.extents.y)
                        || Covers(camera, plane, spriteBounds, target.center - Vector3.up * target.extents.y);
                }
            }
            Color color = _baseColor;
            color.a *= occluding ? _opacity : 1f;
            _renderer.color = color;
        }

        private bool Covers(Camera camera, Plane plane, Bounds spriteBounds, Vector3 target)
        {
            Vector3 screen = camera.WorldToScreenPoint(target);
            if (screen.z <= 0f) return false;
            Ray ray = camera.ScreenPointToRay(screen);
            if (!plane.Raycast(ray, out float distance)) return false;
            // Compare points on the same ray, for both perspective and orthographic cameras.
            float targetDistance = Vector3.Dot(target - ray.origin, ray.direction);
            if (distance >= targetDistance - 0.001f) return false;
            Vector3 local = transform.InverseTransformPoint(ray.GetPoint(distance));
            Vector2 uv = new Vector2((local.x - spriteBounds.min.x) / spriteBounds.size.x,
                (local.y - spriteBounds.min.y) / spriteBounds.size.y);
            return _mask.Contains(uv);
        }

        private static Rect ProjectBounds(Camera camera, Bounds bounds)
        {
            Vector2 min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            Vector2 max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = bounds.center + Vector3.Scale(bounds.extents,
                    new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                Vector3 point = camera.WorldToScreenPoint(corner);
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static void RefreshTargets(Camera camera)
        {
            if (_targetFrame == Time.frameCount) return;
            _targetFrame = Time.frameCount;
            Targets.Clear();
            // One snapshot per frame shared by all standing props. Use final rendered body bounds,
            // including player animation, paper turns and the raised enemy bullet body.
            foreach (SpriteRenderer renderer in Object.FindObjectsByType<SpriteRenderer>())
            {
                if (!renderer.enabled || renderer.sprite == null || renderer.sortingOrder < ViewMath.MonsterOrder) continue;
                bool entity = renderer.GetComponentInParent<PlayerController>() != null
                    || renderer.GetComponentInParent<MonsterController>() != null
                    || renderer.GetComponentInParent<Projectile>() != null;
                if (entity) Targets.Add(new Target { Bounds = renderer.bounds, ScreenRect = ProjectBounds(camera, renderer.bounds) });
            }
        }

        private void OnDisable()
        {
            if (_renderer != null) _renderer.color = _baseColor;
        }
    }
}
