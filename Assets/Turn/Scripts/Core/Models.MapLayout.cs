using System;

namespace Turn.Core
{
    /// <summary>开局地图道具布局参数；由表现层准备后转换碰撞数据，不包含Unity对象。</summary>
    [Serializable]
    public sealed class MapLayoutConfig
    {
        public bool Randomize = true;
        public int BoulderCount = 36;
        public int BoneCount = 54;
        /// <summary>0使用本局种子；非0固定布局便于编辑器调试。</summary>
        public int Seed = 0;
        public float SpawnSafeRadius = 6f;
        public float PropGap = 1.5f;
        public float BoneGroundDepthRatio = 0.35f;
        public int PlacementAttempts = 128;
    }
}
