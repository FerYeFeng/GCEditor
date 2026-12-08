using System;
using System.Collections.Generic;
using System.Linq;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    internal static class MusicTimelineGeometry
    {
        internal static double FollowStart(double time,float width,float zoom)=>time-width/zoom*350;
        internal static double ScrubTime(double start,float mouseX,float left,float zoom)
            =>start+(mouseX-left)/Math.Max(.0001f,zoom)*1000;
        internal static double ScrollStart(double start,float delta,float travel,double duration,double minimum)
            =>Math.Max(minimum,Math.Min(minimum+duration,start+delta/Math.Max(1,travel)*duration));
        internal static float ScrollThumbWidth(float width,double visible,double duration)
            =>Mathf.Clamp((float)(visible/Math.Max(1,duration+visible)*width),
                Math.Min(28,width*.5f),Math.Max(1,width-Math.Min(28,width*.25f)));
        internal static float FitZoom(double first,double last,float width)
            =>Mathf.Clamp((float)(Math.Max(1,width)*.6*1000/Math.Max(1000,last-first)),.05f,550);
    }
    public sealed partial class GCEditorScene
    {
        float timelineWidth=500;
        int timelineMode;
        bool showEventTimeline;
        readonly string[] laneNames={"单击","双击","滑动","长按","摇动","连打","双操作","其他"};
        readonly int[] laneTypes={1,9,2,3,4,5,15,0};
        readonly Color[] laneColors={
            new Color(.3f,.84f,.78f),new Color(1,.78f,.28f),new Color(.45f,.75f,1),
            new Color(.96f,.67f,.33f),new Color(.96f,.43f,.63f),new Color(.52f,.85f,.43f),
            new Color(.78f,.58f,.96f),new Color(.7f,.74f,.78f)};
        Rect grid, marquee;
        Vector2 dragOrigin;
        bool draggingNotes, resizingNote, selectingBox, dragChanged;
        double dragTime;
        Dictionary<string,double> originalTimes;
        Dictionary<string,int> originalTypes;
        string resizeId;
        double originalDuration;
        bool musicNoteDragging;
        bool timelineAddNotes;
        bool musicBlankClick;
        double musicBlankTime;
        Vector2 musicBlankMouse;
        bool musicBox,musicBoxChanged,musicNoteFocus;
        string musicSelectionAnchor;
        double musicBoxStart,musicBoxViewStart;
        HashSet<string> musicBoxSelection,musicBoxBeforeSelection;
        Vector2 musicBoxOrigin;
        double musicDragViewStart,scrubViewStart;
        float musicGestureZoom,musicGestureLeft;
        float scrubZoom;
        bool timelineScrollDragging,animationManualPan;
        bool timelineScrollAnimation;
        float timelineScrollMouse,timelineScrollTravel;
        double timelineScrollStart,timelineScrollMinimum;
        int previewPlane=3, railSelection=-1;
        float previewZoom=1;
        Vector2 previewPan;
        bool previewLocal=true, previewFollow=true;
        double previewAnchor;
        bool previewDragging, previewRailDragging;
        Vector2 lastPreviewMouse;
        int Lane(Note n)
        {
            switch(n.Type)
            {
                case 1:case 7:case 8:return 0;
                case 9:return 1;
                case 2:return 2;
                case 3:case 10:return 3;
                case 4:return 4;
                case 5:return 5;
                case 11:case 15:return 6;
                default:return 7;
            }
        }
        float X(double time) => grid.x+(float)((time-viewStart)/1000*zoom);
        double AtX(float x) => viewStart+(x-grid.x)/zoom*1000;
        void TimelineScrollbar(Rect rect,float range)
        {
            double minimum=-range*.35,duration=Math.Max(1,doc.Length);
            float thumbWidth=MusicTimelineGeometry.ScrollThumbWidth(rect.width,range,duration);
            float travel=Math.Max(1,rect.width-thumbWidth);
            float fraction=(float)Math.Max(0,Math.Min(1,(viewStart-minimum)/duration));
            Rect thumb=new Rect(rect.x+fraction*travel,rect.y+2,thumbWidth,Math.Max(1,rect.height-4));
            UiDraw.DrawRect(rect,new Color(.1f,.11f,.12f));
            UiDraw.DrawRect(thumb,timelineScrollDragging?new Color(.48f,.55f,.6f):new Color(.32f,.37f,.4f));
            var e=Event.current;
            if(e.type==EventType.MouseDown&&e.button==0&&GUIUtility.hotControl==0&&rect.Contains(e.mousePosition))
            {
                if(!thumb.Contains(e.mousePosition))
                    viewStart=MusicTimelineGeometry.ScrollStart(minimum,e.mousePosition.x-rect.x-thumbWidth*.5f,travel,duration,minimum);
                timelineScrollDragging=true;timelineScrollAnimation=drawingAnimationTimeline;
                timelineScrollMouse=e.mousePosition.x;timelineScrollStart=viewStart;timelineScrollTravel=travel;timelineScrollMinimum=minimum;
                if(drawingAnimationTimeline)animationManualPan=true;else follow=false;
                GUI.FocusControl(null);GUIUtility.hotControl=timelineScrollControl;e.Use();
            }
            if(!timelineScrollDragging||timelineScrollAnimation!=drawingAnimationTimeline||GUIUtility.hotControl!=timelineScrollControl)return;
            if(e.type==EventType.MouseDrag)
            {viewStart=MusicTimelineGeometry.ScrollStart(timelineScrollStart,e.mousePosition.x-timelineScrollMouse,timelineScrollTravel,duration,timelineScrollMinimum);e.Use();}
            if(e.type==EventType.MouseUp&&e.button==0)
            {timelineScrollDragging=false;GUIUtility.hotControl=0;e.Use();}
        }
        Rect NoteRect(Note n)
        {
            float h=grid.height/8;
            float length=doc.Sustained(n)?Math.Max(14,X(doc.NoteEnd(n))-X(n.Time)):14;
            return new Rect(X(n.Time)-7,grid.y+Lane(n)*h+h*.5f-8,length,16);
        }
        void DrawTimeline(Rect rect)
        {
            double songStart=viewStart,songTime=cursor;float songZoom=zoom,songWidth=timelineWidth;
            drawingAnimationTimeline=true;viewStart=animationViewStart;zoom=animationZoom;
            try{DrawAnimationTimeline(rect);}
            finally
            {
                animationViewStart=viewStart;animationZoom=zoom;
                drawingAnimationTimeline=false;viewStart=songStart;zoom=songZoom;timelineWidth=songWidth;
                if(follow&&playing&&cursor!=songTime)viewStart=MusicTimelineGeometry.FollowStart(cursor,timelineWidth,zoom);
            }
        }
        void DrawAnimationTimeline(Rect rect)
        {
            UiDraw.DrawRect(rect,new Color(.09f,.1f,.11f));
            GUILayout.BeginArea(new Rect(rect.x,rect.y,rect.width,32));
            using(new GUILayout.HorizontalScope(UiStyles.toolbar))
            {
                if(rect.width>850)GUILayout.Label(editModels?"物体动画":"演出关键帧",UiStyles.boldLabel,GUILayout.Width(90));
                if(GUILayout.Button("收起",UiStyles.toolbarButton,GUILayout.Width(44)))showEventTimeline=false;
                GUILayout.FlexibleSpace();
                DrawAnimationCommands(rect.width);
                if(rect.width>1000)
                {
                    GUILayout.Label("缩放",GUILayout.Width(28));
                    zoom=Mathf.Exp(GUILayout.HorizontalSlider(Mathf.Log(zoom),Mathf.Log(.05f),Mathf.Log(550),GUILayout.Width(78)));
                }
                if(GUILayout.Button(new GUIContent("⊡","显示全谱"),UiStyles.toolbarButton,GUILayout.Width(26)))
                    FitAnimationTimeline();
            }
            GUILayout.EndArea();
            GUILayout.BeginArea(new Rect(rect.x,rect.y+32,rect.width,32));
            using(new GUILayout.HorizontalScope(UiStyles.toolbar))
            {
                DrawAnimationTransport();
                GUILayout.FlexibleSpace();
                if(editModels||editCamera||editSky||editEffects)
                {
                    DrawAnimationRecording();
                    animationBeatSnap=GUILayout.Toolbar(animationBeatSnap?0:1,new[]{"按小节","按帧"},UiStyles.toolbarButton,GUILayout.Width(100))==0;
                    if(animationBeatSnap)DrawSnapControls();
                    else
                    {
                        int fps=UiLayout.Popup(Array.IndexOf(new[]{24,30,60},animationFps),new[]{"24 帧","30 帧","60 帧"},GUILayout.Width(74));
                        animationFps=new[]{24,30,60}[Mathf.Clamp(fps,0,2)];
                        GUILayout.FlexibleSpace();
                    }
                }
                else DrawSnapControls();
            }
            GUILayout.EndArea();
            Rect overview=new Rect(rect.x+72,rect.y+64,Math.Max(1,rect.width-94),12);
            UiDraw.DrawRect(overview,new Color(.17f,.19f,.2f));
            DrawTimelineOverview(overview);
            float range=(rect.width-94)/zoom*1000;
            var visible=new Rect(overview.x+(float)(viewStart/doc.Length*overview.width),overview.y,
                Mathf.Min(overview.width,(float)(range/doc.Length*overview.width)),overview.height);
            DrawBorder(visible,new Color(.8f,.86f,.9f));
            UiDraw.DrawRect(new Rect(overview.x+(float)(AnimationTime/doc.Length*overview.width),overview.y,2,12),Color.white);
            var ev=Event.current;
            if(ev.type==EventType.MouseDown&&overview.Contains(ev.mousePosition))
            { SeekAnimation((ev.mousePosition.x-overview.x)/overview.width*doc.Length); ev.Use(); }
            grid=new Rect(rect.x+72,rect.y+101,Math.Max(1,rect.width-94),Math.Max(1,rect.height-123));
            timelineWidth=grid.width;
            if(!scrubbingTimeline&&!animationManualPan&&!timelineScrollDragging)RevealAnimationPlayhead();
            var ruler=new Rect(grid.x,rect.y+78,grid.width,19);
            float laneHeight=EventLaneHeight;
            float trackHeight=laneHeight*eventLaneNames.Length;
            eventLaneScroll=HasAnimationCurves?0:Mathf.Clamp(eventLaneScroll,0,Math.Max(0,trackHeight-grid.height));
            if(!HasAnimationCurves&&trackHeight>grid.height)
                eventLaneScroll=GUI.VerticalScrollbar(new Rect(rect.xMax-15,grid.y,13,grid.height),eventLaneScroll,grid.height,0,trackHeight);
            for(int l=0;l<eventLaneNames.Length;l++)
            {
                var lane=new Rect(grid.x,grid.y+l*laneHeight-eventLaneScroll,grid.width,laneHeight);
                if(!grid.Overlaps(lane))continue;
                UiDraw.DrawRect(ClipRect(lane,grid),l%2==0?new Color(.14f,.15f,.16f):new Color(.12f,.13f,.14f));
                if(!HasAnimationCurves)
                {
                    Rect label=new Rect(rect.x+6,lane.y+laneHeight*.5f-9,65,20);
                    if(label.y<grid.y||label.yMax>grid.yMax)continue;
                    if(editModels&&!eventAllTracks)
                    {if(GUI.Button(label,eventLaneNames[l],UiStyles.toolbarButton)){stageChannel=l;stageKey=-1;}}
                    else if(CameraTracks)
                    {
                        var previous=GUI.backgroundColor;
                        if(cameraPropertyGroup==l)GUI.backgroundColor=laneColors[l%laneColors.Length];
                        if(GUI.Button(label,eventLaneNames[l],UiStyles.toolbarButton))
                        {cameraPropertyGroup=l;showInspector=true;}
                        GUI.backgroundColor=previous;
                    }
                    else GUI.Label(label,eventLaneNames[l],UiStyles.miniLabel);
                }
                UiDraw.DrawRect(new Rect(rect.x+65,lane.y+3,3,laneHeight-6),laneColors[l%laneColors.Length]);
            }
            // Grid spacing follows the tempo map, including tempo changes.
            if(!animationBeatSnap&&(editModels||editCamera||editSky||editEffects))DrawAnimationFrameGrid(ruler);
            else
            {
                DrawBeatGrid();
                foreach(double beat in TimelineGridBeats())
                {
                    float x=X(doc.Time(beat));
                    if(x<grid.x||x>grid.xMax)continue;
                    bool measure=Math.Abs(beat/4-Math.Round(beat/4))<1e-6,quarter=Math.Abs(beat-Math.Round(beat))<1e-6;
                    if(quarter&&(measure||zoom>75))
                        GUI.Label(new Rect(x+3,ruler.y,64,20),$"{Math.Floor(beat/4)+1}:{Math.Floor(beat%4)+1}",UiStyles.miniLabel);
                }
            }
            foreach(var n in doc.Notes.Where(n=>timelineMode==0))
            {
                var r=NoteRect(n);
                if(r.xMax<grid.x||r.x>grid.xMax) continue;
                Color c=NoteTint(n);
                if(n.HiddenType) c.a=.85f;
                Rect clipped=ClipRect(r,grid);
                UiDraw.DrawRect(clipped,c*.66f);
                if(r.x>=grid.x)
                {
                    var head=new Rect(r.x,r.y,14,16);
                    DrawNoteIcon(new Rect(r.x-3,r.y-3,21,21),n,c);
                }
                if(doc.Sustained(n)&&r.xMax<grid.xMax)
                    UiDraw.DrawRect(new Rect(r.xMax-4,r.y,4,r.height),new Color(1,1,1,.85f));
                    if(selected.Contains(n.Id))
                    {
                        var outline=new Rect(clipped.x-2,clipped.y-2,clipped.width+4,clipped.height+4);
                        DrawBorder(outline,new Color(0,.95f,1),2);
                        UiDraw.DrawRect(new Rect(clipped.x,clipped.y-5,clipped.width,3),Color.white);
                    }
                if(zoom>140&&r.x>=grid.x) GUI.Label(new Rect(r.x+17,r.y-1,95,20),doc.Names[n.Type],UiStyles.miniLabel);
            }
            if(timelineMode==1)DrawEventKeys();
            if(looping)
            {
                foreach(double t in new[]{loopA,loopB})
                {
                    float x=X(t); if(x>=grid.x&&x<=grid.xMax)
                    {
                        UiDraw.DrawRect(new Rect(x,ruler.y,1,grid.yMax-ruler.y),new Color(.95f,.75f,.3f));
                        GUI.Label(new Rect(x+2,ruler.y,20,20),t==loopA?"A":"B",UiStyles.miniBoldLabel);
                    }
                }
            }
            float playhead=X(AnimationTime);
            if(playhead>=grid.x&&playhead<=grid.xMax)
            {
                UiDraw.DrawRect(new Rect(playhead,ruler.y,2,grid.yMax-ruler.y),new Color(.95f,.96f,1));
                GUI.Label(new Rect(playhead-4,ruler.y-7,16,20),"▼",UiStyles.miniLabel);
            }
            if(selectingBox) { UiDraw.DrawRect(marquee,new Color(.4f,.7f,1,.16f)); DrawBorder(marquee,new Color(.4f,.7f,1)); }
            Rect scroll=new Rect(grid.x,rect.yMax-20,grid.width,18);
            TimelineScrollbar(scroll,range);
            HandleTimeline(ev,ruler,ruler);
        }
        void DrawMusicStrip(Rect rect)
        {
            UiDraw.DrawRect(rect,new Color(.1f,.11f,.12f));
            grid=new Rect(rect.x+72,rect.y+24,Math.Max(1,rect.width-80),30);timelineWidth=grid.width;
            if(follow&&playing&&!scrubbingTimeline)viewStart=MusicTimelineGeometry.FollowStart(cursor,timelineWidth,zoom);
            var ruler=new Rect(grid.x,rect.y+2,grid.width,20);
            DrawWaveform(grid);
            DrawFocusRange(grid);
            DrawMusicRange(grid);
            var noteRow=new Rect(grid.x,rect.y+56,grid.width,30);
            DrawMusicNotes(noteRow);
            DrawMusicNoteTools(new Rect(rect.x+3,noteRow.y,66,30));
            double first=doc.Beat(viewStart),last=doc.Beat(AtX(grid.xMax));
            int step=Math.Max(1,(int)Math.Ceiling((last-first)/80));
            for(int beat=Math.Max(0,(int)Math.Ceiling(first/step)*step);beat<=last;beat+=step)
            {
                float x=X(doc.Time(beat));
                UiDraw.DrawRect(new Rect(x,ruler.yMax-4,1,4),new Color(.5f,.55f,.6f));
                if(beat%4==0)GUI.Label(new Rect(x+2,ruler.y,70,18),(beat/4+1)+" 小节",UiStyles.miniLabel);
            }
            GUI.Label(new Rect(rect.x+6,rect.y+27,66,20),"音乐",UiStyles.miniLabel);
            DrawMusicQuickActions(ruler);
            float playhead=X(cursor);
            if(playhead>=grid.x&&playhead<=grid.xMax)UiDraw.DrawRect(new Rect(playhead,ruler.y,2,noteRow.yMax-ruler.y),Color.white);
            float range=grid.width/zoom*1000;
            TimelineScrollbar(new Rect(grid.x,rect.yMax-16,grid.width,14),range);
            var e=Event.current;
            if(e.type==EventType.ScrollWheel&&(grid.Contains(e.mousePosition)||ruler.Contains(e.mousePosition)||noteRow.Contains(e.mousePosition)))
            {
                if(musicBox||musicNoteDragging){e.Use();return;}
                if(e.control||e.command)
                {
                    double anchor=AtX(e.mousePosition.x);zoom=Mathf.Clamp(zoom*Mathf.Pow(1.15f,-e.delta.y),.05f,550);
                    viewStart=Math.Max(0,anchor-(e.mousePosition.x-grid.x)/zoom*1000);
                }
                else QueueTimelineWheel(e.delta.y,false);
                e.Use();
            }
            HandleAudioScrub(e,ruler,grid);
        }
        Rect MusicNoteRect(Note note,Rect row)=>new Rect(X(note.Time)-11,row.y+3,22,24);
        float MusicNoteEnd(Note note)=>X(doc.NoteEnd(note));
        void DrawMusicNoteTools(Rect area)
        {
            timelineAddNotes=GUI.Toggle(new Rect(area.x,area.y,42,28),timelineAddNotes,
                new GUIContent("+音符","开启后单击音符行空白处新增；关闭后双击空白处也可新增"),UiStyles.toolbarButton);
            var button=new Rect(area.x+43,area.y,22,28);
            if(GUI.Button(button,new GUIContent("","选择新增音符类型"),UiStyles.toolbarButton))
            {
                var menu=new UiMenu();
                foreach(int type in styleTypes)
                {
                    int captured=type;
                    menu.AddItem(new GUIContent(doc.Names[type]),type==newType,()=>{newType=captured;timelineAddNotes=true;});
                }
                menu.ShowAsContext();
            }
            var icon=new Note{Type=newType};
            DrawNoteIcon(new Rect(button.x+1,button.y+4,20,20),icon,NoteTint(icon));
        }
        bool HandleMusicPlacement(Rect row)
        {
            if(placedNote==null||!timelinePlacement)return false;
            var e=Event.current;
            if(e.type==EventType.MouseDown&&e.button==1)
            {UndoEdit();timelinePlacement=false;e.Use();return true;}
            bool update=(e.type==EventType.MouseMove&&placementClick)||e.type==EventType.MouseDrag||
                (e.type==EventType.MouseDown&&e.button==0&&placementClick&&row.Contains(e.mousePosition));
            if(update)
            {
                if(placementDirection)
                {
                    var delta=e.mousePosition-new Vector2(X(placedNote.Time),row.center.y);
                    if(delta.sqrMagnitude>=16)SetNoteViewAngle(placedNote,NotePlacement.Direction(delta,directionSnap&&!e.shift));
                }
                else placedNote.Duration=NotePlacement.Duration(doc,placedNote,
                    Snap(placementViewStart+(e.mousePosition.x-grid.x)/zoom*1000),snap?GridBeatStep:1.0/192);
                chartScene.PreviewNoteTimes();dirty=true;
            }
            if(e.type==EventType.MouseDown&&e.button==0&&placementClick&&row.Contains(e.mousePosition))
                AdvanceNotePlacement();
            else if(e.type==EventType.MouseUp&&e.button==0)placementClick=true;
            if(e.isMouse||e.type==EventType.ScrollWheel)e.Use();
            return true;
        }
        void BeginMusicPlacement(double time,Vector2 mouse)
        {
            double start=viewStart;
            BeginNotePlacement(Snap(time),mouse);
            musicBlankClick=false;
            if(placedNote!=null)
            {timelinePlacement=true;placementViewStart=start;GUIUtility.hotControl=timelinePointerControl;}
        }
        void DrawMusicNotes(Rect row)
        {
            UiDraw.DrawRect(row,new Color(.075f,.085f,.095f));
            DrawBeatGrid(row);
            DrawFocusRange(row);
            var e=Event.current;
            // All types share one lane; duration bars stay behind the native note heads.
            GUI.BeginClip(row);
            foreach(var note in doc.Notes)
            {
                float start=X(note.Time),end=doc.Sustained(note)?MusicNoteEnd(note):start;
                if(end<row.x-12||start>row.xMax+12)continue;
                Color tint=NoteTint(note);
                if(doc.Sustained(note))
                {
                    float a=Mathf.Clamp(start,row.x,row.xMax),b=Mathf.Clamp(end,row.x,row.xMax);
                    if(b>a)UiDraw.DrawRect(new Rect(a-row.x,12,b-a,6),tint);
                    if(end>=row.x&&end<=row.xMax)
                        UiDraw.DrawRect(new Rect(end-row.x-3,6,6,18),selected.Contains(note.Id)?Color.white:tint);
                }
            }
            foreach(var note in doc.Notes.OrderBy(n=>selected.Contains(n.Id)))
            {
                var head=MusicNoteRect(note,row);
                if(head.xMax<row.x||head.x>row.xMax)continue;
                head.position-=row.position;
                Color tint=NoteTint(note);
                DrawNoteIcon(head,note,tint);
                if(selected.Contains(note.Id))DrawNoteOutline(head,note);
            }
            GUI.EndClip();
            if(visibleGizmos&&Event.current.type==EventType.Repaint)
                DrawOverlapBarriers(NoteConflicts().Select(g=>(point:new Vector2(X(g[0].Time),row.center.y),count:g.Length))
                    .Where(p=>p.point.x>=row.x&&p.point.x<=row.xMax),row,26);
            if(musicBox)
            {
                float start=musicBoxOrigin.x;
                var area=Rect.MinMaxRect(Mathf.Clamp(Math.Min(start,e.mousePosition.x),row.x,row.xMax),row.y,
                    Mathf.Clamp(Math.Max(start,e.mousePosition.x),row.x,row.xMax),row.yMax);
                if(musicBoxChanged){UiDraw.DrawRect(area,new Color(.2f,.65f,1,.2f));DrawBorder(area,Color.cyan,1);}
                if(e.type==EventType.MouseDrag)
                {
                    musicBoxChanged|=Vector2.Distance(e.mousePosition,musicBoxOrigin)>3;
                    e.Use();return;
                }
                if(e.type==EventType.MouseUp&&e.button==0)
                {
                    double end=MusicTimelineGeometry.ScrubTime(musicBoxViewStart,e.mousePosition.x,musicGestureLeft,musicGestureZoom);
                    if(musicBoxChanged)
                    {
                        selected.Clear();selected.UnionWith(musicBoxSelection);
                        foreach(var n in doc.Notes.Where(n=>n.Type!=0&&n.Type!=14&&n.Time>=Math.Min(musicBoxStart,end)&&n.Time<=Math.Max(musicBoxStart,end)))
                            selected.Add(n.Id);
                        musicBlankClick=false;
                        status="已选择 "+selected.Count+" 个音符";
                    }
                    else Seek(musicBoxStart);
                    musicBox=false;GUIUtility.hotControl=0;e.Use();return;
                }
            }
            if(HandleMusicPlacement(row))return;
            if(e.type==EventType.MouseDown&&e.button==1&&row.Contains(e.mousePosition)&&GUIUtility.hotControl==0)
            {
                var hit=doc.Notes.Where(n=>Math.Abs(X(n.Time)-e.mousePosition.x)<13)
                    .OrderBy(n=>Math.Abs(X(n.Time)-e.mousePosition.x)).FirstOrDefault();
                GUI.FocusControl(null);eventFocus=false;musicNoteFocus=true;
                ShowNoteWheel(hit);e.Use();return;
            }
            if(e.type==EventType.MouseDown&&e.button==0&&row.Contains(e.mousePosition)&&GUIUtility.hotControl==0)
            {
                // Seeking on the first click scrolls the row; retain its time for a second click.
                if(e.clickCount==2&&musicBlankClick&&Vector2.Distance(e.mousePosition,musicBlankMouse)<5)
                {BeginMusicPlacement(musicBlankTime,e.mousePosition);e.Use();return;}
                musicBlankClick=false;
                Note hit=null;bool tail=false;float nearest=13;
                foreach(var note in doc.Notes)
                {
                    float distance=Math.Abs(X(note.Time)-e.mousePosition.x);
                    if(distance<nearest){hit=note;nearest=distance;tail=false;}
                }
                foreach(var note in doc.Notes.Where(CanResizeNoteTail))
                {
                    float distance=Math.Abs(MusicNoteEnd(note)-e.mousePosition.x);
                    if(distance<6&&(!tail||distance<nearest)){hit=note;nearest=distance;tail=true;}
                }
                Note groupAnchor=null;
                if(!tail&&!e.alt&&!e.control&&!e.command&&!e.shift)
                {
                    var candidates=doc.Notes.Where(n=>Math.Abs(X(n.Time)-e.mousePosition.x)<13)
                        .OrderBy(n=>Math.Abs(X(n.Time)-e.mousePosition.x)).ThenBy(n=>n.Id,StringComparer.Ordinal).ToArray();
                    groupAnchor=NoteGroupDragAnchor(candidates);
                    hit=groupAnchor??CycleNote(candidates,e.mousePosition,"音乐");
                }
                GUI.FocusControl(null);eventFocus=false;musicNoteFocus=true;
                timelineWheel.Active=false;
                if(e.alt&&hit!=null)
                {SampleNote(hit);timelineAddNotes=true;status="已取样："+doc.Names[hit.Type]+"，点击空白处连续放置";e.Use();return;}
                if(hit==null)
                {
                    if(timelineAddNotes&&e.clickCount>1){e.Use();return;}
                    if(timelineAddNotes||e.clickCount==2)
                    {
                        BeginMusicPlacement(AtX(e.mousePosition.x),e.mousePosition);
                        e.Use();return;
                    }
                    musicBlankClick=true;musicBlankTime=AtX(e.mousePosition.x);musicBlankMouse=e.mousePosition;
                    Stop();
                    musicBoxBeforeSelection=new HashSet<string>(selected);
                    musicBoxSelection=e.control||e.command||e.shift?new HashSet<string>(selected):new HashSet<string>();
                    if(!e.control&&!e.command&&!e.shift)selected.Clear();
                    musicBox=true;musicBoxChanged=false;musicBoxStart=musicBlankTime;musicBoxOrigin=e.mousePosition;
                    musicGestureLeft=grid.x;musicGestureZoom=zoom;
                    musicBoxViewStart=viewStart;GUIUtility.hotControl=timelinePointerControl;
                    e.Use();return;
                }
                var anchor=doc.Notes.FirstOrDefault(n=>n.Id==musicSelectionAnchor);
                if(e.shift&&anchor!=null)
                {
                    foreach(var n in doc.Notes.Where(n=>n.Time>=Math.Min(anchor.Time,hit.Time)&&n.Time<=Math.Max(anchor.Time,hit.Time)))selected.Add(n.Id);
                }
                else if(e.control||e.command){if(!selected.Add(hit.Id))selected.Remove(hit.Id);}
                else
                {
                    var overlapping=doc.Notes.Count(n=>Math.Abs(X(n.Time)-e.mousePosition.x)<13)>1;
                    if(overlapping&&groupAnchor==null){selected.Clear();selected.Add(hit.Id);}
                    else SelectNoteGroup(hit);
                }
                if(!e.shift)musicSelectionAnchor=hit.Id;
                if(e.clickCount==2){showInspector=true;focusPreview=false;tab=0;}
                double pointerTime=AtX(e.mousePosition.x);
                Stop();
                musicNoteDragging=selected.Contains(hit.Id);
                resizingNote=tail;resizeId=hit.Id;originalDuration=hit.Duration;
                dragOrigin=e.mousePosition;dragTime=pointerTime;musicDragViewStart=viewStart;dragChanged=false;
                musicGestureLeft=grid.x;musicGestureZoom=zoom;
                originalTimes=doc.Notes.Where(n=>selected.Contains(n.Id)).ToDictionary(n=>n.Id,n=>n.Time);
                if(musicNoteDragging)GUIUtility.hotControl=timelinePointerControl;
                e.Use();
            }
            if(!musicNoteDragging||GUIUtility.hotControl!=timelinePointerControl)return;
            if(e.type==EventType.KeyDown&&e.keyCode==KeyCode.Escape)
            {
                musicNoteDragging=resizingNote=false;GUIUtility.hotControl=0;
                if(dragChanged)UndoEdit();e.Use();return;
            }
            if(e.type==EventType.MouseDrag)
            {
                if(!dragChanged&&Math.Abs(e.mousePosition.x-dragOrigin.x)>3){PushUndo();dragChanged=true;}
                if(dragChanged)
                {
                    var note=doc.Notes.FirstOrDefault(n=>n.Id==resizeId);
                    if(note!=null&&resizingNote)
                        note.Duration=NotePlacement.Duration(doc,note,Snap(MusicTimelineGeometry.ScrubTime(musicDragViewStart,e.mousePosition.x,musicGestureLeft,musicGestureZoom)),snap?GridBeatStep:1.0/192);
                    else if(note!=null)
                    {
                        double anchor=originalTimes[resizeId];
                        double target=anchor+(e.mousePosition.x-dragOrigin.x)/musicGestureZoom*1000;
                        ChartEditing.DragNoteGroup(doc.Notes,originalTimes,anchor,e.alt?target:Snap(target));
                    }
                    dirty=true;chartScene.PreviewNoteTimes();
                }
                e.Use();
            }
            if(e.type==EventType.MouseUp)
            {
                GUIUtility.hotControl=0;FinishMusicNoteDrag();
                e.Use();
            }
        }
        void FinishMusicNoteDrag()
        {
            musicNoteDragging=resizingNote=false;
            if(!dragChanged)return;
            SeparateSlidePairs(doc.Notes.Where(n=>selected.Contains(n.Id)));
            foreach(var note in doc.Notes.Where(n=>selected.Contains(n.Id)))doc.Length=Math.Max(doc.Length,doc.NoteEnd(note)+1000);
            SetDirty(true);dragChanged=false;
        }
        bool MusicNoteShortcuts(Event e,bool ctrl)
        {
            if(!musicNoteFocus)return false;
            if(ctrl)
            {
                switch(e.keyCode)
                {
                    case KeyCode.A:selected.Clear();if(!e.shift)foreach(var n in doc.Notes)selected.Add(n.Id);return true;
                    case KeyCode.C:Copy();return true;
                    case KeyCode.X:Copy();Delete();return true;
                    case KeyCode.V:Paste();return true;
                    case KeyCode.D:RepeatNotes(1);return true;
                    default:return false;
                }
            }
            switch(e.keyCode)
            {
                case KeyCode.Delete:case KeyCode.Backspace:Delete();return true;
                case KeyCode.LeftArrow:case KeyCode.RightArrow:
                    double delta=(e.keyCode==KeyCode.LeftArrow?-1:1)*(e.shift?4:1)*GridBeatStep;
                    if(selected.Count>0)ShiftNotes(delta);else Seek(doc.Time(doc.Beat(cursor)+delta));
                    return true;
                case KeyCode.Escape:musicBox=false;selected.Clear();GUIUtility.hotControl=0;return true;
                default:return false;
            }
        }
        Texture2D waveformTexture;
        Texture2D overviewTexture,beatGridTexture;
        float[] waveformPeaks;
        Color32[] beatGridPixels;
        (ChartDocument doc,int revision,int width,double length) overviewKey;
        (ChartDocument doc,int revision,int width,double start,float zoom,double step) beatGridKey;
        static void EnsureTimelineTexture(ref Texture2D texture,int width,int height,string name)
        {
            if(texture&&texture.width==width&&texture.height==height)return;
            if(texture)DestroyImmediate(texture);
            texture=new Texture2D(width,height,TextureFormat.RGBA32,false)
            {name=name,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Point,hideFlags=HideFlags.HideAndDontSave};
        }
        void DrawTimelineOverview(Rect rect)
        {
            if(Event.current.type!=EventType.Repaint)return;
            int width=Mathf.Clamp(Mathf.CeilToInt(rect.width),1,4096);
            var key=(doc,previewRevision,width,doc.Length);
            if(!overviewTexture||overviewKey!=key)
            {
                EnsureTimelineTexture(ref overviewTexture,width,12,"Cached chart overview");
                var pixels=new Color32[width*12];
                foreach(var note in doc.Notes)
                {
                    if(note.Time<0||note.Time>doc.Length)continue;
                    int x=Mathf.Clamp((int)(note.Time/Math.Max(1,doc.Length)*width),0,width-1);
                    Color32 color=laneColors[Lane(note)]*.85f;
                    for(int y=2;y<10;y++)pixels[y*width+x]=color;
                }
                overviewTexture.SetPixels32(pixels);overviewTexture.Apply(false,false);overviewKey=key;
            }
            GUI.DrawTexture(rect,overviewTexture);
        }
        IEnumerable<double> TimelineGridBeats()=>ChartEditing.GridBeats(doc,Math.Max(0,viewStart),
            Math.Max(0,viewStart+grid.width/zoom*1000),GridBeatStep);
        void DrawBeatGrid()=>DrawBeatGrid(grid);
        void DrawBeatGrid(Rect area)
        {
            if(Event.current.type!=EventType.Repaint)return;
            int width=Mathf.Clamp(Mathf.CeilToInt(grid.width),1,4096);
            var key=(doc,previewRevision,width,viewStart,zoom,GridBeatStep);
            if(!beatGridTexture||beatGridKey!=key)
            {
                EnsureTimelineTexture(ref beatGridTexture,width,1,"Cached timeline grid");
                if(beatGridPixels==null||beatGridPixels.Length!=width)beatGridPixels=new Color32[width];
                else Array.Clear(beatGridPixels,0,width);
                foreach(double beat in TimelineGridBeats())
                {
                    float x=X(doc.Time(beat));
                    if(x<grid.x||x>grid.xMax)continue;
                    bool measure=Math.Abs(beat/4-Math.Round(beat/4))<1e-6,quarter=Math.Abs(beat-Math.Round(beat))<1e-6;
                    int pixel=Mathf.Clamp((int)((x-grid.x)/grid.width*width),0,width-1);
                    Color32 color=ChartEditing.GuideColor(doc,beat,GridBeatStep)*new Color(1,1,1,measure?.5f:quarter?.35f:.25f);
                    if(color.a>beatGridPixels[pixel].a)beatGridPixels[pixel]=color;
                }
                beatGridTexture.SetPixels32(beatGridPixels);beatGridTexture.Apply(false,false);beatGridKey=key;
            }
            GUI.DrawTexture(area,beatGridTexture);
        }
        void ReleaseWaveform()
        {
            if(waveformTexture)DestroyImmediate(waveformTexture);
            if(overviewTexture)DestroyImmediate(overviewTexture);
            if(beatGridTexture)DestroyImmediate(beatGridTexture);
            overviewTexture=beatGridTexture=null;beatGridPixels=null;
            waveformTexture=null;waveformPeaks=null;
        }
        void DrawWaveform(Rect rect)
        {
            UiDraw.DrawRect(rect,new Color(.11f,.13f,.14f));
            if(Event.current.type!=EventType.Repaint||music.Peaks==null||music.Peaks.Length==0||music.Clip==null)return;
            if(!waveformTexture||!ReferenceEquals(waveformPeaks,music.Peaks))
            {
                if(waveformTexture)DestroyImmediate(waveformTexture);
                const int height=64;
                var alpha=AudioWaveformGeometry.Raster(music.Peaks,height);
                var pixels=new Color32[alpha.Length];
                for(int i=0;i<pixels.Length;i++)pixels[i]=new Color32(255,255,255,alpha[i]);
                waveformTexture=new Texture2D(music.Peaks.Length,height,TextureFormat.RGBA32,false)
                {name="Cached audio waveform",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear,hideFlags=HideFlags.HideAndDontSave};
                waveformTexture.SetPixels32(pixels);waveformTexture.Apply(false,true);waveformPeaks=music.Peaks;
            }
            double start=AtX(rect.x),span=rect.width/zoom*1000;
            if(!AudioWaveformGeometry.Window(start,span,doc.AudioOffset,music.Clip.length*1000,
                out double left,out double right,out double u0,out double u1))return;
            var target=new Rect(rect.x+(float)left*rect.width,rect.y,(float)(right-left)*rect.width,rect.height);
            var old=GUI.color;GUI.color=new Color(.3f,.66f,.6f,.85f);
            GUI.DrawTextureWithTexCoords(target,waveformTexture,new Rect((float)u0,0,(float)(u1-u0),1));
            GUI.color=old;
            UiDraw.DrawRect(new Rect(target.x,rect.center.y,target.width,1),new Color(.3f,.66f,.6f,.3f));
        }
        bool HandleAudioScrub(Event e,Rect ruler,Rect wave)
        {
            if(e.type==EventType.MouseDown&&e.button==0&&GUIUtility.hotControl==0&&
                (ruler.Contains(e.mousePosition)||wave.Contains(e.mousePosition)))
            {
                Stop();animationClock.Playing=false;
                GUI.FocusControl(null);eventFocus=showEventTimeline;scrubbingTimeline=true;
                GUIUtility.hotControl=timelinePointerControl;
                scrubViewStart=viewStart;scrubZoom=zoom;
                SeekTimeline(MusicTimelineGeometry.ScrubTime(scrubViewStart,e.mousePosition.x,grid.x,scrubZoom));e.Use();return true;
            }
            if(!scrubbingTimeline||GUIUtility.hotControl!=timelinePointerControl)return false;
            if(e.type==EventType.MouseDrag)
            {SeekTimeline(MusicTimelineGeometry.ScrubTime(scrubViewStart,e.mousePosition.x,grid.x,scrubZoom));e.Use();return true;}
            if(e.type==EventType.MouseUp)
            {scrubbingTimeline=false;GUIUtility.hotControl=0;e.Use();return true;}
            return false;
        }
        void HandleTimeline(Event e,Rect ruler,Rect wave)
        {
            Vector2 mouse=e.mousePosition;
            if(e.type==EventType.ScrollWheel&&(grid.Contains(mouse)||wave.Contains(mouse)||ruler.Contains(mouse)))
            {
                if(e.control||e.command||drawingAnimationTimeline&&!e.alt&&!e.shift)
                {
                    double anchor=AtX(mouse.x);
                    zoom=Mathf.Clamp(zoom*(e.delta.y>0?.85f:1.18f),.05f,550);
                    viewStart=Math.Max(0,anchor-(mouse.x-grid.x)/zoom*1000);
                    if(drawingAnimationTimeline)RevealAnimationPlayhead();
                }
                else if(e.alt&&!HasAnimationCurves&&EventLaneHeight*eventLaneNames.Length>grid.height+.5f&&grid.Contains(mouse))
                    eventLaneScroll=Mathf.Clamp(eventLaneScroll+e.delta.y*24,0,EventLaneHeight*eventLaneNames.Length-grid.height);
                else if(e.shift)viewStart=Math.Max(0,viewStart+e.delta.y*220/zoom*1000);
                else QueueTimelineWheel(e.delta.y,drawingAnimationTimeline);
                e.Use();  return;
            }
            if(HandleAudioScrub(e,ruler,wave))return;
            if(timelineMode==1){HandleEventTimeline(e);return;}
            if(e.type==EventType.MouseDown&&grid.Contains(mouse))
            {
                GUI.FocusControl(null);
                var hit=doc.Notes.LastOrDefault(n=>NoteRect(n).Contains(mouse));
                if(e.button==1)
                {
                    eventFocus=false;musicNoteFocus=true;
                    ShowNoteWheel(hit);e.Use();return;
                }
                if(e.button!=0) return;
                if(tool==2)
                { if(hit!=null) Change(()=>{ doc.Notes.Remove(hit); selected.Remove(hit.Id); }); e.Use(); return; }
                if(tool==1)
                {
                    int clickedLane=Mathf.Clamp((int)((mouse.y-grid.y)/(grid.height/8)),0,7);
                    int placeType=Lane(new Note{Type=newType})==clickedLane?newType:laneTypes[clickedLane];
                    if(placeType==0)placeType=newType;
                    var n=NewNote(Snap(AtX(mouse.x)),placeType);
                    Change(()=>{ doc.Notes.Add(n); selected.Clear(); selected.Add(n.Id); doc.Length=Math.Max(doc.Length,doc.NoteEnd(n)+1000); });
                    e.Use(); return;
                }
                if(hit!=null)
                {
                    if(e.clickCount==2) { showInspector=true; tab=0; }
                    if(e.shift||e.control) { if(!selected.Add(hit.Id)) selected.Remove(hit.Id); }
                    else if(!selected.Contains(hit.Id)) { selected.Clear(); selected.Add(hit.Id); }
                    dragOrigin=mouse; dragTime=AtX(mouse.x); dragChanged=false;
                    resizingNote=doc.Sustained(hit)&&mouse.x>=NoteRect(hit).xMax-7;
                    resizeId=hit.Id; originalDuration=hit.Duration;
                    draggingNotes=!resizingNote&&selected.Contains(hit.Id);
                    originalTimes=doc.Notes.Where(n=>selected.Contains(n.Id)).ToDictionary(n=>n.Id,n=>n.Time);
                    originalTypes=doc.Notes.Where(n=>selected.Contains(n.Id)).ToDictionary(n=>n.Id,n=>n.Type);
                }
                else
                {
                    if(!e.shift&&!e.control) selected.Clear();
                    selectingBox=true; dragOrigin=mouse; marquee=new Rect(mouse,Vector2.zero);
                }
                e.Use(); 
            }
            if(e.type==EventType.MouseDrag&&(draggingNotes||resizingNote))
            {
                if(!dragChanged&&Vector2.Distance(mouse,dragOrigin)>3) { PushUndo(); dragChanged=true; SetDirty(true); }
                if(dragChanged)
                {
                    if(resizingNote)
                    {
                        var n=doc.Notes.First(x=>x.Id==resizeId);
                        double end=Snap(AtX(mouse.x));
                        var tempo=doc.Tempos.LastOrDefault(t=>t.Time<=n.Time)??doc.Tempos[0];
                        n.Duration=Math.Max(snap?GridBeatStep:1.0/192,(end-n.Time)*tempo.Bpm/60000);
                        doc.Length=Math.Max(doc.Length,doc.NoteEnd(n)+1000);
                    }
                    else
                    {
                        double anchor=originalTimes[resizeId], delta=Snap(anchor+AtX(mouse.x)-dragTime)-anchor;
                        delta=Math.Max(delta,-originalTimes.Values.Min());
                        foreach(var n in doc.Notes.Where(n=>selected.Contains(n.Id))) n.Time=originalTimes[n.Id]+delta;
                        doc.Length=Math.Max(doc.Length,doc.Notes.Max(n=>doc.NoteEnd(n))+1000);
                    }
                    previewRevision++;
                }
                e.Use(); 
            }
            if(e.type==EventType.MouseDrag&&selectingBox)
            {
                marquee=Rect.MinMaxRect(Math.Max(grid.x,Math.Min(mouse.x,dragOrigin.x)),Math.Max(grid.y,Math.Min(mouse.y,dragOrigin.y)),
                    Math.Min(grid.xMax,Math.Max(mouse.x,dragOrigin.x)),Math.Min(grid.yMax,Math.Max(mouse.y,dragOrigin.y)));
                e.Use(); 
            }
            if(e.type==EventType.MouseUp&&(draggingNotes||resizingNote||selectingBox))
            {
                if(selectingBox) foreach(var n in doc.Notes) if(marquee.Overlaps(NoteRect(n))) selected.Add(n.Id);
                draggingNotes=false; resizingNote=false; selectingBox=false;
                e.Use(); 
            }
        }
        Vector3 RailPosition(double time)
        {
            RailPoint previous=null;
            // Preserve native terminal records; only interpolate timed samples in order.
            foreach(var point in doc.Rail)
            {
                if(!ValidPosition(point.Position))continue;
                if(previous==null){previous=point;continue;}
                if(point.Time<previous.Time)break;
                if(time<=point.Time)return Vector3.Lerp(previous.Position,point.Position,(float)((time-previous.Time)/Math.Max(1,point.Time-previous.Time)));
                previous=point;
            }
            return previous==null?Vector3.zero:previous.Position;
        }
        Vector2 Project(Vector3 p)
        {
            switch(previewPlane)
            {
                case 0:return new Vector2(p.x,-p.y);
                case 1:return new Vector2(p.x,p.z);
                case 2:return new Vector2(p.z,-p.y);
                default:
                    var v=Quaternion.Euler(30,40,0)*p;
                    return new Vector2(v.x,-v.y);
            }
        }
        void DrawPreview(Rect rect)
        {
            DrawChartScene(rect);
        }
        void DrawRailPreview(Rect rect)
        {
            UiDraw.DrawRect(rect,new Color(.1f,.12f,.13f));
            GUILayout.BeginArea(new Rect(rect.x+5,rect.y+2,rect.width-10,26));
            using(new GUILayout.HorizontalScope())
            {
                bool compact=rect.width<620;
                if(!compact)GUILayout.Label("轨迹",UiStyles.boldLabel,GUILayout.Width(32));
                previewPlane=GUILayout.Toolbar(previewPlane,new[]{"XY","XZ","YZ","3D"},UiStyles.toolbarButton,GUILayout.Width(compact?120:142));
                bool local=GUILayout.Toolbar(previewLocal?0:1,compact?new[]{"片段","全谱"}:new[]{"当前片段","全谱"},UiStyles.toolbarButton,GUILayout.Width(compact?82:114))==0;
                if(local!=previewLocal)
                { previewLocal=local; previewZoom=1; previewPan=Vector2.zero; previewAnchor=cursor; }
                previewFollow=GUILayout.Toggle(previewFollow,new GUIContent("跟随","画面跟随播放位置；平移后暂停跟随"),UiStyles.toolbarButton,GUILayout.Width(42));
                GUILayout.FlexibleSpace();
                if(GUILayout.Button(new GUIContent("适应","适应当前视图范围 (F)"),UiStyles.toolbarButton,GUILayout.Width(44)))
                { previewZoom=1; previewPan=Vector2.zero; previewAnchor=cursor; }
                if(GUILayout.Button(new GUIContent("定位","以当前播放位置为中心"),UiStyles.toolbarButton,GUILayout.Width(44)))
                { previewLocal=true; previewFollow=true; previewZoom=1; previewPan=Vector2.zero; previewAnchor=cursor; }
            }
            GUILayout.EndArea();
            Rect canvas=new Rect(rect.x+8,rect.y+32,rect.width-16,rect.height-40);
            if(doc.Rail.Count==0) { GUI.Label(canvas,"暂无轨迹"); return; }
            var validRail=doc.Rail.TakeWhile((p,i)=>i==0||p.Time>=doc.Rail[i-1].Time).Where(p=>ValidPosition(p.Position)).ToArray();
            if(validRail.Length==0)return;
            if(previewFollow&&!previewRailDragging)previewAnchor=cursor;
            double from=previewLocal?Math.Max(0,previewAnchor-4000):0;
            double to=previewLocal?Math.Min(doc.Length,previewAnchor+8000):doc.Length;
            var workingRail=validRail.Where(p=>p.Time>=from&&p.Time<=to).Select(p=>p.Position).ToList();
            workingRail.Insert(0,RailPosition(from)); workingRail.Add(RailPosition(to));
            var projected=(previewLocal?workingRail:validRail.Select(p=>p.Position).ToList()).Select(Project).ToArray();
            Vector2 min=projected.Aggregate(Vector2.Min),max=projected.Aggregate(Vector2.Max);
            Vector2 center=previewLocal?Project(RailPosition(previewAnchor)):(min+max)*.5f;
            Vector2 extent=Vector2.Max(max-center,center-min)*2;
            float scale=Math.Min((canvas.width-100)/Math.Max(4,extent.x),(canvas.height-90)/Math.Max(4,extent.y))*previewZoom;
            scale=Math.Max(.00001f,scale);
            Func<Vector3,Vector2> screen=p=>canvas.center+(Project(p)-center+previewPan)*scale;
            var visibleNotes=doc.Notes.Where(n=>!previewLocal||(doc.NoteEnd(n)>=from&&n.Time<=to)).ToArray();
            GUI.BeginClip(canvas);
            OverlayDraw.BeginGUI();
            OverlayDraw.color=new Color(.22f,.26f,.28f,.3f);
            Vector2 origin=screen(Vector3.zero)-canvas.position;
            for(float x=origin.x%64;x<canvas.width;x+=64)
                OverlayDraw.DrawLine(new Vector3(x,0),new Vector3(x,canvas.height));
            for(float y=origin.y%64;y<canvas.height;y+=64)
                OverlayDraw.DrawLine(new Vector3(0,y),new Vector3(canvas.width,y));
            OverlayDraw.color=new Color(.3f,.65f,.66f,.9f);
            for(int i=1;i<workingRail.Count;i++)
                OverlayDraw.DrawAAPolyLine(4,screen(workingRail[i-1])-canvas.position,screen(workingRail[i])-canvas.position);
            // Sustain paths follow the rail rather than connecting endpoints across bends.
            foreach(var n in visibleNotes.Where(n=>doc.Sustained(n)))
            {
                double start=Math.Max(from,n.Time), end=Math.Min(to,doc.NoteEnd(n));
                if(end<=start)continue;
                OverlayDraw.color=NoteTint(n)*new Color(1,1,1,.7f);
                var path=Enumerable.Range(0,33).Select(i=>(Vector3)(screen(RailPosition(start+(end-start)*i/32))-canvas.position)).ToArray();
                OverlayDraw.DrawAAPolyLine(selected.Contains(n.Id)?9:6,path);
            }
            foreach(var n in visibleNotes.Where(n=>n.Time>=from&&n.Time<=to).OrderBy(n=>selected.Contains(n.Id)))
            {
                Vector2 p=screen(RailPosition(n.Time))-canvas.position;
                bool active=selected.Contains(n.Id);
                float radius=active?10:7;
                OverlayDraw.color=new Color(.04f,.06f,.07f);
                OverlayDraw.DrawSolidDisc(p,Vector3.forward,radius+2);
                DrawNoteIcon(new Rect(p.x-radius,p.y-radius,radius*2,radius*2),n,NoteTint(n));
                if(active)
                { OverlayDraw.color=Color.white; OverlayDraw.DrawWireDisc(p,Vector3.forward,radius+4); }
                if(n.Type==9)
                { OverlayDraw.color=Color.black; OverlayDraw.DrawWireDisc(p,Vector3.forward,3); }
                if(n.Type==2||n.Type==10||n.Type==11)
                {
                    float angle=(float)NoteViewAngle(n)*Mathf.Deg2Rad;
                    Vector2 v=new Vector2(Mathf.Sin(angle),-Mathf.Cos(angle))*5;
                    Vector2 wing=new Vector2(-v.y,v.x)*.6f;
                    OverlayDraw.color=Color.black;
                    OverlayDraw.DrawAAPolyLine(2,(Vector3)(p-v),(Vector3)(p+v));
                    OverlayDraw.DrawAAPolyLine(2,(Vector3)(p+wing),(Vector3)(p+v),(Vector3)(p-wing));
                }
            }
            Vector2 current=screen(RailPosition(cursor))-canvas.position;
            OverlayDraw.color=new Color(1,1,1,.2f); OverlayDraw.DrawSolidDisc(current,Vector3.forward,18);
            OverlayDraw.color=Color.white; OverlayDraw.DrawWireDisc(current,Vector3.forward,13);
            OverlayDraw.DrawSolidDisc(current,Vector3.forward,5);
            if(showInspector&&!focusPreview&&tab==2)
                for(int i=0;i<doc.Rail.Count;i++)
                {
                    if(!ValidPosition(doc.Rail[i].Position))continue;
                    if(doc.Rail[i].CurveSample||doc.Rail[i].SpeedSample&&!showSpeedSamples&&i!=railSelection)continue;
                    Vector2 p=screen(doc.Rail[i].Position)-canvas.position;
                    OverlayDraw.PointHandle(p,UiStyles.Rail,i==railSelection,false);
                }
            OverlayDraw.EndGUI();
            GUI.EndClip();
            GUI.Label(new Rect(canvas.x+8,canvas.yMax-23,260,20),
                $"{(previewLocal?"片段":"全谱")}  {FormatTime(from)} - {FormatTime(to)}",UiStyles.miniLabel);
            var e=Event.current;
            if(e.type==EventType.KeyDown&&e.keyCode==KeyCode.F&&!UiInput.editingTextField&&canvas.Contains(e.mousePosition))
            { previewZoom=1; previewPan=Vector2.zero; previewAnchor=cursor; e.Use();  }
            if(!canvas.Contains(e.mousePosition)&&!previewDragging&&!previewRailDragging) return;
            if(e.type==EventType.ScrollWheel)
            {
                float next=Mathf.Clamp(previewZoom*(e.delta.y>0?.85f:1.18f),.1f,200);
                Vector2 offset=e.mousePosition-canvas.center;
                previewPan+=offset/(scale*(next/previewZoom))-offset/scale;
                previewZoom=next; e.Use(); 
            }
            if(e.type==EventType.MouseDown)
            {
                lastPreviewMouse=e.mousePosition;
                if(e.button==0&&!e.alt&&showInspector&&tab==2&&previewPlane!=3)
                {
                    int closest=-1; float distance=12;
                    for(int i=0;i<doc.Rail.Count;i++)
                    {
                        var point=doc.Rail[i];
                        if(!ValidPosition(point.Position)||point.CurveSample||
                            point.SpeedSample&&!showSpeedSamples&&i!=railSelection)continue;
                        float d=Vector2.Distance(e.mousePosition,screen(point.Position));
                        if(d<distance) {distance=d;closest=i;}
                    }
                    if(closest>=0) { railSelection=closest; previewRailDragging=true; PushUndo(); SetDirty(true); }
                }
                else if(e.button==0&&!e.alt)
                {
                    var hit=visibleNotes.Where(n=>n.Time>=from&&n.Time<=to).OrderBy(n=>Vector2.Distance(e.mousePosition,screen(RailPosition(n.Time)))).FirstOrDefault();
                    if(hit!=null&&Vector2.Distance(e.mousePosition,screen(RailPosition(hit.Time)))<14)
                    {
                        if(!e.shift&&!e.control)selected.Clear();
                        if(!selected.Add(hit.Id)&&(e.shift||e.control))selected.Remove(hit.Id);
                        tab=0;
                        if(e.clickCount==2) { showInspector=true; focusPreview=false; }
                    }
                }
                if(!previewRailDragging&&(e.button==1||e.button==2||e.alt))
                { previewDragging=true; previewFollow=false; }
                e.Use(); 
            }
            if(e.type==EventType.MouseDrag&&(previewDragging||previewRailDragging))
            {
                Vector2 delta=(e.mousePosition-lastPreviewMouse)/scale;
                if(previewDragging) previewPan+=delta;
                if(previewRailDragging&&railSelection>=0)
                {
                    var p=doc.Rail[railSelection].Position;
                    if(previewPlane==0) {p.x+=delta.x;p.y-=delta.y;}
                    if(previewPlane==1) {p.x+=delta.x;p.z+=delta.y;}
                    if(previewPlane==2) {p.z+=delta.x;p.y-=delta.y;}
                    doc.Rail[railSelection].Position=p;
                    previewRevision++;
                }
                lastPreviewMouse=e.mousePosition; e.Use(); 
            }
            if(e.type==EventType.MouseUp) {previewDragging=false;previewRailDragging=false;}
        }
        static bool ValidPosition(Vector3 p)=>!float.IsNaN(p.x)&&!float.IsNaN(p.y)&&!float.IsNaN(p.z)&&!float.IsInfinity(p.x)&&!float.IsInfinity(p.y)&&!float.IsInfinity(p.z);
        static Rect ClipRect(Rect a,Rect b) => Rect.MinMaxRect(Math.Max(a.x,b.x),Math.Max(a.y,b.y),Math.Min(a.xMax,b.xMax),Math.Min(a.yMax,b.yMax));
        static void DrawBorder(Rect r,Color color,float thickness=1)
        {
            UiDraw.DrawRect(new Rect(r.x,r.y,r.width,thickness),color);
            UiDraw.DrawRect(new Rect(r.x,r.yMax-thickness,r.width,thickness),color);
            UiDraw.DrawRect(new Rect(r.x,r.y,thickness,r.height),color);
            UiDraw.DrawRect(new Rect(r.xMax-thickness,r.y,thickness,r.height),color);
        }
        static void DrawArrow(Vector2 center,float angle,Color color)
        {
            Vector2 v=new Vector2(Mathf.Sin(angle*Mathf.Deg2Rad),-Mathf.Cos(angle*Mathf.Deg2Rad))*5;
            Vector2 side=new Vector2(-v.y,v.x)*.6f;
            OverlayDraw.BeginGUI(); OverlayDraw.color=color;
            OverlayDraw.DrawAAPolyLine(2,center-v,center+v);
            OverlayDraw.DrawAAPolyLine(2,center+side,center+v,center-side);
            OverlayDraw.EndGUI();
        }
    }
}
