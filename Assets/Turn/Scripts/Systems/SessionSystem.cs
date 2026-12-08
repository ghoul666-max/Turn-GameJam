using System;
using Turn.Core;

namespace Turn.Systems
{
    /// <summary>
    /// 一局的流程编排。每个模拟步的固定顺序：
    /// 波次 → 定时刷怪 → 玩家移动/环境 → 位面环境 → 翻滚计时（游戏时间）→ 亚空间计时（现实时间，到点退出 + 装填）
    /// → 怪物 → 鲨鱼 → 武器 → 子弹 → 经验球。
    /// 亚空间（这一步开始时 PlayerState.InSubspace）：游戏时间 = 现实时间 × RollConfig.SubspaceTimeScale；
    /// 刷怪 / 环境 / 怪物 / 鲨鱼 / 武器 / 子弹全部跳过（敌人停止移动和攻击，武器不再铺垫），只推进玩家、翻滚计时与经验球。
    /// 12/01：RollConfig.PlayerRealtimeInSubspace 打开时（默认），玩家和翻滚计时用现实时间（玩家速度、动作照常），经验球仍按游戏时间。
    /// 之后依次检查：失败 → 三号 Boss 通关选择 → 时间过关（非无尽模式）→ 是否有待处理的升级（亚空间里推迟）。
    /// 翻滚不在这里：它由输入层直接调用 IRollSystem.TryRoll，在一次调用里原子完成。
    /// </summary>
    public sealed class SessionSystem : ISessionSystem
    {
        private readonly ITurnContext _ctx;
        private bool _started;
        private bool _finalBossDefeated;
        private bool _continuedEndless;

        public RunPhase Phase { get; private set; }
        public float Time { get; private set; }
        public int Wave { get; private set; }
        public bool IsOver { get { return Phase == RunPhase.Defeat || Phase == RunPhase.Victory; } }
        public bool IsEndless { get { return _ctx.Config.Level.Endless || _continuedEndless; } }
        public bool CanContinueEndless { get { return Phase == RunPhase.Victory && _finalBossDefeated && !_continuedEndless; } }

        public float WaveTimeLeft
        {
            get
            {
                float length = _ctx.Config.Level.WaveSeconds;
                if (length <= 0f) return 0f;
                return MathF.Max(0f, Wave * length - Time);
            }
        }

        public float LevelTimeLeft
        {
            get
            {
                LevelConfig level = _ctx.Config.Level;
                if (IsEndless) return 0f;
                float total = level.SurviveSeconds;
                return total > 0f && total > Time ? total - Time : 0f;
            }
        }

        public SessionSystem(ITurnContext ctx)
        {
            _ctx = ctx;
            Phase = RunPhase.Playing;
            _ctx.Events.Subscribe<MonsterDiedEvent>(OnMonsterDied);
        }

        private void OnMonsterDied(MonsterDiedEvent evt)
        {
            // 回调只记录事实；等 Tick 边界统一切换阶段，不打断伤害、掉落或翻滚编排。
            if (_started && evt.BossId == 3) _finalBossDefeated = true;
        }

        private bool FinishBossRunIfPending()
        {
            if (!_finalBossDefeated || _continuedEndless) return false;
            SetPhase(_ctx.Player.State.Alive ? RunPhase.Victory : RunPhase.Defeat);
            return true;
        }

        public bool TryContinueEndless()
        {
            if (!CanContinueEndless || !_ctx.Player.State.Alive) return false;
            _continuedEndless = true;
            SetPhase(RunPhase.Playing);
            if (!_ctx.Player.State.InSubspace) OpenLevelUpIfPending();
            return true;
        }

        public void Start()
        {
            if (_started) return;
            _started = true;

            _ctx.Spawner.SpawnInitial();
            PlaneId start = _ctx.Plane.Active;
            _ctx.Environment.OnPlaneEntered(start); // 起始位面的进入结算（火山：岩浆喷发一次后消失）
            _ctx.Sharks.SyncWithPlane();            // 起始位面是海洋时立刻生成鲨鱼
            _ctx.Events.Publish(new RunStartedEvent { Plane = start, Pair = _ctx.Plane.ActivePair });
            _ctx.Events.Publish(new PhaseChangedEvent { Phase = Phase });
            Wave = 1;
            _ctx.Events.Publish(new WaveStartedEvent { Wave = Wave });
        }

