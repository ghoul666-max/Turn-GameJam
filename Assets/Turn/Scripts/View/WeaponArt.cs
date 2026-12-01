using System.Collections.Generic;
using UnityEngine;

namespace Turn.View
{
    /// <summary>
    /// 武器实体贴图（12/01，美术「长矛_弩_手里剑.png」）：Resources/Projectiles/spear | bolt | shuriken。
    /// 每张图的 PPU = 图宽，所以 Sprite 宽 = 1 世界单位，缩放值就是世界里的长度；长矛 / 弩箭的尖朝 +X（= 飞行方向）。
    /// 没导入时返回 null，调用方退回原来的白模画法。
    /// </summary>
    public static class WeaponArt
    {
        private static readonly Dictionary<string, Sprite> Cache = new Dictionary<string, Sprite>();

        public static Sprite Get(string key)
        {
            Sprite s;
            if (Cache.TryGetValue(key, out s) && s != null) return s;
            s = Resources.Load<Sprite>("Projectiles/" + key);
            Cache[key] = s;
            return s;
        }

        public static Sprite Spear { get { return Get("spear"); } }
        public static Sprite Bolt { get { return Get("bolt"); } }
        public static Sprite Shuriken { get { return Get("shuriken"); } }
    }
}
