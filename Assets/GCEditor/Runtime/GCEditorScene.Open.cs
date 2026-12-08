using System;
using System.IO;
using System.Linq;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    public sealed partial class GCEditorScene
    {
        sealed class OpenSession
        {
            public string Path="",Music="",Title="",Error="";
            public bool Workspace,Silent;
            public double Cursor;
        }
        RecentDocuments recent=new RecentDocuments();
        OpenSession opening;
        Vector2 recentScroll;
        Rect openingRect;
        string RecentPath=>Path.GetFullPath(Path.Combine(Application.dataPath,"../UserSettings/recent-documents.json"));
        void ImportOsu()
        {
            DesktopDialogs.Defer(()=>{
                string path=DesktopDialogs.OpenFilePanel("导入 osu!mania / taiko 谱面",ChartsPath,"osu");
                if(!string.IsNullOrEmpty(path))BeginOpen(path);
            });
        }
        void SaveRecent()
        {
            try{recent.Save(RecentPath);}
            catch(Exception error) when(error is IOException||error is UnauthorizedAccessException)
            {status="打开记录未保存："+error.Message;}
        }
        void RememberDocument()
        {
            if(doc==null)return;
            string path=string.IsNullOrEmpty(doc.SavePath)?doc.SourcePath:doc.SavePath;
            if(string.IsNullOrEmpty(path))return;
            recent.Remember(path,doc.AudioPath,doc.Title,!string.IsNullOrEmpty(doc.SavePath),cursor);SaveRecent();
        }
        string FindMusic(string path)
        {
            try{return FindMusicAtPath(path);}
            catch(Exception error) when(error is ArgumentException||error is NotSupportedException||error is IOException||error is UnauthorizedAccessException)
            {return "";}
        }
        string FindMusicAtPath(string path)
        {
            if(string.IsNullOrEmpty(path))return "";
            string full=Path.GetFullPath(path);
            if(path.EndsWith(".osu",StringComparison.OrdinalIgnoreCase)&&File.Exists(path))return OsuImport.FindAudio(path);
            var remembered=recent.Items.FirstOrDefault(i=>string.Equals(i.Path,full,StringComparison.OrdinalIgnoreCase)&&File.Exists(i.Music));
            if(remembered!=null)return remembered.Music;
            if(path.EndsWith(".gcedit",StringComparison.OrdinalIgnoreCase)&&File.Exists(path))
            {
                try{return ChartDocument.Restore(File.ReadAllText(path)).AudioPath??"";}
                catch(Exception error) when(error is Newtonsoft.Json.JsonException||error is IOException)
                {return "";}
            }
            foreach(var entry in library)
                if(entry.Charts.Any(c=>Path.GetFullPath(Path.Combine(libraryRoot,c.File)).Equals(full,StringComparison.OrdinalIgnoreCase)))
                {
                    string music=Path.Combine(libraryRoot,entry.Audio);
                    if(File.Exists(music))return music;
                }
            string directory=Path.GetDirectoryName(full),stem=Path.GetFileName(ChartDocument.Stem(full));
            foreach(string name in new[]{stem,"music"})
                foreach(string ext in new[]{".ogg",".wav",".mp3"})
                {string file=Path.Combine(directory,name+ext);if(File.Exists(file))return file;}
            return "";
        }
        void BeginOpen(string path="",string music="",string title="",bool workspace=false,double time=0)
        {
            if(opening==null)openingRect=default;
            opening=new OpenSession{Path=path,Music=File.Exists(music)?music:FindMusic(path),Title=title,
                Workspace=workspace||path.EndsWith(".gcedit",StringComparison.OrdinalIgnoreCase),Cursor=time};
            if(opening.Workspace&&File.Exists(path))
            {
                try{opening.Silent=ChartDocument.Restore(File.ReadAllText(path))?.SilentEditing==true;}
                catch(Exception error) when(error is Newtonsoft.Json.JsonException||error is IOException||error is UnauthorizedAccessException){}
            }
            
        }
        void OpenRecentMenu()
        {
            var menu=new UiMenu();
            foreach(var entry in recent.Items.ToArray())
            {
                var captured=entry;
                string name=string.IsNullOrEmpty(entry.Title)?Path.GetFileName(entry.Path):entry.Title;
                menu.AddItem(new GUIContent(name.Replace('/','_')+(entry.Workspace?"  [编辑工程]":"  [谱面]")+
                    (File.Exists(entry.Path)?"":"  [文件缺失]"),entry.Path),false,
                    ()=>BeginOpen(captured.Path,captured.Music,captured.Title,captured.Workspace,captured.Cursor));
            }
            if(recent.Items.Count==0)menu.AddDisabledItem(new GUIContent("暂无打开记录"));
            else
            {
                menu.AddSeparator("");
                menu.AddItem(new GUIContent("清空打开记录"),false,()=>{recent.Items.Clear();SaveRecent();});
            }
            menu.ShowAsContext();
        }
        void ConfirmOpenSession()
        {
            if(!DesktopDialogs.IsActive){DesktopDialogs.Defer(ConfirmOpenSession);return;}
            var session=opening;
            if(session==null)return;
            if(!File.Exists(session.Path)){session.Error="请选择存在的谱面文件或编辑工程。";return;}
            if(!session.Silent&&!File.Exists(session.Music)){session.Error="请选择音乐文件，或勾选无音乐编辑。";return;}
            ChartDocument loaded;
            try
            {
                ImportFileTypes.Require(session.Path,session.Workspace?"gcedit":ImportFileTypes.Chart,"谱面文件");
                if(!session.Silent)ImportFileTypes.Require(session.Music,ImportFileTypes.Audio,"音乐文件");
                loaded=session.Workspace?ChartDocument.Restore(File.ReadAllText(session.Path)):
                    session.Path.EndsWith(".osu",StringComparison.OrdinalIgnoreCase)?OsuImport.Load(session.Path):ChartDocument.Load(session.Path);
                if(loaded?.Sections==null||loaded.Rail==null||loaded.Tempos==null||loaded.Tempos.Count==0)
                    throw new IOException("编辑工程缺少谱面数据。");
                if(session.Workspace)loaded.SavePath=Path.GetFullPath(session.Path);
                loaded.AudioPath=session.Silent?"":Path.GetFullPath(session.Music);
                loaded.SilentEditing=session.Silent;
                if(!string.IsNullOrEmpty(session.Title))loaded.Title=session.Title;
            }
            catch(Exception error) when(error is IOException||error is Newtonsoft.Json.JsonException||error is UnauthorizedAccessException)
            {session.Error=error.Message;return;}
            if(!ConfirmReplace())return;
            RememberDocument();Stop();doc=loaded;ResetView();
            cursor=Math.Max(0,Math.Min(doc.Length,session.Cursor));viewStart=Math.Max(0,cursor-1000);
            SetDirty(session.Path.EndsWith(".osu",StringComparison.OrdinalIgnoreCase));
            music.Load(session.Silent?"":doc.AudioPath);
            recent.Remember(session.Path,doc.AudioPath,doc.Title,session.Workspace,cursor);SaveRecent();
            opening=null;status=(string.IsNullOrEmpty(doc.ImportSummary)?"已打开 ":"已导入 ")+doc.Title;
        }
        void DrawOpenSession()
        {
            if(opening==null)return;
            if(Event.current.type==EventType.KeyDown&&Event.current.keyCode==KeyCode.Escape)
            {
                opening=null;
                GUI.FocusControl(null);
                Event.current.Use();
                return;
            }
            UiDraw.DrawRect(new Rect(0,0,position.width,position.height),new Color(0,0,0,.7f));
            float width=Math.Min(780,position.width-40),height=Math.Min(440,position.height-60);
            if(openingRect.width<=0)openingRect=new Rect((position.width-width)/2,(position.height-height)/2,width,height);
            openingRect.width=width;openingRect.height=height;
            openingRect=FloatingPanel.Constrain(openingRect,position.width,position.height);
            openingRect=GUI.Window(872041,openingRect,id=>{
                using(new GUILayout.HorizontalScope())
                {
                    using(new GUILayout.VerticalScope(GUILayout.Width(220)))
                    {
                        GUILayout.Label("最近打开",UiStyles.boldLabel);
                        recentScroll=GUILayout.BeginScrollView(recentScroll,GUILayout.Height(height-110));
                        foreach(var entry in recent.Items.ToArray())
                        {
                            var item=entry;
                            string title=string.IsNullOrEmpty(item.Title)?Path.GetFileName(item.Path):item.Title;
                            if(GUILayout.Button(new GUIContent(title,item.Path),UiStyles.toolbarButton,GUILayout.Height(30)))
                                BeginOpen(item.Path,item.Music,item.Title,item.Workspace,item.Cursor);
                            GUILayout.Label(Path.GetFileName(item.Path)+(File.Exists(item.Path)?"":"  文件缺失"),UiStyles.miniLabel);
                        }
                        GUILayout.EndScrollView();
                        using(new UiDraw.DisabledScope(recent.Items.Count==0))
                            if(GUILayout.Button("清空记录")){recent.Items.Clear();SaveRecent();}
                    }
                    GUILayout.Space(16);
                    using(new GUILayout.VerticalScope(GUILayout.Width(width-252)))
                    {
                        GUILayout.Label("谱面与音乐",UiStyles.boldLabel);
                        GUILayout.Label("支持 .osu：mania / taiko",UiStyles.miniLabel);
                        if(GUILayout.Button("导入 osu! 谱面…"))ImportOsu();
                        GUILayout.Space(12);GUILayout.Label("谱面文件 / 编辑工程",UiStyles.miniLabel);
                        using(new GUILayout.HorizontalScope())
                        {
                            string next=UiLayout.DelayedTextField(opening.Path,GUILayout.Width(width-316),GUILayout.MinWidth(0));
                            if(next!=opening.Path)
                            {
                                BeginOpen(next);
                            }
                            if(GUILayout.Button("选择",GUILayout.Width(48)))
                            {
                                DesktopDialogs.Defer(()=>{
                                string path=DesktopDialogs.OpenFilePanelWithFilters("选择谱面或编辑工程",ChartsPath,
                                    new[]{"全部支持的谱面与工程",ImportFileTypes.Chart,
                                        "一代谱面",ImportFileTypes.NativeChart,"编辑工程","gcedit","osu! 谱面","osu"});
                                if(!string.IsNullOrEmpty(path))BeginOpen(path);
                                });
                            }
                        }
                        GUILayout.Space(12);GUILayout.Label("音乐文件",UiStyles.miniLabel);
                        using(new GUILayout.HorizontalScope())
                        {
                            opening.Music=UiLayout.TextField(opening.Music,GUILayout.Width(width-316),GUILayout.MinWidth(0));
                            if(GUILayout.Button("选择",GUILayout.Width(48)))
                            {
                                DesktopDialogs.Defer(()=>{
                                string path=DesktopDialogs.OpenFilePanelWithFilters("选择音乐",ChartsPath,new[]{"音频",ImportFileTypes.Audio});
                                if(!string.IsNullOrEmpty(path)){opening.Music=path;opening.Silent=false;opening.Error="";}
                                });
                            }
                        }
                        if(!string.IsNullOrEmpty(opening.Music))
                            GUILayout.Label(File.Exists(opening.Music)?"已关联："+Path.GetFileName(opening.Music):"音乐文件不存在，请重新选择",UiStyles.wordWrappedMiniLabel);
                        opening.Silent=UiLayout.Toggle("无音乐编辑",opening.Silent);
                        GUILayout.Space(12);
                        if(!string.IsNullOrEmpty(opening.Error))UiLayout.HelpBox(opening.Error,MessageType.Error);
                        GUILayout.FlexibleSpace();
                        using(new GUILayout.HorizontalScope())
                        {
                            GUILayout.FlexibleSpace();
                            if(GUILayout.Button("取消",GUILayout.Width(80))){opening=null;return;}
                            using(new UiDraw.DisabledScope(!File.Exists(opening.Path)||(!opening.Silent&&!File.Exists(opening.Music))))
                                if(GUILayout.Button("打开",GUILayout.Width(100)))ConfirmOpenSession();
                        }
                    }
                }
                GUI.DragWindow(new Rect(0,0,width,24));
            },"打开谱面",GUI.skin.window);
        }
    }
}
