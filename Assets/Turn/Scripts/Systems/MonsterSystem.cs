using System;
using System.Collections.Generic;
using Turn.Core;
using Turn.Monsters;

namespace Turn.Systems
{
    /// <summary>
    /// 怪物（新策划案 11/24：五种基础怪物，数值见 HordeConfig / MonsterCatalog.CreateHordeDefaults）。
    ///   · 游荡尸：直线追玩家，接触造成碰撞伤害；
    ///   · 弹幕孢：缓慢追玩家，每 3 秒朝玩家当前位置发射一枚弹幕（11/26 改：原来是向四周一圈 8 发）；
    ///   · 疾冲兽：远处正常移动，进入冲锋范围后原地蓄力（锁定方向），随后高速直线冲锋，路径上撞到玩家造成高额伤害；
    ///   · 毒腐体：近战追玩家；死亡时原地留下毒潭（站在里面持续掉血）；
    ///   · 狙击械：保持中远距离，锁定玩家方向蓄力，蓄力结束发射一道横穿全屏的穿透激光（不被遮挡物挡住）。
    /// 通用：每推进 1 波血量 +10%、伤害 +5%（从该怪物首次出现的波次算起）；精英 / Boss 再乘倍率。
    /// 接触伤害有单位时间上限：同一只怪每 AttackInterval 秒（游荡尸 / 毒腐体 0.5 秒）最多一次。
    /// 宝箱代价「狂怒 / 疾行」：怪物伤害 / 移速按层数提高。
    /// 位置 / 存活 / 计时 / 状态字段只有这里能写；生命由 CombatSystem 写；印记由 WeaponSystem 写。
    /// 亚空间里 SessionSystem 不调用 Tick：敌人停止移动、停止攻击，毒潭也暂停。
    /// </summary>
    public sealed class MonsterSystem : IMonsterSystem
    {
        public const float SeparationStrength = 0.5f;
        public const float MaxSeparationStep = 0.2f;

        private readonly ITurnContext _ctx;
        private readonly HordeConfig _horde;
        private readonly List<MonsterEntity> _active = new List<MonsterEntity>();
        private readonly List<PoisonPool> _pools = new List<PoisonPool>();
        private float _timeSlow = 1f;
        private int _nextId = 1;
        private int _nextPoolId = 1;
        private float _poolTimer;

        // 基础追击共用一张流场；远程仅在蓄力或配置为站定时停止追击。
        private readonly MonsterFlowField _flow;
        private float _flowTimer;
        private Vec2 _flowPlayer;

        public IReadOnlyList<MonsterEntity> Active { get { return _active; } }
        public IReadOnlyList<PoisonPool> Pools { get { return _pools; } }
        public int AliveCount { get; private set; }

        public MonsterSystem(ITurnContext ctx, HordeConfig horde)
        {
            _ctx = ctx;
            _horde = horde ?? new HordeConfig();
            _horde.UpgradeEnemySetup();
            _horde.Kinds = MonsterCatalog.NormalizeHorde(_horde.Kinds);
            _flow = new MonsterFlowField(ctx);
        }

        private HordeKindConfig Stats(MonsterKind kind)
        {
            int i = MonsterKinds.HordeIndex(kind);
            HordeKindConfig[] kinds = _horde.Kinds;
            return i >= 0 && i < kinds.Length && kinds[i] != null ? kinds[i] : kinds[0];
        }

        private int Wave { get { return Math.Max(1, _ctx.Session.Wave); } }

        // ---------------- 生成 / 死亡 / 状态 ----------------

        public MonsterEntity Spawn(Vec2 position, bool penalty)
        {
            MonsterKind kind = MonsterSpawnPool.Pick(_horde, Wave, _ctx.Random);
            MonsterEntity m = SpawnKind(position, kind, 0);
            m.Penalty = penalty;
            return m;
        }

        public MonsterEntity SpawnKind(Vec2 position, MonsterKind kind, int rank)
        {
            return SpawnInternal(position, kind, rank, 0);
        }

        public MonsterEntity SpawnBoss(Vec2 position, int bossId)
        {
            if (bossId < 1 || bossId > 3) return null;
            return SpawnInternal(position, MonsterKind.Walker, 2, bossId);
        }

