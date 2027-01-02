# 进度资源

`circuit_*` 使用 [GTCEu Modern](https://github.com/GregTechCEu/GregTech-Modern) 1.20.1-1.4.4 的 `assets/gtceu/textures/item`（[许可证](https://github.com/GregTechCEu/GregTech-Modern/blob/1.20.1/LICENSE)）。MV、HV、EV 为静态 PNG，其余为全帧透明 GIF，按原始 `.mcmeta` 的帧序、时长和插值生成。1 tick = 50 ms。

原版电路标签只到 UHV。UEV 及以上取自 GregTech Leisure 的 `kubejs/assets/kubejs/textures/item`，按 GTNH 的阶位顺序映射，UMV、UXV 对应现代版扩展的 UXV、OpV。图标不参与电压识别。

`Resources/AchievementFont/MinecraftAE.ttf` 是 Minecraft AE Pixel（AE）的字符子集，仅在进度界面和提示中使用。新增文案或更新材质时，可在仓库根目录用 [资源生成脚本](../../../tools/prepare_achievement_assets.py) 重新生成，运行启动器不需要 Python：

```text
uv run --with pillow==13.0.0 --with fonttools==4.69.1 python tools/prepare_achievement_assets.py <GTCEu.jar> <GTL物品贴图目录> <Minecraft-AE.ttf> <输出目录>
```

将导出的 `circuit_*` 放到当前目录，`MinecraftAE.ttf` 放到 `Resources/AchievementFont/`。

星门终章 `What, How?`（`0:2598`）使用任务书指定的 `SGCraft:sgIrisUpgrade` 图标，取自同一整合包的 `SGCraft-1.4.16-GTNH.jar` 中的 `assets/sgcraft/textures/items/sgIrisUpgrade.png`。
