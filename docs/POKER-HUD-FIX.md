# 扑克牌手牌清理与专属 HUD

2026-12-04。本次跨程序分工修改已经用户授权。

头顶手牌中心高度从 1.45 提到 1.8。贴图手牌和缺少贴图时的文字手牌使用同一高度。参数位于 F1 → 扑克牌 →「头顶手牌中心高度」，也可通过 WeaponController 的 Arsenal → Poker → HandLift 配置；启用数值存档时以存档为准。

换武器任务残留手牌的原因是 PokerWeapon.OnUnequipped 只清空大小王加成，没有清空手牌，CombatFxView 又持续绘制这份手牌。现在统一在卸下武器时清空手牌，WeaponSystem 在未装备扑克牌时返回空手牌，表现层同时清理牌面、飞走中的旧牌和文字显示。祭坛换武器、普通换武器和双主武器切换都走此入口。

血条右侧新增纸片状态卡，复用现有纸张底色、投影、墨线、字体和牌面资源。适配 PaperHud 的 A／B／C 三套布局，C 版随头顶血条移动。仅当前装备扑克牌时显示。

| HUD 项目 | 统计口径 |
| --- | --- |
| 方片护盾 | 当前剩余护盾层数，受击消耗后同步更新 |
| 小王 | 本局实际抽到的小王张数 |
| 大王 | 本局实际抽到的大王张数 |

大小王在实际 Draw 入口分别计数，包含大王触发的额外抽牌；调试注入手牌不计入。计数换武器后保留，新一局从零开始。抽到的张数与打出后获得的加成为不同数据。

| 文件 | 改动 |
| --- | --- |
| Scripts/Core/Interfaces.cs | IWeaponSystem 新增只读 SmallJokersDrawn、BigJokersDrawn；程序 B 的 WeaponSystem 已同步实现 |
| Scripts/Core/Models.Combat.cs | PokerConfig.HandLift，默认 1.8 |
| Scripts/Systems/WeaponSystem.cs | 当前手牌过滤，向 HUD 暴露抽牌计数 |
| Scripts/Weapons/Poker.cs | 实际抽牌计数、卸下清理手牌 |
| Scripts/View/CombatFxView.cs | 高度配置、当前武器检查与显示清理 |
| Scripts/View/PaperHud.cs | 三套纸片布局的扑克牌状态卡 |
| Scripts/View/Tuning/TurnTuningPanel.cs | 扑克牌分组增加手牌高度 |
| Resources/TurnTuning.json | values/defaults 的扑克牌高度与存档版本戳 |
| Tests/SpearPoker/Program.cs | 祭坛换武器、重新装备、双主武器切换、大小王抽牌计数回归 |

以上资源路径均相对 Assets/Turn；Tests 路径相对项目根目录。原文件备份在 Assets/Turn/_backup_20261204_poker_hud，使用 .txt 后缀，避免参与编译。

验证结果：使用 Unity 实际编译参数完成全部运行时 C# 编译，无错误，存在原有 BoneDecor 废弃 API 警告。扑克牌专项通过 26 项断言，祭坛测试通过 183 项断言。完整 SpearPoker 测试仍在原有断言 `ground spear clears on actual plane change` 失败；已用本次修改前的源文件和测试备份复现同一失败。

专项测试命令：`dotnet run --project Tests/SpearPoker/SpearPokerChecks.csproj -- --poker-only`。

本次未完成 Unity Play 视觉验收。编辑器内复查步骤：使用扑克牌抽牌，检查手牌位置和状态卡；打出方片并受击检查层数；接受换武器祭坛检查牌面与状态卡消失；重新装备应等待新抽牌，不应恢复旧牌；分别切换 A／B／C 布局检查血条右侧位置。
