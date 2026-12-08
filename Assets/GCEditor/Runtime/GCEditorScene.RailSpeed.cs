using System;
using System.Collections.Generic;
using System.Linq;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    public sealed partial class GCEditorScene
    {
        bool railCurveTool,railCurveDragging,railCurveChanged;
        RailPoint railCurveStart,railCurveEnd;
        ChartDocument railCurveBasis;
        int railCurveFirst,railCurveLast;
        double railCurveLength;
        Vector3 railCurveHandleStart,railCurveInitialBend;
        Vector2 railCurveMouse;
        int railCurveHover=-1;
        bool railFreeMove,railDistanceDrag;
        int railDistancePivot=-1,railDistanceEnd=-1;
        List<RailPoint> railDistanceBasis;
        int railSphereAxis=-1;
        Vector2 railSphereCenter;
        float railSpherePixels;
        Vector3 railSphereRight,railSphereUp,railSphereForward,railSphereStart;
        Vector3 railMovePlaneNormal;
        bool PrepareRailDistanceMove()
        {
            int first=railMoveStarts.Keys.Min(),last=railMoveStarts.Keys.Max();
            int pivot=ChartEditing.NextRailKey(doc.Rail,first,-1);
            if(pivot<0)return false;
            Vector3 radius=ChartEditing.RailWorld(doc.Rail[last].Position-doc.Rail[pivot].Position);
            if(radius.sqrMagnitude<.000001f)return false;
            railDistancePivot=pivot;railDistanceEnd=last;
            railDistanceBasis=doc.CopyForEventEdit().Rail;
            var camera=chartScene.Camera.transform;
            var preferred=RailPlaneNormal;
            MovementPlaneGeometry.RailBasis(radius,preferred,out var planeRight,out var planeUp);
            railMovePlaneNormal=Vector3.Cross(planeRight,planeUp).normalized;
            railSphereRight=camera.right;railSphereUp=camera.up;railSphereForward=camera.forward;
            Vector3 center=ChartEditing.RailWorld(doc.Rail[pivot].Position);
            railSphereCenter=chartScene.Project(center,sceneCanvas);
            railSpherePixels=Mathf.Clamp(((Vector2)chartScene.Project(center+camera.right*radius.magnitude,sceneCanvas)-
                railSphereCenter).magnitude,24,2000);
            railSphereStart=ViewportInput.TrackballDirection(viewportDragMouse,railSphereCenter,railSpherePixels,
                railSphereRight,railSphereUp,railSphereForward);
            railDragStart=ChartEditing.RailWorld(doc.Rail[last].Position);
            return true;
        }
        void PreviewRailDistance(Vector3 worldTarget)
        {
            if(!ChartEditing.TurnRailFixedDistance(doc.Rail,railDistanceBasis,railDistancePivot,railDistanceEnd,
                ChartEditing.RailWorld(worldTarget)))return;
            for(int i=railDistancePivot;i<doc.Rail.Count;i++)chartScene.PreviewRail(i,doc.Rail[i].Position);
            dirty=true;
        }
        void DrawRailDistanceCircle(Rect canvas)
        {
            int first=railSelection,last=railSelection;
            if(!railDistanceDrag&&railRangeAnchor!=null)
            {
                int anchor=doc.Rail.IndexOf(railRangeAnchor);
                if(anchor>=0){first=Math.Min(anchor,railSelection);last=Math.Max(anchor,railSelection);}
            }
            int pivot=railDistanceDrag?railDistancePivot:
                first>0?ChartEditing.NextRailKey(doc.Rail,first,-1):-1;
            if(railFreeMove||pivot<0||railSelection<0)return;
            var basis=railDistanceDrag?railDistanceBasis:doc.Rail;
            int end=railDistanceDrag?railDistanceEnd:last;
            Vector3 center=ChartEditing.RailWorld(basis[pivot].Position),radial=ChartEditing.RailWorld(basis[end].Position)-center;
            if(radial.sqrMagnitude<.000001f)return;
            var preferred=RailPlaneNormal;
            MovementPlaneGeometry.RailBasis(radial,preferred,out var a,out var b);
            DrawPlaneDisc(canvas,center,a,b,radial.magnitude);
            float closest=7;
            Vector3 previous=chartScene.Project(center+a*radial.magnitude,canvas);
            for(int i=1;i<=64;i++)
            {
                float angle=i*Mathf.PI*2/64;
                Vector3 offset=(a*Mathf.Cos(angle)+b*Mathf.Sin(angle))*radial.magnitude;
                Vector3 point=chartScene.Project(center+offset,canvas);
                if(previous.z>chartScene.Camera.nearClipPlane&&point.z>chartScene.Camera.nearClipPlane)
                {
                    float distance=HitGeometry.DistancePointLine(Event.current.mousePosition,previous,point);
                    if(!railViewportDrag&&canvas.Contains(Event.current.mousePosition)&&distance<closest)
                    {closest=distance;railHandleHover=5;}
                }
                previous=point;
            }
        }
        ChartDocument railRecoveryDocument;
        List<RailPoint> railRecoveryPoints;
        void EnsureRailControls()
        {
            if(railRecoveryDocument==doc&&railRecoveryPoints==doc.Rail)return;
            ChartEditing.RecoverRailCurves(doc.Rail);
            railRecoveryDocument=doc;railRecoveryPoints=doc.Rail;
            NormalizeRailSelection();eventRevision=-1;
        }
        bool RailNodeVisible(RailPoint point)=>!point.CurveSample&&(!point.SpeedSample||showSpeedSamples);
        float RailListOffset(int index)
        {
            int row=0;
            for(int i=0;i<index&&i<doc.Rail.Count;i++)if(RailNodeVisible(doc.Rail[i]))row++;
            return Math.Max(0,row*26-52);
        }
        void NormalizeRailSelection()
        {
            railSelection=Math.Min(railSelection,doc.Rail.Count-1);
            if(railSelection>=0&&doc.Rail[railSelection].CurveSample)
            {
                int key=ChartEditing.NextRailKey(doc.Rail,railSelection,-1);
                railSelection=key>=0?key:ChartEditing.NextRailKey(doc.Rail,railSelection,1);
            }
            if(railRangeAnchor!=null&&!doc.Rail.Contains(railRangeAnchor))
            {railRangeAnchor=null;railSegmentSelected=railCurveTool=false;}
        }
        List<RailPoint> railRangeCache;
        RailPoint railRangeCachedAnchor;
        int railRangeCachedIndex=-1,railRangeCachedCount,railRangeCachedRevision=-1;
        bool RailRangeIncludes(int index)
        {
            if(railRangeCache!=doc.Rail||railRangeCachedAnchor!=railRangeAnchor||railRangeCachedCount!=doc.Rail.Count||railRangeCachedRevision!=previewRevision)
            {
                railRangeCache=doc.Rail;railRangeCachedAnchor=railRangeAnchor;
                railRangeCachedCount=doc.Rail.Count;railRangeCachedRevision=previewRevision;
                railRangeCachedIndex=railRangeAnchor==null?-1:doc.Rail.IndexOf(railRangeAnchor);
            }
            int anchor=railRangeCachedIndex;
            return anchor>=0&&railSelection>=0&&index>=Math.Min(anchor,railSelection)&&index<=Math.Max(anchor,railSelection);
        }
        void StepRailNode(int direction)
        {
            int index=railSelection<0?(direction>0?-1:doc.Rail.Count):railSelection;
            do{index+=direction;}while(index>=0&&index<doc.Rail.Count&&
                (doc.Rail[index].CurveSample||doc.Rail[index].SpeedSample&&!showSpeedSamples));
            if(index<0||index>=doc.Rail.Count)return;
            railSelection=index;railRangeAnchor=null;railSegmentSelected=railCurveTool=false;
            showInspector=true;tab=2;showRailGuides=true;
            railListScroll.y=RailListOffset(index);
            Seek(doc.Rail[index].Time);
        }
        void SelectRailSegment(int left)
        {
            int first=left,last=left+1;
            while(first>0&&!ChartEditing.RailKey(doc.Rail[first]))first--;
            while(last+1<doc.Rail.Count&&!ChartEditing.RailKey(doc.Rail[last]))last++;
            railRangeAnchor=doc.Rail[first];railSelection=last;
            railSegmentSelected=true;railCurveTool=doc.Rail[first].CurveSegment;showInspector=true;tab=2;tool=0;
            if(railCurveTool)railCurveBend=doc.Rail[first].CurveBend;
        }
        void InsertSelectedRail()
        {
            SpeedSelection(out int first,out int last);
            if(!ChartEditing.SpeedRange(doc.Rail,first,last))return;
            InsertViewportRail((doc.Rail[first].Time+doc.Rail[last].Time)*.5);
            railRangeAnchor=null;railSegmentSelected=railCurveTool=false;
        }
        void StraightenSelectedRail()
        {
            SpeedSelection(out int first,out int last);
            if(!ChartEditing.SpeedRange(doc.Rail,first,last))return;
            ApplyRailShape(first,last,Vector3.zero);railCurveTool=false;
        }
        void SmoothSelectedRail()
        {
            SpeedSelection(out int first,out int last);
            if(!ChartEditing.RailRange(doc.Rail,first,last))return;
            var start=doc.Rail[first];var end=doc.Rail[last];
            Run(()=>Change(()=>{
                ChartEditing.ShapeRail(doc.Rail,first,last,true);
                railRangeAnchor=start;railSelection=doc.Rail.IndexOf(end);railSegmentSelected=true;
            }));
        }
        void SetRailCurveTool()
        {
            SpeedSelection(out int first,out int last);
            if(!ChartEditing.SpeedRange(doc.Rail,first,last))return;
            railRangeAnchor=doc.Rail[first];railSelection=last;railSegmentSelected=true;
            railCurveTool=true;tool=0;showRailGuides=true;
            if(doc.Rail[first].CurveSegment)railCurveBend=doc.Rail[first].CurveBend;
        }
        Vector3 RailHandlePosition()
        {
            if(railSegmentSelected&&railRangeAnchor!=null)
                return ChartEditing.RailWorld((railRangeAnchor.Position+doc.Rail[railSelection].Position)*.5f);
            return ChartEditing.RailWorld(doc.Rail[railSelection].Position);
        }
        void BeginRailMove(Vector2 mouse,int axis)
        {
            animationClock.Playing=false;
            railSphereAxis=axis>=5?axis-5:axis>=0&&axis<3?axis:-1;
            railDragStart=RailHandlePosition();railDragAxis=axis==3?-1:axis;
            railDragAxisWorld=axis==0?Vector3.right:axis==1?Vector3.up:Vector3.back;
            viewportDragMouse=mouse;railViewportDrag=true;railViewportChanged=false;
            railMoveStarts.Clear();
            for(int i=0;i<doc.Rail.Count;i++)
                if(i==railSelection||RailRangeIncludes(i))railMoveStarts[i]=ChartEditing.RailWorld(doc.Rail[i].Position);
            // Moving the origin translates the complete route instead of stretching its first segment.
            if(!railFreeMove&&railMoveStarts.ContainsKey(0))
                for(int i=0;i<doc.Rail.Count;i++)railMoveStarts[i]=ChartEditing.RailWorld(doc.Rail[i].Position);
            railDistanceDrag=!railFreeMove&&PrepareRailDistanceMove();
            if(!railFreeMove&&!railDistanceDrag&&!railMoveStarts.ContainsKey(0))
            {
                railViewportDrag=false;railMoveStarts.Clear();
                status="选段终点与前一节点重合，无法确定转向半径；请缩小选段或切换自由变速。";
                return;
            }
            GUIUtility.hotControl=scenePointerControl;
        }
        void FinishRailMove()
        {
            railViewportDrag=false;chartScene.LockView=false;
            if(GUIUtility.hotControl==scenePointerControl)GUIUtility.hotControl=0;
            if(railViewportChanged)
            {
                var point=doc.Rail[railSelection];
                try{if(!railDistanceDrag)ChartEditing.BakeRailSpeeds(doc);railSelection=doc.Rail.IndexOf(point);SetDirty(true);}
                catch(Exception error){UndoEdit();status=error.Message;}
            }
            railMoveStarts.Clear();railViewportChanged=railDistanceDrag=false;railDistanceBasis=null;
        }
        void DrawRailEditHandles(Rect canvas)
        {
            var e=Event.current;Vector2 mouse=e.mousePosition;
            if(!railViewportDrag&&!railCurveDragging)railHandleHover=-1;
            railSegmentHover=railSpeedHover=railCurveHover=-1;
            if(!showRailGuides)return;
            TrackEditWindow(out double from,out double to);
            float nearest=10;
            GUI.BeginClip(canvas);OverlayDraw.BeginGUI();
            DrawRailDistanceCircle(canvas);
            for(int i=0;i+1<doc.Rail.Count;i++)
            {
                var a=doc.Rail[i];var b=doc.Rail[i+1];
                if(!ValidPosition(a.Position)||!ValidPosition(b.Position)||b.Time<=a.Time||
                    (b.Time<from||a.Time>to)&&!RailRangeIncludes(i))continue;
                bool selected=RailRangeIncludes(i)&&RailRangeIncludes(i+1);
                double segmentFrom=selected?a.Time:Math.Max(a.Time,from),segmentTo=selected?b.Time:Math.Min(b.Time,to);
                if(segmentTo<=segmentFrom)continue;
                Vector3 start=chartScene.Project(ChartEditing.RailWorld(Vector3.Lerp(a.Position,b.Position,
                    (float)((segmentFrom-a.Time)/(b.Time-a.Time)))),canvas);
                Vector3 end=chartScene.Project(ChartEditing.RailWorld(Vector3.Lerp(a.Position,b.Position,
                    (float)((segmentTo-a.Time)/(b.Time-a.Time)))),canvas);
                if(start.z<=chartScene.Camera.nearClipPlane||end.z<=chartScene.Camera.nearClipPlane)continue;
                float t=ChartEditing.SegmentParameter(mouse,start,end);
                float distance=Vector2.Distance(mouse,Vector2.Lerp(start,end,t));
                bool over=canvas.Contains(mouse)&&distance<nearest;
                if(over){nearest=distance;railSegmentHover=i;railSegmentTime=segmentFrom+(segmentTo-segmentFrom)*t;}
                if(RailRangeIncludes(i)&&RailRangeIncludes(i+1)||over)
                {
                    OverlayDraw.color=over?Color.yellow:Color.cyan;
                    OverlayDraw.DrawAAPolyLine(3,start-(Vector3)canvas.position,end-(Vector3)canvas.position);
                }
            }
            if(tool==0&&railSelection>=0&&railSelection<doc.Rail.Count)
            {
                Vector3 world=RailHandlePosition(),origin=chartScene.Project(world,canvas);
                if(origin.z>chartScene.Camera.nearClipPlane&&canvas.Contains(origin))
                {
                    var colors=new[]{new Color(1,.3f,.3f),new Color(.3f,1,.4f),new Color(.3f,.65f,1)};
                    float closest=9;
                    for(int axis=0;axis<(railFreeMove?3:0);axis++)
                    {
                        Vector3 direction=axis==0?Vector3.right:axis==1?Vector3.up:Vector3.back;
                        Vector2 projected=chartScene.Project(world+direction,canvas)-origin;
                        if(projected.sqrMagnitude<.01f)continue;
                        Vector2 end=(Vector2)origin+projected.normalized*72;
                        OverlayDraw.color=railViewportDrag&&railDragAxis==axis?Color.yellow:colors[axis];
                        OverlayDraw.DrawAAPolyLine(3,origin-(Vector3)canvas.position,(Vector3)(end-canvas.position));
                        Vector2 arrowDirection=projected.normalized,side=new Vector2(-arrowDirection.y,arrowDirection.x);
                        OverlayDraw.DrawAAPolyLine(3,(Vector3)(end-arrowDirection*9+side*4-canvas.position),
                            (Vector3)(end-canvas.position),(Vector3)(end-arrowDirection*9-side*4-canvas.position));
                        GUI.Label(new Rect(end.x-canvas.x+5,end.y-canvas.y-9,20,20),new[]{"X","Y","Z"}[axis],UiStyles.whiteMiniLabel);
                        float distance=HitGeometry.DistancePointLine(mouse,origin,end);
                        if(!railViewportDrag&&distance<closest){closest=distance;railHandleHover=axis;}
                    }
                    var center=new Rect(origin.x-canvas.x-6,origin.y-canvas.y-6,12,12);
                    OverlayDraw.PointHandle((Vector2)origin-canvas.position,Color.white,false,
                        center.Contains(mouse-canvas.position));
                    if(!railViewportDrag&&center.Contains(mouse-canvas.position))railHandleHover=3;
                }
            }
            DrawRailCurveHandles(canvas,from,to,mouse);
            OverlayDraw.EndGUI();GUI.EndClip();
        }
        void DrawRailCurveHandles(Rect canvas,double from,double to,Vector2 mouse)
        {
            float nearest=12;
            for(int first=0;first<doc.Rail.Count;first++)
            {
                var start=doc.Rail[first];
                if(!ChartEditing.RailKey(start))continue;
                int last=ChartEditing.NextRailKey(doc.Rail,first,1);
                if(last<0)break;
                bool selected=railCurveTool&&railRangeAnchor==start&&railSelection==last;
                if(!start.CurveSegment&&!selected)continue;
                if(start.CurveBend.sqrMagnitude<.000001f&&!selected)continue;
                if((doc.Rail[last].Time<from||start.Time>to)&&!selected)continue;
                Vector3 midpoint=(start.Position+doc.Rail[last].Position)*.5f;
                Vector3 world=ChartEditing.RailWorld(midpoint+(start.CurveSegment?start.CurveBend:Vector3.zero));
                Vector3 handle=chartScene.Project(world,canvas);
                if(handle.z<=chartScene.Camera.nearClipPlane||!canvas.Contains(handle))continue;
                var point=(Vector2)handle-canvas.position;
                // Keep a straight segment's new bend handle clear of the center move handle.
                if(!start.CurveSegment||start.CurveBend.sqrMagnitude<.000001f)point.y-=24;
                float distance=Vector2.Distance(mouse-canvas.position,point);
                bool hovered=tool==0&&!railViewportDrag&&canvas.Contains(mouse)&&distance<12;
                bool dragging=railCurveDragging&&ReferenceEquals(start,railCurveStart);
                bool active=selected||dragging;
                if(active||hovered)
                {
                    Vector3 center=chartScene.Project(ChartEditing.RailWorld(midpoint),canvas);
                    OverlayDraw.color=new Color(1,.8f,.35f,.55f);
                    if(center.z>chartScene.Camera.nearClipPlane)
                        OverlayDraw.DrawLine(center-(Vector3)canvas.position,point);
                }
                OverlayDraw.PointHandle(point,UiStyles.Warning,active,hovered||dragging);
                if(hovered&&distance<nearest){nearest=distance;railCurveHover=first;}
            }
        }
        void DrawRailSpeedInline()
        {
            railSpeedSelection=Mathf.Clamp(railSpeedSelection,0,doc.RailSpeeds.Count-1);
            var key=doc.RailSpeeds[railSpeedSelection];
            float previous=UiInput.labelWidth;UiInput.labelWidth=30;
            double value=UiLayout.DelayedDoubleField("速度",key.Speed,GUILayout.Width(80));
            UiInput.labelWidth=previous;
            if(value!=key.Speed)Run(()=>Change(()=>{
                key.Speed=value;ChartEditing.BakeRailSpeeds(doc);railSpeedSelection=doc.RailSpeeds.IndexOf(key);
            }));
        }
        void BeginRailCurveDrag(Vector2 mouse)
        {
            SpeedSelection(out int first,out int last);
            if(!ChartEditing.SpeedRange(doc.Rail,first,last))return;
            Stop();animationClock.Playing=false;
            railCurveStart=doc.Rail[first];railCurveEnd=doc.Rail[last];
            Vector3 midpoint=(railCurveStart.Position+railCurveEnd.Position)*.5f;
            railCurveInitialBend=railCurveStart.CurveSegment?railCurveStart.CurveBend:Vector3.zero;
            railCurveDragSpeed=ChartEditing.RailSpeed(doc.Rail,first,last);
            railCurveLength=railCurveDragSpeed*(railCurveEnd.Time-railCurveStart.Time)/1000;
            railCurveBasis=doc.CopyForEventEdit();railCurveFirst=first;railCurveLast=last;
            railCurveHandleStart=ChartEditing.RailWorld(midpoint+railCurveInitialBend);
            railCurveMouse=mouse;railCurveDragging=true;railCurveChanged=false;
            GUIUtility.hotControl=scenePointerControl;
        }
        bool HandleRailCurveDrag(Rect canvas)
        {
            if(!railCurveDragging)return false;
            var e=Event.current;
            if(e.type==EventType.MouseDrag)
            {
                if(!railCurveChanged&&Vector2.Distance(e.mousePosition,railCurveMouse)>3)
                {PushUndo();railCurveChanged=true;chartScene.LockView=true;}
                if(railCurveChanged)
                {
                    var plane=new Plane(chartScene.Camera.transform.forward,railCurveHandleStart);
                    var start=chartScene.ScreenRay(railCurveMouse,canvas);var end=chartScene.ScreenRay(e.mousePosition,canvas);
                    if(plane.Raycast(start,out float a)&&plane.Raycast(end,out float b))
                    {
                        try
                        {
                        var delta=ChartEditing.RailWorld(end.GetPoint(b)-start.GetPoint(a))*(e.shift?.1f:1);
                        railCurveBend=railCurveInitialBend+delta;
                        if(e.control||e.command||railPositionSnap)
                            for(int axis=0;axis<3;axis++)railCurveBend[axis]=Mathf.Round(railCurveBend[axis]/railMoveSnap)*railMoveSnap;
                        doc.Rail=railCurveBasis.CopyForEventEdit().Rail;
                        int first=railCurveFirst,last=railCurveLast,count=doc.Rail.Count;
                        railCurveStart=doc.Rail[first];railCurveEnd=doc.Rail[last];
                        ChartEditing.CurveRail(doc.Rail,first,last,railCurveBend,railCurveSegments);
                        if(!railFreeMove)ChartEditing.LimitRailCurveLength(doc.Rail,first,doc.Rail.IndexOf(railCurveEnd),railCurveLength);
                        if(railCurveUniform||doc.RailSpeeds.Count>0)
                            ChartEditing.RetimeRailCurve(doc,railCurveStart,railCurveEnd,railCurveDragSpeed);
                        railSelection=doc.Rail.IndexOf(railCurveEnd);
                        if(count!=doc.Rail.Count||!railFreeMove||railCurveUniform||doc.RailSpeeds.Count>0)SetDirty(true);
                        else for(int i=first;i<=railSelection;i++)chartScene.PreviewRail(i,doc.Rail[i].Position);
                        dirty=true;
                        }
                        catch(Exception error)
                        {
                            railCurveDragging=railCurveChanged=false;railCurveBasis=null;
                            chartScene.LockView=false;GUIUtility.hotControl=0;UndoEdit();status=error.Message;
                        }
                    }
                }
                e.Use();return true;
            }
            if(e.type==EventType.MouseUp&&e.button==0)
            {
                railCurveDragging=false;railCurveBasis=null;chartScene.LockView=false;GUIUtility.hotControl=0;
                if(railCurveChanged)
                {
                    try{ChartEditing.BakeRailSpeeds(doc);railSelection=doc.Rail.IndexOf(railCurveEnd);
                        railRangeAnchor=railCurveStart;railCurveBend=railCurveStart.CurveBend;SetDirty(true);}
                    catch(Exception error){UndoEdit();status=error.Message;}
                }
                railCurveChanged=false;e.Use();return true;
            }
            return false;
        }
        int railSpeedMode;
        double railTargetSpeed=20;
        bool railUniformSpeed;
        int railSpeedSelection;
        bool railLegacySpeed;
        ChartDocument nativeSpeedOwner;
        int nativeSpeedRevision=-1,nativeSpeedSelection;
        List<RailSpeedPoint> nativeSpeeds;
        string[] nativeSpeedLabels;
        List<RailSpeedPoint> RailSpeedKeys()=>doc.RailSpeeds.Count>0?doc.RailSpeeds:NativeSpeeds();
        void SelectRailSpeed(int index)
        {
            railSpeedSelection=index;
            if(doc.RailSpeeds.Count==0)nativeSpeedSelection=index;
        }
        List<RailSpeedPoint> NativeSpeeds()
        {
            if(nativeSpeedOwner!=doc||nativeSpeedRevision!=previewRevision)
            {
                nativeSpeedOwner=doc;nativeSpeedRevision=previewRevision;
                nativeSpeeds=ChartEditing.ReadNativeRailSpeeds(doc.Rail);
                nativeSpeedLabels=nativeSpeeds.Select(k=>FormatTime(k.Time)+"  "+k.Speed.ToString("0.###")).ToArray();
            }
            return nativeSpeeds;
        }
        void EnableNativeSpeedTrack()
        {
            var keys=NativeSpeeds();
            if(keys.Count==0||keys.Any(k=>k.Speed<=0))
                throw new InvalidOperationException("原轨迹含停顿或没有移动区段，请保留原生节点时间；独立速度轨只支持正速度。");
            doc.RailSpeeds=keys.Select(k=>k.Clone()).ToList();
        }
        void AddRailSpeed(double time,double multiplier=1)
        {
            Run(()=>Change(()=>{
                int at=(int)Math.Round(Snap(time));
                double speed=ChartEditing.SpeedAt(doc,at);
                if(doc.RailSpeeds.Count==0)
                {
                    EnableNativeSpeedTrack();
                    speed=ChartEditing.SpeedAt(doc,at);
                }
                var key=doc.RailSpeeds.FirstOrDefault(k=>k.Time==at);
                if(key==null){key=new RailSpeedPoint{Time=at,Speed=speed};doc.RailSpeeds.Add(key);}
                key.Speed=speed*multiplier;
                ChartEditing.BakeRailSpeeds(doc);railSpeedSelection=doc.RailSpeeds.IndexOf(key);
                editRail=true;editCamera=editModels=editEffects=editSky=false;
                tab=2;showInspector=showEventTimeline=true;timelineMode=1;focusPreview=false;
            }));
        }
        void DrawRailSpeedMap()
        {
            GUILayout.Space(8);GUILayout.Label("速度时间点",UiStyles.boldLabel);
            bool enabled=doc.RailSpeeds.Count>0;
            UiDraw.BeginChangeCheck();
            bool next=UiLayout.Toggle("使用独立速度轨道",enabled);
            if(UiDraw.EndChangeCheck())
                Run(()=>Change(()=>{
                    if(next)
                    {
                        EnableNativeSpeedTrack();
                    }
                    else
                    {
                        doc.RailSpeeds.Clear();
                        foreach(var p in doc.Rail)p.SpeedSample=false;
                    }
                }));
            if(doc.RailSpeeds.Count==0)
            {
                var native=NativeSpeeds();
                GUILayout.Label("原谱速度 · "+ChartEditing.SpeedAt(doc,cursor).ToString("0.###")+" 单位/秒",UiStyles.boldLabel);
                if(native.Count==0)return;
                nativeSpeedSelection=Mathf.Clamp(nativeSpeedSelection,0,native.Count-1);
                nativeSpeedSelection=UiLayout.Popup("原谱速度点",nativeSpeedSelection,nativeSpeedLabels);
                var current=native[nativeSpeedSelection];
                UiDraw.BeginChangeCheck();
                double value=UiLayout.DelayedDoubleField("速度（单位/秒）",current.Speed);
                if(UiDraw.EndChangeCheck())Run(()=>Change(()=>{
                    ChartEditing.SetNativeRailSpeed(doc,nativeSpeedSelection,value);
                }));
                if(GUILayout.Button("定位此速度点"))Seek(current.Time);
                if(GUILayout.Button("在播放头添加变速点"))AddRailSpeed(cursor);
                return;
            }
            if(GUILayout.Button("在播放头添加变速点"))AddRailSpeed(cursor);
            railSpeedSelection=Mathf.Clamp(railSpeedSelection,0,doc.RailSpeeds.Count-1);
            railSpeedSelection=UiLayout.Popup("速度点",railSpeedSelection,doc.RailSpeeds.Select(k=>
                FormatTime(k.Time)+"  "+k.Speed.ToString("0.###")).ToArray());
            var key=doc.RailSpeeds[railSpeedSelection];
            UiDraw.BeginChangeCheck();
            int at=UiLayout.DelayedIntField("时间 (毫秒)",key.Time);
            double speedValue=UiLayout.DelayedDoubleField("速度（单位/秒）",key.Speed);
            if(UiDraw.EndChangeCheck())
                Run(()=>Change(()=>{
                    key.Time=railSpeedSelection==0?0:(int)Math.Round(Snap(at));key.Speed=speedValue;
                    ChartEditing.BakeRailSpeeds(doc);
                    railSpeedSelection=doc.RailSpeeds.IndexOf(key);
                }));
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("定位"))Seek(key.Time);
                using(new UiDraw.DisabledScope(key.Time==0))
                    if(GUILayout.Button("删除速度点"))
                        Run(()=>Change(()=>{doc.RailSpeeds.Remove(key);ChartEditing.BakeRailSpeeds(doc);}));
            }
        }
        Vector3 railCurveBend=new Vector3(0,20,0);
        bool railCurveUniform=true;
        double railCurveDragSpeed;
        int railCurveSegments=32;
        int railArcPlane;
        bool railArcReverse,showRailArcSettings,showRailCurveSettings;
        float railArcRadius,railArcAngle=90;
        bool showRailFunctionSettings;
        int railFunctionIndex;
        readonly RailCurveSettings railFunctionSettings=new RailCurveSettings();
        void RailShapeMenu()
        {
            var menu=new UiMenu();
            menu.AddItem(new GUIContent("直线"),false,StraightenSelectedRail);
            menu.AddItem(new GUIContent("曲线控制点"),false,SetRailCurveTool);
            menu.AddItem(new GUIContent("平滑"),false,SmoothSelectedRail);
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("四分之一圆"),false,()=>ApplyRailArc(90));
            menu.AddItem(new GUIContent("半圆"),false,()=>ApplyRailArc(180));
            menu.AddItem(new GUIContent("四分之三圆"),false,()=>ApplyRailArc(270));
            menu.AddItem(new GUIContent("整圆"),false,()=>ApplyRailArc(360));
            menu.AddItem(new GUIContent("自定圆弧"),false,()=>ApplyRailArc(railArcAngle));
            menu.AddItem(new GUIContent("参数曲线"),false,()=>{
                railInspectorPage=0;showInspector=true;showRailFunctionSettings=true;tab=2;
            });
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("圆弧参数"),false,()=>{
                railInspectorPage=0;showInspector=true;showRailArcSettings=true;tab=2;
            });
            menu.ShowAsContext();
        }
        void ApplyRailArc(float degrees)
        {
            SpeedSelection(out int first,out int last);
            if(!ChartEditing.SpeedRange(doc.Rail,first,last)){status="先选择轨迹节点或区段";return;}
            Vector3 normal=railArcPlane==1?Vector3.up:railArcPlane==2?Vector3.right:
                railArcPlane==3&&chartScene?.Camera?ChartEditing.RailWorld(chartScene.Camera.transform.forward):Vector3.forward;
            if(railArcPlane==4)
            {
                var radial=ChartEditing.RailWorld(doc.Rail[last].Position-doc.Rail[first].Position);
                var preferred=RailPlaneNormal;
                MovementPlaneGeometry.RailBasis(radial.sqrMagnitude>.000001f?radial:Vector3.right,preferred,out var a,out var b);
                normal=ChartEditing.RailWorld(Vector3.Cross(a,b));
            }
            var start=doc.Rail[first];var end=doc.Rail[last];
            Run(()=>Change(()=>{
                ChartEditing.ArcRail(doc.Rail,first,last,railArcReverse?-degrees:degrees,normal,
                    railFreeMove?railArcRadius:0,Math.Max(16,railCurveSegments),!railFreeMove);
                railRangeAnchor=start;railSelection=doc.Rail.IndexOf(end);railSegmentSelected=true;
                railCurveTool=false;railInspectorPage=0;showRailGuides=true;
                status="已生成"+(degrees==360?"整圆":degrees==180?"半圆":"圆弧")+
                    (railFreeMove?"，音符按原时间跟随轨迹。":"，保持原区段长度，后续轨迹只平移。");
            }));
        }
        void DrawRailShapeInspector()
        {
            GUILayout.Space(8);GUILayout.Label("线段形状",UiStyles.boldLabel);
            SpeedSelection(out int first,out int last);
            bool valid=ChartEditing.SpeedRange(doc.Rail,first,last);
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("标记起点"))railRangeAnchor=doc.Rail[railSelection];
                using(new UiDraw.DisabledScope(railRangeAnchor==null))
                    if(GUILayout.Button("取消标记"))railRangeAnchor=null;
            }
            using(new GUILayout.HorizontalScope())
            {
                int previous=ChartEditing.NextRailKey(doc.Rail,railSelection,-1),next=ChartEditing.NextRailKey(doc.Rail,railSelection,1);
                using(new UiDraw.DisabledScope(previous<0))
                    if(GUILayout.Button("前段插点"))InsertViewportRail((doc.Rail[previous].Time+doc.Rail[railSelection].Time)*.5);
                using(new UiDraw.DisabledScope(next<0))
                    if(GUILayout.Button("后段插点"))InsertViewportRail((doc.Rail[railSelection].Time+doc.Rail[next].Time)*.5);
            }
            using(new UiDraw.DisabledScope(!valid))
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("直线"))ApplyRailShape(first,last,Vector3.zero);
                if(GUILayout.Button("半圆"))ApplyRailArc(180);
                if(GUILayout.Button("整圆"))ApplyRailArc(360);
                if(GUILayout.Button("形状"))RailShapeMenu();
            }
            showRailArcSettings=UiLayout.Foldout(showRailArcSettings,"圆弧参数");
            if(!railFreeMove)DrawMovementPlaneSettings(true);
            if(showRailArcSettings)
            {
                railArcPlane=UiLayout.Popup("平面",railArcPlane,new[]{"XY","XZ","YZ","当前视图","圆盘平面"});
                railArcReverse=UiLayout.Toggle("反向",railArcReverse);
                railArcAngle=Mathf.Clamp((float)UiLayout.DelayedDoubleField("角度",railArcAngle),1,360);
                if(railFreeMove)
                    railArcRadius=Mathf.Max(0,(float)UiLayout.DelayedDoubleField("半径（0 自动）",railArcRadius));
                if(GUILayout.Button("生成自定圆弧")&&valid)ApplyRailArc(railArcAngle);
            }
            showRailCurveSettings=UiLayout.Foldout(showRailCurveSettings,"曲率与采样");
            if(showRailCurveSettings)
            {
                railFreeMove=!UiLayout.Toggle("限制曲线总长度",!railFreeMove);
                railCurveUniform=UiLayout.Toggle("保持匀速",railCurveUniform);
                if(valid)
                {
                    float curvature=ChartEditing.RailCurvature(doc.Rail[first].Position,doc.Rail[last].Position,railCurveBend);
                    float next=(float)UiLayout.DelayedDoubleField("中点曲率",curvature);
                    if(next!=curvature)
                    {
                        try{railCurveBend=ChartEditing.RailCurvatureBend(doc.Rail[first].Position,doc.Rail[last].Position,railCurveBend,next);
                            ApplyRailShape(first,last,railCurveBend);}
                        catch(Exception error){status=error.Message;}
                    }
                }
                railCurveBend=UiLayout.Vector3Field("弯曲偏移",railCurveBend);
                railCurveSegments=Mathf.Clamp((int)UiLayout.DelayedDoubleField("采样段数",railCurveSegments),2,256);
                using(new UiDraw.DisabledScope(!valid))
                    if(GUILayout.Button("应用曲率"))ApplyRailShape(first,last,railCurveBend);
            }
            showRailFunctionSettings=UiLayout.Foldout(showRailFunctionSettings,"参数曲线");
            if(showRailFunctionSettings)DrawRailFunctionSettings(first,last,valid);
        }
        void DrawRailFunctionSettings(int first,int last,bool valid)
        {
            railFunctionIndex=UiLayout.Popup("曲线",railFunctionIndex,new[]{"贝塞尔","正弦","余弦","复合波浪","螺旋","悬链线","幂函数"});
            var p=railFunctionSettings;p.Function=ChartEditing.CurveFunctions[railFunctionIndex];
            if(p.Function=="bezier")
            {
                p.Control1=UiLayout.Vector3Field("起点控制偏移",p.Control1);
                p.Control2=UiLayout.Vector3Field("终点控制偏移",p.Control2);
            }
            else
            {
                p.Amplitude=UiLayout.DelayedDoubleField(p.Function=="helix"?"主半径":"振幅",p.Amplitude);
                if(p.Function=="sine"||p.Function=="cosine"||p.Function=="wave"||p.Function=="helix")
                {
                    p.Cycles=UiLayout.DelayedDoubleField(p.Function=="helix"?"圈数":"周期数",p.Cycles);
                    p.PhaseDegrees=UiLayout.DelayedDoubleField("相位（度）",p.PhaseDegrees);
                }
                if(p.Function=="wave"||p.Function=="helix")
                    p.SecondaryAmplitude=UiLayout.DelayedDoubleField(p.Function=="helix"?"副半径":"谐波振幅",p.SecondaryAmplitude);
                if(p.Function=="wave")p.Harmonic=UiLayout.DelayedDoubleField("谐波倍数",p.Harmonic);
                if(p.Function=="catenary"||p.Function=="power")
                    p.Shape=UiLayout.DelayedDoubleField(p.Function=="power"?"指数":"悬链系数",p.Shape);
                p.PlaneDegrees=UiLayout.DelayedDoubleField("平面旋转（度）",p.PlaneDegrees);
                if(GUILayout.Button("使用当前圆盘平面")&&valid)
                {
                    var normal=ChartEditing.RailWorld(RailPlaneNormal);
                    p.PlaneUp=Vector3.Cross(normal,doc.Rail[last].Position-doc.Rail[first].Position).normalized;
                }
            }
            p.Uniform=UiLayout.Toggle("按路径长度匀速",p.Uniform);
            p.Segments=UiLayout.DelayedIntField("采样段数",p.Segments);
            using(new UiDraw.DisabledScope(!valid))
                if(GUILayout.Button("应用参数曲线"))
                    Run(()=>Change(()=>{
                        var start=doc.Rail[first];var end=doc.Rail[last];
                        ChartEditing.ParametricRail(doc,first,last,p);
                        railRangeAnchor=start;railSelection=doc.Rail.IndexOf(end);
                        railSegmentSelected=true;railCurveTool=false;
                    }));
        }
        void ApplyRailShape(int first,int last,Vector3 bend)
        {
            var start=doc.Rail[first];var end=doc.Rail[last];
            double speed=ChartEditing.RailSpeed(doc.Rail,first,last);
            double length=speed*(end.Time-start.Time)/1000;
            Run(()=>Change(()=>{
                ChartEditing.CurveRail(doc.Rail,first,last,bend,railCurveSegments);
                if(!railFreeMove)ChartEditing.LimitRailCurveLength(doc.Rail,first,doc.Rail.IndexOf(end),length);
                if(railCurveUniform||doc.RailSpeeds.Count>0)ChartEditing.RetimeRailCurve(doc,start,end,speed);
                railCurveBend=start.CurveBend;
                railRangeAnchor=start;railSelection=doc.Rail.IndexOf(end);railSegmentSelected=true;
                status="已更新轨迹形状，音符按原时间跟随轨迹。";
            }));
        }
        void SpeedSelection(out int first,out int last)
        {
            int anchor=railRangeAnchor==null?-1:doc.Rail.IndexOf(railRangeAnchor);
            if(anchor>=0&&anchor!=railSelection)
            {first=Math.Min(anchor,railSelection);last=Math.Max(anchor,railSelection);}
            else
            {
                first=railSelection;last=railSelection+1;
                while(last+1<doc.Rail.Count&&!ChartEditing.RailKey(doc.Rail[last]))last++;
                if(railSelection>0&&last>=doc.Rail.Count)
                {
                    last=railSelection;first=railSelection-1;
                    while(first>0&&!ChartEditing.RailKey(doc.Rail[first]))first--;
                }
            }
        }
        void ApplyRailSpeed(int first,int last,double value)
        {
            Run(()=>Change(()=>{
                ChartEditing.SetRailSpeed(doc,first,last,value,railSpeedMode==1,railUniformSpeed);
                status="已修改轨迹速度："+ChartEditing.RailSpeed(doc.Rail,first,last).ToString("0.###")+" 单位/秒";
            }));
        }
        void DrawRailSpeedInspector()
        {
            if(doc.RailSpeeds.Count>0)return;
            railLegacySpeed=UiLayout.Foldout(railLegacySpeed,"原谱区段速度调整");
            if(!railLegacySpeed)return;
            GUILayout.Space(8);GUILayout.Label("轨迹速度",UiStyles.boldLabel);
            SpeedSelection(out int first,out int last);
            if(!ChartEditing.SpeedRange(doc.Rail,first,last))
            {
                GUILayout.Label("选择一个有后续节点的点，或标记区段起点。",UiStyles.wordWrappedMiniLabel);return;
            }
            double current=ChartEditing.RailSpeed(doc.Rail,first,last);
            GUILayout.Label((last-first==1?"当前段":"选中区段")+"："+current.ToString("0.###")+" 单位/秒",UiStyles.miniLabel);
            GUILayout.Label("通过时间："+((doc.Rail[last].Time-doc.Rail[first].Time)/1000).ToString("0.###")+" 秒",UiStyles.miniLabel);
            railSpeedMode=GUILayout.Toolbar(railSpeedMode,new[]{"保持时间","保持形状"},UiStyles.toolbarButton);
            GUILayout.Label(railSpeedMode==0?"调整距离，后续轨迹整体平移。":"调整通过时间，后续节点顺延；音符和演出时间保持原值。",UiStyles.wordWrappedMiniLabel);
            railTargetSpeed=UiLayout.DelayedDoubleField("速度（单位/秒）",railTargetSpeed);
            railUniformSpeed=UiLayout.Toggle("各段匀速",railUniformSpeed);
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("取当前值"))railTargetSpeed=current;
                using(new UiDraw.DisabledScope(current<=.000001||railTargetSpeed<0||double.IsNaN(railTargetSpeed)||double.IsInfinity(railTargetSpeed)))
                    if(GUILayout.Button("应用速度"))ApplyRailSpeed(first,last,railTargetSpeed);
            }
            using(new GUILayout.HorizontalScope())
            {
                using(new UiDraw.DisabledScope(current<=.000001))
                {
                    if(GUILayout.Button("减半"))ApplyRailSpeed(first,last,current*.5);
                    if(GUILayout.Button("加倍"))ApplyRailSpeed(first,last,current*2);
                }
            }
        }
    }
}