        private MonsterEntity SpawnInternal(Vec2 position, MonsterKind kind, int rank, int bossId)
        {
            if (MonsterKinds.HordeIndex(kind) < 0 || MonsterKinds.HordeIndex(kind) >= MonsterKinds.HordeCount) kind = MonsterKinds.First;
            HordeKindConfig k = Stats(kind);
            int waves = Math.Max(0, Wave - Math.Max(1, k.DebutWave));
            float hp = k.MaxHp * (1f + _horde.HpPerWave * waves);
            float damage = 1f + _horde.DamagePerWave * waves;
            float radius = MathF.Max(0.1f, _horde.Radius) * (k.Scale > 0f ? k.Scale : 1f); // 按种类的体型倍率
            int xp = Math.Max(0, k.Xp);
            if (rank == 1)
            {
                hp *= MathF.Max(1f, _horde.EliteHp);
                damage *= MathF.Max(1f, _horde.EliteDamage);
                radius *= MathF.Max(1f, _horde.EliteScale);
                xp *= Math.Max(1, _horde.EliteXp);
            }
            else if (rank >= 2)
            {
                rank = 2;
                hp *= MathF.Max(1f, _horde.BossHp) * MathF.Max(0f, _horde.BossHpMultiplier);
                damage *= MathF.Max(1f, _horde.BossDamage);
                radius *= MathF.Max(1f, _horde.BossScale);
                xp *= Math.Max(1, _horde.BossXp);
            }

            var m = new MonsterEntity();
            m.Id = _nextId++;
            m.Kind = kind;
            m.Rank = rank;
            m.BossId = bossId;
            m.Form = _ctx.Plane.Active;
            m.SpawnPlane = m.Form;
            m.Radius = radius;
            m.DamageScale = damage;
            m.MaxHp = MathF.Max(1f, hp);
            m.Hp = m.MaxHp;
            m.XpValue = xp;
            m.Position = _ctx.Bounds.Clamp(position, radius);
            m.Position = _ctx.Bounds.Clamp(_ctx.Obstacles.ResolveMove(m.Position, m.Position, radius, ObstacleMask.Units), radius);
            m.Terrain = _ctx.Terrain.Sample(m.Position);
            m.Alive = true;
            // 远程怪错开第一次攻击，避免同时开火
            if (kind == MonsterKind.Spore) m.AiTimer = (float)_ctx.Random.NextDouble() * MathF.Max(0.1f, k.AttackInterval);
            else if (kind == MonsterKind.Sniper) m.AiTimer = MathF.Max(0.1f, k.AttackInterval) * (0.4f + 0.6f * (float)_ctx.Random.NextDouble());
            else if (m.UsesCharge) m.AiTimer = 1f;
            if (bossId == 2) m.AiTimer = MathF.Max(0.1f, Stats(MonsterKind.Sniper).AttackInterval);
            m.SkillTimer = MathF.Max(0.1f, _horde.BossBulletInterval);
            _active.Add(m);
            AliveCount++;
            UpdateRage();
            _ctx.Events.Publish(new MonsterSpawnedEvent { MonsterId = m.Id, Penalty = false, Rank = rank });
            return m;
        }

        public void OnPlaneSwitched()
        {
            PlaneId plane = _ctx.Plane.Active;
            for (int i = 0; i < _active.Count; i++)
            {
                MonsterEntity monster = _active[i];
                if (!monster.Alive || monster.Rank >= 2) continue;
                monster.Form = plane;
                Vec2 position = _ctx.Bounds.Clamp(monster.Position, monster.Radius);
                position = _ctx.Obstacles.ResolveMove(position, position, monster.Radius, ObstacleMask.Units);
                monster.Position = _ctx.Bounds.Clamp(position, monster.Radius);
                monster.Terrain = _ctx.Terrain.Sample(monster.Position);
            }
        }

        public void Despawn(MonsterEntity monster)
        {
            if (monster == null || !monster.Alive) return;
            monster.Alive = false;
            AliveCount--;
            monster.Velocity = Vec2.Zero;
            monster.AiPhase = 0;
            if (monster.Kind == MonsterKind.Rotter || monster.BossId == 2) CreatePool(monster);
            if (monster.BossId == 3) UpdateRage();
        }

        private void UpdateRage()
        {
            bool active = false;
            for (int i = 0; i < _active.Count; i++)
                if (_active[i].Alive && _active[i].BossId == 3) { active = true; break; }
            for (int i = 0; i < _active.Count; i++)
                if (_active[i].Alive) _active[i].Enraged = active && _active[i].Rank < 2;
        }

        private float RageSpeed(MonsterEntity m)
        {
            return m.Enraged ? MathF.Max(0f, _horde.RageSpeedMultiplier) : 1f;
        }

        /// <summary>毒腐体亡语：原地留下毒潭。</summary>
        private void CreatePool(MonsterEntity m)
        {
            float radius = MathF.Max(0.1f, _horde.PoolRadius) * (m.Rank > 0 ? MathF.Sqrt(m.Radius / MathF.Max(0.1f, _horde.Radius)) : 1f);
            var pool = new PoisonPool
            {
                Id = _nextPoolId++,
                Position = m.Position,
                Radius = radius,
                Duration = MathF.Max(0.1f, _horde.PoolDuration),
                TimeLeft = MathF.Max(0.1f, _horde.PoolDuration),
                Damage = _horde.PoolDamage * MathF.Max(1f, m.DamageScale),
            };
            _pools.Add(pool);
            _ctx.Events.Publish(new PoisonPoolCreatedEvent { PoolId = pool.Id, Position = pool.Position, Radius = pool.Radius, Duration = pool.Duration });
        }

