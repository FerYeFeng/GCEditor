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
        int stageSelection=-1,stageChannel=1,stageKey=-1;
        string stageQuery="";
        int sceneNameSelection;
        string newSceneName="新场景";
        bool showSceneSettings;
        bool showModelAdvanced,showModelKeyDetails;
        bool showHierarchy=true;
        Vector2 stageScroll;
        int stageReveal=-1;
        StageDocument stageUiCache,stageTreeDocument;
        ChartDocument stageUiOwner;
        byte[] stageUiBytes;
        string stageTreeQuery;
        bool stageTreeDirty=true;
        readonly List<(int index,int depth,bool children,string name)> stageRows=new List<(int,int,bool,string)>();
        StageDocument ReadStageForUI()
        {
            if(stageUiOwner!=doc||stageUiBytes!=doc.Sections[9])
            {
                stageUiOwner=doc;stageUiBytes=doc.Sections[9];stageUiCache=StageDocument.Read(doc);
            }
            return stageUiCache;
        }
        string PropName(StageDocument s,int index)
        {
            var p=s.Props[index];
            string name=p.Model>=0&&p.Model<s.Models.Count?s.Models[p.Model]:"分组";
            return index+"  "+name;
        }
        void EditStage(StageDocument s,Action edit,bool preserveTransport=false)
        {
            if(modelAutoKey&&!preserveTransport){EnableAnimationPreview();animationClock.Playing=false;}
            Change(()=>{edit();s.Save(doc);},preserveTransport);chartScene?.RefreshStage(s,doc,previewRevision);
        }
        void RevealStageInHierarchy()
        {
            if(stageSelection<0)return;
            var scene=ReadStageForUI();
            if(stageSelection>=scene.Props.Count)return;
            showHierarchy=true;focusPreview=false;
            stageQuery="";
            ScenePicking.RevealAncestors(scene.Props.Select(p=>p.Parent).ToArray(),stageSelection,collapsedStage);
            stageTreeDirty=true;stageReveal=stageSelection;
        }
        void DrawModelHierarchy(float height)
        {
            StageDocument scene;
            try {scene=ReadStageForUI();}
            catch(Exception ex){UiLayout.HelpBox(ex.Message,MessageType.Error);return;}
            SelectedStageIndices(scene);
            GUILayout.Space(8);
            using(new GUILayout.HorizontalScope())
            {
                GUILayout.Label("背景物件  "+scene.Props.Count,UiStyles.boldLabel);
                GUILayout.FlexibleSpace();
                if(GUILayout.Button(new GUIContent("+","添加原版模型"),GUILayout.Width(26)))ModelMenu(scene,true);
                using(new UiDraw.DisabledScope(stageSelection<0||stageSelection>=scene.Props.Count))
                {
                    if(GUILayout.Button(ToolIcon("TreeEditor.Duplicate","复制物件"),GUILayout.Width(28)))
                        DuplicateStageSelection();
                    if(GUILayout.Button(ToolIcon("TreeEditor.Trash","删除物件"),GUILayout.Width(28)))
                        DeleteStageSelection();
                }
            }
            stageQuery=UiLayout.TextField(stageQuery,UiStyles.toolbarSearchField);
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("导入模型"))ImportStageAsset(false);
                if(GUILayout.Button("图片转物体"))ImportStageAsset(true);
            }
            if(stageTreeDocument!=scene||stageTreeQuery!=stageQuery||stageTreeDirty)BuildStageRows(scene);
            var viewport=GUILayoutUtility.GetRect(1,Mathf.Max(80,height-128),GUILayout.ExpandWidth(true));
            const float rowHeight=40;
            var content=new Rect(0,0,Mathf.Max(1,viewport.width-18),stageRows.Count*rowHeight);
            if(stageReveal>=0&&Event.current.type==EventType.Repaint)
            {
                int row=stageRows.FindIndex(item=>item.index==stageReveal);
                if(row>=0)stageScroll.y=ScenePicking.RevealScroll(stageScroll.y,row*rowHeight,rowHeight,viewport.height,content.height);
                stageReveal=-1;
            }
            stageScroll=GUI.BeginScrollView(viewport,stageScroll,content);
            int first=Mathf.Max(0,(int)(stageScroll.y/rowHeight)),last=Mathf.Min(stageRows.Count,first+(int)(viewport.height/rowHeight)+2);
            for(int rowIndex=first;rowIndex<last;rowIndex++)
            {
                var row=stageRows[rowIndex];int i=row.index;
                Rect line=new Rect(0,rowIndex*rowHeight,content.width,rowHeight);
                if(stageSelected.Contains(i))UiDraw.DrawRect(line,new Color(.17f,.35f,.48f));
                float indent=Mathf.Min(8,row.depth)*12;
                var arrow=new Rect(indent,line.y+10,20,20);
                if(row.children&&GUI.Button(arrow,collapsedStage.Contains(i)?">":"v",UiStyles.toolbarButton))
                {if(!collapsedStage.Add(i))collapsedStage.Remove(i);stageTreeDirty=true;}
                bool hidden=hiddenStage.Contains(i);
                if(GUI.Button(new Rect(line.xMax-25,line.y+10,23,20),
                    ToolIcon(hidden?"scenevis_hidden_hover":"scenevis_visible_hover",hidden?"显示物体":"隐藏物体"),UiStyles.toolbarButton))
                {
                    if(!hiddenStage.Add(i))hiddenStage.Remove(i);
                    chartScene?.InvalidatePreview();
                }
                var prop=scene.Props[i];
                var thumbnail=new Rect(indent+22,line.y+3,34,34);
                UiDraw.DrawRect(thumbnail,new Color(.08f,.09f,.1f));
                if(prop.Model>=0&&prop.Model<scene.Models.Count)
                {
                    var image=chartScene?.ModelThumbnail(scene.Models[prop.Model]);
                    if(image)GUI.DrawTexture(thumbnail,image,ScaleMode.ScaleToFit,true);
                    else GUI.Label(thumbnail,"…",UiStyles.miniLabel);
                }
                else GUI.Label(thumbnail,"组",UiStyles.miniLabel);
                var text=new Rect(indent+60,line.y+7,Mathf.Max(1,line.width-indent-88),26);
                var old=GUI.color;if(hiddenStage.Contains(i))GUI.color=new Color(.55f,.55f,.55f);
                GUI.Label(text,new GUIContent(row.name,row.name),GUI.skin.label);GUI.color=old;
                var e=Event.current;
                if(e.type==EventType.MouseDown&&line.Contains(e.mousePosition))
                {
                    GUI.FocusControl(null);eventFocus=false;
                    if(e.button==1)StageContextMenu(i);
                    else if(e.button==0)
                    {
                        SelectStage(i,e.control||e.command,e.shift,false);
                        if(e.clickCount==2)FrameStage();
                    }
                    e.Use();
                }
            }
            GUI.EndScrollView();
        }
        void BuildStageRows(StageDocument scene)
        {
            stageTreeDocument=scene;stageTreeQuery=stageQuery;stageTreeDirty=false;stageRows.Clear();
            var hierarchy=new List<Tuple<int,int>>();
            var visited=new HashSet<int>();
            var children=Enumerable.Range(0,scene.Props.Count).GroupBy(i=>scene.Props[i].Parent)
                .ToDictionary(g=>g.Key,g=>g.ToArray());
            Action<int,int> visit=null;
            visit=(index,depth)=>{
                if(!visited.Add(index))return;
                hierarchy.Add(Tuple.Create(index,depth));
                if(collapsedStage.Contains(index)&&stageQuery.Length==0)return;
                if(children.TryGetValue(index,out var descendants))foreach(int child in descendants)visit(child,depth+1);
            };
            for(int i=0;i<scene.Props.Count;i++)if(scene.Props[i].Parent<0||scene.Props[i].Parent>=scene.Props.Count)visit(i,0);
            foreach(var row in hierarchy)
            {
                int i=row.Item1;
                string name=PropName(scene,i);
                if(name.IndexOf(stageQuery,StringComparison.OrdinalIgnoreCase)<0)continue;
                stageRows.Add((i,row.Item2,children.ContainsKey(i),name));
            }
        }
        bool NavigateStage(int direction,bool extend)
        {
            var scene=ReadStageForUI();
            if(stageTreeDocument!=scene||stageTreeQuery!=stageQuery||stageTreeDirty)BuildStageRows(scene);
            if(stageRows.Count==0)return false;
            int row=stageRows.FindIndex(item=>item.index==stageSelection);
            int next=ScenePicking.HierarchyStep(row,stageRows.Count,direction);
            int index=stageRows[next].index;
            // Keep the filtered, expanded hierarchy intact while stepping through its visible rows.
            SelectStage(index,false,extend,false);
            stageReveal=index;eventFocus=false;GUI.FocusControl(null);
            return true;
        }
        void DrawModelInspector()
        {
            StageDocument scene;
            try {scene=ReadStageForUI();}
            catch(Exception ex){UiLayout.HelpBox(ex.Message,MessageType.Error);return;}
            int[] indices=SelectedStageIndices(scene);
            UiLayout.SectionHeader(indices.Length>1?indices.Length+" 个物体":
                stageSelection>=0&&stageSelection<scene.Props.Count?PropName(scene,stageSelection):"物体",UiStyles.Stage);
            if(indices.Length==0)
            {
                using(new GUILayout.HorizontalScope())
                {
                    if(GUILayout.Button("添加模型"))ModelMenu(scene,true);
                    if(GUILayout.Button("导入"))ImportStageAsset(false);
                    if(GUILayout.Button("图片"))ImportStageAsset(true);
                }
                return;
            }
            using(new GUILayout.HorizontalScope())
            {
                GUILayout.Label("物体动画",UiStyles.boldLabel);
                GUILayout.FlexibleSpace();
                DrawAnimationRecording("录制物体动画");
            }
            var prop=scene.Props[stageSelection];
            Vector3 position=prop.Vector(11),rotation=prop.Vector(35),scale=prop.Vector(23);
            bool sampled=modelAutoKey&&chartScene?.PropTransform(stageSelection);
            if(sampled)
            {
                position=chartScene.MotionValue(stageSelection,0,ModelSampleTime);
                rotation=chartScene.MotionValue(stageSelection,2,ModelSampleTime);
                scale=chartScene.MotionValue(stageSelection,1,ModelSampleTime);
            }
            if(!modelAutoKey)
            {
                var positionKey=SelectedModelEditKey(prop,stageSelection,1);
                var rotationKey=SelectedModelEditKey(prop,stageSelection,3);
                var scaleKey=SelectedModelEditKey(prop,stageSelection,2);
                if(positionKey!=null)position=ModelKeyVector(positionKey);
                if(rotationKey!=null)rotation=ModelKeyVector(rotationKey);
                if(scaleKey!=null)scale=ModelKeyVector(scaleKey);
            }
            bool animatedColor=modelAutoKey||SelectedModelEditKey(prop,stageSelection,4)!=null;
            Color tint=chartScene?.PropTransform(stageSelection)?chartScene.PropColor(stageSelection,ModelSampleTime):prop.Color;
            bool visible=chartScene?.PropTransform(stageSelection)?chartScene.PropVisible(stageSelection,ModelSampleTime):true;
            var selectedTint=SelectedModelEditKey(prop,stageSelection,4);
            var selectedVisibility=SelectedModelEditKey(prop,stageSelection,0);
            if(!modelAutoKey&&selectedTint!=null)tint=new Color32(selectedTint[6],selectedTint[7],selectedTint[8],selectedTint[9]);
            if(!modelAutoKey&&selectedVisibility!=null)visible=selectedVisibility[6]!=0;
            int keyCommand=-1;
            UiDraw.BeginChangeCheck();
            Vector3 nextPosition=DrawModelVectorRow(scene,1,modelAutoKey?"位移偏移":"位置",position,ref keyCommand);
            Vector3 nextRotation=DrawModelVectorRow(scene,3,modelAutoKey?"旋转偏移":"旋转",rotation,ref keyCommand);
            Vector3 nextScale=DrawModelVectorRow(scene,2,modelAutoKey?"缩放倍率":"缩放",scale,ref keyCommand);
            Color nextTint;
            using(new GUILayout.HorizontalScope())
            {
                UiDraw.showMixedValue=indices.Any(i=>(chartScene?.PropTransform(i)?chartScene.PropColor(i,ModelSampleTime):scene.Props[i].Color)!=tint);
                using(new UiDraw.DisabledScope(showEventTimeline&&!animatedColor))
                    nextTint=UiLayout.ColorField(animatedColor?"动画颜色":"颜色",tint);
                DrawModelKeyButton(scene,4,ref keyCommand);
            }
            UiDraw.showMixedValue=false;
            bool nextVisible;
            using(new GUILayout.HorizontalScope())
            {
                using(new UiDraw.DisabledScope(!modelAutoKey&&selectedVisibility==null))
                nextVisible=UiLayout.Toggle("演出可见",visible);DrawModelKeyButton(scene,0,ref keyCommand);
            }
            if(UiDraw.EndChangeCheck())
            {
                if(nextVisible!=visible||nextTint!=tint&&animatedColor)EnableAnimationPreview();
                EditStage(scene,()=>{
                    foreach(int i in indices)
                    {
                        var item=scene.Props[i];
                        if(nextPosition!=position)
                        {if(modelAutoKey||SelectedModelEditKey(item,i,1)!=null)WriteModelVectorKey(item,i,1,nextPosition-position);
                            else if(!showEventTimeline)item.Vector(11,item.Vector(11)+nextPosition-position);}
                        if(nextRotation!=rotation)
                        {if(modelAutoKey||SelectedModelEditKey(item,i,3)!=null)WriteModelVectorKey(item,i,3,nextRotation-rotation);
                            else if(!showEventTimeline)item.Vector(35,item.Vector(35)+nextRotation-rotation);}
                        if(nextScale!=scale)
                        {if(modelAutoKey||SelectedModelEditKey(item,i,2)!=null)WriteModelVectorKey(item,i,2,nextScale-scale);
                            else if(!showEventTimeline)item.Vector(23,item.Vector(23)+nextScale-scale);}
                        if(nextTint!=tint)
                        {
                            var selectedColor=SelectedModelEditKey(item,i,4);
                            if(modelAutoKey||selectedColor!=null)
                            {
                                var key=modelAutoKey?CaptureModelKey(item,i,4):selectedColor;Color32 color=nextTint;
                                key[6]=color.r;key[7]=color.g;key[8]=color.b;key[9]=color.a;
                                StageDocument.UpsertKey(item,4,key);
                            }
                            else if(!showEventTimeline)item.Color=nextTint;
                        }
                        if(nextVisible!=visible)
                        {
                            var key=modelAutoKey?CaptureModelKey(item,i,0):SelectedModelEditKey(item,i,0);
                            if(key!=null){key[6]=(byte)(nextVisible?1:0);StageDocument.UpsertKey(item,0,key);}
                        }
                    }
                });
            }
            if(keyCommand>=0)ToggleModelChannelKey(keyCommand);
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("插入变换帧"))InsertModelKeys(new[]{1,3,2});
                if(GUILayout.Button("插帧菜单"))AnimationInsertMenu();
                if(GUILayout.Button("定位",GUILayout.Width(46)))FrameStage();
            }
            showModelKeyDetails=UiLayout.Foldout(showModelKeyDetails,"当前关键帧");
            if(showModelKeyDetails)DrawCompactKeyDetails();
            UiLayout.SectionHeader("模型转换",UiStyles.Stage);
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("变为网格"))CreateStageFramework(false);
                if(GUILayout.Button("变为轮廓"))CreateStageFramework(true);
            }
            frameworkAngle=Mathf.Clamp((float)UiLayout.DelayedDoubleField("折边最小角度",frameworkAngle),0,180);
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("导出网格 OBJ"))ExportStageMesh();
                if(GUILayout.Button("导出模型与贴图"))ExportStageAssets();
            }
            showModelAdvanced=UiLayout.Foldout(showModelAdvanced,"资源与高级设置");
            if(showModelAdvanced)DrawModelInspectorAdvanced();
        }
        Vector3 DrawModelVectorRow(StageDocument scene,int channel,string label,Vector3 value,ref int command)
        {
            using(new GUILayout.HorizontalScope())
            {
                int offset=channel==1?11:channel==2?23:35;
                UiDraw.showMixedValue=SelectedStageIndices(scene).Any(i=>
                    (modelAutoKey&&chartScene?.PropTransform(i)?chartScene.MotionValue(i,channel-1,ModelSampleTime):scene.Props[i].Vector(offset))!=value);
                Vector3 next;
                using(new UiDraw.DisabledScope(showEventTimeline&&!modelAutoKey&&
                    !SelectedStageIndices(scene).Any(i=>SelectedModelEditKey(scene.Props[i],i,channel)!=null)))
                    next=UiLayout.Vector3Field(label,value);
                UiDraw.showMixedValue=false;
                DrawModelKeyButton(scene,channel,ref command);return next;
            }
        }
        void DrawModelKeyButton(StageDocument scene,int channel,ref int command)
        {
            var selectedIndices=SelectedStageIndices(scene);
            bool keyed=selectedIndices.All(i=>scene.Props[i].Keys[channel].Any(k=>ChartDocument.I(k,0)==AnimationKeyTime));
            bool animated=selectedIndices.Any(i=>scene.Props[i].Keys[channel].Count>0);
            Color old=GUI.color;GUI.color=keyed?UiStyles.Timing:animated?UiStyles.Appearance:UiStyles.Advanced;
            if(GUILayout.Button(new GUIContent(keyed?"◆":"◇",keyed?"删除当前时刻此属性的帧":"为所选物体的此属性插帧"),
                UiStyles.toolbarButton,GUILayout.Width(26)))command=channel;
            GUI.color=old;
        }
        void DrawModelInspectorAdvanced()
        {
            StageDocument scene;
            try {scene=ReadStageForUI();}
            catch(Exception ex){UiLayout.HelpBox(ex.Message,MessageType.Error);return;}
            SelectedStageIndices(scene);
            UiLayout.SectionHeader("物体属性",UiStyles.Stage);
            showSceneSettings=UiLayout.Foldout(showSceneSettings,"场景与资源");
            if(showSceneSettings)
            {
                imageObjectWidth=Mathf.Max(.01f,(float)UiLayout.DelayedDoubleField("图片物体宽度",imageObjectWidth));
                using(new GUILayout.HorizontalScope())
                {
                    if(GUILayout.Button("导入模型"))ImportStageAsset(false);
                    if(GUILayout.Button("图片转物体"))ImportStageAsset(true);
                }
                using(new GUILayout.HorizontalScope())
                {
                    newSceneName=UiLayout.TextField(newSceneName);
                    if(GUILayout.Button("添加场景",GUILayout.Width(70))&&!string.IsNullOrWhiteSpace(newSceneName))
                        EditStage(scene,()=>{scene.Scenes.Add(newSceneName.Trim());sceneNameSelection=scene.Scenes.Count-1;});
                }
                if(scene.Scenes.Count>0)
                {
                    sceneNameSelection=Mathf.Clamp(sceneNameSelection,0,scene.Scenes.Count-1);
                    sceneNameSelection=UiLayout.Popup("场景名称",sceneNameSelection,scene.Scenes.ToArray());
                    string renamed=UiLayout.DelayedTextField("名称",scene.Scenes[sceneNameSelection]);
                    if(renamed!=scene.Scenes[sceneNameSelection]&&!string.IsNullOrWhiteSpace(renamed))
                        EditStage(scene,()=>scene.Scenes[sceneNameSelection]=renamed.Trim());
                    if(GUILayout.Button("删除此场景"))
                        EditStage(scene,()=>{
                            scene.Scenes.RemoveAt(sceneNameSelection);
                            foreach(var item in scene.Props)
                                if(item.Scene==sceneNameSelection)item.Scene=-1;
                                else if(item.Scene>sceneNameSelection)item.Scene--;
                            sceneNameSelection=Math.Max(0,sceneNameSelection-1);
                        });
                }
                using(new UiDraw.DisabledScope(true))
                    UiLayout.TextField("模型目录",string.IsNullOrEmpty(doc.ModelDirectory)?"原版资源库":doc.ModelDirectory);
                using(new GUILayout.HorizontalScope())
                {
                    if(GUILayout.Button("选择模型资源目录"))
                    {
                        DesktopDialogs.Defer(()=>{
                        string path=DesktopDialogs.OpenFolderPanel("模型资源目录",doc.ModelDirectory,"");
                        if(!string.IsNullOrEmpty(path))Change(()=>doc.ModelDirectory=path);
                        });
                    }
                    if(!string.IsNullOrEmpty(doc.ModelDirectory)&&GUILayout.Button("重置资源目录"))
                        Change(()=>doc.ModelDirectory="");
                }
            }
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("新建分组"))EditStage(scene,()=>{
                    var group=new StageDocument.Prop{Model=-1,Scene=-1,Color=Color.white};group.Vector(23,Vector3.one);
                    scene.Props.Add(group);SelectStage(scene.Props.Count-1);});
                if(!scene.SupportsParents&&GUILayout.Button("启用层级"))
                    Change(()=>{
                        ChartTables.EnsureDirectory(doc);ChartDocument.PutI(doc.Header,48,Math.Max(0x29cf,ChartDocument.I(doc.Header,48)));
                        ChartTables.WriteExtension(doc,2,scene.Props.Select(p=>new byte[]{255,255}).ToList(),2);
                    });
            }
            if(stageSelection<0||stageSelection>=scene.Props.Count)return;
            var prop=scene.Props[stageSelection];
            DrawBatchModelTools(scene);
            GUILayout.Space(6);
            if(GUILayout.Button(new GUIContent(PropName(scene,stageSelection),"更换原版模型")))ModelMenu(scene,false);
            UiDraw.BeginChangeCheck();
            int sceneIndex=UiLayout.Popup("场景",prop.Scene+1,new[]{"无"}.Concat(scene.Scenes).ToArray())-1;
            bool wire=UiLayout.Toggle("线框",prop.Header[8]!=0);
            bool modulate=UiLayout.Toggle("节拍调制",prop.Header[9]!=0);
            bool endFade=UiLayout.Toggle("忽略结尾淡出",prop.Header[10]!=0);
            Vector3 bone=UiLayout.Vector3Field("骨骼旋转",prop.Vector(63));
            if(UiDraw.EndChangeCheck())
                EditStage(scene,()=>{
                    bool changeScene=sceneIndex!=prop.Scene,changeWire=wire!=(prop.Header[8]!=0),
                        changeModulate=modulate!=(prop.Header[9]!=0),changeFade=endFade!=(prop.Header[10]!=0),
                        changeBone=bone!=prop.Vector(63);
                    foreach(int index in SelectedStageIndices(scene))
                    {
                        var item=scene.Props[index];
                        if(changeScene)item.Scene=sceneIndex;
                        if(changeWire)item.Header[8]=(byte)(wire?1:0);
                        if(changeModulate)item.Header[9]=(byte)(modulate?1:0);
                        if(changeFade)item.Header[10]=(byte)(endFade?1:0);
                        if(changeBone)item.Vector(63,bone);
                    }
                });
            using(new UiDraw.DisabledScope(!scene.SupportsParents))
            {
                UiDraw.BeginChangeCheck();
                int parent=UiLayout.Popup("父物件",prop.Parent+1,new[]{"无"}.Concat(Enumerable.Range(0,scene.Props.Count).Select(i=>PropName(scene,i))).ToArray())-1;
                if(UiDraw.EndChangeCheck())
                {
                    if(SelectedStageIndices(scene).All(i=>scene.CanParent(i,parent)))
                        EditStage(scene,()=>{foreach(int i in SelectedStageIndices(scene))scene.Props[i].Parent=parent;});
                    else status="父物件不能形成循环";
                }
            }
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("重置位置"))EditStage(scene,()=>{foreach(int i in SelectedStageIndices(scene))scene.Props[i].Vector(11,Vector3.zero);});
                if(GUILayout.Button("重置旋转"))EditStage(scene,()=>{foreach(int i in SelectedStageIndices(scene))scene.Props[i].Vector(35,Vector3.zero);});
                if(GUILayout.Button("重置缩放"))EditStage(scene,()=>{foreach(int i in SelectedStageIndices(scene))scene.Props[i].Vector(23,Vector3.one);});
            }
            moveStep=Math.Max(.001f,(float)UiLayout.DelayedDoubleField("移动吸附",moveStep));
            rotateStep=Math.Max(.001f,(float)UiLayout.DelayedDoubleField("旋转吸附",rotateStep));
            scaleStep=Math.Max(.001f,(float)UiLayout.DelayedDoubleField("缩放吸附",scaleStep));
            GUILayout.Space(10);UiLayout.SectionHeader("动画",UiStyles.Motion);
            int channel=GUILayout.Toolbar(stageChannel,new[]{"显隐","位置","缩放","旋转","颜色"},UiStyles.toolbarButton);
            if(channel!=stageChannel){stageChannel=channel;stageKey=-1;}
            var keys=prop.Keys[stageChannel];
            using(new GUILayout.HorizontalScope())
            {
                using(new UiDraw.DisabledScope(stageKey<0||stageKey>=keys.Count))
                {
                    if(GUILayout.Button("复制帧"))EditStage(scene,()=>{var key=(byte[])keys[stageKey].Clone();ChartDocument.PutI(key,0,AnimationKeyTime);
                        stageKey=StageDocument.UpsertKey(prop,stageChannel,key);});
                    if(GUILayout.Button("删除帧"))EditStage(scene,()=>{keys.RemoveAt(stageKey);stageKey=Math.Min(stageKey,keys.Count-1);});
                }
            }
            if(keys.Count>0)
            {
                int chosen=UiLayout.Popup("关键帧",stageKey,keys.Select(k=>FormatTime(ChartDocument.I(k,0))).ToArray());
                if(chosen!=stageKey){stageKey=chosen;if(chosen>=0)SeekAnimation(ChartDocument.I(keys[chosen],0));}
            }
            if(stageKey<0||stageKey>=keys.Count)return;
            var frame=keys[stageKey];UiDraw.BeginChangeCheck();
            int ms=UiLayout.DelayedIntField("时间 (ms)",ChartDocument.I(frame,0));
            bool loop=UiLayout.Toggle("循环",frame[4]!=0),blend=UiLayout.Toggle("插值",frame[5]!=0);
            byte[] changed=(byte[])frame.Clone();
            ChartDocument.PutI(changed,0,Math.Max(0,ms));changed[4]=(byte)(loop?1:0);changed[5]=(byte)(blend?1:0);
            if(stageChannel==0)changed[6]=(byte)(UiLayout.Toggle("可见",frame[6]!=0)?1:0);
            else if(stageChannel==4)
            {
                Color32 c=UiLayout.ColorField("颜色",new Color32(frame[6],frame[7],frame[8],frame[9]));
                changed[6]=c.r;changed[7]=c.g;changed[8]=c.b;changed[9]=c.a;
            }
            else
            {
                var v=UiLayout.Vector3Field("数值",new Vector3(ChartDocument.F(frame,6),ChartDocument.F(frame,10),ChartDocument.F(frame,14)));
                ChartDocument.PutF(changed,6,v.x);ChartDocument.PutF(changed,10,v.y);ChartDocument.PutF(changed,14,v.z);
            }
            if(UiDraw.EndChangeCheck())EditStage(scene,()=>{keys[stageKey]=changed;keys.Sort((a,b)=>ChartDocument.I(a,0).CompareTo(ChartDocument.I(b,0)));stageKey=keys.IndexOf(changed);});
        }
        void ModelMenu(StageDocument scene,bool add)
        {
            var menu=new UiMenu();
            var names=(chartScene?.ModelNames()??Array.Empty<string>()).Concat(scene.Models)
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n=>n).ToArray();
            foreach(string name in names)
            {
                string captured=name;
                menu.AddPreviewItem(new GUIContent(name.Replace('/','_')),()=>chartScene?.ModelThumbnail(captured),()=>
                {
                    // Re-read because a menu callback may arrive after another repaint.
                    var current=StageDocument.Read(doc);
                    EditStage(current,()=>
                    {
                        int model=current.Models.FindIndex(n=>n.Equals(captured,StringComparison.OrdinalIgnoreCase));
                        if(model<0){current.Models.Add(captured);model=current.Models.Count-1;}
                        if(add)
                        {
                            var p=new StageDocument.Prop{Model=model,Scene=-1,Color=Color.white};
                            p.Vector(23,Vector3.one);
                            var position=StagePlacementPosition();p.Vector(11,position);
                            current.Props.Add(p);SelectStage(current.Props.Count-1);
                        }
                        else if(stageSelection>=0&&stageSelection<current.Props.Count)current.Props[stageSelection].Model=model;
                        stageKey=-1;showInspector=true;tab=4;focusPreview=false;
                    });
                });
            }
            if(names.Length==0)menu.AddDisabledItem(new GUIContent("请先载入原版资源库"));
            menu.ShowAsContext();
        }
        void FrameStage()
        {
            Bounds? bounds=null;
            foreach(int index in stageSelected)
            {
                var item=chartScene?.PropBounds(index);if(!item.HasValue)continue;
                if(!bounds.HasValue)bounds=item;
                else {var combined=bounds.Value;combined.Encapsulate(item.Value);bounds=combined;}
            }
            if(!bounds.HasValue)
            {
                var transform=chartScene?.PropTransform(stageSelection);if(!transform)return;
                bounds=new Bounds(transform.position,Vector3.one*5);
            }
            nativeView=1;chartScene.FreeCamera=true;
            chartScene.FocusScene(bounds.Value.center,ScenePicking.FrameDistance(bounds.Value.size,chartScene.Camera.aspect));
            
        }
        void WriteModelVectorKey(StageDocument.Prop prop,int index,int channel,Vector3 delta)
        {
            var selectedKey=SelectedModelEditKey(prop,index,channel);
            if(!modelAutoKey&&selectedKey==null)return;
            Vector3 value=(modelAutoKey?chartScene.MotionValue(index,channel-1,ModelSampleTime):ModelKeyVector(selectedKey))+delta;
            var key=modelAutoKey?StageDocument.Key(channel,AnimationKeyTime,prop):(byte[])selectedKey.Clone();
            ChartDocument.PutF(key,6,value.x);ChartDocument.PutF(key,10,value.y);ChartDocument.PutF(key,14,value.z);
            int keyIndex=StageDocument.UpsertKey(prop,channel,key);
            if(index==stageSelection){stageChannel=channel;stageKey=keyIndex;}
        }
        static Vector3 ModelKeyVector(byte[] key)
            =>new Vector3(ChartDocument.F(key,6),ChartDocument.F(key,10),ChartDocument.F(key,14));
        byte[] SelectedModelEditKey(StageDocument.Prop prop,int index,int channel)
        {
            var selected=eventSelection.FirstOrDefault(k=>k.Kind==5&&k.Prop==index&&k.Channel==channel);
            int key=selected?.Index??(index==stageSelection&&channel==stageChannel?stageKey:-1);
            return key>=0&&key<prop.Keys[channel].Count?prop.Keys[channel][key]:null;
        }
    }
}
