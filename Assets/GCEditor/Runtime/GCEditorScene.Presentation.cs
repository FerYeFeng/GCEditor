using System;
using System.Collections.Generic;
using System.Linq;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    public sealed partial class GCEditorScene
    {
        static readonly int[] presentationSections={4,8,5,6,1};
        static readonly int[] presentationStrides={59,22,44,12,8};
        static readonly string[] presentationNames={"镜头运动","背景颜色","背景粒子","屏幕特效","轨迹可视时间"};
        List<byte[]> presentationRecords,presentationPoints;
        Vector2 presentationScroll;
        int timingTable=1,timingSelection;
        bool timingExtension;
        void SavePresentation()
        {
            int section=presentationSections[tableKind],stride=presentationStrides[tableKind];
            var selectedFrame=tableSelection>=0&&tableSelection<presentationRecords.Count?presentationRecords[tableSelection]:null;
            var order=Enumerable.Range(0,presentationRecords.Count).OrderBy(i=>ChartDocument.I(presentationRecords[i],0)).ToArray();
            presentationRecords=order.Select(i=>presentationRecords[i]).ToList();
            bool hasPoints=tableKind==1&&(ChartTables.DirectoryOffset(doc)>=0||presentationPoints.Any(p=>p[0]!=0));
            if(hasPoints)presentationPoints=order.Select(i=>presentationPoints[i]).ToList();
            doc.Sections[section]=ChartTables.Write(presentationRecords,stride);
            if(hasPoints)ChartTables.WriteExtension(doc,1,presentationPoints,21);
            tableSelection=selectedFrame==null?-1:presentationRecords.IndexOf(selectedFrame);
        }
        void EditPresentation(Action action)
        {
            EnableAnimationPreview();animationClock.Playing=false;
            Change(()=>{action();SavePresentation();});
        }
        void EditPresentationValue(byte[] record,Action<byte[]> edit,bool moveTime=false)
        {
            EditPresentation(()=>{
                int source=presentationRecords.IndexOf(record);
                bool pointRecord=source<0&&tableKind==1;
                if(pointRecord)source=presentationPoints.IndexOf(record);
                if(!modelAutoKey||moveTime||source<0||ChartDocument.I(presentationRecords[source],0)==AnimationKeyTime){edit(record);return;}
                var next=(byte[])presentationRecords[source].Clone();ChartDocument.PutI(next,0,AnimationKeyTime);
                byte[] points=tableKind==1?ChartTables.NewBackgroundPoints(next,presentationPoints[source]):null;
                edit(pointRecord?points:next);
                int same=presentationRecords.FindIndex(k=>ChartDocument.I(k,0)==AnimationKeyTime);
                if(same>=0){presentationRecords[same]=next;if(points!=null)presentationPoints[same]=points;}
                else
                {
                    if(points!=null)presentationPoints.Add(points);
                    presentationRecords.Add(next);same=presentationRecords.Count-1;
                }
                tableSelection=same;
            });
        }
        void PresentationNumber(string label,byte[] record,int offset,bool integer=false)
        {
            UiDraw.BeginChangeCheck();
            double current=integer?ChartDocument.I(record,offset):ChartDocument.F(record,offset);
            double value=integer?UiLayout.DelayedIntField(label,(int)current):UiLayout.DelayedDoubleField(label,current);
            if(UiDraw.EndChangeCheck())EditPresentationValue(record,key=>{if(integer)ChartDocument.PutI(key,offset,(int)value);else ChartDocument.PutF(key,offset,(float)value);},offset==0);
        }
        void PresentationFlag(string label,byte[] record,int offset)
        {
            UiDraw.BeginChangeCheck();
            bool value=UiLayout.Toggle(label,record[offset]!=0);
            if(UiDraw.EndChangeCheck())EditPresentationValue(record,key=>key[offset]=(byte)(value?1:0));
        }
        void PresentationChoice(string label,byte[] record,int offset,string[] names,bool integer=false)
        {
            int current=integer?ChartDocument.I(record,offset):record[offset];
            var labels=current<0||current>=names.Length?names.Concat(new[]{"原值 "+current}).ToArray():names;
            UiDraw.BeginChangeCheck();
            int next=UiLayout.Popup(label,current<0||current>=names.Length?names.Length:current,labels);
            if(UiDraw.EndChangeCheck()&&next<names.Length)
                EditPresentationValue(record,key=>{if(integer)ChartDocument.PutI(key,offset,next);else key[offset]=(byte)next;});
        }
        void PresentationVector(string label,byte[] record,int offset)
        {
            UiDraw.BeginChangeCheck();
            var value=UiLayout.Vector3Field(label,new Vector3(ChartDocument.F(record,offset),ChartDocument.F(record,offset+4),ChartDocument.F(record,offset+8)));
            if(UiDraw.EndChangeCheck())EditPresentationValue(record,key=>{ChartDocument.PutF(key,offset,value.x);ChartDocument.PutF(key,offset+4,value.y);ChartDocument.PutF(key,offset+8,value.z);});
        }
        void PresentationColor(string label,byte[] record,int offset)
        {
            UiDraw.BeginChangeCheck();
            Color32 color=UiLayout.ColorField(label,new Color32(record[offset],record[offset+1],record[offset+2],record[offset+3]));
            if(UiDraw.EndChangeCheck())EditPresentationValue(record,key=>{key[offset]=color.r;key[offset+1]=color.g;key[offset+2]=color.b;key[offset+3]=color.a;});
        }
        byte[] NewPresentationFrame()
        {
            var frame=new byte[presentationStrides[tableKind]];
            int previous=presentationRecords.FindLastIndex(k=>ChartDocument.I(k,0)<=AnimationTime);
            if(previous>=0)frame=(byte[])presentationRecords[previous].Clone();
            else switch(tableKind)
            {
                case 0:ChartDocument.PutF(frame,6,35);ChartDocument.PutF(frame,14,30);frame[30]=1;frame[5]=2;break;
                case 1:for(int i=4;i<20;i++)frame[i]=255;frame[20]=1;break;
                case 2:
                    ChartDocument.PutI(frame,8,1);ChartDocument.PutI(frame,12,36);
                    for(int i=16;i<20;i++)frame[i]=255;
                    ChartDocument.PutF(frame,32,.25f);ChartDocument.PutF(frame,36,4);ChartDocument.PutI(frame,40,64);break;
                case 3:ChartDocument.PutI(frame,4,1);for(int i=8;i<12;i++)frame[i]=255;break;
                case 4:ChartDocument.PutF(frame,4,8);break;
            }
            ChartDocument.PutI(frame,0,AnimationKeyTime);return frame;
        }
        void DrawStageInspector()
        {
            GUILayout.Space(8);
            int kind=UiLayout.Popup("演出",tableKind,presentationNames);
            if(kind!=tableKind)
            {
                tableKind=kind;tableSelection=-1;
                editModels=false;editCamera=kind==0;editSky=kind==1;editRail=kind==4;editEffects=kind==2||kind==3;
                showEventTimeline=true;
            }
            try
            {
                presentationRecords=ChartTables.Read(doc.Sections[presentationSections[tableKind]],presentationStrides[tableKind]);
                presentationPoints=tableKind==1?ChartTables.BackgroundPoints(doc,presentationRecords):null;
            }
            catch(Exception error){UiLayout.HelpBox(error.Message,MessageType.Error);DrawRawSectionInspector();return;}
            if(tableKind==0&&!cameraAdvanced){DrawSimpleCameraInspector();return;}
            if(tableKind==0&&GUILayout.Button("返回简易镜头编辑"))cameraAdvanced=false;
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button(new GUIContent("+","在播放头添加关键帧"),GUILayout.Width(28)))
                    EditPresentation(()=>{var frame=NewPresentationFrame();presentationRecords.Add(frame);tableSelection=presentationRecords.Count-1;
                        if(tableKind==1)presentationPoints.Add(ChartTables.NewBackgroundPoints(frame));});
                using(new UiDraw.DisabledScope(tableSelection<0||tableSelection>=presentationRecords.Count))
                {
                    if(GUILayout.Button("复制帧"))
                        EditPresentation(()=>{var frame=(byte[])presentationRecords[tableSelection].Clone();ChartDocument.PutI(frame,0,AnimationKeyTime);
                            if(tableKind==1)presentationPoints.Add((byte[])presentationPoints[tableSelection].Clone());
                            presentationRecords.Add(frame);tableSelection=presentationRecords.Count-1;});
                    if(GUILayout.Button("删除帧"))
                        EditPresentation(()=>{presentationRecords.RemoveAt(tableSelection);if(tableKind==1)presentationPoints.RemoveAt(tableSelection);
                            tableSelection=Math.Min(tableSelection,presentationRecords.Count-1);});
                }
            }
            presentationScroll=GUILayout.BeginScrollView(presentationScroll,GUILayout.Height(105));
            for(int i=0;i<presentationRecords.Count;i++)
                if(GUILayout.Toggle(tableSelection==i,i+"  "+FormatTime(ChartDocument.I(presentationRecords[i],0)),UiStyles.toolbarButton)!=(tableSelection==i))
                {tableSelection=i;SeekAnimation(ChartDocument.I(presentationRecords[i],0));}
            GUILayout.EndScrollView();
            if(tableSelection>=0&&tableSelection<presentationRecords.Count)
            {
                var frame=presentationRecords[tableSelection];
                PresentationNumber("时间 (ms)",frame,0,true);
                using(new GUILayout.HorizontalScope())
                {
                    if(GUILayout.Button("跳到此帧"))SeekAnimation(ChartDocument.I(frame,0));
                    if(GUILayout.Button("移到播放头"))EditPresentation(()=>ChartDocument.PutI(frame,0,AnimationKeyTime));
                }
                switch(tableKind)
                {
                    case 0:
                        cameraPropertyGroup=UiLayout.Popup("属性栏目",cameraPropertyGroup+1,
                            new[]{"全部","跟随参数","机位","目标","滚转","投影","镜头模式","过渡"})-1;
                        if(cameraPropertyGroup<0||cameraPropertyGroup==5)
                        PresentationChoice("镜头模式",frame,4,new[]{"跟随轨道","固定轨道目标","保持先前镜头","固定轨道机位","固定机位和目标","固定机位","固定目标"});
                        if(cameraPropertyGroup<0||cameraPropertyGroup==6)
                        PresentationChoice("过渡方式",frame,5,new[]{"立即切换","机位和目标插值","轨道参数插值"});
                        if(cameraPropertyGroup<0||cameraPropertyGroup==0)
                        {
                        PresentationNumber("距离",frame,6);PresentationNumber("方位角",frame,10);PresentationNumber("俯仰角",frame,14);
                        PresentationVector("跟随目标偏移",frame,18);
                        }
                        if(cameraPropertyGroup<0||cameraPropertyGroup==4)
                            PresentationChoice("投影方式",frame,30,new[]{"正交","透视"});
                        if(cameraPropertyGroup<0||cameraPropertyGroup==2)PresentationVector("固定目标",frame,31);
                        if(cameraPropertyGroup<0||cameraPropertyGroup==1)PresentationVector("固定机位",frame,43);
                        if(cameraPropertyGroup<0||cameraPropertyGroup==3)
                        PresentationNumber("滚转角",frame,55);
                        if(GUILayout.Button("写入当前预览镜头")&&chartScene?.Camera)
                            EditPresentation(()=>{var captured=chartScene.CameraKey(AnimationTime/1000);Array.Copy(captured,4,frame,4,55);});
                        break;
                    case 1:
                        PresentationColor("左上",frame,4);PresentationColor("右上",frame,8);
                        PresentationColor("左下",frame,12);PresentationColor("右下",frame,16);
                        PresentationChoice("到下一帧",frame,20,new[]{"保持后切换","渐变过渡"});
                        PresentationFlag("节拍变暗",frame,21);
                        var points=presentationPoints[tableSelection];
                        PresentationFlag("九点背景",points,0);
                        if(points[0]!=0)
                        {
                            string[] labels={"中心","上中","下中","左中","右中"};
                            for(int i=0;i<5;i++)PresentationColor(labels[i],points,1+i*4);
                        }
                        break;
                    case 2:
                        PresentationNumber("类型编号",frame,4,true);
                        PresentationChoice("分布",frame,8,new[]{"停止","随机","网格","环形"},true);
                        PresentationNumber("程序编号",frame,12,true);
                        if(GUILayout.Button("选择原版粒子"))
                        {
                            var menu=new UiMenu();
                            foreach(int id in chartScene?.ParticlePrograms??Array.Empty<int>())
                            {
                                if(chartScene!=null&&!chartScene.CanPreviewEffect(id,true))
                                {menu.AddDisabledItem(new GUIContent("程序 "+id+"（暂不支持预览）"));continue;}
                                int captured=id;
                                menu.AddItem(new GUIContent("程序 "+id+" / "+chartScene.EffectFrames(id,true)+" 帧"),ChartDocument.I(frame,12)==id,
                                    ()=>EditPresentation(()=>ChartDocument.PutI(frame,12,captured)));
                            }
                            menu.ShowAsContext();
                        }
                        PresentationColor("颜色",frame,16);PresentationVector("速度",frame,20);
                        PresentationNumber("间隔 (拍)",frame,32);PresentationNumber("寿命 (拍)",frame,36);PresentationNumber("间距",frame,40,true);
                        break;
                    case 3:
                        PresentationChoice("样式",frame,4,new[]{"关闭","弧线","圆环","方向条","脉冲","射线","噪声","几何图形"},true);
                        PresentationColor("颜色",frame,8);break;
                    case 4:PresentationNumber("前方可视 (拍)",frame,4);break;
                }
            }
            GUILayout.Label(presentationRecords.Count+" 个关键帧",UiStyles.miniLabel);
            DrawRawSectionInspector();
        }
        void DrawTimingInspector()
        {
            UiLayout.SectionHeader("音符时间表",UiStyles.Timing);
            if(doc.ExtensionBytes==null)
            {
                timingExtension=false;
                if(GUILayout.Button("启用扩展音符表"))Change(()=>NoteTimingDocument.EnableExtension(doc));
            }
            else timingExtension=UiLayout.Popup("音符来源",timingExtension?1:0,new[]{"主音符表","扩展音符表"})==1;
            NoteTimingDocument timing;
            try{timing=NoteTimingDocument.Read(doc,timingExtension);}
            catch(Exception error){UiLayout.HelpBox(error.Message,MessageType.Error);return;}
            int table=UiLayout.Popup("时间表",timingTable,new[]{"原生时间表 0","提前判定窗口","延后判定窗口","原生时间表 3"});
            if(table!=timingTable){timingTable=table;timingSelection=0;}
            var keys=timing.Tables[timingTable];
            Action<Action> edit=action=>Change(()=>{
                action();
                var selectedKey=timingSelection>=0&&timingSelection<keys.Count?keys[timingSelection]:null;
                keys.Sort((a,b)=>ChartDocument.I(a,0).CompareTo(ChartDocument.I(b,0)));
                timingSelection=selectedKey==null?-1:keys.IndexOf(selectedKey);
                timing.Save(doc,timingExtension);
            });
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("+",GUILayout.Width(28)))edit(()=>{var key=new byte[12];ChartDocument.PutI(key,0,(int)Snap(cursor));ChartDocument.PutF(key,8,.5f);keys.Add(key);timingSelection=keys.Count-1;});
                using(new UiDraw.DisabledScope(keys.Count==0))
                    if(GUILayout.Button("删除帧"))edit(()=>{keys.RemoveAt(Mathf.Clamp(timingSelection,0,keys.Count-1));timingSelection=Math.Min(timingSelection,keys.Count-1);});
            }
            if(keys.Count==0)return;
            timingSelection=Mathf.Clamp(timingSelection,0,keys.Count-1);
            timingSelection=UiLayout.Popup("关键帧",timingSelection,keys.Select(k=>FormatTime(ChartDocument.I(k,0))).ToArray());
            var selectedKey=keys[timingSelection];
            UiDraw.BeginChangeCheck();
            int time=UiLayout.DelayedIntField("时间 (ms)",ChartDocument.I(selectedKey,0));
            int currentMode=ChartDocument.I(selectedKey,4);
            string[] modes=currentMode>=0&&currentMode<3?new[]{"按拍数","按毫秒","下一音符间隔"}:new[]{"按拍数","按毫秒","下一音符间隔","原值 "+currentMode};
            int mode=UiLayout.Popup("单位",currentMode>=0&&currentMode<3?currentMode:3,modes);
            float value=(float)UiLayout.DelayedDoubleField("数值",ChartDocument.F(selectedKey,8));
            if(UiDraw.EndChangeCheck())
                edit(()=>{ChartDocument.PutI(selectedKey,0,Math.Max(0,time));if(mode<3)ChartDocument.PutI(selectedKey,4,mode);ChartDocument.PutF(selectedKey,8,value);});
        }
    }
}
