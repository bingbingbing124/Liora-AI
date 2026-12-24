# Liora 桌宠 · 开发进度

## 2026-12-25 ｜ v0.3.2 源码整理与独立构建验证

- 清理可再生的构建缓存、工具链副本、临时导出及重复验包文件。保留发行包、回退资料和原验收记录。更新忽略规则、[源码构建说明](README_BUILD.md)和[使用指南](README.md)，将历史报告中的本机入口与仓库内可访问的链接区分开。
- 以 379 个已追踪文件及 7 个拟新增文件建立独立副本，另提供 Godot 官方本地 NuGet 包。使用 .NET 8、Godot 4.7.2 .NET，在已有依赖缓存的环境运行 `dotnet build -m:1 -p:UseSharedCompilation=false`、`dotnet test --no-build --no-restore -m:1`。构建 0 警告、0 错误，494 项测试全部通过。隔离用户目录与独立 Windows 测试桌面下，`--headless --import --quit`、M4、昵称、双气泡、历史回看探针均退出 0。未接入真实服务或使用正式存档。
- 本机 `.godot/slim-review/` 保留清理清单、测试证据及整理前文档。可对照 `before/` 撤销本轮文档及忽略规则改动。已清理的构建产物需重新生成，历史调试截图未逐份留档。原 v0.3.2 EXE 未重新导出。后续待审核提交清单和实际桌面验证。


## 2026-12-25 ｜ v0.3.2 昵称更新版已覆盖本机 EXE

- 按用户要求保持 0.3.2，覆盖 `dist/Liora-AI-v0.3.2.exe` 和同名校验文件。新包 227,584,824 字节，SHA-256 `64BFC3C0D5DFE5B7C172D70546A2BA07CAF71A3A182759E0EA74355AF11D31EA`。含「AI 陪伴 → 龙娘人设 → 桌宠昵称」、双气泡与历史面板。第三方声明一致，早期版本包未变化。
- 在 `.godot/v032-nick/src-copy/` 运行 `scripts/export_windows.ps1 -Name Liora-AI-v0.3.2`。构建 0 警告 0 错误，494 项单测、Godot 导入、Windows x64 Release 导出和 M4 烟测通过。内嵌程序集与 Release DLL 一致，含昵称编辑和提示词组装逻辑。沙箱有根证书库读取提示，覆盖后以独立用户目录重跑最终 EXE 无界面自检，退出 0 且未再提示。日志见 `.godot/v032-nick/check/smoke.log`。
- 关闭桌宠后可从 `backups/v0.3.2-before-nickname/` 恢复旧 EXE 与校验文件。新旧摘要见[版本核对表](docs/v0.3.0/版本核对.md)。昵称界面和模拟 API 证据见上一轮记录。未使用真实服务或用户数据，未提交、签名或外发。后续可在日常桌面复验自称与设置。


## 2026-12-25 ｜ 人设昵称 · 源码已验证，未更新 v0.3.2 EXE

- 在「AI 陪伴 → 龙娘人设」新增每套预设独立的「桌宠昵称」。留空或旧档使用 Liora，最多 16 个字符。气泡及最近 20 条回看显示当前昵称。仅改昵称保留已有上下文和回看。聊天、观察、主动搭话及人设权重生成使用所选昵称和提示词。获取模型、投喂和手记润色不附昵称。保存和生成前检查敏感信息，超长拒绝而不截短。
- 修改 `src/Core/Ai/` 的 AiSettings、Perception、OpenAiClient，`src/Companion/` 的 SettingsPanel、ProfilePanel、CompanionSession、ChatOverlay、ChatBubble、HistoryPanel，以及 AiProbe、AiTests、ai_probe.gd 和 README_BUILD。未改变密钥存储、版本号或现有发行物。
- `dotnet build -m:1 -p:UseSharedCompilation=false -p:NuGetAudit=false` 为 0 警告 0 错误，`dotnet test --no-build --no-restore -m:1` 494/494。首轮模拟长密钥被截短导致敏感信息测试失败，已改成校验完整输入并通过复测。Godot 4.7.2 .NET 隔离导入、昵称、常规 AI、具身对话、分享回访和历史面板探针均退出 0。证据见 `.godot/nickname/final/`。用模拟请求核对内容，未调用真实 API，未使用真实配置或用户存档。
- 回退按 `.godot/nickname/before/` 对照仅撤销本轮文件差异。后续可在新版打包后复验实际模型的自称。未提交或发布。


