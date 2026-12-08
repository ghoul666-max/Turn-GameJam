using System;

namespace Turn.Core
{
    /// <summary>只读视觉配置；MapManager 开局读取，F1 编辑副本。仅 MapBorderView 使用，不写模拟状态。</summary>
    [Serializable]
    public sealed class MapBorderLayerConfig
    {
        /// <summary>MapBorderView 读取：单片高度（世界单位），不随镜头外沿宽度放大。</summary>
        public float Height = 1f;
        /// <summary>MapBorderView 读取：该排脚底距边界的外移距离（世界单位）。</summary>
        public float Distance = 0f;
        /// <summary>MapBorderView 读取：原图 RGB 明度乘数，保持不透明。</summary>
        public float Brightness = 1f;
        public MapBorderLayerConfig Clone() => (MapBorderLayerConfig)MemberwiseClone();
    }

    [Serializable]
    public sealed class MapBorderConfig
    {
        /// <summary>F1 / Inspector 写入；MapBorderView 只读。旧存档版本 0 使用方案 B。</summary>
        public int Version = 3;
        /// <summary>F1 / Inspector 写入；MapBorderView 只读。关闭恢复原黑边。</summary>
        public bool Enabled = true;
        /// <summary>F1 / Inspector 写入；MapBorderView 只读。使用已绘好的横边、竖边、转角，关闭使用原三层立牌。</summary>
        public bool UseStripArt = true;
        /// <summary>F1 / Inspector 写入；MapBorderView 只读。拼接边缘最小厚度（世界单位），不足时等比放大覆盖镜头，不改变活动边界。</summary>
        public float StripDepth = 3f;
        /// <summary>MapBorderView 只读：三层全局高度倍率。</summary>
        public float HeightScale = .72f;
        /// <summary>MapBorderView 只读：邻片最小重叠比例。</summary>
        public float Overlap = .35f;
        /// <summary>MapBorderView 只读：每片等比尺寸浮动。</summary>
        public float SizeVariation = .18f;
        /// <summary>MapBorderView 只读：远、中层脚底外移随机量（世界单位）。</summary>
        public float DepthVariation = .18f;
        /// <summary>MapBorderView 只读：近层只允许很小的脚底错位，避免根部与地面之间出现一条空带。</summary>
        public float NearDepthVariation = .045f;
        /// <summary>MapBorderView 只读：下边素材高度倍率，减少前景挡住活动区。</summary>
        public float BottomHeightScale = .35f;
        /// <summary>MapBorderView 只读：四边脚底至少在真实边界外多少单位。</summary>
        public float BoundaryGap = .06f;
        /// <summary>MapBorderView 只读：任何单片的最大世界宽度；数量保护不得突破此值补缝。</summary>
        public float MaximumPieceWidth = 9f;
        /// <summary>MapBorderView 只读：近层遮住实体时的不透明度。</summary>
        public float OccludedOpacity = 1f;
        /// <summary>MapBorderView读取：侧边窄片高度倍率。</summary>
        public float SideHeightScale = .8f;
        /// <summary>MapBorderView读取：直边为独立角簇预留的长度。</summary>
        public float CornerReserve = 2f;
        /// <summary>MapBorderView 只读：近层贴地投影的不透明度。</summary>
        public float ShadowOpacity = .24f;
        /// <summary>MapBorderView 只读：贴地投影的深度（世界单位）。</summary>
        public float ShadowDepth = .65f;
        /// <summary>MapBorderView 只读：每层每边的数量保护上限。</summary>
        public int MaxPiecesPerSide = 512;
        /// <summary>MapBorderView 只读：固定装饰随机种子，独立于战斗随机流。</summary>
        public int Seed = 20261206;
        /// <summary>MapBorderView 只读：远层方案 B。</summary>
        public MapBorderLayerConfig Far = new MapBorderLayerConfig { Height = 5.4f, Distance = 5f, Brightness = .46f };
        /// <summary>MapBorderView 只读：中层方案 B。</summary>
        public MapBorderLayerConfig Middle = new MapBorderLayerConfig { Height = 6.2f, Distance = 1.1f, Brightness = .82f };
        /// <summary>MapBorderView 只读：近层方案 B。</summary>
        public MapBorderLayerConfig Near = new MapBorderLayerConfig { Height = 2f, Distance = 0f, Brightness = 1f };
        /// <summary>MapBorderView 只读：世界1衬底 RGB，封住透明素材之间的空隙。</summary>
        public float World1Red = .24f, World1Green = .12f, World1Blue = .27f;
        /// <summary>MapBorderView 只读：世界2衬底 RGB。</summary>
        public float World2Red = .22f, World2Green = .16f, World2Blue = .14f;

