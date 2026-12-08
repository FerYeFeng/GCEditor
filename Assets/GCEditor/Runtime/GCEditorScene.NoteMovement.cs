using System;
using System.Collections.Generic;
using System.Linq;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    internal static class NoteMovementTiming
    {
        internal struct Window
        {
            internal int AppearFrame,StartFrame,EndFrame;
            internal float BeatMilliseconds,Distance;
            internal bool Timed;
            internal bool HasSpan=>Timed&&EndFrame>StartFrame;
            internal double Seconds=>HasSpan?(EndFrame-StartFrame)/60d:0;
            internal double Speed=>HasSpan?Math.Abs(Distance)/Seconds:0;
        }
        internal static Window Read(ChartDocument document,Note note)
        {
            double bpm=120,latest=double.NegativeInfinity;
            foreach(var tempo in document.Tempos)
                if(tempo.Time<=note.Time&&tempo.Time>=latest&&tempo.Bpm>0)
                {latest=tempo.Time;bpm=tempo.Bpm;}
            var raw=document.Record(note);
            var e=new Native.Chart.Event{Type=(byte)note.Type,Milliseconds=(int)Math.Round(note.Time),
                BeatMilliseconds=(float)(60000/bpm),AppearBeats=(float)note.Appear,
                MotionStartBeats=ChartDocument.F(raw,43),MotionEndBeats=ChartDocument.F(raw,47),
                MotionDistance=ChartDocument.F(raw,25),DirectionFlagsA=raw[37]};
            var result=new Window{BeatMilliseconds=e.BeatMilliseconds,Distance=e.MotionDistance,
                Timed=!note.HiddenType&&NotePlacement.SupportsMovement(note.Type)&&e.DirectionFlagsA!=0};
            if(!Finite(e.AppearBeats)||!Finite(e.MotionStartBeats)||!Finite(e.MotionEndBeats)||
                !Finite(e.MotionDistance)||!Finite(e.BeatMilliseconds)||e.BeatMilliseconds<=0)
            {result.Timed=false;return result;}
            var motion=new Native.WindowsNoteMotion(e);
            motion.MovementFrames(e.BeatMilliseconds,out result.StartFrame,out result.EndFrame);
            result.AppearFrame=motion.AppearFrame;
            return result;
        }
        static bool Finite(double value)=>!double.IsNaN(value)&&!double.IsInfinity(value);
        internal static bool SetSpeed(ChartDocument document,Note note,double speed)
        {
            var window=Read(document,note);
            if(!window.HasSpan||!Finite(speed)||speed<0||speed*window.Seconds>100000)return false;
            note.Raw=document.Record(note);
            ChartDocument.PutF(note.Raw,25,(float)(speed*window.Seconds*(window.Distance<0?-1:1)));
            return true;
        }
        internal static bool SetDuration(ChartDocument document,Note note,double seconds)
        {
            var window=Read(document,note);
            if(!window.Timed||!Finite(seconds)||seconds<=0||window.EndFrame<=window.AppearFrame)return false;
            double frames=Math.Max(1,Math.Min(window.EndFrame-window.AppearFrame,Math.Round(seconds*60)));
            double start=window.EndFrame-frames;
            // Stay inside the intended native frame despite float-to-int truncation.
            float delay=(float)((start-window.AppearFrame+.25)/(window.BeatMilliseconds*(1/(1000f/60f))));
            note.Raw=document.Record(note);ChartDocument.PutF(note.Raw,43,delay);
            return true;
        }
    }

    public sealed partial class GCEditorScene
    {
        NativeCamera noteMovementCamera;
        ChartDocument noteMovementDocument;
        int noteMovementRevision=-1;
        void NoteMovementCameraPose(out Vector3 eye,out Vector3 target,out Vector3 up,out float perspective)
        {
            var camera=chartScene?.Camera;
            if(camera)
            {
                eye=camera.transform.position;target=eye+camera.transform.forward;
                up=camera.transform.up;perspective=camera.orthographic?0:1;
                return;
            }
            if(noteMovementCamera==null||noteMovementDocument!=doc||noteMovementRevision!=previewRevision)
            {
                noteMovementCamera=new NativeCamera(doc.Sections[4],seconds=>ChartEditing.RailWorld(RailPosition(seconds*1000)));
                noteMovementDocument=doc;noteMovementRevision=previewRevision;
            }
            noteMovementCamera.Sample(cursor/1000,out eye,out target,out up,out perspective);
        }
        double NoteMovementAngle(Note note)
        {
            ChartEditing.WorldMovementAngles(note,out double yaw,out _);return yaw;
        }
        void SetNoteMovementAngle(Note note,double angle)
        {
            ChartEditing.WorldMovementAngles(note,out _,out double pitch);
            ChartEditing.SetWorldMovementAngles(note,angle,pitch);
        }
        void SetNoteMovementAngles(IEnumerable<Note> notes,double angle)
        {
            foreach(var note in notes)SetNoteMovementAngle(note,angle);
        }
        void AlignNoteMovement(IEnumerable<Note> notes)
        {
            notes=notes.Where(n=>NotePlacement.SupportsMovement(n.Type)).ToArray();
            var first=notes.FirstOrDefault();if(first==null)return;
            ChartEditing.WorldMovementAngles(first,out double yaw,out double pitch);
            foreach(var note in notes)ChartEditing.SetWorldMovementAngles(note,yaw,pitch);
        }
        void SetNoteFreeMovementPlane(IEnumerable<Note> notes,bool enabled)
        {
            NoteMovementCameraPose(out var eye,out var target,out var up,out _);
            ChartEditing.SetNoteMovementFreePlane(notes.Where(n=>NotePlacement.SupportsMovement(n.Type)),enabled,eye,target,up);
        }
        void SetNoteMovementEnabled(IEnumerable<Note> notes,bool enabled)
        {
            foreach(var note in notes)
            {
                if(!NotePlacement.SupportsMovement(note.Type))continue;
                EnsureRaw(note);
                bool wasEnabled=note.Raw[37]!=0;
                note.Raw[37]=enabled?(wasEnabled?note.Raw[37]:(byte)1):(byte)0;
            }
        }
        void DrawNoteMovement(List<Note> notes)
        {
            if(notes.Count==0)return;
            UiLayout.SectionHeader("音符移动",UiStyles.Motion);
            notes=notes.FindAll(n=>NotePlacement.SupportsMovement(n.Type));
            if(notes.Count==0)
            {
                using(new UiDraw.DisabledScope(true))UiLayout.Toggle("启用移动",false);
                return;
            }
            byte[] raw=doc.Record(notes[0]);
            UiDraw.showMixedValue=notes.Exists(n=>(doc.Record(n)[37]!=0)!=(raw[37]!=0));
            UiDraw.BeginChangeCheck();
            bool enabled=UiLayout.Toggle("启用移动",raw[37]!=0);
            if(UiDraw.EndChangeCheck())Change(()=>SetNoteMovementEnabled(notes,enabled));
            UiDraw.showMixedValue=false;
            if(notes.Exists(n=>NotePlacement.Directional(n.Type)))
                GUILayout.Label("箭头与移动方向联动",UiStyles.miniLabel);
            double angle=NoteMovementAngle(notes[0]);
            UiDraw.showMixedValue=notes.Exists(n=>Math.Abs((NoteMovementAngle(n)-angle+540)%360-180)>.1);
            Field("世界水平角（°）",angle,v=>SetNoteMovementAngles(notes,v));
            ChartEditing.WorldMovementAngles(notes[0],out _,out double pitch);
            UiDraw.showMixedValue=notes.Exists(n=>{
                ChartEditing.WorldMovementAngles(n,out _,out double p);return Math.Abs(p-pitch)>.1;});
            Field("世界仰角（°）",pitch,v=>{
                foreach(var note in notes)ChartEditing.SetWorldMovementAngles(note,NoteMovementAngle(note),v);});
            UiDraw.showMixedValue=false;
            railMovementOffset=UiLayout.DelayedDoubleField("沿线偏转（°）",railMovementOffset);
            if(double.IsNaN(railMovementOffset)||double.IsInfinity(railMovementOffset))railMovementOffset=0;
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("从轨迹外侧移入"))Change(()=>{
                    foreach(var note in notes)ChartEditing.SetRailNormalMovement(doc,note,false,railMovementOffset);});
                if(GUILayout.Button("从轨迹内侧移入"))Change(()=>{
                    foreach(var note in notes)ChartEditing.SetRailNormalMovement(doc,note,true,railMovementOffset);});
            }
            var timed=notes.FindAll(n=>n.Type!=10&&!n.HiddenType);
            if(timed.Count==0)
            {
                if(notes.Exists(n=>n.Type==10))GUILayout.Label("移动方式：持续轨迹",UiStyles.miniLabel);
                return;
            }
            notes=timed;raw=doc.Record(notes[0]);
            if(!enabled&&notes.TrueForAll(n=>doc.Record(n)[37]==0))return;
            int mode=ChartDocument.I(raw,63)>0?1:0;
            UiDraw.showMixedValue=notes.Exists(n=>(ChartDocument.I(doc.Record(n),63)>0)!=(mode==1));
            UiDraw.BeginChangeCheck();
            int nextMode=UiLayout.Popup("移动方式",mode,new[]{"偏移接近","往返摆动"});
            if(UiDraw.EndChangeCheck())EditNoteBytes(notes,b=>{
                ChartDocument.PutI(b,63,nextMode==1?2:0);
                if(Math.Abs(ChartDocument.F(b,25))<.0001f)ChartDocument.PutF(b,25,12);
                if(nextMode==1&&Math.Abs(ChartDocument.F(b,67))<.0001f)ChartDocument.PutF(b,67,1);
            });
            UiDraw.showMixedValue=false;
            MovementField("偏移距离",notes,25);
            DrawMovementTiming(notes,mode==1);
            if(mode==1)
            {
                UiDraw.BeginChangeCheck();
                UiDraw.showMixedValue=notes.Exists(n=>ChartDocument.I(doc.Record(n),63)!=ChartDocument.I(raw,63));
                int oscillations=UiLayout.DelayedIntField("往返次数",ChartDocument.I(raw,63));
                if(UiDraw.EndChangeCheck())Change(()=>{
                    foreach(var note in notes){EnsureRaw(note);ChartDocument.PutI(note.Raw,63,Math.Max(0,Math.Min(1024,oscillations)));}
                });
                UiDraw.showMixedValue=false;
                MovementField("摆动幅度",notes,67,true,2);
            }
            noteMovementAdvanced=UiLayout.Foldout(noteMovementAdvanced,"移动时间细节");
            if(!noteMovementAdvanced)return;
            MovementField("开始等待（拍）",notes,43,true);
            MovementField("提前到达（拍）",notes,47,true);
        }
        double railMovementOffset;
        void DrawMovementTiming(List<Note> notes,bool oscillating)
        {
            var window=NoteMovementTiming.Read(doc,notes[0]);
            bool canSpeed=notes.Exists(n=>NoteMovementTiming.Read(doc,n).HasSpan);
            using(new UiDraw.DisabledScope(!canSpeed))
            {
                UiDraw.showMixedValue=notes.Exists(n=>Math.Abs(NoteMovementTiming.Read(doc,n).Speed-window.Speed)>.001);
                UiDraw.BeginChangeCheck();
                double speed=UiLayout.DelayedDoubleField(oscillating?"基准速度（单位/秒）":"移动速度（单位/秒）",window.Speed);
                if(UiDraw.EndChangeCheck()&&!double.IsNaN(speed)&&!double.IsInfinity(speed)&&speed>=0)
                    Change(()=>{
                        int changed=0;foreach(var note in notes)if(NoteMovementTiming.SetSpeed(doc,note,speed))changed++;
                        status=changed==0?"当前音符没有可用的移动时段，请先调整出现拍与移动时长。":
                            "已设置 "+changed+" 个音符的速度，保留移动起止时间并调整偏移距离。";
                    });
                UiDraw.showMixedValue=false;
            }
            UiDraw.showMixedValue=notes.Exists(n=>Math.Abs(NoteMovementTiming.Read(doc,n).Seconds-window.Seconds)>.001);
            UiDraw.BeginChangeCheck();
            double duration=UiLayout.DelayedDoubleField("移动时长（秒）",window.Seconds);
            if(UiDraw.EndChangeCheck()&&!double.IsNaN(duration)&&!double.IsInfinity(duration)&&duration>0)
                Change(()=>{
                    int changed=0;foreach(var note in notes)if(NoteMovementTiming.SetDuration(doc,note,duration))changed++;
                    status=changed==0?"当前音符没有可用的移动时段，请先启用移动并检查出现拍。":
                        "已设置 "+changed+" 个音符的移动时长，按游戏的 60 帧精度保存。";
                });
            UiDraw.showMixedValue=false;
        }
        void MovementField(string label,List<Note> notes,int offset,bool positive=false,float maximum=100000)
        {
            float value=ChartDocument.F(doc.Record(notes[0]),offset);
            UiDraw.showMixedValue=notes.Exists(n=>ChartDocument.F(doc.Record(n),offset)!=value);
            UiDraw.BeginChangeCheck();
            double next=UiLayout.DelayedDoubleField(label,value);
            if(UiDraw.EndChangeCheck()&&!double.IsNaN(next)&&!double.IsInfinity(next))
                Change(()=>{foreach(var note in notes){EnsureRaw(note);ChartDocument.PutF(note.Raw,offset,
                    (float)Math.Max(positive?0:-maximum,Math.Min(maximum,next)));}});
            UiDraw.showMixedValue=false;
        }
    }
}
