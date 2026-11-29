using System;
using System.Collections.Generic;
using Turn.Core;

namespace Turn.Weapons
{
    /// <summary>
    /// 手里剑（11/29 重做，旧的「停住旋转」版见 _backup_20261129_shuriken）。
    /// 常态：Count 枚手里剑环绕玩家（环绕中的枚数 = 弹药）。每 ThrowInterval 秒抛出一枚，随机锁定场上敌人追踪，
    ///       飞行路径伤害（穿过多只时逐只衰减）；追到一个就换下一个随机目标。每次锁定记一次【追踪计数】
    ///       （抛出时第一次锁定也算，上限 TrackCap）。在外的手里剑一直追踪，直到翻滚回收。
    ///       环绕中的手里剑持续伤害贴身的敌人（环绕守护）。
    /// 爆发（进入亚空间的瞬间）：收回全部在外的手里剑；每一枚按自己的追踪计数，从玩家出发立刻再追踪同等数量的随机敌人，
    ///       每段路径都造成伤害（DamageSource.Burst，伤害在这一刻全部结算，表现层按 ShurikenChaseEvent 的路线在亚空间里慢慢画）。
    ///       回到常态空间时回到环绕，开始新一轮计数。
    /// 切走主武器：全部手里剑消失、计数清空；切回来时重新生成满数环绕。
    /// 写：怪物身上的 ShurikenMarkLeft / ShurikenMarkBonus（「破绽」词条）。
    /// </summary>
    public sealed class ShurikenWeapon : WeaponBehavior
    {
        private enum StarState { Orbit, Hunt, Chase }

        private sealed class Star
        {
            public StarState State;
            public Vec2 Position;
            public Vec2 Velocity;
            public MonsterEntity Target;
            /// <summary>本轮追踪计数（不超过上限）。</summary>
            public int Count;
            /// <summary>「猎杀」词条：击杀临时加的计数（本轮有效，可以超过上限）。</summary>
            public int Bonus;
            /// <summary>这一段（锁定后到追到）已经穿过几只：路径伤害按它衰减。</summary>
            public int LegHits;
            /// <summary>这一段飞了多久：太久追不到就换目标（不记计数）。</summary>
            public float LegTime;
            public bool Stabbed;
            /// <summary>同一只怪下一次能再被这枚命中的时间（_clock）。</summary>
            public readonly Dictionary<int, float> NextHit = new Dictionary<int, float>();
            /// <summary>这一轮命中每只怪的次数（「专注」词条）。</summary>
            public readonly Dictionary<int, int> HitsOn = new Dictionary<int, int>();

            public void ResetRound()
            {
                Target = null;
                Count = 0;
                Bonus = 0;
                LegHits = 0;
                LegTime = 0f;
                Stabbed = false;
                NextHit.Clear();
                HitsOn.Clear();
            }
        }

        /// <summary>一段追踪超过这么久还没追到就换目标。</summary>
        private const float MaxLegTime = 2.5f;

        private readonly List<Star> _stars = new List<Star>();
        private readonly List<MonsterEntity> _query = new List<MonsterEntity>();
        private readonly List<MonsterEntity> _stabQuery = new List<MonsterEntity>();
        private readonly List<MonsterEntity> _candidates = new List<MonsterEntity>();
        private readonly HashSet<MonsterEntity> _guardHit = new HashSet<MonsterEntity>();
        private readonly HashSet<int> _visited = new HashSet<int>();
        private readonly List<Vec2> _route = new List<Vec2>();
        private readonly List<int> _prune = new List<int>();
        private float _orbitAngle;
        private float _guardTimer;
        private float _clock;
        private bool _marksActive;

        public ShurikenWeapon(WeaponKit kit) : base(kit) { }

        private ShurikenConfig Cfg { get { return Kit.Arsenal.Shuriken; } }

        public override WeaponKind Kind { get { return WeaponKind.Shuriken; } }

        /// <summary>弹药上限 = 手里剑总数 = 初始数量 + 「千刃」。</summary>
        public override int BaseAmmo
        {
            get
            {
                int extra = Kit.Ctx.Progression != null ? (int)MathF.Round(Kit.Value(BuildId.ShurikenCount)) : 0;
                return Math.Max(1, Cfg.Count + extra);
            }
        }

