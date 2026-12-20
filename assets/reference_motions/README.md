# 跑步参考动作

`Quaternius_Jog.glb` 是 Quaternius 的 Universal Animation Library（Standard）中抽取的单个 `Jog_Fwd_Loop`，CC0 1.0。保留骨架、蒙皮和这一段动画，未包含其余动画。它是通用人形参考，不是特定女性演员的实拍动捕。原始许可证见 `Quaternius-LICENSE.txt`。

- 作者与许可：https://quaternius.com/packs/universalanimationlibrary.html
- 来源镜像：https://github.com/WaviestSun/atelier-packs/releases/download/characters-1/UAL1_Standard.glb
- 原包 SHA-256：`69591853d817488edaa8fd9bf8fc1d821eaeaf789f8627b3cd23b41c4ed67997`
- 提取后 SHA-256：`7bb66a7125399141393b282d827d2187632748255c436ff6afe755dcfb17e7df`

使用时把有权使用的单周期慢跑 `.bvh` 或内嵌资源 `.glb` 直接放入本目录，重启桌宠。请保留 `.gdignore`，文件经本地解析而非项目导入，不需要服务器或在线连接。GLB 优先匹配含 Jog 的片段，其次是 Run；只有一个动画时，文件名也可提示动作类型。BVH 使用 OFFSET 作为静息位置、按 CHANNELS 声明顺序应用旋转。仅使用一个完整跑步周期，非循环长录制请先裁切。

优先级：角色自身已绑定的独立 Run；本目录用户文件（文件名顺序）；随附的 Quaternius 参考；最后是内置轻跑。`--no-reference` 可在诊断时忽略目录。识别通用英文、左右前后缀、Mixamo 和 Quaternius 风格的主要关节；不支持的命名或无可用步幅时会给出警告后尝试下一份文件。目标骨骼来自 `config/rig_profile.json`。原始角色和参考文件均不被运行时修改。
