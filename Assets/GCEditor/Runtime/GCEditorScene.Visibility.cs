using System;
using System.Collections.Generic;
using System.Linq;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    internal static class ViewportFocus
    {
        internal static void Window(ChartDocument doc,double cursor,double before,double after,out double from,out double to)
        {
            double beat=doc.Beat(Math.Max(0,Math.Min(doc.Length,cursor)));
            from=Math.Max(0,doc.Time(Math.Max(0,beat-Math.Max(0,before))));
            to=Math.Min(doc.Length,doc.Time(beat+Math.Max(0,after)));
        }
        internal static bool Overlaps(double start,double end,double from,double to)=>start<=to&&end>=from;
        internal static void DisplayWindow(ChartDocument doc,double time,int mode,double before,double after,out double from,out double to)
        {
            if(mode==0){from=0;to=doc.Length;return;}
            if(mode==1){before=after=Math.Max(0,ChartEditing.RailVisibilityAt(doc,time));before=Math.Max(1,before);}
            else if(mode==2){before=2;after=8;}
            Window(doc,time,before,after,out from,out to);
        }
        internal static Color Dim(Color color,float brightness)
            =>new Color(color.r*brightness,color.g*brightness,color.b*brightness,color.a);
    }
    public sealed partial class GCEditorScene
    {
        bool editorFocus=true,focusDimBackground=true,focusCompactArrows=true,showFocusSettings;
        double focusBefore=1,focusAfter=4;
        int displayRangeMode;
        static readonly string[] displayRangeNames={"全部显示","游戏默认","前8拍后2拍","自定义"};
        double displayBefore=2,displayAfter=2;
        double ViewportTime=>AnimationPreviewActive?AnimationTime:cursor;
        bool showDisplayRangeSettings;
        void DisplayWindow(out double from,out double to)
        {
            if(displayRangeMode==1&&chartScene!=null)
            {
                chartScene.NativeRailWindow(ViewportTime/1000,out int first,out int last);
                from=Math.Max(0,first);to=Math.Max(from,Math.Min(doc.Length,last));return;
            }
            ViewportFocus.DisplayWindow(doc,ViewportTime,displayRangeMode,displayBefore,displayAfter,out from,out to);
        }
        void DisplayRangeMenu()
        {
            var menu=new UiMenu();
            var labels=displayRangeNames;
            for(int i=0;i<labels.Length;i++)
            {
                int mode=i;
                menu.AddItem(new GUIContent(labels[i]),displayRangeMode==i,()=>{
                    displayRangeMode=mode;SaveDisplayRangeSettings();
                    if(mode==3){showDisplayRangeSettings=true;showInspector=true;focusPreview=false;}
                });
            }
            menu.ShowAsContext();
        }
        void DrawDisplayRangeSettings()
        {
            if(!showDisplayRangeSettings)return;
            showDisplayRangeSettings=UiLayout.Foldout(showDisplayRangeSettings,"角色前后显示范围");
            if(!showDisplayRangeSettings)return;
            int mode=UiLayout.Popup("显示",displayRangeMode,displayRangeNames);
            if(mode!=displayRangeMode){displayRangeMode=mode;SaveDisplayRangeSettings();}
            if(displayRangeMode!=3)return;
            double before=UiLayout.DelayedDoubleField("角色后方（拍）",displayBefore);
            double after=UiLayout.DelayedDoubleField("角色前方（拍）",displayAfter);
            if(!double.IsNaN(before)&&!double.IsInfinity(before)&&!double.IsNaN(after)&&!double.IsInfinity(after))
            {
                before=Math.Max(0,Math.Min(1024,before));after=Math.Max(0,Math.Min(1024,after));
                if(before!=displayBefore||after!=displayAfter)
                {displayBefore=before;displayAfter=after;displayRangeMode=3;SaveDisplayRangeSettings();}
            }
        }
        void SaveDisplayRangeSettings()
        {
            var culture=System.Globalization.CultureInfo.InvariantCulture;
            AppSettings.SetString("GCEditor.DisplayRangeMode",displayRangeMode.ToString(culture));
            AppSettings.SetString("GCEditor.DisplayBefore",displayBefore.ToString(culture));
            AppSettings.SetString("GCEditor.DisplayAfter",displayAfter.ToString(culture));
            chartScene?.InvalidatePreview();
        }
        ChartDocument isolatedDocument;
        readonly HashSet<string> isolatedNotes=new HashSet<string>();
        RailPoint isolatedRailFirst,isolatedRailLast;
        bool Isolating=>isolatedDocument==doc&&(isolatedNotes.Count>0||isolatedRailFirst!=null);
        bool EditFocusActive=>(editorFocus||Isolating)&&(ViewportMode==0||editRail);
        void LoadFocusSettings()
        {
            double RangeValue(string key)
            {
                return double.TryParse(AppSettings.GetString(key,"2"),System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,out double result)&&!double.IsNaN(result)&&!double.IsInfinity(result)
                    ?Math.Max(0,Math.Min(1024,result)):2;
            }
            displayBefore=RangeValue("GCEditor.DisplayBefore");displayAfter=RangeValue("GCEditor.DisplayAfter");
            if(int.TryParse(AppSettings.GetString("GCEditor.DisplayRangeMode",""),out int mode))
                displayRangeMode=Math.Max(0,Math.Min(3,mode));
            else if(int.TryParse(AppSettings.GetString("GCEditor.DisplayMode","0"),out int legacy))
            {
                displayRangeMode=legacy==0?0:3;
                if(legacy==1||legacy==2)displayBefore=displayAfter=legacy;
            }
            editorFocus=AppSettings.GetBool("GCEditor.EditFocus",true);
            focusDimBackground=AppSettings.GetBool("GCEditor.FocusDim",true);
            focusCompactArrows=AppSettings.GetBool("GCEditor.FocusArrows",true);
            if(double.TryParse(AppSettings.GetString("GCEditor.FocusBefore","1"),
                System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double before)&&
                !double.IsNaN(before)&&!double.IsInfinity(before))focusBefore=Math.Max(0,Math.Min(64,before));
            if(double.TryParse(AppSettings.GetString("GCEditor.FocusAfter","4"),
                System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double after)&&
                !double.IsNaN(after)&&!double.IsInfinity(after))focusAfter=Math.Max(.25,Math.Min(64,after));
        }
        void SaveFocusSettings()
        {
            AppSettings.SetBool("GCEditor.EditFocus",editorFocus);
            AppSettings.SetBool("GCEditor.FocusDim",focusDimBackground);
            AppSettings.SetBool("GCEditor.FocusArrows",focusCompactArrows);
            AppSettings.SetString("GCEditor.FocusBefore",focusBefore.ToString(System.Globalization.CultureInfo.InvariantCulture));
            AppSettings.SetString("GCEditor.FocusAfter",focusAfter.ToString(System.Globalization.CultureInfo.InvariantCulture));
            chartScene?.InvalidatePreview();
        }
        void SetEditorFocus(bool enabled)
        {editorFocus=enabled;SaveFocusSettings();}
        void ClearFocusIsolation()
        {isolatedDocument=null;isolatedNotes.Clear();isolatedRailFirst=isolatedRailLast=null;chartScene?.InvalidatePreview();}
        void ToggleFocusIsolation()
        {
            if(Isolating){ClearFocusIsolation();status="已退出局部隔离";return;}
            ClearFocusIsolation();
            if(editRail&&railSelection>=0&&railSelection<doc.Rail.Count)
            {
                SpeedSelection(out int first,out int last);
                if(first<0||last<0||last>=doc.Rail.Count)return;
                isolatedRailFirst=doc.Rail[first];isolatedRailLast=doc.Rail[last];
            }
            else if(ViewportMode==0&&selected.Count>0)isolatedNotes.UnionWith(selected);
            else {status="先选择音符或轨迹区段，再开启隔离";return;}
            isolatedDocument=doc;SetEditorFocus(true);status="已隔离选段；Alt+L 再次恢复";
        }
        void FocusWindow(out double from,out double to)
        {
            ViewportFocus.Window(doc,cursor,focusBefore,focusAfter,out from,out to);
            if(Isolating&&editRail&&isolatedRailFirst!=null)
            {from=Math.Min(isolatedRailFirst.Time,isolatedRailLast.Time);to=Math.Max(isolatedRailFirst.Time,isolatedRailLast.Time);}
            else if(Isolating&&ViewportMode==0&&isolatedNotes.Count>0)
            {
                var notes=doc.Notes.Where(n=>isolatedNotes.Contains(n.Id)).ToArray();
                if(notes.Length>0){from=notes.Min(n=>n.Time);to=notes.Max(n=>doc.NoteEnd(n));}
            }
            var active=placedNote??(viewportNoteDrag?doc.Notes.FirstOrDefault(n=>n.Id==viewportNoteId):null);
            if(active!=null)
            {
                from=Math.Min(from,active.Time);
                to=Math.Max(to,Math.Min(doc.Length,doc.Time(doc.Beat(doc.NoteEnd(active))+Math.Max(1,focusAfter))));
            }
            to=Math.Max(from+1,to);
        }
        void FocusSettings()
        {showFocusSettings=true;showInspector=true;tab=editRail?2:0;}
        void DrawFocusControls(float width)
        {
            if(width>=720)
            {
                int next=UiMotion.Segmented(editorFocus?0:1,new[]{
                    new GUIContent("编辑聚焦","淡化背景并精简箭头，保留全部音符和轨迹节点 (Alt+P)"),
                    new GUIContent("完整预览","显示完整样式的音符与背景 (Alt+P)")},GUILayout.Width(120));
                if((next==0)!=editorFocus)SetEditorFocus(next==0);
                if(GUILayout.Toggle(Isolating,new GUIContent("隔离","只看选中的音符或轨迹段 (Alt+L)"),
                    UiStyles.toolbarButton,GUILayout.Width(42))!=Isolating)ToggleFocusIsolation();
            }
            else if(GUILayout.Button(new GUIContent(editorFocus?"聚焦":"完整","切换编辑聚焦 (Alt+P)"),
                UiStyles.toolbarButton,GUILayout.Width(44)))SetEditorFocus(!editorFocus);
            if(width>=850&&GUILayout.Button(new GUIContent("设置","编辑聚焦设置"),UiStyles.toolbarButton,GUILayout.Width(42)))FocusSettings();
        }
        void DrawFocusSettings()
        {
            showFocusSettings=UiLayout.Foldout(showFocusSettings,"编辑聚焦");
            if(!showFocusSettings)return;
            UiDraw.BeginChangeCheck();
            editorFocus=UiLayout.Toggle("启用聚焦",editorFocus);
            double before=UiLayout.DelayedDoubleField("之前（拍）",focusBefore),after=UiLayout.DelayedDoubleField("之后（拍）",focusAfter);
            if(!double.IsNaN(before)&&!double.IsInfinity(before))focusBefore=Math.Max(0,Math.Min(64,before));
            if(!double.IsNaN(after)&&!double.IsInfinity(after))focusAfter=Math.Max(.25,Math.Min(64,after));
            focusDimBackground=UiLayout.Toggle("淡化背景",focusDimBackground);
            focusCompactArrows=UiLayout.Toggle("精简方向箭头",focusCompactArrows);
            if(UiDraw.EndChangeCheck())SaveFocusSettings();
            if(GUILayout.Button(Isolating?"退出局部隔离":"隔离选段",UiStyles.toolbarButton))ToggleFocusIsolation();
        }
        void DrawFocusRange(Rect area)
        {
            if(!EditFocusActive||Event.current.type!=EventType.Repaint)return;
            FocusWindow(out double from,out double to);
            float left=Mathf.Clamp(X(from),area.x,area.xMax),right=Mathf.Clamp(X(to),area.x,area.xMax);
            if(right<=left)return;
            UiDraw.DrawRect(new Rect(left,area.y,right-left,area.height),new Color(.3f,.78f,.95f,.10f));
            UiDraw.DrawRect(new Rect(left,area.y,right-left,2),UiStyles.Rail);
        }
        bool visibleRail=true,visibleStage=true,visibleSky=true,visibleBackground=true,
            visibleNotes=true,visibleParticles=true,visibleAvatar=true,visibleGizmos=true;
        float avatarScale=2;
        bool visibleHitEffects;
        readonly HashSet<int> hiddenStage=new HashSet<int>(),isolatedStage=new HashSet<int>();
        void EditMenu()
        {
            var menu=new UiMenu();
            if(undo.Count>0)menu.AddItem(new GUIContent("撤销  Ctrl+Z"),false,UndoEdit);
            else menu.AddDisabledItem(new GUIContent("撤销  Ctrl+Z"));
            if(redo.Count>0)menu.AddItem(new GUIContent("重做  Ctrl+Y / Ctrl+Shift+Z"),false,RedoEdit);
            else menu.AddDisabledItem(new GUIContent("重做  Ctrl+Y / Ctrl+Shift+Z"));
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("复制  Ctrl+C"),false,CopyCurrentSelection);
            menu.AddItem(new GUIContent("剪切  Ctrl+X"),false,()=>{CopyCurrentSelection();DeleteCurrentSelection();});
            menu.AddItem(new GUIContent("粘贴  Ctrl+V"),false,PasteCurrentSelection);
            menu.AddItem(new GUIContent("创建副本  Ctrl+D"),false,()=>{
                if(musicNoteFocus){RepeatNotes(1);return;}
                if(eventFocus){DuplicateEvent();return;}
                if(editModels)DuplicateStageSelection();else RepeatNotes(1);
            });
            menu.AddItem(new GUIContent("删除  Delete"),false,DeleteCurrentSelection);
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("全选  Ctrl+A"),false,()=>{
                if(editModels&&!musicNoteFocus)
                {
                    var scene=ReadStageForUI();stageSelected.Clear();
                    for(int i=0;i<scene.Props.Count;i++)stageSelected.Add(i);
                    stageSelection=scene.Props.Count>0?0:-1;
                }
                else {selected.Clear();foreach(var n in doc.Notes)selected.Add(n.Id);}
            });
            menu.AddItem(new GUIContent("取消选择  Ctrl+Shift+A"),false,()=>{
                selected.Clear();stageSelected.Clear();stageSelection=-1;selectedEvent=null;
            });
            menu.AddItem(new GUIContent("聚焦选中  F"),false,FrameCurrentSelection);
            menu.ShowAsContext();
        }
        void CopyCurrentSelection()
        {
            if(musicNoteFocus){Copy();return;}
            if(eventFocus){CopyEvents();return;}
            if(editModels)CopyStageSelection();else Copy();
        }
        void DeleteCurrentSelection()
        {if(eventFocus&&!musicNoteFocus)DeleteEvent();else Delete();}
        void PasteCurrentSelection()
        {
            if(musicNoteFocus){Paste();return;}
            if(eventFocus){PasteEventClipboard();return;}
            if(editModels)PasteStageSelection();else Paste();
        }
        void VisibilityMenu()
        {
            var menu=new UiMenu();
            menu.AddItem(new GUIContent("编辑聚焦  Alt+P"),editorFocus,()=>SetEditorFocus(!editorFocus));
            menu.AddItem(new GUIContent("隔离选段  Alt+L"),Isolating,ToggleFocusIsolation);
            menu.AddItem(new GUIContent("编辑聚焦设置"),false,FocusSettings);
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("轨迹"),visibleRail,()=>visibleRail=!visibleRail);
            menu.AddItem(new GUIContent("背景物体"),visibleStage,()=>visibleStage=!visibleStage);
            menu.AddItem(new GUIContent("背景底色"),visibleBackground,()=>visibleBackground=!visibleBackground);
            menu.AddItem(new GUIContent("天空盒与频谱"),visibleSky,()=>visibleSky=!visibleSky);
            menu.AddItem(new GUIContent("音符"),visibleNotes,()=>visibleNotes=!visibleNotes);
            menu.AddItem(new GUIContent("角色"),visibleAvatar,()=>visibleAvatar=!visibleAvatar);
            menu.AddItem(new GUIContent("博丽灵梦大小："+Mathf.RoundToInt(avatarScale*100)+"%"),false,AvatarSizeMenu);
            menu.AddItem(new GUIContent("粒子与屏幕特效"),visibleParticles,()=>visibleParticles=!visibleParticles);
            menu.AddItem(new GUIContent("打击特效"),visibleHitEffects,()=>visibleHitEffects=!visibleHitEffects);
            menu.AddItem(new GUIContent("编辑辅助线"),visibleGizmos,()=>visibleGizmos=!visibleGizmos);
            menu.AddItem(new GUIContent("界面动效"),UiMotion.Enabled,()=>{
                UiMotion.Enabled=!UiMotion.Enabled;AppSettings.SetBool("GCEditor.UiMotion",UiMotion.Enabled);
            });
            menu.AddSeparator("");
            if(stageSelected.Count>0)
            {
                menu.AddItem(new GUIContent("隐藏选中物体  H"),false,HideStageSelection);
                menu.AddItem(new GUIContent("仅显示选中物体"),isolatedStage.Count>0,IsolateStageSelection);
            }
            menu.AddItem(new GUIContent("恢复物体显隐  Shift+H"),false,RevealStage);
            menu.AddItem(new GUIContent("显示全部图层"),false,()=>{
                visibleRail=visibleStage=visibleSky=visibleBackground=visibleNotes=visibleParticles=visibleAvatar=visibleGizmos=true;
                visibleHitEffects=true;
                RevealStage();
            });
            menu.ShowAsContext();
        }
        void AvatarSizeMenu()
        {
            var menu=new UiMenu();
            foreach(float size in new[]{1f,1.5f,2f,2.5f,3f,4f})
            {
                float value=size;
                menu.AddItem(new GUIContent(Mathf.RoundToInt(value*100)+"%"),Mathf.Approximately(avatarScale,value),()=>{
                    avatarScale=value;
                    AppSettings.SetString("GCEditor.AvatarScale",value.ToString(System.Globalization.CultureInfo.InvariantCulture));
                });
            }
            menu.ShowAsContext();
        }
        void HideStageSelection()
        {hiddenStage.UnionWith(stageSelected);chartScene?.InvalidatePreview();}
        void IsolateStageSelection()
        {
            if(isolatedStage.SetEquals(stageSelected))isolatedStage.Clear();
            else {isolatedStage.Clear();isolatedStage.UnionWith(stageSelected);}
            chartScene?.InvalidatePreview();
        }
        void RevealStage()
        {
            hiddenStage.Clear();isolatedStage.Clear();visibleStage=true;
            chartScene?.InvalidatePreview();
        }
        void FrameCurrentSelection()
        {
            if(musicNoteFocus){FitMusicSelection();return;}
            if(chartScene?.Camera==null)return;
            if(editModels){FrameStage();return;}
            if(editCamera){FrameCamera();return;}
            Bounds? bounds=null;
            if(editRail&&railSelection>=0&&railSelection<doc.Rail.Count)
            {
                bounds=new Bounds(ChartEditing.RailWorld(doc.Rail[railSelection].Position),Vector3.one*4);
                if(railRangeAnchor!=null&&doc.Rail.Contains(railRangeAnchor))
                {var range=bounds.Value;range.Encapsulate(ChartEditing.RailWorld(railRangeAnchor.Position));bounds=range;}
            }
            else foreach(var note in doc.Notes)
            {
                if(!selected.Contains(note.Id))continue;
                var point=chartScene.TrackPosition(note.Time/1000);
                if(!bounds.HasValue)bounds=new Bounds(point,Vector3.one*4);
                else {var combined=bounds.Value;combined.Encapsulate(point);bounds=combined;}
            }
            if(!bounds.HasValue)return;
            nativeView=1;chartScene.FreeCamera=true;
            chartScene.FocusScene(bounds.Value.center,ScenePicking.FrameDistance(bounds.Value.size,chartScene.Camera.aspect));
        }
        void StageContextMenu(int index)
        {
            if(index>=0&&!stageSelected.Contains(index))SelectStage(index);
            var menu=new UiMenu();
            if(stageSelected.Count>0)
            {
                menu.AddItem(new GUIContent("聚焦"),false,FrameStage);
                menu.AddItem(new GUIContent("复制"),false,CopyStageSelection);
                menu.AddItem(new GUIContent("创建副本"),false,DuplicateStageSelection);
                menu.AddItem(new GUIContent("隐藏"),false,HideStageSelection);
                menu.AddItem(new GUIContent("仅显示选中"),isolatedStage.Count>0,IsolateStageSelection);
                menu.AddItem(new GUIContent("删除"),false,DeleteStageSelection);
            }
            if(stageClipboard.Count>0)menu.AddItem(new GUIContent("粘贴"),false,PasteStageSelection);
            if(hiddenStage.Count>0||isolatedStage.Count>0)menu.AddItem(new GUIContent("恢复显示"),false,RevealStage);
            menu.ShowAsWheel();
        }
    }
}
