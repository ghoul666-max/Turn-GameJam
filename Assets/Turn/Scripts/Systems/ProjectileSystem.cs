using System;
using System.Collections.Generic;
using Turn.Core;

namespace Turn.Systems
{
    /// <summary>
    /// 投射物（新策划案）：玩家的水弹 / 长矛，怪物的弹幕。直线飞行、射程、存活时间、离开边界即消失。
    /// 静态障碍物遮挡投射物（ObstacleMask.Projectiles）：被挡住的投射物停在遮挡物前结束。
    /// 玩家子弹：沿本步线段找命中的怪物（由近到远，同一只只命中一次），命中与结束的效果全部交给 IWeaponSystem 的回调
    ///           （水弹留水渍、长矛叠印记 / 击杀穿透都在武器里）。
    /// 敌方弹幕：命中玩家（经 ICombatSystem，无敌时被挡下也会消失）。
    /// 12/01 敌弹视觉判定优化：判定用玩家的受击半径（PlayerConfig.EffectiveHurtRadius）；出生后 EnemyBulletArmTime 秒内不伤害
    ///       （表现层同时做放大出现）；命中时发布 EnemyProjectileHitEvent；回到常态空间时清掉玩家身边 ExitClearRadius 内的敌弹。
    /// 亚空间里 SessionSystem 不调用 Tick：所有投射物原地定格。
    /// </summary>
    public sealed class ProjectileSystem : IProjectileSystem
    {
        private readonly ITurnContext _ctx;
        private readonly List<ProjectileEntity> _active = new List<ProjectileEntity>();
        private readonly List<MonsterEntity> _hits = new List<MonsterEntity>();
        private int _nextId = 1;

        public IReadOnlyList<ProjectileEntity> Active { get { return _active; } }

        public ProjectileSystem(ITurnContext ctx)
        {
            _ctx = ctx;
            ctx.Events.Subscribe<SubspaceExitedEvent>(OnSubspaceExited);
        }

        /// <summary>回到常态空间：清掉玩家身边的敌方弹幕，避免刚爆发完就被贴脸的子弹打中（12/01）。</summary>
        private void OnSubspaceExited(SubspaceExitedEvent evt)
        {
            HordeConfig horde = _ctx.Config != null ? _ctx.Config.Horde : null;
            float radius = horde != null ? horde.ExitClearRadius : 0f;
            if (radius <= 0f) return;
            Vec2 center = _ctx.Player.State.Position;
            float sq = radius * radius;
            for (int i = 0; i < _active.Count; i++)
            {
                ProjectileEntity p = _active[i];
                if (!p.Alive || !p.Enemy || Vec2.SqrDistance(p.Position, center) > sq) continue;
                p.Alive = false;
                _ctx.Events.Publish(new EnemyProjectileClearedEvent { Position = p.Position, Center = center, Radius = radius });
            }
        }

        public ProjectileEntity SpawnPlayer(WeaponKind weapon, Vec2 position, Vec2 velocity, float radius, float damage, float maxDistance)
        {
            var p = Create(position, velocity, radius, damage, maxDistance);
            p.Weapon = weapon;
            float speed = MathF.Max(0.1f, velocity.Magnitude);
            p.LifetimeLeft = p.DistanceLeft / speed + 1f;
            return p;
        }

        public ProjectileEntity SpawnSubWeapon(SubWeaponKind sub, Vec2 position, Vec2 velocity, float radius, float damage, float maxDistance)
        {
            var p = Create(position, velocity, radius, damage, maxDistance);
            p.SubOwner = sub;
            float speed = MathF.Max(0.1f, velocity.Magnitude);
            p.LifetimeLeft = p.DistanceLeft / speed + 1f;
            return p;
        }

        public ProjectileEntity SpawnEnemy(Vec2 position, Vec2 velocity, float radius, float damage, float lifetime, float maxDistance, EnemyProjectileKind kind)
        {
            var p = Create(position, velocity, radius, damage, maxDistance);
            p.Enemy = true;
            p.EnemyKind = kind;
            p.LifetimeLeft = MathF.Max(0.01f, lifetime);
            p.ArmTime = _ctx.Config != null && _ctx.Config.Horde != null ? MathF.Max(0f, _ctx.Config.Horde.EnemyBulletArmTime) : 0f;
            p.ArmLeft = p.ArmTime;
            return p;
        }

