using System;
using System.Collections.Generic;
using Turn.Core;

namespace Turn.Systems
{
    /// <summary>
    /// 近战怪的粗网格流场（12/03）。把当前位面的实体遮挡物按「怪物半径 + 余量」膨胀成不可走格，
    /// 以玩家所在格为源做 8 邻接 BFS 距离场；每只怪每帧只查一次表拿方向。
    ///
    /// 性能（12/03 优化）：
    /// · 不可走格只在「位面 / 遮挡物数量 / 膨胀量」变化时重建（巨石是静态的），每次按遮挡物 AABB 刷格子，
    ///   不是逐格调用 ObstacleSystem.Overlaps —— 那在 64×68 的网格巨石上会放大成几百万次单元格判定；
    /// · 视线检测不再用 ObstacleSystem.SegmentBlocked（网格遮挡物对长线段会把整个 AABB 的格子全扫一遍，
    ///   20 单位线段 ≈ 25 万格/次），改成沿线段采样本地流场网格（约 30 次查表）；
    /// · BFS 只在地图规模（~1700 格）上跑，按间隔重算，160 只怪共用一张表。
    /// 纯 C#，不引用 UnityEngine。
    /// </summary>
    internal sealed class MonsterFlowField
    {
        private const int Unreachable = -1;
        private static readonly int[] Dx = { 1, -1, 0, 0, 1, 1, -1, -1 };
        private static readonly int[] Dy = { 0, 0, 1, -1, 1, -1, 1, -1 };

        private readonly ITurnContext _ctx;
        private readonly List<int> _queue = new List<int>(2048);

        private BoundsRect _bounds;
        private float _cell = 0.75f;
        private int _cols;
        private int _rows;
        private bool[] _blocked = new bool[0];
        private int[] _dist = new int[0];
        private bool _built;

        // 不可走格的缓存键
        private PlaneId _blockedPlane = (PlaneId)(-1);
        private int _blockedCount = -1;
        private float _blockedInflate = -1f;

        public MonsterFlowField(ITurnContext ctx) { _ctx = ctx; }

        /// <summary>上一次 Rebuild 是否成功（失败时调用方退回直线追击）。</summary>
        public bool Built { get { return _built; } }

        public void Rebuild(Vec2 player, float cell, float inflate)
        {
            _built = false;
            _cell = MathF.Max(0.25f, cell);
            _bounds = _ctx.Bounds.Rect;
            _cols = Math.Max(1, (int)MathF.Ceiling(_bounds.Size.X / _cell));
            _rows = Math.Max(1, (int)MathF.Ceiling(_bounds.Size.Y / _cell));
            int total = _cols * _rows;
            if (_blocked.Length != total) { _blocked = new bool[total]; _dist = new int[total]; }

            RebuildBlockedIfNeeded(inflate);

            for (int i = 0; i < total; i++) _dist[i] = Unreachable;

            int px = CellX(player.X);
            int py = CellY(player.Y);
            int start = py * _cols + px;
            if (_blocked[start])
            {
                int alt = NearestFree(start);
                if (alt < 0) return;
                start = alt;
            }

            _queue.Clear();
            _dist[start] = 0;
            _queue.Add(start);
            for (int head = 0; head < _queue.Count; head++)
            {
                int idx = _queue[head];
                int d = _dist[idx];
                int cx = idx % _cols;
                int cy = idx / _cols;
                for (int k = 0; k < 8; k++)
                {
                    int nx = cx + Dx[k];
                    int ny = cy + Dy[k];
                    if (nx < 0 || ny < 0 || nx >= _cols || ny >= _rows) continue;
                    int ni = ny * _cols + nx;
                    if (_blocked[ni] || _dist[ni] != Unreachable) continue;
                    if (Dx[k] != 0 && Dy[k] != 0 && (_blocked[cy * _cols + nx] || _blocked[ny * _cols + cx])) continue; // 不切角
                    _dist[ni] = d + 1;
                    _queue.Add(ni);
                }
            }
            _built = true;
        }

        /// <summary>从 from 出发的流场方向（单位向量）；走不到 / 没建好时返回 fallback。</summary>
        public Vec2 Direction(Vec2 from, Vec2 fallback)
        {
            if (!_built) return fallback;
            int x = CellX(from.X);
            int y = CellY(from.Y);
            if (!InRange(x, y)) return fallback;

            int idx = y * _cols + x;
            int bestD = _dist[idx];
            int best = -1;
            for (int k = 0; k < 8; k++)
            {
                int nx = x + Dx[k];
                int ny = y + Dy[k];
                if (!InRange(nx, ny)) continue;
                int ni = ny * _cols + nx;
                int d = _dist[ni];
                if (d < 0) continue;
                if (Dx[k] != 0 && Dy[k] != 0 && (_blocked[y * _cols + nx] || _blocked[ny * _cols + x])) continue;
                if (bestD < 0 || d < bestD) { bestD = d; best = ni; }
            }
            if (best < 0) return fallback;
            var dir = new Vec2(best % _cols - x, best / _cols - y);
            return dir.SqrMagnitude > 0.0001f ? dir.Normalized : fallback;
        }