        public override BuildId? RateBuild { get { return BuildId.ShurikenThrowRate; } }
        public override float BaseInterval { get { return Cfg.ThrowInterval; } }
        public override float TargetRange { get { return Cfg.TargetRange; } }

        /// <summary>弹药 = 没在外面追踪的手里剑（环绕中 + 亚空间里正在追加追踪、马上回来的）。</summary>
        public override bool OwnsAmmo { get { return true; } }
        public override int OwnAmmo { get { return Count(StarState.Orbit) + Count(StarState.Chase); } }

        /// <summary>在外追踪中的手里剑的追踪计数之和（HUD 显示「下一次翻滚追加几段」）。</summary>
        public int TrackTotal
        {
            get
            {
                int total = 0;
                for (int i = 0; i < _stars.Count; i++) if (_stars[i].State == StarState.Hunt) total += _stars[i].Count;
                return total;
            }
        }

        /// <summary>「刃甲」：有手里剑环绕时减伤（最多 60%）。</summary>
        public override float PlayerDamageTakenMultiplier
        {
            get
            {
                if (!Equipped || Count(StarState.Orbit) == 0) return 1f;
                return 1f - MathF.Min(0.6f, MathF.Max(0f, Kit.Value(BuildId.ShurikenGuardArmor)));
            }
        }

        private bool Equipped { get { return Kit.Ctx.Loadout != null && Kit.Ctx.Loadout.Equipped == WeaponKind.Shuriken; } }
        private int TrackCap { get { return Math.Max(1, Cfg.TrackCap + (int)MathF.Round(Kit.Value(BuildId.ShurikenTrackCap))); } }
        private float HuntSpeed { get { return MathF.Max(0.5f, Cfg.HuntSpeed * (1f + Kit.Value(BuildId.ShurikenHuntSpeed))); } }
        private float DamageBonus { get { return 1f + Kit.Value(BuildId.ShurikenPathDamage); } }

        private int Count(StarState state)
        {
            int n = 0;
            for (int i = 0; i < _stars.Count; i++) if (_stars[i].State == state) n++;
            return n;
        }

        // ---------------- 常态：抛出 ----------------

        public override void Fire(Vec2 origin, MonsterEntity target)
        {
            MonsterEntity lockOn = PickRandom(Kit.PlayerPosition, Cfg.TargetRange, null) ?? target;
            Star s = PickOrbitStar(lockOn != null ? lockOn.Position : origin);
            if (s == null) return;
            s.ResetRound();
            s.State = StarState.Hunt;
            Vec2 aim = lockOn != null ? lockOn.Position : origin + Vec2.Right;
            s.Velocity = WeaponKit.Direction(s.Position, aim) * HuntSpeed;
            Lock(s, lockOn); // 发射时的第一次锁定计入追踪计数
        }

        /// <summary>离目标方向最近的那一枚环绕手里剑先飞出去。</summary>
        private Star PickOrbitStar(Vec2 toward)
        {
            Star best = null;
            float bestSq = float.MaxValue;
            for (int i = 0; i < _stars.Count; i++)
            {
                Star s = _stars[i];
                if (s.State != StarState.Orbit) continue;
                float sq = Vec2.SqrDistance(s.Position, toward);
                if (sq < bestSq)
                {
                    bestSq = sq;
                    best = s;
                }
            }
            return best;
        }

        /// <summary>锁定新目标：记一次追踪计数（不超过上限），刚好满额时触发「满额刺击」。</summary>
        private void Lock(Star s, MonsterEntity target)
        {
            s.Target = target;
            s.LegHits = 0;
            s.LegTime = 0f;
            if (target == null) return;
            int cap = TrackCap;
            if (s.Count >= cap) return;
            s.Count++;
            if (s.Count >= cap && !s.Stabbed && Kit.Has(BuildId.ShurikenFullStab))
            {
                s.Stabbed = true;
                Stab(s.Position);
            }
        }