## 2026-12-25 ｜ v0.3.2 Windows x64 单文件 EXE 已打包

- 本地入口 `dist/Liora-AI-v0.3.2.exe`，227,582,264 字节。包含双气泡和最近 20 条回看。SHA-256 为 `B5CC99BBCD0902D3CB5249D61A36A2E9DD0BCB4780FA5D4FBEE527481D1765D3`。配套同名 `.sha256` 和 `THIRD_PARTY_NOTICES-v0.3.2.txt`。内嵌项目版本已核对为 0.3.2，Windows 文件版本仍显示 Godot 4.7.2。未制作 ZIP、签名、提交或发布。
- 更新 `project.godot` 和版本文档，在 `.godot/v032/src-copy/` 中按 363 个输入文件的清单制作独立副本，运行 `scripts/export_windows.ps1 -Name Liora-AI-v0.3.2`。构建 0 警告 0 错误，491 项单测、无界面导入、Release 导出和独立 EXE M4 烟测通过。内嵌程序集与 Release DLL 一致，包含新气泡和回看模块。沙箱内有证书库读取提示，最终文件在隔离用户目录重新运行无界面自检退出 0，无此提示，89 根骨骼、12 段动画、参考动作与落地检查通过。见 `.godot/v032/check/smoke.log`。
- 原有 EXE、ZIP、摘要和第三方声明均复查未变。回退可在退出新版后用原 v0.3.1 包，打包前版本文件和文档备份在 `.godot/v032/before/`。未用真实数据、真实 API 或前台桌面测试新版 EXE。后续优先实机试用滚轮、输入法、混合 DPI 和顶沿表现。


## 2026-12-25 ｜ 最近 20 条聊天回看 · 源码已验证，未打包

- 顶栏「记录」和气泡上滚可展开。面板替代上方紫气泡，默认贴底，高度最多 300 逻辑像素。上翻后新消息到达保持阅读位置，提示「新消息 ↓」。再次点击、Esc 或外部点击可收起。点击正文或「回复 ›」继续唤出输入框。
- 回看与模型上下文分离。每条记录有独立编号、角色、文本和时间，只留在进程内存。清空对话、重置相处记录或切换敏感配置时清空。投喂、带情景记忆检索的对话和本地回访不入队。
- 新增 `src/Core/Ai/ChatHistory.cs`、`src/Companion/HistoryPanel.cs` 和对应 UID。修改同目录的 `BubbleLayout.cs`、`ChatBubble.cs`、`ChatOverlay.cs`、`CompanionSession.cs`、`SharingPanel.cs`、`KeepsakeRuntime.cs`，以及 `src/Platform/Windows/BubbleWindow.cs`、`src/AiProbe.cs`、`tests/ai_probe.gd` 和 `tests/DesktopPet.Core.Tests/AiActionTests.cs`。复测见[构建说明](README_BUILD.md)中的 `--test-history`。
- `dotnet build -m:1 -p:UseSharedCompilation=false -p:NuGetAudit=false` 为 0 警告 0 错误，`dotnet test --no-build --no-restore -m:1` 491/491。隔离用户目录与 Windows 测试桌面中，Godot 4.7.2 .NET 的 `--headless --import --quit`、历史面板、分享与回访、双气泡、常规 AI、具身对话探针均退出 0。日志和测试窗口图见 `.godot/chat-history/final/`。
- 模拟服务和原生窗口消息覆盖两种入口、贴底、滚动、淘汰后定位、未读提示、清空和回复聚焦。Esc、外部点击和混合 DPI 使用合成输入或几何。实际滚轮与下层应用的联动、物理多屏和外部模型待实机复验。未使用真实存档或密钥，未提交或发布。
- 回退时对照 `.godot/chat-history/before/` 仅撤销本轮差异，移除新增的两个源文件与对应 UID，保留上一轮双气泡及 v0.3.1 修复。下一步为实机试用。

## 2026-12-25 ｜ 对话双气泡重构 · 已验证源码，未重新打包

