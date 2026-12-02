using System;
using System.Collections.Generic;
using Turn.Core;

namespace Turn.Systems
{
    /// <summary>地图祭坛、互斥试炼及本局加算奖励。只依赖纯数据契约；由Session按未慢放战斗时间推进。</summary>
    public sealed class AltarSystem : IAltarSystem
    {
        private readonly ITurnContext _ctx;
        private readonly AltarConfig _config;
        private readonly List<AltarEntity> _active = new List<AltarEntity>();
        private readonly List<WeaponKind> _exchangeCandidates = new List<WeaponKind>();
        private AltarRunState _run = new AltarRunState();
        private int _nextId = 1;
        private Vec2 _spawnMin, _spawnMax, _circleOrigin, _circleTarget;
        private bool _hasRegion, _autoRollRequested;
        private float _autoRollClock;
        public IReadOnlyList<AltarEntity> Active { get { return _active; } }
        public AltarTrialState Trial { get; private set; }

        public AltarSystem(ITurnContext ctx, AltarConfig config)
        {
            _ctx = ctx;
            _config = config ?? new AltarConfig();
            _ctx.Events.Subscribe<PlayerDiedEvent>(_ => CancelTrial());
            _ctx.Events.Subscribe<LevelClearedEvent>(_ => ClearLevel());
        }

        public float MovementMultiplier { get { return MathF.Max(0f, 1f + _run.MoveBonus); } }
        public bool ReverseMovement { get { return Trial != null && Trial.Kind == AltarKind.ReverseMovement; } }
        public bool MovementLocked { get { return Trial != null && Trial.Kind == AltarKind.RollOnly; } }
        public bool ManualRollLocked { get { return Trial != null && Trial.Kind == AltarKind.AutoRoll; } }
        public bool SuppressPlayerDamage { get { return Trial != null && Trial.Kind == AltarKind.NoKill; } }
        public float TrialKnockback { get { return MathF.Max(0f, _config.NoKillKnockback); } }
        public float RollDistanceMultiplier { get { return MathF.Max(0f, 1f + _run.RollDistanceBonus); } }
        public float PickupMultiplier { get { return MathF.Max(0f, 1f + _run.PickupBonus); } }
        public float GlobalLifesteal { get { return MathF.Max(0f, _run.GlobalLifesteal); } }
        public float HitStunFor(int rank) { return Math.Max(0, _run.HitStunRewards) * MathF.Max(0f, rank >= 2 ? _config.NoKillBossStun : _config.NoKillStun); }
        public float DamageMultiplier(WeaponKind weapon)
        {
            return MathF.Max(0f, 1f + _run.DamageBonus + WeaponValue(_run.WeaponDamageBonuses, weapon));
        }
        public float CooldownMultiplier(WeaponKind weapon)
        {
            float reduction = _run.CooldownReduction + WeaponValue(_run.WeaponCooldownReductions, weapon);
            float cap = MathF.Max(0f, MathF.Min(1f, _config.MaxCooldownReduction));
            return 1f - MathF.Max(0f, MathF.Min(cap, reduction));
        }
        private static float WeaponValue(float[] values, WeaponKind weapon)
        {
            int index = (int)weapon;
            return values != null && index >= 0 && index < values.Length ? values[index] : 0f;
        }

        public void SetSpawnRegion(Vec2 min, Vec2 max)
        {
            _spawnMin = new Vec2(MathF.Min(min.X, max.X), MathF.Min(min.Y, max.Y));
            _spawnMax = new Vec2(MathF.Max(min.X, max.X), MathF.Max(min.Y, max.Y));
            _hasRegion = _spawnMax.X > _spawnMin.X && _spawnMax.Y > _spawnMin.Y;
        }

        public AltarEntity Nearest
        {
            get
            {
                if (_ctx.Player == null) return null;
                float best = MathF.Max(0f, _config.InteractRadius);
                best *= best;
                AltarEntity result = null;
                for (int i = 0; i < _active.Count; i++)
                {
                    AltarEntity altar = _active[i];
                    if (!altar.Alive) continue;
                    float sq = Vec2.SqrDistance(altar.Position, _ctx.Player.State.Position);
                    if (sq <= best) { best = sq; result = altar; }
                }
                return result;
            }
        }

