using System;
using System.Collections.Generic;
using Turn.Core;

namespace Turn.Weapons
{
    /// <summary>
    /// 重弩（12/01 重做）：
    ///   · 常态：大型高速弩箭，沿固定射程无限穿透敌人并击退；单弹同一敌人只命中一次（ProjectileSystem.HitIds）。
    ///     每穿透一个敌人伤害 ×(1 − PierceFalloff)（「锐镞」降低衰减），最低保留 MinPierceDamage（默认 20%）。
    ///   · 翻滚（爆发）：以翻滚瞬间的方向为准，把身后 PullRange 内的怪物往「翻滚方向的反向延长线」上拉（横向最多 PullDistance），排成一列。
    ///   · 引导索敌：之后射出的弩箭优先瞄准「翻滚反方向」PreferAngle 夹角内、离那条延长线最近的怪物（顺着一列穿过去）；
    ///     夹角内没有怪物时照常打最近的。下一次翻滚更新方向，切走武器时取消。
    ///   · 尺寸成长：本局玩家所有来源的击杀累计，弩箭变粗（每 KillsPerSizeStep 杀 +SizePerKillStep，封顶 MaxSizeMultiplier），切换武器不清零。
    ///   · 亚空间时长单独设置（RollConfig.CrossbowSubspaceDuration，默认 0.4 秒）。
    /// 11/29：删除钉墙设定（撞墙眩晕、撞墙计数、杀气溢出溅射、撞墙回血）及相关词条。
    /// </summary>
    public sealed class CrossbowWeapon : WeaponBehavior
    {
        private long _kills;
        private bool _hasLure;
        private Vec2 _lureDir = Vec2.Right;
        private readonly List<MonsterEntity> _query = new List<MonsterEntity>();

        public CrossbowWeapon(WeaponKit kit) : base(kit)
        {
            Kit.Ctx.Events.Subscribe<WeaponKillConfirmedEvent>(OnPlayerKill);
        }

        private CrossbowConfig Cfg { get { return Kit.Arsenal.Crossbow; } }

        /// <summary>当前尺寸成长档数（每档所需击杀数由配置决定），切枪保留。</summary>
        public int Intent { get { return (int)Math.Min(int.MaxValue, _kills / Math.Max(1, Cfg.KillsPerSizeStep)); } }
        public float SizeMultiplier
        {
            get { return MathF.Min(MathF.Max(1f, Cfg.MaxSizeMultiplier), 1f + Intent * MathF.Max(0f, Cfg.SizePerKillStep) * MathF.Max(0f, 1f + Kit.Value(BuildId.BowIntentBonus))); }
        }
        private float FlightRange { get { return MathF.Max(0f, Kit.Arsenal.Blade.Range * Cfg.SwordWaveRangeMultiplier); } }

        /// <summary>是否处在「引导索敌」状态（翻滚过、还没切走武器）。</summary>
        public bool HasLure { get { return _hasLure; } }
        /// <summary>引导方向 = 上一次翻滚方向的反方向（单位向量）。</summary>
        public Vec2 LureDirection { get { return _lureDir; } }

        public override WeaponKind Kind { get { return WeaponKind.Crossbow; } }
        public override int BaseAmmo { get { return Cfg.Ammo; } }
        public override float BaseInterval { get { return Cfg.FireInterval; } }
        public override float TargetRange { get { return FlightRange; } }

        private void OnPlayerKill(WeaponKillConfirmedEvent evt)
        {
            // CombatSystem 仅为 Weapon/Burst/SubWeapon 来源发布该事件，不依赖当前手持哪把武器。
            if (_kills < long.MaxValue) _kills++;
        }

        /// <summary>引导索敌：翻滚反方向夹角内、离延长线最近的怪物优先（同样近时取更近的）；夹角内没有就用最近的。</summary>
        public override MonsterEntity PickTarget(Vec2 origin, MonsterEntity nearest)
        {
            if (!_hasLure || nearest == null) return nearest;
            float range = FlightRange;
            float tan = MathF.Tan(MathF.Max(1f, MathF.Min(89f, Cfg.PreferAngle)) * MathF.PI / 180f);
            _query.Clear();
            Kit.Ctx.Monsters.QueryCircle(origin, range, _query);
            MonsterEntity best = null;
            float bestScore = float.MaxValue;
            for (int i = 0; i < _query.Count; i++)
            {
                MonsterEntity m = _query[i];
                if (m == null || !m.Alive) continue;
                Vec2 rel = m.Position - origin;
                float along = rel.X * _lureDir.X + rel.Y * _lureDir.Y;
                if (along <= 0.2f) continue;
                Vec2 perpV = rel - _lureDir * along;
                float perp = MathF.Sqrt(perpV.SqrMagnitude);
                if (perp > along * tan) continue;
                float score = perp + along * 0.1f;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = m;
                }
            }
            return best ?? nearest;
        }