        private ProjectileEntity Create(Vec2 position, Vec2 velocity, float radius, float damage, float maxDistance)
        {
            var p = new ProjectileEntity();
            p.Id = _nextId++;
            p.Form = _ctx.Plane.Active;
            p.Position = position;
            p.Velocity = velocity;
            p.Radius = MathF.Max(0.02f, radius);
            p.Damage = damage;
            p.PierceLeft = 1;
            p.DistanceLeft = MathF.Max(0.05f, maxDistance);
            p.Alive = true;
            _active.Add(p);
            return p;
        }

        public void OnPlaneSwitched()
        {
            PlaneId plane = _ctx.Plane.Active;
            for (int i = 0; i < _active.Count; i++)
                if (_active[i].Alive) _active[i].Form = plane;
        }

        public void Tick(float dt)
        {
            int count = _active.Count; // 回调里可能生成新子弹，本步只推进已有的
            for (int i = 0; i < count; i++)
            {
                ProjectileEntity p = _active[i];
                if (!p.Alive) continue;

                if (!p.Enemy && p.HomingTurnRate > 0f) Steer(p, dt);
                Vec2 from = p.Position;
                Vec2 step = p.Velocity * dt;
                float length = step.Magnitude;
                bool lastStep = false;
                if (length >= p.DistanceLeft && length > 0f)
                {
                    step = step * (p.DistanceLeft / length);
                    length = p.DistanceLeft;
                    lastStep = true;
                }
                Vec2 to = from + step;

                // 遮挡物：停在遮挡物前结束；可反弹的（爱心弹）按撞到的轴翻转速度
                if (_ctx.Obstacles.SegmentBlocked(from, to, p.Radius, ObstacleMask.Projectiles))
                {
                    if (p.BouncesLeft > 0)
                    {
                        bool bx = _ctx.Obstacles.SegmentBlocked(from, from + new Vec2(step.X, 0f), p.Radius, ObstacleMask.Projectiles);
                        bool by = _ctx.Obstacles.SegmentBlocked(from, from + new Vec2(0f, step.Y), p.Radius, ObstacleMask.Projectiles);
                        if (!bx && !by) bx = by = true;
                        p.Velocity = new Vec2(bx ? -p.Velocity.X : p.Velocity.X, by ? -p.Velocity.Y : p.Velocity.Y);
                        p.BouncesLeft--;
                        p.LifetimeLeft -= dt;
                        continue;
                    }
                    End(p);
                    continue;
                }

                p.Position = to;
                p.DistanceLeft -= length;
                p.LifetimeLeft -= dt;

                if (p.Enemy) TickEnemy(p, from, dt);
                else TickPlayer(p, from);
                if (!p.Alive) continue;

                if (p.BouncesLeft > 0 && !lastStep && !_ctx.Bounds.Contains(p.Position, 0.5f))
                {
                    // 地图边缘反弹
                    BoundsRect r = _ctx.Bounds.Rect;
                    Vec2 v = p.Velocity;
                    if (p.Position.X < r.Min.X + 0.5f || p.Position.X > r.Max.X - 0.5f) v = new Vec2(-v.X, v.Y);
                    if (p.Position.Y < r.Min.Y + 0.5f || p.Position.Y > r.Max.Y - 0.5f) v = new Vec2(v.X, -v.Y);
                    p.Velocity = v;
                    p.Position = _ctx.Bounds.Clamp(p.Position, 0.5f);
                    p.BouncesLeft--;
                }
                if (lastStep || p.DistanceLeft <= 0f || p.LifetimeLeft <= 0f || !_ctx.Bounds.Contains(p.Position, 0.5f)) End(p);
            }

            for (int i = _active.Count - 1; i >= 0; i--)
            {
                if (_active[i].Alive) continue;
                int last = _active.Count - 1;
                _active[i] = _active[last];
                _active.RemoveAt(last);
            }
        }

