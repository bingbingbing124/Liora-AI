# Liora 桌宠 · 开发进度

## 2026-12-18 ｜ 动作、双屏与托盘优化

- 合入 Liora 交接包的 30 项文件修改和 4 个新增文件。动作更新覆盖放松站姿、背手散步、慢跑腾空、冲刺展臂、翘腿托腮、侧卧呼吸、护裙和头发物理。拎躯干、头、腿、尾巴有各自的反应，新增甩晕和鸭子坐。
- 托盘分为「动作」「角色大小」「互动与性格」「AI 陪伴」「系统设置」。快捷动作遇到临时拒绝时会重试，失败时显示原因。上下排列的双屏修正了接缝和负坐标下的气泡位置。
- 构建 0 警告、0 错误，252 项单测和 14 项 Godot 无界面探针通过。原生托盘、模拟 AI、动作图鉴、重新导出的独立 EXE 自检均通过。当前发布文件可用同名 SHA-256 文件核对。[Liora-AI.exe](dist/Liora-AI.exe) · [SHA-256](dist/Liora-AI.exe.sha256)
- 真实上下双屏和外部 AI 服务仍待实机验证。

## 可选 AI 陪伴版初版记录

初版 Windows x64 构建为 227,272,248 字节，SHA-256 为 `73FA5D9017C7B3C4126D762424A74B5507EFCED19A1D2BB72339967B03A7E43E`。原来的 M4 ZIP 不含 AI 功能。

- 连接、模型、可编辑人设、识图、对话、短句和声音配置见 [README.md](README.md)。`src/Core/Ai` 实现协议、可替换的对话客户端、流式过滤、上下文和动作队列。`src/Companion` 管理会话、普通设置窗口、跟随浮窗和实时合成音。Win32 感知与 DPAPI 保存在 `src/Platform/Windows`。
- `src/AiRuntime.cs` 对接原有主循环。AI 仅在执行动作或短时保持姿态时限制抽选，原 10 Hz UtilityBrain 继续更新。未配置时不启动观察和对话。用户手动动作优先。触发吐槽使用 `InteractionFinished` 事件。日常开关及窗口、鼠标写入保护继续生效。
- 已验收全量构建 0 警告、0 错误，248 项测试通过，Godot 导入和 M1–4 合成回归通过。隔离测试覆盖模拟模型列表和流式回复、标题拦截、图像降级、合成像素 JPEG、密钥加解密、气泡原生点击、输入框焦点及 Esc、双气泡 30% 不透明度、静默入睡。最终独立 EXE 已通过隔离用户目录的无密钥图形启动及 M4 自检。复测见 [README_BUILD.md](README_BUILD.md)。
- 未使用真实密钥，未采集真实桌面或调用外部模型。真实 API、不同输入法候选、混合 DPI、听感和锁屏切换仍需实机验收。标题黑名单无法识别画面里所有敏感内容。
- **旧文件复核**　`dist/Liora-fixed.exe` 当前哈希以 `EE03D606` 开头，与原校验文件不一致，保留原件待查。旧 `dist/Liora.exe` 和 M4 ZIP 的校验与下方历史记录一致。

## M4 历史记录

**2026-12-17 ｜ M4 已完成本地打包，Windows x64 分享包已通过解压和启动验证。** 用户已确认推窗移动和挂鼠标荡秋千跑通。最近四项修复已通过工程验证，待用户复验手感和姿态后再进入日常行为剧本。

## M4 分享包

**对外分享 [Liora-Windows-x64-verified.zip](dist/Liora-Windows-x64-verified.zip)**（98,195,130 字节，约 93.6 MiB）。包内只有 `Liora-fixed.exe` 和 `THIRD_PARTY_NOTICES.txt`，不含个人存档。解压后双击 EXE。首次运行默认开启调皮互动，可右键托盘爪印关闭。

| 2026-12-17 发布文件 | SHA-256 |
|---|---|
| `Liora-Windows-x64-verified.zip`（[校验文件](dist/Liora-Windows-x64-verified.zip.sha256)） | `341D414AE65C49B1E34A4141896FC60CDED16DE44BB91ACDBEABE6291AFF696C` |
| `dist/Liora-fixed.exe` 与 `dist/Liora.exe`（均为 227,167,616 字节） | `6D19ECD3CB0F0EE6A978975B18CBEA351DC118A2E9976EA31F87F74D683E6DE2` |