        public void ApplyBurn(MonsterEntity monster, float dps, float duration)
        {
            if (monster == null || !monster.Alive || dps <= 0f || duration <= 0f) return;
            if (!monster.Burning) monster.BurnTimer = 0f;
            monster.BurnDps = MathF.Max(monster.BurnDps, dps);
            monster.BurnLeft = MathF.Max(monster.BurnLeft, duration);
        }

        public void ApplySlow(MonsterEntity monster, float factor, float duration)
        {
            if (monster == null || !monster.Alive || duration <= 0f) return;
            monster.SlowFactor = MathF.Min(monster.SlowFactor, MathF.Max(0f, MathF.Min(1f, factor)));
            monster.SlowLeft = MathF.Max(monster.SlowLeft, duration);
        }

        public void ApplyStun(MonsterEntity monster, float duration)
        {
            if (monster == null || !monster.Alive || duration <= 0f) return;
            monster.StunLeft = MathF.Max(monster.StunLeft, duration);
        }

        public float Knockback(MonsterEntity monster, Vec2 direction, float distance)
        {
            if (monster == null || !monster.Alive || monster.BossId == 3 || distance <= 0f || direction.SqrMagnitude < 0.0001f) return 0f;
            Vec2 dir = direction.Normalized;
            int steps = Math.Max(1, (int)MathF.Ceiling(distance / 0.25f));
            float step = distance / steps;
            Vec2 start = monster.Position;
            Vec2 p = start;
            for (int i = 0; i < steps; i++)
            {
                Vec2 next = _ctx.Bounds.Clamp(_ctx.Obstacles.ResolveMove(p, p + dir * step, monster.Radius, ObstacleMask.Units), monster.Radius);
                // 被挡住（贴边滑动后在击退方向上几乎没前进）：停在这里
                if (((next.X - p.X) * dir.X + (next.Y - p.Y) * dir.Y) < step * 0.5f)
                {
                    p = next;
                    break;
                }
                p = next;
            }
            monster.Position = p;
            Vec2 moved = p - start;
            return MathF.Max(0f, moved.X * dir.X + moved.Y * dir.Y);
        }

        // ---------------- 每步更新 ----------------

