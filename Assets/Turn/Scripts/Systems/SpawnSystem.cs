using System;
using Turn.Core;
using Turn.Monsters;

namespace Turn.Systems
{
    /// <summary>
    /// 刷怪：默认在当前完整地图内均匀采样，保留按边长加权的边缘模式供配置切换。
    /// 所有生成路径按实际怪物体型避开边界、玩家和障碍；无有效点时跳过，绝不以无效回退点强行生成。
    /// 亚空间内由 SessionSystem 暂停 Tick。
    /// </summary>
    public sealed class SpawnSystem : ISpawnSystem
    {
        private readonly ITurnContext _ctx;
        private readonly HordeConfig _horde;
        private float _timer;
        private float _fraction;
        private int _handledWave = 1;
        private readonly bool[] _bossSpawned = new bool[3];

        public SpawnSystem(ITurnContext ctx, HordeConfig horde)
        {
            _ctx = ctx;
            _horde = horde ?? new HordeConfig();
        }

        private bool AtCapacity { get { return _ctx.Monsters.AliveCount >= Math.Max(0, _horde.MaxAlive); } }

        public void SpawnInitial()
        {
            int count = Math.Max(0, (int)MathF.Floor(_horde.BaseCount));
            for (int i = 0; i < count && !AtCapacity; i++) SpawnRandom(1, 0, false);
            _timer = MathF.Max(0.1f, _horde.SpawnInterval);
        }

        public void Tick(float dt, float time)
        {
            SpawnTimedBosses(time);
            int wave = Math.Max(1, _ctx.Session.Wave);
            while (_handledWave < wave)
            {
                _handledWave++;
                OnWaveStarted(_handledWave);
            }

            _timer -= MathF.Max(0f, dt);
            if (_timer > 0f) return;
            _timer += MathF.Max(0.1f, _horde.SpawnInterval);

            float exact = MathF.Max(0f, _horde.BaseCount + _horde.CountPerWave * (wave - 1)) + _fraction;
            int count = (int)MathF.Floor(exact);
            _fraction = exact - count;
            for (int i = 0; i < count && !AtCapacity; i++) SpawnRandom(wave, 0, false);
        }

        private void OnWaveStarted(int wave)
        {
            if (_horde.EliteFromWave > 0 && wave >= _horde.EliteFromWave && !AtCapacity)
                SpawnRandom(wave, 1, false);
        }

        private void SpawnTimedBosses(float time)
        {
            float[] schedule = _horde.BossSpawnSeconds;
            if (schedule == null) return;
            for (int i = 0; i < _bossSpawned.Length && i < schedule.Length; i++)
            {
                if (_bossSpawned[i] || schedule[i] < 0f || time < schedule[i]) continue;
                // 定时 Boss 出场不受普通怪存活上限阻挡；无安全刷新点则在后续模拟步重试。
                float radius = MathF.Max(0.1f, _horde.Radius) * MathF.Max(1f, _horde.BossScale);
                HordeKindConfig walker = _horde.Kinds[MonsterKinds.HordeIndex(MonsterKind.Walker)];
                if (walker != null && walker.Scale > 0f) radius *= walker.Scale;
                Vec2 position;
                if (!TrySpawnPoint(out position, radius)) continue;
                if (_ctx.Monsters.SpawnBoss(position, i + 1) != null) _bossSpawned[i] = true;
            }
        }

        private bool SpawnRandom(int wave, int rank, bool penalty)
        {
            if (AtCapacity) return false;
            MonsterKind kind = rank > 0
                ? MonsterSpawnPool.PickUnlocked(_horde, wave, _ctx.Random)
                : MonsterSpawnPool.Pick(_horde, wave, _ctx.Random);
            int index = MonsterKinds.HordeIndex(kind);
            HordeKindConfig stats = index >= 0 && index < _horde.Kinds.Length ? _horde.Kinds[index] : null;
            float radius = MathF.Max(0.1f, _horde.Radius) * (stats != null && stats.Scale > 0f ? stats.Scale : 1f);
            if (rank == 1) radius *= MathF.Max(1f, _horde.EliteScale);
            else if (rank >= 2) radius *= MathF.Max(1f, _horde.BossScale);
            Vec2 position;
            if (!TrySpawnPoint(out position, radius)) return false;
            MonsterEntity monster = _ctx.Monsters.SpawnKind(position, kind, rank);
            if (monster == null) return false;
            monster.Penalty = penalty;
            return true;
        }

        public int SpawnPenalty(int count)
        {
            int spawned = 0;
            int wave = Math.Max(1, _ctx.Session.Wave);
            for (int i = 0; i < Math.Max(0, count) && !AtCapacity; i++)
                if (SpawnRandom(wave, 0, true)) spawned++;
            if (spawned > 0) _ctx.Events.Publish(new PenaltySpawnedEvent { Count = spawned });
            return spawned;
        }

        /// <summary>生产生成入口。radius 是按种类和精英/Boss倍率计算的实际碰撞半径。</summary>
        public bool TrySpawnPoint(out Vec2 position, float radius)
        {
            position = Vec2.Zero;
            BoundsRect rect = _ctx.Bounds.Rect;
            radius = MathF.Max(0f, radius);
            float inset = MathF.Max(radius, MathF.Max(0f, _horde.EdgeInset));
            float minX = rect.Min.X + inset, maxX = rect.Max.X - inset;
            float minY = rect.Min.Y + inset, maxY = rect.Max.Y - inset;
            if (maxX < minX || maxY < minY) return false;
            float width = maxX - minX, height = maxY - minY;
            Vec2 player = _ctx.Player.State.Position;
            float distance = MathF.Max(0f, _horde.MinPlayerDistance) + radius;
            float minSq = distance * distance;
            for (int attempt = 0; attempt < Math.Max(0, _horde.SpawnPointAttempts); attempt++)
            {
                Vec2 point;
                if (_horde.SpawnAcrossMap)
                    point = new Vec2(minX + (float)_ctx.Random.NextDouble() * width,
                        minY + (float)_ctx.Random.NextDouble() * height);
                else
                {
                    float roll = (float)_ctx.Random.NextDouble() * (2f * (width + height));
                    if (roll < width) point = new Vec2(minX + roll, minY);
                    else if (roll < 2f * width) point = new Vec2(minX + roll - width, maxY);
                    else if (roll < 2f * width + height) point = new Vec2(minX, minY + roll - 2f * width);
                    else point = new Vec2(maxX, minY + roll - 2f * width - height);
                }
                if (!_ctx.Bounds.Contains(point, radius) || Vec2.SqrDistance(point, player) < minSq ||
                    _ctx.Obstacles.Overlaps(point, radius, ObstacleMask.Units)) continue;
                position = point;
                return true;
            }
            return false;
        }

        /// <summary>兼容旧调用方；新生成路径必须使用可报告失败的 TrySpawnPoint，不能使用此方法的回退值生成怪物。</summary>
        public Vec2 EdgePoint()
        {
            Vec2 point;
            return TrySpawnPoint(out point, MathF.Max(0.1f, _horde.Radius)) ? point : _ctx.Player.State.Position;
        }
    }
}
