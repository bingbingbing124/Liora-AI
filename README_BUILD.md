# Liora · Windows x64 发布与验收

## 直接运行

AI 陪伴版双击 `dist\Liora-AI.exe`，请先从托盘退出旧进程。常规发布默认输出 `dist\Liora.exe`。单文件内含 Godot、.NET、角色、纹理、配置和慢跑参考动作。本地行为无需联网，启用 AI 时需能访问配置的服务。运行端无需安装 SDK 或 Godot。分发时请随附 `dist\THIRD_PARTY_NOTICES.txt`，可用同名 `.sha256` 文件核对，例如 `dist\Liora-AI.exe.sha256`。当前构建没有代码签名。

## 一键导出

在工程根目录用 PowerShell 执行以下命令。若旧版 EXE 正在运行，先通过它的托盘菜单退出，避免文件被占用。

```powershell
.\scripts\export_windows.ps1 -Name Liora-AI
# 保留原文件并单独输出修复版时改用下一条
# .\scripts\export_windows.ps1 -Name Liora-fixed
```

- 构建机需要 .NET 8 SDK 和工程的 `tools\Godot\Godot_v4.7.2-stable_mono_win64.exe`，保留同目录 GodotSharp。脚本也会检查当前用户本地安装的 .NET。
- 首次缺少模板时从 Godot 官方发布下载匹配的 4.7.2 .NET 模板包（约 1.2 GB）到 `tools\`，校验 SHA-256 并提取 x64 Release。NuGet 依赖和运行库未缓存时也需联网。本机已备齐。
- 脚本执行 `dotnet build`、`dotnet test`、Godot 无界面导入与 Release 导出。在独立目录启动 EXE 验证骨骼、慢跑、双手接触及睡醒流程，成功后更新 `dist\`。构建日志位于 `.godot\export-<编号>\`。
- 若修改 `config\`、角色或参考动作，请重新打包。导出时 `release_data\` 存放供 CPU 蒙皮和动作重定向读取的原始资源副本。发布前请核对自备资产的分发权限。

## AI 陪伴的独立测试

在 Debug 构建和 Godot 导入后，使用以下命令测试设置、模拟模型列表、气泡原生消息、输入框焦点、Esc、双气泡、静音和静默回复。

```powershell
godot --audio-driver Dummy --quit-after 500 --script tests/ai_probe.gd -- --smoke-runtime --smoke-ai
```

仅使用程序内部模拟请求和固定回复，测试图保存在 `.godot/ai-test-*.png`，内容仅来自测试窗口本身。该测试不读取真实 AI 配置、对话或桌面图像。纯 C# 测试用合成像素验证 Windows JPEG 编码。接口与真实服务的可用性、中文输入法候选和实际音色需在使用环境另验。

## 托盘验收

右键橙色爪印，在「互动与性格」勾选「允许调皮互动（抓鼠标 / 推窗口）」，再打开「动作」→「快捷测试（2 秒后）」。调皮互动默认开启。可在「互动与性格」关闭「自主行动」以便逐个试动作。手动选定的动作会获得约 30 秒优先时间。

| 菜单 | 操作与预期 |
|---|---|
| 抓鼠标荡秋千 | 保持「允许鼠标交互」开启。两秒内将指针移到屏幕中上部，松开按键，等她抓牢再缓慢左右移动。挂住 5–7 秒，单向快速滑动不会脱手。0.45 秒内高速折返三次（每段超过 1600 物理像素/秒）、按鼠标键或 Esc 会松手。落差足够时有机会拍翼缓降。 |
| 拔河拽慢鼠标 | 快捷测试单次使用真实强阻力，独立于日常档位。两秒内松开按键，在非全屏应用里先停手，再向远离角色的方向慢拉。抓住后持续 3.5–4.5 秒，结束后悬停爪印可查看确认次数。 |
| 推动附近窗口 | 打开「允许窗口互动」。把指针放进留有侧边空隙的普通浮窗并松手，确保整窗位于同一工作区。优先选择宽度小于工作区 92% 的浮窗，横移 80–160 个物理像素。只有普通应用均已最大化时才会选择最大化窗口，推顶 1.5 秒后扶膝喘气 2 秒。自动推窗跳过前台窗口。 |
| 边缘探崖 / 好奇歪头 / 打瞌睡与卧倒 | 在高窗顶边试探崖。把指针停在脸旁试歪头。坐姿点头约 6 秒后逐渐蜷卧，点击伸展或直接拖起。 |

等待期间先松开鼠标按键、停止打字。手动拔河可以从远处直接飞来，其他动作可能需要等待恢复支撑。倒计时结束后如果遇到临时拒绝，动作会在 3 秒内重试。最终失败时，托盘会显示原因。关闭调皮仅保留原版扑抓，不会接续真实拔河。

## 真实阻力的边界

- 「拔河阻力」可选「强」「中」「仅动作」，首次默认为强。强和中分别衰减向外分量的 75% 和 68%。每 0.45 秒发力一次，强档以 180–240 物理像素/秒的速度拉向抓取时的胸前位置，到达后停止。「仅动作」用于日常和追指针接续的拔河。标有「真实强阻力」的快捷测试会单次覆盖该档位。
- 开启调皮互动和鼠标交互后，「追到指针 / 起跳飞扑」空中命中接荡秋千，同高度主手第二次轻拍命中后接拔河。关闭调皮互动可只测原来的轻拍和斜扑。
- 手动真实测试可用于普通非全屏应用。非测试拔河仍保留常见工作窗口限制。按 Esc、新按下鼠标左或右键，或在 0.45 秒内高速折返 4 次可以脱手。隐藏、锁屏、全屏或游戏信号及系统拒绝写入会中止。菜单点击的历史按键状态不会使她立即松手。
- Windows 无法判定所有后台、网页和窗口化游戏。**玩游戏前请关闭调皮互动**。独立线程目标采样间隔 4 毫秒，系统调度无法给出绝对 16 毫秒的实时保证。没有持续锁鼠、系统速度更改、按键注入或输入重放。
- 「性格模式」可选乖巧陪伴或活泼调皮。两种模式仍遵守调皮开关，自动抓取间隔至少 60 秒、拔河至少 180 秒、推窗至少 360 秒。快捷测试跳过随机等待和自动冷却，仍受安全条件限制。

## 动作图鉴

完成 Debug 构建和 Godot 导入后，在有显示器的环境运行以下命令。探针使用合成输入，把站立、步态、坐卧、不同部位的拖拽及甩晕彩蛋保存为 `.godot/gallery-*.png`。

```powershell
.\tools\Godot\godot.cmd --fixed-fps 60 --script tests/pose_gallery.gd -- --pose-gallery
```

## 存档与复验

`user://pet_state.json` 通常位于 `%APPDATA%\Godot\app_userdata\DesktopPet\`。原子合并倍率、显示器与归一化脚底位置、性格种子、模式及托盘偏好。原窗口不再提供支撑时回退工作区底部，显示器移除时回主屏。登录启动由用户在托盘明确切换，恢复时以 Windows 当前注册表设置为准。旧版本的模拟拔河档位首次迁移为强，存档写入 `tugVersion` 后保留手动更改的档位。

```powershell
dotnet build
dotnet test
godot --headless --import --quit
godot --headless --fixed-fps 60 -- --smoke-m4
godot --headless --fixed-fps 60 --script tests/sleep_probe.gd -- --smoke-m4
godot --headless --fixed-fps 60 --script tests/contacts_probe.gd -- --smoke-m4
godot --headless --fixed-fps 60 --script tests/contacts_probe.gd -- --smoke-m4 --test-150
godot --fixed-fps 60 --script tests/m4_render_probe.gd -- --smoke-m4
godot --script tests/runtime_probe.gd -- --smoke-runtime
.\scripts\check_push.ps1 -DelayMs 65
```

没有全局 `godot` 时使用 `.\tools\Godot\godot.cmd`。上述 Godot 探针不会移动系统光标、操作其他应用或写入正式存档。推窗脚本只操作它创建并标记的临时测试窗口，验证 111 像素实移、Y 坐标、尺寸与工作区边界。M1–3 的复测方法见 [README.md](README.md)。
