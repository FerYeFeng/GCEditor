using System;
using System.Collections.Generic;
using System.Linq;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    public sealed partial class GCEditorScene
    {
        double[] clipboardBeats=new double[0];
        RailPoint railRangeAnchor;
        bool noteMarquee;
        Vector2 marqueeStart,marqueeEnd;
        HashSet<string> marqueeSelection,marqueeBeforeSelection;
        void CancelNoteSelectionBox()
        {
            var previous=noteMarquee?marqueeBeforeSelection:musicBoxBeforeSelection;
            selected.Clear();if(previous!=null)selected.UnionWith(previous);
            noteMarquee=musicBox=false;
        }
        List<Note> ChosenNotes()=>doc.Notes.Where(n=>n.Type!=0&&n.Type!=14&&selected.Contains(n.Id)).ToList();
        Note NoteGroupDragAnchor(IEnumerable<Note> candidates)
            =>selected.Count>1?candidates.FirstOrDefault(n=>selected.Contains(n.Id)):null;
        bool CanResizeNoteTail(Note note)
            =>selected.Count==1&&selected.Contains(note.Id)&&doc.Sustained(note);
        bool auditioning,auditionLoop;
        double auditionReturn,auditionStart,auditionEnd;
        void ApplyNoteType(IEnumerable<Note> notes,int type)
        {
            foreach(var note in notes)
            {
                int previousType=note.Type;
                note.Type=type;
                if(previousType!=type&&!NotePlacement.SupportsMovement(type))
                    note.HasMovementDirection=note.MovementFreePlane=false;
                if(!ChartEditing.CanHideNote(note))note.Hidden=false;
                note.Raw=doc.Record(note);
                if(doc.Sustained(note)&&note.Duration<=0)note.Duration=1;
                if(NotePlacement.Directional(type))SetNoteInputAngle(note,previousType==3&&type==10?0:NoteViewAngle(note));
                doc.Length=Math.Max(doc.Length,doc.NoteEnd(note)+1000);
            }
        }
        void SetNotePaintType(int index,bool replace)
        {
            if(index<0||index>=styleTypes.Length)return;
            int type=styleTypes[index];
            if(replace)
            {
                var notes=ChosenNotes();
                if(notes.Count==0){status="先选择要更换类型的音符";return;}
                Change(()=>ApplyNoteType(notes,type));
                status="已将 "+notes.Count+" 个音符改为"+doc.Names[type];return;
            }
            if(!musicNoteFocus&&ViewportMode!=0)SetViewportMode(0);
            newType=type;tool=1;timelineAddNotes=true;
            status="新增："+doc.Names[type];
        }
        void JumpNoteGroup(bool previous)
        {
            var notes=ChartEditing.AdjacentNoteGroup(doc.Notes,cursor,previous);
            if(notes.Length==0){status=previous?"前面没有音符了":"后面没有音符了";return;}
            Stop();Seek(notes[0].Time);
            selected.Clear();foreach(var note in notes)selected.Add(note.Id);
            eventFocus=false;musicNoteFocus=true;
            musicSelectionAnchor=notes[0].Id;
            status="已定位 "+FormatTime(cursor)+" · "+notes.Length+" 个音符";
        }
        void FitMusicSelection(bool wholeChart=false)
        {
            var notes=wholeChart?new List<Note>():ChosenNotes();
            double first=notes.Count>0?notes.Min(n=>n.Time):0,last=notes.Count>0?notes.Max(n=>doc.NoteEnd(n)):doc.Length;
            Stop();
            zoom=MusicTimelineGeometry.FitZoom(first,last,timelineWidth);
            follow=true;
            Seek(first+timelineWidth/zoom*150);
            if(!wholeChart){eventFocus=false;musicNoteFocus=true;}
            status=notes.Count>0?"时轴已适合所选音符":"时轴已显示整首谱面";
        }
        void BeginAudition()
        {
            if(auditioning){Stop();return;}
            var notes=ChosenNotes();
            ChartEditing.AuditionRange(doc,notes,cursor,out double start,out double end);
            if(end<=start){status="当前位置没有可试听的范围";return;}
            double origin=cursor;bool wasLooping=looping;
            Stop();looping=false;Seek(start);
            auditionReturn=origin;auditionStart=start;auditionEnd=end;auditionLoop=wasLooping;auditioning=true;
            TogglePlay();status="临时试听 · 结束后返回原位置";
        }
        bool NoteWorkflowShortcut(Event e,bool ctrl)
        {
            if(GUIUtility.hotControl!=0||eventFocus&&!musicNoteFocus||(!musicNoteFocus&&ViewportMode!=0))return false;
            if(ctrl)return false;
            if(e.keyCode>=KeyCode.Alpha1&&e.keyCode<=KeyCode.Alpha8)
            {SetNotePaintType((int)e.keyCode-(int)KeyCode.Alpha1,e.shift);return true;}
            switch(e.keyCode)
            {
                case KeyCode.Tab:JumpNoteGroup(e.shift);return true;
                case KeyCode.Space:if(e.shift){BeginAudition();return true;}return false;
                case KeyCode.F:if(musicNoteFocus){FitMusicSelection();return true;}return false;
                case KeyCode.Escape:if(auditioning){Stop();status="试听已结束，已返回原位置";return true;}return false;
                default:return false;
            }
        }
        void DrawMusicQuickActions(Rect ruler)
        {
            if(ruler.width<380)return;
            const float width=166;
            Rect area=new Rect(ruler.xMax-width,ruler.y,width,20);
            UiDraw.DrawRect(area,new Color(.1f,.11f,.12f));
            bool oldEnabled=GUI.enabled;
            GUI.enabled=oldEnabled&&placedNote==null&&!musicNoteDragging&&!musicBox&&!scrubbingTimeline;
            if(GUI.Button(new Rect(area.x,area.y,24,20),new GUIContent("‹","上一组音符 (Shift+Tab)"),UiStyles.toolbarButton))JumpNoteGroup(true);
            if(GUI.Button(new Rect(area.x+25,area.y,24,20),new GUIContent("›","下一组音符 (Tab)"),UiStyles.toolbarButton))JumpNoteGroup(false);
            if(GUI.Button(new Rect(area.x+52,area.y,52,20),new GUIContent(auditioning?"返回":"试听","带一拍预备；试听后返回原位置 (Shift+Space)"),UiStyles.toolbarButton))BeginAudition();
            if(GUI.Button(new Rect(area.x+107,area.y,58,20),new GUIContent("适合选段","缩放时轴以显示完整选段；未选中时显示全曲 (F)"),UiStyles.toolbarButton))FitMusicSelection();
            GUI.enabled=oldEnabled;
        }
        void DrawMusicRange(Rect wave)
        {
            if(Event.current.type!=EventType.Repaint)return;
            bool range=auditioning||looping;
            if(!range&&selected.Count==0)return;
            var notes=range?null:ChosenNotes();
            if(!range&&notes.Count==0)return;
            double first=auditioning?auditionStart:looping?loopA:notes.Min(n=>n.Time);
            double last=auditioning?auditionEnd:looping?loopB:notes.Max(n=>doc.NoteEnd(n));
            float left=Mathf.Clamp(X(first),wave.x,wave.xMax),right=Mathf.Clamp(X(last),wave.x,wave.xMax);
            if(last<AtX(wave.x)||first>AtX(wave.xMax))return;
            Color color=range?new Color(1,.73f,.27f):new Color(.3f,.79f,.72f);
            UiDraw.DrawRect(new Rect(left,wave.y,Math.Max(2,right-left),wave.height),color*new Color(1,1,1,.12f));
            foreach(var edge in new[]{(time:first,label:range?"A":""),(time:last,label:range?"B":"")})
            {
                float x=X(edge.time);
                if(x<wave.x||x>wave.xMax)continue;
                UiDraw.DrawRect(new Rect(x,wave.y,1,wave.height),color);
                if(edge.label.Length>0)GUI.Label(new Rect(x+3,wave.y,16,18),edge.label,UiStyles.miniLabel);
            }
        }
        void SelectNotes(Func<Note,bool> predicate)
        {
            eventFocus=false;
            selected.Clear();
            foreach(var note in doc.Notes.Where(n=>n.Type!=0&&n.Type!=14&&predicate(n)))selected.Add(note.Id);
            
        }
        void RepeatNotes(int copies)
        {
            var notes=ChosenNotes();if(notes.Count==0)return;
            Change(()=>{
                var added=ChartEditing.Repeat(doc,notes,copies);
                if(added.Count>0){selected.Clear();foreach(var note in added)selected.Add(note.Id);}
                status="重复选段：新增 "+added.Count+" 个音符";
            });
        }
        void ShiftNotes(double beats)
        {
            var notes=ChosenNotes();if(notes.Count==0)return;
            Change(()=>ChartEditing.Shift(doc,notes,beats));
        }
        void SampleNote(Note note)
        {
            if(note==null||note.Type==0||note.Type==14)return;
            eventFocus=false;doc.BrushTemplate=note.Clone();doc.BrushUsesCustomColor=true;newType=note.Type;tool=1;
            status="已取样："+doc.Names[note.Type]+"，包含颜色、外观、移动和特效";
        }
        void LoopChosenNotes()
        {
            var notes=ChosenNotes();if(notes.Count==0)return;
            loopA=Math.Max(0,doc.Time(Math.Floor(notes.Min(n=>doc.Beat(n.Time))/4)*4));
            double end=notes.Max(n=>doc.Beat(doc.NoteEnd(n)));
            double afterLastStart=(Math.Floor(notes.Max(n=>doc.Beat(n.Time))/4+1e-8)+1)*4;
            loopB=Math.Min(doc.Length,doc.Time(Math.Max(afterLastStart,Math.Ceiling(end/4-1e-8)*4)));
            looping=true;Seek(loopA);if(!playing)TogglePlay();
        }
        double NoteViewAngle(Note note)=>chartScene?.NoteDirectionAngle(note)??note.Yaw;
        bool directionSnap=true,autoSeparateSlides=true;
        double slidePairAngle=NotePlacement.DefaultSlidePairAngle;
        void SetNoteInputAngle(Note note,double angle)
            =>SetNoteViewAngle(note,NotePlacement.SnapAngle(angle,directionSnap));
        void SeparateSlidePairs(IEnumerable<Note> changed)
        {
            if(!autoSeparateSlides)return;
            int count=ChartEditing.SeparateSlidePairs(doc.Notes,changed,NoteViewAngle,SetNoteViewAngle,slidePairAngle);
            if(count>0)status="已展开 "+count+" 组同向双滑，夹角 "+slidePairAngle.ToString("0.#")+"°";
        }
        bool CanAddSlidePair(Note note)=>ChartEditing.PairSlide(note)&&doc.Notes.Contains(note)&&
            ChartEditing.CanPlaceSlide(doc.Notes,note);
        void SelectNoteGroup(Note note)
        {
            if(!selected.Contains(note.Id))selected.Clear();
            selected.Add(note.Id);
            if(!ChartEditing.PairSlide(note))return;
            var stack=doc.Notes.Where(n=>ChartEditing.PairSlide(n)&&ChartEditing.SameSlideMoment(n,note)).Take(3).ToArray();
            if(stack.Length==2)foreach(var n in stack)selected.Add(n.Id);
        }
        void AddSlidePair(Note note)
        {
            if(!CanAddSlidePair(note))return;
            Change(()=>{
                var copy=note.Clone();doc.Notes.Add(copy);
                selected.Clear();selected.Add(note.Id);selected.Add(copy.Id);
                ChartEditing.SeparateSlidePairs(doc.Notes,new[]{copy},NoteViewAngle,SetNoteViewAngle,slidePairAngle);
                status="已添加同向双滑，夹角 "+slidePairAngle.ToString("0.#")+"°";
            });
        }
        void SetNoteViewAngle(Note note,double angle)
        {
            if(chartScene!=null)chartScene.SetNoteDirectionAngle(note,angle);else note.Yaw=(angle%360+360)%360;
        }
        void SetSelectedNoteDirection(List<Note> notes,double angle)
        {
            if(double.IsNaN(angle)||double.IsInfinity(angle))return;
            var pair=ChartEditing.SelectedSlidePair(doc.Notes,notes);
            if(pair.Length==2)
                ChartEditing.RotateSlidePair(pair,NoteViewAngle,SetNoteViewAngle,NotePlacement.SnapAngle(angle,directionSnap));
            else foreach(var note in notes.Where(n=>NotePlacement.Directional(n.Type)))SetNoteInputAngle(note,angle);
        }
        void MirrorNoteSelection(List<Note> notes,bool vertical=false)
        {
            Change(()=>{
                foreach(var note in notes)
                {
                    if(!NotePlacement.Directional(note.Type))continue;
                    double angle=NoteViewAngle(note);
                    SetNoteViewAngle(note,vertical?180-angle:-angle);
                }
            });
        }
        void AddNoteConveniences(UiMenu menu)
        {
            bool chosen=ChosenNotes().Count>0;
            AddConvenience(menu,"重复一次",chosen,()=>RepeatNotes(1));
            AddConvenience(menu,"移到播放头",chosen,()=>{
                var notes=ChosenNotes();ShiftNotes(doc.Beat(Snap(cursor))-notes.Min(n=>doc.Beat(n.Time)));
            });
            AddConvenience(menu,"吸附到当前网格",chosen,()=>{
                var notes=ChosenNotes();Change(()=>ChartEditing.QuantizeStep(doc,notes,GridBeatStep));
            });
            AddConvenience(menu,"左右镜像",ChosenNotes().Count>1&&ChosenNotes().Any(n=>NotePlacement.Directional(n.Type)),()=>{
                MirrorNoteSelection(ChosenNotes());
            });
            AddConvenience(menu,"上下翻转",ChosenNotes().Count>1&&ChosenNotes().Any(n=>NotePlacement.Directional(n.Type)),
                ()=>MirrorNoteSelection(ChosenNotes(),true));
            AddConvenience(menu,"取为画笔样式",ChosenNotes().Count==1,()=>SampleNote(ChosenNotes()[0]));
            AddConvenience(menu,"循环试听选段",chosen,LoopChosenNotes);
        }
        void ShowNoteWheel(Note target)
        {
            if(target!=null&&!selected.Contains(target.Id))SelectNoteGroup(target);
            var notes=ChosenNotes();
            var menu=new UiMenu();
            if(notes.Count>0)
            {
                menu.AddItem(new GUIContent("属性"),false,()=>{tab=0;showInspector=true;focusPreview=false;});
                menu.AddItem(new GUIContent("复制"),false,Copy);
                menu.AddItem(new GUIContent("重复一次"),false,()=>RepeatNotes(1));
                if(notes.Count==1&&CanAddSlidePair(notes[0]))
                    menu.AddItem(new GUIContent("同向双滑"),false,()=>AddSlidePair(notes[0]));
                if(notes.Count>1&&notes.Any(n=>NotePlacement.Directional(n.Type)))
                {
                    menu.AddItem(new GUIContent("左右镜像"),false,()=>MirrorNoteSelection(notes));
                    menu.AddItem(new GUIContent("上下翻转"),false,()=>MirrorNoteSelection(notes,true));
                }
                menu.AddItem(new GUIContent("删除"),false,Delete);
            }
            if(clipboard.Count>0)menu.AddItem(new GUIContent("粘贴"),false,Paste);
            if(notes.Count==0)
                menu.AddItem(new GUIContent("音符工具"),false,()=>{SetViewportMode(0);tool=1;timelineAddNotes=true;});
            menu.ShowAsWheel();
        }
        static void AddConvenience(UiMenu menu,string text,bool enabled,Action action)
        {
            if(enabled)menu.AddItem(new GUIContent(text),false,()=>action());
            else menu.AddDisabledItem(new GUIContent(text));
        }
        void ShowConveniences()
        {
            var menu=new UiMenu();
            if(editRail)AddRailConveniences(menu);else AddNoteConveniences(menu);
            menu.ShowAsWheel();
        }
        void DrawNoteSelectionActions(Rect canvas)
        {
            if(ViewportMode!=0||playing||selected.Count==0)return;
            float x=canvas.x+12,y=canvas.y+10;
            GUI.Label(new Rect(x,y,126,26),"已选中 "+selected.Count+" 个音符",UiStyles.boldLabel);
            if(canvas.width<360)return;
            if(GUI.Button(new Rect(x+128,y,30,24),ToolIcon("TreeEditor.Duplicate","接着重复选段一次 (Ctrl+D)"),UiStyles.toolbarButton))RepeatNotes(1);
            if(GUI.Button(new Rect(x+162,y,30,24),ToolIcon("Animation.Play","循环试听选段"),UiStyles.toolbarButton))LoopChosenNotes();
            if(GUI.Button(new Rect(x+196,y,48,24),new GUIContent("便捷","选段移动、吸附、镜像与选择"),UiStyles.toolbarButton))ShowConveniences();
        }
        void AddRailConveniences(UiMenu menu)
        {
            int index=railSelection;
            bool valid=index>=0&&index<doc.Rail.Count;
            AddConvenience(menu,"与前节点之间插点",valid&&index>0&&doc.Rail[index].Time-doc.Rail[index-1].Time>=2,()=>InsertRailMidpoint(index-1));
            AddConvenience(menu,"与后节点之间插点",valid&&index+1<doc.Rail.Count&&doc.Rail[index+1].Time-doc.Rail[index].Time>=2,()=>InsertRailMidpoint(index));
            AddConvenience(menu,"标记区段起点",valid,()=>{railRangeAnchor=doc.Rail[index];});
            int anchor=railRangeAnchor==null?-1:doc.Rail.IndexOf(railRangeAnchor);
            bool range=ChartEditing.RailRange(doc.Rail,anchor,index);
            AddConvenience(menu,"拉直区段",range,()=>Change(()=>ChartEditing.ShapeRail(doc.Rail,anchor,index,false)));
            AddConvenience(menu,"平滑区段",range,()=>Change(()=>ChartEditing.ShapeRail(doc.Rail,anchor,index,true)));
            AddConvenience(menu,"速度属性",valid,()=>{tab=2;showInspector=true;focusPreview=false;});
            AddConvenience(menu,"跳到节点时间",valid,()=>Seek(doc.Rail[index].Time));
            AddConvenience(menu,"取消区段标记",anchor>=0,()=>railRangeAnchor=null);
        }
        void InsertRailMidpoint(int left)
        {
            if(left<0||left+1>=doc.Rail.Count)return;
            double time=Snap((doc.Rail[left].Time+doc.Rail[left+1].Time)/2);
            if(time-doc.Rail[left].Time<1||doc.Rail[left+1].Time-time<1)
            {status="该线段内没有可吸附的小节线；关闭吸附后可插入中点。";return;}
            InsertViewportRail(time);
        }
        bool HandleNoteMarquee(Rect canvas)
        {
            var e=Event.current;
            if(!noteMarquee)return false;
            if((e.type==EventType.MouseDrag||e.type==EventType.MouseUp)&&e.button==0)
            {
                marqueeEnd=e.mousePosition;
                Rect box=MarqueeRect();
                selected.Clear();foreach(var id in marqueeSelection)selected.Add(id);
                if(Vector2.Distance(marqueeStart,marqueeEnd)>4)
                {
                    foreach(var note in chartScene.NotesInRect(ClipRect(box,canvas),canvas))selected.Add(note.Id);
                }
                if(e.type==EventType.MouseUp)
                {
                    noteMarquee=false;
                    if(GUIUtility.hotControl==scenePointerControl)GUIUtility.hotControl=0;
                }
                e.Use();return true;
            }
            if(e.type==EventType.KeyDown&&e.keyCode==KeyCode.Escape)
            {
                CancelNoteSelectionBox();
                if(GUIUtility.hotControl==scenePointerControl)GUIUtility.hotControl=0;
                e.Use();return true;
            }
            if(e.type==EventType.Repaint)
            {
                var rect=MarqueeRect();
                UiDraw.DrawRect(rect,new Color(0,.8f,1,.12f));DrawBorder(rect,Color.cyan);
            }
            return false;
        }
        Rect MarqueeRect()=>Rect.MinMaxRect(Math.Min(marqueeStart.x,marqueeEnd.x),Math.Min(marqueeStart.y,marqueeEnd.y),
            Math.Max(marqueeStart.x,marqueeEnd.x),Math.Max(marqueeStart.y,marqueeEnd.y));
    }
}
