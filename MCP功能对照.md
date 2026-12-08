# MCP 功能对照

日期：2026-12-01。范围：GCEditor 当前 Runtime 编辑功能与一代原生谱面；不是 Future。

## 制谱与资源

| 编辑能力 | MCP 入口 | 数据实现 |
| --- | --- | --- |
| 新建、打开、osu 导入、音乐与延迟 | `chart_new/open/import_osu`、`editor_control/audio` | `NewChartSetup`、`OsuImport`、`McpDocumentFiles` |
| 标题、BPM、小节偏移、音符默认设置 | `gc_chart_settings`、`gc_tempo_keys` | 现有工程字段及 BPM 表 |
| 音符增删改、批量类型、颜色、隐藏、方向、时长、出现时间、移动与素材 | `gc_add/update/delete_notes`、`chart_query/notes` | 现有音符及原生 99 字节记录；字段说明见 `chart_info` |
| 音符贴图、特效、粒子可用程序号 | `scene_catalog` | `ChartScene` 当前资源库索引 |
| 轨迹节点、时间、速度、BPM 联动 | `gc_replace_rail/rail_speeds/tempo_keys` | 现有节点、速度轨、原生距离时间换算 |
| 圆、椭圆、半圆、螺旋、多边形、星形、曲线参数 | `gc_generate_rail/rail_curve` | `ChartEditing`；导出为原生采样节点 |
| 原生轨迹可视时间、颜色及外观 | `gc_event_keys` 的 visibility、`gc_chart_settings/style` | 原生事件与外观区块 |
| OBJ/TUMO 模型及关联贴图导入 | `scene_assets/import_model` | 与手动导入共享 `StageAssetImport.Model` |
| 图片指定颜色转矢量平面模型 | `scene_assets/import_image` | 共享 `ColorMask/VectorImage`，Unity Runtime 解码 |
| 已有模型目录、模型库复用 | `scene_catalog`、`scene_assets/reuse_model` | 当前资源目录/库及导入资源；复用时嵌入当前工程 |
| 自由摆放、批量旋转缩放颜色、骨骼旋转、原生标志 | `gc_add_models/edit_models` | `StageDocument.Prop` 原生字段 |
| 分组、父子关系、搭建场景、删除物体 | `gc_add/edit/delete_models` | 原生父级表，拒绝循环引用 |
| 复制场景层级及动画 | `scene_assets/duplicate_models` | 重映射复制父级，根节点一次位置偏移 |
| 场景名称新增、重命名、删除与归属 | `scene_assets/scene_names`、`gc_edit_models/scene` | 原生场景名表；删除后修正全部引用 |
| 五类物体动画：位置/旋转/缩放/颜色/可见性 | `gc_model_keys` | 原生五通道，含循环、插值、关键帧增改删 |
| 复制动画、选择通道、偏移时间、替换或合并 | `scene_assets/copy_animation` | 保留原生关键帧标志及数值字节 |
| 模型转网格/轮廓 | `scene_assets/convert_models` | 共享 `Framework`；不修改动画及时间 |
| 导出 OBJ 网格/模型及贴图 | `scene_assets/export_mesh/export_assets` | 共享 `MeshObj` 及原生资源读取 |
| 镜头七种原生模式、投影、机位、目标、滚转、过渡 | `gc_camera_keys` | 原生 59 字节镜头记录 |
| 自由视角录制到镜头 | `editor_control/capture_camera` | 共享 Scene `RecordCamera`；需开启录制 |
| 天空四点/九点、左中右/上中下、渐变、节拍调制 | `gc_sky_colors` | 原生天空表及九点扩展 |
| 屏幕、粒子演出、判定时间表 | `gc_event_keys/timing_keys` | 现有事件/判定表，保留未知含义 |
| 保存工程、校验、游戏谱面导出 | `chart_save/validate/export` | 原版难度/版本命名，主谱面及 `_clip`、`_ext`，默认关联音乐；复用原生序列化 |

## 编辑器控制

| 能力 | 入口 |
| --- | --- |
| 用户制谱与验收规范全文 | `chart_guidelines`，初始化提示及 `chart_info` 引导读取 |
| 当前场景 PNG 预览 | `editor_screenshot`，返回 MCP 图片块，可选另存 PNG；不包含工具栏 |
| 当前版本、选择、播放、录制、模式、视角、比例、撤销状态 | `editor_state` |
| 选择音符/模型、显示选中描边 | `editor_control/select`，共用 `ChartScene.SelectModels` |
| 播放、暂停、进度、撤销、重做、录制 | `editor_control` 对应动作 |
| 物体动画独立预览进度及正常歌曲播放 | `animation_seek/animation_play`，共用 Scene 动画时间逻辑 |
| 游戏/自由/场景视角、五种画面比例 | `view/aspect` |
| 模型聚焦、图层显示、临时隐藏/隔离 | `frame_models/visibility/model_visibility` |
| 全部/游戏默认/前8后2/自定义显示范围 | `display_range` |
| 音量、预览速度、打击音量、音乐关联 | `audio` |

## 约束与验证边界

- 音符移动角度按世界坐标保存：`Movement.yawDeg`（0 朝世界 -Z、90 朝 +X）、`pitchDeg`，不随摄像头转动。`railSide:inner/outer` 按轨迹曲率生成起始偏移侧，`railOffsetDeg` 绕切线偏转，然后按原生移动方式移入轨迹。直线使用世界上轴叉乘切线作为内侧；垂直直线使用世界前轴。这是方向设置动作，后续改轨迹需重新应用。滑动的移动与箭头仍共用原生方向。
- 长按、连打、摇动、滑动长按、双击长按禁止新设移动；新建、类型转换和 MCP 统一处理。原谱已存在的移动字节保持，允许显式关闭。新天空颜色关键帧默认开启原生九点采样，原谱四点数据仍兼容。

- 文档修改带会话及版本保护，拒绝手动拖动/播放时写入。模型资源导入、创建物体一次提交并可撤销；转换模型不修改时间。新增物体动画、镜头和天空关键帧必须开启录制，修改已有帧不需要。
- 模型导入只支持当前 Runtime 已有的 OBJ/TUMO；图片支持 PNG/JPEG。FBX/GLB 没有现有运行时导入器，未虚构支持。
- 模型库是当前加载资源库、指定模型目录和当前工程已导入资源；不扫描整台电脑上的所有谱面。可导入提取后的 TUMO 或切换资源目录复用。
- 不新增游戏谱面定义。全景图/天空频谱旧预览扩展不属于一代原生格式，工具只支持清除，不支持写入；原生天空节拍颜色支持。
- 外部自定义模型随工程保存和导出为伴随资源；游戏的资源安装/打包仍按原游戏要求，不能宣称游戏自动识别编辑工程的附带清单。
- 本次实测为生产工具/HTTP/STDIO 的离线宿主。图片取色与模型生成核心已测；Unity 图片解码、GPU 预览、界面控件与打包程序没有在本轮运行。上述入口已写入源码，不代表旧可执行文件已更新。