        public void Tick(float dt)
        {
            Compact();
            UpdateRage();
            PlayerState player = _ctx.Player.State;
            BuildConfig builds = _ctx.Config.Builds;
            // 时间沙漏：全场敌人移速倍率（其他副武器为 1）
            _timeSlow = _ctx.SubWeapons != null ? MathF.Max(0f, _ctx.SubWeapons.MonsterSpeedMultiplier) : 1f;
            float speedCurse = (1f + MathF.Max(0f, builds.HasteSpeed) * _ctx.Progression.CurseStacks(ChestCurse.Haste)) * _timeSlow;
            float damageCurse = 1f + MathF.Max(0f, builds.FuryDamage) * _ctx.Progression.CurseStacks(ChestCurse.Fury);
            UpdateFlow(dt, player);

            int count = _active.Count;
            for (int i = 0; i < count; i++)
            {
                MonsterEntity m = _active[i];
                if (!m.Alive) continue;
                HordeKindConfig k = Stats(m.Kind);
                TickStatus(m, dt);
                if (m.ContactTimer > 0f) m.ContactTimer = MathF.Max(0f, m.ContactTimer - dt);

                Vec2 to = player.Position - m.Position;
                float dist = to.Magnitude;
                Vec2 toward = dist > 0.05f ? to / dist : Vec2.Zero;
                float speed = MathF.Max(0f, k.Speed) * m.SlowFactor * speedCurse * RageSpeed(m);
                if (m.Rank == 0) speed *= MathF.Max(0f, _horde.NormalChaseSpeedMultiplier);
                Vec2 straight = toward * speed;
                // 12/03：远程怪恢复追击 / 近战能力，和近战怪完全同一套（流场绕障 + 包抄站位）
                Vec2 chase = MeleeChase(m, player, toward, dist, straight);
                Vec2 velocity = chase;

                if (m.BossId == 3 || m.StunLeft > 0f) velocity = Vec2.Zero;
                else if (player.Alive)
                {
                    if (m.BossId == 1)
                    {
                        m.SkillTimer = MathF.Max(0f, m.SkillTimer - dt);
                        velocity = TickCharger(m, Stats(MonsterKind.Charger), player, toward, dist, chase, damageCurse, dt);
                        if (m.AiPhase == 0 && m.SkillTimer <= 0f && CanFireSpore(dist))
                        {
                            FireSpore(m, Stats(MonsterKind.Spore), damageCurse, true);
                            m.SkillTimer = MathF.Max(0.1f, _horde.BossBulletInterval);
                        }
                    }
                    else if (m.BossId == 2)
                    {
                        TickSniper(m, Stats(MonsterKind.Sniper), player, toward, dist, speed, damageCurse, dt);
                        velocity = m.AiPhase == 1 ? Vec2.Zero : chase;
                    }
                    else if (m.Rank == 1 && m.Kind == MonsterKind.Walker)
                        velocity = TickCharger(m, Stats(MonsterKind.Charger), player, toward, dist, chase, damageCurse, dt);
                    else
                    switch (m.Kind)
                    {
                        case MonsterKind.Spore:
                            TickSpore(m, k, damageCurse, dt);
                            // 和近战一样追击；可选「射程内站定」开关（默认关，直接贴上来）
                            velocity = _horde.RangedHoldStill && dist <= MathF.Max(0f, _horde.RangedFireRange)
                                ? Vec2.Zero : chase;
                            break;
                        case MonsterKind.Charger:
                            velocity = TickCharger(m, k, player, toward, dist, chase, damageCurse, dt);
                            break;
                        case MonsterKind.Sniper:
                            velocity = TickSniper(m, k, player, toward, dist, speed, damageCurse, dt);
                            // 蓄力中站定；其余时间与近战一样追击
                            if (m.AiPhase == 1) velocity = Vec2.Zero;
                            else velocity = _horde.RangedHoldStill && dist <= MathF.Max(0f, _horde.RangedFireRange)
                                ? Vec2.Zero : chase;
                            break;
                        default:
                            velocity = chase;
                            break;
                    }
                }

                m.Velocity = velocity;
                Vec2 desired = m.Position + velocity * dt;
                Vec2 resolved = m.BossId == 3 ? m.Position
                    : _ctx.Bounds.Clamp(_ctx.Obstacles.ResolveMove(m.Position, desired, m.Radius, ObstacleMask.Units), m.Radius);
                if (m.UsesCharge && m.AiPhase == 2)
                {
                    m.ChargeTravelled += Vec2.Distance(m.Position, resolved);
                    // 撞墙 / 撞边界或走满距离：冲锋结束
                    if (Vec2.SqrDistance(resolved, desired) > 0.0004f || m.ChargeTravelled >= _horde.ChargeMaxDistance) EndCharge(m, Stats(MonsterKind.Charger));
                }
                m.Position = resolved;
            }

            Separate();
            for (int i = 0; i < _active.Count; i++)
            {
                MonsterEntity m = _active[i];
                if (!m.Alive) continue;
                if (m.BossId != 3)
                    m.Position = _ctx.Bounds.Clamp(_ctx.Obstacles.ResolveMove(m.Position, m.Position, m.Radius, ObstacleMask.Units), m.Radius);
                m.Terrain = _ctx.Terrain.Sample(m.Position);
            }

            // 接触伤害（游荡尸 / 毒腐体 / 弹幕孢 / 狙击械）：每只怪每 AttackInterval 秒最多一次
            if (player.Alive)
            {
                float playerRadius = _ctx.Player.Config.EffectiveHurtRadius; // 12/01：受击半径
                for (int i = 0; i < _active.Count; i++)
                {
                    MonsterEntity m = _active[i];
                    if (!m.Alive || m.StunLeft > 0f || m.ContactTimer > 0f) continue;
                    if (!HasContactDamage(m.Kind) || (m.UsesCharge && (m.BossId != 1 || m.AiPhase != 0))) continue;
                    float reach = m.Radius + playerRadius;
                    if (Vec2.SqrDistance(m.Position, player.Position) > reach * reach) continue;
                    HordeKindConfig k = Stats(m.Kind);
                    float hitDamage = k.Damage;
                    float hitInterval = k.AttackInterval;
                    if (m.Kind == MonsterKind.Spore || m.Kind == MonsterKind.Sniper)
                    {
                        // 12/03：远程怪的接触伤害统一按普通小怪（游荡尸）为基准，弹幕孢 ×0.75、狙击械 ×1
                        HordeKindConfig normal = Stats(MonsterKind.Walker);
                        float scale = m.Kind == MonsterKind.Spore ? _horde.SporeContactScale : _horde.SniperContactScale;
                        hitDamage = normal.Damage * MathF.Max(0f, scale);
                        hitInterval = normal.AttackInterval;
                    }
                    m.ContactTimer = MathF.Max(0.1f, hitInterval);
                    _ctx.Combat.DamagePlayer(hitDamage * m.DamageScale * damageCurse, DamageSource.Monster);
                    if (!player.Alive) break;
                }
            }

            TickPools(dt, player, damageCurse);
            TickBurn(dt);
        }