- **旧包停用**　桌面上的旧 `Liora-Windows-x64.zip` 末尾有 52,941,262 个连续零字节，缺失 ZIP 中央目录结束记录。7-Zip 报头部和数据错误，解出的 EXE 仅 150,620,277 字节，无法运行。损坏发生在哪一步尚未确定。
- **已验证**　用 7-Zip 重新压缩，复制到桌面后再次核对 ZIP 哈希并实际解压。两个文件均与工程原件的 SHA-256 一致。桌面解压版在隔离存档下通过无界面和 OpenGL 启动测试，均加载 89 骨、12 段动画并正常退出。
- **下次发布**　`scripts/export_windows.ps1` 导出 EXE、校验文件和许可说明，不会自动刷新分享包。更新程序后需重新打包并更新 ZIP 校验值，复验接收端副本的哈希、解压结果和启动情况。若解压报错，停止运行残缺 EXE，重新获取完整包。

## M4 的入口和边界

- `src/CompanionRuntime.cs` 协调托盘、10 Hz 大脑和场景。八维性格、能量与行为评分见 `src/Behavior/UtilityBrain.cs`。四档帧率与休眠后恢复见 `DynamicFrameScheduler.cs`。扩展订阅入口为 `Main.Events`，接口在 `src/Core/Events/ICompanionEventBus.cs`。
- `src/Core/PetState.cs` 负责原子存档与按显示器恢复。旧模拟档一次性迁移为强，写入 `tugVersion` 后保留用户选择。使用与复测见 [README_BUILD.md](README_BUILD.md)。
- `src/Core/MischiefMotion.cs` 和 `HabitMotion.cs` 管理调皮互动、探崖、歪头和睡醒。托盘「动作」→「快捷测试（2 秒后）」可单独验收。快捷拔河会单次使用真实强阻力，包括日常档位为「仅动作」时。遇到全屏、游戏信号或写入失败时停止。系统调度和游戏识别无法保证绝对 16 ms 响应或识别所有游戏。

### 最近四项修复与复验

| 项目 | 当前实现与验证结果 |
|---|---|
| 拔河 | `CursorResistance.cs` 按上次应用的光标位置计算用户增量，双轴累积小数。`Win32Mischief.cs` 目标采样间隔 4 ms。强档持续 3.5–4.5 秒，向外阻尼 75%，每 0.45 秒发力，回拉速度 180–240 px/s。按 Esc、新按下左或右键、0.45 秒内高速折返 4 次均可脱手。150% 倍率下用隔离的旧模拟存档做过一次真实托盘测试，54 次写入全部回读确认，0.257 秒回拉 55.1 px。 |
| 坐卧与裙摆 | `SleepSupport.cs` 以臀底贴边，小腿和靴子在边线前方下垂。侧卧只由低侧肩、肋、髋和手臂支撑，衣物与鞋底不参与定高。`SecondaryBones.cs` 让裙摆顺世界重力铺平。默认倍率下脚踝低于边线约 54 px。侧卧实测屈髋 58° / 53°、屈膝 94° / 91°，两次承重蒙皮采样距平台约 0.05 和 0.24 px。 |
| 推窗手掌 | `FrameContacts.cs` 分别标定左右手，`CompanionPose.cs` 将掌心法线对准推进方向、手指朝上。双向共 364 次掌心采样通过。保留 `WindowPush.cs` 的 80–160 px 行程和延迟判定，测试窗增加 65 ms 延迟后实移 111 px，Y 和尺寸不变。 |
| 悬挂防抖 | `Main.cs` 在渲染帧复用一次光标采样，`CoordinateMapper.cs` 将宿主整数移窗残差补回角色根节点。100% 和 150% 倍率下合成指针抓握投影误差均小于 0.001 逻辑像素。挂满 5–7 秒或 0.45 秒内 3 次高速折返可松手。 |

## 已实现模块

`StartPet.cmd` → `project.godot` → `scenes/Main.tscn` → `src/Main.cs`。Godot 4.7.2 .NET / .NET 8，`tools/Godot/godot.cmd`、`DesktopPet.sln`、`DesktopPet.csproj`。