        /// <summary>以玩家为中心 range 内随机一只存活的怪；只有 exclude 这一只时也返回它（反复追同一只）。</summary>
        private MonsterEntity PickRandom(Vec2 center, float range, MonsterEntity exclude)
        {
            _candidates.Clear();
            IReadOnlyList<MonsterEntity> all = Kit.Ctx.Monsters.Active;
            float rangeSq = range * range;
            MonsterEntity excluded = null;
            for (int i = 0; i < all.Count; i++)
            {
                MonsterEntity m = all[i];
                if (!m.Alive || Vec2.SqrDistance(center, m.Position) > rangeSq) continue;
                if (m == exclude)
                {
                    excluded = m;
                    continue;
                }
                _candidates.Add(m);
            }
            MonsterEntity pick = _candidates.Count > 0 ? _candidates[Kit.Ctx.Random.Next(_candidates.Count)] : excluded;
            _candidates.Clear();
            return pick;
        }

        // ---------------- 常态：每步 ----------------

        public override void TickAlways(float dt)
        {
            TickMarks(dt);
            if (!Equipped)
            {
                // 不是当前主武器：手里剑全部消失（切回来时重新生成满数环绕）
                if (_stars.Count > 0) _stars.Clear();
                return;
            }
            _clock += dt;
            int total = BaseAmmo;
            while (_stars.Count < total) _stars.Add(new Star { State = StarState.Orbit, Position = Kit.PlayerPosition });

            _orbitAngle += Cfg.OrbitSpeed * dt;
            PlaceOrbit();
            for (int i = 0; i < _stars.Count; i++)
                if (_stars[i].State == StarState.Hunt) TickHunt(_stars[i], dt);
            TickGuard(dt);
        }

        private void PlaceOrbit()
        {
            int n = Count(StarState.Orbit);
            if (n == 0) return;
            Vec2 player = Kit.PlayerPosition;
            int k = 0;
            for (int i = 0; i < _stars.Count; i++)
            {
                Star s = _stars[i];
                if (s.State != StarState.Orbit) continue;
                s.Position = player + Vec2.FromAngle(_orbitAngle + k * MathF.PI * 2f / n) * Cfg.OrbitRadius;
                k++;
            }
        }

        private void TickHunt(Star s, float dt)
        {
            Vec2 player = Kit.PlayerPosition;
            MonsterEntity t = s.Target;
            float keepRange = Cfg.TrackRange * 1.5f;
            if (t == null || !t.Alive || Vec2.SqrDistance(player, t.Position) > keepRange * keepRange || s.LegTime > MaxLegTime)
            {
                // 目标丢了（被别的打死 / 跑太远 / 太久追不到）：换一个随机目标，不记追踪计数
                t = PickRandom(player, Cfg.TrackRange, t != null && t.Alive ? t : null);
                s.Target = t;
                s.LegHits = 0;
                s.LegTime = 0f;
            }
            s.LegTime += dt;

            float speed = HuntSpeed;
            Vec2 dir = s.Velocity.SqrMagnitude > 0.0001f ? s.Velocity.Normalized : Vec2.Right;
            // 没有敌人时回到玩家身边盘旋待命
            Vec2 aim = t != null ? t.Position : player;
            dir = Steer(dir, WeaponKit.Direction(s.Position, aim), MathF.Max(30f, Cfg.TurnRate) * dt);

            Vec2 from = s.Position;
            Vec2 to = from + dir * (speed * dt);
            if (Kit.Ctx.Obstacles.SegmentBlocked(from, to, 0.1f, ObstacleMask.Projectiles))
            {
                // 撞上遮挡物：弹开，换个目标（不记计数）
                s.Velocity = dir * -speed;
                s.Target = PickRandom(player, Cfg.TrackRange, t);
                s.LegHits = 0;
                s.LegTime = 0f;
                return;
            }
            to = Kit.Ctx.Bounds.Clamp(to, 0.1f);
            s.Velocity = dir * speed;
            s.Position = to;
            PathHit(s, from, to);

            if (t != null && (!t.Alive || Vec2.Distance(to, t.Position) <= Cfg.ReachRadius + t.Radius))
            {
                // 追到了（或者路上把它打死了）：换下一个随机目标，记一次追踪计数
                Lock(s, PickRandom(player, Cfg.TrackRange, t));
            }
        }

        /// <summary>把方向 current 朝 desired 转，最多 maxDegrees 度。</summary>
        private static Vec2 Steer(Vec2 current, Vec2 desired, float maxDegrees)
        {
            float cross = current.X * desired.Y - current.Y * desired.X;
            float dot = WeaponKit.Dot(current, desired);
            float angle = MathF.Atan2(cross, dot) * (180f / MathF.PI);
            if (MathF.Abs(angle) <= maxDegrees) return desired;
            return WeaponKit.Rotate(current, MathF.Sign(angle) * maxDegrees).Normalized;
        }