        // ---------------- 12/03：近战绕障 / 包抄，远程关卡 ----------------

        /// <summary>会贴脸造成接触伤害的种类（12/03：远程怪也恢复近战能力）。</summary>
        private static bool HasContactDamage(MonsterKind kind)
        {
            return kind == MonsterKind.Walker || kind == MonsterKind.Rotter
                || kind == MonsterKind.Spore || kind == MonsterKind.Sniper;
        }

        /// <summary>按间隔重建流场；玩家挪动超过半格时也提前重建（160 只怪共用这一张表）。</summary>
        private void UpdateFlow(float dt, PlayerState player)
        {
            if (!_horde.FlowPathing) return;
            _flowTimer -= dt;
            float cell = MathF.Max(0.25f, _horde.FlowCellSize);
            if (_flowTimer > 0f && Vec2.SqrDistance(_flowPlayer, player.Position) <= cell * cell) return;
            _flow.Rebuild(player.Position, cell, MathF.Max(0.05f, _horde.Radius + 0.15f));
            _flowTimer = MathF.Max(0.05f, _horde.FlowRecomputeInterval);
            _flowPlayer = player.Position;
        }

        /// <summary>
        /// 近战怪的追击速度：
        /// · 距离近且视线通畅 → 朝自己的包抄站位槽走（分散到玩家两侧，不排成一条线）；
        /// · 否则 → 沿流场下降方向绕开遮挡物。
        /// 结果仍然交给 ResolveMove 落地，不绕过遮挡系统。
        /// </summary>
        private Vec2 MeleeChase(MonsterEntity m, PlayerState player, Vec2 toward, float dist, Vec2 straight)
        {
            if (!_horde.FlowPathing) return straight;
            float speed = straight.Magnitude;
            if (speed <= 0.0001f) return straight;

            // 已经贴身：停住，接触伤害交给 ContactTimer 的节奏（和旧行为一致，也不会把玩家顶开）
            float reach = m.Radius + _ctx.Player.Config.EffectiveHurtRadius;
            if (dist <= reach * 0.98f) return Vec2.Zero;

            bool los = _flow.SegmentClear(m.Position, player.Position);
            if (dist <= MathF.Max(0.2f, _horde.FlankDistance) && los)
            {
                Vec2 slot = SlotTarget(m, player);
                Vec2 d = slot - m.Position;
                if (d.SqrMagnitude > 0.0004f) return d.Normalized * speed;
                return straight;
            }

            Vec2 dir = _flow.Direction(m.Position, toward);
            return dir.SqrMagnitude > 0.0001f ? dir * speed : straight;
        }

        /// <summary>包抄站位点：带滞后的角度 + 站位被遮挡时就近换角度。</summary>
        private Vec2 SlotTarget(MonsterEntity m, PlayerState player)
        {
            // 站位半径不能超过「接触距离」太多，否则到位后够不到玩家、打不出接触伤害
            float reach = m.Radius + _ctx.Player.Config.EffectiveHurtRadius;
            float radius = MathF.Max(0.3f, MathF.Min(_horde.FlankRadius, reach - 0.06f));
            float hyst = MathF.Max(0f, _horde.FlankHysteresis);
            if (!m.SlotAssigned || Vec2.Distance(m.SlotAnchor, player.Position) > hyst)
            {
                m.SlotAngle = PickSlotAngle(m, player, radius);
                m.SlotAnchor = player.Position;
                m.SlotAssigned = true;
            }
            return player.Position + Vec2.FromAngle(m.SlotAngle) * radius;
        }

        private float PickSlotAngle(MonsterEntity m, PlayerState player, float radius)
        {
            float angle = Hash01(m.Id) * MathF.PI * 2f;
            float bias = Math.Clamp(_horde.FlankBias, 0f, 1f);
            Vec2 move = player.MoveDir;
            if (bias > 0f && move.SqrMagnitude > 0.01f)
            {
                // 垂直于移动方向的两侧（左右各分一半），按 bias 把随机角往两侧拉
                float perp = MathF.Atan2(-move.X, move.Y) + (((m.Id & 1) == 0) ? 0f : MathF.PI);
                angle = LerpAngle(angle, perp, bias);
            }
            for (int step = 0; step <= 6; step++)
            {
                float sign = (((m.Id + step) & 1) == 0) ? 1f : -1f;
                float cand = step == 0 ? angle : angle + sign * step * (MathF.PI / 12f);
                Vec2 p = player.Position + Vec2.FromAngle(cand) * radius;
                if (!_flow.BlockedAt(p)) return cand;
            }
            return angle;
        }

