# 任务地点贴图堆叠修复

## 原因

AltarView 每帧通过 SyncMarkers 调用 UpdateMarkerBody。主题贴图创建分支生成 World task altar 后，漏将其 GameObject 保存到 marker.Body。

marker.Body 因而始终为空，每帧都会再次创建贴图，无法命中复用分支。切换地图时，旧世界贴图也无法通过 marker.Body 隐藏和回收，逐渐与新世界贴图堆叠。

## 修复

在 Assets/Turn/Scripts/View/AltarView.cs 创建主题贴图后补上 marker.Body = body.gameObject。每个祭坛复用自己的显示对象，换图时先隐藏旧对象再调用 Destroy。

修改前备份位于 Assets/Turn/_backup_20261204_altar_stacking/AltarView.cs.txt。

## 验证

- 提取实际 UpdateMarkerBody 方法，使用轻量对象替身检查生命周期。修改前在首次创建的引用检查处失败，修复后通过 91 个断言。覆盖连续 120 次刷新、20 次来回换图、缺图回退、恢复主题贴图和宽度变化。
- 完整运行时脚本编译通过，报告 BoneDecor 原有 API 弃用警告。
- Tests/Altars 通过 183 个断言。
- Unity Play 画面尚未实测。重新进入 Play 后，检查每个 Altar 节点只有一个有效任务地点贴图，并连续翻滚切图确认数量稳定。
