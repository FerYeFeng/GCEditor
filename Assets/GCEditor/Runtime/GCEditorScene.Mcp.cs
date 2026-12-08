using System;
using System.IO;
using System.Linq;
using GCEditor.SceneUI;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace GCEditor
{
    public sealed partial class GCEditorScene
    {
        McpServer mcpServer;
        McpConfiguration mcpConfig;
        McpChartTools mcpTools;
        string mcpDocumentId=Guid.NewGuid().ToString("N"),mcpMessage="",mcpPortText="18731";
        bool mcpPanelOpen;
        Rect mcpPanelRect;
        Vector2 mcpScroll;
        int mcpClient;
        string McpConfigPath=>Path.Combine(Application.persistentDataPath,"mcp-settings.json");
        string McpBridgePath=>Path.Combine(Application.streamingAssetsPath,"Mcp","gceditor-mcp.exe");
        bool McpBusy=>DesktopDialogs.IsActive||DesktopDialogs.HasPending||offerRecovery||
            opening!=null||newChartSetup!=null||audioSettingsOpen||vectorSource||
            playing||animationClock.Playing||UiLayout.NumberDragging||UiLayout.ColorTransaction!=0||
            workflowTransform||gizmoDocument!=null||placedNote!=null||viewportNoteDrag||railViewportDrag||
            railDistanceDrag||railCurveDragging||musicNoteDragging||resizingNote||timelinePlacement||
            scrubbingTimeline||timelineScrollDragging||cameraDragging||
            eventDrag!=null||nativeDragging||layoutDrag!=0||modelMarquee||noteMarquee||musicBox||eventBox;
        void LoadMcp()
        {
            try{mcpConfig=McpConfiguration.Load(McpConfigPath);}
            catch(Exception e){mcpConfig=new McpConfiguration();mcpMessage=e.Message;}
            McpAction(()=>mcpConfig.Save(McpConfigPath));
            mcpPortText=mcpConfig.Port.ToString();
            mcpTools=new McpChartTools{Document=()=>doc,State=McpState,Busy=()=>McpBusy,
                CapturePreview=CaptureMcpPreview,
                Guidelines=()=>File.ReadAllText(Path.Combine(Application.streamingAssetsPath,"Mcp","chart-guidelines.md")),
                Recording=()=>modelAutoKey,Commit=CommitMcpChart,Control=ControlMcp,
                ModelCatalog=()=>{chartScene?.Ensure(doc,libraryRoot,previewRevision);return chartScene?.ModelNames()??new string[0];},
                ModelResource=name=>{chartScene?.Ensure(doc,libraryRoot,previewRevision);
                    return chartScene?.ModelResource(name)??throw new FileNotFoundException("模型预览尚未就绪。");},
                VisualCatalog=category=>{
                    if(chartScene==null)throw new InvalidOperationException("预览资源尚未就绪。");
                    chartScene.Ensure(doc,libraryRoot,previewRevision);
                    return new JArray(category=="note_textures"?chartScene.SkinTextures:
                        category=="effect_programs"?chartScene.EffectPrograms:chartScene.ParticlePrograms);
                }};
            if(mcpConfig.Enabled)McpAction(StartMcp);
        }
        void StartMcp()
        {
            if(!int.TryParse(mcpPortText,out int port)||port<1024||port>65535)
                throw new InvalidDataException("端口范围为 1024～65535。");
            mcpServer?.Dispose();mcpServer=null;mcpConfig.Port=port;
            var next=new McpServer(McpChartTools.Tools(),mcpConfig.Token);
            try{next.Start(port);mcpServer=next;mcpConfig.Enabled=true;mcpConfig.Save(McpConfigPath);mcpMessage="服务已启动。";}
            catch{next.Dispose();mcpServer=null;throw;}
        }
        void StopMcp(bool persist)
        {
            mcpServer?.Dispose();mcpServer=null;
            if(persist){mcpConfig.Enabled=false;mcpConfig.Save(McpConfigPath);}
        }
        void TickMcp()=>mcpServer?.Drain(mcpTools.Execute,2);
        JObject CaptureMcpPreview(JObject args)
        {
            if(chartScene==null||sceneCanvas.width<=0||sceneCanvas.height<=0)
                throw new InvalidOperationException("请先打开谱面并等待预览画面就绪。");
            McpPreview.Size(args,sceneCanvas.width/sceneCanvas.height,out int width,out int height);
            string path=McpPreview.Destination(args);
            SyncChartScene(sceneCanvas);
            if(chartScene.Error!=null)throw new InvalidOperationException(chartScene.Error);
            Texture2D image=null;
            try
            {
                image=chartScene.Capture(width,height);
                return McpPreview.Result(image.EncodeToPNG(),width,height,path,McpState());
            }
            finally{if(image)Destroy(image);}
        }
        JObject McpState()=>new JObject{["documentId"]=mcpDocumentId,["revision"]=previewRevision,
            ["title"]=doc.Title,["dirty"]=dirty,["playing"]=playing,["timeMs"]=cursor,["recording"]=modelAutoKey,
            ["busy"]=McpBusy,["mode"]=ViewportMode,["view"]=nativeView,
            ["aspect"]=new[]{"不限制","16:9","4:3","3:4","9:16"}[viewportAspectMode],
            ["selectedNotes"]=new JArray(selected),["selectedModels"]=new JArray(stageSelected.OrderBy(i=>i)),
            ["railNode"]=railSelection,["canUndo"]=undo.Count>0,["canRedo"]=redo.Count>0,
            ["layers"]=new JObject{["rail"]=visibleRail,["stage"]=visibleStage,["sky"]=visibleSky,
                ["background"]=visibleBackground,["notes"]=visibleNotes,["particles"]=visibleParticles,
                ["avatar"]=visibleAvatar,["gizmos"]=visibleGizmos,["hitEffects"]=visibleHitEffects},
            ["displayRange"]=new JObject{["mode"]=displayRangeNames[displayRangeMode],["beforeBeats"]=displayBefore,["afterBeats"]=displayAfter},
            ["hiddenModels"]=new JArray(hiddenStage.OrderBy(i=>i)),["isolatedModels"]=new JArray(isolatedStage.OrderBy(i=>i)),
            ["audio"]=new JObject{["volume"]=volume,["speed"]=speed,["hitVolume"]=music.HitVolume},
            ["animation"]=new JObject{["timeMs"]=AnimationTime,["preview"]=AnimationPreviewActive,["playing"]=playing||animationClock.Playing},
            ["mcpRunning"]=mcpServer?.Running==true,["connections"]=mcpServer?.Connections??0,
            ["sessions"]=mcpServer?.Sessions??0,
            ["endpoint"]=mcpConfig?.Endpoint??""};
        void CommitMcpChart(ChartDocument working,int count)
        {
            PushUndo();Stop();doc=working;
            hiddenStage.Clear();isolatedStage.Clear();stageTreeDirty=true;
            selected.RemoveWhere(id=>!doc.Notes.Any(n=>n.Id==id));
            stageSelected.Clear();stageSelection=stageKey=-1;selectedEvent=null;eventSelection.Clear();tableSelection=-1;
            SetDirty(true);NormalizeRailSelection();music.Invalidate();
            try{SyncRestoredAudio();}
            catch(Exception e){mcpMessage="谱面修改已应用，音频加载失败："+e.Message;}
            chartScene?.InvalidatePreview();
            status="已应用 MCP 修改 · "+count+" 项，可撤销";
        }
        JToken ControlMcp(string name,JObject args)
        {
            if(name=="chart_save")
            {
                McpDocumentFiles.Save(doc,args);
                SetDirty(false);RememberDocument();status="已保存编辑工程";
            }
            else if(name=="chart_export")
            {
                var result=McpDocumentFiles.Export(doc,args,ExportOffsetAudio);
                status="已导出谱面、扩展、裁剪与关联音乐";
                result["state"]=McpState();return result;
            }
            else if(name=="chart_open"||name=="chart_new"||name=="chart_import_osu"||
                name=="editor_control"&&(string)args["action"]=="new")
            {
                var next=McpDocumentFiles.Replace(name,args,dirty);
                bool created=name=="chart_new"||name=="editor_control";
                bool imported=!string.IsNullOrEmpty(next.ImportSummary);
                RememberDocument();Stop();doc=next;ResetView();SetDirty(created||imported);LoadAudio();RememberDocument();
                status=created?"已通过 MCP 新建谱面":imported?"已通过 MCP 导入 osu! 谱面":"已通过 MCP 打开谱面";
            }
            else
            {
                switch((string)args["action"])
                {
                    case "capture_camera":
                        if(!modelAutoKey)throw new InvalidOperationException("请先开启录制。");
                        if(nativeView!=2||chartScene?.Camera==null)throw new InvalidOperationException("请先切换自由视角并准备预览。");
                        RecordCamera();break;
                    case "animation_seek":
                        if(!editModels)throw new InvalidOperationException("独立动画预览请先切换物件模式。");
                        SeekAnimation(ChartToolEditing.Number(args["timeMs"],"timeMs",0,doc.Length));break;
                    case "animation_play":
                        if(!editModels)throw new InvalidOperationException("动画预览请先切换物件模式。");
                        ToggleAnimationPlayback();break;
                    case "frame_models":
                        if(stageSelected.Count==0)throw new InvalidOperationException("请先选择物体。");
                        FrameStage();break;
                    case "visibility":
                        var layers=args["layers"] as JObject??throw new InvalidDataException("layers 必须为对象。");
                        var names=new[]{"rail","stage","sky","background","notes","particles","avatar","gizmos","hitEffects"};
                        if(layers.Properties().Any(p=>!names.Contains(p.Name)||p.Value.Type!=JTokenType.Boolean))
                            throw new InvalidDataException("图层名称无效或开关不是布尔值。");
                        visibleRail=(bool?)layers["rail"]??visibleRail;visibleStage=(bool?)layers["stage"]??visibleStage;
                        visibleSky=(bool?)layers["sky"]??visibleSky;visibleBackground=(bool?)layers["background"]??visibleBackground;
                        visibleNotes=(bool?)layers["notes"]??visibleNotes;visibleParticles=(bool?)layers["particles"]??visibleParticles;
                        visibleAvatar=(bool?)layers["avatar"]??visibleAvatar;visibleGizmos=(bool?)layers["gizmos"]??visibleGizmos;
                        visibleHitEffects=(bool?)layers["hitEffects"]??visibleHitEffects;chartScene?.InvalidatePreview();break;
                    case "display_range":
                        int range=Array.IndexOf(displayRangeNames,(string)args["rangeMode"]);
                        if(range<0)throw new InvalidDataException("显示范围模式无效。");
                        double before=args["beforeBeats"]==null?displayBefore:ChartToolEditing.Number(args["beforeBeats"],"beforeBeats",0,1024);
                        double after=args["afterBeats"]==null?displayAfter:ChartToolEditing.Number(args["afterBeats"],"afterBeats",0,1024);
                        displayRangeMode=range;displayBefore=before;displayAfter=after;SaveDisplayRangeSettings();break;
                    case "model_visibility":
                        var modelCount=StageDocument.Read(doc).Props.Count;
                        int[] ReadIndices(string field)
                        {
                            if(args[field]==null)return null;
                            var array=args[field] as JArray??throw new InvalidDataException(field+" 必须为数组。");
                            return array.Select(v=>{
                                if(v.Type!=JTokenType.Integer)throw new InvalidDataException(field+" 必须为整数数组。");
                                return (int)ChartToolEditing.Number(v,field,0,modelCount-1);
                            }).ToArray();
                        }
                        var hidden=ReadIndices("hiddenIndices");var isolated=ReadIndices("isolatedIndices");
                        if(hidden!=null){hiddenStage.Clear();hiddenStage.UnionWith(hidden);}
                        if(isolated!=null){isolatedStage.Clear();isolatedStage.UnionWith(isolated);}
                        chartScene?.InvalidatePreview();break;
                    case "audio":
                        float nextVolume=args["volume"]==null?volume:(float)ChartToolEditing.Number(args["volume"],"volume",0,1);
                        float nextSpeed=args["speed"]==null?speed:(float)ChartToolEditing.Number(args["speed"],"speed",.25,2);
                        float nextHit=args["hitVolume"]==null?music.HitVolume:(float)ChartToolEditing.Number(args["hitVolume"],"hitVolume",0,3);
                        var nextAudio=args["audioPath"]!=null||args["silentEditing"]!=null?McpDocumentFiles.WithAudio(doc,args):null;
                        if(nextAudio!=null)CommitMcpChart(nextAudio,1);
                        volume=nextVolume;speed=nextSpeed;music.HitVolume=nextHit;music.Volume(volume);break;
                    case "seek":Stop();Seek(ChartToolEditing.Number(args["timeMs"],"timeMs",0,doc.Length));break;
                    case "play":if(!playing)TogglePlay();break;
                    case "pause":Stop();animationClock.Playing=false;break;
                    case "undo":if(undo.Count==0)throw new InvalidOperationException("没有可撤销的修改。");UndoEdit();break;
                    case "redo":if(redo.Count==0)throw new InvalidOperationException("没有可重做的修改。");RedoEdit();break;
                    case "recording":
                        if(args["enabled"]?.Type!=JTokenType.Boolean)throw new InvalidDataException("enabled 必须为布尔开关。");
                        SetAnimationRecording((bool)args["enabled"]);break;
                    case "mode":
                        int mode=Array.IndexOf(new[]{"音符","轨迹","镜头","物件","天空","特效"},(string)args["value"]);
                        if(mode<0)throw new InvalidDataException("未知编辑模式。");SetViewportMode(mode);break;
                    case "view":
                        int view=Array.IndexOf(new[]{"游戏视角","场景视角","自由视角"},(string)args["value"]);
                        if(view<0)throw new InvalidDataException("未知视角。");SetNativeView(view);break;
                    case "aspect":
                        int aspect=Array.IndexOf(new[]{"不限制","16:9","4:3","3:4","9:16"},(string)args["value"]);
                        if(aspect<0)throw new InvalidDataException("未知画面比例。");SetViewportAspect(aspect);break;
                    case "select":
                        var ids=args["noteIds"]==null?new string[0]:(args["noteIds"] as JArray??
                            throw new InvalidDataException("noteIds 必须为数组。")).Values<string>().ToArray();
                        var indices=args["modelIndices"]==null?new int[0]:(args["modelIndices"] as JArray??
                            throw new InvalidDataException("modelIndices 必须为数组。")).Select(v=>{
                                if(v.Type!=JTokenType.Integer)throw new InvalidDataException("modelIndices 必须为整数。");
                                return (int)ChartToolEditing.Number(v,"modelIndices",0,int.MaxValue);
                            }).ToArray();
                        var stage=StageDocument.Read(doc);
                        if(ids.Any(id=>!doc.Notes.Any(n=>n.Id==id))||indices.Any(i=>i>=stage.Props.Count))
                            throw new InvalidDataException("选择包含不存在的音符或物体。");
                        if(indices.Length>0&&ids.Length==0)SelectStage(indices[indices.Length-1]);
                        selected.Clear();foreach(string id in ids)selected.Add(id);
                        stageSelected.Clear();foreach(int i in indices)stageSelected.Add(i);
                        stageSelection=indices.Length==0?-1:indices[indices.Length-1];showInspector=true;
                        chartScene?.SelectModels(stageSelected);break;
                    default:throw new InvalidDataException("未知编辑器控制操作。");
                }
            }
            return new JObject{["success"]=true,["state"]=McpState()};
        }
        void McpAction(Action action)
        {try{action();}catch(Exception e){mcpMessage=e.Message;}}
        void DrawMcpPanel()
        {
            if(!mcpPanelOpen)return;
            if(Event.current.type==EventType.KeyDown&&Event.current.keyCode==KeyCode.Escape)
            {mcpPanelOpen=false;Event.current.Use();return;}
            UiDraw.DrawRect(position,new Color(0,0,0,.65f));
            float width=Math.Min(680,position.width-24),height=Math.Min(620,position.height-36);
            if(mcpPanelRect.width<=0)mcpPanelRect=new Rect((position.width-width)/2,(position.height-height)/2,width,height);
            mcpPanelRect.width=width;mcpPanelRect.height=height;
            mcpPanelRect=FloatingPanel.Constrain(mcpPanelRect,position.width,position.height);
            mcpPanelRect=GUI.Window(872045,mcpPanelRect,id=>{
                GUILayout.Space(8);mcpScroll=GUILayout.BeginScrollView(mcpScroll);
                bool running=mcpServer?.Running==true;
                GUILayout.Label(running?"运行中 · "+mcpConfig.Endpoint:"服务已停止",UiStyles.boldLabel);
                GUILayout.Label("活动请求："+(mcpServer?.Connections??0),UiStyles.miniLabel);
                GUILayout.Label("已连接客户端："+(mcpServer?.Sessions??0),UiStyles.miniLabel);
                using(new GUILayout.HorizontalScope())
                {
                    if(GUILayout.Button(running?"停止服务":"启动服务",GUILayout.Height(28)))
                        McpAction(()=>{if(running)StopMcp(true);else StartMcp();});
                    if(GUILayout.Button("重新启动",GUILayout.Height(28)))McpAction(StartMcp);
                }
                UiDraw.BeginChangeCheck();
                mcpConfig.Mode=UiLayout.Popup("客户端连接",mcpConfig.Mode,new[]{"Streamable HTTP","STDIO 转接"});
                if(UiDraw.EndChangeCheck())McpAction(()=>mcpConfig.Save(McpConfigPath));
                using(new GUILayout.HorizontalScope())
                {
                    GUILayout.Label("本地端口",GUILayout.Width(86));mcpPortText=GUILayout.TextField(mcpPortText,5);
                    if(GUILayout.Button("应用端口",GUILayout.Width(88)))McpAction(()=>{
                        if(running)StartMcp();
                        else{if(!int.TryParse(mcpPortText,out int port)||port<1024||port>65535)throw new InvalidDataException("无效端口。");
                            mcpConfig.Port=port;mcpConfig.Save(McpConfigPath);}
                    });
                }
                GUILayout.Label(mcpConfig.Enabled?"已记住开启状态，下次启动自动运行":"已记住关闭状态",UiStyles.miniLabel);
                GUILayout.Space(8);
                using(new GUILayout.HorizontalScope())
                {
                    GUILayout.Label("画面比例",GUILayout.Width(86));DrawViewportAspect();
                    GUILayout.FlexibleSpace();
                }
                GUILayout.Space(8);
                mcpClient=UiLayout.Popup("客户端配置",mcpClient,new[]{"Codex","Claude Code","Claude Desktop","Cursor"});
                string config=mcpConfig.ClientConfig(mcpClient,McpBridgePath);
                GUILayout.TextArea(config,GUILayout.MinHeight(150),GUILayout.MaxHeight(240));
                if(GUILayout.Button("复制配置"))GUIUtility.systemCopyBuffer=config;
                if((mcpConfig.Mode==1||mcpClient==2)&&!File.Exists(McpBridgePath))
                    UiLayout.HelpBox("STDIO 转接程序缺失，请检查 StreamingAssets/Mcp/gceditor-mcp.exe。",MessageType.Error);
                GUILayout.Label("谱面版本："+previewRevision+" · "+(dirty?"未保存":"已保存"),UiStyles.miniLabel);
                if(!string.IsNullOrEmpty(mcpMessage))UiLayout.HelpBox(mcpMessage,MessageType.Info);
                if(!string.IsNullOrEmpty(mcpServer?.LastError))UiLayout.HelpBox(mcpServer.LastError,MessageType.Error);
                GUILayout.EndScrollView();
                if(GUILayout.Button("关闭"))mcpPanelOpen=false;
                GUI.DragWindow(new Rect(0,0,width,24));
            },"MCP 服务",GUI.skin.window);
        }
    }
}