        public bool CanInteract(int id, out string reason)
        {
            reason = "";
            AltarEntity altar = Find(id);
            if (!_config.Enabled || altar == null || !altar.Alive) { reason = "祭坛已消失"; return false; }
            if (_ctx.Session == null || _ctx.Session.Phase != RunPhase.Playing || !_ctx.Player.State.Alive)
            { reason = "当前无法交互"; return false; }
            float range = MathF.Max(0f, _config.InteractRadius);
            if (Vec2.SqrDistance(altar.Position, _ctx.Player.State.Position) > range * range)
            { reason = "请靠近祭坛"; return false; }
            if (_ctx.Player.State.InSubspace || _ctx.Player.State.IsRolling)
            { reason = "翻滚结束后才能交互"; return false; }
            if (IsTrial(altar.Kind) && Trial != null)
            { reason = Trial.AltarId == id ? "试炼进行中" : "请先完成或放弃当前试炼"; return false; }
            if (altar.Kind == AltarKind.HealthSacrifice &&
                _ctx.Player.State.MaxHp - MathF.Max(0f, _config.SacrificeMaxHp) < MathF.Max(1f, _config.MinimumMaxHp))
            { reason = "生命上限不足，无法交易"; return false; }
            if (altar.Kind == AltarKind.WeaponExchange && !CollectExchangeCandidates())
            { reason = "没有能够保留全部词条层数的其他武器"; return false; }
            return true;
        }

        public bool TryInteract(int id)
        {
            string reason;
            if (!CanInteract(id, out reason)) return false;
            AltarEntity altar = Find(id);
            if (altar.Kind == AltarKind.WeaponExchange)
            {
                WeaponKind source = _ctx.Loadout.Equipped;
                WeaponKind target = _exchangeCandidates[_ctx.Random.Next(_exchangeCandidates.Count)];
                // 检查和执行均在同一同步调用；当前并非亚空间且候选不是已装备武器，Equip不会被正常规则拒绝。
                if (!_ctx.Progression.TransferBuilds(source, target)) return false;
                if (!_ctx.Loadout.Equip(target)) return false;
                _run.WeaponDamageBonuses[(int)target] += _config.ExchangeDamageBonus;
                _run.WeaponCooldownReductions[(int)target] += _config.ExchangeCooldownReduction;
                Grant(altar);
                return true;
            }
            if (altar.Kind == AltarKind.HealthSacrifice)
            {
                float amount = MathF.Max(0f, _config.SacrificeMaxHp);
                if (!_ctx.Player.TrySacrificeMaxHp(amount)) return false;
                _run.TotalMaxHpSacrificed += amount;
                _run.MoveBonus += _config.SacrificeMoveBonus;
                Grant(altar);
                return true;
            }
            Trial = new AltarTrialState
            {
                AltarId = altar.Id, Kind = altar.Kind, TimeLeft = Duration(altar.Kind),
                CirclePosition = altar.Position,
            };
            _circleOrigin = altar.Position;
            _circleTarget = NextCircleTarget();
            _autoRollClock = 0f;
            _autoRollRequested = false;
            _ctx.Events.Publish(new AltarTrialStartedEvent { AltarId = altar.Id, Kind = altar.Kind });
            return true;
        }

        private bool CollectExchangeCandidates()
        {
            _exchangeCandidates.Clear();
            if (_ctx.Loadout == null || _ctx.Progression == null || _ctx.Weapons == null) return false;
            WeaponKind source = _ctx.Loadout.Equipped;
            for (int i = 0; i < WeaponKinds.Count; i++)
            {
                WeaponKind target = (WeaponKind)i;
                if (target == source || WeaponKinds.IsRetired(target) || !_ctx.Weapons.Supports(target) ||
                    (_ctx.Loadout.Scheme == LoadoutScheme.DualMain && target == _ctx.Loadout.Standby)) continue;
                if (_ctx.Progression.CanTransferBuilds(source, target)) _exchangeCandidates.Add(target);
            }
            return _exchangeCandidates.Count > 0;
        }

        private float Duration(AltarKind kind)
        {
            switch (kind)
            {
                case AltarKind.ReverseMovement: return MathF.Max(0f, _config.ReverseDuration);
                case AltarKind.RollOnly: return MathF.Max(0f, _config.RollOnlyDuration);
                case AltarKind.AutoRoll: return MathF.Max(0f, _config.AutoRollDuration);
                case AltarKind.NoKill: return MathF.Max(0f, _config.NoKillDuration);
                default: return -1f;
            }
        }

