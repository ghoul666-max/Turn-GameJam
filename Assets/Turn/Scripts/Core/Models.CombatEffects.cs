using System;

namespace Turn.Core
{
    /// <summary>配置读取/数值面板写；毒潭帧率与缩放同步影响素材和伤害轮廓，其余特效参数只影响表现。</summary>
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
        /// <summary>ConfigReader/数值面板写，模拟与 View 只读；帧率/缩放同步伤害轮廓，生命周期由实际毒潭控制。</summary>
        public EffectPlaybackConfig PoisonPool = new EffectPlaybackConfig
        { FramesPerSecond = 9f, Opacity = .85f, FadeOutSeconds = 0f };
        public int GroundMarksVersion = 1; // 配置迁移写，View只读：补齐旧存档的痕迹透明度。
        public ScreenShakeConfig Shake = new ScreenShakeConfig(); // 配置读取/迁移及数值面板写，View只读。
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
        public float WaterPuddleOpacity = .5f; // ConfigReader/数值面板写，View只读：水渍第一帧。
        public float SharkTrailOpacity = .5f; // ConfigReader/数值面板写，View只读：鲨臂痕迹第一帧。
        public bool FullscreenUseFlash; // ConfigReader/数值面板写，View只读。
        public float FullscreenFlashOpacity = .12f; // ConfigReader/数值面板写，View只读。
        public float BladeSlashWorldOpacity = .18f; // ConfigReader/数值面板写，View只读。
        public int FullscreenSortOrder = 5; // ConfigReader/数值面板写，View只读。

        public CombatEffectsConfig Normalize()
        {
            if (PoisonPool == null) PoisonPool = new CombatEffectsConfig().PoisonPool;
            if (Shake == null || Shake.Version <= 0) Shake = new ScreenShakeConfig();
            Shake.Normalize();
            if (GroundMarksVersion <= 0)
            {
                var markDefaults = new CombatEffectsConfig();
                WaterPuddleOpacity = markDefaults.WaterPuddleOpacity;
                SharkTrailOpacity = markDefaults.SharkTrailOpacity;
                GroundMarksVersion = markDefaults.GroundMarksVersion;
            }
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
