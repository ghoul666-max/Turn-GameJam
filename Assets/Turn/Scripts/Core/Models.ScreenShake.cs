using System;

namespace Turn.Core
{
    public enum ScreenShakeKind { PlayerHit, WaterBurst, BladeBurst, CrossbowBurst, SharkDash, SharkShadow, DroneSplit, BossDeath }

    /// <summary>配置读取/数值面板写，表现层只读。强度单位是屏幕短边的百分比。</summary>
    [Serializable]
    public sealed class ScreenShakeProfile
    {
        public bool Enabled = true; // ConfigReader/数值面板写，View只读。
        public float StrengthPercent = .25f; // ConfigReader/数值面板写，View只读。
        public float Duration = .12f; // ConfigReader/数值面板写，View只读：现实秒。
        public float Frequency = 24f; // ConfigReader/数值面板写，View只读：每秒振荡数。
        public int Priority = 50; // ConfigReader/数值面板写，View只读。
        public float Cooldown = .08f; // ConfigReader/数值面板写，View只读：同类事件合并窗口。
        public bool Directional; // ConfigReader/数值面板写，View只读。
    }

    [Serializable]
    public sealed class ScreenShakeConfig
    {
        public int Version = 1; // 配置迁移写，View只读。
        public bool Enabled = true; // ConfigReader/数值面板写，View只读。
        public float Intensity = 1f; // ConfigReader/数值面板写，View只读。
        public float MaxStrengthPercent = .8f; // ConfigReader/数值面板写，View只读：总位移上限。
        public float DecayPower = 2f; // ConfigReader/数值面板写，View只读。
        public float DirectionalJitter = .2f; // ConfigReader/数值面板写，View只读：方向冲击的侧向抖动比例。
        public float SecondaryFrequencyRatio = .73f; // ConfigReader/数值面板写，View只读：次轴频率比。
        public int MaxQueued = 64; // ConfigReader/数值面板写，View只读：延迟影刺队列上限。
        public bool DroneRecoilEnabled = true; // ConfigReader/数值面板写，View只读。
        public float DroneRecoilDistance = .04f; // ConfigReader/数值面板写，View只读：世界单位。
        public float DroneRecoilSeconds = .04f; // ConfigReader/数值面板写，View只读。

        /// <summary>ConfigReader/数值面板写，View只读。</summary>
        public ScreenShakeProfile PlayerHit = new ScreenShakeProfile
        { StrengthPercent = .4f, Duration = .14f, Frequency = 24f, Priority = 100, Directional = true };
        /// <summary>ConfigReader/数值面板写，View只读。</summary>
        public ScreenShakeProfile WaterBurst = new ScreenShakeProfile
        { StrengthPercent = .25f, Duration = .12f, Frequency = 24f, Priority = 55 };
        /// <summary>ConfigReader/数值面板写，View只读。</summary>
        public ScreenShakeProfile BladeBurst = new ScreenShakeProfile
        { StrengthPercent = .6f, Duration = .18f, Frequency = 24f, Priority = 75, Directional = true };
        /// <summary>ConfigReader/数值面板写，View只读。</summary>
        public ScreenShakeProfile CrossbowBurst = new ScreenShakeProfile
        { StrengthPercent = .4f, Duration = .1f, Frequency = 30f, Priority = 70, Directional = true };
        /// <summary>ConfigReader/数值面板写，View只读。</summary>
        public ScreenShakeProfile SharkDash = new ScreenShakeProfile
        { StrengthPercent = .15f, Duration = .06f, Frequency = 28f, Priority = 25, Directional = true };
        /// <summary>ConfigReader/数值面板写，View只读。</summary>
        public ScreenShakeProfile SharkShadow = new ScreenShakeProfile
        { StrengthPercent = .2f, Duration = .08f, Frequency = 30f, Priority = 35, Directional = true };
        /// <summary>ConfigReader/数值面板写，View只读。</summary>
        public ScreenShakeProfile DroneSplit = new ScreenShakeProfile
        { StrengthPercent = .12f, Duration = .08f, Frequency = 30f, Priority = 15, Cooldown = .1f };
        /// <summary>ConfigReader/数值面板写，View只读。</summary>
        public ScreenShakeProfile BossDeath = new ScreenShakeProfile
        { StrengthPercent = .7f, Duration = .25f, Frequency = 18f, Priority = 90, Cooldown = .12f };

        public ScreenShakeProfile Get(ScreenShakeKind kind)
        {
            switch (kind)
            {
                case ScreenShakeKind.PlayerHit: return PlayerHit;
                case ScreenShakeKind.WaterBurst: return WaterBurst;
                case ScreenShakeKind.BladeBurst: return BladeBurst;
                case ScreenShakeKind.CrossbowBurst: return CrossbowBurst;
                case ScreenShakeKind.SharkDash: return SharkDash;
                case ScreenShakeKind.SharkShadow: return SharkShadow;
                case ScreenShakeKind.DroneSplit: return DroneSplit;
                default: return BossDeath;
            }
        }

        public ScreenShakeConfig Normalize()
        {
            if (PlayerHit != null && WaterBurst != null && BladeBurst != null && CrossbowBurst != null &&
                SharkDash != null && SharkShadow != null && DroneSplit != null && BossDeath != null) return this;
            var defaults = new ScreenShakeConfig();
            if (PlayerHit == null) PlayerHit = defaults.PlayerHit;
            if (WaterBurst == null) WaterBurst = defaults.WaterBurst;
            if (BladeBurst == null) BladeBurst = defaults.BladeBurst;
            if (CrossbowBurst == null) CrossbowBurst = defaults.CrossbowBurst;
            if (SharkDash == null) SharkDash = defaults.SharkDash;
            if (SharkShadow == null) SharkShadow = defaults.SharkShadow;
            if (DroneSplit == null) DroneSplit = defaults.DroneSplit;
            if (BossDeath == null) BossDeath = defaults.BossDeath;
            return this;
        }
    }
}