- `ChatOverlay` 将 `activePrompt`、`activeReply` 固定为两个槽位，`ChatBubble` 负责原生窗口绘制。短句右上收宽，超过 250 逻辑像素时省略显示，发送原文不变。Liora 保留逐字显示与点击聚焦，等待时显示跳动圆点，主动搭话移除旧问题。入场约 0.20 秒，退场约 0.30 秒，悬停暂停。工作区放不下两者时优先显示回复。
- 代码涉及 `src/AiRuntime.cs`、`src/Companion/` 下的 `ChatOverlay.cs`、`ChatBubble.cs` 及 UID、`CompanionSession.cs`、`KeepsakeRuntime.cs` 和 `src/Core/Ai/BubbleLayout.cs`。验证涉及 `src/AiProbe.cs`、`tests/ai_probe.gd`、`tests/DesktopPet.Core.Tests/AiActionTests.cs`。复验命令见[构建说明](README_BUILD.md)，原包与源码差异见[版本核对](docs/v0.3.0/版本核对.md)。
- .NET 8 和 Godot 4.7.2 .NET。运行 `dotnet build -m:1 -p:UseSharedCompilation=false -p:NuGetAudit=false`，0 警告 0 错误。`dotnet test --no-build --no-restore -m:1` 通过 486 项。隔离用户目录和 Windows 测试桌面下 `--headless --import --quit` 及默认 AI、双气泡、具身对话、分享与回访探针均退出 0。证据在 `.godot/chat-ui/final/`。合图由两个测试窗口的纹理按实际相对位置拼接。
- 覆盖原生点击、输入框聚焦、Esc、按钮和回车、延迟回复、替换、静默、主动消息、合成悬停、淡出上移及离线回访。模拟服务，未使用实际存档或密钥。混合 DPI 与负坐标用合成几何测试。真实屏幕上沿拖动、真实鼠标悬停、输入法与真实服务待复验。
- 回退时对照 `.godot/chat-ui/before/` 只撤销本轮差异，并移除本轮新增的 `ChatBubble.cs` 和 UID，保留先前 v0.3.1 修复与文档整理。未更新版本号、发行包或远程仓库。下一步为实机试用。

## 2026-12-24 ｜ 版本核对与交接