        /// <summary>常态路径伤害：本步线段扫到的怪；同一枚对同一只有再次命中间隔；穿过多只逐只衰减（「无阻」取消）。</summary>
        private void PathHit(Star s, Vec2 a, Vec2 b)
        {
            Kit.Ctx.Monsters.QuerySegment(a, b, Cfg.HitWidth, _query);
            float baseDamage = Cfg.PathDamage * DamageBonus;
            float killTrack = Kit.Value(BuildId.ShurikenKillTrack);
            for (int i = 0; i < _query.Count; i++)
            {
                MonsterEntity m = _query[i];
                if (!m.Alive) continue;
                float next;
                if (s.NextHit.TryGetValue(m.Id, out next) && next > _clock) continue;
                s.NextHit[m.Id] = _clock + MathF.Max(0.05f, Cfg.RehitInterval);
                float damage = baseDamage * Falloff(s.LegHits) * Ramp(s, m);
                s.LegHits++;
                Kit.Lifesteal(Kit.Hit(m, damage, DamageSource.Weapon), BuildId.ShurikenDrain);
                if (!m.Alive && Kit.Chance(killTrack)) s.Bonus++; // 「猎杀」
            }
            _query.Clear();
            if (s.NextHit.Count > 128) Prune(s);
        }

        private void Prune(Star s)
        {
            _prune.Clear();
            foreach (KeyValuePair<int, float> pair in s.NextHit) if (pair.Value <= _clock) _prune.Add(pair.Key);
            for (int i = 0; i < _prune.Count; i++) s.NextHit.Remove(_prune[i]);
            _prune.Clear();
        }

        private float Falloff(int pierced)
        {
            if (pierced <= 0 || Kit.Has(BuildId.ShurikenNoFalloff)) return 1f;
            return MathF.Max(Cfg.MinFalloff, MathF.Pow(Cfg.PierceFalloff, pierced));
        }

        /// <summary>「专注」：同一枚这一轮第 n 次命中同一只，伤害 ×(1 + 每层 × (n − 1))。</summary>
        private float Ramp(Star s, MonsterEntity m)
        {
            int hits;
            s.HitsOn.TryGetValue(m.Id, out hits);
            hits++;
            s.HitsOn[m.Id] = hits;
            return 1f + Kit.Value(BuildId.ShurikenFocusRamp) * (hits - 1);
        }

        /// <summary>环绕守护：每 GuardInterval 秒伤害贴着环绕手里剑的敌人（同一只一次只算一枚）；「缠刃」顺带减速环绕范围内的敌人。</summary>
        private void TickGuard(float dt)
        {
            if (Count(StarState.Orbit) == 0) return;
            _guardTimer -= dt;
            if (_guardTimer > 0f) return;
            float interval = MathF.Max(0.05f, Cfg.GuardInterval);
            _guardTimer = MathF.Max(0f, _guardTimer + interval);

            _guardHit.Clear();
            for (int i = 0; i < _stars.Count; i++)
            {
                if (_stars[i].State != StarState.Orbit) continue;
                Kit.Ctx.Monsters.QueryCircle(_stars[i].Position, Cfg.GuardRadius, _query);
                for (int k = 0; k < _query.Count; k++) if (_query[k].Alive) _guardHit.Add(_query[k]);
                _query.Clear();
            }
            float damage = Cfg.GuardDamage * (1f + Kit.Value(BuildId.ShurikenGuardDamage));
            foreach (MonsterEntity m in _guardHit) Kit.Lifesteal(Kit.Hit(m, damage, DamageSource.Weapon), BuildId.ShurikenDrain);
            _guardHit.Clear();

            float slow = Kit.Value(BuildId.ShurikenGuardSlow);
            if (slow <= 0f) return;
            Kit.Ctx.Monsters.QueryCircle(Kit.PlayerPosition, Cfg.OrbitRadius + Cfg.GuardRadius, _query);
            for (int k = 0; k < _query.Count; k++)
                if (_query[k].Alive) Kit.Ctx.Monsters.ApplySlow(_query[k], 1f - MathF.Min(0.6f, slow), interval * 1.5f);
            _query.Clear();
        }

