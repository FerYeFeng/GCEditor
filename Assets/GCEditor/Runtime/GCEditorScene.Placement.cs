using System;
using System.Linq;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    internal static class NotePlacement
    {
        internal static bool Directional(int type)=>type==2||type==10||type==11;
        internal static bool SupportsMovement(int type)=>type!=3&&type!=4&&type!=5&&type!=10&&type!=15;
        internal const double DefaultSlidePairAngle=20;
        internal static bool ConfirmOnRelease(bool sustained,bool dragged)=>!sustained&&dragged;
        internal static double SnapAngle(double angle,bool snap=true)
        {
            if(snap)angle=Math.Round(angle/45,MidpointRounding.AwayFromZero)*45;
            return (angle%360+360)%360;
        }
        internal static double Direction(Vector2 delta,bool snap)
        {
            double angle=Math.Atan2(delta.x,-delta.y)*180/Math.PI;
            return SnapAngle(angle,snap);
        }
        internal static double Duration(ChartDocument document,Note note,double end,double minimum)
        {
            var tempo=document.Tempos.LastOrDefault(t=>t.Time<=note.Time)??document.Tempos[0];
            return Math.Max(minimum,(end-note.Time)*tempo.Bpm/60000);
        }
        internal static double PickCost(float pixels,double time,double reference)
            =>pixels+(double.IsNaN(reference)?0:4*(1-Math.Exp(-Math.Abs(time-reference)/500)));
    }

    public sealed partial class GCEditorScene
    {
        // Hold slides use length first, then direction; the entire placement owns one undo entry.
        bool placementDirection,placementClick,placementDragged;
        bool timelinePlacement;
        double placementViewStart;
        Vector2 placementStart;
        void BeginNotePlacement(double time,Vector2 mouse)
        {
            timelinePlacement=false;
            Stop();
            placedNote=NewNote(time,newType);
            if(!ChartEditing.CanPlaceSlide(doc.Notes,placedNote))
            {placedNote=null;status="同一时刻最多两个滑动箭头；双向滑动已占两个。";return;}
            Change(()=>{
                doc.Notes.Add(placedNote);selected.Clear();selected.Add(placedNote.Id);
                doc.Length=Math.Max(doc.Length,doc.NoteEnd(placedNote)+1000);
            });
            if(!doc.Sustained(placedNote)&&!NotePlacement.Directional(placedNote.Type))
            {placedNote=null;return;}
            GUI.FocusControl(null);
            placementDirection=!doc.Sustained(placedNote);
            placementClick=placementDragged=false;placementStart=mouse;
            chartScene.LockView=true;GUIUtility.hotControl=scenePointerControl;
        }
        void UpdateNotePlacement(Rect canvas,Vector2 mouse,bool snapDirection)
        {
            if(placementDirection)
            {
                Vector3 head=chartScene.Project(chartScene.TrackPosition(placedNote.Time/1000),canvas);
                Vector2 delta=mouse-(Vector2)head;
                if(delta.sqrMagnitude>=16)SetNoteViewAngle(placedNote,NotePlacement.Direction(delta,snapDirection));
            }
            else if(chartScene.PickTime(mouse,canvas,cursor,8000,out double time,out _,48,
                placedNote.Time,doc.Length,doc.NoteEnd(placedNote)))
                placedNote.Duration=NotePlacement.Duration(doc,placedNote,Snap(time),snap?GridBeatStep:1.0/192);
            chartScene.PreviewNoteTimes();dirty=true;
        }
        void AdvanceNotePlacement()
        {
            if(!placementDirection&&NotePlacement.Directional(placedNote.Type))
            {
                placementDirection=true;placementClick=true;placementDragged=false;
                return;
            }
            FinishNotePlacement();
        }
        void FinishNotePlacement(bool releasePointer=true)
        {
            if(placedNote==null)return;
            SeparateSlidePairs(new[]{placedNote});
            doc.Length=Math.Max(doc.Length,doc.NoteEnd(placedNote)+1000);
            placedNote=null;placementClick=placementDragged=timelinePlacement=false;
            if(chartScene!=null)chartScene.LockView=false;
            if(releasePointer&&(GUIUtility.hotControl==scenePointerControl||GUIUtility.hotControl==timelinePointerControl))GUIUtility.hotControl=0;
            SetDirty(true);
        }
        bool HandleNotePlacement(Rect canvas)
        {
            if(placedNote==null||timelinePlacement)return false;
            var e=Event.current;
            if(e.type==EventType.MouseDown&&e.button==1)
            {UndoEdit();e.Use();return true;}
            if(e.type==EventType.MouseDrag&&e.button==0)
            {
                if(Vector2.Distance(e.mousePosition,placementStart)>=3)placementDragged=true;
                if(placementDragged)UpdateNotePlacement(canvas,e.mousePosition,directionSnap&&!e.shift);
                e.Use();
            }
            else if(e.type==EventType.MouseMove&&placementClick)
            {UpdateNotePlacement(canvas,e.mousePosition,directionSnap&&!e.shift);e.Use();}
            else if(e.type==EventType.MouseDown&&e.button==0&&placementClick)
            {UpdateNotePlacement(canvas,e.mousePosition,directionSnap&&!e.shift);AdvanceNotePlacement();e.Use();}
            else if(e.type==EventType.MouseUp&&e.button==0)
            {
                if(placementClick){e.Use();}
                else
                {
                    if(NotePlacement.ConfirmOnRelease(doc.Sustained(placedNote),placementDragged))
                    {UpdateNotePlacement(canvas,e.mousePosition,directionSnap&&!e.shift);AdvanceNotePlacement();}
                    else placementClick=true;
                    e.Use();
                }
            }
            else if(e.isMouse||e.type==EventType.ScrollWheel)e.Use();
            if(placedNote!=null)
            {
                var p=chartScene.Project(chartScene.TrackPosition(placedNote.Time/1000),canvas);
                if(p.z>0)
                {
                    DrawNoteIcon(new Rect(p.x-22,p.y-22,44,44),placedNote,NoteTint(placedNote));
                    string text=placementDirection?"方向 "+NoteViewAngle(placedNote).ToString("F0")+"°"+
                        (directionSnap?"  Shift：自由角度":""):
                        "长度 "+placedNote.Duration.ToString("0.###")+" 拍";
                    float width=Math.Min(290,canvas.width);
                    GUI.Label(new Rect(Mathf.Clamp(p.x+26,canvas.x,canvas.xMax-width),
                        Mathf.Clamp(p.y+24,canvas.y,canvas.yMax-26),width,26),text,UiStyles.whiteLabel);
                }
            }
            return true;
        }
    }
}
