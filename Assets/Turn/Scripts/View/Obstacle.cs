using System.Collections.Generic;
using UnityEngine;
using Turn.Core;

namespace Turn.View
{
    /// <summary>遮挡物挡什么（Inspector 用；转换成模拟层的 ObstacleMask）。</summary>
    public enum ObstacleKind
    {
        /// <summary>实体：挡人也挡子弹（熔岩巨石、办公桌、集装箱……）。</summary>
        Solid = 0,
        /// <summary>软遮挡 · 只挡人：子弹能穿过（文件堆、灌木……）。</summary>
        BlocksUnitsOnly = 1,
        /// <summary>软遮挡 · 只挡弹：人能走过（云朵平台、全息挡板……）。</summary>
        BlocksProjectilesOnly = 2,
    }

    /// <summary>
    /// 遮挡物（程序A）。挂在某个位面 Root 下面的任意物体上，开局时 MapManager 按位面收集、
    /// TurnConfigReader 转成纯数据交给模拟层的 ObstacleSystem —— 之后 Root 是否被隐藏都不影响判定。
    /// 判定形状：圆 / 轴对齐矩形 / 网格（12/02 新增：按贴图 alpha 的占用格，紧贴 PNG 可见边缘）。
    /// 物体缩放会乘进判定尺寸；旋转不生效。
    /// 运行时调试：F2 或 F1 数值面板里的开关显示所有判定框（红 = 实体，黄 = 只挡人，蓝 = 只挡弹）；
    /// 网格判定会用红色半透明覆盖层把占用的格子画出来。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Obstacle : MonoBehaviour
    {
        /// <summary>运行时是否显示判定框（F2 / F1 面板开关，不保存）。</summary>
        public static bool ShowDebug;
        /// <summary>判定框线条用的材质（MapManager 绑定时从 WorldBounds 的边界线取）。</summary>
        public static Material DebugMaterial;

        private const int CircleSegments = 32;
        private const float DebugWidth = 0.06f;

        [Tooltip("挡什么：实体 = 人和子弹都挡；只挡人 = 子弹能穿过；只挡弹 = 人能走过")]
        [SerializeField] private ObstacleKind kind = ObstacleKind.Solid;
        [Tooltip("判定形状。矩形是轴对齐的，物体旋转不影响判定。")]
        [SerializeField] private ObstacleShape shape = ObstacleShape.Circle;
        [Tooltip("圆形判定半径（世界单位，会乘以物体缩放）")]
        [Min(0.05f)] [SerializeField] private float radius = 0.5f;
        [Tooltip("矩形判定宽高（世界单位，会乘以物体缩放）")]
        [SerializeField] private Vector2 size = Vector2.one;
        [Tooltip("判定中心相对物体位置的偏移")]
        [SerializeField] private Vector2 offset = Vector2.zero;

        /// <summary>网格判定（运行时生成）：0/1 占用格，行优先，长度 _cols*_rows。</summary>
        private byte[] _cells;
        private int _cols;
        private int _rows;

        private LineRenderer _debugLine;
        private SpriteRenderer _debugOverlay;
        private Texture2D _debugTexture;
        private bool _debugShown;

        public ObstacleKind Kind { get { return kind; } }

        public ObstacleMask Mask
        {
            get
            {
                switch (kind)
                {
                    case ObstacleKind.BlocksUnitsOnly: return ObstacleMask.Units;
                    case ObstacleKind.BlocksProjectilesOnly: return ObstacleMask.Projectiles;
                    default: return ObstacleMask.Solid;
                }
            }
        }

        /// <summary>编辑器工具用：一次性设置圆 / 矩形参数。</summary>
        public void Configure(ObstacleKind newKind, ObstacleShape newShape, float newRadius, Vector2 newSize)
        {
            kind = newKind;
            shape = newShape;
            radius = Mathf.Max(0.05f, newRadius);
            size = newSize;
            offset = Vector2.zero;
            _cells = null;
        }

        /// <summary>网格判定：cells 行优先 0/1，覆盖整张贴图（宽 = 1 世界单位 × 物体缩放）。</summary>
        public void ConfigureGrid(ObstacleKind newKind, byte[] cells, int cols, int rows)
        {
            kind = newKind;
            shape = ObstacleShape.Grid;
            _cells = cells;
            _cols = Mathf.Max(1, cols);
            _rows = Mathf.Max(1, rows);
            offset = Vector2.zero;
        }

        /// <summary>交给模拟层的纯数据（世界坐标，已乘缩放）。</summary>
        public ObstacleData ToData()
        {
            Vector3 s = transform.lossyScale;
            Vector2 center = (Vector2)transform.position + new Vector2(offset.x * s.x, offset.y * s.y);
            var data = new ObstacleData
            {
                Shape = shape,
                Center = ViewMath.ToVec2(center),
                Mask = Mask,
            };

            if (shape == ObstacleShape.Grid && _cells != null && _cols > 0 && _rows > 0)
            {
                float w = Mathf.Max(0.01f, Mathf.Abs(s.x));
                float cell = w / _cols;
                float h = cell * _rows;
                SpriteRenderer self = GetComponent<SpriteRenderer>();
                if (self != null && self.sprite != null)
                {
                    Vector2 b = self.sprite.bounds.center;
                    center += new Vector2(b.x * s.x, b.y * s.y);
                }

                data.Cells = _cells;
                data.Cols = _cols;
                data.Rows = _rows;
                data.CellSize = cell;
                data.Origin = ViewMath.ToVec2(new Vector2(center.x - w * 0.5f, center.y - h * 0.5f));
                return data;
            }

            if (shape == ObstacleShape.Circle)
            {
                data.Radius = radius * Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y));
            }
            else
            {
                data.HalfSize = new Vec2(Mathf.Abs(size.x * s.x) * 0.5f, Mathf.Abs(size.y * s.y) * 0.5f);
            }
            return data;
        }

        public static Color KindColor(ObstacleKind k)
        {
            switch (k)
            {
                case ObstacleKind.BlocksUnitsOnly: return new Color(1f, 0.82f, 0.2f, 1f);
                case ObstacleKind.BlocksProjectilesOnly: return new Color(0.3f, 0.8f, 1f, 1f);
                default: return new Color(1f, 0.25f, 0.25f, 1f);
            }
        }

        // ---------------- 运行时调试显示 ----------------

        private void LateUpdate()
        {
            bool want = ShowDebug;
            if (want == _debugShown) return;
            _debugShown = want;

            if (want) BuildDebug();
            if (_debugLine != null) _debugLine.enabled = want;
            if (_debugOverlay != null) _debugOverlay.enabled = want;
        }

        private void BuildDebug()
        {
            ObstacleData d = ToData();
            Color c = KindColor(kind);

            if (d.Shape == ObstacleShape.Grid && d.Cells != null)
            {
                BuildGridOverlay(d);
                return;
            }

            if (_debugLine == null)
            {
                var go = new GameObject("ObstacleDebug");
                go.hideFlags = HideFlags.DontSave;
                go.transform.SetParent(transform, false);
                _debugLine = go.AddComponent<LineRenderer>();
                _debugLine.useWorldSpace = true;
                _debugLine.loop = true;
                _debugLine.sortingOrder = ViewMath.ObstacleDebugOrder;
            }
            if (DebugMaterial != null) _debugLine.sharedMaterial = DebugMaterial;
            _debugLine.startColor = c;
            _debugLine.endColor = c;
            _debugLine.startWidth = DebugWidth;
            _debugLine.endWidth = DebugWidth;

            Vector3 center = ViewMath.ToWorld(d.Center);
            if (d.Shape == ObstacleShape.Circle)
            {
                _debugLine.positionCount = CircleSegments;
                for (int i = 0; i < CircleSegments; i++)
                {
                    float a = i * Mathf.PI * 2f / CircleSegments;
                    _debugLine.SetPosition(i, center + new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * d.Radius);
                }
            }
            else
            {
                float hx = d.HalfSize.X;
                float hy = d.HalfSize.Y;
                _debugLine.positionCount = 4;
                _debugLine.SetPosition(0, center + new Vector3(-hx, -hy, 0f));
                _debugLine.SetPosition(1, center + new Vector3(hx, -hy, 0f));
                _debugLine.SetPosition(2, center + new Vector3(hx, hy, 0f));
                _debugLine.SetPosition(3, center + new Vector3(-hx, hy, 0f));
            }
        }

        /// <summary>网格判定：把占用的格子画成红色半透明覆盖层（F2 时可见，贴在原图上方）。</summary>
        private void BuildGridOverlay(ObstacleData d)
        {
            if (_debugOverlay == null)
            {
                var go = new GameObject("ObstacleDebugGrid");
                go.hideFlags = HideFlags.DontSave;
                go.transform.SetParent(transform, false);
                SpriteRenderer self = GetComponent<SpriteRenderer>();
                go.transform.localPosition = self != null && self.sprite != null ? (Vector3)self.sprite.bounds.center : Vector3.zero;
                go.transform.localScale = Vector3.one;
                _debugOverlay = go.AddComponent<SpriteRenderer>();
                _debugOverlay.sortingOrder = ViewMath.ObstacleDebugOrder;
            }

            if (_debugTexture == null || _debugTexture.width != d.Cols || _debugTexture.height != d.Rows)
            {
                if (_debugTexture != null) Destroy(_debugTexture);
                _debugTexture = new Texture2D(d.Cols, d.Rows, TextureFormat.RGBA32, false);
                _debugTexture.filterMode = FilterMode.Point;
                _debugTexture.wrapMode = TextureWrapMode.Clamp;
            }

            Color on = new Color(1f, 0.2f, 0.2f, 0.35f);
            Color off = new Color(0f, 0f, 0f, 0f);
            for (int y = 0; y < d.Rows; y++)
            {
                for (int x = 0; x < d.Cols; x++)
                {
                    _debugTexture.SetPixel(x, y, d.Cells[y * d.Cols + x] != 0 ? on : off);
                }
            }
            _debugTexture.Apply(false, false);

            if (_debugOverlay.sprite == null || _debugOverlay.sprite.texture != _debugTexture)
            {
                _debugOverlay.sprite = Sprite.Create(_debugTexture, new Rect(0f, 0f, d.Cols, d.Rows),
                    new Vector2(0.5f, 0.5f), d.Cols);
            }
            _debugOverlay.enabled = true;
        }

        private void OnDestroy()
        {
            if (_debugTexture != null) Destroy(_debugTexture);
        }

        // ---------------- Scene 视图 ----------------

        private void OnDrawGizmos()
        {
            Gizmos.color = KindColor(kind);
            ObstacleData d = ToData();

            if (d.Shape == ObstacleShape.Grid)
            {
                if (d.Cells == null) return;
                float cell = d.CellSize;
                for (int y = 0; y < d.Rows; y++)
                {
                    for (int x = 0; x < d.Cols; x++)
                    {
                        if (d.Cells[y * d.Cols + x] == 0) continue;
                        // 只画边界格，避免几千个格子拖慢 Scene 视图
                        if (x > 0 && d.Cells[y * d.Cols + x - 1] != 0 &&
                            x < d.Cols - 1 && d.Cells[y * d.Cols + x + 1] != 0 &&
                            y > 0 && d.Cells[(y - 1) * d.Cols + x] != 0 &&
                            y < d.Rows - 1 && d.Cells[(y + 1) * d.Cols + x] != 0) continue;
                        var min = new Vector3(d.Origin.X + x * cell, d.Origin.Y + y * cell, 0f);
                        var max = new Vector3(min.x + cell, min.y + cell, 0f);
                        Gizmos.DrawLine(min, new Vector3(max.x, min.y, 0f));
                        Gizmos.DrawLine(new Vector3(max.x, min.y, 0f), max);
                        Gizmos.DrawLine(max, new Vector3(min.x, max.y, 0f));
                        Gizmos.DrawLine(new Vector3(min.x, max.y, 0f), min);
                    }
                }
                return;
            }

            Vector3 center = ViewMath.ToWorld(d.Center);
            if (d.Shape == ObstacleShape.Circle) Gizmos.DrawWireSphere(center, d.Radius);
            else Gizmos.DrawWireCube(center, new Vector3(d.HalfSize.X * 2f, d.HalfSize.Y * 2f, 0f));
        }
    }
}