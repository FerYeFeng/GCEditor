using System;
using System.Collections.Generic;
using System.Linq;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    public sealed partial class GCEditorScene
    {
        readonly HashSet<int> stageSelected=new HashSet<int>();
        readonly List<StageDocument.Prop> stageClipboard=new List<StageDocument.Prop>();
        readonly HashSet<int> collapsedStage=new HashSet<int>();
        readonly Dictionary<int,Vector3> gizmoStarts=new Dictionary<int,Vector3>();
        readonly Dictionary<int,Vector3> gizmoOriginals=new Dictionary<int,Vector3>();
        readonly Dictionary<int,Vector3> gizmoPositionStarts=new Dictionary<int,Vector3>(),gizmoWorldStarts=new Dictionary<int,Vector3>();
        bool sceneLocal,sceneSnap,modelAutoKey,individualOrigins;
        Vector3 batchRotation=new Vector3(0,90,0);
        bool modelMarquee;
        Vector2 modelMarqueeStart,modelMarqueeEnd;
        float moveStep=1,rotateStep=15,scaleStep=.1f;
        Vector3 gizmoWorldAxis,gizmoWorldDelta,gizmoPivot;
        float gizmoAmount;
        Vector2 gizmoMouseStart;
        bool modelGizmoChanged;
        bool workflowTransform;
        int workflowAxis=-1,workflowOperation;
        string workflowNumber="";
        Vector2 workflowMouse;
        readonly Dictionary<int,Vector3> workflowRailBends=new Dictionary<int,Vector3>(),workflowRailOffsets=new Dictionary<int,Vector3>();
        bool BeginWorkflowTransform(int operation,Vector2 mouse)
        {
            if(!sceneCanvas.Contains(mouse)||chartScene?.Camera==null||gizmoDocument!=null||railViewportDrag||
                placedNote!=null||viewportNoteDrag)return false;
            if(editRail&&!railFreeMove&&operation!=0)
            {status="等速转向请拖动球面手柄；整体旋转或缩放请先切换自由变速。";return true;}
            if(editModels&&stageSelection>=0)
            {
                sceneTool=operation;gizmoAxis=3;BeginModelGizmo(mouse);
            }
            else if(editRail&&railSelection>=0&&railSelection<doc.Rail.Count)
            {BeginRailMove(mouse,-1);if(!railViewportDrag)return false;}
            else return false;
            workflowTransform=true;workflowOperation=operation;workflowAxis=-1;workflowNumber="";workflowMouse=mouse;
            workflowRailBends.Clear();workflowRailOffsets.Clear();
            if(editRail)
            {
                Vector3 min=railMoveStarts.Values.First(),max=min;
                foreach(var item in railMoveStarts)
                {
                    min=Vector3.Min(min,item.Value);max=Vector3.Max(max,item.Value);
                    workflowRailBends[item.Key]=ChartEditing.RailWorld(doc.Rail[item.Key].CurveBend);
                    workflowRailOffsets[item.Key]=ChartEditing.RailWorld(doc.Rail[item.Key].CurveOffset);
                }
                if(operation!=0)railDragStart=(min+max)*.5f;
            }
            GUI.FocusControl(null);GUIUtility.hotControl=scenePointerControl;return true;
        }
        bool WorkflowTransformKey(Event e)
        {
            if(!workflowTransform)return false;
            if(e.keyCode==KeyCode.Escape){FinishWorkflowTransform(true);return true;}
            if(e.keyCode==KeyCode.Return||e.keyCode==KeyCode.KeypadEnter){FinishWorkflowTransform(false);return true;}
            int axis=e.keyCode==KeyCode.X?0:e.keyCode==KeyCode.Y?1:e.keyCode==KeyCode.Z?2:-1;
            if(axis>=0){workflowAxis=workflowAxis==axis?-1:axis;ApplyWorkflowTransform(e);return true;}
            if(e.keyCode==KeyCode.Backspace)
            {if(workflowNumber.Length>0)workflowNumber=workflowNumber.Substring(0,workflowNumber.Length-1);}
            else if(char.IsDigit(e.character)||e.character=='-'||e.character=='.')workflowNumber+=e.character;
            ApplyWorkflowTransform(e);return true;
        }
        void ApplyWorkflowTransform(Event e)
        {
            bool numeric=double.TryParse(workflowNumber,System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,out double number)&&!double.IsNaN(number)&&!double.IsInfinity(number);
            if(workflowNumber.Length>0&&!numeric)return;
            number=Math.Max(-100000,Math.Min(100000,number));
            Vector2 mouse=workflowMouse;
            if(editModels&&gizmoDocument!=null)
            {
                gizmoAxis=workflowAxis<0?3:workflowAxis;
                gizmoWorldAxis=workflowAxis<0?chartScene.Camera.transform.forward:SceneAxis(workflowAxis);
                if(numeric)
                {
                    if(!modelGizmoChanged){PushUndo();modelGizmoChanged=true;}
                    if(sceneTool==0)gizmoWorldDelta=(workflowAxis<0?chartScene.Camera.transform.right:gizmoWorldAxis)*(float)number;
                    else gizmoAmount=(float)(sceneTool==2?number-1:number);
                    ApplyGizmoPreview();
                }
                else
                {
                    if(e.shift)mouse=gizmoMouseStart+(mouse-gizmoMouseStart)*.1f;
                    DragModelGizmo(mouse,sceneCanvas,sceneSnap||e.control||e.command);
                }
            }
            else if(editRail&&railViewportDrag)
            {
                railDragAxis=workflowAxis;
                railDragAxisWorld=workflowAxis==0?Vector3.right:workflowAxis==1?Vector3.up:Vector3.back;
                if(numeric||workflowOperation!=0)
                {
                    if(!numeric&&Vector2.Distance(mouse,viewportDragMouse)<3&&!railViewportChanged)return;
                    if(!railViewportChanged){Stop();PushUndo();railViewportChanged=true;chartScene.LockView=true;}
                    var delta=(workflowAxis<0?chartScene.Camera.transform.right:railDragAxisWorld)*(float)number;
                    if(railDistanceDrag&&workflowOperation==0)
                    {PreviewRailDistance(railDragStart+delta);return;}
                    float amount=(float)number;
                    Vector3 axis=workflowAxis<0?chartScene.Camera.transform.forward:railDragAxisWorld;
                    if(!numeric)
                    {
                        Vector2 start=viewportDragMouse-(Vector2)chartScene.Project(railDragStart,sceneCanvas);
                        Vector2 end=mouse-(Vector2)chartScene.Project(railDragStart,sceneCanvas);
                        amount=workflowOperation==1?
                            (start.magnitude>8&&end.magnitude>8?Vector2.SignedAngle(start,end):mouse.x-viewportDragMouse.x):
                            (mouse.x-viewportDragMouse.x)*.01f;
                        if(workflowOperation==1&&Vector3.Dot(axis,chartScene.Camera.transform.forward)>0)amount=-amount;
                        if(e.shift)amount*=.1f;
                        if(e.control||e.command)
                            amount=Mathf.Round(amount/(workflowOperation==1?rotateStep:scaleStep))*(workflowOperation==1?rotateStep:scaleStep);
                        if(workflowOperation==2)amount+=1;
                    }
                    foreach(var item in railMoveStarts)
                    {
                        Vector3 target=item.Value;
                        if(workflowOperation==0)target+=delta;
                        else
                        {
                            Vector3 offset=target-railDragStart;
                            offset=WorkflowRailOffset(offset,axis,amount);
                            target=railDragStart+offset;
                        }
                        var point=doc.Rail[item.Key];point.Position=ChartEditing.RailWorld(target);
                        if(workflowOperation!=0)
                        {
                            point.CurveBend=ChartEditing.RailWorld(WorkflowRailOffset(workflowRailBends[item.Key],axis,amount));
                            point.CurveOffset=ChartEditing.RailWorld(WorkflowRailOffset(workflowRailOffsets[item.Key],axis,amount));
                        }
                        if(ChartEditing.RailKey(point))point.EditorKey=true;
                        if(!point.SpeedSample||item.Key==railSelection)point.SpeedSample=false;
                        chartScene.PreviewRail(item.Key,point.Position);
                    }
                    ChartEditing.RefreshRailCurves(doc.Rail);
                    for(int i=0;i<doc.Rail.Count;i++)
                        if(doc.Rail[i].CurveSample)chartScene.PreviewRail(i,doc.Rail[i].Position);
                    dirty=true;
                }
                else
                {
                    if(railDistanceDrag)railSphereAxis=workflowAxis;
                    var original=e.type;var originalMouse=e.mousePosition;int button=e.button;
                    e.type=EventType.MouseDrag;e.button=0;e.mousePosition=mouse;
                    try{HandleRailViewport(sceneCanvas);}
                    finally{e.type=original;e.button=button;e.mousePosition=originalMouse;}
                }
            }
        }
        Vector3 WorkflowRailOffset(Vector3 offset,Vector3 axis,float amount)
        {
            if(workflowOperation==1)return Quaternion.AngleAxis(amount,axis)*offset;
            return workflowAxis<0?offset*amount:offset+axis*Vector3.Dot(offset,axis)*(amount-1);
        }
        void FinishWorkflowTransform(bool cancel)
        {
            bool changed=editModels?modelGizmoChanged:railViewportChanged;
            workflowTransform=false;
            if(cancel)
            {
                gizmoDocument=null;gizmoStarts.Clear();railViewportDrag=false;railMoveStarts.Clear();
                modelGizmoChanged=railViewportChanged=false;
                railDistanceDrag=false;railDistanceBasis=null;
                chartScene.LockView=false;GUIUtility.hotControl=0;
                if(changed)UndoEdit();return;
            }
            if(editModels)
            {
                if(changed)CommitModelGizmo();
                else {gizmoDocument=null;gizmoStarts.Clear();}
            }
            else FinishRailMove();
            chartScene.LockView=false;GUIUtility.hotControl=0;
        }
        bool HandleWorkflowTransform(Rect canvas)
        {
            if(!workflowTransform)return false;
            var e=Event.current;
            if(e.type==EventType.MouseDown)
            {if(e.button==0||e.button==1)FinishWorkflowTransform(e.button==1);e.Use();return true;}
            if(e.type==EventType.MouseMove||e.type==EventType.MouseDrag)
            {workflowMouse=e.mousePosition;ApplyWorkflowTransform(e);e.Use();}
            if(e.type==EventType.Repaint)
            {
                if(editRail&&railDistanceDrag)
                {
                    GUI.BeginClip(canvas);OverlayDraw.BeginGUI();
                    DrawRailDistanceCircle(canvas);
                    OverlayDraw.EndGUI();GUI.EndClip();
                }
                string operation=workflowOperation==0?"移动":workflowOperation==1?"旋转":"缩放";
                GUI.Label(new Rect(canvas.x+12,canvas.y+12,Math.Min(360,canvas.width-24),24),
                    operation+"  "+(workflowAxis<0?"自由":new[]{"X","Y","Z"}[workflowAxis])+
                    (workflowNumber.Length>0?"  "+workflowNumber:""),UiStyles.boldLabel);
            }
            if(e.isMouse||e.type==EventType.ScrollWheel)e.Use();
            return true;
        }
        void SelectStage(int index,bool additive=false,bool range=false,bool reveal=true)
        {
            musicNoteFocus=false;
            if(!reveal)stageReveal=-1;
            if(!additive&&!range)stageSelected.Clear();
            if(index<0){stageSelection=-1;chartScene?.SelectModels(stageSelected);return;}
            if(range&&stageSelection>=0)
            {
                int first=stageRows.FindIndex(r=>r.index==stageSelection),last=stageRows.FindIndex(r=>r.index==index);
                if(first>=0&&last>=0)
                    for(int row=Math.Min(first,last);row<=Math.Max(first,last);row++)stageSelected.Add(stageRows[row].index);
                else stageSelected.Add(index);
            }
            else if(additive&&stageSelected.Contains(index))stageSelected.Remove(index);
            else stageSelected.Add(index);
            stageSelection=stageSelected.Contains(index)?index:stageSelected.DefaultIfEmpty(-1).Last();
            selected.Clear();stageKey=-1;editModels=true;editEffects=editRail=editCamera=editSky=false;tab=4;
            showInspector=true;showEventTimeline=true;timelineMode=1;
            chartScene?.SelectModels(stageSelected);
            if(reveal)RevealStageInHierarchy();
        }
        int[] SelectedStageIndices(StageDocument scene)
        {
            stageSelected.RemoveWhere(i=>i<0||i>=scene.Props.Count);
            if(stageSelected.Count==0&&stageSelection>=0&&stageSelection<scene.Props.Count)stageSelected.Add(stageSelection);
            return stageSelected.OrderBy(i=>i).ToArray();
        }
        void CopyStageSelection()
        {
            var scene=StageDocument.Read(doc);int[] indices=SelectedStageIndices(scene);
            stageClipboard.Clear();
            foreach(int index in indices)
            {
                var clone=scene.Props[index].Clone();
                clone.Parent=Array.IndexOf(indices,clone.Parent);
                stageClipboard.Add(clone);
            }
            status="已复制 "+stageClipboard.Count+" 个背景物件";
        }
        void PasteStageSelection()
        {
            if(stageClipboard.Count==0)return;
            var scene=StageDocument.Read(doc);
            EditStage(scene,()=>{
                int first=scene.Props.Count;stageSelected.Clear();
                foreach(var source in stageClipboard)
                {
                    var clone=source.Clone();
                    clone.Parent=clone.Parent<0?-1:first+clone.Parent;
                    scene.Props.Add(clone);stageSelected.Add(scene.Props.Count-1);
                }
                stageSelection=scene.Props.Count-1;stageKey=-1;
            });
            RevealStageInHierarchy();
        }
        void DuplicateStageSelection(){CopyStageSelection();PasteStageSelection();}
        void DeleteStageSelection()
        {
            var scene=StageDocument.Read(doc);int[] indices=SelectedStageIndices(scene);
            if(indices.Length==0)return;
            EditStage(scene,()=>{
                foreach(int i in indices.Reverse())scene.Remove(i);
                hiddenStage.Clear();isolatedStage.Clear();stageSelected.Clear();stageSelection=-1;stageKey=-1;
            });
        }
        bool ModelShortcuts(Event e,bool ctrl)
        {
            if(ctrl)
            {
                if(e.shift&&e.keyCode==KeyCode.F)return false;
                if(e.shift&&e.keyCode==KeyCode.A){SelectStage(-1);return true;}
                switch(e.keyCode)
                {
                    case KeyCode.D:DuplicateStageSelection();return true;
                    case KeyCode.C:CopyStageSelection();return true;
                    case KeyCode.V:PasteStageSelection();return true;
                    case KeyCode.X:CopyStageSelection();DeleteStageSelection();return true;
                    case KeyCode.A:
                        var scene=StageDocument.Read(doc);stageSelected.Clear();
                        for(int i=0;i<scene.Props.Count;i++)stageSelected.Add(i);
                        stageSelection=stageSelected.DefaultIfEmpty(-1).First();return true;
                    case KeyCode.F:FrameStage();return true;
                }
                return false;
            }
            if(gizmoDocument!=null&&e.keyCode==KeyCode.Escape)
            {
                gizmoDocument=null;gizmoStarts.Clear();GUIUtility.hotControl=0;if(modelGizmoChanged)UndoEdit();return true;
            }
            if(modelMarquee&&e.keyCode==KeyCode.Escape){modelMarquee=false;GUIUtility.hotControl=0;return true;}
            switch(e.keyCode)
            {
                case KeyCode.UpArrow:return NavigateStage(-1,e.shift);
                case KeyCode.DownArrow:return NavigateStage(1,e.shift);
                case KeyCode.Q:sceneTool=3;return true;
                case KeyCode.W:sceneTool=0;return true;
                case KeyCode.E:sceneTool=1;return true;
                case KeyCode.G:return BeginWorkflowTransform(0,e.mousePosition);
                case KeyCode.R:return BeginWorkflowTransform(1,e.mousePosition);
                case KeyCode.S:return BeginWorkflowTransform(2,e.mousePosition);
                case KeyCode.F:FrameStage();return true;
                case KeyCode.H:if(e.shift)RevealStage();else HideStageSelection();return true;
                case KeyCode.Delete:case KeyCode.Backspace:DeleteStageSelection();return true;
            }
            return false;
        }
        void DrawSceneToolbar(Rect area)
        {
            GUILayout.BeginArea(area);
            using(new GUILayout.HorizontalScope(UiStyles.toolbar))
            {
                int mode=GUILayout.Toolbar(sceneTool==3?0:sceneTool+1,new[]{
                    ToolIcon("ViewToolOrbit","浏览 (Q)"),ToolIcon("MoveTool","移动 (G / W)"),ToolIcon("RotateTool","旋转 (R / E)"),ToolIcon("ScaleTool","缩放 (S)")},
                    UiStyles.toolbarButton,GUILayout.Width(116));
                sceneTool=mode==0?3:mode-1;
                using(new UiDraw.DisabledScope(sceneTool==2))
                {
                    bool local=ScenePicking.LocalGizmoAxes(sceneTool,sceneLocal);
                    if(area.width>420)
                    {
                        int space=GUILayout.Toolbar(local?1:0,new[]{
                            new GUIContent("世界"),new GUIContent("局部","缩放手柄沿物体局部轴显示")},
                            UiStyles.toolbarButton,GUILayout.Width(84));
                        if(sceneTool!=2)sceneLocal=space==1;
                    }
                    else
                    {
                        bool space=GUILayout.Toggle(local,"局部",UiStyles.toolbarButton,GUILayout.Width(42));
                        if(sceneTool!=2)sceneLocal=space;
                    }
                }
                sceneSnap=GUILayout.Toggle(sceneSnap,new GUIContent("吸附","按增量吸附；拖动时也可按住 Ctrl"),UiStyles.toolbarButton,GUILayout.Width(42));
                if(area.width>640)individualOrigins=GUILayout.Toolbar(individualOrigins?1:0,new[]{"中心","各自"},UiStyles.toolbarButton,GUILayout.Width(84))==1;
                GUILayout.FlexibleSpace();
                if(area.width>520)GUILayout.Label("已选 "+stageSelected.Count,UiStyles.miniLabel,GUILayout.Width(60));
                if(GUILayout.Button("定位",UiStyles.toolbarButton,GUILayout.Width(42)))FrameStage();
                if(area.width>420)showHierarchy=GUILayout.Toggle(showHierarchy,"层级",UiStyles.toolbarButton,GUILayout.Width(42));
            }
            GUILayout.EndArea();
        }
        Vector3 SceneAxis(int index)
        {
            var transform=chartScene.PropTransform(stageSelection);
            return ScenePicking.GizmoAxis(index,ScenePicking.LocalGizmoAxes(sceneTool,sceneLocal)&&transform,
                transform&&transform.parent?transform.parent.localToWorldMatrix:Matrix4x4.identity,
                transform?transform.localRotation:Quaternion.identity);
        }
        void BeginModelGizmo(Vector2 mouse)
        {
            if(modelAutoKey)EnableAnimationPreview();
            animationClock.Playing=false;
            Stop();gizmoDocument=StageDocument.Read(doc);modelGizmoChanged=false;
            gizmoStarts.Clear();gizmoOriginals.Clear();
            gizmoPositionStarts.Clear();gizmoWorldStarts.Clear();
            var selection=new HashSet<int>(SelectedStageIndices(gizmoDocument));
            foreach(int index in selection)
            {
                int parent=gizmoDocument.Props[index].Parent;
                var ancestors=new HashSet<int>();
                bool inherited=false;
                while(parent>=0&&parent<gizmoDocument.Props.Count&&ancestors.Add(parent))
                {
                    if(selection.Contains(parent)){inherited=true;break;}
                    parent=gizmoDocument.Props[parent].Parent;
                }
                if(inherited)continue;
                var value=gizmoDocument.Props[index].Vector(sceneTool==0?11:sceneTool==1?35:23);
                gizmoOriginals[index]=value;
                if(sceneTool==2&&value==Vector3.zero)value=Vector3.one;
                gizmoStarts[index]=value;
                gizmoPositionStarts[index]=gizmoDocument.Props[index].Vector(11);
                gizmoWorldStarts[index]=chartScene.PropTransform(index).position;
            }
            gizmoPivot=ModelHandleCenter();
            gizmoWorldAxis=gizmoAxis<3?SceneAxis(gizmoAxis):chartScene.Camera.transform.forward;
            gizmoWorldDelta=Vector3.zero;gizmoAmount=0;gizmoMouseStart=mouse;
        }
        void DragModelGizmo(Vector2 mouse,Rect canvas,bool snapNow)
        {
            if(!modelGizmoChanged)
            {
                if(Vector2.Distance(mouse,gizmoMouseStart)<3)return;
                PushUndo();modelGizmoChanged=true;
            }
            Vector3 projected=chartScene.Project(gizmoPivot,canvas);
            Vector2 screenAxis=(Vector2)(chartScene.Project(gizmoPivot+gizmoWorldAxis,canvas)-projected);
            Vector2 delta=mouse-gizmoMouseStart;
            if(sceneTool==0)
            {
                if(gizmoAxis<3)
                {
                    float distance=Vector2.Dot(delta,screenAxis.normalized)/Mathf.Max(.001f,screenAxis.magnitude);
                    if(snapNow)distance=Mathf.Round(distance/moveStep)*moveStep;
                    gizmoWorldDelta=gizmoWorldAxis*distance;
                }
                else
                {
                    Ray start=chartScene.ScreenRay(gizmoMouseStart,canvas),end=chartScene.ScreenRay(mouse,canvas);
                    var plane=new Plane(chartScene.Camera.transform.forward,gizmoPivot);
                    if(plane.Raycast(start,out float a)&&plane.Raycast(end,out float b))
                        gizmoWorldDelta=end.GetPoint(b)-start.GetPoint(a);
                    if(snapNow)for(int i=0;i<3;i++)gizmoWorldDelta[i]=Mathf.Round(gizmoWorldDelta[i]/moveStep)*moveStep;
                }
            }
            else if(sceneTool==1)
            {
                Vector2 from=gizmoMouseStart-(Vector2)projected,to=mouse-(Vector2)projected;
                gizmoAmount=from.magnitude>8&&to.magnitude>8?Vector2.SignedAngle(from,to):delta.x;
                if(Vector3.Dot(gizmoWorldAxis,chartScene.Camera.transform.forward)>0)gizmoAmount=-gizmoAmount;
                if(snapNow)gizmoAmount=Mathf.Round(gizmoAmount/rotateStep)*rotateStep;
            }
            else
            {
                gizmoAmount=gizmoAxis<3?Vector2.Dot(delta,screenAxis.normalized)*.01f:delta.x*.01f;
                if(snapNow)gizmoAmount=Mathf.Round(gizmoAmount/scaleStep)*scaleStep;
            }
            ApplyGizmoPreview();
        }
        void ApplyModelGizmo()
        {
            if(gizmoDocument==null)return;
            foreach(var pair in gizmoStarts)
            {
                int index=pair.Key;var prop=gizmoDocument.Props[index];Vector3 value=pair.Value;
                if(sceneTool==0)value+=chartScene.WorldToBaseDelta(index,gizmoWorldDelta);
                else if(sceneTool==1)value=chartScene.RotateBase(index,value,gizmoWorldAxis,gizmoAmount);
                else if(gizmoAxis<3)value[gizmoAxis]*=1+gizmoAmount;
                else value*=1+gizmoAmount;
                prop.Vector(sceneTool==0?11:sceneTool==1?35:23,value);
                if(sceneTool!=0&&!individualOrigins)
                {
                    Vector3 world=gizmoWorldStarts[index],offset=world-gizmoPivot;
                    if(sceneTool==1)offset=Quaternion.AngleAxis(gizmoAmount,gizmoWorldAxis)*offset;
                    else if(gizmoAxis<3)offset+=gizmoWorldAxis*Vector3.Dot(offset,gizmoWorldAxis)*gizmoAmount;
                    else offset*=1+gizmoAmount;
                    prop.Vector(11,gizmoPositionStarts[index]+chartScene.WorldToBaseDelta(index,gizmoPivot+offset-world));
                }
            }
            // Apply the whole selection after calculating every value, so parent previews
            // cannot change a later object's world-to-local conversion during the same drag.
            foreach(var pair in gizmoStarts)
                chartScene.PreviewBase(pair.Key,gizmoDocument.Props[pair.Key],ModelSampleTime);
        }
        void CommitModelGizmo()
        {
            if(gizmoDocument==null)return;
            if(!modelGizmoChanged)
            {
                gizmoDocument=null;gizmoStarts.Clear();
                if(chartScene.PickStages(gizmoMouseStart,sceneCanvas).Length>1)
                    SelectStage(CycleStage(gizmoMouseStart,sceneCanvas));
                return;
            }
                foreach(var pair in gizmoStarts)
                {
                    int index=pair.Key,channel=sceneTool==0?1:sceneTool==1?3:2,offset=sceneTool==0?11:sceneTool==1?35:23;
                    var prop=gizmoDocument.Props[index];Vector3 changed=prop.Vector(offset);
                    var selectedKey=SelectedModelEditKey(prop,index,channel);
                    if(!modelAutoKey&&selectedKey==null)
                    {
                        if(showEventTimeline)
                        {
                            prop.Vector(offset,gizmoOriginals[index]);
                            if(sceneTool!=0)prop.Vector(11,gizmoPositionStarts[index]);
                        }
                        continue;
                    }
                    Vector3 animated=modelAutoKey?chartScene.MotionValue(index,channel-1,ModelSampleTime):ModelKeyVector(selectedKey);
                    Vector3 value=animated+changed-pair.Value;
                    if(channel==3)value=chartScene.RotationKey(pair.Value,changed,animated);
                    if(channel==2)
                        for(int i=0;i<3;i++)value[i]=Mathf.Abs(pair.Value[i])<.000001f?changed[i]*animated[i]:changed[i]/pair.Value[i]*animated[i];
                    prop.Vector(offset,gizmoOriginals[index]);
                    if((value-animated).sqrMagnitude>.0000001f)
                    {
                        var key=modelAutoKey?StageDocument.Key(channel,AnimationKeyTime,prop):selectedKey;
                        ChartDocument.PutF(key,6,value.x);ChartDocument.PutF(key,10,value.y);ChartDocument.PutF(key,14,value.z);
                        int keyIndex=StageDocument.UpsertKey(prop,channel,key);
                        if(index==stageSelection){stageChannel=channel;stageKey=keyIndex;}
                    }
                    if(sceneTool!=0)
                    {
                        Vector3 position=prop.Vector(11),originalPosition=gizmoPositionStarts[index];
                        var selectedPosition=SelectedModelEditKey(prop,index,1);
                        if((position-originalPosition).sqrMagnitude>.0000001f&&(modelAutoKey||selectedPosition!=null))
                        {
                            Vector3 animatedPosition=modelAutoKey?chartScene.MotionValue(index,0,ModelSampleTime):ModelKeyVector(selectedPosition);
                            var positionKey=modelAutoKey?StageDocument.Key(1,AnimationKeyTime,prop):selectedPosition;
                            Vector3 target=animatedPosition+position-originalPosition;
                            ChartDocument.PutF(positionKey,6,target.x);ChartDocument.PutF(positionKey,10,target.y);ChartDocument.PutF(positionKey,14,target.z);
                            StageDocument.UpsertKey(prop,1,positionKey);
                        }
                        if(showEventTimeline||modelAutoKey||selectedPosition!=null)prop.Vector(11,originalPosition);
                    }
                }
            gizmoDocument.Save(doc);SetDirty(true);chartScene.RefreshStage(gizmoDocument,doc,previewRevision);
            gizmoDocument=null;gizmoStarts.Clear();
        }
        void DrawTransformHandles(Rect canvas)
        {
            if(gizmoDocument==null)gizmoAxis=-1;
            var transform=chartScene.PropTransform(stageSelection);
            if(!transform)return;
            Vector3 center=ModelHandleCenter();
            Vector3 origin=chartScene.Project(center,canvas);
            if(origin.z<=chartScene.Camera.nearClipPlane*2||!canvas.Contains(origin))return;
            var e=Event.current;Vector2 mouse=e.mousePosition;float nearest=9;
            var colors=new[]{new Color(1,.3f,.3f),new Color(.3f,1,.4f),new Color(.3f,.65f,1)};
            GUI.BeginClip(canvas);OverlayDraw.BeginGUI();
            for(int i=0;i<3;i++)
            {
                Vector3 axis=SceneAxis(i);
                Vector2 vector=(Vector2)(chartScene.Project(center+axis,canvas)-origin);
                if(vector.sqrMagnitude<.001f&&sceneTool!=1)continue;
                OverlayDraw.color=gizmoAxis==i?Color.yellow:colors[i];
                if(sceneTool==1)
                {
                    Vector3 reference=Mathf.Abs(Vector3.Dot(axis,Vector3.up))>.9f?Vector3.right:Vector3.up;
                    Vector3 a=Vector3.Cross(axis,reference).normalized,b=Vector3.Cross(axis,a).normalized;
                    float units=Mathf.Min(origin.z*.35f,70/Mathf.Max(.01f,((Vector2)(chartScene.Project(center+chartScene.Camera.transform.right,canvas)-origin)).magnitude));
                    Vector3 previous=chartScene.Project(center+a*units,canvas);
                    for(int segment=1;segment<=64;segment++)
                    {
                        float angle=segment*Mathf.PI/32;
                        Vector3 point=chartScene.Project(center+(a*Mathf.Cos(angle)+b*Mathf.Sin(angle))*units,canvas);
                        if(previous.z>0&&point.z>0)
                        {
                            OverlayDraw.DrawAAPolyLine(2,previous-(Vector3)canvas.position,point-(Vector3)canvas.position);
                            float distance=HitGeometry.DistancePointLine(mouse,previous,point);
                            if(gizmoDocument==null&&canvas.Contains(mouse)&&distance<nearest){nearest=distance;gizmoAxis=i;}
                        }
                        previous=point;
                    }
                }
                else
                {
                    Vector2 direction=vector.normalized,end=(Vector2)origin+direction*72;
                    OverlayDraw.DrawAAPolyLine(3,origin-(Vector3)canvas.position,(Vector3)(end-canvas.position));
                    if(sceneTool==2)OverlayDraw.DrawSolidRectangleWithOutline(new Rect(end.x-canvas.x-4,end.y-canvas.y-4,8,8),OverlayDraw.color,Color.black);
                    else
                    {
                        Vector2 perpendicular=new Vector2(-direction.y,direction.x);
                        OverlayDraw.DrawAAPolyLine(3,(Vector3)(end-direction*10+perpendicular*5-canvas.position),(Vector3)(end-canvas.position),(Vector3)(end-direction*10-perpendicular*5-canvas.position));
                    }
                    GUI.Label(new Rect(end.x-canvas.x+5,end.y-canvas.y-10,18,20),new[]{"X","Y","Z"}[i]);
                    float distance=HitGeometry.DistancePointLine(mouse,origin,end);
                    if(gizmoDocument==null&&canvas.Contains(mouse)&&distance<nearest){nearest=distance;gizmoAxis=i;}
                }
            }
            if(sceneTool!=1)
            {
                Rect centerHandle=new Rect(origin.x-canvas.x-5,origin.y-canvas.y-5,10,10);
                OverlayDraw.PointHandle((Vector2)origin-canvas.position,Color.white,gizmoAxis==3,false);
                if(gizmoDocument==null&&centerHandle.Contains(mouse-canvas.position))gizmoAxis=3;
            }
            OverlayDraw.EndGUI();GUI.EndClip();
        }
        Vector3 ModelHandleCenter()
        {
            Bounds? bounds=null;
            foreach(int index in stageSelected)
            {
                var item=chartScene.PropBounds(index);
                if(!item.HasValue)continue;
                if(!bounds.HasValue)bounds=item;
                else {var combined=bounds.Value;combined.Encapsulate(item.Value);bounds=combined;}
            }
            return bounds?.center??chartScene.PropTransform(stageSelection).position;
        }
        void DrawBatchModelTools(StageDocument scene)
        {
            if(stageSelected.Count<2)return;
            GUILayout.Label("批量操作 · "+stageSelected.Count+" 个物体",UiStyles.boldLabel);
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("隐藏选中"))HideStageSelection();
                if(GUILayout.Button("仅显示选中"))IsolateStageSelection();
                if(GUILayout.Button("全部显示"))RevealStage();
            }
            batchRotation=UiLayout.Vector3Field("旋转增量",batchRotation);
            individualOrigins=UiLayout.Popup("旋转中心",individualOrigins?1:0,new[]{"选中物体中心","各自中心"})==1;
            if(GUILayout.Button("旋转选中物体"))
            {
                sceneTool=1;gizmoAxis=0;BeginModelGizmo(Vector2.zero);
                PushUndo();modelGizmoChanged=true;
                var originalPositions=new Dictionary<int,Vector3>(gizmoPositionStarts);
                // Compose each axis in world space so shared-center rotation also moves the objects.
                foreach(var axis in new[]{0,1,2})
                {
                    gizmoWorldAxis=axis==0?Vector3.right:axis==1?Vector3.up:Vector3.back;
                    gizmoAmount=batchRotation[axis];ApplyModelGizmo();
                    foreach(int index in gizmoStarts.Keys.ToArray())
                    {
                        gizmoStarts[index]=gizmoDocument.Props[index].Vector(35);
                        gizmoPositionStarts[index]=gizmoDocument.Props[index].Vector(11);
                        gizmoWorldStarts[index]=chartScene.PropTransform(index).position;
                    }
                }
                // Recording uses the original base values rather than the intermediate axis poses.
                foreach(int index in gizmoStarts.Keys.ToArray())gizmoStarts[index]=gizmoOriginals[index];
                foreach(var pair in originalPositions)gizmoPositionStarts[pair.Key]=pair.Value;
                CommitModelGizmo();
            }
        }
        Rect ModelMarqueeRect()=>Rect.MinMaxRect(Math.Min(modelMarqueeStart.x,modelMarqueeEnd.x),Math.Min(modelMarqueeStart.y,modelMarqueeEnd.y),
            Math.Max(modelMarqueeStart.x,modelMarqueeEnd.x),Math.Max(modelMarqueeStart.y,modelMarqueeEnd.y));
        void FinishModelMarquee(Rect canvas)
        {
            var rect=ModelMarqueeRect();modelMarquee=false;
            if(rect.width<3&&rect.height<3)return;
            var scene=ReadStageForUI();
            for(int i=0;i<scene.Props.Count;i++)
            {
                if(!StageMarqueeCandidate(scene,i))continue;
                if(hiddenStage.Contains(i)||isolatedStage.Count>0&&!isolatedStage.Contains(i))continue;
                var bounds=chartScene.PropBounds(i);if(!bounds.HasValue)continue;
                Vector2 min=new Vector2(float.MaxValue,float.MaxValue),max=new Vector2(float.MinValue,float.MinValue);
                bool projected=false;
                for(int corner=0;corner<8;corner++)
                {
                    var point=chartScene.Project(bounds.Value.center+Vector3.Scale(bounds.Value.extents,
                        new Vector3((corner&1)==0?-1:1,(corner&2)==0?-1:1,(corner&4)==0?-1:1)),canvas);
                    if(point.z<=chartScene.Camera.nearClipPlane)continue;
                    projected=true;min=Vector2.Min(min,point);max=Vector2.Max(max,point);
                }
                if(projected&&rect.Overlaps(Rect.MinMaxRect(min.x,min.y,max.x,max.y)))stageSelected.Add(i);
            }
            stageSelection=stageSelected.DefaultIfEmpty(-1).First();showInspector=true;showEventTimeline=true;
            RevealStageInHierarchy();
        }
        static bool StageMarqueeCandidate(StageDocument scene,int index)
            =>index>=0&&index<scene.Props.Count&&scene.Props[index].Model>=0&&scene.Props[index].Model<scene.Models.Count;
    }
}
