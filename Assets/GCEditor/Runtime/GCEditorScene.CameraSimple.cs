using System;
using System.Collections.Generic;
using System.Linq;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    internal static class CameraEditing
    {
        internal static byte[] CaptureView(Vector3 eye,Vector3 target,Vector3 cameraUp,bool orthographic,int time)
        {
            Vector3 forward=(target-eye).normalized;
            if(forward.sqrMagnitude<.5f)throw new System.IO.InvalidDataException("当前视角没有有效的观察方向。");
            var key=new byte[59];ChartDocument.PutI(key,0,time);
            key[4]=4;key[5]=1;key[30]=(byte)(orthographic?0:1);
            Vector3 reference=Mathf.Abs(forward.x)+Mathf.Abs(Mathf.Abs(forward.y)-1)+Mathf.Abs(forward.z)<.001f?
                Vector3.back:Vector3.up;
            Vector3 right=-Vector3.Cross(forward,reference).normalized;
            Vector3 up=Vector3.Cross(forward,right).normalized;
            ChartDocument.PutF(key,55,-Vector3.SignedAngle(up,cameraUp,forward));
            ChartDocument.PutF(key,6,Vector3.Distance(eye,target));
            for(int axis=0;axis<3;axis++)
            {
                float sign=axis==2?-1:1;
                ChartDocument.PutF(key,31+axis*4,target[axis]*sign);
                ChartDocument.PutF(key,43+axis*4,eye[axis]*sign);
            }
            return key;
        }
        internal static int ChangedChannels(byte[] current,byte[] previous)
        {
            if(previous==null)return 127;
            int mask=0;
            if((current[4]!=4||previous[4]!=4)&&Different(current,previous,6,6))mask|=1;
            if((current[4]==4||current[4]==5||previous[4]==4||previous[4]==5)&&Different(current,previous,43,3))mask|=2;
            if((current[4]==4||current[4]==6||previous[4]==4||previous[4]==6)&&Different(current,previous,31,3))mask|=4;
            if(Different(current,previous,55,1))mask|=8;
            if(current[30]!=previous[30])mask|=16;
            if(current[4]!=previous[4])mask|=32;
            if(current[5]!=previous[5])mask|=64;
            return mask;
        }
        static bool Different(byte[] current,byte[] previous,int offset,int count)
        {
            for(int i=0;i<count;i++)
            {
                float a=ChartDocument.F(current,offset+i*4),b=ChartDocument.F(previous,offset+i*4);
                if(a.Equals(b))continue;
                if(float.IsNaN(a)||float.IsNaN(b)||float.IsInfinity(a)||float.IsInfinity(b)||
                    Math.Abs(a-b)>Math.Max(.00001f,Math.Max(Math.Abs(a),Math.Abs(b))*.000001f))return true;
            }
            return false;
        }
        internal static Vector3 Orbit(Vector3 eye,Vector3 target)
        {
            Vector3 delta=eye-target;float distance=Math.Max(.1f,delta.magnitude);
            return new Vector3(distance,Mathf.Atan2(delta.x,-delta.z)*Mathf.Rad2Deg,
                Mathf.Asin(Mathf.Clamp(delta.y/distance,-1,1))*Mathf.Rad2Deg);
        }
        internal static void Pose(byte[] frame,Vector3 anchor,Vector3 offset,Vector3 orbit,float roll,bool fixedView)
        {
            frame[4]=fixedView?(byte)4:(byte)0;
            ChartDocument.PutF(frame,6,Math.Max(.1f,orbit.x));ChartDocument.PutF(frame,10,orbit.y);ChartDocument.PutF(frame,14,orbit.z);
            ChartDocument.PutF(frame,55,roll);
            Vector3 native=Quaternion.AngleAxis(orbit.y,Vector3.up)*Quaternion.AngleAxis(-orbit.z,Vector3.right)*(Vector3.forward*Math.Max(.1f,orbit.x));
            Vector3 target=anchor+offset,eye=target+new Vector3(native.x,native.y,-native.z);
            for(int axis=0;axis<3;axis++)
            {
                float sign=axis==2?-1:1;
                ChartDocument.PutF(frame,18+axis*4,offset[axis]*sign);
                ChartDocument.PutF(frame,31+axis*4,target[axis]*sign);ChartDocument.PutF(frame,43+axis*4,eye[axis]*sign);
            }
        }
        internal static int Upsert(List<byte[]> frames,byte[] frame,int time)
        {
            ChartDocument.PutI(frame,0,time);int same=frames.FindIndex(k=>ChartDocument.I(k,0)==time);
            if(same<0)frames.Add(frame);else frames[same]=frame;
            frames.Sort((a,b)=>ChartDocument.I(a,0).CompareTo(ChartDocument.I(b,0)));return frames.IndexOf(frame);
        }
    }
    public sealed partial class GCEditorScene
    {
        bool cameraAdvanced,cameraTrackTimes=true;
        bool CameraWritesAtCursor=>modelAutoKey;
        byte[] cameraMarkerTable;
        List<byte[]> cameraMarkerFrames;
        readonly List<(int index,Vector3 point)> cameraScreenMarkers=new List<(int,Vector3)>();
        readonly HashSet<Vector2Int> cameraHandleCells=new HashSet<Vector2Int>();
        void CameraEditWindow(out double from,out double to)
        {
            if(displayRangeMode!=0)DisplayWindow(out from,out to);
            else ViewportFocus.Window(doc,cursor,focusBefore,focusAfter,out from,out to);
        }
        List<byte[]> CameraMarkerFrames()
        {
            if(!ReferenceEquals(cameraMarkerTable,doc.Sections[4]))
            {cameraMarkerTable=doc.Sections[4];cameraMarkerFrames=ChartTables.Read(cameraMarkerTable,59);}
            return cameraMarkerFrames;
        }
        void AddSimpleCameraKey(bool copyPrevious,double? atTime=null)
        {
            if(chartScene?.Camera==null)return;
            int time=atTime.HasValue?(int)Math.Round(SnapAnimation(atTime.Value)):AnimationKeyTime;
            var existing=CameraMarkerFrames();
            int exact=existing.FindIndex(k=>ChartDocument.I(k,0)==time);
            if(exact>=0){SelectCameraMarker(exact);status="此时间已有镜头关键帧，已选中。";return;}
            Change(()=>{
                var frames=ChartTables.Read(doc.Sections[4],59);
                var previous=frames.LastOrDefault(k=>ChartDocument.I(k,0)<time);
                byte[] key=copyPrevious&&previous!=null?(byte[])previous.Clone():chartScene.AuthoredCameraKey(time/1000d);
                tableSelection=CameraEditing.Upsert(frames,key,time);tableKind=0;
                doc.Sections[4]=ChartTables.Write(frames,59);
            });
            chartScene.RefreshCamera(doc.Sections[4]);SelectCameraMarker(tableSelection);
        }
        void SelectCameraMarker(int index)
        {
            var frames=CameraMarkerFrames();
            if(index<0||index>=frames.Count)return;
            CacheEventKeys();
            var key=eventKeys.FirstOrDefault(k=>k.Kind==0&&k.Index==index);
            if(key==null)return;
            eventSelection.Clear();SelectEvent(key);
            SeekAnimation(ChartDocument.I(frames[index],0));GUI.FocusControl(null);
        }
        void EditSimpleCamera(Vector3 orbit,Vector3 offset,float roll,bool fixedView)
        {
            if(!CanEditCameraPose())return;
            Change(()=>{
                var frames=ChartTables.Read(doc.Sections[4],59);
                int time=CameraWritesAtCursor?AnimationKeyTime:ChartDocument.I(frames[tableSelection],0);
                var basis=CameraWritesAtCursor?frames.LastOrDefault(k=>ChartDocument.I(k,0)<=time):frames[tableSelection];
                byte[] key=basis!=null?(byte[])basis.Clone():chartScene.CameraKey(AnimationTime/1000);
                CameraEditing.Pose(key,chartScene.TrackPosition(time/1000d),offset,orbit,roll,fixedView);
                tableSelection=CameraEditing.Upsert(frames,key,time);tableKind=0;
                doc.Sections[4]=ChartTables.Write(frames,59);
            });
            chartScene?.RefreshCamera(doc.Sections[4]);
        }
        void DrawSimpleCameraInspector()
        {
            if(chartScene?.Camera==null){GUILayout.Label("镜头预览正在准备…");return;}
            GUILayout.Label("镜头取景",UiStyles.boldLabel);
            GUILayout.Label("当前："+FormatTime(AnimationTime),UiStyles.miniLabel);
            using(new GUILayout.HorizontalScope())
            {
                DrawCameraEditTool();
                if(GUILayout.Button("添加关键帧"))AddSimpleCameraKey(false);
                if(GUILayout.Button("复制上一帧"))AddSimpleCameraKey(true);
            }
            if(nativeView==2)DrawRecordFreeCamera();
            var current=!modelAutoKey?
                (tableSelection>=0&&tableSelection<presentationRecords.Count?presentationRecords[tableSelection]:null):
                presentationRecords.LastOrDefault(k=>ChartDocument.I(k,0)<=AnimationKeyTime);
            double sample=!modelAutoKey&&current!=null?ChartDocument.I(current,0)/1000d:AnimationTime/1000;
            chartScene.AuthoredCamera(sample,out var eye,out var target,out _,out _);
            Vector3 orbit=CameraEditing.Orbit(eye,target),offset=target-chartScene.TrackPosition(sample);
            float roll=current==null?0:ChartDocument.F(current,55);
            UiDraw.BeginChangeCheck();
            int view=UiLayout.Popup("取景方式",current!=null&&current[4]==4?1:0,new[]{"跟随轨迹","固定取景"});
            orbit.x=(float)Math.Max(.1,UiLayout.DelayedDoubleField("远近距离",orbit.x));
            orbit.y=(float)UiLayout.DelayedDoubleField("左右角度",orbit.y);
            orbit.z=(float)Math.Max(-89.9,Math.Min(89.9,UiLayout.DelayedDoubleField("上下角度",orbit.z)));
            roll=(float)UiLayout.DelayedDoubleField("画面旋转",roll);
            offset=UiLayout.Vector3Field("取景中心偏移",offset);
            if(UiDraw.EndChangeCheck())EditSimpleCamera(orbit,offset,roll,view==1);
            if(current!=null)
            {
                UiDraw.BeginChangeCheck();
                int blend=UiLayout.Popup("到下一帧",current[5]==0?1:0,new[]{"平滑移动","直接切换"});
                if(UiDraw.EndChangeCheck())
                {
                    var frames=ChartTables.Read(doc.Sections[4],59);var key=(byte[])current.Clone();key[5]=(byte)(blend==0?1:0);
                    int time=modelAutoKey?AnimationKeyTime:ChartDocument.I(key,0);
                    Change(()=>{tableSelection=CameraEditing.Upsert(frames,key,time);doc.Sections[4]=ChartTables.Write(frames,59);});
                    chartScene.RefreshCamera(doc.Sections[4]);
                }
            }
            using(new GUILayout.HorizontalScope())
            {
                var previous=presentationRecords.LastOrDefault(k=>ChartDocument.I(k,0)<AnimationKeyTime);
                var next=presentationRecords.FirstOrDefault(k=>ChartDocument.I(k,0)>AnimationKeyTime);
                using(new UiDraw.DisabledScope(previous==null))if(GUILayout.Button("上一时间点")&&previous!=null){tableSelection=presentationRecords.IndexOf(previous);SeekAnimation(ChartDocument.I(previous,0));}
                using(new UiDraw.DisabledScope(next==null))if(GUILayout.Button("下一时间点")&&next!=null){tableSelection=presentationRecords.IndexOf(next);SeekAnimation(ChartDocument.I(next,0));}
            }
            int exact=presentationRecords.FindIndex(k=>ChartDocument.I(k,0)==AnimationKeyTime);
            using(new UiDraw.DisabledScope(exact<0||AnimationKeyTime==0))
                if(GUILayout.Button("删除当前时间点"))EditPresentation(()=>presentationRecords.RemoveAt(exact));
            if(GUILayout.Button("高级设置…"))cameraAdvanced=true;
        }
        bool DrawCameraTimeMarkers(Rect canvas)
        {
            if(chartScene?.Camera==null)return false;
            var frames=CameraMarkerFrames();
            CameraEditWindow(out double from,out double to);
            var e=Event.current;float nearest=12;int hover=-1;
            cameraScreenMarkers.Clear();cameraHandleCells.Clear();
            for(int i=0;cameraTrackTimes&&i<frames.Count;i++)
            {
                int time=ChartDocument.I(frames[i],0);
                if(time<from||time>to)continue;
                Vector3 point=chartScene.Project(chartScene.TrackPosition(time/1000d),canvas);
                if(point.z<=chartScene.Camera.nearClipPlane||!canvas.Contains(point))continue;
                cameraScreenMarkers.Add((i,point));
                float distance=Vector2.Distance(e.mousePosition,point);
                if(distance<nearest){nearest=distance;hover=i;}
            }
            GUI.BeginClip(canvas);OverlayDraw.BeginGUI();
            foreach(var marker in cameraScreenMarkers.OrderBy(k=>k.index==tableSelection||k.index==hover))
            {
                int i=marker.index;Vector3 point=marker.point;
                bool chosen=i==tableSelection,hovered=i==hover&&canvas.Contains(e.mousePosition);
                var cell=new Vector2Int(Mathf.FloorToInt(point.x/22),Mathf.FloorToInt(point.y/22));
                if(!cameraHandleCells.Add(cell)&&!chosen&&!hovered)continue;
                Vector2 center=(Vector2)point-canvas.position;
                float size=chosen?18:hovered?16:14;
                OverlayDraw.DiamondKey(new Rect(center.x-size*.5f,center.y-size*.5f,size,size),
                    hovered?Color.Lerp(UiStyles.Rail,Color.white,.45f):UiStyles.Rail,chosen);
            }
            OverlayDraw.EndGUI();GUI.EndClip();
            if(e.type==EventType.MouseDown&&e.button==0&&canvas.Contains(e.mousePosition)&&hover>=0&&!e.alt)
            {
                SelectCameraMarker(hover);e.Use();return true;
            }
            if(cameraEditTool==1&&e.type==EventType.MouseDown&&e.button==0&&canvas.Contains(e.mousePosition)&&!e.alt)
            {
                if(chartScene.PickTime(e.mousePosition,canvas,cursor,8000,out double time,out _))
                    AddSimpleCameraKey(false,time);
                else status="请点击轨迹放置镜头关键帧。";
                e.Use();return true;
            }
            return false;
        }
    }
}
