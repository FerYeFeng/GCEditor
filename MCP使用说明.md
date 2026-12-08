# GCEditor MCP

MCP 服务运行在独立程序的 Scene 内，不需要 Unity Editor，也不需要登录 WorkBuddy。

## 连接

1. 启动 GCEditor，打开要编辑的谱面和音乐。
2. 点击顶部「MCP 服务」，选择端口并启动。默认地址为 `http://127.0.0.1:18731/mcp/`。
3. 选择 Codex、Claude Code、Claude Desktop 或 Cursor，点击「复制配置」，将内容加入对应客户端的 MCP 设置。
4. 客户端连接后，先读取 `chart_guidelines`、`editor_state` 和 `chart_info`。随后可用自然语言要求客户端调用工具。

服务只接受本机访问，并使用随机密钥。复制出来的配置包含密钥，不要公开。关闭设置窗口不会停止服务。「停止服务」会记住关闭状态；开启后退出程序，下次会自动启动。

HTTP 可以直接连接。STDIO 使用随程序提供的 `GCEditor_Data/StreamingAssets/Mcp/gceditor-mcp.exe` 转接，同样需要先运行 GCEditor 并开启服务；无需安装 Node.js 或 Python。Claude Desktop 配置自动使用 STDIO。

配置保存于 Unity 的本机应用数据目录 `mcp-settings.json`，与谱面文件分开。

## 操作

读取：`chart_guidelines`、`editor_state`、`chart_info`、`chart_query`、`chart_validate`、`editor_screenshot`。

`editor_screenshot` 直接返回当前场景的 MCP PNG 图片内容，AI 无需操作系统截图。默认长边 1280，跟随预览比例；可传 `width`、`height`（64～2048），只传一个时按比例计算另一个。包含场景和物体选中描边，不含工具栏、系统窗口；不改变进度或视角。可传 PNG 绝对路径 `path` 另存，覆盖需 `overwrite:true`。返回的 `structuredContent` 只有尺寸、路径及编辑器状态，图片在 `content` 的 `image` 块中。

`chart_guidelines` 返回用户提供的《Groove Coaster 谱面制作与验收规范》全文，文件随程序放在 `StreamingAssets/Mcp/chart-guidelines.md`，无需访问原始文档路径。初始化消息及 `chart_info` 都提示 AI 读取。该文件是 Switch/GC4MAX 的制谱参考；当前编辑器的一代格式能力、用户的具体要求及现有谱面设置仍需核对，读取文档不会自动修改任何参数。这里只集成文档读取，没有把文档中的建议值变成强制校验规则。

编辑：所有以 `gc_` 开头的工具，以及批量工具 `chart_apply`。具体字段与原生单位以 `chart_info` 返回的能力说明为准。

文件：`chart_new`（带参数新建）、`chart_import_osu`（mania / taiko）、`chart_open`（一代谱面 / `.gcedit` / `.osu`）、`chart_save`（`.gcedit`）、`chart_export`（`.bytes`、`.dat`、`.dat.gz`）。

`chart_export` 按原版规则输出 `sw_曲目ID_难度_版本`，例如 `sw_song_hard_1.bytes`，同时输出 `sw_song_hard_1_clip.bytes` 和 `sw_song_hard_1_ext.bytes`。新建谱面同样生成配套文件；已有且结构匹配的裁剪表保留，缺失/不匹配时按物体数与 60Hz 帧数生成保守的全可见表，原生可见性动画仍保留。扩展文件通过现有原生判定表与扩展音符序列化生成，没有新增谱面定义。压缩后缀 `.dat.gz` 在全部配套文件中保留。

导出可传 `songId`、`difficulty:easy/normal/hard/mas`（也接受 `master`）、`variant:1/2`；新建默认版本 1，打开原版命名文件时继承原难度及版本。未使用原版格式的文件名会规范化，务必使用返回的实际 `path`、`clipPath`、`extPath`。默认 `includeAudio:true` 将关联音乐复制为 `曲目ID.原音频后缀`；有音乐偏移时由运行时已加载音频烘焙为 WAV，未加载完成时拒绝导出以免错位。无音乐编辑不输出音乐；可传 `includeAudio:false`。导出不修改当前工程或向当前工程插入关键帧。