        public void Tick(float unscaledDt)
        {
            if (!_config.Enabled || unscaledDt <= 0f || _ctx.Session == null || _ctx.Session.Phase != RunPhase.Playing) return;
            if (!_ctx.Player.State.Alive) { CancelTrial(); return; }
            if (Trial != null)
            {
                AltarTrialState trial = Trial;
                if (trial.Kind == AltarKind.MovingCircle)
                {
                    MoveCircle(unscaledDt);
                    float radius = MathF.Max(0f, _config.CircleRadius);
                    bool inside = Vec2.SqrDistance(_ctx.Player.State.Position, trial.CirclePosition) <= radius * radius;
                    float rate = inside ? MathF.Max(0f, _config.CircleGainPerSecond) : -MathF.Max(0f, _config.CircleLossPerSecond);
                    float required = MathF.Max(0f, _config.CircleRequiredProgress);
                    trial.Progress = MathF.Max(0f, MathF.Min(required, trial.Progress + rate * unscaledDt));
                    if (trial.Progress >= required) CompleteTrial();
                }
                else
                {
                    trial.TimeLeft = MathF.Max(0f, trial.TimeLeft - unscaledDt);
                    // 到期先领奖，后续Session再执行伤害；灰白慢动作不会延长或跳过试炼要求。
                    if (trial.TimeLeft <= 0f) CompleteTrial();
                    else if (trial.Kind == AltarKind.AutoRoll)
                    {
                        _autoRollClock += unscaledDt;
                        float interval = MathF.Max(float.Epsilon, _config.AutoRollInterval);
                        if (_autoRollClock >= interval)
                        {
                            _autoRollClock %= interval;
                            if (!_ctx.Player.State.InSubspace && !_ctx.Player.State.IsRolling) _autoRollRequested = true;
                        }
                    }
                }
            }
            _run.SpawnClock += unscaledDt;
            float spawnInterval = MathF.Max(float.Epsilon, _config.SpawnInterval);
            if (_run.SpawnClock >= spawnInterval && TrySpawn()) _run.SpawnClock %= spawnInterval;
        }

        private void MoveCircle(float dt)
        {
            Vec2 position = Trial.CirclePosition;
            Vec2 delta = _circleTarget - position;
            float distance = delta.Magnitude;
            float step = MathF.Max(0f, _config.CircleSpeed) * dt;
            if (distance <= step)
            {
                Trial.CirclePosition = _circleTarget;
                _circleTarget = NextCircleTarget();
                return;
            }
            Vec2 wanted = position + delta / distance * step;
            Trial.CirclePosition = _ctx.Bounds.Clamp(wanted, 0f);
        }
        private Vec2 NextCircleTarget()
        {
            float angle = (float)_ctx.Random.NextDouble() * MathF.PI * 2f;
            float radius = MathF.Sqrt((float)_ctx.Random.NextDouble()) * MathF.Max(0f, _config.CircleWanderRadius);
            return _ctx.Bounds.Clamp(_circleOrigin + Vec2.FromAngle(angle) * radius, 0f);
        }

        public bool ConsumeAutoRollRequest()
        {
            bool request = _autoRollRequested && Trial != null && Trial.Kind == AltarKind.AutoRoll;
            _autoRollRequested = false;
            return request;
        }