        public MapBorderConfig Clone()
        {
            var copy = (MapBorderConfig)MemberwiseClone();
            copy.Far = Far?.Clone(); copy.Middle = Middle?.Clone(); copy.Near = Near?.Clone();
            return copy;
        }

        public MapBorderLayerConfig Layer(int index) => index == 0 ? Far : index == 1 ? Middle : Near;

        public static MapBorderConfig Snapshot(MapBorderConfig source)
        {
            var config = source == null || source.Version <= 0 ? new MapBorderConfig() : source.Clone();
            if (config.Version == 1)
            {
                // v1 把外沿宽度乘进素材尺寸；只迁移错误的几何参数，保留开关、种子、颜色与遮挡设置。
                var preset = new MapBorderConfig();
                config.Far = preset.Far; config.Middle = preset.Middle; config.Near = preset.Near;
                config.SizeVariation = preset.SizeVariation; config.DepthVariation = preset.DepthVariation;
                config.Overlap = preset.Overlap; config.Version = 2;
            }
            if (config.Version < 3)
            {
                config.HeightScale *= .72f;
                if (config.MaxPiecesPerSide == 256) config.MaxPiecesPerSide = 512;
                config.World1Red = .24f; config.World1Green = .12f; config.World1Blue = .27f;
                config.World2Red = .22f; config.World2Green = .16f; config.World2Blue = .14f;
                config.ShadowOpacity = .24f; config.ShadowDepth = .65f;
                config.Version = 3;
            }
            config.OccludedOpacity = 1f;
            config.Normalize();
            return config;
        }

        public void Normalize()
        {
            Far = Far ?? new MapBorderConfig().Far;
            Middle = Middle ?? new MapBorderConfig().Middle;
            Near = Near ?? new MapBorderConfig().Near;
            HeightScale = Limit(HeightScale, .1f, 4f, 1f);
            StripDepth = Limit(StripDepth, .2f, 16f, 3f);
            Overlap = Limit(Overlap, .05f, .85f, .35f);
            SizeVariation = Limit(SizeVariation, 0f, .4f, .18f);
            DepthVariation = Limit(DepthVariation, 0f, 2f, .18f);
            NearDepthVariation = Limit(NearDepthVariation, 0f, .5f, .045f);
            BottomHeightScale = Limit(BottomHeightScale, .1f, 1f, .35f);
            BoundaryGap = Limit(BoundaryGap, 0f, 2f, .06f);
            MaximumPieceWidth = Limit(MaximumPieceWidth, 1f, 20f, 9f);
            OccludedOpacity = 1f;
            SideHeightScale = Limit(SideHeightScale, .3f, 1f, .8f);
            CornerReserve = Limit(CornerReserve, .5f, 5f, 2f);
            ShadowOpacity = Limit(ShadowOpacity, 0f, 1f, .16f);
            ShadowDepth = Limit(ShadowDepth, .01f, 2f, .3f);
            MaxPiecesPerSide = Math.Max(4, Math.Min(512, MaxPiecesPerSide));
            for (int i = 0; i < 3; i++)
            {
                var layer = Layer(i);
                layer.Height = Limit(layer.Height, .2f, 20f, 1f);
                layer.Distance = Limit(layer.Distance, 0f, 16f, 0f);
                layer.Brightness = Limit(layer.Brightness, 0f, 1f, 1f);
            }
            World1Red = Limit(World1Red, 0f, 1f, .22f);
            World1Green = Limit(World1Green, 0f, 1f, .16f);
            World1Blue = Limit(World1Blue, 0f, 1f, .14f);
            World2Red = Limit(World2Red, 0f, 1f, .24f);
            World2Green = Limit(World2Green, 0f, 1f, .12f);
            World2Blue = Limit(World2Blue, 0f, 1f, .27f);
        }

        private static float Limit(float value, float min, float max, float fallback) =>
            float.IsNaN(value) || float.IsInfinity(value) ? fallback : MathF.Max(min, MathF.Min(max, value));
    }
}