新建 `chart_new` 的 `settings` 支持 `title`、`bpm`、`lengthSeconds`、`audioOffsetMs`、`noteAppearBeats`、`railSpeed`、`noteSpeed`、`movingNotes`，与界面的谱面初始化复用同一逻辑。`audioPath` 为可选的音乐绝对路径，不指定时默认无音乐编辑。新建和导入后标记未保存；当前有修改时，需先保存，或明确传 `discardUnsaved:true`。失败不会替换当前谱面。

`chart_import_osu` 使用 `.osu` 绝对路径 `path`，自动读取关联音乐、BPM 变化、音符与长按、AudioLeadIn 音频延迟和首个节奏点的小节偏移。可用 `audioPath` 替换音乐；音乐缺失或格式不支持时，需指定可用音乐或 `silentEditing:true`。`chart_open` 选择 `.osu` 时也使用相同导入逻辑。

BPM 使用 `gc_tempo_keys`：`keys:[{timeMs:0,bpm:150},{timeMs:30000,bpm:180}]`，删除用 `deleteTimes`，必须保留零时刻 BPM。`retimeRailBeats:true` 按原拍位重算轨迹节点时间，`false` 只修改 BPM 与小节网格，音符毫秒时间均保持。默认遵循谱面的 `RailFollowsBpm`。

其他参数使用 `gc_chart_settings` 的 `fields`，例如 `Title`、`AudioOffset`、`BeatGridOffset`、`DefaultNoteAppear`、`RailFollowsBpm`、`DefaultNoteColors`；原生轨迹显示参数通过 `style` 的 `visibleBeats`、`pastColor`、`futureColor` 等设置。轨迹速度通过 `gc_rail_speeds`，具体单位及字段以 `chart_info` 为准。

控制：`editor_control` 的 `seek`、`play`、`pause`、`undo`、`redo`、`recording`、`select`、`mode`、`view`、`aspect`、`new`。

模型和场景：`scene_catalog` 查询实际模型目录；`scene_assets` 管理资源和场景。先查询当前版本，再调用：

```json
{
  "action": "import_model",
  "path": "E:/Models/tree.obj",
  "fields": {
    "position": [10, 0, 20],
    "rotation": [0, 45, 0],
    "scale": [2, 2, 2],
    "color": [255, 255, 255, 255]
  },
  "documentId": "editor_state返回的ID",
  "expectedRevision": 0
}
```

其中 `expectedRevision` 必须替换成刚查询的版本。结果返回真实 `model` 资源名及 `addedIndices`。不摆放而仅导入库用 `place:false`。支持 OBJ（及 MTL/贴图）、TUMO（及贴图）；不支持 FBX、GLB 等没有 Runtime 导入器的格式。

后续可使用：

- `gc_add_models`：多次引用已登记资源摆放模型；`model:""` 创建空分组，子物体 `parent` 指向分组索引。
- `gc_edit_models`：批量位置、旋转、缩放、颜色、父级、场景、骨骼旋转 `boneRotation`、线框及原生标志。
- `scene_assets/reuse_model`：`name` 引用模型库，连同贴图嵌入当前工程，可同时指定摆放 `fields`。
- `scene_assets/duplicate_models`：`indices`、`includeChildren:true`、`offset:[x,y,z]`，复制层级和动画，返回新旧索引对应。
- `gc_model_keys`：`indices`、`channel:position/rotation/scale/color/visible`、`keys`；支持 `timeMs`、`value`、`loop`、`blend`，删除用 `deleteTimes`。位移、旋转为相对基础值，缩放为倍率，颜色 RGBA 为 0～255。修改已有帧的循环/插值可不传 `value`。
- `scene_assets/copy_animation`：`sourceIndex`、`indices`、可选 `channels`、`offsetMs`、`replace`；复制到原来不存在的时刻需开启录制。
- `scene_assets/scene_names`：`sceneAction:add/rename/delete`；新增/重命名用 `name`，重命名/删除用 `sceneIndex`。
- `scene_assets/convert_models`：`indices`、`structural:false` 转网格，`structural:true` 转轮廓，`angle` 控制折角，不修改动画时间。
- `scene_assets/import_image`：`path`、`color:[r,g,b,a]`、`tolerance`、`resolution`、`worldWidth`，按颜色提取 PNG/JPEG 为原生平面模型，支持 `place` 和摆放 `fields`。
- `scene_assets/export_mesh` / `export_assets`：`indices`、绝对目录 `path`、可选 `overwrite:true`，导出 OBJ / TUMO 及贴图。