        public override void Fire(Vec2 origin, MonsterEntity target)
        {
            Shoot(origin, WeaponKit.Direction(origin, target.Position));
        }

        private void Shoot(Vec2 origin, Vec2 dir)
        {
            float damage = Cfg.Damage * (1f + Kit.Value(BuildId.BowDamage));
            Kit.Ctx.Projectiles.SpawnPlayer(WeaponKind.Crossbow, origin, dir * MathF.Max(0.5f, Cfg.Speed),
                Cfg.Radius * SizeMultiplier, damage, FlightRange);
        }

        public override bool OnHit(ProjectileEntity p, MonsterEntity m)
        {
            float falloff = MathF.Max(0f, MathF.Min(1f, Cfg.PierceFalloff - Kit.Value(BuildId.BowFalloff)));
            float floor = MathF.Max(0f, MathF.Min(1f, Cfg.MinPierceDamage));
            bool crit;
            float mult = Kit.Crit(BuildId.BowCrit, out crit);
            float pierce = MathF.Max(floor, MathF.Pow(1f - falloff, p.HitCount));
            float damage = p.Damage * pierce * mult;
            p.HitCount++;
            Kit.Lifesteal(Kit.Hit(m, damage, DamageSource.Weapon, crit), BuildId.BowLifesteal);

            if (!m.Alive)
            {
                // 连弩：保留既有击杀装填词条，只返还给弩自己的弹匣。
                if (Kit.Chance(Kit.Value(BuildId.BowKillReload))) Kit.AddRefund(WeaponKind.Crossbow, BaseAmmo);
            }
            else
            {
                Vec2 dir = p.Velocity.SqrMagnitude > 0.0001f ? p.Velocity.Normalized : Vec2.Right;
                float knock = MathF.Max(0f, Cfg.Knockback * (1f + Kit.Value(BuildId.BowKnockback) + Kit.Value(BuildId.BowPierce)));
                Kit.Knockback(m, dir, knock); // 11/29：撞墙不再有任何效果
            }

            // 无限穿透：始终继续飞，直到射程走完或撞上遮挡物；ProjectileSystem 记录 HitIds，保证单弹单目标一次。
            return true;
        }

        /// <summary>
        /// 翻滚瞬间：身后（翻滚反方向一侧）PullRange 内的怪物被拉向「翻滚反方向的延长线」，横向最多移动 PullDistance；
        /// 沿延长线方向的距离不变。之后的弩箭按这个方向引导索敌。
        /// </summary>
        public override void Burst()
        {
            PlayerState s = Kit.Ctx.Player.State;
            Vec2 roll = s.RollDirection.SqrMagnitude > 0.01f ? s.RollDirection.Normalized : (s.Facing.SqrMagnitude > 0.01f ? s.Facing.Normalized : Vec2.Right);
            Vec2 back = roll * -1f;
            Vec2 origin = Kit.PlayerPosition;
            _lureDir = back;
            _hasLure = true;

            float range = MathF.Max(0f, Cfg.PullRange);
            float maxMove = MathF.Max(0f, Cfg.PullDistance);
            int pulled = 0;
            if (range > 0f && maxMove > 0f)
            {
                _query.Clear();
                Kit.Ctx.Monsters.QueryCircle(origin, range, _query);
                for (int i = 0; i < _query.Count; i++)
                {
                    MonsterEntity m = _query[i];
                    if (m == null || !m.Alive) continue;
                    Vec2 rel = m.Position - origin;
                    float along = rel.X * back.X + rel.Y * back.Y;
                    if (along <= 0f) continue; // 只拉身后的
                    Vec2 perpV = rel - back * along;
                    float perp = MathF.Sqrt(perpV.SqrMagnitude);
                    if (perp < 0.05f) continue;
                    if (!WeaponKit.CanDisplace(m)) continue; // 冲锋中等不可位移的怪不拉
                    Kit.Knockback(m, perpV * (-1f / perp), MathF.Min(perp, maxMove));
                    pulled++;
                }
            }
            Kit.Ctx.Events.Publish(new CrossbowLureEvent { Origin = origin, Direction = back, Length = range, Pulled = pulled });
        }

        public override void OnUnequipped(bool byRoll)
        {
            _hasLure = false;
        }

        public override void OnHurt()
        {
            if (!Kit.Has(BuildId.BowHurtShot)) return;
            Vec2 origin = Kit.PlayerPosition;
            MonsterEntity nearest = Kit.Ctx.Monsters.GetNearest(origin, FlightRange);
            MonsterEntity target = PickTarget(origin, nearest);
            Vec2 facing = Kit.Ctx.Player.State.Facing;
            Vec2 dir = target != null ? WeaponKit.Direction(origin, target.Position) : (facing.SqrMagnitude > 0.01f ? facing.Normalized : Vec2.Right);
            Shoot(origin, dir);
        }
    }
}
