using System;
using System.Collections.Generic;
using System.Linq;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    public sealed partial class GCEditorScene
    {
        bool editCamera,cameraPath=true,cameraDragging,cameraDragChanged;
        int cameraHandle,cameraAxis=-1,cameraEditTool;
        Vector2 cameraMouseStart;
        Vector3 cameraEyeStart,cameraTargetStart,cameraDragAxis;
        byte[] cameraDragKey;
        List<byte[]> cameraDragFrames;
        float cameraMoveStep=1;
        bool CanEditCameraPose()
        {
            if(CameraWritesAtCursor)return true;
            var keys=ChartTables.Read(doc.Sections[4],59);
            if(tableSelection>=0&&tableSelection<keys.Count)return true;
            status="录制未开启：请先选择镜头关键帧，或开启录制。";
            return false;
        }
        void EnterCameraEdit()
        {
            editEffects=editModels=editRail=editSky=false;editCamera=true;SetNativeView(0);showInspector=true;showEventTimeline=true;focusPreview=false;tab=3;tableKind=0;timelineMode=1;
            var keys=ChartTables.Read(doc.Sections[4],59);
            tableSelection=Math.Max(0,keys.FindLastIndex(k=>ChartDocument.I(k,0)<=AnimationTime));
        }
        void FrameCamera()
        {
            SetNativeView(0);
            chartScene?.InvalidatePreview();
        }
        void RecordCamera()
        {
            if(chartScene?.Camera==null)return;
            if(!CameraWritesAtCursor){status="请先开启录制，再写入当前视角。";return;}
            EnableAnimationPreview();
            // Capture before Change refreshes the preview camera or stops transport.
            var key=chartScene.CameraKey(AnimationTime/1000);
            int time=AnimationKeyTime;
            Change(()=>{
                var keys=ChartTables.Read(doc.Sections[4],59);
                var basis=keys.LastOrDefault(k=>ChartDocument.I(k,0)<=time);
                if(basis!=null)key[5]=basis[5];
                tableSelection=CameraEditing.Upsert(keys,key,time);tableKind=0;
                doc.Sections[4]=ChartTables.Write(keys,59);
                tab=3;showInspector=true;
            });
            chartScene?.RefreshAnimation(doc,previewRevision,false,true);
            status="已将当前视角录制到 "+FormatTime(time)+" 的镜头关键帧";
        }
        void DrawRecordFreeCamera()
        {
            using(new UiDraw.DisabledScope(!CameraWritesAtCursor||chartScene?.Camera==null))
                if(GUILayout.Button(new GUIContent("使用当前自由视角",
                    "开启录制后，将当前自由视角写入播放头位置的镜头关键帧；同一时间已有帧则更新。"),
                    UiStyles.toolbarButton,GUILayout.Width(132)))RecordCamera();
        }
        void DrawCameraToolbar(Rect area)
        {
            GUILayout.BeginArea(area);
            using(new GUILayout.HorizontalScope(UiStyles.toolbar))
            {
                DrawCameraEditTool();
                if(nativeView==0)
                {
                    GUILayout.Label("镜头预览",UiStyles.miniLabel,GUILayout.Width(70));
                    if(GUILayout.Button("添加关键帧",UiStyles.toolbarButton,GUILayout.Width(90)))AddSimpleCameraKey(false);
                    if(GUILayout.Button("复制上一帧",UiStyles.toolbarButton,GUILayout.Width(90)))AddSimpleCameraKey(true);
                    cameraTrackTimes=GUILayout.Toggle(cameraTrackTimes,"轨迹时间点",UiStyles.toolbarButton,GUILayout.Width(86));
                    GUILayout.FlexibleSpace();
                }
                else
                {
                cameraHandle=GUILayout.Toolbar(cameraHandle,new[]{"机位","目标"},UiStyles.toolbarButton,GUILayout.Width(84));
                if(nativeView==2)DrawRecordFreeCamera();
                else using(new UiDraw.DisabledScope(!CameraWritesAtCursor))
                    if(GUILayout.Button("写入镜头",UiStyles.toolbarButton,GUILayout.Width(70)))RecordCamera();
                if(area.width>470)
                    cameraPath=GUILayout.Toggle(cameraPath,"路径",UiStyles.toolbarButton,GUILayout.Width(42));
                GUILayout.FlexibleSpace();
                if(GUILayout.Button("定位",UiStyles.toolbarButton,GUILayout.Width(42)))FrameCamera();
                if(GUILayout.Button("跟随角色",UiStyles.toolbarButton,GUILayout.Width(70)))FrameCamera();
                }
            }
            GUILayout.EndArea();
        }
        void DrawCameraEditTool()
        {
            int value=UiMotion.Segmented(cameraEditTool,new[]{"选择","新增"},GUILayout.Width(88));
            if(value==cameraEditTool)return;
            cameraEditTool=value;
            AppSettings.SetString("GCEditor.CameraEditTool",value.ToString());
        }
        bool CameraShortcuts(Event e,bool ctrl)
        {
            if(ctrl)return false;
            if(cameraDragging&&e.keyCode==KeyCode.Escape)
            {cameraDragging=false;cameraDragKey=null;chartScene.LockView=false;GUIUtility.hotControl=0;
                if(cameraDragChanged)UndoEdit();cameraDragChanged=false;return true;}
            if(e.keyCode==KeyCode.F){FrameCamera();return true;}
            if(!nativeDragging||nativeView==0)return false;
            float step=Math.Max(.25f,chartScene.Distance*.025f)*(e.shift?3:1);
            switch(e.keyCode)
            {
                case KeyCode.W:chartScene.Distance=Math.Max(.1f,chartScene.Distance-step);break;
                case KeyCode.S:chartScene.Distance+=step;break;
                case KeyCode.A:chartScene.Pan.x-=step;break;
                case KeyCode.D:chartScene.Pan.x+=step;break;
                case KeyCode.Q:chartScene.Pan.y-=step;break;
                case KeyCode.E:chartScene.Pan.y+=step;break;
                default:return false;
            }
            return true;
        }
        void DrawCameraGizmo(Rect canvas)
        {
            if(chartScene?.Camera==null||nativeView!=1)return;
            double handleTime=AnimationTime/1000;
            chartScene.AuthoredCamera(handleTime,out var eye,out var target,out var up,out float perspective);
            Vector3 cameraScreen=chartScene.Project(eye,canvas),targetScreen=chartScene.Project(target,canvas);
            var e=Event.current;Vector2 mouse=e.mousePosition;
            if(!cameraDragging)cameraAxis=-1;
            GUI.BeginClip(canvas);OverlayDraw.BeginGUI();
            if(cameraPath)
            {
                var keys=CameraMarkerFrames();
                if(keys.Count>1)
                {
                    CameraEditWindow(out double start,out double end);
                    double from=Math.Max(start,ChartDocument.I(keys[0],0))/1000.0;
                    double to=Math.Min(end,ChartDocument.I(keys[keys.Count-1],0))/1000.0;
                    int count=Math.Min(512,Math.Max(16,(int)(Math.Max(0,to-from)*30)));
                    Vector3 previous=Vector3.zero;
                    for(int i=0;to>from&&i<=count;i++)
                    {
                        chartScene.AuthoredCamera(from+(to-from)*i/count,out var position,out _,out _,out _);
                        Vector3 point=chartScene.Project(position,canvas);
                        if(i>0&&point.z>0&&previous.z>0)
                        {OverlayDraw.color=new Color(.2f,.8f,1,.55f);OverlayDraw.DrawLine(previous-(Vector3)canvas.position,point-(Vector3)canvas.position);}
                        previous=point;
                    }
                }
            }
            if(cameraScreen.z>0)
            {
                OverlayDraw.color=new Color(.2f,.8f,1);OverlayDraw.DrawSolidDisc(cameraScreen-(Vector3)canvas.position,Vector3.forward,7);
                OverlayDraw.color=cameraHandle==0?Color.white:Color.cyan;OverlayDraw.DrawWireDisc(cameraScreen-(Vector3)canvas.position,Vector3.forward,cameraHandle==0?12:9);
                GUI.Label(new Rect(cameraScreen.x-canvas.x+14,cameraScreen.y-canvas.y-10,48,20),"机位");
            }
            if(targetScreen.z>0)
            {
                OverlayDraw.color=new Color(1,.7f,.2f);OverlayDraw.DrawWireDisc(targetScreen-(Vector3)canvas.position,Vector3.forward,cameraHandle==1?12:8);
                GUI.Label(new Rect(targetScreen.x-canvas.x+14,targetScreen.y-canvas.y-10,48,20),"目标");
            }
            if(cameraScreen.z>0&&targetScreen.z>0)
            {
                OverlayDraw.color=new Color(.4f,.85f,1,.6f);
                OverlayDraw.DrawLine(cameraScreen-(Vector3)canvas.position,targetScreen-(Vector3)canvas.position);
                Vector3 forward=(target-eye).normalized,right=Vector3.Cross(up,forward).normalized;
                float distance=Math.Min(12,Vector3.Distance(eye,target)*.5f),height=distance*Mathf.Tan(37.5f*Mathf.Deg2Rad);
                if(perspective<.5f)height=Math.Min(10,Vector3.Distance(eye,target)*Mathf.Tan(37.5f*Mathf.Deg2Rad));
                var corners=new Vector3[4];
                for(int i=0;i<4;i++)
                {
                    corners[i]=chartScene.Project(eye+forward*distance+right*((i%2==0?-1:1)*height*9/16)+up*((i<2?1:-1)*height),canvas);
                    if(corners[i].z>0)OverlayDraw.DrawLine(cameraScreen-(Vector3)canvas.position,corners[i]-(Vector3)canvas.position);
                }
                foreach(var edge in new[]{new[]{0,1},new[]{1,3},new[]{3,2},new[]{2,0}})
                    if(corners[edge[0]].z>0&&corners[edge[1]].z>0)OverlayDraw.DrawLine(corners[edge[0]]-(Vector3)canvas.position,corners[edge[1]]-(Vector3)canvas.position);
            }
            Vector3 pivot=cameraHandle==0?eye:target,origin=cameraHandle==0?cameraScreen:targetScreen;
            if(origin.z>0)
            {
                var colors=new[]{Color.red,Color.green,new Color(.3f,.65f,1)};
                float nearest=8;
                for(int i=0;i<3;i++)
                {
                    Vector3 axis=i==0?Vector3.right:i==1?Vector3.up:Vector3.back;
                    Vector2 direction=(Vector2)(chartScene.Project(pivot+axis,canvas)-origin);
                    if(direction.sqrMagnitude<.001f)continue;
                    Vector2 end=(Vector2)origin+direction.normalized*65;
                    OverlayDraw.color=cameraAxis==i?Color.yellow:colors[i];
                    OverlayDraw.DrawAAPolyLine(3,origin-(Vector3)canvas.position,(Vector3)(end-canvas.position));
                    OverlayDraw.DrawSolidDisc(end-canvas.position,Vector3.forward,4);
                    float distance=HitGeometry.DistancePointLine(mouse,origin,end);
                    if(!cameraDragging&&canvas.Contains(mouse)&&distance<nearest){cameraAxis=i;nearest=distance;}
                }
                if(!cameraDragging&&Vector2.Distance(mouse,origin)<7)cameraAxis=3;
            }
            OverlayDraw.EndGUI();GUI.EndClip();
        }
        bool HandleCameraInput(Rect canvas)
        {
            var e=Event.current;
            if(nativeView!=1||chartScene?.Camera==null)return false;
            if(e.type==EventType.MouseDown&&e.button==0&&canvas.Contains(e.mousePosition)&&!e.alt)
            {
                double visibleTime=AnimationTime/1000;
                chartScene.AuthoredCamera(visibleTime,out var eye,out var target,out _,out _);
                if(cameraAxis<0)
                {
                    Vector3 a=chartScene.Project(eye,canvas),b=chartScene.Project(target,canvas);
                    if(a.z>0&&Vector2.Distance(e.mousePosition,a)<14)cameraHandle=0;
                    else if(b.z>0&&Vector2.Distance(e.mousePosition,b)<14)cameraHandle=1;
                    else return false;
                    e.Use();return true;
                }
                cameraDragFrames=ChartTables.Read(doc.Sections[4],59);
                if(!CanEditCameraPose()){e.Use();return true;}
                double time=AnimationTime/1000;
                cameraDragKey=CameraWritesAtCursor?chartScene.AuthoredCameraKey(time):(byte[])cameraDragFrames[tableSelection].Clone();
                int keyTime=CameraWritesAtCursor?AnimationKeyTime:ChartDocument.I(cameraDragKey,0);
                ChartDocument.PutI(cameraDragKey,0,keyTime);
                int index=cameraDragFrames.FindIndex(k=>ChartDocument.I(k,0)==keyTime);
                if(index>=0){cameraDragKey[5]=cameraDragFrames[index][5];cameraDragFrames[index]=cameraDragKey;}
                else cameraDragFrames.Add(cameraDragKey);
                cameraDragFrames=cameraDragFrames.OrderBy(k=>ChartDocument.I(k,0)).ToList();
                chartScene.AuthoredCamera(time,out cameraEyeStart,out cameraTargetStart,out _,out _);
                cameraDragAxis=cameraAxis==0?Vector3.right:cameraAxis==1?Vector3.up:Vector3.back;
                cameraMouseStart=e.mousePosition;cameraDragging=true;cameraDragChanged=false;
                chartScene.LockView=true;GUIUtility.hotControl=scenePointerControl;
                GUI.FocusControl(null);e.Use();return true;
            }
            if(e.type==EventType.MouseDrag&&cameraDragging)
            {
                if(!cameraDragChanged)
                {
                    if(Vector2.Distance(e.mousePosition,cameraMouseStart)<=3){e.Use();return true;}
                    PushUndo();cameraDragChanged=true;
                }
                Vector3 pivot=cameraHandle==0?cameraEyeStart:cameraTargetStart;
                Vector3 origin=chartScene.Project(pivot,canvas);
                Vector2 projected=(Vector2)(chartScene.Project(pivot+cameraDragAxis,canvas)-origin);
                Vector3 delta;
                if(cameraAxis<3)
                {
                    float amount=Vector2.Dot(e.mousePosition-cameraMouseStart,projected.normalized)/Mathf.Max(.001f,projected.magnitude);
                    if(e.control||sceneSnap)amount=Mathf.Round(amount/cameraMoveStep)*cameraMoveStep;
                    delta=cameraDragAxis*amount;
                }
                else
                {
                    var plane=new Plane(chartScene.Camera.transform.forward,pivot);
                    var a=chartScene.ScreenRay(cameraMouseStart,canvas);var b=chartScene.ScreenRay(e.mousePosition,canvas);
                    delta=plane.Raycast(a,out float first)&&plane.Raycast(b,out float last)?b.GetPoint(last)-a.GetPoint(first):Vector3.zero;
                }
                Vector3 eye=cameraEyeStart+(cameraHandle==0||e.shift?delta:Vector3.zero);
                Vector3 target=cameraTargetStart+(cameraHandle==1||e.shift?delta:Vector3.zero);
                for(int axis=0;axis<3;axis++)
                {
                    ChartDocument.PutF(cameraDragKey,43+axis*4,eye[axis]*(axis==2?-1:1));
                    ChartDocument.PutF(cameraDragKey,31+axis*4,target[axis]*(axis==2?-1:1));
                }
                doc.Sections[4]=ChartTables.Write(cameraDragFrames,59);
                tableSelection=cameraDragFrames.IndexOf(cameraDragKey);
                chartScene.RefreshCamera(doc.Sections[4]);dirty=true;e.Use();return true;
            }
            if(e.type==EventType.MouseUp&&cameraDragging)
            {cameraDragging=false;cameraDragKey=null;chartScene.LockView=false;GUIUtility.hotControl=0;
                if(cameraDragChanged)SetDirty(true);cameraDragChanged=false;e.Use();return true;}
            return false;
        }
    }
}