        /// <summary>「破绽」的易伤计时（亚空间里武器暂停，计时也跟着停）。</summary>
        private void TickMarks(float dt)
        {
            if (!_marksActive) return;
            bool any = false;
            IReadOnlyList<MonsterEntity> all = Kit.Ctx.Monsters.Active;
            for (int i = 0; i < all.Count; i++)
            {
                MonsterEntity m = all[i];
                if (m.ShurikenMarkLeft <= 0f) continue;
                m.ShurikenMarkLeft = MathF.Max(0f, m.ShurikenMarkLeft - dt);
                if (m.ShurikenMarkLeft <= 0f) m.ShurikenMarkBonus = 0f;
                else any = true;
            }
            _marksActive = any;
        }

        /// <summary>「满额刺击」：以 at 为中心的一次范围刺击。</summary>
        private void Stab(Vec2 at)
        {
            float radius = Kit.Value2(BuildId.ShurikenFullStab) > 0f ? Kit.Value2(BuildId.ShurikenFullStab) : 1.5f;
            float damage = Cfg.StabDamage * Kit.Value(BuildId.ShurikenFullStab) * DamageBonus;
            Kit.Ctx.Monsters.QueryCircle(at, radius, _stabQuery);
            int hits = 0;
            for (int i = 0; i < _stabQuery.Count; i++)
            {
                if (!_stabQuery[i].Alive) continue;
                Kit.Lifesteal(Kit.Hit(_stabQuery[i], damage, DamageSource.Weapon), BuildId.ShurikenDrain);
                hits++;
            }
            _stabQuery.Clear();
            Kit.Ctx.Events.Publish(new ShurikenStabEvent { Position = at, Radius = radius, Hits = hits });
        }

        // ---------------- 爆发：回收 + 追加追踪 ----------------

        public override void Burst()
        {
            Vec2 player = Kit.PlayerPosition;
            float recall = Kit.Value(BuildId.ShurikenRecallCut);
            for (int i = 0; i < _stars.Count; i++)
            {
                Star s = _stars[i];
                if (s.State != StarState.Hunt) continue;
                Vec2 from = s.Position;
                int hits = 0;
                if (recall > 0f)
                {
                    // 「归刃」：回收路径也造成伤害
                    Kit.Ctx.Monsters.QuerySegment(from, player, Cfg.BurstWidth, _query);
                    float damage = Cfg.PathDamage * DamageBonus * recall;
                    for (int k = 0; k < _query.Count; k++)
                    {
                        if (!_query[k].Alive) continue;
                        Kit.Lifesteal(Kit.Hit(_query[k], damage, DamageSource.Burst), BuildId.ShurikenDrain);
                        hits++;
                    }
                    _query.Clear();
                }
                Kit.Ctx.Events.Publish(new ShurikenRecalledEvent { From = from, To = player, Width = Cfg.BurstWidth, Hits = hits });
                Chase(s, player, s.Count + s.Bonus);
                s.State = StarState.Chase;
                s.Position = player;
                s.Target = null;
            }
        }

        /// <summary>从 start 出发连续追踪 legs 只随机敌人，每段路径伤害；路线发给表现层。</summary>
        private void Chase(Star s, Vec2 start, int legs)
        {
            _route.Clear();
            _visited.Clear();
            _route.Add(start);
            Vec2 pos = start;
            MonsterEntity last = null;
            int total = Math.Max(0, legs);
            int maxLegs = total * 2 + 4; // 「猎杀」可以加段，这里兜底
            int done = 0, hits = 0;
            float baseDamage = Cfg.BurstDamage * DamageBonus;
            float markBonus = Kit.Value(BuildId.ShurikenBurstMark);
            float markTime = Kit.Value2(BuildId.ShurikenBurstMark);
            float killTrack = Kit.Value(BuildId.ShurikenKillTrack);
            bool phase = Kit.Has(BuildId.ShurikenPhase);
            while (done < total && done < maxLegs)
            {
                MonsterEntity t = PickChase(pos, last, phase);
                if (t == null) break;
                Vec2 end = t.Position;
                Kit.Ctx.Monsters.QuerySegment(pos, end, Cfg.BurstWidth, _query);
                int legHits = 0;
                for (int k = 0; k < _query.Count; k++)
                {
                    MonsterEntity m = _query[k];
                    if (!m.Alive) continue;
                    float damage = baseDamage * Falloff(legHits) * Ramp(s, m);
                    legHits++;
                    Kit.Lifesteal(Kit.Hit(m, damage, DamageSource.Burst), BuildId.ShurikenDrain);
                    hits++;
                    if (m.Alive)
                    {
                        if (markBonus > 0f && markTime > 0f)
                        {
                            // 「破绽」：短时间内受到的伤害提高
                            m.ShurikenMarkBonus = MathF.Max(m.ShurikenMarkBonus, markBonus);
                            m.ShurikenMarkLeft = MathF.Max(m.ShurikenMarkLeft, markTime);
                            _marksActive = true;
                        }
                    }
                    else if (Kit.Chance(killTrack)) total++; // 「猎杀」：临时多追一段
                }
                _query.Clear();
                _route.Add(end);
                _visited.Add(t.Id);
                pos = end;
                last = t;
                done++;
            }
            _route.Add(Kit.PlayerPosition);
            Kit.Ctx.Events.Publish(new ShurikenChaseEvent { Points = _route.ToArray(), Width = Cfg.BurstWidth, Hits = hits });
            _route.Clear();
            _visited.Clear();
        }

