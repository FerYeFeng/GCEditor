using System;
using System.Collections.Generic;
using System.Linq;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    public sealed partial class GCEditorScene
    {
        bool editRail,editSky,editEffects,showRailGuides=true,showBeatGuides=true;
        bool railViewportDrag,railViewportChanged,viewportNoteDrag,viewportNoteChanged,viewportNoteTail;
        int railDragAxis=-1,railHover=-1;
        Vector2 viewportDragMouse;
        Vector3 railDragStart,railDragAxisWorld;
        readonly List<int> visibleRailNodes=new List<int>();
        readonly List<(int index,Vector3 point)> railScreenNodes=new List<(int,Vector3)>();
        readonly HashSet<Vector2Int> railHandleCells=new HashSet<Vector2Int>();
        readonly Dictionary<string,double> viewportNoteTimes=new Dictionary<string,double>();
        string viewportNoteId;
        double viewportNoteStart,viewportNoteTarget;
        Vector2 viewportNoteGrabOffset;
        float railMoveSnap=1;
        float viewportZoom=1;
        int viewportAspectMode;
        int railHandleHover=-1,railSegmentHover=-1,railSpeedHover=-1;
        double railSegmentTime;
        bool railSegmentSelected,railPositionSnap,showSpeedSamples;
        readonly Dictionary<int,Vector3> railMoveStarts=new Dictionary<int,Vector3>();
        void SetPreviewZoom(float value)
        {
            viewportZoom=Mathf.Clamp(value,.5f,4);
            if(chartScene!=null)chartScene.ViewZoom=viewportZoom;
        }
        float ViewportPercent=>100*viewportZoom*(chartScene==null?1:
            nativeView==0?1/Math.Max(.0001f,chartScene.GameDistanceScale):
                dollyReferenceDistance/Math.Max(.0001f,chartScene.Distance));
        int ViewportMode=>editRail?1:editCamera?2:editModels?3:editSky?4:editEffects?5:0;
        void SetViewportMode(int mode)
        {
            musicNoteFocus=false;
            if(railViewportDrag||railCurveDragging||viewportNoteDrag||cameraDragging||gizmoDocument!=null)return;
            editRail=mode==1;editCamera=mode==2;editModels=mode==3;editSky=mode==4;editEffects=mode==5;
            nativeView=0;selectedEvent=null;eventFocus=false;
            if(mode==0){tab=0;showEventTimeline=false;}
            if(mode==1){tab=2;showEventTimeline=true;}
            if(mode==2)EnterCameraEdit();
            if(mode==3){tab=4;nativeView=1;showHierarchy=true;showEventTimeline=true;}
            if(mode==4)EnterSkyEdit();
            if(mode==5){tab=3;tableKind=2;tableSelection=-1;showEventTimeline=true;timelineMode=1;}
            showInspector=mode!=0;focusPreview=false;
        }
        void DrawViewportToolbar(Rect area)
        {
            GUILayout.BeginArea(area);
            using(new GUILayout.HorizontalScope(UiStyles.toolbar))
            {
                var modes=new[]{"音符","轨迹","镜头","物件","天空","特效"};
                int mode=area.width<1100?UiLayout.Popup(ViewportMode,modes,GUILayout.Width(74)):
                    UiMotion.Segmented(ViewportMode,modes,GUILayout.Width(264));
                if(mode!=ViewportMode)SetViewportMode(mode);
                GUILayout.FlexibleSpace();
                int currentView=nativeView==1?2:nativeView==2?1:0;
                int view=area.width<650?UiLayout.Popup(currentView,new[]{"游戏视角","自由视角","场景视角"},GUILayout.Width(88)):
                    UiMotion.Segmented(currentView,new[]{"游戏视角","自由视角","场景视角"},GUILayout.Width(204));
                int chosenView=view==2?1:view==1?2:0;
                if(chosenView!=nativeView)SetNativeView(chosenView);
                GUILayout.Label(new GUIContent(ViewportPercent.ToString("0.#")+"%",
                    "相对当前视角初始距离的画面比例"),UiStyles.miniLabel,GUILayout.Width(76));
                if(area.width>=1250){DrawViewportVisibilityControls();GUILayout.Label("比例",GUILayout.Width(30));DrawViewportAspect();}
            }
            if(area.width<1250)
            {
                using(new GUILayout.HorizontalScope(UiStyles.toolbar))
                {GUILayout.Label("画面比例",GUILayout.Width(58));DrawViewportAspect();GUILayout.FlexibleSpace();DrawViewportVisibilityControls();}
            }
            GUILayout.EndArea();
        }
        void DrawViewportAspect()
        {
            int mode=UiLayout.Popup(viewportAspectMode,new[]{"不限制","16:9","4:3","3:4","9:16"},GUILayout.Width(76));
            if(mode==viewportAspectMode)return;
            SetViewportAspect(mode);
        }
        void SetViewportAspect(int mode)
        {
            viewportAspectMode=mode;
            AppSettings.SetString("GCEditor.ViewportAspect",mode.ToString());
            chartScene?.InvalidatePreview();
        }
        void DrawViewportVisibilityControls()
        {
            if(GUILayout.Button(new GUIContent("角色范围",
                "当前："+displayRangeNames[displayRangeMode]),
                UiStyles.toolbarButton,GUILayout.Width(66)))
                DisplayRangeMenu();
            showBeatGuides=GUILayout.Toggle(showBeatGuides,"小节圈",UiStyles.toolbarButton,GUILayout.Width(54));
            if(GUILayout.Button("可视",UiStyles.toolbarButton,GUILayout.Width(42)))VisibilityMenu();
            showEventTimeline=GUILayout.Toggle(showEventTimeline,"演出帧",UiStyles.toolbarButton,GUILayout.Width(54));
            showInspector=GUILayout.Toggle(showInspector,"属性",UiStyles.toolbarButton,GUILayout.Width(42));
        }
        void DrawTrackToolbar(Rect area)
        {
            GUILayout.BeginArea(area);
            using(new GUILayout.HorizontalScope(UiStyles.toolbar))
            {
                tool=UiMotion.Segmented(tool,new[]{new GUIContent("选择","选择并拖动 (V)"),new GUIContent("新增","在轨迹上新增 (B)"),new GUIContent("删除","点击删除 (E)")},
                    GUILayout.Width(area.width<560?96:126));
                if(!editRail)
                {
                    float iconSize=area.width<560?22:27;
                    foreach(int type in styleTypes)
                    {
                        Rect button=GUILayoutUtility.GetRect(iconSize,24,GUILayout.Width(iconSize));
                        if(GUI.Button(button,new GUIContent("",doc.Names[type]),UiStyles.toolbarButton)){newType=type;tool=1;}
                        var icon=new Note{Type=type};
                        DrawNoteIcon(new Rect(button.x+2,button.y+2,iconSize-4,20),icon,NoteTint(icon));
                        if(type==newType||type==2&&newType==11)DrawBorder(button,Color.cyan);
                    }
                    if(area.width>740)newType=NoteTypePopup("",newType,GUILayout.Width(92));
                }
                else
                {
                    railFreeMove=GUILayout.Toolbar(railFreeMove?1:0,new[]{
                        new GUIContent("等速转向","固定与前一节点的距离，后续轨迹保持形状与时间"),
                        new GUIContent("自由变速","自由拖动节点，按速度轨道重新计算时间")},UiStyles.toolbarButton,GUILayout.Width(132))==1;
                    if(railFreeMove)
                        railPositionSnap=GUILayout.Toggle(railPositionSnap,new GUIContent("位移吸附","拖动坐标按增量吸附；Ctrl 临时开启"),UiStyles.toolbarButton,GUILayout.Width(68));
                    showRailGuides=GUILayout.Toggle(showRailGuides,"节点",UiStyles.toolbarButton,GUILayout.Width(42));
                    if(GUILayout.Button(ToolIcon("Animation.PrevKey","上一个转折点"),UiStyles.toolbarButton,GUILayout.Width(26)))StepRailNode(-1);
                    if(GUILayout.Button(ToolIcon("Animation.NextKey","下一个转折点"),UiStyles.toolbarButton,GUILayout.Width(26)))StepRailNode(1);
                    using(new UiDraw.DisabledScope(railSelection<0))
                    {
                        if(GUILayout.Button(new GUIContent("插点","在所选线段中间插点"),UiStyles.toolbarButton,GUILayout.Width(42)))InsertSelectedRail();
                        if(GUILayout.Button(new GUIContent("形状","直线、曲线、圆弧、半圆、整圆 (Shift+A)"),UiStyles.toolbarButton,GUILayout.Width(42)))RailShapeMenu();
                    }
                    if(GUILayout.Button("变速",UiStyles.toolbarButton,GUILayout.Width(42)))AddRailSpeed(cursor);
                    if(area.width>820)showSpeedSamples=GUILayout.Toggle(showSpeedSamples,"速度采样",UiStyles.toolbarButton,GUILayout.Width(68));
                    if(area.width>1040&&doc.RailSpeeds.Count>0)DrawRailSpeedInline();
                }
                GUILayout.FlexibleSpace();
                if(GUILayout.Button(new GUIContent("便捷","针对当前选择的批量编辑"),UiStyles.toolbarButton,GUILayout.Width(42)))ShowConveniences();
            }
            GUILayout.EndArea();
        }
        void TrackEditWindow(out double from,out double to)
        {
            chartScene.RailEditWindow(out from,out to);
        }
        void DrawPlayGuides(Rect canvas)
        {
            visibleRailNodes.Clear();railScreenNodes.Clear();railHandleCells.Clear();railHover=-1;
            if(!visibleRail||!visibleGizmos)return;
            TrackEditWindow(out double from,out double to);
            Vector2 canvasMouse=Event.current.mousePosition;
            GUI.BeginClip(canvas);OverlayDraw.BeginGUI();
            if(editRail&&showRailGuides)
            {
                if(tool==1&&canvas.Contains(canvasMouse)&&chartScene.PickTime(canvasMouse,canvas,cursor,8000,out double insertTime,out _))
                {
                    var ghost=chartScene.Project(chartScene.TrackPosition(Snap(insertTime)/1000),canvas);
                    if(ghost.z>chartScene.Camera.nearClipPlane)
                    {
                        OverlayDraw.color=Color.yellow;
                        OverlayDraw.DrawWireDisc(ghost-(Vector3)canvas.position,Vector3.forward,7);
                        GUI.Label(new Rect(ghost.x-canvas.x+10,ghost.y-canvas.y-20,120,20),
                            FormatTime(Snap(insertTime)),UiStyles.whiteMiniLabel);
                    }
                }
                float nearest=12;var mouse=canvasMouse;
                for(int i=0;i<doc.Rail.Count;i++)
                {
                    var node=doc.Rail[i];if(i!=railSelection&&(node.Time<from||node.Time>to))continue;
                    if(node.CurveSample)continue;
                    if(node.SpeedSample&&!showSpeedSamples&&i!=railSelection)continue;
                    Vector3 point=new Vector3(node.Position.x,node.Position.y,-node.Position.z);
                    Vector3 p=chartScene.Project(point,canvas);
                    if(p.z<=chartScene.Camera.nearClipPlane||!canvas.Contains(p))continue;
                    railScreenNodes.Add((i,p));
                    float distance=Vector2.Distance(mouse,p);
                    if(distance<nearest){nearest=distance;railHover=i;}
                }
                foreach(var screenNode in railScreenNodes)
                {
                    int i=screenNode.index;Vector3 p=screenNode.point;var node=doc.Rail[i];
                    bool chosen=i==railSelection||RailRangeIncludes(i);
                    bool hovered=tool==0&&!railViewportDrag&&canvas.Contains(mouse)&&i==railHover;
                    var cell=new Vector2Int(Mathf.FloorToInt(p.x/22),Mathf.FloorToInt(p.y/22));
                    if(!railHandleCells.Add(cell)&&!chosen&&!hovered)continue;
                    visibleRailNodes.Add(i);
                    Vector2 center=(Vector2)p-canvas.position;
                    bool anchor=ReferenceEquals(node,railRangeAnchor);
                    OverlayDraw.PointHandle(center,anchor?UiStyles.Warning:UiStyles.Rail,chosen,hovered);
                    if(i==railSelection||hovered)
                    {
                        GUI.Label(new Rect(center.x+12,center.y-22,150,20),
                            FormatTime(node.Time),UiStyles.whiteMiniLabel);
                    }
                    if(anchor)
                    {
                        OverlayDraw.color=UiStyles.Warning;
                        OverlayDraw.DrawWireDisc(center,Vector3.forward,10);
                    }
                }
            }
            OverlayDraw.EndGUI();GUI.EndClip();
        }
        void InsertViewportRail(double time)
        {
            time=Snap(time);
            var existing=doc.Rail.FindIndex(p=>Math.Abs(p.Time-time)<.5);
            if(existing>=0)
            {
                var point=doc.Rail[existing];
                railSelection=existing;
                if(point.SpeedSample||point.CurveSample)Change(()=>ChartEditing.PromoteRailPoint(doc.Rail,existing));
                RevealInsertedRail(point);
                status="吸附位置已有节点，已选中。";
                return;
            }
            int left=doc.Rail.FindIndex(p=>p.Time>time)-1;
            if(left<0||left+1>=doc.Rail.Count||time-doc.Rail[left].Time<1||doc.Rail[left+1].Time-time<1)
            {status="插入位置需位于两个节点之间；可关闭吸附后微调。";return;}
            RailPoint inserted=null;
            Change(()=>{
                inserted=ChartEditing.InsertRailAt(doc.Rail,left,time);
                if(inserted!=null)railSelection=doc.Rail.IndexOf(inserted);
            });
            if(inserted!=null){RevealInsertedRail(inserted);status="已新增轨迹节点";}
        }
        void RevealInsertedRail(RailPoint point)
        {
            railSelection=doc.Rail.IndexOf(point);
            railRangeAnchor=null;railSegmentSelected=railCurveTool=false;
            showRailGuides=visibleRail=visibleGizmos=true;showInspector=true;tab=2;
            railListScroll.y=RailListOffset(railSelection);
            // Speed baking can change the inserted point's time and index.
            Seek(point.Time);
        }
        void DrawNoteTailHandles(Rect canvas)
        {
            if(selected.Count!=1)return;
            GUI.BeginClip(canvas);OverlayDraw.BeginGUI();
            foreach(var note in doc.Notes.Where(n=>selected.Contains(n.Id)&&doc.Sustained(n)))
            {
                    if(!chartScene.NoteVisible(note))continue;
                    Vector3 end=chartScene.Project(chartScene.TrackPosition(doc.NoteEnd(note)/1000),canvas);
                    if(end.z>chartScene.Camera.nearClipPlane&&canvas.Contains(end))
                    {
                        OverlayDraw.PointHandle((Vector2)end-canvas.position,UiStyles.Rail,true,
                            canvas.Contains(Event.current.mousePosition)&&Vector2.Distance(Event.current.mousePosition,end)<12);
                    }
            }
            OverlayDraw.EndGUI();GUI.EndClip();
        }
        void DeleteViewportRail()
        {
            if(railSelection<0||railSelection>=doc.Rail.Count)return;
            if(doc.Rail.Count(ChartEditing.RailKey)<=2&&ChartEditing.RailKey(doc.Rail[railSelection]))
            {status="轨迹至少保留两个转折点";return;}
            Change(()=>{
                var point=doc.Rail[railSelection];
                int first=ChartEditing.NextRailKey(doc.Rail,railSelection,-1),last=ChartEditing.NextRailKey(doc.Rail,railSelection,1);
                if(first>=0)doc.Rail[first].CurveSegment=false;
                int from=first<0?0:first+1,to=last<0?doc.Rail.Count-1:last-1;
                for(int i=to;i>=from;i--)
                    if(doc.Rail[i].CurveSample||ReferenceEquals(doc.Rail[i],point))doc.Rail.RemoveAt(i);
                railSelection=Math.Min(Math.Max(0,first),doc.Rail.Count-1);
                railRangeAnchor=null;railSegmentSelected=railCurveTool=false;
            });
        }
        bool HandleRailViewport(Rect canvas)
        {
            var e=Event.current;bool hover=canvas.Contains(e.mousePosition);
            if(HandleRailCurveDrag(canvas))return true;
            if(e.type==EventType.MouseDown&&e.button==0&&hover&&!e.alt)
            {
                GUI.FocusControl(null);
                eventFocus=musicNoteFocus=false;
                if(railSpeedHover>=0)
                {
                    SelectRailSpeed(railSpeedHover);tab=2;railInspectorPage=1;showInspector=true;
                    Seek(RailSpeedKeys()[railSpeedSelection].Time);e.Use();return true;
                }
                if(railCurveHover>=0&&tool==0)
                {
                    SelectRailSegment(railCurveHover);
                    BeginRailCurveDrag(e.mousePosition);e.Use();return true;
                }
                if(railHandleHover==4&&railSelection>=0){BeginRailCurveDrag(e.mousePosition);e.Use();return true;}
                if(railHandleHover>=0&&railSelection>=0||railHover>=0)
                {
                    if(railHandleHover<0)
                    {
                        if(e.shift&&railSelection>=0&&railRangeAnchor==null)railRangeAnchor=doc.Rail[railSelection];
                        else if(!e.shift)railRangeAnchor=null;
                        railSelection=railHover;railSegmentSelected=e.shift;railCurveTool=false;
                    }
                    showInspector=true;tab=2;
                    if(tool==2){DeleteViewportRail();e.Use();return true;}
                    if(e.clickCount==2&&railHover>=0){Seek(doc.Rail[railSelection].Time);e.Use();return true;}
                    BeginRailMove(e.mousePosition,railHandleHover>=0?railHandleHover:-1);
                }
                else if(railSegmentHover>=0)
                {
                    if(tool==1||e.clickCount==2)InsertViewportRail(railSegmentTime);
                    else
                    {
                        SelectRailSegment(railSegmentHover);
                        if(tool==2)status="请选择要删除的节点";
                        else BeginRailMove(e.mousePosition,-1);
                    }
                }
                else if(tool==1&&chartScene.PickTime(e.mousePosition,canvas,cursor,8000,out double time,out _))InsertViewportRail(time);
                else {railSelection=-1;railRangeAnchor=null;railSegmentSelected=railCurveTool=false;}
                e.Use();return true;
            }
            if(e.type==EventType.MouseDrag&&railViewportDrag)
            {
                if(!railViewportChanged&&Vector2.Distance(e.mousePosition,viewportDragMouse)>3)
                {Stop();PushUndo();railViewportChanged=true;chartScene.LockView=true;}
                if(railViewportChanged&&railSelection>=0&&railSelection<doc.Rail.Count)
                {
                    if(railDistanceDrag)
                    {
                        Vector3 center=ChartEditing.RailWorld(railDistanceBasis[railDistancePivot].Position);
                        Vector2 mouse=viewportDragMouse+(e.mousePosition-viewportDragMouse)*(e.shift?.1f:1);
                        Vector3 original=railDragStart-center;
                        Vector3 radial=original;
                        if(MovementPlaneGeometry.RayCircle(chartScene.ScreenRay(viewportDragMouse,canvas),center,railMovePlaneNormal,
                            original.magnitude,out var from)&&
                            MovementPlaneGeometry.RayCircle(chartScene.ScreenRay(mouse,canvas),center,railMovePlaneNormal,
                            original.magnitude,out var to))
                            radial=ChartEditing.SphereTurn(original,from-center,to-center,railMovePlaneNormal,
                                e.control||e.command?rotateStep:0);
                        else
                        {
                            var tangent=Vector3.Cross(railMovePlaneNormal,original).normalized;
                            var screenTangent=(Vector2)(chartScene.Project(railDragStart+tangent,canvas)-
                                chartScene.Project(railDragStart,canvas));
                            float angle=Vector2.Dot(mouse-viewportDragMouse,screenTangent.normalized)/
                                Math.Max(.001f,screenTangent.magnitude*original.magnitude)*Mathf.Rad2Deg;
                            if(e.control||e.command)angle=Mathf.Round(angle/rotateStep)*rotateStep;
                            radial=MovementPlaneGeometry.Rotate(original,railMovePlaneNormal,angle);
                        }
                        PreviewRailDistance(center+radial);
                        e.Use();return true;
                    }
                    Vector3 delta=Vector3.zero;
                    if(railDragAxis<0)
                    {
                        var plane=new Plane(chartScene.Camera.transform.forward,railDragStart);
                        Ray first=chartScene.ScreenRay(viewportDragMouse,canvas),last=chartScene.ScreenRay(e.mousePosition,canvas);
                        if(plane.Raycast(first,out float a)&&plane.Raycast(last,out float b))delta=last.GetPoint(b)-first.GetPoint(a);
                    }
                    else
                    {
                        Vector2 vector=(Vector2)(chartScene.Project(railDragStart+railDragAxisWorld,canvas)-chartScene.Project(railDragStart,canvas));
                        float amount=Vector2.Dot(e.mousePosition-viewportDragMouse,vector.normalized)/Math.Max(.001f,vector.magnitude);
                        delta=railDragAxisWorld*amount;
                    }
                    if(e.shift)delta*=.1f;
                    if(e.control||e.command||railPositionSnap)
                        for(int i=0;i<3;i++)delta[i]=Mathf.Round(delta[i]/railMoveSnap)*railMoveSnap;
                    foreach(var item in railMoveStarts)
                    {
                        var point=doc.Rail[item.Key];
                        if(ChartEditing.RailKey(point))point.EditorKey=true;
                        point.Position=ChartEditing.RailWorld(item.Value+delta);
                        if(!point.SpeedSample||item.Key==railSelection)point.SpeedSample=false;
                        chartScene.PreviewRail(item.Key,point.Position);
                    }
                    ChartEditing.RefreshRailCurves(doc.Rail);
                    for(int i=0;i<doc.Rail.Count;i++)
                        if(doc.Rail[i].CurveSample)chartScene.PreviewRail(i,doc.Rail[i].Position);
                    dirty=true;
                }
                e.Use();return true;
            }
            if(e.type==EventType.MouseUp&&railViewportDrag)
            {
                bool locate=!railViewportChanged&&!railSegmentSelected;
                FinishRailMove();
                if(locate&&railSelection>=0&&railSelection<doc.Rail.Count)Seek(doc.Rail[railSelection].Time);
                e.Use();return true;
            }
            return false;
        }
        bool ViewportShortcuts(Event e,bool ctrl)
        {
            if(e.keyCode==KeyCode.Escape&&railCurveDragging)
            {
                bool changed=railCurveChanged;railCurveDragging=railCurveChanged=false;
                chartScene.LockView=false;GUIUtility.hotControl=0;
                if(changed)UndoEdit();return true;
            }
            if(e.keyCode==KeyCode.Escape&&placedNote!=null)
            {UndoEdit();return true;}
            if(e.keyCode==KeyCode.Escape&&noteMarquee)
            {
                noteMarquee=false;selected.Clear();foreach(var id in marqueeSelection)selected.Add(id);
                if(GUIUtility.hotControl==scenePointerControl)GUIUtility.hotControl=0;
                return true;
            }
            if(e.keyCode==KeyCode.Escape&&(railViewportDrag||viewportNoteDrag))
            {
                bool changed=railViewportChanged||viewportNoteChanged;
                railViewportDrag=railViewportChanged=viewportNoteDrag=viewportNoteChanged=false;
                railDistanceDrag=false;railDistanceBasis=null;
                if(GUIUtility.hotControl==scenePointerControl)GUIUtility.hotControl=0;
                chartScene.LockView=false;if(changed)UndoEdit();return true;
            }
            if(!editRail||ctrl||musicNoteFocus||eventFocus)return false;
            if(e.shift&&e.keyCode==KeyCode.A&&sceneCanvas.Contains(e.mousePosition)){RailShapeMenu();return true;}
            if(e.keyCode==KeyCode.G)return BeginWorkflowTransform(0,e.mousePosition);
            if(e.keyCode==KeyCode.R)return BeginWorkflowTransform(1,e.mousePosition);
            if(e.keyCode==KeyCode.S)return BeginWorkflowTransform(2,e.mousePosition);
            if(e.keyCode==KeyCode.Delete||e.keyCode==KeyCode.Backspace){DeleteViewportRail();return true;}
            if(e.keyCode==KeyCode.W||e.keyCode==KeyCode.V){tool=0;railCurveTool=false;return true;}
            if(e.keyCode==KeyCode.Insert){InsertSelectedRail();return true;}
            if(e.keyCode==KeyCode.PageUp){StepRailNode(-1);return true;}
            if(e.keyCode==KeyCode.PageDown){StepRailNode(1);return true;}
            return false;
        }
        void BeginViewportNote(Note hit,bool tail,Vector2 mouse)
        {
            Stop();
            tail&=CanResizeNoteTail(hit);
            viewportNoteDrag=true;viewportNoteChanged=false;viewportNoteTail=tail;viewportDragMouse=mouse;
            viewportNoteId=hit.Id;viewportNoteStart=hit.Time;
            viewportNoteTarget=tail?doc.NoteEnd(hit):hit.Time;
            viewportNoteGrabOffset=(Vector2)chartScene.Project(chartScene.TrackPosition(viewportNoteTarget/1000),sceneCanvas)-mouse;
            GUIUtility.hotControl=scenePointerControl;
            viewportNoteTimes.Clear();foreach(var note in doc.Notes.Where(n=>selected.Contains(n.Id)))viewportNoteTimes[note.Id]=note.Time;
        }
        bool DragViewportNote(Rect canvas)
        {
            var e=Event.current;
            if(e.type==EventType.MouseDrag&&e.button==0&&viewportNoteDrag)
            {
                if(!viewportNoteChanged&&Vector2.Distance(viewportDragMouse,e.mousePosition)>3)
                {Stop();PushUndo();viewportNoteChanged=true;chartScene.LockView=true;}
                var note=doc.Notes.FirstOrDefault(n=>n.Id==viewportNoteId);
                if(viewportNoteChanged&&note!=null&&chartScene.PickTime(e.mousePosition+viewportNoteGrabOffset,
                    canvas,cursor,8000,out double time,out _,viewportNoteTail?48:28,
                    viewportNoteTail?note.Time:0,doc.Length,viewportNoteTarget))
                {
                    time=Snap(time);
                    if(viewportNoteTail)
                    {
                        note.Duration=NotePlacement.Duration(doc,note,time,snap?GridBeatStep:1.0/192);
                        viewportNoteTarget=doc.NoteEnd(note);
                    }
                    else
                    {
                        ChartEditing.DragNoteGroup(doc.Notes,viewportNoteTimes,viewportNoteStart,time);
                        viewportNoteTarget=note.Time;
                    }
                    chartScene.PreviewNoteTimes();dirty=true;
                }
                e.Use();return true;
            }
            if(e.type==EventType.MouseUp&&e.button==0&&viewportNoteDrag)
            {
                if(GUIUtility.hotControl==scenePointerControl)GUIUtility.hotControl=0;
                viewportNoteDrag=false;chartScene.LockView=false;if(viewportNoteChanged)
                {
                    SeparateSlidePairs(doc.Notes.Where(n=>selected.Contains(n.Id)));
                    foreach(var note in doc.Notes.Where(n=>selected.Contains(n.Id)))doc.Length=Math.Max(doc.Length,doc.NoteEnd(note)+1000);
                    SetDirty(true);
                }
                viewportNoteChanged=false;e.Use();return true;
            }
            return false;
        }
    }
}
