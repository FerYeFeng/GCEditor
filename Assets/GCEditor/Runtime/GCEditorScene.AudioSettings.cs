using System;
using System.Linq;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    public sealed partial class GCEditorScene
    {
        bool audioSettingsOpen;
        Rect audioSettingsRect;
        int audioSettingsTab;
        Vector2 bpmScroll;
        void ChangeTempo(Action action)
        {
            Change(()=>{
                var previous=doc.Tempos.Select(t=>t.Clone()).ToArray();
                action();
                if(doc.RailFollowsBpm)ChartEditing.RetimeRailForTempo(doc,previous);
            });
        }
        void DrawBpmSettings()
        {
            GUILayout.Label("初始 BPM 与变速点",UiStyles.boldLabel);
            bool follows=GUILayout.Toggle(doc.RailFollowsBpm,new GUIContent("轨迹跟随 BPM","保持轨迹节点拍位并重算节点时间；音符毫秒时间不变，速度切回原生节点。"));
            if(follows!=doc.RailFollowsBpm)Change(()=>doc.RailFollowsBpm=follows);
            Tempo remove=null;
            foreach(var tempo in doc.Tempos.ToArray())
            {
                bool initial=ReferenceEquals(tempo,doc.Tempos[0]);
                using(new GUILayout.VerticalScope())
                {
                    GUILayout.Label(initial?"初始 BPM":"变速点",UiStyles.miniLabel);
                    using(new UiDraw.DisabledScope(initial))
                    {
                        UiDraw.BeginChangeCheck();
                        double value=UiLayout.DelayedDoubleField("时间 (ms)",tempo.Time);
                        if(UiDraw.EndChangeCheck())ChangeTempo(()=>{
                            double time=Math.Max(1,Math.Round(value));
                            if(doc.Tempos.Any(t=>t!=tempo&&t.Time==time)){status="该时间已有 BPM 变速点";return;}
                            tempo.Time=time;doc.Tempos.Sort((a,b)=>a.Time.CompareTo(b.Time));
                        });
                    }
                    using(new GUILayout.HorizontalScope())
                    {
                        UiDraw.BeginChangeCheck();
                        double value=UiLayout.DelayedDoubleField("BPM",tempo.Bpm);
                        if(UiDraw.EndChangeCheck())ChangeTempo(()=>{
                            tempo.Bpm=Math.Max(1,Math.Min(10000,Math.Round(value)));
                            doc.Length=Math.Max(doc.Length,doc.Notes.Select(n=>doc.NoteEnd(n)+1000).DefaultIfEmpty(1000).Max());
                        });
                        using(new UiDraw.DisabledScope(initial))
                            if(GUILayout.Button("删除",GUILayout.Width(44)))remove=tempo;
                    }
                }
            }
            if(remove!=null)ChangeTempo(()=>doc.Tempos.Remove(remove));
            if(GUILayout.Button("在播放头添加变速点"))
            {
                double at=Math.Round(cursor);
                if(doc.Tempos.Any(t=>t.Time==at))status="播放头位置已有 BPM";
                else ChangeTempo(()=>{
                    var current=doc.Tempos.LastOrDefault(t=>t.Time<=at)??doc.Tempos[0];
                    doc.Tempos.Add(new Tempo{Time=at,Bpm=current.Bpm});doc.Tempos.Sort((a,b)=>a.Time.CompareTo(b.Time));
                });
            }
        }
        void DrawAudioSettings()
        {
            if(!audioSettingsOpen)return;
            if(Event.current.type==EventType.KeyDown&&Event.current.keyCode==KeyCode.Escape)
            {audioSettingsOpen=false;GUI.FocusControl(null);Event.current.Use();return;}
            UiDraw.DrawRect(position,new Color(0,0,0,.65f));
            float width=Math.Min(560,position.width-24),height=Math.Min(540,position.height-36);
            if(audioSettingsRect.width<=0)audioSettingsRect=new Rect((position.width-width)/2,(position.height-height)/2,width,height);
            audioSettingsRect.width=width;audioSettingsRect.height=height;
            audioSettingsRect=FloatingPanel.Constrain(audioSettingsRect,position.width,position.height);
            audioSettingsRect=GUI.Window(872042,audioSettingsRect,id=>{
                GUILayout.Space(10);
                audioSettingsTab=GUILayout.Toolbar(audioSettingsTab,new[]{"延迟 / 偏移","BPM / 变速"});
                if(audioSettingsTab==1)
                {
                    bpmScroll=GUILayout.BeginScrollView(bpmScroll);
                    DrawBpmSettings();GUILayout.EndScrollView();
                }
                else
                {
                GUILayout.Label("音乐对齐",UiStyles.boldLabel);
                Field("谱面偏移 (ms)",doc.AudioOffset,value=>doc.AudioOffset=Math.Max(-600000,Math.Min(600000,value)));
                GUILayout.Label("正值：音乐更晚开始。随当前工程保存。",UiStyles.wordWrappedMiniLabel);
                Field("小节起点 (ms)",doc.BeatGridOffset,value=>doc.BeatGridOffset=Math.Max(-600000,Math.Min(600000,value)));
                using(new GUILayout.HorizontalScope())
                {
                    foreach(int step in new[]{-10,-1,1,10})
                        if(GUILayout.Button((step>0?"+":"")+step+" ms"))Change(()=>doc.AudioOffset+=step);
                    if(GUILayout.Button("归零"))Change(()=>doc.AudioOffset=0);
                }
                GUILayout.Space(12);GUILayout.Label("设备延迟补偿",UiStyles.boldLabel);
                double next=UiLayout.DelayedDoubleField("补偿 (ms)",music.CompensationMs);
                if(!double.IsNaN(next)&&!double.IsInfinity(next)&&next!=music.CompensationMs)
                {
                    music.CompensationMs=Math.Max(-500,Math.Min(500,next));
                    AppSettings.SetString("GCEditor.AudioCompensation",music.CompensationMs.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
                GUILayout.Label("听到声音比画面晚时增大。仅影响本机预览，不改谱面与导出。",UiStyles.wordWrappedMiniLabel);
                if(GUILayout.Button("重置设备补偿"))
                {music.CompensationMs=0;AppSettings.SetString("GCEditor.AudioCompensation","0");}
                GUILayout.Space(12);
                MetronomeControls();
                GUILayout.Label("FMOD · 混音缓冲估计 "+music.MixerLatencyMs.ToString("F1")+" ms",UiStyles.miniLabel);
                GUILayout.Label("缓冲估计不含声卡、系统与蓝牙设备延迟。",UiStyles.wordWrappedMiniLabel);
                if(!string.IsNullOrEmpty(music.Error))UiLayout.HelpBox(music.Error,MessageType.Warning);
                }
                GUILayout.FlexibleSpace();
                using(new GUILayout.HorizontalScope())
                {
                    if(GUILayout.Button("试听打击音"))music.PreviewHit();
                    if(GUILayout.Button(playing?"暂停":"播放"))TogglePlay();
                    if(GUILayout.Button("关闭")){audioSettingsOpen=false;GUI.FocusControl(null);}
                }
                GUI.DragWindow(new Rect(0,0,width,24));
            },"音乐与节奏",GUI.skin.window);
        }
    }
}