`scene_catalog` 的 `category` 还支持 `note_textures`、`effect_programs`、`particle_programs`，返回当前资源库实际索引。与 `chart_query/resources`（当前谱面引用表）作用不同。

额外编辑器控制通过 `editor_control/action` 使用：

- `visibility`：`layers:{rail:true,stage:true,sky:true,background:true,notes:true,particles:true,avatar:true,gizmos:true,hitEffects:false}`，只改传入项。
- `model_visibility`：`hiddenIndices` 和 `isolatedIndices` 替换临时列表；空数组恢复显示。游戏内隐藏动画使用 `gc_model_keys`。
- `display_range`：`rangeMode:全部显示/游戏默认/前8拍后2拍/自定义`，自定义带 `beforeBeats`（后方）、`afterBeats`（前方）。
- `frame_models`：聚焦当前选择；`capture_camera`：开启录制并在自由视角时写入当前镜头。
- `animation_seek`：物件模式中用 `timeMs` 独立预览动画；`animation_play`：正常播放角色、音乐和演出，`pause` 暂停。
- `audio`：`volume`、`speed`、`hitVolume`；也可用 `audioPath` 更换音乐或 `silentEditing:true` 移除关联，音乐关联修改可撤销。

修改时必须携带最新 `editor_state` 返回的 `documentId` 和 `revision`，分别作为 `documentId`、`expectedRevision`。打开其他谱面后，旧 ID 失效。手动操作或其他客户端修改后，旧版本请求会拒绝应用。

一批包含 1～256 项操作。任意一项失败整批不应用。成功应用后可在 UI 中 Ctrl+Z 撤销。播放、拖动物体或处理文件窗口时拒绝远程写入；可以先调用 `pause`。

新增物体、镜头、天空颜色等演出关键帧前必须开启录制。修改已有关键帧不需要开启录制。保存与导出需要绝对路径；默认不覆盖已有文件，覆盖需显式 `overwrite:true`。禁止向原游戏工程写入。

## 请求示例

让 AI 先查询真实 ID、版本和端点，再执行以下操作，避免猜测对象索引：

- 把第 12～15 小节的音符改成双击，并设置原生移动参数。
- 在 18729ms 和 19890ms 的轨迹端点之间生成三圈螺旋。
- 在两个轨迹节点间生成复合波浪，调整振幅、周期、相位和谐波。
- 将选中物体的颜色关键帧改成红色；录制开启后添加位置动画。
- 为镜头新增原生模式关键帧，设置投影、机位、目标与过渡。
- 让四点天空颜色连续过渡到九点颜色，使用原版天空表。
- 校验后保存编辑工程，并将游戏谱面导出到新的 Charts 文件。
- 新建一份 180 秒、初始 BPM 150、轨迹速度 3、音符提前 6 拍出现的谱面。
- 导入指定 osu 谱面，保留音乐与延迟，再在 30 秒增加 BPM 180 的变速点。
- 导入指定 OBJ 模型，在轨迹两边每隔 20 单位摆一棵树，并按分组组织。
- 开启录制，为这些模型添加位置、旋转、缩放、颜色及隐藏动画，再向后偏移 2 秒复制给另一组。
- 查询模型库，把其中一个模型复用到当前谱面，再将所选物体变成轮廓并导出网格。

## 格式与兼容

仅面向一代谱面。曲线、圆、星形、螺旋等编辑操作最终写为既有轨迹位置/时间记录；没有新增游戏谱面定义。速度轨和曲线控制信息只保存在编辑工程，导出为原版采样节点。

全景图/频谱曾作为旧编辑器预览扩展存在，一代游戏不读取。现已撤下编辑入口与 MCP 编辑工具；旧工程可在天空属性点击「清除旧版预览扩展」，或调用 `gc_clear_preview_extensions`。有启用的旧扩展时导出会明确报错，不再静默丢失效果。

原生资源可以直接引用。自定义 OBJ/图片生成模型仍需要游戏对应资源安装/转换，不应把附带的资源清单理解为游戏会自动读取的格式。

画面比例可在预览工具栏或 MCP 设置中选「不限制、16:9、4:3、3:4、9:16」。轨迹模式底部提供速度、节点、可视时间和 BPM 四行；速度信息不在画面内绘制。修改 BPM 可保持节点拍位重算轨迹时间，音符毫秒时间不变。新增轨迹可视事件默认 8 拍。
