using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    [Serializable]
    public sealed class NewChartSetup
    {
        public string Title="未命名谱面",Music="";
        public double Bpm=120,Offset,LengthSeconds=120,AppearBeats=4,RailSpeed=2,NoteSpeed=6;
        public Color32[] NoteColors=NotePalette.Create();
        public bool MovingNotes;
        void Validate()
        {
            if(!string.IsNullOrEmpty(Music))ImportFileTypes.Require(Music,ImportFileTypes.Audio,"音乐文件");
            bool Valid(double value)=>!double.IsNaN(value)&&!double.IsInfinity(value);
            if(!Valid(Bpm)||Bpm<1||Bpm>10000||Bpm!=Math.Round(Bpm)||!Valid(Offset)||Math.Abs(Offset)>600000||
                !Valid(LengthSeconds)||LengthSeconds<1||LengthSeconds>86400||!Valid(AppearBeats)||AppearBeats<=0||AppearBeats>256||
                !Valid(RailSpeed)||RailSpeed<=0||RailSpeed>10000||!Valid(NoteSpeed)||NoteSpeed<=0||NoteSpeed>10000)
                throw new InvalidDataException("请检查 BPM、时长、偏移、提前拍数与速度。");
        }
        public ChartDocument Create()
        {
            Validate();
            var document=ChartDocument.New();document.Title=string.IsNullOrWhiteSpace(Title)?"未命名谱面":Title.Trim();
            document.AudioPath=Music??"";document.SilentEditing=string.IsNullOrEmpty(Music);
            document.Tempos[0].Bpm=Bpm;document.AudioOffset=Offset;document.Length=LengthSeconds*1000;
            document.DefaultNoteAppear=AppearBeats;document.RailSpeeds[0].Speed=RailSpeed;
            document.Rail[1].Time=document.Length;document.Rail[1].Position=new Vector3(0,0,(float)(LengthSeconds*RailSpeed));
            document.DefaultNoteColors=(Color32[])(NoteColors!=null&&NoteColors.Length==16?NoteColors:NotePalette.Create()).Clone();
            var note=new Note{Type=1,Duration=1,Appear=AppearBeats};note.Raw=document.Record(note);
            NotePalette.Apply(note,document.DefaultNoteColors[1]);
            note.Raw[37]=MovingNotes?(byte)1:(byte)0;
            ChartDocument.PutF(note.Raw,25,(float)(NoteSpeed*AppearBeats*60/Bpm));
            document.BrushTemplate=note;return document;
        }
        public static NewChartSetup Read(ChartDocument document)
        {
            double bpm=document.Tempos[0].Bpm,appear=document.DefaultNoteAppear;
            byte[] raw=document.BrushTemplate==null?null:document.Record(document.BrushTemplate);
            return new NewChartSetup{Title=document.Title,Music=document.AudioPath,Bpm=bpm,Offset=document.AudioOffset,
                LengthSeconds=document.Length/1000,AppearBeats=appear,
                RailSpeed=document.RailSpeeds.Count>0?document.RailSpeeds[0].Speed:
                    document.Rail.Count>1?Math.Max(.001,ChartEditing.RailSpeed(document.Rail,0,1)):2,
                MovingNotes=raw!=null&&raw[37]!=0,
                NoteSpeed=raw==null?6:Math.Max(.001,Math.Abs(ChartDocument.F(raw,25))*bpm/60/Math.Max(.001,appear)),
                NoteColors=(Color32[])(document.DefaultNoteColors??NotePalette.Create()).Clone()};
        }
        public void Apply(ChartDocument document)
        {
            Validate();
            if(LengthSeconds*1000<document.Length&&(document.Notes.Any(n=>document.NoteEnd(n)>LengthSeconds*1000)||
                document.Tempos.Any(t=>t.Time>LengthSeconds*1000)||document.Rail.Any(p=>p.Time>LengthSeconds*1000)))
                throw new InvalidDataException("时长不能短于已有音符、轨迹或 BPM 事件");
            var previous=Read(document);
            document.Title=string.IsNullOrWhiteSpace(Title)?"未命名谱面":Title.Trim();
            if(document.AudioPath!=Music){document.AudioPath=Music??"";document.SilentEditing=string.IsNullOrEmpty(Music);}
            document.Tempos[0].Bpm=Bpm;document.AudioOffset=Offset;document.Length=LengthSeconds*1000;
            document.DefaultNoteAppear=AppearBeats;
            if(!previous.NoteColors.SequenceEqual(NoteColors))document.BrushUsesCustomColor=false;
            document.DefaultNoteColors=(Color32[])NoteColors.Clone();
            if(previous.MovingNotes!=MovingNotes||previous.NoteSpeed!=NoteSpeed||previous.AppearBeats!=AppearBeats||previous.Bpm!=Bpm)
            {
                var brush=document.BrushTemplate?.Clone()??new Note{Type=1,Duration=1};
                brush.Raw=(byte[])document.Record(brush).Clone();brush.Appear=AppearBeats;
                brush.Raw[37]=MovingNotes&&NotePlacement.SupportsMovement(brush.Type)?(byte)1:(byte)0;
                ChartDocument.PutF(brush.Raw,25,(float)(NoteSpeed*AppearBeats*60/Bpm));document.BrushTemplate=brush;
            }
            if(previous.RailSpeed!=RailSpeed)
            {
                if(document.RailSpeeds.Count==0)document.RailSpeeds.Add(new RailSpeedPoint{Time=0,Speed=RailSpeed});
                else document.RailSpeeds[0].Speed=RailSpeed;
                ChartEditing.BakeRailSpeeds(document);
            }
        }
    }
    internal static class BeatMetronome
    {
        internal static (double[] times,bool[] accents) Pattern(ChartDocument document)
        {
            var times=new List<double>();var accents=new List<bool>();
            double end=document.Beat(document.Length);
            if(end>250000)throw new InvalidDataException("谱面过长，无法生成节拍试听。");
            for(int beat=0;beat<=Math.Floor(end);beat++)
            {times.Add(document.Time(beat)-document.AudioOffset);accents.Add(beat%4==0);}
            return (times.ToArray(),accents.ToArray());
        }
    }
    public sealed partial class GCEditorScene
    {
        NewChartSetup newChartSetup;
        bool chartInformation;
        ChartDocument chartInformationOwner;
        Rect newChartRect;
        Vector2 newChartScroll;
        string newChartError="";
        void BeginNewChart()
        {
            chartInformation=false;chartInformationOwner=null;
            Stop();newChartError="";newChartRect=default;
            try{newChartSetup=JsonUtility.FromJson<NewChartSetup>(AppSettings.GetString("GCEditor.NewChartSetup",""));}
            catch(ArgumentException){newChartSetup=null;}
            if(newChartSetup==null)newChartSetup=new NewChartSetup();
            if(newChartSetup.NoteColors==null||newChartSetup.NoteColors.Length!=16)newChartSetup.NoteColors=NotePalette.Create();
            newChartSetup.Title="未命名谱面";newChartSetup.Music="";
        }
        void BeginChartInformation()
        {
            Stop();chartInformation=true;chartInformationOwner=doc;
            newChartError="";newChartRect=default;newChartScroll=Vector2.zero;
            newChartSetup=NewChartSetup.Read(doc);
        }
        void CreateConfiguredChart()
        {
            if(!DesktopDialogs.IsActive){DesktopDialogs.Defer(CreateConfiguredChart);return;}
            try
            {
                if(newChartSetup==null)return;
                if(!string.IsNullOrEmpty(newChartSetup.Music)&&!File.Exists(newChartSetup.Music)&&
                    (!chartInformation||newChartSetup.Music!=doc.AudioPath))throw new FileNotFoundException("请选择存在的音乐文件。");
                if(chartInformation)
                {
                    if(doc!=chartInformationOwner)throw new InvalidDataException("当前谱面已更换，请重新打开谱面信息");
                    bool reload=doc.AudioPath!=newChartSetup.Music;
                    Change(()=>newChartSetup.Apply(doc));newChartSetup=null;
                    if(reload)LoadAudio();else PrepareMetronome();
                    status="已更新谱面信息";return;
                }
                var created=newChartSetup.Create();if(!ConfirmReplace())return;
                AppSettings.SetString("GCEditor.NewChartSetup",JsonUtility.ToJson(newChartSetup));
                RememberDocument();Stop();doc=created;ResetView();newChartSetup=null;SetDirty(true);LoadAudio();status="已新建 "+doc.Title;
            }
            catch(Exception error) when(error is IOException||error is ArgumentException){newChartError=error.Message;}
        }
        void DrawNewChartSettings()
        {
            if(newChartSetup==null)return;
            if(Event.current.type==EventType.KeyDown&&Event.current.keyCode==KeyCode.Escape)
            {newChartSetup=null;GUI.FocusControl(null);Event.current.Use();return;}
            UiDraw.DrawRect(position,new Color(0,0,0,.7f));
            float width=Math.Min(620,position.width-24),height=Math.Min(590,position.height-40);
            if(newChartRect.width<=0)newChartRect=new Rect((position.width-width)/2,(position.height-height)/2,width,height);
            newChartRect.width=width;newChartRect.height=height;
            newChartRect=FloatingPanel.Constrain(newChartRect,position.width,position.height);
            newChartRect=GUI.Window(872043,newChartRect,id=>{
                newChartScroll=GUILayout.BeginScrollView(newChartScroll);
                newChartSetup.Title=UiLayout.DelayedTextField("曲名",newChartSetup.Title);
                using(new GUILayout.HorizontalScope())
                {
                    GUILayout.Label(string.IsNullOrEmpty(newChartSetup.Music)?"音乐：未选择（可无音乐编辑）":Path.GetFileName(newChartSetup.Music),UiStyles.wordWrappedMiniLabel);
                    if(GUILayout.Button("选择音乐",GUILayout.Width(86)))DesktopDialogs.Defer(()=>{
                        string path=DesktopDialogs.OpenFilePanelWithFilters("选择音乐",ChartsPath,new[]{"音乐",ImportFileTypes.Audio});
                        if(!string.IsNullOrEmpty(path)&&newChartSetup!=null)newChartSetup.Music=path;
                    });
                }
                GUILayout.Space(8);
                newChartSetup.Bpm=UiLayout.DelayedDoubleField("初始 BPM",newChartSetup.Bpm);
                newChartSetup.Offset=UiLayout.DelayedDoubleField("音乐偏移 (ms)",newChartSetup.Offset);
                GUILayout.Label("偏移正值使音乐更晚开始；设备补偿在顶部“延迟/偏移”中调整。",UiStyles.wordWrappedMiniLabel);
                newChartSetup.LengthSeconds=UiLayout.DelayedDoubleField("时长 (秒)",newChartSetup.LengthSeconds);
                GUILayout.Space(10);GUILayout.Label("新音符默认值",UiStyles.boldLabel);
                for(int i=0;i<NotePalette.Types.Length;i++)
                {
                    int type=NotePalette.Types[i];
                    newChartSetup.NoteColors[type]=UiLayout.ColorField(NotePalette.Names[i],newChartSetup.NoteColors[type]);
                }
                newChartSetup.AppearBeats=UiLayout.DelayedDoubleField("提前出现 (拍)",newChartSetup.AppearBeats);
                GUILayout.Label("默认 4 拍：音符在判定前 4 拍出现，只影响以后新增的音符。",UiStyles.wordWrappedMiniLabel);
                newChartSetup.MovingNotes=UiLayout.Toggle("音符偏移接近",newChartSetup.MovingNotes);
                using(new UiDraw.DisabledScope(!newChartSetup.MovingNotes))
                    newChartSetup.NoteSpeed=UiLayout.DelayedDoubleField("接近速度",newChartSetup.NoteSpeed);
                GUILayout.Label("接近速度按初始 BPM 换算为移动距离（单位/秒）。",UiStyles.wordWrappedMiniLabel);
                newChartSetup.RailSpeed=UiLayout.DelayedDoubleField("初始轨迹速度",newChartSetup.RailSpeed);
                GUILayout.Label("轨迹速度单位为单位/秒，之后可添加变速点。",UiStyles.wordWrappedMiniLabel);
                if(!string.IsNullOrEmpty(newChartError))UiLayout.HelpBox(newChartError,MessageType.Error);
                GUILayout.EndScrollView();
                using(new GUILayout.HorizontalScope())
                {
                    if(!chartInformation&&GUILayout.Button("打开已有谱面")){newChartSetup=null;BeginOpen();return;}
                    if(GUILayout.Button("取消")){newChartSetup=null;GUI.FocusControl(null);return;}
                    if(GUILayout.Button(chartInformation?"应用修改":"创建谱面"))CreateConfiguredChart();
                }
                GUI.DragWindow(new Rect(0,0,width,24));
            },chartInformation?"谱面信息":"新建谱面 · 基础设置",GUI.skin.window);
        }
        void PrepareMetronome()
        {
            if(!music.MetronomeEnabled){music.SetMetronome(Array.Empty<double>(),Array.Empty<bool>());return;}
            var pattern=BeatMetronome.Pattern(doc);music.SetMetronome(pattern.times,pattern.accents);
        }
        void MetronomeControls()
        {
            bool enabled=UiLayout.Toggle("节拍音",music.MetronomeEnabled);
            if(enabled!=music.MetronomeEnabled){music.MetronomeEnabled=enabled;PrepareMetronome();}
            GUILayout.Label("节拍音量");music.MetronomeVolume=GUILayout.HorizontalSlider(music.MetronomeVolume,0,1);
            double phase=doc.Beat(cursor);int beat=(int)Math.Floor(phase);
            bool flash=playing&&phase-Math.Floor(phase)<.18;
            Color before=GUI.color;GUI.color=flash?(beat%4==0?new Color(1,.75f,.2f):new Color(.2f,.9f,.65f)):Color.gray;
            GUILayout.Label(flash?"●  第 "+(beat%4+1)+" 拍":"○  节拍指示",UiStyles.boldLabel);GUI.color=before;
            if(GUILayout.Button("节拍试听")){music.MetronomeEnabled=true;PrepareMetronome();if(!playing)TogglePlay();}
        }
    }
}
