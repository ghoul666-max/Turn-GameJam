# Turn 项目目录导航

## 本机工程与 Git 工作副本

| 用途 | 路径 |
| --- | --- |
| Unity 开发、调参、Play 和打包 | `D:\desk\Gamejamtest\My project (3)` |
| Git 提交、拉取和查看历史 | `C:\Users\Sprilight\Documents\deepseek-harness\default-workspace\Turn-GameJam` |

两个目录都有完整的 Unity 工程结构。项目间同步按单批改动核对，范围通常包括 `Assets/`（含 `.meta`）、`Packages/`、`ProjectSettings/`、变更涉及的测试和共享文档。Unity 缓存和 `_archive/` 归入本地工程。仓库中已有 111 个受 Git 跟踪的旧备份文件，属于仓库既有内容。

抽查时，`TurnGame.unity` 和包清单一致，`RollSystem.cs` 与 `GameManager.cs` 的差异仅涉及换行。两边的 `TurnTuning.json` 内容有差异，数值以该批次确认过的版本为准。

## 开发入口

| 路径 | 用途 |
| --- | --- |
| `Assets/Turn/Scenes/TurnGame.unity` | 主游戏场景，进入 Play 的入口 |
| `Assets/Turn/Scenes/TurnTuning.unity` | 调参场景 |
| `Assets/Turn/Scripts/Core/` | 纯 C# 模型、接口和事件 |
| `Assets/Turn/Scripts/Systems/` | 模拟层，各系统由 `TurnFactory` 组装 |
| `Assets/Turn/Scripts/Weapons/`、`Monsters/` | 武器与怪物行为 |
| `Assets/Turn/Scripts/View/`、`Editor/` | Unity 表现层和编辑器工具 |
| `Assets/Turn/Art/`、`Audio/`、`Animations/`、`Prefabs/` | 美术、音频、动画和预制体 |
| `Assets/Turn/Resources/TurnTuning.json` | 调参存档 |
| `Tests/` | 独立 .NET 检查和资源检查 |
| `docs/` | 改动记录和资源映射 |
| `Packages/`、`ProjectSettings/` | Unity 依赖和项目设置 |
| `Library/`、`Temp/`、`Logs/`、`obj/`、`UserSettings/` | Unity 和本机工具生成的缓存、日志和设置 |

Windows Build Profile 启用了独立场景列表，只包含 `TurnGame.unity`。全局场景列表另外启用了 `SampleScene.unity` 和 `Survivor.unity`。采用全局场景列表的构建配置会包含这两个场景。

## 2026-12-04 目录整理记录

- 根目录的 10 个 `_backup_*` 目录与 `_to_delete/` 已移至 `_archive/`。目录名保持原样，共校验 825 个文件的 SHA-256。
- 旧文档或注释提到的根目录备份，可在 `_archive/<原目录名>/` 查找。例如 `Shuriken.cs` 注释引用的备份在 `_archive/_backup_20261129_shuriken/`。
- `Assets/Turn/` 下的 35 个备份、`Assets/_Recovery/`、`Claude outputs/` 和 `Assets/Turn/Scripts/View/AltarView.cs.conflict` 仍在原路径。当前工程工作副本没有 Git 元数据，无法用 Git 历史判断这些文件是否可清理。
- 需要回退归档时，将 `_archive/` 下对应的子目录移回项目根目录。
