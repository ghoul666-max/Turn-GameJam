using Turn.Core;

namespace Turn.View
{
    /// <summary>《绘有救的！》玩家可见文案；机制说明和数值仍由当前配置生成。</summary>
    public static class LoreCopy
    {
        public const string GameTitle = "绘有救的！";
        public const string Subtitle = "三维小狐狸，误入二维绘本。翻过一页，绘有救的！";
        public const string FirstBattleTutorial = "躲避怪物攻击，武器会自动在纸面埋下“伏笔”！";
        public const string FirstRollReturnedTutorial = "翻过一页，弹药全满！趁冷却走位，准备好下一波伏笔！";
        public const string TutorialStart = FirstBattleTutorial;
        public const string TutorialReload = FirstRollReturnedTutorial;
        public static readonly string[] OpeningLines =
        {
            "午夜书桌上，来自三维世界的小狐狸跌进了绘本中。",
            "来自绘本世界的“原住民”们源源不断地前来驱赶“外来者”",
            "幸好小狐狸有着在绘本不同“位面”切换穿梭的能力",
            "点击“翻滚”进入亚空间并切换位面，让“原住民”看看什么叫“降维打击”。别慌，绘有救的！",
        };

        public static string RollTutorial(bool touch)
        {
            return "墨快用光啦！" + (touch ? "点击翻滚按钮" : "按 [空格] 翻滚") +
                "“翻页”——穿越亚空间到另一位面，引爆全场伏笔！";
        }

        public static string MainFlavor(WeaponKind kind)
        {
            switch (kind)
            {
                case WeaponKind.WaterGun: return "再也不在作品里注水了——不是策划";
                case WeaponKind.Spear: return "慢拔out";
                case WeaponKind.Blade: return "我小狐狸唯有一刀";
                case WeaponKind.Crossbow: return "变大！！！";
                case WeaponKind.Poker: return "我要跟你赌家产";
                case WeaponKind.Shuriken: return "不会羁绊进化也不会放水";
                case WeaponKind.Sword: return "“家里进白蚁了吗，怎么我的书被啃穿了”";
                case WeaponKind.Lightning: return "直接电";
                default: return "";
            }
        }

        public static string SubFlavor(SubWeaponKind kind)
        {
            switch (kind)
            {
                case SubWeaponKind.Drones: return "“他说过，那只是个游戏”——安德";
                case SubWeaponKind.GravityWell:
                case SubWeaponKind.Magnet: return "上一个这么超标的是浮游炮";
                case SubWeaponKind.SpaceAnchor: return "ping！";
                case SubWeaponKind.Hourglass: return "这件事不急，但是要快";
                case SubWeaponKind.Cursor: return "降维打击！";
                default: return "";
            }
        }
    }
}