        /// <summary>
        /// 追加追踪的下一个目标：玩家周围 TrackRange 内随机，优先这枚还没追过的；都追过了就允许重复（尽量不连续追同一只）。
        /// 没有「穿影」时要求这一段不被遮挡物挡住。
        /// </summary>
        private MonsterEntity PickChase(Vec2 from, MonsterEntity last, bool phase)
        {
            _candidates.Clear();
            IReadOnlyList<MonsterEntity> all = Kit.Ctx.Monsters.Active;
            Vec2 player = Kit.PlayerPosition;
            float rangeSq = Cfg.TrackRange * Cfg.TrackRange;
            for (int pass = 0; pass < 3 && _candidates.Count == 0; pass++)
            {
                for (int i = 0; i < all.Count; i++)
                {
                    MonsterEntity m = all[i];
                    if (!m.Alive || Vec2.SqrDistance(player, m.Position) > rangeSq) continue;
                    if (pass == 0 && _visited.Contains(m.Id)) continue;
                    if (pass == 1 && m == last) continue;
                    if (!phase && Kit.Ctx.Obstacles.SegmentBlocked(from, m.Position, 0.1f, ObstacleMask.Projectiles)) continue;
                    _candidates.Add(m);
                }
            }
            MonsterEntity pick = _candidates.Count > 0 ? _candidates[Kit.Ctx.Random.Next(_candidates.Count)] : null;
            _candidates.Clear();
            return pick;
        }

        public override void OnSubspaceExited()
        {
            // 追加追踪结束：回到环绕守护，开始新一轮计数
            for (int i = 0; i < _stars.Count; i++)
            {
                Star s = _stars[i];
                if (s.State != StarState.Chase) continue;
                s.State = StarState.Orbit;
                s.ResetRound();
            }
            PlaceOrbit();
        }

        public override void OnEquipped(bool byRoll)
        {
            _stars.Clear(); // 切回手里剑：重新生成满数环绕（下一步 TickAlways 补齐）
        }

        public override void OnUnequipped(bool byRoll)
        {
            _stars.Clear(); // 切走：全部消失，追踪计数清空
        }

        public override void CollectFields(List<WeaponField> results)
        {
            int cap = TrackCap;
            for (int i = 0; i < _stars.Count; i++)
            {
                Star s = _stars[i];
                if (s.State == StarState.Orbit)
                {
                    results.Add(new WeaponField { Kind = WeaponFieldKind.OrbitShuriken, Position = s.Position, End = s.Position, Radius = Cfg.GuardRadius, Life = 1f });
                }
                else if (s.State == StarState.Hunt)
                {
                    // End = 当前锁定的目标（表现层画锁定标识）；Life = 追踪计数 / 上限
                    Vec2 target = s.Target != null && s.Target.Alive ? s.Target.Position : s.Position;
                    results.Add(new WeaponField
                    {
                        Kind = WeaponFieldKind.Shuriken, Position = s.Position, End = target, Radius = Cfg.HitWidth,
                        Life = MathF.Min(1f, (float)s.Count / cap),
                    });
                }
                // Chase：亚空间里由表现层按 ShurikenChaseEvent 画，这里不出现
            }
        }
    }
}
