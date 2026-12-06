# 特效帧处理记录

原始素材：用户提供的「特效帧」目录，共 28 张 PNG。处理结果存入 `Assets/Turn/Art/Resources/Effects/`，原始文件保留。

| 资源目录 | 帧数 | 统一画布 | 锚点 / 处理 | 建议播放 |
| --- | ---: | --- | --- | --- |
| CrossbowBurst | 8 | 2144×1056 | 发射端锚点；箭尖、中轴对齐；沿用已接入的资源路径和 PPU | 20 fps，0.4 秒，末尾 0.1 秒淡出 |
| WaterRing | 4 | 2100×880 | 去除不透明白底；各帧共同裁剪、中心锚点；原第5帧与第1帧像素完全相同，已去重 | 12 fps 循环 |
| BladeWave | 6 | 1620×1152 | 原透明度保留；6帧共同裁剪，保留展开轨迹；共同起笔端锚点 | 20 fps 单次展开，再淡出 0.12 秒 |
| SharkArm | 6 | 2128×864 | 去白底、清理灰白擦除边；保留牙齿；鲨头前端对齐，朝左 | 15 fps 循环形变 |
| FullscreenSlash | 3 | 2360×1512 | 白底分离为透明蓝色斩线，保留全屏构图与蓝色边光 | 20 fps 单次累积，再淡出 0.12 秒 |
| FullscreenFlash | 3 | 2360×1512 | 保留原始白底与构图；只在动画中降低不透明度 | 20 fps，初始不透明度 0.65，再淡出 0.12 秒 |

共 30 张处理后 PNG。每组 `manifest.json` 记录帧顺序、画布、PPU、锚点、播放建议及源文件校验值；`effects_catalog.json` 为总清单。

## Unity 导入与动画

- `CrossbowBurstArtImporter` 继续处理弩，其余5组由 `PreparedEffectArtImporter` 按清单配置。
- 统一为 Sprite / Single、Full Rect、自定义 Pivot、Bilinear、不压缩、不生成 Mipmap、Clamp，最大纹理 4096，保持非二次幂尺寸。
- 首次导入或清单更新后，`PreparedEffectClips` 自动尝试生成 `Assets/Turn/Art/Animations/Effects/*.anim`。也可执行菜单 **Turn → Art → Generate Prepared Effect Clips**。
- 动画绑定对象根节点的 `SpriteRenderer`，单次素材以透明度曲线退场，循环素材首尾衔接。生成的动画资产由清单维护；调播放参数时编辑清单，再运行菜单。
- 战斗表现现已接入；运行时直接播放序列帧，不依赖 `.anim` 或 Animator。生成的动画资产保留用于独立预览，表格帧率为素材预览建议，战斗运行参数以 F1 配置为准。

## 战斗接入与首版预设

| 表现 | 接入点 | 首版行为 |
| --- | --- | --- |
| 弩爆发 | `CrossbowLureEvent` | 沿用原接入，20 fps、0.4秒，固定在爆发处并朝翻滚反方向 |
| 水枪爆发 | `FountainBurstEvent` | 水环居中于每滩水渍，直径随爆发半径，12 fps循环0.55秒，末尾0.15秒淡出 |
| 陌刀常态 | `EntityViewSync` 的 Blade 弹体 | 居中月牙朝飞行方向，20 fps展开后保持末帧；运动、位面隐藏、消失跟随原弹体 |
| 鲨臂常态/后撤 | 新增 `SwordDashStartedEvent` + 原 `SwordDashEvent` | 40 fps形变，鲨头跟随玩家实际位置，碰墙、结束或切走武器即清理 |
| 鲨臂爆发影刺 | `ShadowStrikeEvent` | 按原事件Delay依次沿From→To播放，24 fps、0.28秒，末尾0.08秒淡出 |
| 陌刀爆发 | `BladeSlashedEvent` | 默认透明斩线覆盖屏幕，20 fps、0.32秒，保留0.18不透明度的真实水平判定带提示 |

调参入口：**F1 → 序列帧特效（仅表现）**；弩仍在 **F1 → 弩**。可调启用、帧率、不透明度、尺寸、定时特效时长/淡出/数量上限、鲨形长度、全屏闪白版开关及闪白强度。Inspector 对应 `WeaponController → Arsenal → Effects`。保存并重开生效。

全屏闪白版默认关闭，启用后默认叠加不透明度仅0.12；全屏画布不接收射线。突进跟随实际状态，飞行月牙跟随弹体生命周期；其余爆发表现按现实时间播放。暂停/升级/F1/F7期间序列停帧，失败时结束，重开解绑会清理世界序列和全屏画布。水环与影刺各默认48个实例上限，全屏演出重触发时替换上一段。

模拟层仅新增“突进已开始”的事实事件，原有伤害、位移、弹药、翻滚和影刺结算不变。`Tests/Effects` 验证事件时机、旧配置补齐和视觉参数不影响战斗结果；Unity内的画面与生命周期仍需Play验收。

## 可复现处理

运行 `python Tools/prepare_effect_assets.py <原始特效帧目录>`。

依赖 Pillow、numpy、scipy、opencv-python。处理不缩放或重绘原始帧；水枪、鲨臂和透明斩线版进行白底分离及边缘处理，其余保持原始像素。按组裁剪或平移以保留动画相对位置。鲨臂的白色牙齿与背景在扁平 PNG 中颜色相同，处理时用头部局部轮廓保留牙齿，并已进行透明棋盘格预览检查。

验证：28张原图校验值未改变；处理后各组画布一致；透明版背景和闪白版背景分别检查；弩和陌刀可见像素保持；运行时代码与编辑器代码均用项目现有 Unity 编译配置检查通过。素材的6个动画资产已存在。

本次接入检查：`Tests/Roll` 252项通过，`Tests/Effects` 131项通过。`Tests/MeleeChanges` 在“subspace exit clears stale ground spears”断言失败，用本次改动前的 Core/事件/Sword 文件隔离重跑后得到相同失败，未在本次改动中修改投矛规则。批处理 Unity 在启动阶段报 `wmiOpened / SUCCEEDED(hr)` 并退出，尚未完成 Play 画面与生命周期验收。
