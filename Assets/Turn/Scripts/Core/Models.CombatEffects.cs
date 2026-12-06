using System;

namespace Turn.Core
{
    /// <summary>配置读取/数值面板写，表现层只读；全部参数只影响素材表现。</summary>
    [Serializable]
    public sealed class EffectPlaybackConfig
    {
        public bool Enabled = true; // ConfigReader/数值面板写，View只读。
        public float FramesPerSecond = 20f; // ConfigReader/数值面板写，View只读。
        public float Duration = 0.4f; // ConfigReader/数值面板写，View只读。
        public float Opacity = 0.85f; // ConfigReader/数值面板写，View只读。
        public float SizeMultiplier = 1f; // ConfigReader/数值面板写，View只读。
        public float FadeOutSeconds = 0.1f; // ConfigReader/数值面板写，View只读。
        public int MaxInstances = 40; // ConfigReader/数值面板写，View只读。
    }

    /// <summary>开局配置读取/迁移写，各表现组件只读。旧存档缺失时由 Arsenal.Normalize 补齐。</summary>
    [Serializable]
    public sealed class CombatEffectsConfig
    {
        public int Version = 1; // 配置迁移写，View只读。
        /// <summary>ConfigReader/数值面板写，View只读。</summary>
        public EffectPlaybackConfig WaterBurst = new EffectPlaybackConfig
        { FramesPerSecond = 12f, Duration = .55f, Opacity = .8f, FadeOutSeconds = .15f, MaxInstances = 48 };
        /// <summary>ConfigReader/数值面板写，View只读。</summary>
        public EffectPlaybackConfig BladeWave = new EffectPlaybackConfig
        { FramesPerSecond = 20f, Duration = 0f, Opacity = 1f, FadeOutSeconds = 0f };
        /// <summary>ConfigReader/数值面板写，View只读。</summary>
        public EffectPlaybackConfig SharkDash = new EffectPlaybackConfig
        { FramesPerSecond = 40f, Duration = 0f, Opacity = .9f, FadeOutSeconds = 0f };
        /// <summary>ConfigReader/数值面板写，View只读。</summary>
        public EffectPlaybackConfig SharkShadow = new EffectPlaybackConfig
        { FramesPerSecond = 24f, Duration = .28f, Opacity = .8f, FadeOutSeconds = .08f, MaxInstances = 48 };
        /// <summary>ConfigReader/数值面板写，View只读。</summary>
        public EffectPlaybackConfig BladeFullscreen = new EffectPlaybackConfig
        { FramesPerSecond = 20f, Duration = .32f, Opacity = .85f, FadeOutSeconds = .12f, MaxInstances = 1 };
        public float SharkLength = 2.4f; // ConfigReader/数值面板写，View只读。
        public bool FullscreenUseFlash; // ConfigReader/数值面板写，View只读。
        public float FullscreenFlashOpacity = .12f; // ConfigReader/数值面板写，View只读。
        public float BladeSlashWorldOpacity = .18f; // ConfigReader/数值面板写，View只读。
        public int FullscreenSortOrder = 5; // ConfigReader/数值面板写，View只读。

        public CombatEffectsConfig Normalize()
        {
            if (WaterBurst != null && BladeWave != null && SharkDash != null && SharkShadow != null && BladeFullscreen != null) return this;
            var defaults = new CombatEffectsConfig();
            if (WaterBurst == null) WaterBurst = defaults.WaterBurst;
            if (BladeWave == null) BladeWave = defaults.BladeWave;
            if (SharkDash == null) SharkDash = defaults.SharkDash;
            if (SharkShadow == null) SharkShadow = defaults.SharkShadow;
            if (BladeFullscreen == null) BladeFullscreen = defaults.BladeFullscreen;
            return this;
        }
    }
}
