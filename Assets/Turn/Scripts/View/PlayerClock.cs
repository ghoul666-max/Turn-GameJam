using UnityEngine;

namespace Turn.View
{
    /// <summary>
    /// 玩家表现用的时钟（程序A，12/01）。亚空间里 Time.timeScale = 0.3 让画面和怪物慢放，
    /// 但玩家速度、动作要照常（RollConfig.PlayerRealtimeInSubspace），所以玩家的动画 / 纸片转身 / 相机跟随改读这里：
    ///   · Realtime 打开时 = 现实时间 × F5 调试倍速（不受亚空间慢放影响）；关闭时 = Time.deltaTime（旧行为）。
    /// GameManager 每帧在 ApplyTimeScale 里设置 Realtime / Speed 并调 Advance。
    /// </summary>
    public static class PlayerClock
    {
        /// <summary>亚空间里玩家是否照常（不跟着慢放）。</summary>
        public static bool Realtime;
        /// <summary>F5 调试倍速。</summary>
        public static float Speed = 1f;

        private static float _now;
        private static int _frame = -1;

        /// <summary>这一帧玩家表现的时间步长。</summary>
        public static float DeltaTime
        {
            get { return Realtime ? Mathf.Min(Time.unscaledDeltaTime, 0.1f) * Speed : Time.deltaTime; }
        }

        /// <summary>Animator.speed 的补偿倍率：抵消亚空间慢放（不在亚空间 / 关闭时 = 1）。</summary>
        public static float AnimatorSpeed
        {
            get { return Realtime && Time.timeScale > 0.0001f ? Speed / Time.timeScale : 1f; }
        }

        /// <summary>玩家时钟的累计时间（代替 Time.time 做呼吸 / 闪烁这类循环动画）。</summary>
        public static float Now
        {
            get { Advance(); return _now; }
        }

        /// <summary>每帧推进一次（同一帧重复调用无效）。</summary>
        public static void Advance()
        {
            int f = Time.frameCount;
            if (f == _frame) return;
            _frame = f;
            _now += DeltaTime;
        }
    }
}
