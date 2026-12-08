using UnityEngine;
using Turn.Core;

namespace Turn.View
{
    /// <summary>战斗事件→相机最终渲染偏移。只读模拟状态，不改变跟随焦点、玩家坐标或Time.timeScale。</summary>
    [DefaultExecutionOrder(90)]
    [RequireComponent(typeof(CameraFollow))]
    public sealed class CameraShakeView : MonoBehaviour
    {
        private static CameraShakeView _current;
        private ITurnContext _ctx;
        private CameraFollow _follow;
        private Camera _camera;
        private ScreenShakeMotion _motion;
        private ScreenShakeMotion _preview;

        public void Bind(ITurnContext ctx, CameraFollow follow)
        {
            Unbind(); _ctx = ctx; _follow = follow; _camera = GetComponent<Camera>();
            _motion = new ScreenShakeMotion(ctx.Config.Arsenal.Effects.Shake);
            _current = this;
            ctx.Events.Subscribe<PlayerDamagedEvent>(OnPlayerHit);
            ctx.Events.Subscribe<EnemyProjectileHitEvent>(OnProjectileHit);
            ctx.Events.Subscribe<FountainBurstEvent>(OnWaterBurst);
            ctx.Events.Subscribe<BladeSlashedEvent>(OnBladeBurst);
            ctx.Events.Subscribe<CrossbowLureEvent>(OnCrossbowBurst);
            ctx.Events.Subscribe<SwordDashStartedEvent>(OnSharkDash);
            ctx.Events.Subscribe<ShadowStrikeEvent>(OnSharkShadow);
            ctx.Events.Subscribe<DronesChangedEvent>(OnDronesChanged);
            ctx.Events.Subscribe<MonsterDiedEvent>(OnMonsterDied);
            ctx.Events.Subscribe<PhaseChangedEvent>(OnPhase);
            ctx.Events.Subscribe<WeaponEquippedEvent>(OnWeaponChanged);
        }

        public void Unbind()
        {
            if (_ctx != null)
            {
                _ctx.Events.Unsubscribe<PlayerDamagedEvent>(OnPlayerHit);
                _ctx.Events.Unsubscribe<EnemyProjectileHitEvent>(OnProjectileHit);
                _ctx.Events.Unsubscribe<FountainBurstEvent>(OnWaterBurst);
                _ctx.Events.Unsubscribe<BladeSlashedEvent>(OnBladeBurst);
                _ctx.Events.Unsubscribe<CrossbowLureEvent>(OnCrossbowBurst);
                _ctx.Events.Unsubscribe<SwordDashStartedEvent>(OnSharkDash);
                _ctx.Events.Unsubscribe<ShadowStrikeEvent>(OnSharkShadow);
                _ctx.Events.Unsubscribe<DronesChangedEvent>(OnDronesChanged);
                _ctx.Events.Unsubscribe<MonsterDiedEvent>(OnMonsterDied);
                _ctx.Events.Unsubscribe<PhaseChangedEvent>(OnPhase);
                _ctx.Events.Unsubscribe<WeaponEquippedEvent>(OnWeaponChanged);
            }
            Clear(); _ctx = null; _motion = null;
            if (_current == this) _current = null;
        }

        private void Clear()
        {
            if (_motion != null) _motion.Clear();
            _preview = null;
            if (_follow != null) _follow.ScreenShakeOffset = Vector2.zero;
        }

        private void OnDisable() { Unbind(); }
        private void OnDestroy() { Unbind(); }

        private void LateUpdate()
        {
            if (_follow == null || _motion == null) return;
            if (_ctx == null || _ctx.Session.IsOver) { Clear(); return; }
            Vec2 offset;
            if (_preview != null)
            {
                // F1主动预览只运行表现时钟，场景模拟保持暂停。
                offset = _preview.Step(Time.unscaledDeltaTime, false);
                if (!_preview.HasWork) _preview = null;
            }
            else offset = _motion.Step(Time.unscaledDeltaTime, PreparedEffectPlayer.IsPaused(_ctx));
            _follow.ScreenShakeOffset = new Vector2(offset.X, offset.Y);
        }

        public static bool Preview(ScreenShakeConfig settings, ScreenShakeKind kind)
        {
            if (_current == null || _current._motion == null) return false;
            _current.Clear();
            _current._preview = new ScreenShakeMotion(TurnConfigReader.Clone(settings).Normalize());
            return _current._preview.Offer(kind, Vec2.Right);
        }

        private Vec2 ToScreen(Vec2 direction)
        {
            if (_camera == null) return direction;
            Vector3 world = ViewMath.ToWorld(direction);
            return new Vec2(Vector3.Dot(world, _camera.transform.right), Vector3.Dot(world, _camera.transform.up));
        }
        private void Offer(ScreenShakeKind kind, Vec2 direction, float delay = 0f)
        {
            if (_motion != null) _motion.Offer(kind, ToScreen(direction), delay);
        }
        private Vec2 GuessHitDirection()
        {
            Vec2 position = _ctx.Player.State.Position;
            Vec2 direction = _ctx.Player.State.Facing * -1f;
            float nearest = float.MaxValue;
            foreach (var m in _ctx.Monsters.Active)
                if (m.Alive && (m.Position - position).SqrMagnitude < nearest)
                { nearest = (m.Position - position).SqrMagnitude; direction = position - m.Position; }
            foreach (var p in _ctx.Projectiles.Active)
                if (p.Enemy && p.Alive && (p.Position - position).SqrMagnitude < nearest)
                { nearest = (p.Position - position).SqrMagnitude; direction = position - p.Position; }
            return direction;
        }
        private void OnPlayerHit(PlayerDamagedEvent evt) { Offer(ScreenShakeKind.PlayerHit, GuessHitDirection()); }
        private void OnProjectileHit(EnemyProjectileHitEvent evt)
        {
            if (!evt.Blocked && _motion != null)
                _motion.RefinePendingDirection(ScreenShakeKind.PlayerHit, ToScreen(_ctx.Player.State.Position - evt.Position));
        }
        private void OnWaterBurst(FountainBurstEvent evt) { Offer(ScreenShakeKind.WaterBurst, Vec2.Zero); }
        private void OnBladeBurst(BladeSlashedEvent evt) { Offer(ScreenShakeKind.BladeBurst, Vec2.Right); }
        private void OnCrossbowBurst(CrossbowLureEvent evt) { Offer(ScreenShakeKind.CrossbowBurst, evt.Direction); }
        private void OnSharkDash(SwordDashStartedEvent evt) { Offer(ScreenShakeKind.SharkDash, evt.Direction); }
        private void OnSharkShadow(ShadowStrikeEvent evt) { Offer(ScreenShakeKind.SharkShadow, evt.To - evt.From, evt.Delay); }
        private void OnDronesChanged(DronesChangedEvent evt)
        {
            if (evt.Split && evt.To > evt.From) Offer(ScreenShakeKind.DroneSplit, Vec2.Zero);
        }
        private void OnMonsterDied(MonsterDiedEvent evt)
        {
            if (evt.Rank >= 2) Offer(ScreenShakeKind.BossDeath, Vec2.Zero);
        }
        private void OnPhase(PhaseChangedEvent evt)
        {
            if (evt.Phase == RunPhase.Defeat || evt.Phase == RunPhase.Victory || evt.Phase == RunPhase.LevelCleared) Clear();
        }
        private void OnWeaponChanged(WeaponEquippedEvent evt)
        {
            if (!evt.ByRoll) Clear(); // 翻滚自动切枪保留刚发生的爆发反馈。
        }
    }
}