        /// <summary>
        /// 追踪弹（扑克牌爱心弹）：每 0.2 秒在 HomingRange 内找一次最近的、这颗弹还没打过的敌人，
        /// 每步把速度方向朝它转最多 HomingTurnRate × dt（速度大小不变）。
        /// </summary>
        private void Steer(ProjectileEntity p, float dt)
        {
            p.HomingRetarget -= dt;
            MonsterEntity t = p.HomingTarget;
            if (t == null || !t.Alive || p.HitIds.Contains(t.Id) || p.HomingRetarget <= 0f)
            {
                p.HomingRetarget = 0.2f;
                p.HomingTarget = t = NearestUnhit(p);
            }
            if (t == null) return;
            float speed = p.Velocity.Magnitude;
            if (speed < 0.0001f) return;
            float current = MathF.Atan2(p.Velocity.Y, p.Velocity.X);
            Vec2 to = t.Position - p.Position;
            if (to.SqrMagnitude < 0.0001f) return;
            float desired = MathF.Atan2(to.Y, to.X);
            float diff = desired - current;
            while (diff > MathF.PI) diff -= 2f * MathF.PI;
            while (diff < -MathF.PI) diff += 2f * MathF.PI;
            float maxTurn = p.HomingTurnRate * dt;
            float angle = current + MathF.Max(-maxTurn, MathF.Min(maxTurn, diff));
            p.Velocity = new Vec2(MathF.Cos(angle), MathF.Sin(angle)) * speed;
        }

        private MonsterEntity NearestUnhit(ProjectileEntity p)
        {
            MonsterEntity best = null;
            float bestSq = p.HomingRange * p.HomingRange;
            IReadOnlyList<MonsterEntity> all = _ctx.Monsters.Active;
            for (int i = 0; i < all.Count; i++)
            {
                MonsterEntity m = all[i];
                if (!m.Alive || p.HitIds.Contains(m.Id)) continue;
                float sq = Vec2.SqrDistance(p.Position, m.Position);
                if (sq > bestSq) continue;
                bestSq = sq;
                best = m;
            }
            return best;
        }

        private void End(ProjectileEntity p)
        {
            if (!p.Alive) return;
            p.Alive = false;
            if (p.Enemy) return;
            if (p.SubOwner != SubWeaponKind.None) _ctx.SubWeapons.OnProjectileEnded(p);
            else _ctx.Weapons.OnProjectileEnded(p);
        }

        private void TickEnemy(ProjectileEntity p, Vec2 from, float dt)
        {
            if (p.ArmLeft > 0f)
            {
                // 出生保护：放大出现的这段时间不造成伤害
                p.ArmLeft = MathF.Max(0f, p.ArmLeft - dt);
                return;
            }
            PlayerState player = _ctx.Player.State;
            float reach = p.Radius + _ctx.Player.Config.EffectiveHurtRadius;
            if (player.Alive && SegmentSqrDistance(player.Position, from, p.Position) <= reach * reach)
            {
                bool hit = _ctx.Combat.DamagePlayer(p.Damage, DamageSource.Monster);
                p.Alive = false; // 被无敌帧挡下也消耗弹幕，避免反复命中。
                // 接触点 = 玩家受击圈上朝向子弹的那一点
                Vec2 d = p.Position - player.Position;
                Vec2 at = d.SqrMagnitude > 1e-6f ? player.Position + d.Normalized * _ctx.Player.Config.EffectiveHurtRadius : player.Position;
                _ctx.Events.Publish(new EnemyProjectileHitEvent { Position = at, Blocked = !hit });
            }
        }

        private void TickPlayer(ProjectileEntity p, Vec2 from)
        {
            _ctx.Monsters.QuerySegment(from, p.Position, p.Radius, _hits);
            if (_hits.Count == 0) return;
            _hits.Sort((a, b) => Vec2.SqrDistance(from, a.Position).CompareTo(Vec2.SqrDistance(from, b.Position)));
            for (int k = 0; k < _hits.Count; k++)
            {
                MonsterEntity m = _hits[k];
                if (!m.Alive || p.HitIds.Contains(m.Id)) continue;
                p.HitIds.Add(m.Id);
                bool keepFlying = p.SubOwner != SubWeaponKind.None ? _ctx.SubWeapons.OnProjectileHit(p, m) : _ctx.Weapons.OnProjectileHit(p, m);
                if (!keepFlying)
                {
                    p.Position = m.Position;
                    p.Alive = false; // 命中后消失：效果已由武器结算（不再调用 OnProjectileEnded）
                    break;
                }
            }
            _hits.Clear();
        }

        private static float SegmentSqrDistance(Vec2 point, Vec2 a, Vec2 b)
        {
            Vec2 ab = b - a;
            float lengthSq = ab.SqrMagnitude;
            if (lengthSq <= 0.000001f) return Vec2.SqrDistance(point, a);
            Vec2 ap = point - a;
            float t = MathF.Max(0f, MathF.Min(1f, (ap.X * ab.X + ap.Y * ab.Y) / lengthSq));
            return Vec2.SqrDistance(point, a + ab * t);
        }
    }
}