**公开版为 [V0.3.0](https://github.com/bingbingbing124/Liora-AI/releases/tag/V0.3.0)，本机修复包为 `dist/Liora-AI-v0.3.1.exe`。** 不带版本号的 `dist/Liora-AI.exe` 对应 v0.2.0。试用脚本只启动旧包。详见[版本核对表、校验值和恢复说明](docs/v0.3.0/版本核对.md)。

- GitHub 标签 `V0.3.0` 指向 `eef796c`。核对时本地与远程 main 均为 `01ca5ad`。v0.3.1 六个修复相关文件仍未提交，已在本机 `backups/v0.3.1/` 保存补丁并做双向适用性检查。
- 本次核对了独立 EXE、ZIP 内容、内嵌资源、对应的 Release DLL、导出日志及公开附件摘要。修改了文档并保存本地备份，未改源码、运行程序、重新打包、提交或发布。
- 下一步优先在隔离 Windows 桌面复验 **v0.3.1** 顶沿微动、双气泡及输入框避让，再决定是否提交和发布。旧试用版的结果仅供对照。

## 2026-12-24 ｜ v0.3.1 本地修复与紧急测试

- v0.3.1 统一了气泡绘制与点击轮廓，改为半高半径，增加顶沿左右候选交替测试。历史记录为 484 项单测、导入、隔离 AI 图形探针、Release 导出和单文件 M4 烟测通过。图形探针未模拟真实顶沿移动。
- 紧急测试版已有 0.18 秒定位稳定期，仍使用小圆角。历史记录为 483 项单测和 M4 烟测通过。该包额外包含测试环境编辑器资源，仅保留作对照。

## 2026-12-24 ｜ v0.3.0 阶段 7 已验收，后续已公开

- [阶段 7 报告与回退](docs/v0.3.0/阶段7发布候选与回退.md)记录 482 项单测、隔离候选、自检、历史摘要异常和合成旧档演练。公开 ZIP 与本地同版 ZIP 摘要一致。公开后反馈了气泡棱角和顶沿闪动。
- Windows 10、混合 DPI、实桌穿透、全屏锁屏、输入法、真实音色、长稳、三轮性能对照和人工图像差异仍待补验。下方各阶段的待确认、发布情况与异常描述均按当时状态保留。

## 2026-12-23 ｜ v0.3.0 阶段 6 · 手记与习惯完成，待试用

- [阶段 6 报告、试用及回退](docs/v0.3.0/阶段6手记与习惯.md)覆盖 R14–R17。托盘「AI 陪伴 → 观察手记与习惯」新增默认关闭的手记和独立学习开关。按本地日期汇总，逐条选入情景记忆，润色每次确认。学习可停、可重置，睡前只在当前可达边缘选点。旧相处统计、纸条、配方和 AI 授权保留。
- 工程内 `.godot/phase6/` 保留试用版、`before/` 和 `evidence/`。构建 0 警告 0 错误，482 项单测、导入、9 项无界面、12 项图形回归和隔离普通启动通过。核对了来源删除、清理中断、过期回复、偏好上限、慢拖位移及合成屏幕变化。未使用正式存档、密钥或发行物。
- 真实模型、真实输入与物理混合 DPI、全屏锁屏、音色和长稳待验。旧单独 EXE 异常未处理。回退按报告与 `evidence/changes.txt` 对照 `before/` 只撤销本轮，保留此前改动与用户数据。未提交、导出或发布。**等待试用确认，未进入阶段 7。**

## 2026-12-23 ｜ v0.3.0 阶段 5 · 投喂与牵挂完成，待试用

- [阶段 5 报告、试用及回退](docs/v0.3.0/阶段5投喂与牵挂.md)覆盖 R12、R13、R17。托盘「AI 陪伴」新增投喂预览与逐次确认、默认关闭的情景记忆。手动确认本地保存，按条选择模型授权或一次本地回访。记忆以独立明文文件保存，关闭 AI 后仍可回访。手写纸条及旧设置保留。
- 工程内 `.godot/phase5/` 保留试用版、`before/` 和 `evidence/`。构建 0 警告 0 错误，463 项单测、导入、9 项无界面和 11 项图形验证通过。合成 WM_DROPFILES、取消与撤权、跨年跨时区回访、重载去重、备份和清理中断恢复、迟到回调验证通过。未接触正式存档、密钥和发行物。
- 真实资源管理器、系统选文件与剪贴板、真实模型、物理多屏、全屏锁屏、实际音色与长稳待验。旧单独 EXE 异常未处理。回退按报告及 `evidence/changes.txt` 对照 `before/` 仅撤销本轮，保留此前改动和用户数据。未提交、导出或发布。**等待试用确认，未进入阶段 6。**

## 2026-12-23 ｜ v0.3.0 阶段 4 · 具身对话完成，待试用

- [阶段 4 报告、试用和回退](docs/v0.3.0/阶段4具身对话.md)覆盖 R07–R11、R17。接入受限表演、安慰与临时氛围、主动额度和退避、请求失效与离线降级。按本轮确认，标题与进程、截图、相处状态分别可开关，默认关闭，保存后持续生效。旧识图不继承为新授权。保留独立的手写纸条和记忆小抄设置。
- `.godot/phase4/` 保留隔离副本、`before/` 和 `evidence/`。构建 0 警告 0 错误，427 项单测、Godot 导入、9 项无界面和 10 项图形回归通过。模拟服务验证旧回复丢弃及禁用后零新请求。未接触正式存档、密钥或发行物。
- 真实服务、真实敏感页面、物理多屏、全屏锁屏、音色及长稳未测。规则不能识别所有截图隐私。旧 EXE 异常仍待查。按报告及 `evidence/changes.txt` 对照 `before/` 回退，旧版恢复前关闭 AI。未提交、导出或发布。**等待试用确认，未进入阶段 5。**

## 2026-12-23 ｜ v0.3.0 阶段 3 · 离线生活完成，待试用

- [阶段 3 报告与试用入口](docs/v0.3.0/阶段3离线生活.md)覆盖 R04、R05、R06、R17。六类故事共用动作执行器。托盘「互动与性格 → 安静陪伴模式」保留主动聊天、召回及安全恢复。持续输入后留约 45 秒阅读时间。抓取时拔屏不抢控制，松手后执行普通召回。
- 工程内 `.godot/phase3/` 存放试用副本、隔离偏好、`before/` 和 `evidence/`。试用初始关闭调皮互动，无 AI 配置。构建 0 警告 0 错误，378 项单测、Godot 导入、9 项无界面及 7 项图形探针通过。两次普通启动识别 Hello 与 Brief，忙碌时跳过问候。合成推窗、上下屏和拔屏验证通过。
- 物理混合 DPI、真实输入与推窗、全屏锁屏、音色、外部服务及长稳待验。旧 EXE 异常未查明。回退按报告和 `evidence/final/changes.txt` 对照 `before/`，保留阶段 1、2 与用户存档。未提交、导出或发布。**先等离线试用反馈及确认，未开始阶段 4。**

## 2026-12-23 ｜ v0.3.0 阶段 2 · 离线情绪完成，待确认

- [阶段 2 报告](docs/v0.3.0/阶段2离线情绪.md)覆盖 R01、R02、R03、R17。摸头、轻戳、粗暴摇晃、推窗结果和休息影响短期情绪。普通搬动只计抓取次数。原 10 Hz 行为选择接入作息与陪伴意愿，站坐时增加短暂视线、表情和翼尾变化。新增独立的 `pet_emotion.json`，保留旧配置、手写纸条及阶段 1 权限边界。
- 同级目录 `Liora-v030-phase2/evidence/final/` 保留日志及 14 帧对照图。构建 0 警告 0 错误，315 项单测、Godot 导入、8 项无界面探针、7 次图形回归和 9 次隔离普通启动通过。两轮情绪日志一致，渲染有 346 个颜色通道值相差 1 级。未知版本测试触发预期提示且保留原件。
- 真实推窗、物理多屏、系统挂起、外部服务、听感及长稳待验。旧 EXE 校验异常仍待查。本轮未提交、导出或发布。回退按报告清单对照隔离目录 `before/` 撤销本阶段改动，保留阶段 1 和用户数据。**等用户确认后再做阶段 3。**

## 2026-12-23 ｜ v0.3.0 阶段 1 · 动作与互动完成，待确认

- [阶段 1 报告](docs/v0.3.0/阶段1动作与互动.md)覆盖 R03、R04、R08、R17 基础。新增动作目录、执行编号与结果、本地互动观察器、动作采样、自制 BVH 转换工具与探针。托盘「动作 → 动作预览」可播放挥手、三轮深呼吸、点头致意。轻戳、自主站立时的近距离招呼及允许的 AI 请求共用执行判断。
- 用户本轮确认提前收紧 AI 桌面权限。推窗、拔河旧标签在本地拒绝，模型追指针不会转成真实拔河。托盘与本地玩法保留，不改识图、标题、密钥或存档。回退到旧版会恢复旧权限，应关闭 AI。
- 隔离目录 `Liora-v030-phase1/`。构建 0 警告 0 错误，290 项单测、Godot 导入、10 项无界面探针、12 项图形回归及额外缺资源检查均通过。三视角图、14 组旧动作差异、托盘重试、模拟回复和独立包日志见 `evidence/`。未发布、未提交。
- **校验异常待查，禁止拿异常副本分发。** 首份测试副本 `standalone/` 自检后复核与隔离导出原件相差 1 字节。已停用并原样保留。静置、分项及 `check-combined/` 连续三步新副本均与隔离导出原件一致，核验记录见 `evidence/check-combined.txt`。阶段 0 的工程 dist 单独 EXE 仍未运行或覆盖。
- 真实第三方动作授权与重定向、物理多屏、用户输入接管、真实服务、音色及长稳仍待验。回退仅撤销阶段 1 文件和接入改动，保留既有工作区文档与正式数据。**等用户确认后再做阶段 2。**

## 2026-12-23 ｜ v0.3.0 阶段 0 · 运行基线完成，待确认

- **发行文件异常待查。** 开工时 `dist/Liora-AI.exe` 与同名校验文件一致。收尾复核为 `8E9991E0…5DF84052`，与开工副本相差 1 字节，原因未定。请暂勿使用或分发这个单独的 EXE。发布 ZIP 内的 EXE 与已通过测试的独立副本逐字节相同，仍为 `FA70F2F2…55A1BF05`。未运行异常文件、未覆盖原件或校验文件。
- 沿用能力与 R17 的[运行基线报告](docs/v0.3.0/阶段0运行基线.md)已写入。同步更新本进度、[方案首页](docs/v0.3.0/README.md)及[验收记录](docs/v0.3.0/验收计划.md)。基准为 `5688730`，本轮未改工程源码、配置、模型或真实存档。
- Windows 11 26200，RTX 3080 Ti，Godot 4.7.2 .NET，SDK 8.0.428。隔离副本 `dotnet build` 0 警告 0 错误，`dotnet test` 266/266，`godot --headless --import --quit`、M4、睡姿、100% / 合成 150% 接触、M3/M4 图形、两轮动作图鉴、托盘与模拟 AI 均通过。历史 EXE 独立自检和合成旧档两次启动通过。
- 工程同级独立目录 `Liora-v030-baseline-5688730/` 保留归档、旧包、`evidence/` 测试图及日志和 `baseline/comparison.csv`。七场景正常时钟各预热 1 分钟，连续 3 轮各 3 分钟。行走、飞行、抓取活动 P95 约 16.67 ms，隐藏停绘，模拟对话含预热 60/60。空闲 CPU 波动、飞行长帧、聊天私有工作集变化详见报告。
- 未测真实桌面输入、混合 DPI、锁屏全屏、实际音色、外部服务与长稳。回退仅撤销本轮文档更新，保留已有改动和独立对照。未提交、未导出、未发布。**等用户确认后再做阶段 1。**

## 2026-12-22 ｜ v0.3.0 方案已认可，待运行基线

- 已整理[开发方案](docs/v0.3.0/README.md)、[产品需求 R01–R17](docs/v0.3.0/产品需求.md)、[动作扩展与公开库接入](docs/v0.3.0/动作扩展.md)和[验收计划](docs/v0.3.0/验收计划.md)。按阶段 0–7 推进，先交付可试用的离线生活，再扩展对话与长期陪伴。
- 本次仅整理文档。阶段 0 已完成源码、测试工程和模型的静态核对。未运行构建、测试、Godot 或独立包，未改动代码、资产、配置和发行物。下方旧测试结果属于历史记录。
- **下次收到开工指令后只做阶段 0 的运行基线。** 先核对 v0.2.0 基准提交 `5688730` 与旧包摘要，按验收计划隔离工作目录和用户数据，检查构建、单测、导入、动作及模拟 AI，记录同机性能和未测项。禁止动用真实存档、密钥或工作窗口。基线报告提交用户确认后再做阶段 1。
- 未来动作库尚未选定。阶段 1 先验证原生单次、非跑步循环和独立骨架样例。旧观察及 AI 桌面动作权限的迁移方式需在改变旧设置前确认。

## 2026-12-18 ｜ 动作、双屏与托盘优化

- 合入 Liora 交接包的 30 项文件修改和 4 个新增文件。动作更新覆盖放松站姿、背手散步、慢跑腾空、冲刺展臂、翘腿托腮、侧卧呼吸、护裙和头发物理。拎躯干、头、腿、尾巴有各自的反应，新增甩晕和鸭子坐。
- 托盘分为「动作」「角色大小」「互动与性格」「AI 陪伴」「系统设置」。快捷动作遇到临时拒绝时会重试，失败时显示原因。上下排列的双屏修正了接缝和负坐标下的气泡位置。
- 构建 0 警告、0 错误，252 项单测和 14 项 Godot 无界面探针通过。原生托盘、模拟 AI、动作图鉴、重新导出的独立 EXE 自检均通过。当时使用 `dist/Liora-AI.exe` 和同名校验文件。该路径现对应 v0.2.0。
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

**历史分享包 `Liora-Windows-x64-verified.zip` 已不在当前 dist 目录**（98,195,130 字节，约 93.6 MiB）。包内只有 `Liora-fixed.exe` 和 `THIRD_PARTY_NOTICES.txt`，不含个人存档。解压后双击 EXE。首次运行默认开启调皮互动，可右键托盘爪印关闭。

| 2026-12-17 发布文件 | SHA-256 |
|---|---|
| `Liora-Windows-x64-verified.zip`（历史摘要） | `341D414AE65C49B1E34A4141896FC60CDED16DE44BB91ACDBEABE6291AFF696C` |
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
