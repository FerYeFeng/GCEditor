# GCEditor Runtime MCP

## 实际项目与接入

运行场景为 `Assets/GCEditor/Player.unity`。`GCEditorScene` 为 Scene 上的运行时控制组件，多个 partial 文件负责音符、轨迹、演出事件、物体动画、音乐和 UI。UI 使用 SceneUI/IMGUI，与现有模态窗口、输入路由、布局和样式一致。

`ChartDocument` 保存当前谱面和 `.gcedit` 快照；原版数据使用大端二进制区块。音符记录 99 字节，轨迹记录 16 字节，镜头记录 59 字节，天空四角色记录 22 字节；九点额外颜色使用已有扩展目录的 21 字节记录。未知原始字节尽量保留。`StageDocument`、`ChartTables`、`NoteTimingDocument` 复用原有表读写。

`ChartToolEditing` 是共享编辑层，不调用外部 AI。它复制当前快照，执行有参数校验的编辑，使用原有序列化器验证后返回工作副本。支持 19 种操作，其中 `clear_preview_extensions` 仅清除旧版不受支持的预览数据。

## 模块

| 文件 | 职责 |
| --- | --- |
| `McpServer.cs` | loopback HttpListener、JSON-RPC、会话、鉴权、请求限流、主线程队列 |
| `McpChartTools.cs` | 工具清单、参数结构、查询、文档版本保护、批量编辑分发 |
| `McpChartTools.Assets.cs` | 模型与效果目录、运行时模型/图片导入、场景层级及动画复制、网格轮廓转换、资源导出 |
| `McpDocumentFiles.cs` | 保存、导出、打开，复用真实谱面序列化和文件保护 |
| `McpConfiguration.cs` | 持久化启用状态、端口、模式、密钥与客户端配置 |
| `GCEditorScene.Mcp.cs` | Scene 生命周期、设置窗口、撤销/播放/选择与刷新适配 |
| `Tools/McpStdioBridge.cs` | 无额外运行库的 .NET Framework STDIO 到本机 HTTP 转接 |

服务使用 Streamable HTTP 的 JSON 响应模式。初始化协商 `2025-11-25`、`2025-06-18`、`2025-03-26`；分配 `Mcp-Session-Id`。支持 POST 请求和 DELETE 会话关闭。不提供服务端主动 SSE 推送，GET 返回 405。

传输线程仅处理字节、会话及排队。`GCEditorScene.Update -> TickMcp -> Drain` 每帧最多执行两个工具。涉及 Unity、谱面提交、UI、音频控制均在 Unity 主线程。排队的请求超时或被取消后不会延迟执行修改；已经执行的请求返回实际结果。

上限：12 个并发 HTTP 请求、24 个待执行工具、64 个会话、8MB 请求、30 秒排队、15 秒读取。会话闲置一小时过期。本机 Bearer 密钥及 Origin 检查在请求解析前执行。

## 工具

共 34 个工具：15 个规范/查询/批量/文件/控制入口，加 19 个 `gc_` 操作。`chart_guidelines` 通过 Scene 提供的文件读取回调返回随包 Markdown 全文，保持无 UnityEditor 依赖；初始化说明与 `chart_info` 引导读取，文档作为参考材料独立返回适用范围。`chart_new` 复用 `NewChartSetup.Create`；`chart_import_osu` 和 `.osu` 的 `chart_open` 复用 `OsuImport.Load`。`McpDocumentFiles.Replace` 在载入前检查未保存保护，先完成参数校验及构建，再由 Scene 替换文档、重置选择/撤销/录制、更新音乐和会话 ID。新建与导入标记未保存；BPM 和参数编辑继续走现有原子操作及撤销机制。