        /// <summary>稳定的 id → [0,1)（同一只怪每次都得到同一个基础角）。</summary>
        private static float Hash01(int id)
        {
            uint h = (uint)id * 2654435761u;
            h ^= h >> 15;
            h *= 2246822519u;
            h ^= h >> 13;
            return (h & 0xFFFFFFu) / 16777216f;
        }

        private static float LerpAngle(float a, float b, float t)
        {
            float d = b - a;
            while (d > MathF.PI) d -= MathF.PI * 2f;
            while (d < -MathF.PI) d += MathF.PI * 2f;
            return a + d * t;
        }

        private static void TickStatus(MonsterEntity m, float dt)
        {
            if (m.SlowLeft > 0f)
            {
                m.SlowLeft = MathF.Max(0f, m.SlowLeft - dt);
                if (m.SlowLeft <= 0f) m.SlowFactor = 1f;
            }
            if (m.StunLeft > 0f) m.StunLeft = MathF.Max(0f, m.StunLeft - dt);
        }

        /// <summary>
        /// 弹幕孢：每 AttackInterval 秒朝玩家当前位置发射一枚弹幕（直线飞行，不追踪）。
        /// 精英 / Boss 也只发一枚（伤害 / 体型按倍率）。玩家和它完全重合时随机一个方向。
        /// </summary>
        private void TickSpore(MonsterEntity m, HordeKindConfig k, float damageCurse, float dt)
        {
            m.AiTimer -= dt;
            if (m.AiTimer > 0f) return;
            float toPlayer = Vec2.Distance(m.Position, _ctx.Player.State.Position);
            if (!CanFireSpore(toPlayer))
            {
                m.AiTimer = 0.25f;
                return;
            }
            m.AiTimer = MathF.Max(0.1f, k.AttackInterval);
            FireSpore(m, k, damageCurse, false);
        }

        private bool CanFireSpore(float distance)
        {
            return distance >= MathF.Max(0f, _horde.SporeMinFireRange)
                && distance <= MathF.Max(0f, _horde.RangedFireRange);
        }

        private void FireSpore(MonsterEntity m, HordeKindConfig k, float damageCurse, bool radial)
        {
            Vec2 to = _ctx.Player.State.Position - m.Position;
            Vec2 dir = to.SqrMagnitude > 0.0001f ? to.Normalized : Vec2.FromAngle((float)_ctx.Random.NextDouble() * MathF.PI * 2f);
            float speed = MathF.Max(0.1f, _horde.SporeBulletSpeed);
            float life = MathF.Max(0.1f, _horde.SporeBulletLifetime);
            int count = Math.Max(1, radial ? _horde.BossBulletCount : m.Rank == 1 ? _horde.EliteSporeBulletCount : 1);
            for (int i = 0; i < count; i++)
            {
                float angle = radial ? 2f * MathF.PI * i / count
                    : (i - (count - 1) * 0.5f) * _horde.EliteSporeSpreadAngle * MathF.PI / 180f;
                float c = MathF.Cos(angle), s = MathF.Sin(angle);
                Vec2 shot = new Vec2(dir.X * c - dir.Y * s, dir.X * s + dir.Y * c);
                _ctx.Projectiles.SpawnEnemy(m.Position + shot * m.Radius, shot * speed, _horde.SporeBulletRadius,
                    k.Damage * m.DamageScale * damageCurse, life, speed * life, EnemyProjectileKind.Bubble);
            }
        }

        /// <summary>疾冲兽：0 追击（冷却）→ 1 蓄力（锁定方向，不动）→ 2 冲锋（一次冲锋最多撞一次）。</summary>
        private Vec2 TickCharger(MonsterEntity m, HordeKindConfig k, PlayerState player, Vec2 toward, float dist, Vec2 chase, float damageCurse, float dt)
        {
            if (m.AiPhase == 0)
            {
                if (m.AiTimer > 0f) m.AiTimer -= dt;
                if (m.AiTimer <= 0f && dist <= k.Range + (m.BossId > 0 ? 0f : m.Radius))
                {
                    m.AiPhase = 1;
                    m.AiTimer = MathF.Max(0.01f, k.Windup);
                    m.AttackDirection = toward.SqrMagnitude > 0.5f ? toward : Vec2.Right;
                    return Vec2.Zero;
                }
                return chase;
            }
            if (m.AiPhase == 1)
            {
                m.AiTimer -= dt;
                if (m.AiTimer > 0f) return Vec2.Zero;
                m.AiPhase = 2;
                m.ChargeTravelled = 0f;
                m.ContactTimer = 0f;
                m.TargetPosition = Vec2.Zero; // X 用作「本次冲锋已撞过」的标记
            }
            // 冲锋
            Vec2 velocity = m.AttackDirection * MathF.Max(0f, _horde.ChargeSpeed) * m.SlowFactor * _timeSlow * RageSpeed(m);
            float reach = m.Radius + _ctx.Player.Config.EffectiveHurtRadius; // 12/01：受击半径
            if (m.TargetPosition.X < 0.5f && Vec2.SqrDistance(m.Position, player.Position) <= reach * reach)
            {
                m.TargetPosition = new Vec2(1f, 0f);
                float damage = m.BossId == 1 ? k.Damage : Stats(m.Kind).Damage;
                _ctx.Combat.DamagePlayer(damage * m.DamageScale * damageCurse, DamageSource.Monster);
                m.ContactTimer = MathF.Max(0.1f, Stats(MonsterKind.Walker).AttackInterval);
            }
            return velocity;
        }