        public void CancelTrial()
        {
            if (Trial == null) return;
            AltarTrialState trial = Trial;
            Trial = null;
            _autoRollRequested = false;
            _autoRollClock = 0f;
            _ctx.Events.Publish(new AltarTrialFailedEvent { AltarId = trial.AltarId, Kind = trial.Kind });
        }
        private void CompleteTrial()
        {
            if (Trial == null) return;
            AltarEntity altar = Find(Trial.AltarId);
            Trial = null;
            _autoRollRequested = false;
            _autoRollClock = 0f;
            if (altar == null) return;
            switch (altar.Kind)
            {
                case AltarKind.ReverseMovement:
                    _run.MoveBonus += _config.ReverseMoveBonus;
                    _run.DamageBonus += _config.ReverseDamageBonus;
                    break;
                case AltarKind.RollOnly:
                    _run.MoveBonus += _config.RollOnlyMoveBonus;
                    _run.RollDistanceBonus += _config.RollOnlyDistanceBonus;
                    _run.GlobalLifesteal += _config.RollOnlyLifestealBonus;
                    break;
                case AltarKind.AutoRoll: _run.CooldownReduction += _config.AutoRollCooldownReduction; break;
                case AltarKind.MovingCircle: _run.PickupBonus += _config.CirclePickupBonus; break;
                case AltarKind.NoKill: _run.HitStunRewards++; break;
            }
            Grant(altar);
        }
        private void Grant(AltarEntity altar)
        {
            Remove(altar);
            _ctx.Events.Publish(new AltarRewardGrantedEvent { AltarId = altar.Id, Kind = altar.Kind });
        }
        private static bool IsTrial(AltarKind kind) { return kind >= AltarKind.ReverseMovement && kind <= AltarKind.NoKill; }
        private AltarEntity Find(int id)
        {
            for (int i = 0; i < _active.Count; i++) if (_active[i].Id == id) return _active[i];
            return null;
        }
        private void Remove(AltarEntity altar)
        {
            altar.Alive = false;
            _active.Remove(altar);
            _ctx.Events.Publish(new AltarRemovedEvent { AltarId = altar.Id, Kind = altar.Kind });
        }
        private void ClearLevel()
        {
            CancelTrial();
            for (int i = _active.Count - 1; i >= 0; i--) Remove(_active[i]);
        }

        private bool TrySpawn()
        {
            if (!_hasRegion || _config.MaxAltars <= 0) return false;
            AltarEntity replace = null;
            if (_active.Count >= _config.MaxAltars)
            {
                for (int i = 0; i < _active.Count; i++)
                    if (Trial == null || Trial.AltarId != _active[i].Id) { replace = _active[i]; break; }
                if (replace == null) return false;
            }
            Vec2 player = _ctx.Player.State.Position;
            float clearance = MathF.Max(0f, _config.SpawnClearance);
            for (int i = 0; i < Math.Max(0, _config.SpawnAttempts); i++)
            {
                float angle = (float)_ctx.Random.NextDouble() * MathF.PI * 2f;
                Vec2 position = player + Vec2.FromAngle(angle) * MathF.Max(0f, _config.SpawnDistance);
                if (position.X < _spawnMin.X + clearance || position.X > _spawnMax.X - clearance ||
                    position.Y < _spawnMin.Y + clearance || position.Y > _spawnMax.Y - clearance ||
                    !_ctx.Bounds.Contains(position, clearance) || _ctx.Obstacles.Overlaps(position, clearance, ObstacleMask.Units) ||
                    _ctx.Obstacles.SegmentBlocked(player, position, _ctx.Player.Config.Radius, ObstacleMask.Units)) continue;
                bool overlaps = false;
                for (int a = 0; a < _active.Count; a++)
                    if (_active[a] != replace && Vec2.Distance(position, _active[a].Position) < clearance * 2f) { overlaps = true; break; }
                if (overlaps) continue;
                if (replace != null) Remove(replace);
                AltarKind kind = NextKind();
                var altar = new AltarEntity { Id = _nextId++, Kind = kind, Position = position };
                _active.Add(altar);
                _run.SeenKinds[(int)kind - 1] = true;
                _ctx.Events.Publish(new AltarSpawnedEvent { AltarId = altar.Id, Kind = kind, Position = position });
                return true;
            }
            return false;
        }
        private AltarKind NextKind()
        {
            int unseen = 0;
            for (int i = 0; i < 7; i++) if (!_run.SeenKinds[i]) unseen++;
            if (unseen == 0) return (AltarKind)(_ctx.Random.Next(7) + 1);
            int chosen = _ctx.Random.Next(unseen);
            for (int i = 0; i < 7; i++) if (!_run.SeenKinds[i] && chosen-- == 0) return (AltarKind)(i + 1);
            return AltarKind.ReverseMovement;
        }
        public AltarRunState CaptureRunState() { return _run.Clone(); }
        public void RestoreRunState(AltarRunState state)
        {
            ClearLevel();
            _run = state == null ? new AltarRunState() : state.Clone();
            if (_run.SeenKinds.Length != 7) Array.Resize(ref _run.SeenKinds, 7);
            if (_run.WeaponDamageBonuses.Length != WeaponKinds.Count) Array.Resize(ref _run.WeaponDamageBonuses, WeaponKinds.Count);
            if (_run.WeaponCooldownReductions.Length != WeaponKinds.Count) Array.Resize(ref _run.WeaponCooldownReductions, WeaponKinds.Count);
        }
    }
}