| 目录 | 职责 | 文件 |
|---|---|---|
| `src/Platform/` | 平台接口、穿透、托盘与启动项 | `IDesktopPlatformBridge.cs`、`PassthroughController.cs`、`TrayController.cs` |
| `src/Platform/Windows/` | 透明宿主、窗口事件、多屏、任务栏、全屏隐藏 | `Win32WindowStylist.cs`、`Win32DwmBridge.cs` |
| `src/World/` | 坐标、Z 序、可见台面与侧壁 | `CoordinateMapper.cs`、`DesktopGeometry.cs`、`IntervalSubtractor.cs`、`DesktopTopologyBuilder.cs` |
| `src/World/` | 跳跃寻路、探头选边、命中区裁剪 | `PlatformNavGraph.cs`、`PeekPlanner.cs`、`VisibleRegion.cs` |
| `src/Core/` | 运动、攀爬、支撑、跟窗 | `PetMotion.cs`、`DesktopMotion.cs`、`ContactMotion.cs`、`WindowAnchorController.cs` |
| `src/Core/` | 抓取、飞行、探头、追指针 | `GripMotion.cs`、`AerialMotion.cs`、`PeekMotion.cs`、`PointerPounce.cs` |
| `src/Core/` | IK 数学、蒙皮凸包、触摸分类、倍率 | `TwoBone.cs`、`SkinHull.cs`、`TouchClassifier.cs`、`DisplayScale.cs` |
| `src/Character/` | 扫骨、三层状态机、动画混合 | `RigInspector.cs`、`ThreeLayerHfsm.cs`、`AnimationGraph.cs`、`CharacterAnimator.cs` |
| `src/Character/` | 姿态修改、骨骼叠加、惯性 | `PetPoseModifier.cs`、`BonePoseLayer.cs`、`ProceduralPoses.cs`、`MotionDynamics.cs` |
| `src/Character/` | 动作重定向、步态、翼拍 | `BvhMotion.cs`、`MotionReferenceRetargeter.cs`、`RunStride.cs`、`RunningPose.cs`、`SprintPose.cs`、`WingPose.cs` |
| `src/Character/` | 肢体 IK、扣边、倒挂、遮挡 | `LimbIkController.cs`、`FrameContacts.cs`、`InvertedPose.cs`、`PhantomOccluderManager.cs` |
| `src/Character/` | 裙尾弹簧、碰撞、防抖、尾部动作 | `SecondaryBones.cs`、`SpringChain.cs`、`SkirtDynamics.cs`、`SkirtSkinGuard.cs`、`TailBrain.cs` |
| `src/` | 桌面碰撞与场景探针 | `DesktopColliders.cs`、`DesktopProbe.cs`、`Milestone3Probe.cs`、`EdgeProbe.cs` |

## 骨骼与裙摆

- **绑定**　`assets/character/Liora_R12_Pet.glb`，非 VRM，89 骨、12 片段、朝 +Z。`--inspect-rig` 输出 `config/rig_dump.json`。只按 `config/rig_profile.json` 绑定，禁止硬编码骨号或覆盖已有映射。`Visage` 形变驱动眨眼和视线。每翼 6 骨，Ray1 接翼根，Ray2–4 接翼臂。
- **顺序**　AnimationTree → PetPoseModifier → 肢体 IK → 裙尾 → 最终姿态拾取。双脚先独立探测支撑再调骨盆。四肢用双骨 IK，抓尾用 FABRIK。禁止通用脚底 IK 覆盖跑步支撑或落地屈膝。
- **裙摆**　前、侧左右各一骨，后裙两节，末端沿局部 +Y。静站恢复绑定姿势，裙根不平移。前裙最多抬至静息角 +15°，碰腿向侧让位，坐姿上限 85°。大腿、骨盆胶囊半径取身高的 5.1%、6%，均不超过静息骨段到肢体轴线距离的 82%。
- **倒挂与防抖**　受力膝约 8°，双膝向骨盆前方，自由腿收拢并贴近受力腿。双手护住两侧髋部，侧裙收拢，末端保留在宿主窗口内。骨盆上轴与世界上轴的点积经 0.16 s EMA，局部权重取 `SmoothStep(-0.35, 0.45, filteredUprightDot)`，余量让侧后裙向世界 −Y 垂落并避让胸肩头。Verlet 当前点与历史点同步平移，根加速度软限幅 32 倍身高/s²，角速度及裙骨转速上限 315°/s。胶囊用阻尼排斥，禁止重力硬切或碰撞瞬移。
- **龙尾**　11 节，以骨盆正后方为中线。独立慢摆 4.8 s，静息时每 6–12 s 随机动作，保留悬垂和急停余振。
- **头发与侧卧**　`hairL`、`hairR` 及发梢长度来自骨骼配置。头部直立时保留发型，倾斜时按重力和身体胶囊求解。侧卧时腿在骨盆矢状面内屈曲，裙片和发梢沿台面铺开。保留 `sleep_probe.gd` 的台面接触检查。

## 攀爬、探头与扑抓 IK

默认身高 270 逻辑像素、倍率 100%。深度相对窗面 `Zₖ = −0.8k m`，正值朝观众。