        private static void EndCharge(MonsterEntity m, HordeKindConfig k)
        {
            m.AiPhase = 0;
            m.AiTimer = MathF.Max(0.1f, k.AttackInterval);
            m.ChargeTravelled = 0f;
        }

        /// <summary>
        /// 只编排激光：冷却完成且玩家在范围内就锁定方向蓄力，随后发射长距离激光。
        /// 蓄力中站定；其他阶段的追击由 Tick 编排。2 号 Boss 复用此攻击。
        /// </summary>
        private Vec2 TickSniper(MonsterEntity m, HordeKindConfig k, PlayerState player, Vec2 toward, float dist, float speed, float damageCurse, float dt)
        {
            if (m.AiPhase == 1)
            {
                m.AiTimer -= dt;
                if (m.AiTimer > 0f) return Vec2.Zero;
                FireLaser(m, k, player, damageCurse);
                m.AiPhase = 0;
                m.AiTimer = MathF.Max(0.1f, k.AttackInterval);
                return Vec2.Zero;
            }

            m.AiTimer -= dt;
            if (m.AiTimer <= 0f)
            {
                float fireRange = MathF.Max(0f, _horde.RangedFireRange);
                if (dist <= fireRange)
                {
                    m.AiPhase = 1;
                    m.AiTimer = MathF.Max(0.01f, k.Windup);
                    m.AttackDirection = toward.SqrMagnitude > 0.5f ? toward : Vec2.Right;
                    _ctx.Events.Publish(new LaserAttackWarnedEvent
                    {
                        MonsterId = m.Id,
                        Origin = m.Position, Direction = m.AttackDirection, Plane = _ctx.Plane.Active,
                        WarningSeconds = m.AiTimer, Range = LaserLength,
                    });
                }
                else m.AiTimer = 0.25f; // 超出开火范围：过一会儿再看
            }
            return Vec2.Zero;
        }

        /// <summary>激光长度：边界对角线（= 横穿全屏）。</summary>
        private float LaserLength
        {
            get
            {
                Vec2 size = _ctx.Bounds.Rect.Size;
                return MathF.Sqrt(size.X * size.X + size.Y * size.Y);
            }
        }

        private void FireLaser(MonsterEntity m, HordeKindConfig k, PlayerState player, float damageCurse)
        {
            float length = LaserLength;
            Vec2 end = m.Position + m.AttackDirection * length;
            float halfWidth = LaserHalfWidth(m);
            float reach = halfWidth + _ctx.Player.Config.EffectiveHurtRadius; // 12/01：受击半径
            bool hit = player.Alive && SegmentSqrDistance(player.Position, m.Position, end) <= reach * reach;
            if (hit) _ctx.Combat.DamagePlayer(k.Damage * m.DamageScale * damageCurse, DamageSource.Laser);
            _ctx.Events.Publish(new LaserFiredEvent { MonsterId = m.Id, Yellow = m.Rank == 1,
                Origin = m.Position, Direction = m.AttackDirection, Range = length, Width = halfWidth, HitPlayer = hit });
        }

        private float LaserHalfWidth(MonsterEntity m) { return _horde.LaserHalfWidth(m.Radius); }

