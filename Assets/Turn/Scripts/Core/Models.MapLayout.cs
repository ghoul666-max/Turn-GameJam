using System;

namespace Turn.Core
{
    /// <summary>开局地图道具布局参数；由表现层准备后转换碰撞数据，不包含Unity对象。</summary>
    [Serializable]
    public sealed class MapLayoutConfig
    {
        /// <summary>MapManager 开局读取，MapBorderView 生成地图外三层装饰；模拟系统不读取、不写入。</summary>
        public MapBorderConfig Border = new MapBorderConfig();
        public bool Randomize = true;
        public int BoulderCount = 36;
        public int BoneCount = 54;
        /// <summary>1 世界大型立体障碍物的每局摆放目标数量。</summary>
        public int VolcanoLargeStandingCount = 8;
        /// <summary>MapManager 开局读取，1-02 卷曲紫色植物的摆放目标数量。</summary>
        public int World1Prop02Count = 16;
        /// <summary>MapManager 开局读取，1-03 双叶幼苗的摆放目标数量。</summary>
        public int World1Prop03Count = 16;
        /// <summary>MapManager 开局读取，1-04 覆紫色石块的摆放目标数量。</summary>
        public int World1Prop04Count = 16;
        /// <summary>MapManager 开局读取，1-05 扁平紫石的摆放目标数量。</summary>
        public int World1Prop05Count = 16;
        /// <summary>MapManager 开局读取，1-06 圆形紫石的摆放目标数量。</summary>
        public int World1Prop06Count = 16;
        /// <summary>MapManager 开局读取，1-07 横向碎骨的摆放目标数量。</summary>
        public int World1Prop07Count = 6;
        /// <summary>MapManager 开局读取，1-08 长条肋骨的摆放目标数量。</summary>
        public int World1Prop08Count = 6;
        /// <summary>MapManager 开局读取，1-09 宽大骨片的摆放目标数量。</summary>
        public int World1Prop09Count = 6;
        /// <summary>MapManager 开局读取，1-10 分散骨片的摆放目标数量。</summary>
        public int World1Prop10Count = 6;
        /// <summary>MapManager 开局读取，1-11 带头骨完整骨架的摆放目标数量。</summary>
        public int World1Prop11Count = 4;
        /// <summary>MapManager 开局读取，1-12 肋骨与长骨骨架的摆放目标数量。</summary>
        public int World1Prop12Count = 4;
        /// <summary>MapManager 开局读取，2-01 高瘦红冠树的摆放目标数量。</summary>
        public int World2Prop01Count = 8;
        /// <summary>MapManager 开局读取，2-02 茂密双冠树的摆放目标数量。</summary>
        public int World2Prop02Count = 8;
        /// <summary>MapManager 开局读取，2-03 宽扁红冠树的摆放目标数量。</summary>
        public int World2Prop03Count = 8;
        /// <summary>MapManager 开局读取，2-04 红色草丛1的摆放目标数量。</summary>
        public int World2Prop04Count = 16;
        /// <summary>MapManager 开局读取，2-05 红色草丛2的摆放目标数量。</summary>
        public int World2Prop05Count = 16;
        /// <summary>MapManager 开局读取，2-06 红色草丛3的摆放目标数量。</summary>
        public int World2Prop06Count = 16;
        /// <summary>MapManager 开局读取，2-07 红色草丛4的摆放目标数量。</summary>
        public int World2Prop07Count = 16;
        /// <summary>MapManager 开局读取，2-08 红色草丛5的摆放目标数量。</summary>
        public int World2Prop08Count = 16;
        /// <summary>MapManager 开局读取，2-09 贴地岩石1的摆放目标数量。</summary>
        public int World2Prop09Count = 6;
        /// <summary>MapManager 开局读取，2-10 贴地岩石2的摆放目标数量。</summary>
        public int World2Prop10Count = 6;
        /// <summary>MapManager 开局读取，2-11 贴地岩石3的摆放目标数量。</summary>
        public int World2Prop11Count = 6;
        /// <summary>MapManager 开局读取，2-12 贴地岩石4的摆放目标数量。</summary>
        public int World2Prop12Count = 6;
        /// <summary>MapManager 开局读取，2-13 贴地岩石5的摆放目标数量。</summary>
        public int World2Prop13Count = 6;
        /// <summary>MapManager 开局读取，2-14 贴地岩石6的摆放目标数量。</summary>
        public int World2Prop14Count = 6;
        /// <summary>MapManager 开局读取，2-15 贴地岩石7的摆放目标数量。</summary>
        public int World2Prop15Count = 6;
        /// <summary>MapManager 开局读取，大型倒伏障碍物的最小世界宽度。</summary>
        public float LargeFlatMinWidth = 6f;
        /// <summary>MapManager 开局读取，大型倒伏障碍物的最大世界宽度。</summary>
        public float LargeFlatMaxWidth = 10f;
        /// <summary>表现层读取，立体装饰遮挡实体时的不透明度。</summary>
        public float OccludedStandingOpacity = 0.75f;
        /// <summary>0使用本局种子；非0固定布局便于编辑器调试。</summary>
        public int Seed = 0;
        public float SpawnSafeRadius = 6f;
        public float PropGap = 1.5f;
        public float BoneGroundDepthRatio = 0.35f;
        public int PlacementAttempts = 128;
        public float TileWorldSize = 20f;
        public int DetailCount = 60;
        public float PropMinWidth = 1.5f, PropMaxWidth = 3f;
        public float StandingMinWidth = 2f, StandingMaxWidth = 4f;
        public float DetailMinWidth = 0.4f, DetailMaxWidth = 1.2f;
    }
}