| 动作 | 已调参数 | 禁止回退 |
|---|---|---|
| 夹墙攀爬 | 躯干距边 22 px。右边缘左手左脚在前，左边缘右手右脚在前。近侧掌指、靴尖 +0.08 m，远侧 −0.12 m。近、远靴尖分别深入 21、27 px | 保留对侧提膝、远侧遮挡，禁止双脚贴同一竖线 |
| 攀爬手 | 每 0.43 s 换手，上升约 45.6 px。抓点由锁骨上方至头顶附近。掌根贴 `edgeX`，拇指朝上，四指水平微曲扣入 6–10 px，实测约 8 px | 不低位平戳、垂腕或整掌伸入窗内 |
| 侧探 | 优先选应用可见边，跳过遮不住身体的小窗，底部任务栏兜底。根节点 −0.25 m，骨盆距边约 82 px（比旧版多内收 43 px）。腰胸颈合计侧弯 36°，分配 72% / 22% / 6%，窗后补偿腰部横移 | 只露半张脸、龙角与扣边手。禁止骨盆带动全身倾斜，裙、腿、尾、袖不得外漏 |
| 探头扣手 | 腕根先在窗后对齐 `edgeX` / `edgeY`，掌指 +0.04 m，四指并拢微曲扣入约 13 px（8–14 px）。缩回时反序 | 不平摊五指、切断手腕或让袖口穿窗。两手之间和被遮身体必须穿透 |
| 同高度抓指针 | 停距取当前倍率下肩至中指尖总长的 72%，约 62 px，最低 35 px。前倾 10°–14°，主手沉肘、微曲 29°–34°，轻拍两次，副手留腰侧 | 禁止贴脸停步、架肘挡脸、双手抱头 |
| 上方扑抓 | 水平 80–220 px、仰角约 35°–65° 时预判斜扑。指针高出头部超过 40 px 时斜跳，超过 260 px 时展翼飞扑。空中双手触碰 | 不先跑到正下方垂直起跳，不把地面单手动作套到空中 |

## 步态与桌面约束

- **步态与物理**　`assets/reference_motions/Quaternius_Jog.glb` → `ReferenceJog`，按位移定相。小跑 124 px/s、前倾 7°，冲刺 198.4 px/s、19°，两套曲线独立。保留 100 ms 抛速采样、落地弹簧 140 / 12、长距离失足单次约 30% 缓降。禁止缩放模型模拟落地。
- **动作回归**　保持放松站姿、背手散步、慢跑贴身屈臂和冲刺展臂。移动脚底贴地使用连续权重，慢跑弹跳曲线保持速度连续。
- **桌面**　`config/app_settings.json` 默认宿主 420×420，透明置顶、不抢焦点。WinEvent + 3 Hz 校准，按 DWM 可见边界和真实 Z 序建面，禁止用裸 `GetWindowRect`。锚点随窗双轴移动，失撑或速度超过 1650 px/s 时继承速度脱离。仅在站稳后提交 50%–200% 倍率并同步相机、碰撞、拾取，运动中只移窗。启用调皮互动和鼠标交互后，飞扑命中接悬挂、第二拍命中接拔河，关闭调皮时保留原轨迹。
- **遮挡**　`shaders/phantom_occluder.gdshader` 用圆角 SDF、透明写深度和接触阴影。拾取层 1，桌面层 2。常规 30 Hz 蒙皮凸包，遮挡时逐帧裁剪分离命中区。禁止运行时 GPU 回读。
- **菜单与显示器**　托盘菜单项按 ID 查找。跨屏邻接用显示器完整边界，运动限位用工作区。气泡定位前先将 Win32 虚拟屏坐标换算到 Godot。

## 验证与下一步

- **M4 代码验证**　构建 0 警告、0 错误，xUnit 191 项通过。Godot 导入、M1–3 骨骼和 GL 探针、Windows 跟窗与穿透、托盘计时和四档调度、M4 合成指针及独立 EXE 均已通过。
- **待验收**　复验拔河反拉手感、坐卧贴边与裙摆、左右推窗手姿和悬挂稳定性。真实管理员窗口、混合 DPI 热插拔、锁屏和游戏切换尚未实测。此前真实光标测试仅获一次授权，后续常规回归继续使用合成输入。

改代码后运行 `dotnet build`、`dotnet test`、`godot --headless --import --quit`。复测见 [README.md](README.md)。新坐卧、悬挂和双掌的量测见 `tests/contacts_probe.gd` 和 `tests/sleep_probe.gd`。手姿和遮挡先查 `tests/edge_probe.gd`、`tests/m3_render_probe.gd`，骨骼和裙摆查 `tests/` 下的 `audit_skin.gd`、`rest_probe.gd`、`pose_probe.gd`、`secondary_probe.gd`、`m3_pose_probe.gd`。Windows 跟窗与穿透用 `scripts/check_desktop.ps1`、`scripts/check_m3.ps1`。