        /// <summary>毒潭：按 PoolInterval 结算；玩家站在任意一个毒潭里就掉一次血（多个毒潭不叠加，取最大）。</summary>
        private void TickPools(float dt, PlayerState player, float damageCurse)
        {
            for (int i = _pools.Count - 1; i >= 0; i--)
            {
                _pools[i].TimeLeft -= dt;
                if (_pools[i].TimeLeft <= 0f) _pools.RemoveAt(i);
            }
            if (_pools.Count == 0)
            {
                _poolTimer = 0f;
                return;
            }
            float interval = MathF.Max(0.05f, _horde.PoolInterval);
            _poolTimer += dt;
            while (_poolTimer >= interval)
            {
                _poolTimer -= interval;
                if (!player.Alive) return;
                float damage = 0f;
                for (int i = 0; i < _pools.Count; i++)
                {
                    PoisonPool pool = _pools[i];
                    if (!PoolArmed(pool)) continue; // 12/01：展开中 / 消退中不伤害
                    PoisonPoolFootprint[] frames = _ctx.Config.PoisonPoolFootprints;
                    EffectPlaybackConfig playback = _ctx.Config.Arsenal.Effects.PoisonPool;
                    int frame = PoisonPoolFootprint.FrameIndex(pool, playback, frames != null ? frames.Length : 0);
                    // 素材缺失时不产生不可见的圆形伤害区。
                    if (frame < 0 || frames[frame] == null) continue;
                    float width = PoisonPoolFootprint.WorldWidth(pool, playback);
                    if (frames[frame].OverlapsCircle((player.Position - pool.Position) / width, _ctx.Player.Config.EffectiveHurtRadius / width))
                        damage = MathF.Max(damage, pool.Damage);
                }
                if (damage > 0f) _ctx.Combat.DamagePlayer(damage * damageCurse, DamageSource.Poison);
            }
        }

        private bool PoolArmed(PoisonPool pool) { return _horde.PoolArmed(pool); }

        private void TickBurn(float dt)
        {
            float interval = MathF.Max(0.02f, _ctx.Config.Environment.DotTickInterval);
            for (int i = 0; i < _active.Count; i++)
            {
                MonsterEntity m = _active[i];
                if (!m.Alive || !m.Burning) continue;
                m.BurnLeft -= dt;
                m.BurnTimer += dt;
                while (m.BurnTimer >= interval && m.Alive)
                {
                    m.BurnTimer -= interval;
                    _ctx.Combat.DamageMonster(m, m.BurnDps * interval, DamageSource.Burn);
                }
                if (m.BurnLeft <= 0f)
                {
                    m.BurnLeft = 0f;
                    m.BurnDps = 0f;
                    m.BurnTimer = 0f;
                }
            }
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

        private void Separate()
        {
            for (int i = 0; i < _active.Count; i++)
            {
                MonsterEntity a = _active[i];
                if (!a.Alive) continue;
                for (int j = i + 1; j < _active.Count; j++)
                {
                    MonsterEntity b = _active[j];
                    if (!b.Alive) continue;
                    float minDist = a.Radius + b.Radius;
                    Vec2 d = a.Position - b.Position;
                    float sq = d.SqrMagnitude;
                    if (sq >= minDist * minDist) continue;

                    float dist = MathF.Sqrt(sq);
                    Vec2 dir = dist > 0.0001f ? d / dist : Vec2.FromAngle(a.Id * 2.399f); // 完全重合时按 Id 给固定方向
                    float push = MathF.Min(MaxSeparationStep, (minDist - dist) * 0.5f * SeparationStrength);
                    // 大体型（精英 / Boss）推小怪更多、自己被推得更少
                    float total = a.Radius + b.Radius;
                    if (a.BossId == 3 && b.BossId == 3) continue;
                    if (a.BossId == 3) b.Position -= dir * (push * 2f);
                    else if (b.BossId == 3) a.Position += dir * (push * 2f);
                    else
                    {
                        a.Position += dir * (push * 2f * b.Radius / total);
                        b.Position -= dir * (push * 2f * a.Radius / total);
                    }
                }
            }
        }

        /// <summary>把死亡的实体移出列表（交换删除，不保持顺序）。</summary>
        private void Compact()
        {
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                if (_active[i].Alive) continue;
                int last = _active.Count - 1;
                _active[i] = _active[last];
                _active.RemoveAt(last);
            }
        }

        // ---------------- 空间查询 ----------------

        public void QueryCircle(Vec2 center, float radius, List<MonsterEntity> results)
        {
            results.Clear();
            for (int i = 0; i < _active.Count; i++)
            {
                MonsterEntity m = _active[i];
                if (!m.Alive) continue;
                float r = radius + m.Radius;
                if (Vec2.SqrDistance(center, m.Position) <= r * r) results.Add(m);
            }
        }

        public void QuerySegment(Vec2 a, Vec2 b, float halfWidth, List<MonsterEntity> results)
        {
            results.Clear();
            for (int i = 0; i < _active.Count; i++)
            {
                MonsterEntity m = _active[i];
                if (!m.Alive) continue;
                float r = halfWidth + m.Radius;
                if (SegmentSqrDistance(m.Position, a, b) <= r * r) results.Add(m);
            }
        }

        public MonsterEntity GetNearest(Vec2 from, float range)
        {
            MonsterEntity best = null;
            float bestSq = range * range;
            for (int i = 0; i < _active.Count; i++)
            {
                MonsterEntity m = _active[i];
                if (!m.Alive) continue;
                float sq = Vec2.SqrDistance(from, m.Position);
                if (sq > bestSq) continue;
                bestSq = sq;
                best = m;
            }
            return best;
        }
    }
}
