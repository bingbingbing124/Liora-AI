# Liora 离线动作转换实验台

本目录只用于开发期动作扫描、转换、预览和人工筛选。运行桌宠不会读取这里，也不会加载 Blender、联网服务或待审核动作。

## 目录

- `.motion-lab/inbox/` 放待评估的 `.bvh` 或自包含 `.glb`
- `.motion-lab/maps/` 保存每类来源骨架到 `rig_profile.json` 角色的映射
- `.motion-lab/options/` 保存逐段参数
- `.motion-lab/candidates/` 保存转换结果
- `.motion-lab/reviews/` 保存 `pending`、`repair`、`reject`、`approved`
- `.motion-lab/report.json` 保存扫描报告
- `.motion-lab/approved.json` 只列显式核准的候选

FBX 和带外部 URI 的 glTF 先在开发机转换为自包含 GLB，再放入 inbox。实验台不会替用户执行外部转换程序。

## 扫描和转换

```powershell
dotnet run --project scripts/motion_lab -- demo
dotnet run --project scripts/motion_lab -- scan
```

`demo` 会生成自制的异构 GLB、BVH、缺关节和原始错误样例。坏片段只标记自身失败，其他片段继续生成。

每段的参数文件以片段 ID 命名，例如：

```json
{"region":"full","start":0,"end":null,"speed":1,"amplitude":0.32,"loop":true,"fps":30,"only":null}
```

支持 `upper`、`lower`、`neck`、`full` 部位，裁剪时间、调速、幅度、输出帧率、循环和显式角色白名单。根位移、缩放、非骨骼轨道会写入报告并从候选中剔除。源骨架、映射和目标骨架摘要都会以哈希固定。

## 逐段预览

先拿 `report.json` 中没有 `error` 的片段 ID，运行：

```powershell
godot --path . scenes/MotionPreview.tscn -- --motion-preview=<id>
```

预览窗口支持空格暂停或继续，`R` 重播，`S` 停止。`1` 标为待修，`2` 标为淘汰，`3` 核准。候选必须先在预览中确认，才会进入 `approved.json`，不会自动进入慢跑目录或发行包。

## 许可和回退

每个原件的来源、许可证和 SHA-256 由开发者随素材保存。当前仓库自带的 Quaternius 慢跑参考仍在 `assets/reference_motions/README.md`，本阶段没有把它复制到动作实验台或修改它。删除 `.motion-lab/`、`scripts/motion_lab/`、`src/MotionPreview.cs` 和预览场景即可回退本阶段，原有慢跑、点头和表演播放器不受影响。
