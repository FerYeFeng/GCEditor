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
        bool advanced;
        ChartDocument noteInspectorDocument;
        string noteInspectorContext;
        internal static string NoteInspectorContext(IEnumerable<Note> notes,int style)
            =>style+":"+string.Join(";",notes.OrderBy(n=>n.Id,StringComparer.Ordinal).Select(n=>n.Id+":"+n.Type));
        bool showGuideSettings;
        double shiftMs, scaleTime=1, patternBeats=1;
        int patternCount=8, tableKind, tableSelection=-1, rawOffset;
        bool patternAlternate;
        string rawHex="";
        int rawSection=7;
        Vector2 railListScroll;
        bool railListFollow=true;
        readonly string[] sectionNames={"时间与资源","轨迹可视距离","轨迹采样","音符","镜头","背景粒子","屏幕叠色","其他事件","背景颜色","舞台与扩展"};
        void PrepareFloatingInspector()
        {
            if(inspectorRect.width<=0)
                inspectorRect=new Rect(position.width-inspectorWidth-24,82,
                    Mathf.Max(320,inspectorWidth),Mathf.Min(600,position.height-110));
            inspectorRect=FloatingPanel.Constrain(inspectorRect,position.width,position.height);
        }
        void DrawFloatingInspector()
        {
            int depth=GUI.depth;GUI.depth=-50;
            FloatingPanel.Background(inspectorRect);
            GUI.Label(new Rect(inspectorRect.x+10,inspectorRect.y+3,inspectorRect.width-126,23),"详细属性",UiStyles.boldLabel);
            if(GUI.Button(new Rect(inspectorRect.xMax-112,inspectorRect.y+1,56,24),"停靠"))floatingInspector=false;
            if(GUI.Button(new Rect(inspectorRect.xMax-54,inspectorRect.y+1,50,24),"关闭"))showInspector=false;
            GUILayout.BeginArea(new Rect(inspectorRect.x+5,inspectorRect.y+28,inspectorRect.width-10,inspectorRect.height-33));
            DrawInspector();GUILayout.EndArea();GUI.depth=depth;
        }
        void DrawInspector()
        {
            GUILayout.Space(7);
            if(!floatingInspector)
            {
                using(new GUILayout.HorizontalScope())
                {
                    GUILayout.Label("详细属性",UiStyles.boldLabel);GUILayout.FlexibleSpace();
                    if(GUILayout.Button("浮动",GUILayout.Width(52)))
                    {floatingInspector=true;PrepareFloatingInspector();}
                }
            }
            int nextTab=UiLayout.CategoryTabs(tab,new[]{"音符","谱面","轨迹","表现","物件","天空"},
                new[]{UiStyles.Appearance,UiStyles.Timing,UiStyles.Rail,UiStyles.Effects,UiStyles.Stage,UiStyles.Sky});
            if(nextTab!=tab)
            {
                if(nextTab!=1)SetViewportMode(nextTab==0?0:nextTab==2?1:nextTab==3?2:nextTab==4?3:4);
                tab=nextTab;
            }
            inspectorScroll=GUILayout.BeginScrollView(inspectorScroll);
            float previous=UiInput.labelWidth;
            UiInput.labelWidth=100;
            DrawDisplayRangeSettings();
            if(ViewportMode==0||editRail){DrawFocusSettings();DrawGuideSettings();}
            switch(tab)
            {
                case 0:DrawNoteInspector();break;
                case 1:DrawChartInspector();break;
                case 2:DrawRailInspector();break;
                case 3:DrawStageInspector();break;
                case 4:DrawModelInspector();break;
                case 5:DrawSkyInspector();break;
            }
            UiInput.labelWidth=previous;
            GUILayout.EndScrollView();
        }
        void DrawGuideSettings()
        {
            showGuideSettings=UiLayout.Foldout(showGuideSettings,"小节圆环");
            if(!showGuideSettings)return;
            UiDraw.BeginChangeCheck();
            double ringSize=UiLayout.DelayedDoubleField("环大小（%）",doc.GuideRadius/28*100);
            float radius=double.IsNaN(ringSize)||double.IsInfinity(ringSize)?doc.GuideRadius:
                (float)Math.Max(1,Math.Min(10000,ringSize))*28/100;
            Color32 measure=UiLayout.ColorField("1/1",doc.MeasureColor);
            Color32 beat=UiLayout.ColorField("1/2 · 1/3",doc.BeatColor);
            Color32 eighth=UiLayout.ColorField("1/4 · 1/6",doc.EighthColor);
            Color32 sixteenth=UiLayout.ColorField("1/8 · 1/12",doc.SixteenthColor);
            Color32 subdivisionColor=UiLayout.ColorField("1/16 · 1/24",doc.SubdivisionColor);
            if(UiDraw.EndChangeCheck())
            {
                Change(()=>{
                    doc.GuideRadius=radius;doc.MeasureColor=measure;doc.BeatColor=beat;
                    doc.EighthColor=eighth;doc.SixteenthColor=sixteenth;doc.SubdivisionColor=subdivisionColor;
                });
                chartScene?.RefreshAnimation(doc,previewRevision,false,false);
            }
        }
        void SetGuideLength(float length)
        {
            if(length==doc.GuideLength)return;
            Change(()=>doc.GuideLength=length);
            chartScene?.RefreshAnimation(doc,previewRevision,false,false);
        }
        void Field(string label,double current,Action<double> set,bool integer=false)
        {
            UiDraw.BeginChangeCheck();
            double value=integer?UiLayout.DelayedIntField(label,(int)current):UiLayout.DelayedDoubleField(label,current);
            if(UiDraw.EndChangeCheck()) Change(()=>set(value));
        }
        void DrawNoteInspector()
        {
            var notes=doc.Notes.Where(n=>selected.Contains(n.Id)).ToList();
            string context=NoteInspectorContext(notes,noteStyleTab);
            if(noteInspectorDocument!=doc||noteInspectorContext!=context)
            {
                UiLayout.ResetFieldEdits();
                noteInspectorDocument=doc;noteInspectorContext=context;
            }
            GUILayout.Space(8);
            GUILayout.Label(notes.Count==0?"新音符":notes.Count==1?"音符属性":notes.Count+" 个音符",UiStyles.boldLabel);
            UiDraw.BeginChangeCheck();
            double defaultAppear=UiLayout.DelayedDoubleField("新音符提前 (拍)",DefaultNoteAppear);
            if(UiDraw.EndChangeCheck()&&defaultAppear>0&&!double.IsNaN(defaultAppear)&&!double.IsInfinity(defaultAppear))
                DefaultNoteAppear=defaultAppear;
            if(notes.Count>0&&GUILayout.Button("所选使用默认提前拍数"))
                Change(()=>{double value=DefaultNoteAppear;foreach(var n in notes)n.Appear=value;});
            if(notes.Count==0)
            {
                DrawDefaultNoteColors();
                UiLayout.SectionHeader("类型与外观",UiStyles.Appearance);
                newType=NoteTypePopup("类型",newType);
                if(NotePlacement.Directional(newType))
                {UiLayout.SectionHeader("方向",UiStyles.Direction);DrawDirectionSettings(notes);}
                if(GUILayout.Button("在播放头添加"))
                    Change(()=>{var n=NewNote(Snap(cursor),newType);doc.Notes.Add(n);selected.Add(n.Id);doc.Length=Math.Max(doc.Length,doc.NoteEnd(n)+1000);});
                if(doc.BrushTemplate==null)doc.BrushTemplate=NewNote(0,newType);
                if(doc.BrushTemplate.Type!=newType)
                {
                    if(!NotePlacement.SupportsMovement(newType))
                        doc.BrushTemplate.HasMovementDirection=doc.BrushTemplate.MovementFreePlane=false;
                    doc.BrushTemplate.Type=newType;doc.BrushTemplate.Raw=doc.Record(doc.BrushTemplate);
                    NotePalette.Apply(doc.BrushTemplate,doc.DefaultNoteColors[newType]);doc.BrushUsesCustomColor=false;
                }
                DrawNoteAppearance(new List<Note>{doc.BrushTemplate});
                DrawPattern();
                return;
            }
            var first=notes[0];
            UiLayout.SectionHeader("类型与外观",UiStyles.Appearance);
            UiDraw.showMixedValue=notes.Any(n=>n.Type!=first.Type);
            UiDraw.BeginChangeCheck();
            int type=NoteTypePopup("类型",first.Type);
            if(UiDraw.EndChangeCheck()) Change(()=>ApplyNoteType(notes,type));
            UiDraw.showMixedValue=false;
            DrawNoteAppearance(notes);
            UiLayout.SectionHeader("时间与长度",UiStyles.Timing);
            if(notes.Count==1)
            {
                Field("时间 (ms)",first.Time,v=>first.Time=Math.Max(0,v));
                Field("拍数",doc.Beat(first.Time),v=>first.Time=Math.Max(0,doc.Time(v)));
            }
            var sustained=notes.Where(n=>doc.Sustained(n)).ToList();
            if(sustained.Count>0)
            {
                UiDraw.showMixedValue=sustained.Any(n=>n.Duration!=sustained[0].Duration);
                Field("长度 (拍)",sustained[0].Duration,v=>{
                    foreach(var n in notes.Where(n=>doc.Sustained(n)))
                    {
                        n.Duration=Math.Max(1.0/192,v);
                        doc.Length=Math.Max(doc.Length,doc.NoteEnd(n)+1000);
                    }
                });
                UiDraw.showMixedValue=false;
            }
            UiDraw.showMixedValue=notes.Any(n=>n.Appear!=first.Appear);
            Field("提前出现 (拍)",first.Appear,v=>{if(v>=0&&!double.IsInfinity(v)&&!double.IsNaN(v))foreach(var n in notes)n.Appear=v;});
            UiDraw.showMixedValue=false;
            var directional=notes.Where(n=>NotePlacement.Directional(n.Type)).ToList();
            if(directional.Count>0)
            {
                UiLayout.SectionHeader("滑动方向",UiStyles.Direction);
                DrawDirectionSettings(notes);
                double angle=NoteViewAngle(directional[0]);
                var pair=ChartEditing.SelectedSlidePair(doc.Notes,notes);
                bool pairDirection=pair.Length==2;
                double other=pairDirection?NoteViewAngle(pair[1]):angle;
                double difference=ChartEditing.SlidePairDelta(angle,other);
                UiDraw.showMixedValue=!pairDirection&&directional.Any(n=>Math.Abs((NoteViewAngle(n)-angle+540)%360-180)>.1);
                Field(pairDirection?"整体方向":"方向角度",pairDirection?ChartEditing.SlidePairCenter(angle,other):angle,
                    v=>SetSelectedNoteDirection(notes,v));
                UiDraw.showMixedValue=false;
                if(pairDirection)
                {
                    Field("两箭头夹角（°）",Math.Abs(difference),
                        v=>ChartEditing.SetSlidePairSeparation(pair,NoteViewAngle,SetNoteViewAngle,v));
                    using(new GUILayout.HorizontalScope())
                    {
                        if(GUILayout.Button("同向展开"))
                            Change(()=>ChartEditing.SetSlidePairSeparation(pair,NoteViewAngle,SetNoteViewAngle,slidePairAngle));
                        if(GUILayout.Button("相反方向"))
                            Change(()=>ChartEditing.SetSlidePairSeparation(pair,NoteViewAngle,SetNoteViewAngle,180));
                    }
                }
                using(new GUILayout.HorizontalScope())
                {
                    foreach(var arrow in new[]{Tuple.Create("↑",0),Tuple.Create("→",90),Tuple.Create("↓",180),Tuple.Create("←",270)})
                        if(GUILayout.Button(arrow.Item1,GUILayout.Height(24))) Change(()=>SetSelectedNoteDirection(notes,arrow.Item2));
                }
                if(notes.Count==1&&CanAddSlidePair(first)&&GUILayout.Button(new GUIContent("同向双滑","在相同时间添加第二个滑动音符，并对称展开方向")))
                    AddSlidePair(first);
            }
            var hideable=notes.Where(ChartEditing.CanHideNote).ToList();
            if(hideable.Count>0)
            {
                UiDraw.showMixedValue=hideable.Any(n=>n.HiddenType!=hideable[0].HiddenType);
                UiDraw.BeginChangeCheck();
                bool hidden=UiLayout.Toggle("隐藏音符",hideable[0].HiddenType);
                if(UiDraw.EndChangeCheck()) Change(()=>ChartEditing.SetHiddenNotes(hideable,hidden));
                UiDraw.showMixedValue=false;
            }
            if(doc.ExtensionBytes!=null)
            {
                UiDraw.BeginChangeCheck();
                bool extension=UiLayout.Toggle("扩展音符表",first.Extension);
                if(UiDraw.EndChangeCheck()) Change(()=>{foreach(var n in notes)n.Extension=extension;});
            }
            GUILayout.Space(8);
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("复制"))Copy();
                if(GUILayout.Button("粘贴"))Paste();
                if(GUILayout.Button("删除"))Delete();
            }
            GUILayout.Space(8);UiLayout.SectionHeader("批量处理",UiStyles.Timing);
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("前移一格"))ShiftNotes(-GridBeatStep);
                if(GUILayout.Button("后移一格"))ShiftNotes(GridBeatStep);
                if(GUILayout.Button("移到播放头"))
                    Change(()=>ChartEditing.Shift(doc,notes,doc.Beat(Snap(cursor))-notes.Min(n=>doc.Beat(n.Time))));
            }
            shiftMs=UiLayout.DoubleField("平移 (ms)",shiftMs);
            if(GUILayout.Button("平移所选")) Change(()=>{
                double delta=Math.Max(shiftMs,-notes.Min(n=>n.Time));
                foreach(var n in notes){n.Time+=delta;doc.Length=Math.Max(doc.Length,doc.NoteEnd(n)+1000);}
            });
            scaleTime=UiLayout.DoubleField("时间倍率",scaleTime);
            if(GUILayout.Button("缩放所选时间")&&scaleTime>0)
                Change(()=>{double origin=notes.Min(n=>n.Time);foreach(var n in notes){n.Time=origin+(n.Time-origin)*scaleTime;n.Duration*=scaleTime;}});
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("吸附到网格"))Change(()=>ChartEditing.QuantizeStep(doc,notes,GridBeatStep));
                if(notes.Count>1&&GUILayout.Button("左右镜像"))MirrorNoteSelection(notes);
                if(notes.Count>1&&GUILayout.Button("上下翻转"))MirrorNoteSelection(notes,true);
            }
            if(GUILayout.Button("反转所选节奏"))Change(()=>{
                double a=notes.Min(n=>n.Time),b=notes.Max(n=>doc.NoteEnd(n));
                foreach(var n in notes)n.Time=a+b-doc.NoteEnd(n);
            });
        }
        void DrawDirectionSettings(List<Note> notes)
        {
            var slides=notes.Where(n=>n.Type==2||n.Type==11).ToList();
            if(notes.Count==0?(newType==2||newType==11):slides.Count>0&&notes.All(n=>n.Type!=10))
            {
                bool dual=notes.Count==0?newType==11:slides[0].Type==11;
                UiDraw.showMixedValue=slides.Any(n=>(n.Type==11)!=dual);
                UiDraw.BeginChangeCheck();
                bool next=UiLayout.Toggle("双向",dual);
                if(UiDraw.EndChangeCheck())
                {
                    if(notes.Count==0)newType=next?11:2;
                    else Run(()=>Change(()=>ChartEditing.SetSlideBidirectional(doc.Notes,slides,next)));
                }
                UiDraw.showMixedValue=false;
            }
            bool ordinarySlides=notes.Count==0?newType==2:notes.All(ChartEditing.PairSlide);
            using(new GUILayout.HorizontalScope())
            {
                bool snapAngle=GUILayout.Toggle(directionSnap,new GUIContent("45°吸附","方向按 45 度吸附；放置时 Shift 临时自由调整"),UiStyles.toolbarButton);
                if(snapAngle!=directionSnap){directionSnap=snapAngle;AppSettings.SetBool("GCEditor.DirectionSnap",snapAngle);}
                if(ordinarySlides)
                {
                    bool separate=GUILayout.Toggle(autoSeparateSlides,new GUIContent("自动分开同向双滑","放置两个同向的普通滑动时，自动展开夹角"),UiStyles.toolbarButton);
                    if(separate!=autoSeparateSlides){autoSeparateSlides=separate;AppSettings.SetBool("GCEditor.AutoSeparateSlides",separate);}
                }
            }
            if(ordinarySlides&&autoSeparateSlides&&ChartEditing.SelectedSlidePair(doc.Notes,notes).Length==0)
            {
                UiDraw.BeginChangeCheck();
                double angle=UiLayout.DelayedDoubleField("新增双滑夹角（°）",slidePairAngle);
                if(UiDraw.EndChangeCheck()&&!double.IsNaN(angle)&&!double.IsInfinity(angle))
                {
                    slidePairAngle=Math.Max(1,Math.Min(90,angle));
                    AppSettings.SetString("GCEditor.SlidePairSeparation",slidePairAngle.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
            }
        }
        void DrawPattern()
        {
            GUILayout.Space(14);UiLayout.SectionHeader("节奏生成",UiStyles.Timing);
            patternCount=UiLayout.IntSlider("数量",patternCount,1,128);
            patternBeats=UiLayout.DoubleField("间隔 (拍)",patternBeats);
            patternAlternate=UiLayout.Toggle("左右交替",patternAlternate);
            if(GUILayout.Button("从播放头生成")&&patternBeats>0)
                Change(()=>{
                    selected.Clear();double beat=doc.Beat(Snap(cursor));
                    for(int i=0;i<patternCount;i++)
                    {
                        var n=NewNote(doc.Time(beat+i*patternBeats),newType);if(patternAlternate&&NotePlacement.Directional(n.Type))SetNoteInputAngle(n,i%2==0?90:270);
                        doc.Notes.Add(n);selected.Add(n.Id);
                    }
                    doc.Length=Math.Max(doc.Length,doc.Notes.Max(n=>doc.NoteEnd(n))+1000);
                });
        }
        void DrawRawNote(List<Note> notes)
        {
            var first=notes[0];
            byte[] raw=doc.Record(first);
            UiLayout.SectionHeader("三维移动（原谱）",UiStyles.Advanced);
            Field("三维方向（°）",first.Yaw,v=>{foreach(var n in notes)n.Yaw=v;});
            Field("三维俯仰（°）",first.Pitch,v=>{foreach(var n in notes)n.Pitch=v;});
            UiLayout.SectionHeader("原始参数",UiStyles.Advanced);
            foreach(var field in new[]{
                Tuple.Create("主体纹理",6),Tuple.Create("效果纹理",8),Tuple.Create("效果程序",10),Tuple.Create("替代程序",12),
                Tuple.Create("保留资源 14",14),Tuple.Create("持续尾迹纹理",16),Tuple.Create("持续尾迹程序",18),Tuple.Create("散射模式",20),Tuple.Create("保留资源 22",22)})
            {
                int at=field.Item2;
                Field(field.Item1,unchecked((short)ChartDocument.U16(raw,at)),v=>{
                    foreach(var n in notes){EnsureRaw(n);short s=(short)Math.Max(short.MinValue,Math.Min(short.MaxValue,v));n.Raw[at]=(byte)(s>>8);n.Raw[at+1]=(byte)s;}
                },true);
            }
            foreach(var field in new[]{Tuple.Create("移动距离",25),Tuple.Create("移动起点 (拍)",43),Tuple.Create("移动终点 (拍)",47),Tuple.Create("移动振幅",67)})
            {
                int at=field.Item2;
                Field(field.Item1,ChartDocument.F(raw,at),v=>{foreach(var n in notes){EnsureRaw(n);ChartDocument.PutF(n.Raw,at,(float)v);}});
            }
            foreach(var at in new[]{24,37,38})
            {
                int p=at;
                Field("原生标志 "+at,raw[at],v=>{foreach(var n in notes){
                    EnsureRaw(n);byte next=(byte)Math.Max(0,Math.Min(255,v));
                    if(p!=37||NotePlacement.SupportsMovement(n.Type)||next==0||next==n.Raw[p])n.Raw[p]=next;
                }},true);
            }
            foreach(var field in new[]{Tuple.Create("参数 A",55),Tuple.Create("参数 B",59),Tuple.Create("参数 C",63),Tuple.Create("参数 D",71),Tuple.Create("参数 E",95)})
            {
                int at=field.Item2;
                Field(field.Item1,ChartDocument.I(raw,at),v=>{foreach(var n in notes){EnsureRaw(n);ChartDocument.PutI(n.Raw,at,(int)v);}},true);
            }
            foreach(int at in new[]{75,79,83,87,91})
            {
                int offset=at;
                Field("保留浮点 "+at,ChartDocument.F(raw,at),v=>{foreach(var n in notes){EnsureRaw(n);ChartDocument.PutF(n.Raw,offset,(float)v);}});
            }
            GUILayout.Label("原始记录",UiStyles.miniBoldLabel);
            if(GUILayout.Button("载入所选记录字节"))rawHex=BitConverter.ToString(raw).Replace("-"," ");
            rawHex=UiLayout.TextArea(rawHex,GUILayout.Height(65));
            if(GUILayout.Button("应用记录字节"))Run(()=>{
                var bytes=ParseHex(rawHex);
                if(bytes.Length!=99)throw new InvalidDataException("音符记录必须为 99 字节。");
                if(!NotePlacement.SupportsMovement(bytes[4])&&bytes[37]!=0&&
                    !notes.All(n=>n.Type==bytes[4]&&doc.Record(n)[37]==bytes[37]))
                    throw new InvalidDataException("持续类音符不支持新设移动。");
                if(bytes[5]!=0&&!ChartEditing.CanHideNote(new Note{Type=bytes[4]})&&
                    !notes.All(n=>n.Hidden&&n.Raw!=null&&n.Raw.Length>=6&&n.Raw[4]==bytes[4]&&n.Raw[5]==bytes[5]))
                    throw new InvalidDataException("该控制记录不能新设为隐藏音符。");
                Change(()=>{foreach(var n in notes){
                    n.Raw=(byte[])bytes.Clone();n.Time=ChartDocument.I(bytes,0);n.Type=bytes[4];n.Hidden=bytes[5]!=0;
                    n.Yaw=ChartDocument.F(bytes,29);n.Pitch=ChartDocument.F(bytes,33);n.Appear=ChartDocument.F(bytes,39);n.Duration=ChartDocument.F(bytes,51);
                }});
            });
        }
        void EnsureRaw(Note n) {n.Raw=doc.Record(n);}
        void DrawChartInspector()
        {
            GUILayout.Space(8);UiLayout.SectionHeader("谱面设置",UiStyles.Timing);
            UiDraw.BeginChangeCheck();
            string title=UiLayout.DelayedTextField("曲名",doc.Title);
            if(UiDraw.EndChangeCheck())Change(()=>doc.Title=title);
            Field("时长 (秒)",doc.Length/1000,v=>doc.Length=Math.Max(1,v)*1000);
            Field("音乐偏移 (ms)",doc.AudioOffset,v=>doc.AudioOffset=v);
            Field("小节起点 (ms)",doc.BeatGridOffset,v=>doc.BeatGridOffset=Math.Max(-600000,Math.Min(600000,v)));
            if(GUILayout.Button("延迟与音频同步…")){audioSettingsOpen=true;audioSettingsTab=0;audioSettingsRect=default;}
            if(!string.IsNullOrEmpty(doc.ImportSummary))UiLayout.HelpBox(doc.ImportSummary,MessageType.Info);
            GUILayout.Label(string.IsNullOrEmpty(doc.AudioPath)?"尚未选择音乐":Path.GetFileName(doc.AudioPath),UiStyles.wordWrappedMiniLabel);
            if(GUILayout.Button("选择音乐"))ChooseAudio();
            if(music.Loading)GUILayout.Label("正在读取音乐…");
            if(music.Error!="")UiLayout.HelpBox(music.Error,MessageType.Warning);
            if(music.Clip!=null&&GUILayout.Button("匹配音乐时长"))Change(()=>doc.Length=Math.Max(1000,music.Clip.length*1000+doc.AudioOffset));
            GUILayout.Space(12);DrawBpmSettings();
            GUILayout.Space(12);GUILayout.Label("循环范围",UiStyles.boldLabel);
            loopA=Math.Max(0,UiLayout.DoubleField("A (ms)",loopA));
            loopB=Math.Max(loopA+1,UiLayout.DoubleField("B (ms)",loopB));
            if(GUILayout.Button("用所选音符设置循环")&&selected.Count>0)
            {
                var notes=doc.Notes.Where(n=>selected.Contains(n.Id)).ToList();
                loopA=Math.Max(0,notes.Min(n=>n.Time)-500);loopB=notes.Max(n=>doc.NoteEnd(n))+500;looping=true;
            }
            GUILayout.Space(12);GUILayout.Label("时间与轨迹外观",UiStyles.boldLabel);
            var b=doc.Sections[0];
            if(b.Length>=12)
            {
                Field("轨迹总时长 (秒)",ChartDocument.F(b,0),v=>ChartDocument.PutF(b,0,(float)v));
                Field("计时参数",ChartDocument.F(b,4),v=>ChartDocument.PutF(b,4,(float)v));
                Field("结束淡出 (秒)",ChartDocument.F(b,8),v=>ChartDocument.PutF(b,8,(float)v));
            }
            if(b.Length>=25+14+doc.Tempos.Count*8)
            {
                int at=b.Length-25;
                Field("轨迹样式值",ChartDocument.F(b,at),v=>ChartDocument.PutF(b,at,(float)v));
                Field("预显距离",ChartDocument.F(b,at+4),v=>ChartDocument.PutF(b,at+4,(float)v));
                ColorField("过去轨迹",b,at+8);
                ColorField("未来轨迹",b,at+12);
            }
            GUILayout.Space(12);
            DrawTimingInspector();
            GUILayout.Space(12);
            UiLayout.SectionHeader("游戏导出",UiStyles.Timing);
            UiDraw.BeginChangeCheck();
            string songId=UiLayout.DelayedTextField("曲目 ID",doc.ExportSongId);
            int difficulty=UiLayout.Popup("难度",Array.IndexOf(ChartExport.Difficulties,doc.ExportDifficulty),
                new[]{"简单","普通","困难","大师"});
            int variant=UiLayout.Popup("版本",doc.ExportVariant==2?1:0,new[]{"1","2"});
            if(UiDraw.EndChangeCheck())Change(()=>{
                if(!string.IsNullOrWhiteSpace(songId))ChartExport.SongId(songId);
                doc.ExportSongId=songId;doc.ExportDifficulty=ChartExport.Difficulties[Mathf.Clamp(difficulty,0,3)];
                doc.ExportVariant=variant+1;
            });
            GUILayout.Label(ChartExport.DefaultName(doc)+".bytes",UiStyles.wordWrappedMiniLabel);
            if(GUILayout.Button("导出独立曲包"))ExportSongPack();
            if(!string.IsNullOrEmpty(doc.SourcePath))GUILayout.Label("来源："+doc.SourcePath,UiStyles.wordWrappedMiniLabel);
        }
        int railInspectorPage;
        bool showRailNodeList;
        void DrawRailInspector()
        {
            GUILayout.Space(8);UiLayout.SectionHeader("轨迹",UiStyles.Rail);
            railInspectorPage=UiMotion.Segmented(railInspectorPage,new[]{"形状","速度","可视","BPM"});
            if(railInspectorPage==3){DrawBpmSettings();return;}
            if(railInspectorPage==1)
            {
                DrawRailSpeedMap();
                if(railSelection>=0&&railSelection<doc.Rail.Count)DrawRailSpeedInspector();
                return;
            }
            if(railInspectorPage==2){DrawRailVisibility();return;}
            double step=UiLayout.DelayedDoubleField("位移步长",railMoveSnap);
            if(!double.IsNaN(step)&&!double.IsInfinity(step))railMoveSnap=(float)Math.Max(.001,Math.Min(10000,step));
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button(new GUIContent("+","在播放头插入轨迹点")))
                    InsertViewportRail(cursor);
                using(new UiDraw.DisabledScope(railSelection<0||railSelection>=doc.Rail.Count))
                {
                    if(GUILayout.Button("便捷"))ShowConveniences();
                    if(GUILayout.Button("删除点"))DeleteViewportRail();
                }
            }
            if(railSelection>=0&&railSelection<doc.Rail.Count)
            {
                var p=doc.Rail[railSelection];
                using(new UiDraw.DisabledScope(doc.RailSpeeds.Count>0))
                    Field("时间 (ms)",p.Time,v=>{p.Time=Snap(v);p.EditorKey=true;doc.Rail.Sort((a,b)=>a.Time.CompareTo(b.Time));railSelection=doc.Rail.IndexOf(p);});
                Field("X",p.Position.x,v=>{p.Position.x=(float)v;p.SpeedSample=false;p.EditorKey=true;});
                Field("Y",p.Position.y,v=>{p.Position.y=(float)v;p.SpeedSample=false;p.EditorKey=true;});
                Field("Z",p.Position.z,v=>{p.Position.z=(float)v;p.SpeedSample=false;p.EditorKey=true;});
                DrawRailShapeInspector();
                if(GUILayout.Button("播放头定位到此点"))Seek(p.Time);
                using(new GUILayout.HorizontalScope())
                {
                    if(GUILayout.Button("前一点"))StepRailNode(-1);
                    if(GUILayout.Button("后一点"))StepRailNode(1);
                }
            }
            GUILayout.Space(8);
            showRailNodeList=UiLayout.Foldout(showRailNodeList,"节点列表");
            if(!showRailNodeList)return;
            railListFollow=UiLayout.Toggle("跟随播放位置",railListFollow);
            if(railListFollow&&playing)
            {
                int nearest=doc.Rail.FindLastIndex(p=>p.Time<=cursor&&RailNodeVisible(p));
                railSelection=Math.Max(0,nearest);railListScroll.y=RailListOffset(railSelection);
            }
            var visiblePoints=Enumerable.Range(0,doc.Rail.Count).Where(i=>RailNodeVisible(doc.Rail[i])).ToArray();
            railListScroll=GUILayout.BeginScrollView(railListScroll,GUILayout.Height(180));
            int firstPoint=Math.Max(0,(int)(railListScroll.y/26)-1),lastPoint=Math.Min(visiblePoints.Length,firstPoint+10);
            GUILayout.Space(firstPoint*26);
            for(int row=firstPoint;row<lastPoint;row++)
            {
                int i=visiblePoints[row];
                var p=doc.Rail[i];
                if(GUILayout.Toggle(i==railSelection,$"{i:0000}   {p.Time/1000:F3} 秒",UiStyles.miniButton,GUILayout.Height(24))&&railSelection!=i)
                {
                    railSelection=i;railRangeAnchor=null;railSegmentSelected=railCurveTool=false;
                    showRailGuides=true;Seek(p.Time);
                }
            }
            GUILayout.Space(Math.Max(0,visiblePoints.Length-lastPoint)*26);GUILayout.EndScrollView();
            GUILayout.Label("共 "+visiblePoints.Length+" 个可见节点",UiStyles.miniLabel);
        }
        void DrawRawSectionInspector()
        {
            GUILayout.Space(12);advanced=UiLayout.Foldout(advanced,"原始数据块",true);
            if(!advanced)return;
            rawSection=UiLayout.Popup("数据块",rawSection,sectionNames);
            GUILayout.Label(doc.Sections[rawSection].Length+" 字节",UiStyles.miniLabel);
            if(GUILayout.Button("导出数据块…"))DesktopDialogs.Defer(()=>{
                string path=DesktopDialogs.SaveFilePanel("导出数据块",ChartsPath,sectionNames[rawSection],"bin");
                if(path!="")ChartDocument.AtomicWrite(path,doc.Sections[rawSection]);
            });
            if(GUILayout.Button("替换数据块…"))DesktopDialogs.Defer(()=>{
                string path=DesktopDialogs.OpenFilePanel("导入数据块",ChartsPath,"bin");if(path=="")return;
                byte[] replacement=File.ReadAllBytes(path);
                if(rawSection==2||rawSection==3||rawSection==0)throw new IOException("时间、轨迹、音符请使用对应属性面板编辑。");
                Change(()=>doc.Sections[rawSection]=replacement);
            });
            rawOffset=Math.Max(0,UiLayout.IntField("字节位置",rawOffset));
            var block=doc.Sections[rawSection];
            if(rawOffset+4<=block.Length)
            {
                RawInt("Int32",block,rawOffset);RawFloat("Float32",block,rawOffset);
                ByteField("Byte",block,rawOffset);
            }
        }
        void RawFloat(string label,byte[] bytes,int p)=>Field(label,ChartDocument.F(bytes,p),v=>ChartDocument.PutF(bytes,p,(float)v));
        void RawInt(string label,byte[] bytes,int p)=>Field(label,ChartDocument.I(bytes,p),v=>ChartDocument.PutI(bytes,p,(int)v),true);
        void ByteField(string label,byte[] bytes,int p)=>Field(label,bytes[p],v=>bytes[p]=(byte)Math.Max(0,Math.Min(255,v)),true);
        void RawVector(string label,byte[] bytes,int p)
        {
            GUILayout.Label(label,UiStyles.miniBoldLabel);
            RawFloat("X",bytes,p);RawFloat("Y",bytes,p+4);RawFloat("Z",bytes,p+8);
        }
        void ColorField(string label,byte[] bytes,int p)
        {
            Color32 color=new Color32(bytes[p],bytes[p+1],bytes[p+2],bytes[p+3]);
            UiDraw.BeginChangeCheck();Color32 value=UiLayout.ColorField(label,color);
            if(UiDraw.EndChangeCheck())Change(()=>{bytes[p]=value.r;bytes[p+1]=value.g;bytes[p+2]=value.b;bytes[p+3]=value.a;});
        }
        static byte[] ParseHex(string hex)
        {
            string clean=new string(hex.Where(c=>!char.IsWhiteSpace(c)&&c!='-').ToArray());
            if(clean.Length%2!=0)throw new InvalidDataException("十六进制必须按完整字节输入。");
            return Enumerable.Range(0,clean.Length/2).Select(i=>Convert.ToByte(clean.Substring(i*2,2),16)).ToArray();
        }
        void ExportSongPack()
        {
            if(!DesktopDialogs.IsActive){DesktopDialogs.Defer(ExportSongPack);return;}
            Run(()=>{
                string folder=DesktopDialogs.SaveFolderPanel("导出独立曲包",ChartsPath,doc.Title);if(folder=="")return;
                ChartDocument.GuardOutput(folder);
                if(File.Exists(Path.Combine(folder,"catalog.json")))throw new IOException("目标已有曲包，请选择新目录。");
                var exported=ChartExport.Write(doc,Path.Combine(folder,ChartExport.DefaultName(doc)+".bytes"),null,ExportOffsetAudio);
                string chartName=Path.GetFileName((string)exported["path"]);
                string audioName=(string)exported["audioPath"]==null?null:Path.GetFileName((string)exported["audioPath"]);
                var root=new Newtonsoft.Json.Linq.JObject { ["songs"]=new Newtonsoft.Json.Linq.JArray(
                    new Newtonsoft.Json.Linq.JObject { ["id"]=(string)exported["songId"],["title"]=doc.Title,["audio"]=audioName,
                        ["charts"]=new Newtonsoft.Json.Linq.JArray(new Newtonsoft.Json.Linq.JObject {["file"]=chartName,
                            ["difficulty"]=(string)exported["difficulty"]=="mas"?"MASTER":((string)exported["difficulty"]).ToUpperInvariant(),
                            ["variant"]=(int)exported["variant"]})})};
                ChartDocument.AtomicWrite(Path.Combine(folder,"catalog.json"),System.Text.Encoding.UTF8.GetBytes(root.ToString()));
                status="已导出独立曲包";DesktopDialogs.RevealInFinder(folder);
            });
        }
        byte[] ExportOffsetAudio()
        {
            if(music.Clip==null||music.Loading)throw new IOException("请等待音乐读取完成后再导出带偏移的音乐。");
            string expected=Path.GetFullPath(doc.AudioPath),loaded=Path.GetFullPath(music.Path);
            if(!string.Equals(expected,loaded,StringComparison.OrdinalIgnoreCase))
                throw new IOException("当前已加载的音乐与谱面关联音乐不同，请重新加载后导出。");
            return BakeOffset(music.Clip,doc.AudioOffset);
        }
        static byte[] BakeOffset(FmodAudioClip clip,double offset)
        {
            int shift=(int)Math.Round(offset*clip.frequency/1000);
            int frames=Math.Max(1,clip.samples+shift);
            var samples=new float[clip.samples*clip.channels];clip.GetData(samples,0);
            using(var stream=new MemoryStream())
            using(var writer=new BinaryWriter(stream))
            {
                int size=checked(frames*clip.channels*2);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));writer.Write(36+size);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));writer.Write(16);writer.Write((short)1);
                writer.Write((short)clip.channels);writer.Write(clip.frequency);writer.Write(clip.frequency*clip.channels*2);
                writer.Write((short)(clip.channels*2));writer.Write((short)16);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("data"));writer.Write(size);
                for(int frame=0;frame<frames;frame++)
                    for(int channel=0;channel<clip.channels;channel++)
                    {
                        int source=frame-shift;
                        float v=source>=0&&source<clip.samples?samples[source*clip.channels+channel]:0;
                        writer.Write((short)Mathf.RoundToInt(Mathf.Clamp(v,-1,1)*32767));
                    }
                return stream.ToArray();
            }
        }
    }
}
