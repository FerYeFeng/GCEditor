using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-100)]
    public sealed partial class GCEditorScene : MonoBehaviour
    {
        internal ChartDocument doc;
        readonly HashSet<string> selected = new HashSet<string>();
        readonly Stack<string> undo = new Stack<string>(), redo = new Stack<string>();
        List<Note> clipboard = new List<Note>();
        AudioPreview music;
        double cursor, viewStart, clockStart, playStart, lastAutosave;
        double loopA, loopB = 8000;
        float zoom = 110, speed = 1, volume = .8f;
        bool playing, looping, follow = true, snap = true, snapToBars, hitSound=true;
        [SerializeField] bool dirty;
        [SerializeField] string sessionDocument;
        [SerializeField] bool showLibrary, showInspector, focusPreview;
        [SerializeField] float timelineHeight = 248, libraryWidth = 240, inspectorWidth = 280;
        [SerializeField] bool floatingInspector;
        Rect inspectorRect;
        int layoutDrag;
        int scenePointerControl;
        int timelinePointerControl;
        int timelineScrollControl;
        bool scrubbingTimeline;
        Action afterGui;
        bool releasePointerOnGUI;
        int subdivision = 1, newType = 1, tab;
        [SerializeField] int noteEditTool=1,railEditTool;
        int tool
        {
            get=>editRail?railEditTool:noteEditTool;
            set {if(editRail)railEditTool=Mathf.Clamp(value,0,2);else noteEditTool=Mathf.Clamp(value,0,2);}
        }
        bool customGrid;
        string customGridText="1/16";
        double customGridStep=.25;
        string status = "就绪", query = "";
        string displayedStatus="就绪",tooltipText="";
        double statusChanged,tooltipChanged;
        Vector2 libraryScroll, inspectorScroll, tableScroll;
        string libraryRoot = @"E:\UnityProject\GrooveCoaster\Assets\StreamingAssets\GrooveCoaster";
        readonly List<LibraryEntry> library = new List<LibraryEntry>();
        string RecoveryPath => Path.GetFullPath(Path.Combine(Application.dataPath,"../UserSettings/GCEditor.recovery.json"));
        string ChartsPath => Path.GetFullPath(Path.Combine(Application.dataPath,"../Charts"));
        internal ChartDocument Document => doc;

        static GCEditorScene instance;
        Camera backdropCamera;
        bool offerRecovery;
        Rect position=>new Rect(0,0,SceneSurface.Width,SceneSurface.Height);
        bool InitializeScene()
        {
            if(instance&&instance!=this){enabled=false;return false;}
            instance=this;
            var modals=GetComponent<GCEditorModals>();if(!modals)modals=gameObject.AddComponent<GCEditorModals>();modals.Owner=this;
            Application.runInBackground=true;
            QualitySettings.vSyncCount=0;Application.targetFrameRate=-1;
            if(!backdropCamera)
            {
                var existing=transform.Find("Workbench background");
                if(existing)backdropCamera=existing.GetComponent<Camera>();
                if(!backdropCamera)
                {
                    var backdrop=new GameObject("Workbench background");
                    backdrop.transform.SetParent(transform,false);
                    backdropCamera=backdrop.AddComponent<Camera>();
                }
            }
            backdropCamera.clearFlags=CameraClearFlags.SolidColor;
            backdropCamera.backgroundColor=new Color(.09f,.1f,.11f);
            backdropCamera.cullingMask=0;backdropCamera.depth=-100;
            return true;
        }
        void OnEnable()
        {
            if(!InitializeScene())return;
            if(backdropCamera)backdropCamera.enabled=true;
            Application.wantsToQuit+=RequestClose;
            music = new AudioPreview(transform);
            if(double.TryParse(AppSettings.GetString("GCEditor.AudioCompensation","0"),
                System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double compensation)&&
                !double.IsNaN(compensation)&&!double.IsInfinity(compensation))music.CompensationMs=Math.Max(-500,Math.Min(500,compensation));
            hitSound=AppSettings.GetBool("GCEditor.HitSound",true);music.HitSound=hitSound;
            if(float.TryParse(AppSettings.GetString("GCEditor.HitGain","2"),
                System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out float savedHitVolume)&&
                !float.IsNaN(savedHitVolume)&&!float.IsInfinity(savedHitVolume))
                music.HitVolume=Mathf.Clamp(savedHitVolume,0,3);
            recent=RecentDocuments.Load(RecentPath);
            Directory.CreateDirectory(ChartsPath);
            if(doc==null)doc=string.IsNullOrEmpty(sessionDocument)?ChartDocument.New():ChartDocument.Restore(sessionDocument);
            SetDirty(dirty);
            libraryRoot = AppSettings.GetString("GCEditor.library",libraryRoot);
            UiMotion.Enabled=AppSettings.GetBool("GCEditor.UiMotion",true);
            if(int.TryParse(AppSettings.GetString("GCEditor.NoteEditTool","1"),out int savedNoteTool))
                noteEditTool=Mathf.Clamp(savedNoteTool,0,2);
            if(int.TryParse(AppSettings.GetString("GCEditor.RailEditTool","0"),out int savedRailTool))
                railEditTool=Mathf.Clamp(savedRailTool,0,2);
            if(int.TryParse(AppSettings.GetString("GCEditor.CameraEditTool","0"),out int savedCameraTool))
                cameraEditTool=Mathf.Clamp(savedCameraTool,0,1);
            LoadFocusSettings();
            LoadMcp();
            if(int.TryParse(AppSettings.GetString("GCEditor.ViewportAspect","0"),out int savedAspect))
                viewportAspectMode=Mathf.Clamp(savedAspect,0,4);
            if(float.TryParse(AppSettings.GetString("GCEditor.AvatarScale","2"),
                System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out float savedAvatarScale)&&
                !float.IsNaN(savedAvatarScale)&&!float.IsInfinity(savedAvatarScale))
                avatarScale=Mathf.Clamp(savedAvatarScale,.5f,4);
            directionSnap=AppSettings.GetBool("GCEditor.DirectionSnap",true);
            autoSeparateSlides=AppSettings.GetBool("GCEditor.AutoSeparateSlides",true);
            if(double.TryParse(AppSettings.GetString("GCEditor.SlidePairSeparation","20"),
                System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double pairAngle)&&
                !double.IsNaN(pairAngle)&&!double.IsInfinity(pairAngle))slidePairAngle=Math.Max(1,Math.Min(90,pairAngle));
            if(double.TryParse(AppSettings.GetString("GCEditor.DefaultNoteAppear","4"),
                System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double appear)&&
                appear>0&&!double.IsNaN(appear)&&!double.IsInfinity(appear))defaultNoteAppear=appear;
            string bundled=Path.Combine(Application.streamingAssetsPath,"GrooveCoaster");
            if(!Directory.Exists(libraryRoot)&&Directory.Exists(bundled))libraryRoot=bundled;
            LoadLibrary();
            LoadAudio();
            lastAutosave = Time.realtimeSinceStartupAsDouble;
            offerRecovery=string.IsNullOrEmpty(sessionDocument)&&File.Exists(RecoveryPath);
            if(!offerRecovery&&string.IsNullOrEmpty(sessionDocument)&&string.IsNullOrEmpty(doc.SourcePath)&&string.IsNullOrEmpty(doc.SavePath))BeginNewChart();
        }
        void OnDisable()
        {
            StopMcp(false);
            Application.wantsToQuit-=RequestClose;
            if(instance!=this)return;
            AppSettings.SetString("GCEditor.NoteEditTool",noteEditTool.ToString());
            AppSettings.SetString("GCEditor.RailEditTool",railEditTool.ToString());
            AppSettings.SetString("GCEditor.CameraEditTool",cameraEditTool.ToString());
            DesktopDialogs.ClearPending();
            Stop();
            FinishNotePlacement(false);
            RememberDocument();
            chartScene?.Dispose(); chartScene=null;
            foreach(var texture in noteTextures.Values) if(texture) DestroyImmediate(texture);
            noteTextures.Clear();
            ReleaseArrowIcons();
            ReleaseVectorImage();
            SceneUI.PopupLayer.Release();UiMotion.Release();
            if(doc!=null)sessionDocument=doc.Snapshot();
            if (dirty) SaveRecovery();
            music?.Dispose();
            ReleaseWaveform();
            OverlayDraw.Release();
            if(backdropCamera)backdropCamera.enabled=false;
        }
        void OnDestroy()
        {
            if(instance==this)instance=null;
        }
        void OnApplicationFocus(bool focused)
        {
            if(focused)return;
            FinishNotePlacement(false);
            CommitModelGizmo();
            if(viewportNoteDrag)
            {
                viewportNoteDrag=false;
                if(chartScene!=null)chartScene.LockView=false;
                if(viewportNoteChanged)
                {
                    foreach(var note in doc.Notes.Where(n=>selected.Contains(n.Id)))
                        doc.Length=Math.Max(doc.Length,doc.NoteEnd(note)+1000);
                    SetDirty(true);
                }
                viewportNoteChanged=false;
            }
            if(cameraDragging)SetDirty(true);
            cameraDragging=cameraDragChanged=false;cameraDragKey=null;
            nativeDragging=false;navigationButton=-1;navigationKeys.Clear();navigationContextCandidate=false;
            layoutDrag=0;eventDrag=null;eventDragDocument=null;eventBox=false;modelMarquee=false;scrubbingTimeline=false;
            timelineScrollDragging=false;
            musicNoteDragging=resizingNote=timelinePlacement=musicBlankClick=musicBox=false;
            UiLayout.ReleaseNumberDrag();releasePointerOnGUI=true;
        }
        void Update()
        {
            if(doc==null||music==null)return;
            TickMcp();
            if(DesktopDialogs.IsActive)return;
            // Native modal windows pump Windows messages; keep them outside the IMGUI call stack.
            if(DesktopDialogs.HasPending){Run(DesktopDialogs.ProcessPending);return;}
            if(offerRecovery){offerRecovery=false;DesktopDialogs.Defer(OfferRecovery);return;}
            TickViewportDolly();TickTimelineWheel();TickSceneNavigation();Tick();
        }
        void LateUpdate()
        {
            if(chartScene==null||doc==null||sceneCanvas.width<=0||sceneCanvas.height<=0)return;
            SyncChartScene(sceneCanvas);
        }
        void OfferRecovery()
        {
            if (this == null || !File.Exists(RecoveryPath)) return;
            if (DesktopDialogs.DisplayDialog("恢复工作","发现自动恢复副本，是否恢复上次未保存的谱面？","恢复","忽略"))
                Run(() => { var recovered = ChartDocument.Restore(File.ReadAllText(RecoveryPath)); Stop(); doc=recovered; ResetView(); SetDirty(true); LoadAudio();  });
        }
        void Tick()
        {
            animationClock.Playing=false;
            if(music!=null)music.SpectrumEnabled=doc?.Sky?.Frames.Any(f=>f.Spectrum)==true;
            music?.Tick();
            if (playing)
            {
                double before = cursor;
                cursor = playStart + (Time.realtimeSinceStartupAsDouble-clockStart)*1000*speed;
                if(music.Playing)
                {
                    cursor=music.Milliseconds+doc.AudioOffset;
                    playStart=cursor;clockStart=Time.realtimeSinceStartupAsDouble;
                }
                if(music.Clip!=null&&!music.Loading&&cursor>=doc.AudioOffset&&cursor-doc.AudioOffset<music.Clip.length*1000&&!music.Playing)
                    music.Play(cursor-doc.AudioOffset,speed,volume);
                music.TickHits(cursor-doc.AudioOffset);
                if(auditioning&&cursor>=auditionEnd){Stop();status="试听完成，已返回原位置";}
                else if (looping && cursor >= loopB) Seek(loopA);
                else if (cursor >= doc.Length) { cursor = doc.Length; Stop(); }
                if(follow)viewStart=MusicTimelineGeometry.FollowStart(cursor,timelineWidth,zoom);
                
            }
            if (dirty && Time.realtimeSinceStartupAsDouble-lastAutosave > 30) SaveRecovery();
        }
        void OnGUI()
        {
            if(doc==null||music==null||DesktopDialogs.IsActive)return;
            if(HasModal&&Event.current.type!=EventType.Layout&&Event.current.type!=EventType.Repaint)return;
            SceneSurface.BeginGUI();UiLayout.FieldScope=0;
            if(!HasModal)UiLayout.BeginFields();
            if(releasePointerOnGUI){GUIUtility.hotControl=0;releasePointerOnGUI=false;}
            UiLayout.BeginFrame();
            scenePointerControl=GUIUtility.GetControlID("GCEditor.ScenePointer".GetHashCode(),FocusType.Passive);
            timelinePointerControl=GUIUtility.GetControlID("GCEditor.TimelinePointer".GetHashCode(),FocusType.Passive);
            timelineScrollControl=GUIUtility.GetControlID("GCEditor.TimelineScroll".GetHashCode(),FocusType.Passive);
            if(workflowTransform&&(Event.current.isMouse||Event.current.type==EventType.ScrollWheel))
                HandleWorkflowTransform(sceneCanvas);
            ContinueLayoutDrag();
            var inputType=Event.current.type;
            bool modalInput=SceneUI.PopupLayer.Active&&inputType!=EventType.Repaint&&inputType!=EventType.Layout;
            bool inputEnabled=GUI.enabled;
            if(modalInput){Event.current.type=EventType.Ignore;GUI.enabled=false;}
            if (doc == null) return;
            var openingEvent=Event.current.type;
            bool openingEnabled=GUI.enabled;
            bool blockOpening=HasModal&&openingEvent!=EventType.Layout&&openingEvent!=EventType.Repaint;
            if(blockOpening){Event.current.type=EventType.Ignore;GUI.enabled=false;}
            bool drawFloating=showInspector&&!focusPreview&&floatingInspector;
            if(drawFloating)
            {
                PrepareFloatingInspector();
                FloatingPanel.Drag(ref inspectorRect,"GCEditor.InspectorWindow",116);
            }
            var panelEvent=Event.current.type;
            bool panelEnabled=GUI.enabled;
            bool blockPanel=drawFloating&&inspectorRect.Contains(Event.current.mousePosition)&&
                (Event.current.isMouse||panelEvent==EventType.ScrollWheel);
            if(blockPanel){Event.current.type=EventType.Ignore;GUI.enabled=false;}
            ShortcutHelpInput();
            if(Event.current.type==EventType.MouseDown&&Event.current.mousePosition.y>=64&&!grid.Contains(Event.current.mousePosition))eventFocus=false;
            Shortcuts();
            GUILayout.BeginArea(new Rect(0,0,position.width,32));
            DrawMenu();
            GUILayout.EndArea();
            GUILayout.BeginArea(new Rect(0,32,position.width,32));
            DrawTransport();
            GUILayout.EndArea();
            Rect workspace = new Rect(0,64,position.width,position.height-88);
            libraryWidth=Mathf.Clamp(libraryWidth,210,Mathf.Min(340,position.width*.27f));
            inspectorWidth=Mathf.Clamp(inspectorWidth,250,Mathf.Min(390,position.width*.29f));
            timelineHeight = Mathf.Clamp(timelineHeight,248,Mathf.Max(248,workspace.height-210));
            bool drawEvents=showEventTimeline;
            float bottomHeight=drawEvents?timelineHeight:104;
            if(drawEvents&&fitEventLanes)
                bottomHeight=Math.Min(Math.Max(bottomHeight,MinimumEventTimelineHeight),Math.Max(248,workspace.height-210));
            float previewHeight = focusPreview ? workspace.height : workspace.height-bottomHeight-6;
            float left = (editModels?showHierarchy:showLibrary) && !focusPreview ? libraryWidth+6 : 0;
            float side = showInspector && !focusPreview && !floatingInspector ? inspectorWidth+6 : 0;
            Rect content = new Rect(left,workspace.y,workspace.width-left-side,previewHeight);
            if(left>0)
            {
                Rect lib = new Rect(0,workspace.y,libraryWidth,previewHeight);
                UiDraw.DrawRect(lib,UiStyles.Panel);
                GUILayout.BeginArea(lib);if(editModels)DrawModelHierarchy(lib.height);else DrawLibrary();GUILayout.EndArea();
                LayoutDivider(new Rect(lib.xMax,lib.y,6,lib.height),2,false);
            }
            if(side>0)
            {
                Rect properties = new Rect(workspace.xMax-inspectorWidth,workspace.y,inspectorWidth,previewHeight);
                UiDraw.DrawRect(properties,UiStyles.Panel);
                GUILayout.BeginArea(properties); DrawInspector(); GUILayout.EndArea();
                LayoutDivider(new Rect(properties.x-6,properties.y,6,properties.height),3,false);
            }
            DrawPreview(content);
            if(!focusPreview)
            {
                if(drawEvents)LayoutDivider(new Rect(0,content.yMax,workspace.width,6),1,true);
                if(drawEvents){timelineMode=1;DrawTimeline(new Rect(0,content.yMax+6,workspace.width,bottomHeight));}
                else DrawMusicStrip(new Rect(0,content.yMax+6,workspace.width,bottomHeight));
            }
            var bottom = new Rect(0,position.height-24,position.width,24);
            UiDraw.DrawRect(bottom,new Color(.1f,.11f,.12f));
            float summaryWidth=Math.Min(300,position.width*.44f);
            GUI.Label(new Rect(10,bottom.y+3,Math.Max(0,position.width-summaryWidth-26),20),new GUIContent(status,status),UiStyles.statusLabel);
            UiDraw.DrawRect(new Rect(position.width-summaryWidth-6,bottom.y+8,6,6),
                dirty?new Color(1,.71f,.28f):new Color(.28f,.78f,.62f));
            GUI.Label(new Rect(position.width-summaryWidth+6,bottom.y+3,summaryWidth-12,20),
                $"{(dirty?"未保存":"已保存")}   {doc.Notes.Count} 音符 · {selected.Count} 已选",UiStyles.statusLabel);
            if(blockPanel){Event.current.type=panelEvent;GUI.enabled=panelEnabled;}
            if(drawFloating)DrawFloatingInspector();
            DrawOperationFeedback();
            if(blockOpening){Event.current.type=openingEvent;GUI.enabled=openingEnabled;}

            if(modalInput){Event.current.type=inputType;GUI.enabled=inputEnabled;}
            if(!HasModal)SceneUI.PopupLayer.Draw();
            DrawShortcutHelp();
            if(!HasModal)UiLayout.EndFields();
            var deferred=afterGui;afterGui=null;
            if(deferred!=null)Run(deferred);
            if(Event.current.type==EventType.Repaint)
            {
                double now=Time.realtimeSinceStartupAsDouble;
                if(tooltipText!=GUI.tooltip){tooltipText=GUI.tooltip;tooltipChanged=now;}
                if(!string.IsNullOrEmpty(tooltipText)&&now-tooltipChanged>.45&&GUIUtility.hotControl==0&&!SceneUI.PopupLayer.Active)
                {
                    float width=Math.Min(position.width-20,Math.Max(90,GUI.skin.label.CalcSize(new GUIContent(tooltipText)).x+16));
                    Vector2 mouse=Event.current.mousePosition;
                    GUI.Box(new Rect(Mathf.Clamp(mouse.x+14,8,position.width-width-8),
                        Mathf.Clamp(mouse.y+24,8,position.height-30),width,26),tooltipText);
                }
            }
        }
        void DrawOperationFeedback()
        {
            if(Event.current.type!=EventType.Repaint)return;
            double now=Time.realtimeSinceStartupAsDouble;
            if(displayedStatus!=status){displayedStatus=status;statusChanged=now;}
            double elapsed=now-statusChanged;
            if(statusChanged<=0||elapsed>2.8||SceneUI.PopupLayer.Active||opening!=null||sceneCanvas.width<240)return;
            float opacity=UiMotion.Enabled?UiMotion.Progress(elapsed,.14)*(1-UiMotion.Progress(elapsed-2.35,.45)):1;
            float width=Math.Min(420,sceneCanvas.width-24);
            var content=new GUIContent(displayedStatus);
            float height=Mathf.Clamp(UiStyles.toastLabel.CalcHeight(content,width),34,96);
            var area=new Rect(sceneCanvas.xMax-width-12,sceneCanvas.yMax-height-12,width,height);
            Color previous=GUI.color;GUI.color=previous*new Color(1,1,1,opacity);
            UiDraw.DrawRect(area,new Color(.1f,.12f,.13f,FloatingPanel.Opacity*opacity));
            UiDraw.DrawRect(new Rect(area.x,area.y,3,area.height),new Color(.27f,.82f,.74f,opacity));
            GUI.Label(area,content,UiStyles.toastLabel);GUI.color=previous;
        }
        void LayoutDivider(Rect rect,int id,bool horizontal)
        {
            int control=GUIUtility.GetControlID(("GCEditor.Divider"+id).GetHashCode(),FocusType.Passive);
            UiDraw.DrawRect(rect,new Color(.10f,.105f,.115f));
            UiDraw.DrawRect(horizontal?new Rect(rect.x,rect.center.y,rect.width,1):
                new Rect(rect.center.x,rect.y,1,rect.height),UiStyles.Divider);
            UiInput.AddCursorRect(rect,horizontal?MouseCursor.ResizeVertical:MouseCursor.ResizeHorizontal);
            var e=Event.current;
            if(e.type==EventType.MouseDown&&e.button==0&&GUIUtility.hotControl==0&&rect.Contains(e.mousePosition))
            { layoutDrag=id; GUIUtility.hotControl=control; e.Use(); }
        }
        void ContinueLayoutDrag()
        {
            var e=Event.current;
            if(layoutDrag==0)return;
            if(e.type==EventType.MouseDrag)
            {
                if(layoutDrag==1)timelineHeight=Mathf.Clamp(position.height-24-e.mousePosition.y,248,Mathf.Max(248,position.height-290));
                if(layoutDrag==2)libraryWidth=Mathf.Clamp(e.mousePosition.x,210,Mathf.Max(210,Mathf.Min(340,position.width-(showInspector?inspectorWidth+6:0)-420)));
                if(layoutDrag==3)inspectorWidth=Mathf.Clamp(position.width-e.mousePosition.x,250,Mathf.Max(250,Mathf.Min(390,position.width-((editModels?showHierarchy:showLibrary)?libraryWidth+6:0)-420)));
                e.Use(); 
            }
            if(e.type==EventType.MouseUp)
            { layoutDrag=0; GUIUtility.hotControl=0; e.Use(); }
        }
        bool Icon(string name,string tip,float width=30)
        {
            var icon = name=="Redo"?new GUIContent("↷"):UiInput.IconContent(name);
            return GUILayout.Button(icon.image!=null?new GUIContent(icon.image,tip):new GUIContent(icon.text,tip),UiStyles.toolbarButton,GUILayout.Width(width),GUILayout.Height(24));
        }
        static GUIContent ToolIcon(string name,string tip)
        {
            var icon=UiInput.IconContent(name);
            return icon.image?new GUIContent(icon.image,tip):new GUIContent(icon.text,tip);
        }
        internal static void ReleaseChartScenes()
        {
            foreach(var window in Resources.FindObjectsOfTypeAll<GCEditorScene>())
            {window.chartScene?.Dispose();window.chartScene=null;}
        }
        void DrawMenu()
        {
            using (new GUILayout.HorizontalScope(UiStyles.toolbar,GUILayout.Height(30)))
            {
                GUILayout.Label("GCEditor",UiStyles.boldLabel,GUILayout.Width(78));
                if(GUILayout.Button(new GUIContent("快捷键","F1 固定显示；按住 Ctrl 或 Alt 临时查看"),UiStyles.toolbarButton,GUILayout.Width(58)))
                    shortcutHelpPinned=!shortcutHelpPinned;
                if (GUILayout.Button("文件",UiStyles.toolbarDropDown,GUILayout.Width(52)))
                {
                    var m=new UiMenu();
                    m.AddItem(new GUIContent("新建谱面  Ctrl+N"),false,New);
                    m.AddSeparator("");
                    m.AddItem(new GUIContent("打开谱面…  Ctrl+O"),false,OpenDialog);
                    m.AddItem(new GUIContent("打开编辑工程…"),false,OpenWorkspace);
                    m.AddItem(new GUIContent("导入 osu!mania / taiko…"),false,ImportOsu);
                    m.AddItem(new GUIContent("保存编辑工程  Ctrl+S"),false,()=>Save(false));
                    m.AddItem(new GUIContent("编辑工程另存为…  Ctrl+Shift+S"),false,()=>Save(true));
                    m.AddItem(new GUIContent("导出游戏谱面…  Ctrl+E"),false,Export);
                    m.AddItem(new GUIContent("导入模型…  Ctrl+I"),false,()=>{SetViewportMode(3);ImportStageAsset(false);});
                    m.AddItem(new GUIContent("图片转物体…  Ctrl+Shift+I"),false,()=>{SetViewportMode(3);ImportStageAsset(true);});
                    m.AddSeparator("");
                    m.AddItem(new GUIContent("使用说明"),false,()=>{
                        string folder=Path.GetFullPath(Path.Combine(Application.dataPath,".."));
                        string guide=Path.Combine(folder,"使用说明.md");
                        DesktopDialogs.OpenWithDefaultApp(File.Exists(guide)?guide:Path.Combine(folder,"README.md"));
                    });
                    m.ShowAsContext();
                }
                if(GUILayout.Button("编辑",UiStyles.toolbarDropDown,GUILayout.Width(52)))EditMenu();
                if(GUILayout.Button("MCP 服务",UiStyles.toolbarButton,GUILayout.Width(86))){mcpPanelOpen=true;GUI.FocusControl(null);}
                if(GUILayout.Button(new GUIContent("谱面信息","查看和修改当前谱面的音乐、BPM、默认音符与轨迹速度"),UiStyles.toolbarButton,GUILayout.Width(72)))BeginChartInformation();
                if(GUILayout.Button(new GUIContent("打开谱面","选择谱面和音乐 (Ctrl+O)"),UiStyles.toolbarButton,GUILayout.Width(82)))OpenDialog();
                if(GUILayout.Button(new GUIContent("导入 osu!","导入 mania / taiko，自动关联音乐与前置延迟"),UiStyles.toolbarButton,GUILayout.Width(78)))ImportOsu();
                if(GUILayout.Button("最近",UiStyles.toolbarDropDown,GUILayout.Width(44)))OpenRecentMenu();
                if (Icon("SaveAs","保存编辑工程 (Ctrl+S)")) Save(false);
                using (new UiDraw.DisabledScope(undo.Count==0)) if (Icon("UndoHistory","撤销 (Ctrl+Z)")) UndoEdit();
                using (new UiDraw.DisabledScope(redo.Count==0)) if (Icon("Redo","重做 (Ctrl+Y)")) RedoEdit();
                GUILayout.Space(8);
                GUILayout.Label(new GUIContent(doc.Title,doc.Title),UiStyles.boldLabel,GUILayout.MinWidth(0),GUILayout.MaxWidth(240));
                GUILayout.FlexibleSpace();
                bool leftVisible=editModels?showHierarchy:showLibrary;
                bool libraryVisible=GUILayout.Toggle(leftVisible&&!focusPreview,new GUIContent(editModels?"层级":"曲库","展开或收起左侧面板"),UiStyles.toolbarButton,GUILayout.Width(44));
                if(libraryVisible!=(leftVisible&&!focusPreview)) {if(editModels)showHierarchy=libraryVisible;else showLibrary=libraryVisible;focusPreview=false;}
                bool inspectorVisible=GUILayout.Toggle(showInspector&&!focusPreview,new GUIContent("属性","展开或收起音符、轨迹及表现属性"),UiStyles.toolbarButton,GUILayout.Width(44));
                if(inspectorVisible!=(showInspector&&!focusPreview)) { showInspector=inspectorVisible; focusPreview=false; }
                focusPreview=GUILayout.Toggle(focusPreview,new GUIContent("专注画面","仅显示画面 (F11)"),UiStyles.toolbarButton,GUILayout.Width(68));
                if (GUILayout.Button("检查",UiStyles.toolbarButton,GUILayout.Width(48)))
                {
                    var errors=doc.Validate();
                    DesktopDialogs.Defer(()=>DesktopDialogs.DisplayDialog("谱面检查",errors.Count==0?"未发现问题。":string.Join("\n",errors.Take(30)),"确定"));
                }
                if (GUILayout.Button("导出",UiStyles.toolbarButton,GUILayout.Width(48))) Export();
            }
        }
        void DrawTransport()
        {
            using (new GUILayout.HorizontalScope(UiStyles.toolbar,GUILayout.Height(30)))
            {
                if (Icon("Animation.FirstKey","回到开头 (Home)")) Seek(0);
                if (Icon(playing?"PauseButton":"PlayButton",playing?"暂停 (Space)":"播放 (Space)")) TogglePlay();
                if (Icon("PreMatQuad","停止并回到循环起点")) { Stop(); Seek(looping?loopA:0); }
                GUILayout.Label(FormatTime(cursor),UiStyles.boldLabel,GUILayout.Width(100));
                var currentTempo=doc.Tempos.LastOrDefault(t=>t.Time<=cursor)??doc.Tempos[0];
                if(GUILayout.Button(new GUIContent("BPM "+currentTempo.Bpm.ToString("0.##"),"设置初始 BPM 与变速点"),UiStyles.toolbarButton,GUILayout.Width(86)))
                {audioSettingsOpen=true;audioSettingsTab=1;audioSettingsRect=default;}
                GUILayout.Label("速度",GUILayout.Width(28));
                float rate=UiLayout.Popup(Array.IndexOf(new[]{.25f,.5f,.75f,1f,1.25f,1.5f},speed),
                    new[]{"0.25x","0.5x","0.75x","1x","1.25x","1.5x"},GUILayout.Width(62));
                float newSpeed=new[]{.25f,.5f,.75f,1f,1.25f,1.5f}[(int)rate];
                if (newSpeed!=speed) { speed=newSpeed; if(playing) Seek(cursor,true); }
                follow=true;
                bool sound=GUILayout.Toggle(hitSound,new GUIContent("打击音","播放音符提示音"),UiStyles.toolbarButton,GUILayout.Width(54));
                if(sound!=hitSound)
                {
                    hitSound=sound;music.HitSound=sound;
                    AppSettings.SetBool("GCEditor.HitSound",sound);
                    if(sound)music.PreviewHit();
                }
                if(Icon("AudioSettings","打击音量与试听"))HitSoundMenu();
                bool loop=GUILayout.Toggle(looping,new GUIContent("循环","循环 A 到 B"),UiStyles.toolbarButton,GUILayout.Width(42));
                if(loop!=looping){if(auditioning)Stop();looping=loop;}
                if (GUILayout.Button(new GUIContent("A","设置循环起点"),UiStyles.toolbarButton,GUILayout.Width(23))) loopA=cursor;
                if (GUILayout.Button(new GUIContent("B","设置循环终点"),UiStyles.toolbarButton,GUILayout.Width(23))) loopB=Math.Max(loopA+100,cursor);
                GUILayout.FlexibleSpace();
                if(GUILayout.Button(new GUIContent("延迟/偏移","音乐对齐与设备延迟补偿"),UiStyles.toolbarButton,GUILayout.Width(76)))
                {audioSettingsOpen=true;audioSettingsTab=0;audioSettingsRect=default;}
                GUILayout.Label("音乐",GUILayout.Width(28));
                volume=GUILayout.HorizontalSlider(volume,0,1,GUILayout.Width(64)); music.Volume(volume);
                var meter=GUILayoutUtility.GetRect(28,14,GUILayout.Width(28),GUILayout.Height(14));
                UiDraw.DrawRect(meter,new Color(.07f,.08f,.09f));
                UiDraw.DrawRect(new Rect(meter.x,meter.y,meter.width*Mathf.Clamp01(music.Level*3),meter.height),new Color(.25f,.85f,.55f));
                if (GUILayout.Button("音乐…",UiStyles.toolbarButton,GUILayout.Width(58))) ChooseAudio();
                if(music.Loading)GUILayout.Label("读取音乐",GUILayout.Width(65));
                else if(!string.IsNullOrEmpty(music.Error))
                    GUILayout.Label(new GUIContent("音乐错误",music.Error),GUILayout.Width(65));
                else if(music.Clip==null)GUILayout.Label("无音乐",GUILayout.Width(50));
            }
        }
        void HitSoundMenu()
        {
            var menu=new UiMenu();
            menu.AddItem(new GUIContent("试听打击音"),false,()=>music.PreviewHit());
            menu.AddSeparator("");
            foreach(float gain in new[]{.25f,.5f,1f,1.5f,2f,2.5f,3f})
            {
                float value=gain;
                menu.AddItem(new GUIContent("打击音量："+Mathf.RoundToInt(value*100)+"%"),
                    Mathf.Approximately(music.HitVolume,value),()=>{
                        music.HitVolume=value;
                        AppSettings.SetString("GCEditor.HitGain",value.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        music.PreviewHit();
                    });
            }
            menu.ShowAsContext();
        }
        void DrawLibrary()
        {
            GUILayout.Space(8); GUILayout.Label("曲库",UiStyles.boldLabel);
            using(new GUILayout.HorizontalScope())
            {
                query=UiLayout.TextField(query,UiStyles.toolbarSearchField);
                if(GUILayout.Button(new GUIContent("…","选择曲库目录"),GUILayout.Width(25)))
                {
                    DesktopDialogs.Defer(()=>{
                        string p=DesktopDialogs.OpenFolderPanel("只读曲库",libraryRoot,"");
                        if(p!="") { libraryRoot=p; AppSettings.SetString("GCEditor.library",p); LoadLibrary(); }
                    });
                }
            }
            libraryScroll=GUILayout.BeginScrollView(libraryScroll);
            foreach(var entry in library.Where(x=>string.IsNullOrEmpty(query)||x.Title.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0))
            {
                using(new GUILayout.HorizontalScope())
                {
                    GUILayout.Label(new GUIContent(entry.Title,entry.Title),GUILayout.MaxWidth(libraryWidth-78));
                    if(GUILayout.Button("打开",GUILayout.Width(42)))
                    {
                        var menu=new UiMenu();
                        foreach(var c in entry.Charts)
                        {
                            var chart=c;
                            menu.AddItem(new GUIContent(chart.Label),false,()=>OpenChart(Path.Combine(libraryRoot,chart.File),Path.Combine(libraryRoot,entry.Audio),entry.Title));
                        }
                        menu.ShowAsContext();
                    }
                }
            }
            GUILayout.EndScrollView();
            GUILayout.Label(library.Count+" 首歌曲",UiStyles.miniLabel);
        }
        void LoadLibrary()
        {
            library.Clear();
            if(!Directory.Exists(libraryRoot)) return;
            foreach(var path in Directory.GetFiles(libraryRoot,"catalog*.json"))
            {
                if(Path.GetFileName(path).IndexOf("future",StringComparison.OrdinalIgnoreCase)>=0)continue;
                try
                {
                    var root=JObject.Parse(File.ReadAllText(path));
                    foreach(JObject song in (JArray)root["songs"]??new JArray())
                    {
                        var e=new LibraryEntry{ Title=(string)song["title"]??(string)song["id"],Audio=(string)song["audio"]??"" };
                        foreach(JObject c in (JArray)song["charts"]??new JArray())
                        {
                            string file=(string)c["file"];
                            if(file==null || !(file.EndsWith(".bytes",StringComparison.OrdinalIgnoreCase)||file.EndsWith(".dat",StringComparison.OrdinalIgnoreCase)||file.EndsWith(".dat.gz",StringComparison.OrdinalIgnoreCase)))continue;
                            e.Charts.Add(new LibraryChart{ File=file,Label=((string)c["difficulty"]??"谱面")+" / "+((string)c["variant"]??"1") });
                        }
                        if(e.Charts.Count>0) library.Add(e);
                    }
                }
                catch(Exception e) { status="曲库读取失败："+e.Message; }
            }
        }
        void New()
        {
            if(!DesktopDialogs.IsActive){DesktopDialogs.Defer(New);return;}
            BeginNewChart();
        }
        bool ConfirmReplace()
        {
            if(!dirty) return true;
            int choice=DesktopDialogs.DisplayDialogComplex("未保存的修改","保存当前编辑工程后再继续？","保存","取消","放弃");
            if(choice==1) return false;
            if(choice==0) { Save(false); return !dirty; }
            return true;
        }
        void OpenDialog()
        {
            BeginOpen();
        }
        internal void OpenChart(string path,string music="",string title="")
        {
            BeginOpen(path,music,title);
        }
        void ResetView()
        {
            mcpDocumentId=Guid.NewGuid().ToString("N");
            timelineScrollDragging=animationManualPan=modelAutoKey=false;cameraPropertyGroup=-1;
            dollyActive=false;dollyView=-1;
            if(chartScene!=null)chartScene.GameDistanceScale=1;
            ClearFocusIsolation();
            hiddenStage.Clear();isolatedStage.Clear();navigationContextCandidate=false;
            nativeDragging=false;navigationKeys.Clear();navigationButton=-1;
            stageSelection=-1;stageReveal=-1;stageSelected.Clear();stageClipboard.Clear();collapsedStage.Clear();stageKey=-1;gizmoDocument=null;placedNote=null;modelMarquee=false;
            cameraDragging=false;cameraDragKey=null;
            editEffects=editRail=editModels=editCamera=editSky=false;nativeView=0;showEventTimeline=false;
            railViewportDrag=railViewportChanged=viewportNoteDrag=viewportNoteChanged=false;
            railDistanceDrag=false;railDistanceBasis=null;railSphereAxis=-1;
            musicNoteDragging=resizingNote=false;
            railSelection=-1;skyColorSelection=skyFrameSelection=-1;
            railRangeAnchor=null;noteMarquee=false;
            railSegmentSelected=railCurveTool=railCurveDragging=railCurveChanged=false;railMoveStarts.Clear();
            if(chartScene!=null)chartScene.LockView=false;
            selectedEvent=null;eventDrag=null;eventClipboard=null;eventDocument=null;eventFocus=false;
            eventSelection.Clear();eventClipboardGroup.Clear();eventDragOriginals.Clear();eventBox=false;GUIUtility.hotControl=0;
            selected.Clear(); undo.Clear(); redo.Clear(); cursor=0; viewStart=0; playing=false;
            ExitAnimationPreview();animationInitialized=false;animationViewStart=0;animationZoom=100;
            auditioning=false;
            newType=1; tab=0; inspectorScroll=Vector2.zero;
            snap=true;snapToBars=false;subdivision=1;customGrid=false;showBeatGuides=true;
            previewZoom=1; previewPan=Vector2.zero; previewLocal=true; previewFollow=true;
            SetPreviewZoom(1);
        }
        void ChooseAudio()
        {
            if(!DesktopDialogs.IsActive){DesktopDialogs.Defer(ChooseAudio);return;}
            string path=DesktopDialogs.OpenFilePanelWithFilters("选择音乐",Path.GetDirectoryName(doc.AudioPath)??ChartsPath,new[]{"音频",ImportFileTypes.Audio});
            if(path=="") return;
            Change(()=>{doc.AudioPath=path;doc.SilentEditing=false;}); LoadAudio();RememberDocument();
        }
        void ResolveAudio()
        {
            if(doc.SilentEditing)return;
            if(File.Exists(doc.AudioPath)||string.IsNullOrEmpty(doc.SourcePath))return;
            var entry=library.FirstOrDefault(song=>song.Charts.Any(c=>
                Path.GetFullPath(Path.Combine(libraryRoot,c.File)).Equals(Path.GetFullPath(doc.SourcePath),StringComparison.OrdinalIgnoreCase)));
            if(entry!=null)
            {
                string path=Path.Combine(libraryRoot,entry.Audio);
                if(File.Exists(path))doc.AudioPath=path;
            }
            if(File.Exists(doc.AudioPath))return;
            string folder=Path.GetDirectoryName(doc.SourcePath),stem=Path.GetFileName(ChartDocument.Stem(doc.SourcePath));
            foreach(string name in new[]{"music",stem})
                foreach(string extension in new[]{".ogg",".wav",".mp3"})
                {
                    string path=Path.Combine(folder,name+extension);
                    if(File.Exists(path)){doc.AudioPath=path;return;}
                }
        }
        void LoadAudio()
        {
            ResolveAudio();music.Load(doc.AudioPath);
        }
        void Save(bool saveAs)
        {
            if(!DesktopDialogs.IsActive){DesktopDialogs.Defer(()=>Save(saveAs));return;}
            Run(()=>{
                string path=doc.SavePath;
                if(saveAs||string.IsNullOrEmpty(path))
                    path=DesktopDialogs.SaveFilePanel("保存编辑工程",ChartsPath,doc.Title,"gcedit");
                if(path=="") return;
                ChartDocument.GuardOutput(path);
                string previousPath=doc.SavePath;
                try
                {
                    doc.SavePath=path;
                    ChartDocument.AtomicWrite(path,System.Text.Encoding.UTF8.GetBytes(doc.Snapshot()));
                }
                catch { doc.SavePath=previousPath;throw; }
                SetDirty(false); status="已保存编辑工程";
                RememberDocument();
                if(File.Exists(RecoveryPath)) File.Delete(RecoveryPath);
            });
        }
        public void SaveChanges() { Save(false); }
        public void DiscardChanges()
        {
            SetDirty(false);
            if(File.Exists(RecoveryPath)) File.Delete(RecoveryPath);
        }
        void OpenWorkspace()
        {
            if(!DesktopDialogs.IsActive){DesktopDialogs.Defer(OpenWorkspace);return;}
            string path=DesktopDialogs.OpenFilePanel("打开编辑工程",ChartsPath,"gcedit");
            if(path!="")BeginOpen(path,workspace:true);
        }
        void Export()
        {
            if(!DesktopDialogs.IsActive){DesktopDialogs.Defer(Export);return;}
            Run(()=>{
                string extension="bytes";
                string path=DesktopDialogs.SaveFilePanel("导出谱面、扩展、裁剪与音乐",ChartsPath,ChartExport.DefaultName(doc),extension);
                if(path=="") return;
                if(!(path.EndsWith(".bytes",StringComparison.OrdinalIgnoreCase)||path.EndsWith(".dat",StringComparison.OrdinalIgnoreCase)||path.EndsWith(".dat.gz",StringComparison.OrdinalIgnoreCase)))
                    throw new IOException("二进制谱面请使用 .bytes、.dat 或 .dat.gz 后缀。");
                string resolved=ChartExport.ResolvePath(doc,path);
                string stem=ChartDocument.Stem(resolved),suffix=resolved.Substring(stem.Length);
                if((File.Exists(resolved)||File.Exists(stem+"_clip"+suffix)||File.Exists(stem+"_ext"+suffix))&&
                    !DesktopDialogs.DisplayDialog("覆盖导出文件","将覆盖以下谱面的主文件、_clip、_ext 及关联音乐：\n"+resolved,"覆盖","取消"))return;
                var exported=ChartExport.Write(doc,resolved,new JObject{["overwrite"]=true},ExportOffsetAudio);
                status="已导出谱面、扩展、裁剪"+((string)exported["audioPath"]==null?"":"与音乐")+"："+(string)exported["path"];
                DesktopDialogs.RevealInFinder((string)exported["path"]);
            });
        }
        void SaveRecovery()
        {
            try { ChartDocument.AtomicWrite(RecoveryPath,System.Text.Encoding.UTF8.GetBytes(doc.Snapshot())); }
            catch(Exception e) { status="自动恢复保存失败："+e.Message; }
            lastAutosave=Time.realtimeSinceStartupAsDouble;
        }
        void SetDirty(bool value)
        {
            if(value)previewRevision++;
            dirty=value;
        }
        void OnApplicationQuit(){if(dirty)SaveRecovery();}
        bool closeApproved;
        internal bool RequestClose()
        {
            if(closeApproved||!dirty)return true;
            DesktopDialogs.Defer(()=>{
                if(!ConfirmReplace())return;
                closeApproved=true;Application.Quit();
            });
            return false;
        }
        void Change(Action action,bool preserveTransport=false)
        {
            bool resume=playing&&!preserveTransport;
            if(!preserveTransport)Stop();
            if(UiLayout.ColorTransaction!=0)
            {
                if(colorUndoTransaction!=UiLayout.ColorTransaction)PushUndo(!preserveTransport);
                colorUndoTransaction=UiLayout.ColorTransaction;
            }
            else if(!UiLayout.NumberDragging||!numberUndoRecorded)
            {PushUndo(!preserveTransport);numberUndoRecorded=UiLayout.NumberDragging;}
            pendingEventPreview=null;
            var before=doc.Rail.Where(p=>!p.SpeedSample).Select(p=>(p.Time,p.Position)).ToArray();
            var noteBefore=doc.Notes.ToDictionary(n=>n.Id,n=>(n.Time,n.Type));
            var slideCountsBefore=ChartEditing.SlideCounts(doc.Notes);
            try
            {
                action();
                if(!ChartEditing.SlideCapacityFits(doc.Notes,slideCountsBefore))
                    throw new InvalidOperationException("同一时刻最多两个滑动箭头；双向滑动已占两个。");
                bool railChanged=!before.SequenceEqual(doc.Rail.Where(p=>!p.SpeedSample).Select(p=>(p.Time,p.Position)));
                if(railChanged)ChartEditing.RefreshRailCurves(doc.Rail);
                if(placedNote==null)
                    SeparateSlidePairs(doc.Notes.Where(n=>!noteBefore.TryGetValue(n.Id,out var value)||
                        value!=(n.Time,n.Type)).ToArray());
                if(doc.RailSpeeds.Count>0&&railChanged)
                {
                    var selectedPoint=railSelection>=0&&railSelection<doc.Rail.Count?doc.Rail[railSelection]:null;
                    ChartEditing.BakeRailSpeeds(doc);
                    if(selectedPoint!=null)railSelection=doc.Rail.IndexOf(selectedPoint);
                }
            }
            catch{UndoEdit();throw;}
            if(!preserveTransport)music.Invalidate();
            SetDirty(true);RefreshPendingEventPreview();if(resume)TogglePlay();
        }
        bool numberUndoRecorded;
        int colorUndoTransaction;
        void PushUndo(bool invalidateMusic=true)
        {
            if(invalidateMusic)music?.Invalidate();
            undo.Push(doc.Snapshot()); redo.Clear();
            if(undo.Count>80) { var top=undo.Take(80).Reverse().ToArray(); undo.Clear(); foreach(var s in top) undo.Push(s); }
        }
        void UndoEdit()
        {
            if(undo.Count==0) return;
            animationClock.Playing=false;
            ReleaseEditingGesture();
            Stop(); redo.Push(doc.Snapshot()); doc=ChartDocument.Restore(undo.Pop()); selected.RemoveWhere(id=>!doc.Notes.Any(n=>n.Id==id));hiddenStage.Clear();isolatedStage.Clear();SetDirty(true);
            SyncRestoredAudio();
            NormalizeRailSelection();
        }
        void RedoEdit()
        {
            if(redo.Count==0) return;
            animationClock.Playing=false;
            ReleaseEditingGesture();
            Stop(); undo.Push(doc.Snapshot()); doc=ChartDocument.Restore(redo.Pop()); selected.Clear();hiddenStage.Clear();isolatedStage.Clear();SetDirty(true);
            SyncRestoredAudio();
            NormalizeRailSelection();
        }
        void SyncRestoredAudio()
        {
            string expected=doc.SilentEditing||string.IsNullOrEmpty(doc.AudioPath)?"":Path.GetFullPath(doc.AudioPath);
            if(!string.Equals(music.Path,expected,StringComparison.OrdinalIgnoreCase))
            {
                music.Dispose();
                if(expected.Length>0)music.Load(expected);
            }
        }
        void ReleaseEditingGesture()
        {
            workflowTransform=false;
            gizmoDocument=null;gizmoStarts.Clear();modelMarquee=noteMarquee=false;
            nativeDragging=false;navigationButton=-1;navigationKeys.Clear();navigationContextCandidate=false;
            cameraDragging=cameraDragChanged=false;cameraDragKey=null;
            railViewportDrag=railViewportChanged=viewportNoteDrag=viewportNoteChanged=false;
            railDistanceDrag=false;railDistanceBasis=null;railSphereAxis=-1;
            railCurveDragging=railCurveChanged=false;railMoveStarts.Clear();
            eventDrag=null;eventDragDocument=null;eventBox=false;layoutDrag=0;placedNote=null;scrubbingTimeline=false;
            timelineScrollDragging=false;
            musicNoteDragging=resizingNote=timelinePlacement=musicBlankClick=musicBox=false;
            if(chartScene!=null)chartScene.LockView=false;
            UiLayout.ReleaseNumberDrag();releasePointerOnGUI=true;
        }
        void TogglePlay()
        {
            timelineWheel.Active=false;
            if(playing) { Stop(); return; }
            ExitAnimationPreview();
            if(cursor>=doc.Length) Seek(0);
            follow=true;viewStart=MusicTimelineGeometry.FollowStart(cursor,timelineWidth,zoom);
            playing=true; playStart=cursor; clockStart=Time.realtimeSinceStartupAsDouble;
            music.SetHits(doc.Notes.Where(n=>!n.Hidden&&n.Type!=0).Select(n=>n.Time-doc.AudioOffset));music.HitSound=hitSound;
            PrepareMetronome();
            music.Play(cursor-doc.AudioOffset,speed,volume);
            clockStart=Time.realtimeSinceStartupAsDouble;
        }
        void Stop()
        {
            if(playing&&editModels)
            {
                animationClock.Seek(cursor,doc.Length);animationInitialized=true;animationPreview=true;
            }
            playing=false;music?.Pause();
            if(auditioning)
            {
                auditioning=false;looping=auditionLoop;
                Seek(auditionReturn);
            }
        }
        void Seek(double time,bool preserveAudition=false)
        {
            if(!applyingTimelineWheel)timelineWheel.Active=false;
            ExitAnimationPreview();
            if(auditioning&&!preserveAudition)Stop();
            cursor=Math.Max(0,Math.Min(doc.Length,time));
            if(follow&&playing&&!scrubbingTimeline)viewStart=MusicTimelineGeometry.FollowStart(cursor,timelineWidth,zoom);
            playStart=cursor; clockStart=Time.realtimeSinceStartupAsDouble;
            if(playing) music.Play(cursor-doc.AudioOffset,speed,volume); else music.Seek(cursor-doc.AudioOffset);
            clockStart=Time.realtimeSinceStartupAsDouble;
            
        }
        void Run(Action a)
        {
            try { a(); }
            catch(Exception e)
            {
                status=e.Message; Debug.LogException(e);
                if(DesktopDialogs.IsActive)DesktopDialogs.DisplayDialog("操作失败",e.Message,"确定");
                else DesktopDialogs.Defer(()=>DesktopDialogs.DisplayDialog("操作失败",e.Message,"确定"));
            }
        }
        double GridBeatStep=>customGrid?customGridStep:snapToBars?4:1.0/subdivision;
        double Snap(double time) => snap ? ChartEditing.SnapTime(doc,time,GridBeatStep) : Math.Max(0,time);
        void DrawSnapControls()
        {
            snap=GUILayout.Toggle(snap,"吸附",UiStyles.toolbarButton,GUILayout.Width(42));
            int index=customGrid?ChartEditing.GridNames.Length:snapToBars?0:Math.Max(1,Array.IndexOf(ChartEditing.GridDivisions,subdivision));
            int next=UiLayout.Popup(index,ChartEditing.GridNames.Concat(new[]{"自定义"}).ToArray(),GUILayout.Width(88));
            if(next!=index)
            {
                customGrid=next==ChartEditing.GridNames.Length;
                snapToBars=next==0;
                if(next>0&&!customGrid)subdivision=ChartEditing.GridDivisions[next];
                snap=true;
            }
            GUILayout.Label(new GUIContent("自定义","按一小节的比例输入，例如 1/5、1/7、3/16"),GUILayout.Width(44));
            string text=UiLayout.DelayedTextField(customGridText,GUILayout.Width(72));
            bool apply=GUILayout.Button("应用",UiStyles.toolbarButton,GUILayout.Width(42));
            if(text!=customGridText||apply)
            {
                customGridText=text;
                if(ChartEditing.TryGridFraction(text,out double step))
                {customGridStep=step;customGrid=true;snap=true;status="小节圆环与吸附："+text+" 小节";}
                else status="细分请输入正整数比例，例如 1/7 或 3/16；保留上一次有效网格。";
            }
            GUILayout.FlexibleSpace();
        }
        void Copy()
        {
            clipboard=doc.Notes.Where(n=>selected.Contains(n.Id)).Select(n=>n.Clone()).ToList();
            clipboardBeats=clipboard.Select(n=>doc.Beat(n.Time)).ToArray();
            status="已复制 "+clipboard.Count+" 个音符";
        }
        void Paste()
        {
            if(clipboard.Count==0) return;
            double offset=doc.Beat(Snap(cursor))-clipboardBeats.Min();
            Change(()=>{
                var added=ChartEditing.PlaceCopies(doc,clipboard,clipboardBeats,offset);
                selected.Clear();foreach(var note in added)selected.Add(note.Id);
                status="已粘贴 "+added.Count+" 个音符，保留节拍间隔";
            });
        }
        void Delete()
        {
            if(!musicNoteFocus&&editModels&&stageSelection>=0)
            {
                DeleteStageSelection();
                return;
            }
            if(selected.Count>0) Change(()=>{ doc.Notes.RemoveAll(n=>selected.Contains(n.Id)); selected.Clear(); });
        }
        void Shortcuts()
        {
            var e=Event.current;
            if(!UiLayout.NumberDragging)numberUndoRecorded=false;
            if(HasModal)return;
            if(SceneNavigationInput(e)){e.Use();return;}
            if(e.type!=EventType.KeyDown)return;
            // Modifier keys must not finish a note that is still being placed.
            if(e.keyCode==KeyCode.LeftControl||e.keyCode==KeyCode.RightControl||
                e.keyCode==KeyCode.LeftAlt||e.keyCode==KeyCode.RightAlt)return;
            if(e.keyCode==KeyCode.F1){shortcutHelpPinned=!shortcutHelpPinned;e.Use();return;}
            if(e.keyCode==KeyCode.Escape&&shortcutHelpPinned){shortcutHelpPinned=false;e.Use();return;}
            // AltGr and OS Alt chords must never fall through into ordinary edit commands.
            if(e.alt)
            {
                if(!e.control&&!e.command&&!UiInput.editingTextField&&
                    GUIUtility.hotControl==0&&placedNote==null&&AltShortcut(e.keyCode))e.Use();
                return;
            }
            if(noteMarquee||musicBox)
            {
                if(e.keyCode==KeyCode.Escape)
                {
                    CancelNoteSelectionBox();GUIUtility.hotControl=0;
                }
                e.Use();return;
            }
            if(musicNoteDragging||viewportNoteDrag)
            {
                if(e.keyCode==KeyCode.Escape)
                {
                    bool changed=musicNoteDragging?dragChanged:viewportNoteChanged;
                    musicNoteDragging=resizingNote=viewportNoteDrag=false;
                    if(chartScene!=null)chartScene.LockView=false;
                    GUIUtility.hotControl=0;
                    if(changed)UndoEdit();
                    dragChanged=viewportNoteChanged=false;
                }
                e.Use();return;
            }
            if(placedNote!=null)
            {
                if(e.keyCode==KeyCode.Escape||((e.control||e.command)&&e.keyCode==KeyCode.Z&&!e.shift))
                {UndoEdit();e.Use();return;}
                if(e.keyCode==KeyCode.LeftShift||e.keyCode==KeyCode.RightShift)return;
                if(e.keyCode==KeyCode.Return||e.keyCode==KeyCode.KeypadEnter)FinishNotePlacement();
                e.Use();return;
            }
            if(UiLayout.NumberDragging)return;
            if(e.keyCode==KeyCode.Escape&&(eventDrag!=null||eventBox))
            {
                bool changed=eventDragChanged&&eventDrag!=null;
                eventDrag=null;eventDragDocument=null;eventBox=false;GUIUtility.hotControl=0;
                if(changed)UndoEdit();e.Use();return;
            }
            bool ctrl=e.control||e.command;
            if(workflowTransform){WorkflowTransformKey(e);e.Use();return;}
            if(UiInput.editingTextField)
            {
                if(e.keyCode==KeyCode.Escape)
                {UiLayout.CancelFocusedEdit();GUI.FocusControl(null);e.Use();}
                else if((e.keyCode==KeyCode.Return||e.keyCode==KeyCode.KeypadEnter)&&!UiInput.editingTextArea)
                {GUI.FocusControl(null);e.Use();}
                else if(ctrl)
                {
                    // Apply pending field edits before commands read or replace the document.
                    bool shift=e.shift;
                    switch(e.keyCode)
                    {
                        case KeyCode.S:afterGui=()=>Save(shift);break;
                        case KeyCode.O:afterGui=OpenDialog;break;
                        case KeyCode.N:afterGui=New;break;
                        case KeyCode.E:afterGui=Export;break;
                        case KeyCode.P:afterGui=TogglePlay;break;
                        default:return;
                    }
                    GUI.FocusControl(null);e.Use();
                }
                return;
            }
            if(AnimationWorkflowShortcut(e,ctrl)){e.Use();return;}
            if(NoteWorkflowShortcut(e,ctrl)){e.Use();return;}
            if(MusicNoteShortcuts(e,ctrl)){e.Use();return;}
            if(EventShortcuts(e,ctrl)){e.Use();return;}
            if(ViewportShortcuts(e,ctrl)){e.Use();return;}
            if(editCamera&&CameraShortcuts(e,ctrl)){e.Use();return;}
            if(editModels&&ModelShortcuts(e,ctrl)){e.Use();return;}
            if(ctrl)
            {
                switch(e.keyCode)
                {
                    case KeyCode.N:New();break;
                    case KeyCode.S: Save(e.shift); break;
                    case KeyCode.O: OpenDialog(); break;
                    case KeyCode.Z: if(e.shift) RedoEdit(); else UndoEdit(); break;
                    case KeyCode.Y: RedoEdit(); break;
                    case KeyCode.C: Copy(); break;
                    case KeyCode.X: Copy(); Delete(); break;
                    case KeyCode.V: Paste(); break;
                    case KeyCode.A: selected.Clear();if(!e.shift)foreach(var n in doc.Notes)selected.Add(n.Id);break;
                    case KeyCode.D: RepeatNotes(1); break;
                    case KeyCode.P:TogglePlay();break;
                    case KeyCode.E:Export();break;
                    case KeyCode.I:SetViewportMode(3);ImportStageAsset(e.shift);break;
                    case KeyCode.F:if(e.shift&&editCamera&&!musicNoteFocus)RecordCamera();else FrameCurrentSelection();break;
                    default:return;
                }
            }
            else switch(e.keyCode)
            {
                case KeyCode.Space: TogglePlay(); break;
                case KeyCode.F11: focusPreview=!focusPreview; break;
                case KeyCode.F:FrameCurrentSelection();break;
                case KeyCode.Home: Seek(0); break;
                case KeyCode.End: Seek(doc.Length); break;
                case KeyCode.Delete: case KeyCode.Backspace: Delete(); break;
                case KeyCode.V: tool=0; break;
                case KeyCode.B: tool=1; break;
                case KeyCode.E: tool=2; break;
                case KeyCode.Escape:
                    if(focusPreview)focusPreview=false;
                    else { selected.Clear();stageSelection=-1;stageSelected.Clear(); tool=0; }
                    break;
                case KeyCode.LeftArrow: case KeyCode.RightArrow:
                    double delta=(e.keyCode==KeyCode.LeftArrow?-1:1)*(e.shift?4:1)*GridBeatStep;
                    if(selected.Count>0) ShiftNotes(delta);
                    else Seek(doc.Time(doc.Beat(cursor)+delta));
                    break;
                default:return;
            }
            e.Use(); 
        }
        static string FormatTime(double ms) => TimeSpan.FromMilliseconds(Math.Max(0,ms)).ToString(@"mm\:ss\.fff");
        sealed class LibraryEntry { public string Title,Audio; public List<LibraryChart> Charts=new List<LibraryChart>(); }
        sealed class LibraryChart { public string File,Label; }
    }
}