`editor_screenshot` 经生产主线程队列调用 Scene 的 `CaptureMcpPreview`，同步当前场景后使用 `ChartScene.Capture` 渲染临时 RenderTexture。finally 恢复相机目标、视口、投影、位姿、活动纹理与描边参数并释放资源。`McpPreview` 统一尺寸和输出校验。`McpServer.Content` 将内部 PNG 转为 MCP image 块，structuredContent 去除重复 base64；STDIO 转接保留图片块。离线宿主仅用静态 PNG 测协议，不代表已验证 Unity/GPU 截图。

`ChartExport` 为 UI 和 MCP 共用的高层导出入口；低层 `ChartDocument.Export` 保持原语义。高层在工作副本中补齐原生裁剪与扩展数据，预检查覆盖、路径及音乐后导出。裁剪数据采用已观察到的物体数、帧数及逐帧字节布局，缺失时用全可见回退，不宣称还原原工具的裁剪优化。导出元数据仅存编辑工程，不向游戏二进制追加自定义定义。多文件写入使用已有单文件原子写入，磁盘故障仍可能留下部分输出。

编辑操作包括音符增删改、轨迹替换与形状/参数曲线、工程信息、物体增删改、五种物体动画通道、原版镜头、原版天空颜色、事件表、判定表、轨迹速度、BPM，以及旧预览扩展清除。

`chart_info` 返回实际字段、类型、格式和单位。读取工具不会改动当前文档；写入通过 `documentId` / `expectedRevision` 检测过期请求。成功提交复用 `PushUndo`、`SetDirty`、选择清理、音频失效、Scene 失效机制。没有新增 UnityEditor 依赖。

`scene_assets` 复用 `StageAssetImport.Model/ColorMask/VectorImage/Framework/MeshObj`，不另建模型格式。先在工作副本导入全部资源和构建对象，再验证及一次提交；导入失败不改变当前文档。`fields` 通过同一个 `add_models` 逻辑校验。复制模型会重映射内部父级，位置偏移只加到复制层级的根；复制动画保留原始循环、插值和值字节，仅偏移时间。网格/轮廓转换只替换模型引用及线框标志，保留物体、动画和时间。模型、贴图嵌入 `ImportedAssets`，随工程保存、撤销和导出。

模型资源导出在写文件前检查所有资源、名称、输出路径及覆盖选项；运行中磁盘失败可能产生部分输出文件，不属于文档撤销范围。图像解码复用 Unity 的 `Texture2D.LoadImage`，由主线程调度；纹理在 finally 释放。离线 Mono 宿主验证了色彩掩码、原生网格生成和模型导入全链路，不能验证 Unity 的图片解码及 GPU 显示。

接口覆盖对照见 `MCP功能对照.md`。目录返回实际可用资源索引，不要求 AI 猜测贴图或程序号。编辑器临时隐藏、隔离、显示范围和音量通过 `editor_control` 操作；物体原生可见性动画通过 `gc_model_keys/channel:visible` 写入，两者分开。

## 测试

在工程根目录运行：

```powershell
./Tools/Build-McpBridge.ps1
./Tests/Offline/Check-Mcp.ps1
./Tests/Offline/Check-Mcp.ps1 -ChartAi
./Tests/Offline/Check-Mcp.ps1 -OsuImport
npm install --prefix Tests/Offline/.mcp-sdk --ignore-scripts --no-audit --no-fund @modelcontextprotocol/sdk@1.32.2
node ./Tests/Offline/Check-McpSdk.mjs
```

测试宿主使用生产的传输、工具、编辑、文件实现，主线程 drain；使用 Mono 加载 Unity 数学类型，不启动 Unity 窗口。SDK 测试使用官方 TypeScript MCP Client，实际建立 HTTP 和 STDIO 连接，不是模拟协议。退出时关闭客户端和监听进程。

这些测试覆盖传输、数据修改、原子失败、版本冲突、撤销、录制约束、序列化、配置持久化及原生数据兼容；不能代替独立程序 Scene 的鼠标交互与视觉检查。

构建继续使用既有构建脚本，它会检查并携带 STDIO 转接程序和两份说明。构建脚本自身属于 Unity 的原有构建工具；服务与设置 UI 均在 Runtime。