        /// <summary>dt = 现实时间步长（GameManager 的固定步长；F5 调试加速已乘进去）。</summary>
        public void Tick(float dt)
        {
            if (!_started || Phase != RunPhase.Playing) return;
            // 翻滚爆发也可能在 Tick 之前击杀 Boss；胜利时不再多推进一帧战斗。
            if (FinishBossRunIfPending()) return;

            _ctx.Altars.Tick(MathF.Max(0f, dt));
            if (_ctx.Altars.ConsumeAutoRollRequest()) _ctx.Roll.TryForcedRoll();
            bool subspace = _ctx.Player.State.InSubspace;
            float gameDt = subspace ? dt * SubspaceTimeScale : dt;
            // 12/01：亚空间里玩家（移动 / 翻滚位移 / 自身计时）照常按现实时间，世界照旧慢放 / 暂停
            float playerDt = subspace && _ctx.Config.Roll.PlayerRealtimeInSubspace ? dt : gameDt;

            Time += gameDt;
            UpdateWave();
            if (!subspace) _ctx.Spawner.Tick(gameDt, Time);
            _ctx.Player.Tick(playerDt);
            if (!subspace) _ctx.Environment.Tick(gameDt);
            _ctx.Roll.Tick(playerDt);
            _ctx.Roll.TickRealtime(dt);
            if (!subspace)
            {
                _ctx.Monsters.Tick(gameDt);
                _ctx.Sharks.Tick(gameDt);
                _ctx.Weapons.Tick(gameDt);
                _ctx.SubWeapons.Tick(gameDt);
                _ctx.Projectiles.Tick(gameDt);
            }
            _ctx.Experience.Tick(gameDt);

            if (!_ctx.Player.State.Alive)
            {
                SetPhase(RunPhase.Defeat);
                return;
            }

            if (FinishBossRunIfPending()) return;

            // 过关：非无尽模式下存活够时间（死亡优先判定）。表现层收到后翻页，开下一关的新一局。
            LevelConfig level = _ctx.Config.Level;
            if (!IsEndless && level.SurviveSeconds > 0f && Time >= level.SurviveSeconds)
            {
                ClearLevel();
                return;
            }
            // 亚空间里不弹升级窗：回到常态空间后的第一步再弹
            if (!_ctx.Player.State.InSubspace) OpenLevelUpIfPending();
        }

        private float SubspaceTimeScale
        {
            get
            {
                float s = _ctx.Config.Roll.SubspaceTimeScale;
                return s < 0f ? 0f : (s > 1f ? 1f : s);
            }
        }

        /// <summary>波次 = 1 + floor(游戏时间 / WaveSeconds)，无上限。每进一波发布一次 WaveStartedEvent（一步跨多波时逐波发布）。</summary>
        private void UpdateWave()
        {
            float length = _ctx.Config.Level.WaveSeconds;
            if (length <= 0f) return;
            int wave = 1 + (int)MathF.Floor(Time / length);
            while (Wave < wave)
            {
                Wave++;
                _ctx.Events.Publish(new WaveStartedEvent { Wave = Wave });
            }
        }

        public void DebugClearLevel()
        {
            if (!_started || (Phase != RunPhase.Playing && Phase != RunPhase.LevelUp)) return;
            if (IsEndless) return; // 无尽模式不按时间或调试指令过关
            ClearLevel();
        }

        /// <summary>本关通过：发布 LevelClearedEvent，最后一组 = 胜利，否则 LevelCleared（等表现层翻页）。</summary>
        private void ClearLevel()
        {
            PlanePairId pair = _ctx.Plane.ActivePair;
            bool victory = pair == _ctx.Config.Level.FinalPair;
            _ctx.Events.Publish(new LevelClearedEvent { Pair = pair, Time = Time, Victory = victory });
            SetPhase(victory ? RunPhase.Victory : RunPhase.LevelCleared);
        }

        /// <summary>升级 / 宝箱三选一：选择第 index 项。还有待处理的升级或宝箱就继续停在选择阶段（换一组新选项），否则回到 Playing。</summary>
        public bool TryChooseUpgrade(int index)
        {
            if (Phase != RunPhase.LevelUp && Phase != RunPhase.Chest) return false;
            if (!_ctx.Progression.TryApply(index)) return false;
            if (OpenSelection(true)) return true;
            SetPhase(RunPhase.Playing);
            return true;
        }

        private void OpenLevelUpIfPending()
        {
            OpenSelection(false);
        }

        /// <summary>
        /// 升级优先，其次宝箱。没有可选项（词条全部满级）时直接消耗掉，不打断游戏。
        /// republish：已经在选择阶段时，换了一组新选项也要重新发布 PhaseChangedEvent 让 UI 刷新。
        /// </summary>
        private bool OpenSelection(bool republish)
        {
            IProgressionSystem progression = _ctx.Progression;
            while (progression.PendingLevelUps > 0 || progression.PendingChests > 0)
            {
                bool levelUp = progression.PendingLevelUps > 0;
                if (levelUp) progression.RollOptions();
                else progression.RollChestOptions();
                if (progression.Options.Count == 0)
                {
                    progression.SkipPending();
                    continue;
                }
                RunPhase phase = levelUp ? RunPhase.LevelUp : RunPhase.Chest;
                if (Phase == phase && republish) _ctx.Events.Publish(new PhaseChangedEvent { Phase = phase });
                else SetPhase(phase);
                return true;
            }
            return false;
        }

        private void SetPhase(RunPhase phase)
        {
            if (Phase == phase) return;
            Phase = phase;
            _ctx.Events.Publish(new PhaseChangedEvent { Phase = phase });
        }
    }
}
