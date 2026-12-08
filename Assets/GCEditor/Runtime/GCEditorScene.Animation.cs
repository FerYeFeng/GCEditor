using System;
using System.Collections.Generic;
using System.Linq;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    internal sealed class TimelineWheelTransport
    {
        internal bool Active;
        internal double Beat,Target;
        internal void Queue(ChartDocument doc,double time,float wheelDeltaY)
        {
            if(wheelDeltaY==0)return;
            if(!Active)Beat=Target=doc.Beat(time);
            // IMGUI: down is positive (seek backward), up is negative (seek forward).
            // The editor's 1/4 grid is a quarter measure: one musical beat.
            Target=Math.Max(0,Math.Min(doc.Beat(doc.Length),Target-Math.Sign(wheelDeltaY)));
            Active=Math.Abs(Target-Beat)>.000001;
        }
        internal double Advance(ChartDocument doc,double elapsed)
        {
            Beat+=(Target-Beat)*(1-Math.Exp(-20*Math.Max(0,elapsed)));
            if(Math.Abs(Target-Beat)<.0001){Beat=Target;Active=false;}
            return Math.Max(0,Math.Min(doc.Length,doc.Time(Beat)));
        }
    }
    internal sealed class AnimationTransport
    {
        internal double Time;
        internal bool Playing;
        internal void Seek(double time,double length){Time=Math.Max(0,Math.Min(length,time));Playing=false;}
        internal void Advance(double elapsed,double length)
        {
            if(!Playing)return;
            Time=Math.Min(length,Time+Math.Max(0,elapsed)*1000);
            if(Time>=length)Playing=false;
        }
    }
    public sealed partial class GCEditorScene
    {
        readonly AnimationTransport animationClock=new AnimationTransport();
        readonly TimelineWheelTransport timelineWheel=new TimelineWheelTransport();
        ChartDocument timelineWheelDocument;
        bool timelineWheelAnimation,applyingTimelineWheel;
        void QueueTimelineWheel(float wheel,bool animation)
        {
            if(wheel==0)return;
            bool independent=animation&&editModels;
            if(timelineWheelDocument!=doc||timelineWheelAnimation!=independent)timelineWheel.Active=false;
            if(independent){EnableAnimationPreview();animationClock.Playing=false;}
            else if(playing)Stop();
            timelineWheelDocument=doc;timelineWheelAnimation=independent;
            timelineWheel.Queue(doc,independent?AnimationTime:cursor,wheel);
        }
        void TickTimelineWheel()
        {
            if(!timelineWheel.Active)return;
            if(timelineWheelDocument!=doc||timelineWheelAnimation&&!editModels)
            {timelineWheel.Active=false;return;}
            double time=timelineWheel.Advance(doc,Time.unscaledDeltaTime);
            applyingTimelineWheel=true;
            try{if(timelineWheelAnimation)SeekAnimation(time);else Seek(time);}
            finally{applyingTimelineWheel=false;}
        }
        bool animationInitialized,animationPreview,drawingAnimationTimeline;
        double animationViewStart;
        float animationZoom=100;
        double AnimationTime=>editModels&&animationInitialized&&!playing?animationClock.Time:cursor;
        bool AnimationPreviewActive=>editModels&&animationPreview&&showEventTimeline&&!playing;
        double ModelSampleTime=>AnimationPreviewActive?AnimationTime/1000:cursor/1000;
        void EnableAnimationPreview()
        {
            if(!editModels)return;
            if(playing)Stop();
            if(!animationInitialized){animationClock.Seek(cursor,doc.Length);animationInitialized=true;}
            animationPreview=true;showEventTimeline=true;
        }
        void SetAnimationRecording(bool value)
        {
            modelAutoKey=value;
            if(value)EnableAnimationPreview();
        }
        void DrawAnimationRecording(string label=null)
        {
            var old=GUI.backgroundColor;
            if(modelAutoKey)GUI.backgroundColor=new Color(1,.35f,.35f);
            bool record=GUILayout.Toggle(modelAutoKey,new GUIContent(modelAutoKey?"停止录制":label??"录制",
                "开启后才自动写入当前时间的关键帧"),UiStyles.toolbarButton,GUILayout.Width(label==null?68:104));
            if(record!=modelAutoKey)SetAnimationRecording(record);
            GUI.backgroundColor=old;
        }
        void SeekAnimation(double time)
        {
            animationManualPan=false;
            if(!applyingTimelineWheel)timelineWheel.Active=false;
            if(!editModels){Seek(time);return;}
            EnableAnimationPreview();
            animationClock.Seek(time,doc.Length);
            chartScene?.InvalidatePreview();
        }
        void RevealAnimationPlayhead()
        {
            double span=Math.Max(1,grid.width)/zoom*1000;
            if(AnimationTime<viewStart||AnimationTime>viewStart+span)
                viewStart=Math.Max(0,AnimationTime-span*.1);
        }
        void SeekTimeline(double time)
        {
            if(drawingAnimationTimeline)SeekAnimation(time);else Seek(time);
        }
        void ToggleAnimationPlayback()
        {
            animationManualPan=false;
            timelineWheel.Active=false;
            if(playing){Stop();return;}
            if(editModels)Seek(AnimationTime>=doc.Length?0:AnimationTime);
            TogglePlay();
        }
        void ExitAnimationPreview()
        {
            animationClock.Playing=false;animationPreview=false;
            chartScene?.InvalidatePreview();
        }
        void DrawAnimationTransport()
        {
            bool active=playing;
            if(GUILayout.Button(new GUIContent(active?"暂停":"播放","播放歌曲与演出"),UiStyles.toolbarButton,GUILayout.Width(42)))ToggleAnimationPlayback();
            if(GUILayout.Button(new GUIContent("停止","停止歌曲并返回起点"),UiStyles.toolbarButton,GUILayout.Width(42)))
            {Stop();Seek(0);if(editModels)SeekAnimation(0);}
            double time=UiLayout.DelayedDoubleField("",AnimationTime,GUILayout.Width(75));
            if(Math.Abs(time-AnimationTime)>.001)SeekAnimation(time);
            GUILayout.Label("ms",UiStyles.miniLabel,GUILayout.Width(20));
            if(editModels&&position.width>900&&GUILayout.Button(new GUIContent("歌曲位置","将动画播放头对齐到歌曲当前位置"),UiStyles.toolbarButton,GUILayout.Width(64)))SeekAnimation(cursor);
            if(editModels&&AnimationPreviewActive&&GUILayout.Button(new GUIContent("返回歌曲","退出独立动画预览"),UiStyles.toolbarButton,GUILayout.Width(64)))ExitAnimationPreview();
        }
        void FitAnimationTimeline()
        {
            CacheEventKeys();
            var keys=eventKeys.Where(k=>VisibleEventLane(k)>=0).ToArray();
            double first=keys.Length==0?0:keys.Min(k=>k.Time),last=keys.Length==0?doc.Length:keys.Max(k=>k.Time);
            zoom=MusicTimelineGeometry.FitZoom(first,last,grid.width);viewStart=Math.Max(0,first-500);
        }
        void DrawAnimationFrameGrid(Rect ruler)
        {
            double frameWidth=zoom/animationFps;
            int step=new[]{1,5,10,15,30,60,120,300,600,1800,3600}.FirstOrDefault(s=>s*frameWidth>=60);
            if(step==0)step=3600;
            long first=(long)Math.Floor(viewStart*animationFps/1000/step)*step;
            for(long frame=first;frame<=AtX(grid.xMax)*animationFps/1000;frame+=step)
            {
                if(frame<0)continue;
                float x=X(frame*1000.0/animationFps);
                if(x<grid.x||x>grid.xMax)continue;
                UiDraw.DrawRect(new Rect(x,grid.y,1,grid.height),new Color(.3f,.33f,.35f,.5f));
                GUI.Label(new Rect(x+3,ruler.y,90,20),(frame/animationFps)+":"+(frame%animationFps).ToString("00"),UiStyles.miniLabel);
            }
        }
        bool animationBeatSnap=true;
        int animationFps=60;
        double SnapAnimation(double time)=>animationBeatSnap?Snap(time):Math.Max(0,Math.Round(time*animationFps/1000,MidpointRounding.AwayFromZero)*1000/animationFps);
        int AnimationKeyTime=>(int)Math.Round(SnapAnimation(AnimationTime));
        double SnapEventTime(EventKey key,double time)=>key.Kind==0||key.Kind==1||key.Kind==2||key.Kind==3||key.Kind==5||key.Kind==6?SnapAnimation(time):Snap(time);
        static byte[] ShiftEventRecord(EventKey key,double delta)
        {
            var record=(byte[])key.Bytes.Clone();
            ChartDocument.PutI(record,0,(int)Math.Max(0,Math.Round(key.Time+delta)));
            return record;
        }
        ChartDocument eventDragDocument;
        int[] pendingEventPreview;
        void ChangeEvents(Action action)
        {
            animationClock.Playing=false;
            try{Change(action);}
            catch(Exception error){status=error.Message;}
        }
        void RefreshPendingEventPreview()
        {
            if(pendingEventPreview!=null&&pendingEventPreview.All(k=>k==0||k==5||k==6))
                chartScene?.RefreshAnimation(doc,previewRevision,pendingEventPreview.Contains(5),pendingEventPreview.Contains(0));
            pendingEventPreview=null;
        }
        void WriteEventBatch(List<EventKey> sources,Func<EventKey,byte[]> transform,bool remove=false,bool insert=false,ChartDocument basis=null)
        {
            // Work on a document copy first: collisions and minimum-count checks must be atomic.
            ChartDocument original=doc,working=(basis??doc).CopyForEventEdit();
            var records=sources.Select(transform).ToArray();
            var updates=sources.Select((key,i)=>new {Key=key,Record=records[i],Order=i})
                .GroupBy(p=>new {p.Key.Kind,p.Key.Prop,p.Key.Channel}).ToArray();
            var previous=sources.Select(CloneEvent).ToArray();
            try
            {
                doc=working;
                foreach(var group in updates)
                {
                    int kind=group.Key.Kind;
                    if(kind<=5||kind==7)
                    {
                        StageDocument stage=null;NoteTimingDocument timing=null;
                        List<byte[]> table,points=null;
                        if(kind<5)
                        {
                            table=ChartTables.Read(doc.Sections[presentationSections[kind]],presentationStrides[kind]);
                            if(kind==1)points=ChartTables.BackgroundPoints(doc,table);
                        }
                        else if(kind==5)
                        {
                            stage=StageDocument.Read(doc);
                            if(group.Key.Prop<0||group.Key.Prop>=stage.Props.Count)throw new InvalidOperationException("物体已删除");
                            table=stage.Props[group.Key.Prop].Keys[group.Key.Channel];
                        }
                        else
                        {timing=NoteTimingDocument.Read(doc,group.Key.Prop==1);table=timing.Tables[group.Key.Channel];}
                        // Camera rows are property views of one native record. Apply each record once.
                        var unique=kind==0?group.GroupBy(p=>p.Key.Index).Select(g=>g.First()).ToArray():group.ToArray();
                        var cameraRecords=kind==0?unique.ToDictionary(p=>p.Key.Index,p=>p.Record):null;
                        var next=KeyframeEditing.Apply(table,unique.Select(p=>p.Key.Index).ToArray(),unique.Select(p=>p.Record).ToArray(),remove,insert);
                        List<byte[]> nextPoints=null;
                        if(points!=null)
                            nextPoints=next.Select(frame=>{
                                var updated=group.FirstOrDefault(p=>ReferenceEquals(p.Record,frame));
                                if(updated!=null)return updated.Key.Points??ChartTables.DefaultBackgroundPoints(frame);
                                return points[table.IndexOf(frame)];
                            }).ToList();
                        foreach(var update in group)
                        {
                            var record=kind==0?cameraRecords[update.Key.Index]:update.Record;
                            update.Key.Bytes=record;update.Key.Time=ChartDocument.I(record,0);update.Key.Index=next.IndexOf(record);
                        }
                        if(kind<5)
                        {
                            doc.Sections[presentationSections[kind]]=ChartTables.Write(next,presentationStrides[kind]);
                            if(nextPoints!=null&&ChartTables.DirectoryOffset(doc)>=0)ChartTables.WriteExtension(doc,1,nextPoints,21);
                        }
                        else if(kind==5)
                        {stage.Props[group.Key.Prop].Keys[group.Key.Channel]=next;stage.Save(doc);}
                        else {table.Clear();table.AddRange(next);timing.Save(doc,group.Key.Prop==1);}
                    }
                    else
                    {
                        var table=SpecialEventRecords(doc,kind);
                        var next=KeyframeEditing.Apply(table,group.Select(p=>p.Key.Index).ToArray(),group.Select(p=>p.Record).ToArray(),remove,insert);
                        Dictionary<byte[],RailPoint> railUpdates=null;
                        if(kind==6)
                        {
                            doc.Sky.Frames=next.Select(frame=>{
                                var sky=Newtonsoft.Json.JsonConvert.DeserializeObject<SkyFrame>(System.Text.Encoding.UTF8.GetString(frame,4,frame.Length-4));
                                sky.Time=ChartDocument.I(frame,0);
                                if(insert&&group.Any(p=>ReferenceEquals(p.Record,frame)))sky.Id=Guid.NewGuid().ToString("N");
                                return sky;
                            }).ToList();
                        }
                        else if(kind==8)
                        {
                            if(next.Count==0)throw new InvalidOperationException("至少保留一个 BPM");
                            if(ChartDocument.I(next[0],0)!=0)throw new InvalidOperationException("第一个 BPM 必须保留在 0 毫秒");
                            var previousTempos=doc.Tempos.Select(t=>t.Clone()).ToArray();
                            doc.Tempos=next.Select(frame=>new Tempo{Time=ChartDocument.I(frame,0),Bpm=Math.Max(1,ChartDocument.F(frame,4))}).ToList();
                            if(doc.RailFollowsBpm)ChartEditing.RetimeRailForTempo(doc,previousTempos);
                        }
                        else if(kind==9)
                        {
                            if(next.Count<2)throw new InvalidOperationException("轨迹至少保留两个节点");
                            var suffix=doc.Rail.Skip(table.Count).ToList();
                            doc.Rail=next.Select(frame=>{
                                var edited=group.FirstOrDefault(p=>ReferenceEquals(p.Record,frame));
                                int index=edited!=null?(insert?-1:edited.Key.Index):table.IndexOf(frame);
                                return new RailPoint{Time=ChartDocument.I(frame,0),
                                    Position=new Vector3(ChartDocument.F(frame,4),ChartDocument.F(frame,8),ChartDocument.F(frame,12)),
                                    Raw=index<0?null:doc.Rail[index].Raw,SpeedSample=index>=0&&doc.Rail[index].SpeedSample,
                                    CurveSample=index>=0&&doc.Rail[index].CurveSample,
                                    CurveSegment=index>=0&&doc.Rail[index].CurveSegment,
                                    CurveT=index<0?0:doc.Rail[index].CurveT,
                                    CurveBend=index<0?Vector3.zero:doc.Rail[index].CurveBend,
                                    EditorKey=index<0||doc.Rail[index].EditorKey,
                                    CurveOffset=index<0?Vector3.zero:doc.Rail[index].CurveOffset};
                            }).Concat(suffix).ToList();
                            railUpdates=next.Select((frame,index)=>(frame,index)).ToDictionary(p=>p.frame,p=>doc.Rail[p.index]);
                            ChartEditing.RefreshRailCurves(doc.Rail);
                            if(doc.RailSpeeds.Count>0)ChartEditing.BakeRailSpeeds(doc);
                        }
                        else if(kind==10)
                        {
                            if(next.Count==0||ChartDocument.I(next[0],0)!=0)throw new InvalidOperationException("必须保留零时刻的初始速度。");
                            doc.RailSpeeds=next.Select(frame=>new RailSpeedPoint{Time=ChartDocument.I(frame,0),Speed=ChartDocument.F(frame,4)}).ToList();
                            ChartEditing.BakeRailSpeeds(doc);
                        }
                        var actualSky=kind==6?SpecialEventRecords(doc,6):null;
                        foreach(var update in group)
                        {
                            update.Key.Index=next.IndexOf(update.Record);update.Key.Bytes=update.Record;update.Key.Time=ChartDocument.I(update.Record,0);
                            if(actualSky!=null&&update.Key.Index>=0)update.Key.Bytes=actualSky[update.Key.Index];
                            if(railUpdates!=null&&railUpdates.TryGetValue(update.Record,out var point))
                            {
                                update.Key.Index=doc.Rail.IndexOf(point);update.Key.Time=(int)point.Time;
                                var bytes=new byte[16];ChartDocument.PutI(bytes,0,update.Key.Time);
                                for(int axis=0;axis<3;axis++)ChartDocument.PutF(bytes,4+axis*4,point.Position[axis]);
                                update.Key.Bytes=bytes;
                            }
                        }
                    }
                }
                original.Sections=working.Sections;original.Header=working.Header;
                original.ExtensionBytes=working.ExtensionBytes;original.ExtensionRecordsStart=working.ExtensionRecordsStart;
                original.Tempos=working.Tempos;original.Rail=working.Rail;original.Sky=working.Sky;
                original.RailSpeeds=working.RailSpeeds;original.Length=working.Length;
            }
            catch
            {
                for(int i=0;i<sources.Count;i++){sources[i].Index=previous[i].Index;sources[i].Time=previous[i].Time;sources[i].Bytes=previous[i].Bytes;}
                throw;
            }
            finally {doc=original;}
            eventRevision=-1;
            pendingEventPreview=sources.Select(k=>k.Kind).Distinct().ToArray();
        }
        static List<byte[]> SpecialEventRecords(ChartDocument document,int kind)
        {
            var records=new List<byte[]>();
            if(kind==6)foreach(var frame in document.Sky.Frames)
            {
                byte[] json=System.Text.Encoding.UTF8.GetBytes(Newtonsoft.Json.JsonConvert.SerializeObject(frame));
                var bytes=new byte[json.Length+4];ChartDocument.PutI(bytes,0,frame.Time);Array.Copy(json,0,bytes,4,json.Length);records.Add(bytes);
            }
            if(kind==8)foreach(var tempo in document.Tempos)
            {var bytes=new byte[8];ChartDocument.PutI(bytes,0,(int)tempo.Time);ChartDocument.PutF(bytes,4,(float)tempo.Bpm);records.Add(bytes);}
            if(kind==10)foreach(var speed in document.RailSpeeds.Count>0?document.RailSpeeds:ChartEditing.ReadNativeRailSpeeds(document.Rail))
            {var bytes=new byte[8];ChartDocument.PutI(bytes,0,speed.Time);ChartDocument.PutF(bytes,4,(float)speed.Speed);records.Add(bytes);}
            if(kind==9)foreach(var point in document.Rail)
            {
                if(!ValidPosition(point.Position)||point.Time<0||(records.Count>0&&point.Time<ChartDocument.I(records.Last(),0)))break;
                var bytes=new byte[16];ChartDocument.PutI(bytes,0,(int)point.Time);
                for(int axis=0;axis<3;axis++)ChartDocument.PutF(bytes,4+axis*4,point.Position[axis]);
                records.Add(bytes);
            }
            return records;
        }
        void DrawAnimationCommands(float width)
        {
            eventAllTracks=GUILayout.Toolbar(eventAllTracks?1:0,new[]{"当前对象","全部事件"},UiStyles.toolbarButton,GUILayout.Width(142))==1;
            fitEventLanes=GUILayout.Toggle(fitEventLanes,new GUIContent("全栏目","完整显示各类轨道；小窗口仍可使用右侧滚动条"),UiStyles.toolbarButton,GUILayout.Width(54));
            if((editModels||editRail)&&!eventAllTracks)
            {
                animationCurves=GUILayout.Toolbar(animationCurves?1:0,new[]{"关键帧","曲线"},UiStyles.toolbarButton,GUILayout.Width(100))==1;
            }
            if(GUILayout.Button(new GUIContent("+","在播放头添加当前轨道关键帧"),UiStyles.toolbarButton,GUILayout.Width(26)))AddAnimationKey();
            if(GUILayout.Button("帧",UiStyles.toolbarButton,GUILayout.Width(28)))AnimationKeyMenu();
            if(width>950)
            {
                if(GUILayout.Button(new GUIContent("前帧","跳到上一关键帧"),UiStyles.toolbarButton,GUILayout.Width(42)))StepAnimationKey(-1);
                if(GUILayout.Button(new GUIContent("后帧","跳到下一关键帧"),UiStyles.toolbarButton,GUILayout.Width(42)))StepAnimationKey(1);
            }
            if(GUILayout.Button("帧选",UiStyles.toolbarButton,GUILayout.Width(42)))
            {
                CacheEventKeys();
                var keys=(eventSelection.Count>0?eventSelection:eventKeys.Where(k=>VisibleEventLane(k)>=0).ToList());
                if(keys.Count>0)
                {
                    double first=keys.Min(k=>k.Time),last=keys.Max(k=>k.Time);
                    zoom=Mathf.Clamp(grid.width/(float)Math.Max(1,(last-first+1000)/1000),2,550);viewStart=Math.Max(0,first-500);
                }
            }
        }
        void AnimationKeyMenu()
        {
            var menu=new UiMenu();
            bool camera=eventSelection.Count>0&&eventSelection.All(k=>k.Kind==0);
            menu.AddItem(new GUIContent(camera?"复制镜头整帧  Ctrl+C":"复制关键帧  Ctrl+C"),false,CopyEvents);
            menu.AddItem(new GUIContent("粘贴到播放头  Ctrl+V"),false,PasteEventClipboard);
            if(eventSelection.Count>0)
            {
                menu.AddItem(new GUIContent(camera?"整帧副本  Ctrl+D":"创建副本  Ctrl+D"),false,DuplicateEvent);
                menu.AddItem(new GUIContent(camera?"整帧移动到播放头":"移动到播放头"),false,()=>{
                    var sources=eventSelection.Select(CloneEvent).ToList();
                    double delta=SnapEventTime(sources[0],AnimationTime)-sources.Min(k=>k.Time);
                    ChangeEvents(()=>WriteEventBatch(sources,k=>ShiftEventRecord(k,delta)));
                    eventSelection.Clear();eventSelection.AddRange(sources);selectedEvent=sources.LastOrDefault();
                });
                menu.AddItem(new GUIContent(camera?"删除镜头整帧  Delete":"删除关键帧  Delete"),false,DeleteEvent);
                if(eventSelection.All(k=>k.Kind==5))
                {
                    menu.AddSeparator("");
                    menu.AddItem(new GUIContent("插值：线性"),false,()=>EditKeyFlags(null,true));
                    menu.AddItem(new GUIContent("插值：保持"),false,()=>EditKeyFlags(null,false));
                    menu.AddItem(new GUIContent("启用循环"),false,()=>EditKeyFlags(true,null));
                    menu.AddItem(new GUIContent("关闭循环"),false,()=>EditKeyFlags(false,null));
                }
            }
            menu.ShowAsContext();
        }
        void EditKeyFlags(bool? loop,bool? blend)
        {
            var sources=eventSelection.Where(k=>k.Kind==5).Select(CloneEvent).ToList();
            ChangeEvents(()=>WriteEventBatch(sources,k=>{
                var bytes=(byte[])k.Bytes.Clone();
                if(loop.HasValue)bytes[4]=(byte)(loop.Value?1:0);
                if(blend.HasValue)bytes[5]=(byte)(blend.Value?1:0);
                return bytes;
            }));
            eventSelection.Clear();eventSelection.AddRange(sources);selectedEvent=sources.LastOrDefault();
        }
        void StepAnimationKey(int direction)
        {
            CacheEventKeys();var times=eventKeys.Where(k=>VisibleEventLane(k)>=0).Select(k=>k.Time).Distinct().OrderBy(t=>t).ToArray();
            if(direction<0){var before=times.Where(t=>t<AnimationTime-.5).ToArray();if(before.Length>0)SeekAnimation(before.Last());}
            else {var after=times.Where(t=>t>AnimationTime+.5).ToArray();if(after.Length>0)SeekAnimation(after.First());}
            double span=Math.Max(1,grid.width)/animationZoom*1000;
            if(AnimationTime<animationViewStart||AnimationTime>animationViewStart+span)
                animationViewStart=Math.Max(0,AnimationTime-span*.1);
            if(drawingAnimationTimeline)viewStart=animationViewStart;
        }
        void AddAnimationKey()
        {
            EnableAnimationPreview();
            if(editModels)
            {
                InsertModelKeys(new[]{stageChannel});
            }
            else if(editCamera)RecordCamera();
            else if(editSky)AddSkyColor();
            else if(editRail)
            {
                if(railInspectorPage==2)AddRailVisibility(cursor);
                else if(railInspectorPage==1)AddRailSpeed(cursor);
                else if(railInspectorPage==3)ChangeTempo(()=>{
                    int time=(int)Math.Round(cursor);
                    if(doc.Tempos.Any(t=>t.Time==time))return;
                    double bpm=doc.Tempos.LastOrDefault(t=>t.Time<=time)?.Bpm??120;
                    doc.Tempos.Add(new Tempo{Time=time,Bpm=bpm});doc.Tempos.Sort((a,b)=>a.Time.CompareTo(b.Time));
                });
                else InsertViewportRail(cursor);
            }
            else if(editEffects)
            {
                presentationRecords=ChartTables.Read(doc.Sections[presentationSections[tableKind]],presentationStrides[tableKind]);
                EditPresentation(()=>{
                    var frame=NewPresentationFrame();presentationRecords=KeyframeEditing.Apply(presentationRecords,new[]{-1},new[]{frame},false,true);
                    tableSelection=presentationRecords.IndexOf(frame);
                });
            }
            else status="请在属性面板选择要添加的判定时间表";
        }
        byte[] CaptureModelKey(StageDocument.Prop prop,int index,int channel)
        {
            var key=StageDocument.Key(channel,AnimationKeyTime,prop);
            if(!chartScene?.PropTransform(index))return key;
            if(channel>=1&&channel<=3)
            {
                Vector3 value=chartScene.MotionValue(index,channel-1,ModelSampleTime);
                for(int axis=0;axis<3;axis++)ChartDocument.PutF(key,6+axis*4,value[axis]);
            }
            else if(channel==4)
            {
                Color32 color=chartScene.PropColor(index,ModelSampleTime);
                key[6]=color.r;key[7]=color.g;key[8]=color.b;key[9]=color.a;
            }
            else key[6]=(byte)(chartScene.PropVisible(index,ModelSampleTime)?1:0);
            return key;
        }
        void InsertModelKeys(int[] channels)
        {
            EnableAnimationPreview();animationClock.Playing=false;
            var scene=ReadStageForUI();int[] indices=SelectedStageIndices(scene);
            if(indices.Length==0){status="先选择物体";return;}
            // Capture before editing or refreshing any object's pose.
            var values=indices.SelectMany(i=>channels.Distinct().Select(ch=>
                (index:i,channel:ch,key:CaptureModelKey(scene.Props[i],i,ch))))
                .Where(v=>StageDocument.KeyChanged(scene.Props[v.index],v.channel,v.key)).ToArray();
            if(values.Length==0){status="属性没有变化，未新增关键帧。";return;}
            EditStage(scene,()=>{
                foreach(var value in values)
                {
                    int keyIndex=StageDocument.UpsertKey(scene.Props[value.index],value.channel,value.key);
                    if(value.index==stageSelection){stageChannel=value.channel;stageKey=keyIndex;}
                }
            });
            status="已插入 "+values.Length+" 个属性关键帧";
        }
        void ToggleModelChannelKey(int channel)
        {
            EnableAnimationPreview();
            var scene=ReadStageForUI();var indices=SelectedStageIndices(scene);
            bool remove=indices.Length>0&&indices.All(i=>scene.Props[i].Keys[channel]
                .Any(k=>ChartDocument.I(k,0)==AnimationKeyTime));
            if(!remove){InsertModelKeys(new[]{channel});return;}
            EditStage(scene,()=>{
                foreach(int i in indices)scene.Props[i].Keys[channel].RemoveAll(k=>ChartDocument.I(k,0)==AnimationKeyTime);
                stageKey=-1;
            });
        }
        void AnimationInsertMenu()
        {
            var menu=new UiMenu();
            if(editModels)
            {
                menu.AddItem(new GUIContent("变换"),false,()=>InsertModelKeys(new[]{1,3,2}));
                for(int ch=0;ch<modelEventLanes.Length;ch++)
                {
                    int channel=ch;
                    menu.AddItem(new GUIContent(modelEventLanes[ch]),false,()=>InsertModelKeys(new[]{channel}));
                }
                menu.AddItem(new GUIContent("全部属性"),false,()=>InsertModelKeys(new[]{0,1,2,3,4}));
            }
            else if(editRail)
            {
                menu.AddItem(new GUIContent("轨迹节点"),false,()=>InsertViewportRail(cursor));
                menu.AddItem(new GUIContent("速度"),false,()=>AddRailSpeed(cursor));
                menu.AddItem(new GUIContent("可视时间"),false,()=>AddRailVisibility(cursor));
            }
            else menu.AddItem(new GUIContent("当前属性"),false,AddAnimationKey);
            menu.ShowAsContext();
        }
        void DrawCompactKeyDetails()
        {
            UiLayout.SectionHeader("关键帧",UiStyles.Motion);
            stageChannel=UiLayout.Popup("属性",stageChannel,modelEventLanes);
            CacheEventKeys();
            var keys=eventSelection.Where(k=>k.Kind==5).ToArray();
            if(keys.Length==0)
            {
                using(new GUILayout.HorizontalScope())
                {
                    if(GUILayout.Button("上一帧"))StepAnimationKey(-1);
                    if(GUILayout.Button("下一帧"))StepAnimationKey(1);
                }
                return;
            }
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("线性"))EditKeyFlags(null,true);
                if(GUILayout.Button("保持"))EditKeyFlags(null,false);
                if(GUILayout.Button("删除"))DeleteEvent();
            }
        }
        bool AnimationWorkflowShortcut(Event e,bool ctrl)
        {
            if(ctrl||e.alt||(!editModels&&!editRail&&!editCamera&&!editSky&&!editEffects))return false;
            if(e.keyCode==KeyCode.I)
            {if(e.shift)AddAnimationKey();else AnimationInsertMenu();return true;}
            return false;
        }
    }
}