        /// <summary>这一点是否被遮挡物（含膨胀）占住。地图外视为占住。</summary>
        public bool BlockedAt(Vec2 p)
        {
            if (!_built) return false;
            int x = CellX(p.X);
            int y = CellY(p.Y);
            if (!InRange(x, y)) return true;
            return _blocked[y * _cols + x];
        }

        /// <summary>两点之间是否没有遮挡（沿线段采样本网格，代替昂贵的 SegmentBlocked）。</summary>
        public bool SegmentClear(Vec2 a, Vec2 b)
        {
            if (!_built) return true;
            float len = Vec2.Distance(a, b);
            int steps = (int)(len / MathF.Max(0.2f, _cell * 0.5f));
            if (steps < 2) steps = 2;
            for (int i = 1; i < steps; i++)
            {
                float t = i / (float)steps;
                var p = new Vec2(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
                if (BlockedAt(p)) return false;
            }
            return true;
        }

        // ---------------- 内部 ----------------

        private void RebuildBlockedIfNeeded(float inflate)
        {
            PlaneId plane = _ctx.Plane.Active;
            int count = _ctx.Obstacles.Active.Count;
            if (plane == _blockedPlane && count == _blockedCount && MathF.Abs(inflate - _blockedInflate) < 0.001f) return;

            for (int i = 0; i < _blocked.Length; i++) _blocked[i] = false;
            IReadOnlyList<ObstacleData> list = _ctx.Obstacles.Active;
            for (int i = 0; i < list.Count; i++)
            {
                ObstacleData o = list[i];
                if (!o.Blocks(ObstacleMask.Units)) continue;
                Vec2 min, max;
                ObstacleBounds(o, inflate, out min, out max);
                MarkRect(min, max);
            }
            _blockedPlane = plane;
            _blockedCount = count;
            _blockedInflate = inflate;
        }

        private static void ObstacleBounds(ObstacleData o, float inflate, out Vec2 min, out Vec2 max)
        {
            if (o.Shape == ObstacleShape.Circle)
            {
                var r = new Vec2(o.Radius + inflate, o.Radius + inflate);
                min = o.Center - r;
                max = o.Center + r;
            }
            else if (o.Shape == ObstacleShape.Grid)
            {
                min = new Vec2(o.Origin.X - inflate, o.Origin.Y - inflate);
                max = new Vec2(o.Origin.X + o.Cols * o.CellSize + inflate, o.Origin.Y + o.Rows * o.CellSize + inflate);
            }
            else
            {
                var h = new Vec2(o.HalfSize.X + inflate, o.HalfSize.Y + inflate);
                min = o.Center - h;
                max = o.Center + h;
            }
        }

        private void MarkRect(Vec2 min, Vec2 max)
        {
            int x0 = CellX(min.X - _cell * 0.5f);
            int x1 = CellX(max.X + _cell * 0.5f);
            int y0 = CellY(min.Y - _cell * 0.5f);
            int y1 = CellY(max.Y + _cell * 0.5f);
            if (x0 < 0) x0 = 0;
            if (y0 < 0) y0 = 0;
            if (x1 >= _cols) x1 = _cols - 1;
            if (y1 >= _rows) y1 = _rows - 1;
            for (int y = y0; y <= y1; y++)
            {
                int row = y * _cols;
                for (int x = x0; x <= x1; x++) _blocked[row + x] = true;
            }
        }

        private int CellX(float world) { return (int)MathF.Floor((world - _bounds.Min.X) / _cell); }
        private int CellY(float world) { return (int)MathF.Floor((world - _bounds.Min.Y) / _cell); }
        private bool InRange(int x, int y) { return x >= 0 && y >= 0 && x < _cols && y < _rows; }

        private int NearestFree(int idx)
        {
            int cx = idx % _cols;
            int cy = idx / _cols;
            for (int ring = 1; ring <= 6; ring++)
            {
                for (int dy = -ring; dy <= ring; dy++)
                {
                    for (int dx = -ring; dx <= ring; dx++)
                    {
                        if (Math.Abs(dx) != ring && Math.Abs(dy) != ring) continue;
                        int nx = cx + dx;
                        int ny = cy + dy;
                        if (!InRange(nx, ny)) continue;
                        int ni = ny * _cols + nx;
                        if (!_blocked[ni]) return ni;
                    }
                }
            }
            return -1;
        }
    }
}
