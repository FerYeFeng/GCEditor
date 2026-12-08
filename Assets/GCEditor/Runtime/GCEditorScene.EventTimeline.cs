using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    public sealed partial class GCEditorScene
    {
        static readonly string[] allEventLanes={"镜头","天空色","粒子","屏幕","可视时间","模型位移","模型旋转","模型其他","天空频谱","判定时间","BPM","轨迹节点","轨迹速度"};
        static readonly string[] modelEventLanes={"显隐","位置","缩放","旋转","颜色"};
        static readonly string[] skyEventLanes={"天空色","背景律动"};
        static readonly string[] railEventLanes={"轨迹速度","轨迹节点","可视时间","BPM"};
        static readonly string[] cameraEventLanes={"跟随参数","机位","目标","滚转","投影","镜头模式","过渡"};
        int cameraPropertyGroup=-1;
        bool CameraTracks=>editCamera&&!eventAllTracks&&!HasAnimationCurves;
        bool fitEventLanes=true;
        float MinimumEventTimelineHeight=>123+eventLaneNames.Length*24;
        bool EventLaneChosen(EventKey key,int lane)
            =>eventSelection.Any(k=>SameEventRecord(k,key)&&(k.Kind!=0||k.CameraGroup<0||k.CameraGroup==lane));
        IEnumerable<EventKey> EventViews()
        {
            foreach(var key in eventKeys.Where(k=>VisibleEventLane(k)>=0))
                if(CameraTracks&&key.Kind==0)
                    for(int lane=0;lane<cameraEventLanes.Length;lane++)
                    {
                        if((key.CameraChannels&(1<<lane))==0)continue;
                        var view=CloneEvent(key);view.CameraGroup=lane;yield return view;
                    }
                else yield return key;
        }
        IEnumerable<Rect> EventRects(EventKey key)
        {
            if(CameraTracks&&key.Kind==0&&key.CameraGroup>=0)
            {
                if((key.CameraChannels&(1<<key.CameraGroup))!=0)yield return CameraEventRect(key,key.CameraGroup);
            }
            else if(CameraTracks&&key.Kind==0)
            {
                for(int lane=0;lane<cameraEventLanes.Length;lane++)
                    if((key.CameraChannels&(1<<lane))!=0)yield return CameraEventRect(key,lane);
            }
            else yield return EventRect(key);
        }
        Rect CameraEventRect(EventKey key,int lane)
            =>new Rect(X(key.Time)-6,grid.y+lane*EventLaneHeight+EventLaneHeight*.5f-6-eventLaneScroll,12,12);
        static readonly string[] noteEventLanes={"主表判定","扩展判定","BPM"};
        static readonly string[] effectsEventLanes={"背景粒子","屏幕特效"};
        bool eventAllTracks;
        float eventLaneScroll;
        float EventLaneHeight=>Math.Max(24,grid.height/eventLaneNames.Length);
        string[] eventLaneNames=>eventAllTracks?allEventLanes:editModels?modelEventLanes:editSky?skyEventLanes:
            editRail?railEventLanes:editCamera?cameraEventLanes:editEffects?effectsEventLanes:noteEventLanes;
        int VisibleEventLane(EventKey key)
        {
            if(key.Kind==6)return -1;
            if(HasAnimationCurves)return CurveKey(key)?0:-1;
            if(eventAllTracks)return key.Lane;
            if(editModels)return key.Kind==5&&stageSelected.Contains(key.Prop)?key.Channel:-1;
            if(editSky)return key.Kind==1?0:key.Kind==3?1:key.Kind==6?2:-1;
            if(editRail)return key.Kind==10?0:key.Kind==9?1:key.Kind==4?2:key.Kind==8?3:-1;
            if(editCamera)return key.Kind==0?0:-1;
            if(editEffects)return key.Kind==2?0:key.Kind==3?1:-1;
            return key.Kind==7?key.Prop:key.Kind==8?2:-1;
        }
        sealed class EventKey
        {
            public int Kind,Index,Prop=-1,Channel,Time,Lane;
            public int CameraGroup=-1,CameraChannels=127;
            public byte[] Bytes,Points;
            public Color Color;
        }
        readonly List<EventKey> eventKeys=new List<EventKey>();
        readonly List<EventKey> eventSelection=new List<EventKey>(),eventClipboardGroup=new List<EventKey>();
        readonly List<EventKey> eventDragOriginals=new List<EventKey>();
        bool eventBox;
        Vector2 eventBoxStart;
        Rect eventMarquee;
        ChartDocument eventDocument;
        int eventRevision=-1;
        EventKey selectedEvent,eventClipboard,eventDrag;
        bool eventFocus,eventDragChanged;
        double eventDragStartTime;
        float eventDragStartX;
        static Color EventKeyColor(int kind,int channel,byte[] record,Color fallback)
        {
            int offset=kind==1?4:kind==2?16:kind==3?8:kind==5&&channel==4?6:-1;
            // Timeline swatches keep their hue visible even for fully transparent animation values.
            return offset>=0&&record!=null&&record.Length>=offset+3?
                (Color)new Color32(record[offset],record[offset+1],record[offset+2],255):fallback;
        }
        void CacheEventKeys()
        {
            if(eventDocument==doc&&eventRevision==previewRevision)return;
            eventDocument=doc;eventRevision=previewRevision;eventKeys.Clear();
            for(int kind=0;kind<presentationSections.Length;kind++)
            {
                try
                {
                var records=ChartTables.Read(doc.Sections[presentationSections[kind]],presentationStrides[kind]);
                var extras=kind==1?ChartTables.BackgroundPoints(doc,records):null;
                var changedCamera=new Dictionary<int,int>();
                if(kind==0)
                {
                    byte[] previous=null;
                    foreach(int index in Enumerable.Range(0,records.Count).OrderBy(i=>ChartDocument.I(records[i],0)))
                    {changedCamera[index]=CameraEditing.ChangedChannels(records[index],previous);previous=records[index];}
                }
                for(int i=0;i<records.Count;i++)
                {
                    byte[] key=records[i];Color color=kind==0?Color.cyan:kind==4?new Color(.4f,.7f,1):Color.white;
                    color=EventKeyColor(kind,0,key,color);
                    eventKeys.Add(new EventKey{Kind=kind,Index=i,Time=ChartDocument.I(key,0),Lane=kind,Bytes=key,Points=extras?[i],Color=color,
                        CameraChannels=kind==0?changedCamera[i]:127});
                }
                }
                catch(InvalidDataException error){status=presentationNames[kind]+"："+error.Message;}
            }
            try
            {
            var scene=StageDocument.Read(doc);
            for(int prop=0;prop<scene.Props.Count;prop++)
                for(int channel=0;channel<5;channel++)
                    for(int i=0;i<scene.Props[prop].Keys[channel].Count;i++)
                    {
                        byte[] key=scene.Props[prop].Keys[channel][i];
                        eventKeys.Add(new EventKey{Kind=5,Prop=prop,Channel=channel,Index=i,Time=ChartDocument.I(key,0),Bytes=key,
                            Lane=channel==1?5:channel==3?6:7,Color=EventKeyColor(5,channel,key,
                                channel==1?new Color(.3f,1,.5f):channel==3?new Color(1,.65f,.25f):new Color(.8f,.55f,1))});
                    }
            }
            catch(IOException error){status="背景动画："+error.Message;}
            if(doc.Sky!=null)for(int i=0;i<doc.Sky.Frames.Count;i++)
            {
                var frame=doc.Sky.Frames[i];
                byte[] json=System.Text.Encoding.UTF8.GetBytes(Newtonsoft.Json.JsonConvert.SerializeObject(frame));
                var record=new byte[json.Length+4];ChartDocument.PutI(record,0,frame.Time);Array.Copy(json,0,record,4,json.Length);
                eventKeys.Add(new EventKey{Kind=6,Index=i,Time=frame.Time,Lane=8,Bytes=record,
                    Color=new Color(frame.SpectrumRed,frame.SpectrumGreen,frame.SpectrumBlue)});
            }
            for(int source=0;source<(doc.ExtensionBytes==null?1:2);source++)
            {
                var timing=NoteTimingDocument.Read(doc,source==1);
                for(int channel=0;channel<4;channel++)
                    for(int i=0;i<timing.Tables[channel].Count;i++)
                    {
                        var frame=timing.Tables[channel][i];
                        eventKeys.Add(new EventKey{Kind=7,Prop=source,Channel=channel,Index=i,Time=ChartDocument.I(frame,0),Bytes=frame,Lane=9,Color=new Color(.9f,.65f,.4f)});
                    }
            }
            for(int i=0;i<doc.Tempos.Count;i++)
            {
                var tempo=doc.Tempos[i];var bytes=new byte[8];ChartDocument.PutI(bytes,0,(int)tempo.Time);ChartDocument.PutF(bytes,4,(float)tempo.Bpm);
                eventKeys.Add(new EventKey{Kind=8,Index=i,Time=(int)tempo.Time,Bytes=bytes,Lane=10,Color=Color.yellow});
            }
            for(int i=0;i<doc.Rail.Count;i++)
            {
                var point=doc.Rail[i];var bytes=new byte[16];ChartDocument.PutI(bytes,0,(int)point.Time);
                if(!ValidPosition(point.Position)||point.Time<0||(i>0&&point.Time<doc.Rail[i-1].Time))break;
                if(!ChartEditing.RailKey(point))continue;
                for(int axis=0;axis<3;axis++)ChartDocument.PutF(bytes,4+axis*4,point.Position[axis]);
                eventKeys.Add(new EventKey{Kind=9,Index=i,Time=(int)point.Time,Bytes=bytes,Lane=11,Color=new Color(.3f,.8f,1)});
            }
            var speedKeys=RailSpeedKeys();
            for(int i=0;i<speedKeys.Count;i++)
            {
                var speed=speedKeys[i];var bytes=new byte[8];ChartDocument.PutI(bytes,0,speed.Time);ChartDocument.PutF(bytes,4,(float)speed.Speed);
                eventKeys.Add(new EventKey{Kind=10,Index=i,Time=speed.Time,Bytes=bytes,Lane=12,Color=new Color(1,.65f,.2f)});
            }
            var selection=eventSelection.ToArray();eventSelection.Clear();
            var identities=eventKeys.ToDictionary(k=>(k.Kind,k.Prop,k.Channel,k.Index));
            var byTime=eventKeys.GroupBy(k=>(k.Kind,k.Prop,k.Channel,k.Time)).ToDictionary(g=>g.Key,g=>g.ToArray());
            foreach(var previous in selection)
            {
                identities.TryGetValue((previous.Kind,previous.Prop,previous.Channel,previous.Index),out var found);
                if(found==null||!found.Bytes.SequenceEqual(previous.Bytes))
                {
                    found=null;
                    if(byTime.TryGetValue((previous.Kind,previous.Prop,previous.Channel,previous.Time),out var candidates))
                        found=candidates.FirstOrDefault(k=>k.Bytes.SequenceEqual(previous.Bytes));
                }
                if(found!=null)
                {
                    var restored=CloneEvent(found);restored.CameraGroup=previous.CameraGroup;
                    if(!eventSelection.Any(k=>SameEvent(k,restored)))eventSelection.Add(restored);
                }
            }
            if(selectedEvent!=null)
            {
                selectedEvent=eventSelection.LastOrDefault();
                if(selectedEvent!=null)
                {
                    if(selectedEvent.Kind==5&&selectedEvent.Prop==stageSelection)
                    {stageChannel=selectedEvent.Channel;stageKey=selectedEvent.Index;}
                    else if(selectedEvent.Kind==6)skyFrameSelection=selectedEvent.Index;
                    else if(selectedEvent.Kind==7){timingTable=selectedEvent.Channel;timingSelection=selectedEvent.Index;}
                    else if(selectedEvent.Kind==9)railSelection=selectedEvent.Index;
                    else if(selectedEvent.Kind==10)SelectRailSpeed(selectedEvent.Index);
                    else if(selectedEvent.Kind<5)tableSelection=selectedEvent.Index;
                }
            }
        }
        Rect EventRect(EventKey key)
        {
            int lane=VisibleEventLane(key);
            if(lane<0)return new Rect(-10000,-10000,0,0);
            if(HasAnimationCurves){var point=CurvePoint(key,animationCurveAxis);return new Rect(point.x-6,point.y-6,12,12);}
            float height=EventLaneHeight;
            if(RailVisibilityLane&&key.Kind==4)return new Rect(X(key.Time)-6,VisibilityY(ChartDocument.F(key.Bytes,4))-6,12,12);
            return new Rect(X(key.Time)-6,grid.y+lane*height+height*.5f-6-eventLaneScroll,12,12);
        }
        bool SameEvent(EventKey a,EventKey b)
            =>SameEventRecord(a,b)&&(a.Kind!=0||a.CameraGroup==b.CameraGroup);
        bool SameEventRecord(EventKey a,EventKey b)
            =>a!=null&&b!=null&&a.Kind==b.Kind&&a.Prop==b.Prop&&a.Channel==b.Channel&&a.Index==b.Index;
        void DrawEventKeys()
        {
            CacheEventKeys();
            if(HasAnimationCurves){DrawAnimationCurves();return;}
            DrawRailVisibilityCurve();
            var chosenKeys=new HashSet<(int,int,int,int)>(eventSelection.Select(k=>(k.Kind,k.Prop,k.Channel,k.Index)));
            GUI.BeginClip(grid);
            foreach(var key in eventKeys.Where(k=>VisibleEventLane(k)>=0&&k.Time>=viewStart&&X(k.Time)<=grid.xMax)
                .OrderBy(k=>chosenKeys.Contains((k.Kind,k.Prop,k.Channel,k.Index))))
            {
                foreach(Rect eventRect in EventRects(key))
                {
                int lane=CameraTracks&&key.Kind==0?
                    Mathf.RoundToInt((eventRect.center.y-grid.y+eventLaneScroll)/EventLaneHeight-.5f):VisibleEventLane(key);
                Rect rect=eventRect;rect.position-=grid.position;
                bool chosen=CameraTracks&&key.Kind==0?EventLaneChosen(key,lane):chosenKeys.Contains((key.Kind,key.Prop,key.Channel,key.Index));
                Color color=key.Color;
                if(CameraTracks&&key.Kind==0)color=laneColors[lane%laneColors.Length];
                if(key.Kind==5&&stageSelected.Count>0&&!stageSelected.Contains(key.Prop))color.a=.25f;
                OverlayDraw.DiamondKey(rect,color,chosen);
                }
            }
            if(eventBox){var box=eventMarquee;box.position-=grid.position;UiDraw.DrawRect(box,new Color(.3f,.7f,1,.15f));DrawBorder(box,Color.cyan);}
            GUI.EndClip();
        }
        bool EventChosen(EventKey key)=>eventSelection.Any(k=>SameEvent(k,key));
        void SelectEvent(EventKey key)
        {
            animationClock.Playing=false;
            musicNoteFocus=false;
            bool skyContext=editSky;
            selectedEvent=key;eventFocus=true;selected.Clear();showInspector=true;focusPreview=false;
            if(!EventChosen(key)){eventSelection.Clear();eventSelection.Add(key);}
            if(key.Kind==7){editEffects=editRail=editModels=editCamera=editSky=false;tab=1;timingExtension=key.Prop==1;timingTable=key.Channel;timingSelection=key.Index;return;}
            if(key.Kind==8){editRail=true;editEffects=editModels=editCamera=editSky=false;tab=2;railInspectorPage=3;return;}
            if(key.Kind==10){editRail=true;editEffects=editModels=editCamera=editSky=false;tab=2;railInspectorPage=1;SelectRailSpeed(key.Index);return;}
            if(key.Kind==9){editRail=true;editEffects=editModels=editCamera=editSky=false;tab=2;railInspectorPage=0;railSelection=key.Index;return;}
            if(key.Kind==4){editRail=true;editEffects=editModels=editCamera=editSky=false;tab=2;railInspectorPage=2;tableKind=4;tableSelection=key.Index;showRailVisibility=true;return;}
            if(skyContext&&key.Kind==1){editSky=true;tab=5;skyColorSelection=key.Index;return;}
            if(key.Kind==6)
            {
                editEffects=editRail=editModels=editCamera=false;editSky=true;tab=5;skyFrameSelection=key.Index;return;
            }
            if(key.Prop<0)
            {
                editRail=key.Kind==4&&editRail;editSky=skyContext&&key.Kind==3;
                editEffects=(key.Kind==2||key.Kind==3)&&!editSky;
                tab=3;tableKind=key.Kind;tableSelection=key.Index;editModels=false;
                if(key.Kind==0){editCamera=true;cameraPropertyGroup=key.CameraGroup;SetNativeView(0);}
                else editCamera=false;
            }
            else
            {if(!stageSelected.Contains(key.Prop))SelectStage(key.Prop);else {stageSelection=key.Prop;RevealStageInHierarchy();}
                editModels=true;editEffects=editRail=editCamera=editSky=false;tab=4;stageChannel=key.Channel;stageKey=key.Index;}
        }
        void DuplicateEvent()
        {
            CacheEventKeys();
            if(eventSelection.Count==0)return;
            var sources=eventSelection.Select(CloneEvent).ToList();
            double delta=SnapEventTime(sources[0],AnimationTime)-sources.Min(k=>k.Time);
            ChangeEvents(()=>WriteEventBatch(sources,k=>ShiftEventRecord(k,delta),insert:true));
            eventSelection.Clear();eventSelection.AddRange(sources);selectedEvent=sources.LastOrDefault();
        }
        static EventKey CloneEvent(EventKey key)
            =>new EventKey{Kind=key.Kind,Index=key.Index,Prop=key.Prop,Channel=key.Channel,Time=key.Time,Lane=key.Lane,
                CameraGroup=key.CameraGroup,CameraChannels=key.CameraChannels,Bytes=key.Bytes==null?null:(byte[])key.Bytes.Clone(),Points=key.Points==null?null:(byte[])key.Points.Clone(),Color=key.Color};
        void DeleteEvent()
        {
            CacheEventKeys();
            if(eventSelection.Count==0)return;
            var sources=eventSelection.Select(CloneEvent).ToList();
            ChangeEvents(()=>WriteEventBatch(sources,k=>k.Bytes,remove:true));selectedEvent=null;eventSelection.Clear();
        }
        bool EventShortcuts(Event e,bool ctrl)
        {
            if(!showEventTimeline||!eventFocus||timelineMode!=1)return false;
            CacheEventKeys();
            if(!ctrl)
            {
                if(e.keyCode==KeyCode.Space){ToggleAnimationPlayback();return true;}
                if(e.keyCode==KeyCode.Home){SeekAnimation(0);return true;}
                if(e.keyCode==KeyCode.End){SeekAnimation(doc.Length);return true;}
            }
            if(ctrl)
            {
                switch(e.keyCode)
                {
                    case KeyCode.A:
                        eventSelection.Clear();if(!e.shift)eventSelection.AddRange(EventViews());
                        selectedEvent=eventSelection.LastOrDefault();return true;
                    case KeyCode.C:CopyEvents();return true;
                    case KeyCode.X:CopyEvents();DeleteEvent();return true;
                    case KeyCode.D:DuplicateEvent();return true;
                    case KeyCode.V:
                        PasteEventClipboard();return true;
                    default:return false;
                }
            }
            if(e.keyCode==KeyCode.Delete||e.keyCode==KeyCode.Backspace){DeleteEvent();return true;}
            if(e.keyCode==KeyCode.LeftArrow||e.keyCode==KeyCode.RightArrow)
            {
                double direction=(e.keyCode==KeyCode.LeftArrow?-1:1)*(e.shift?4:1);
                if(selectedEvent==null)
                {
                    SeekAnimation(animationBeatSnap?doc.Time(doc.Beat(AnimationTime)+direction*GridBeatStep):
                        SnapAnimation(AnimationTime+direction*1000/animationFps));
                    return true;
                }
                var sources=eventSelection.Select(CloneEvent).ToList();
                if(animationBeatSnap)
                {
                    double delta=Math.Max(direction*GridBeatStep,-sources.Min(k=>doc.Beat(k.Time)));
                    ChangeEvents(()=>WriteEventBatch(sources,k=>ShiftEventRecord(k,doc.Time(doc.Beat(k.Time)+delta)-k.Time)));
                }
                else
                {
                    double delta=Math.Max(direction*1000/animationFps,-sources.Min(k=>k.Time));
                    ChangeEvents(()=>WriteEventBatch(sources,k=>ShiftEventRecord(k,delta)));
                }
                eventSelection.Clear();eventSelection.AddRange(sources);selectedEvent=sources.LastOrDefault();return true;
            }
            return false;
        }
        void PasteEventClipboard()
        {
            if(eventClipboardGroup.Count==0)return;
            var sources=eventClipboardGroup.Select(CloneEvent).ToList();
            if(editModels&&stageSelection>=0&&sources.All(k=>k.Kind==5)&&sources.Select(k=>k.Prop).Distinct().Count()==1)
                foreach(var source in sources)source.Prop=stageSelection;
            double delta=SnapEventTime(sources[0],AnimationTime)-sources.Min(k=>k.Time);
            ChangeEvents(()=>WriteEventBatch(sources,k=>ShiftEventRecord(k,delta),insert:true));
            eventSelection.Clear();eventSelection.AddRange(sources);selectedEvent=sources.LastOrDefault();
        }
        void CopyEvents()
        {
            CacheEventKeys();eventClipboardGroup.Clear();eventClipboardGroup.AddRange(eventSelection.Select(CloneEvent));
            eventClipboard=eventClipboardGroup.FirstOrDefault();
        }
        void HandleEventTimeline(Event e)
        {
            if(e.type==EventType.MouseDown&&grid.Contains(e.mousePosition))
            {
                GUI.FocusControl(null);CacheEventKeys();
                EventKey hit=null;
                if(HasAnimationCurves)
                {
                    float nearest=10;
                    foreach(var key in eventKeys.Where(CurveKey))
                        for(int axis=0;axis<3;axis++)
                        {
                            float distance=Vector2.Distance(e.mousePosition,CurvePoint(key,axis));
                            if(distance<nearest){nearest=distance;hit=key;animationCurveAxis=axis;}
                        }
                }
                else hit=EventViews().LastOrDefault(k=>EventRects(k).Any(r=>r.Contains(e.mousePosition)));
                if(CameraTracks&&hit?.Kind==0)
                    cameraPropertyGroup=Mathf.Clamp((int)((e.mousePosition.y-grid.y+eventLaneScroll)/EventLaneHeight),0,cameraEventLanes.Length-1);
                if(hit==null)
                {
                    int lane=(int)((e.mousePosition.y-grid.y+eventLaneScroll)/EventLaneHeight);
                    if(editCamera&&e.button==0&&(cameraEditTool==1||e.clickCount==2))
                    {
                        cameraPropertyGroup=eventAllTracks?-1:Mathf.Clamp(lane,0,cameraEventLanes.Length-1);
                        AddSimpleCameraKey(false,AtX(e.mousePosition.x));e.Use();return;
                    }
                    if(editRail&&e.button==0&&e.clickCount==2&&lane==(eventAllTracks?12:0))
                    {AddRailSpeed(AtX(e.mousePosition.x));e.Use();return;}
                    if(editRail&&e.button==0&&e.clickCount==2&&lane==(eventAllTracks?4:2))
                    {AddRailVisibility(AtX(e.mousePosition.x));e.Use();return;}
                    if(!e.control&&!e.command&&!e.shift){selectedEvent=null;eventSelection.Clear();}
                    eventFocus=true;musicNoteFocus=false;
                    if(e.button==0){eventBox=true;eventBoxStart=e.mousePosition;eventMarquee=new Rect(e.mousePosition,Vector2.zero);GUIUtility.hotControl=timelinePointerControl;}
                    e.Use();return;
                }
                if((e.control||e.command)&&EventChosen(hit))
                {eventSelection.RemoveAll(k=>SameEvent(k,hit));selectedEvent=eventSelection.LastOrDefault();e.Use();return;}
                if(e.control||e.command||e.shift){if(!EventChosen(hit))eventSelection.Add(hit);}
                else if(!EventChosen(hit))eventSelection.Clear();
                SelectEvent(hit);
                if(e.button==1)
                {
                    var menu=new UiMenu();
                    bool camera=hit.Kind==0;
                    menu.AddItem(new GUIContent(camera?"复制整帧":"复制"),false,CopyEvents);
                    menu.AddItem(new GUIContent(camera?"整帧到播放头":"复制到播放头"),false,DuplicateEvent);
                    menu.AddItem(new GUIContent(camera?"删除整帧":"删除关键帧"),false,DeleteEvent);menu.ShowAsWheel();e.Use();return;
                }
                if(e.button==0)
                {
                    if(hit.Kind==9&&doc.RailSpeeds.Count>0&&!HasAnimationCurves)
                    {SeekAnimation(hit.Time);status="转折点时间由速度轨道计算；在游玩画面移动转折点，在速度轨道设置变速。";e.Use();return;}
                    SeekAnimation(hit.Time);eventDrag=hit;eventDragChanged=false;eventDragStartTime=hit.Time;eventDragStartX=e.mousePosition.x;
                    if(hit.Kind==0)status="已选中镜头："+cameraEventLanes[Math.Max(0,hit.CameraGroup)]+"；移动时间、复制、删除作用于原版整帧。";
                    eventDragOriginals.Clear();eventDragOriginals.AddRange(eventSelection.Select(CloneEvent));
                    eventDragDocument=doc.CopyForEventEdit();
                    eventDragStartY=e.mousePosition.y;
                    GUIUtility.hotControl=timelinePointerControl;
                    if(e.clickCount==2&&hit.Kind==0)FrameCamera();
                    e.Use();
                }
            }
            if(e.type==EventType.MouseDrag&&eventDrag!=null)
            {
                if(!eventDragChanged&&(Math.Abs(e.mousePosition.x-eventDragStartX)>3||(HasAnimationCurves||RailVisibilityLane&&eventDrag.Kind==4)&&Math.Abs(e.mousePosition.y-eventDragStartY)>3))
                {animationClock.Playing=false;PushUndo();eventDragChanged=true;}
                if(eventDragChanged)
                {
                    double delta=eventDrag.Kind==9&&doc.RailSpeeds.Count>0?0:
                        SnapEventTime(eventDrag,eventDragStartTime+(e.mousePosition.x-eventDragStartX)/zoom*1000)-eventDragStartTime;
                    delta=Math.Max(delta,-eventDragOriginals.Min(k=>k.Time));
                    var current=eventDragOriginals.Select(CloneEvent).ToList();
                    try
                    {
                        WriteEventBatch(current,k=>DragAnimationRecord(k,delta,e.mousePosition.y),basis:eventDragDocument);
                        eventSelection.Clear();eventSelection.AddRange(current);selectedEvent=current.LastOrDefault();SetDirty(true);RefreshPendingEventPreview();
                    }
                    catch(Exception error){status=error.Message;}
                }
                e.Use();
            }
            if(e.type==EventType.MouseDrag&&eventBox)
            {eventMarquee=ClipRect(Rect.MinMaxRect(Math.Min(eventBoxStart.x,e.mousePosition.x),Math.Min(eventBoxStart.y,e.mousePosition.y),Math.Max(eventBoxStart.x,e.mousePosition.x),Math.Max(eventBoxStart.y,e.mousePosition.y)),grid);e.Use();}
            if(e.type==EventType.MouseUp&&eventBox)
            {
                foreach(var key in EventViews().Where(k=>EventRects(k).Any(r=>eventMarquee.Overlaps(r))))
                    if(!EventChosen(key))eventSelection.Add(key);
                selectedEvent=eventSelection.LastOrDefault();eventBox=false;GUIUtility.hotControl=0;e.Use();
            }
            if(e.type==EventType.MouseUp&&eventDrag!=null){eventDrag=null;eventDragDocument=null;GUIUtility.hotControl=0;e.Use();}
        }
    }
}
