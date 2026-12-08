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
        int skyPoint,skyColorSelection=-1,skyFrameSelection=-1,skyColorLayout=3;
        bool skyAdvanced;
        readonly string[] skyPointNames={"左上","右上","左下","右下","中心","上中","下中","左中","右中"};
        void EnterSkyEdit()
        {
            editEffects=editCamera=editModels=editRail=false;editSky=true;nativeView=0;tab=5;timelineMode=1;showEventTimeline=true;showInspector=true;focusPreview=false;
            var records=ChartTables.Read(doc.Sections[8],22);
            skyColorSelection=records.FindLastIndex(r=>ChartDocument.I(r,0)<=AnimationTime);
            skyFrameSelection=doc.Sky?.Frames.FindLastIndex(f=>f.Time<=AnimationTime)??-1;
        }
        void EditSkyColor(Action<byte[],byte[]> edit)
        {
            if(!modelAutoKey&&(skyColorSelection<0||skyColorSelection>=ChartTables.Read(doc.Sections[8],22).Count))
            {status="录制未开启：请先选择天空颜色关键帧，或添加关键帧。";return;}
            EnableAnimationPreview();animationClock.Playing=false;
            Change(()=>{
                var records=ChartTables.Read(doc.Sections[8],22);
                var points=ChartTables.BackgroundPoints(doc,records);
                if(modelAutoKey)
                {
                    int same=records.FindIndex(k=>ChartDocument.I(k,0)==AnimationKeyTime);
                    if(same<0&&skyColorSelection>=0&&skyColorSelection<records.Count)
                    {
                        var captured=(byte[])records[skyColorSelection].Clone();ChartDocument.PutI(captured,0,AnimationKeyTime);
                        points.Add(ChartTables.NewBackgroundPoints(captured,points[skyColorSelection]));records.Add(captured);same=records.Count-1;
                    }
                    skyColorSelection=same;
                }
                if(skyColorSelection<0||skyColorSelection>=records.Count)
                {
                    var key=new byte[22];ChartDocument.PutI(key,0,AnimationKeyTime);key[20]=1;
                    for(int i=4;i<20;i++)key[i]=255;
                    records.Add(key);points.Add(ChartTables.NewBackgroundPoints(key));skyColorSelection=records.Count-1;
                }
                byte[] selected=records[skyColorSelection];
                edit(selected,points[skyColorSelection]);
                var order=Enumerable.Range(0,records.Count).OrderBy(i=>ChartDocument.I(records[i],0)).ToArray();
                records=order.Select(i=>records[i]).ToList();points=order.Select(i=>points[i]).ToList();
                doc.Sections[8]=ChartTables.Write(records,22);
                ChartTables.WriteExtension(doc,1,points,21);skyColorSelection=records.IndexOf(selected);
            });
        }
        void AddSkyColor()
        {
            EnableAnimationPreview();animationClock.Playing=false;
            Change(()=>{
                var records=ChartTables.Read(doc.Sections[8],22);var points=ChartTables.BackgroundPoints(doc,records);
                int previous=records.FindLastIndex(r=>ChartDocument.I(r,0)<=AnimationTime);
                var key=previous<0?new byte[22]:(byte[])records[previous].Clone();
                if(previous<0){for(int i=4;i<20;i++)key[i]=255;key[20]=1;}
                var extra=ChartTables.NewBackgroundPoints(key,previous<0?null:points[previous]);
                ChartDocument.PutI(key,0,AnimationKeyTime);
                int same=records.FindIndex(r=>ChartDocument.I(r,0)==ChartDocument.I(key,0));
                if(same>=0){skyColorSelection=same;return;}
                records.Add(key);points.Add(extra);
                var order=Enumerable.Range(0,records.Count).OrderBy(i=>ChartDocument.I(records[i],0)).ToArray();
                records=order.Select(i=>records[i]).ToList();points=order.Select(i=>points[i]).ToList();
                doc.Sections[8]=ChartTables.Write(records,22);ChartTables.WriteExtension(doc,1,points,21);
                skyColorSelection=records.IndexOf(key);
            });
        }
        static Color SkyColor(byte[] key,byte[] points,int point)
        {
            byte[] bytes=point<4?key:points;int offset=point<4?4+point*4:1+(point-4)*4;
            return new Color32(bytes[offset],bytes[offset+1],bytes[offset+2],255);
        }
        static void PutSkyColor(byte[] key,byte[] points,int point,Color value)
        {
            Color32 color=value;byte[] bytes=point<4?key:points;int offset=point<4?4+point*4:1+(point-4)*4;
            bytes[offset]=color.r;bytes[offset+1]=color.g;bytes[offset+2]=color.b;bytes[offset+3]=255;
        }
        // Native point order differs from the 3 by 3 editing grid.
        internal static readonly int[][] SkyColumns={new[]{0,7,2},new[]{5,4,6},new[]{1,8,3}};
        internal static readonly int[][] SkyRows={new[]{0,5,1},new[]{7,4,8},new[]{2,6,3}};
        internal static void PutSkyBand(byte[] key,byte[] points,int layout,int band,Color color)
        {
            var indices=layout==0?Enumerable.Range(0,9):layout==1?SkyColumns[band]:SkyRows[band];
            foreach(int i in indices)PutSkyColor(key,points,i,color);
            if(layout!=0)points[0]=1;
        }
        void SkyPreset(int preset)
        {
            EditSkyColor((key,points)=>{
                Color top=preset==0?new Color(.03f,.04f,.07f):preset==1?new Color(.08f,.3f,.55f):new Color(.08f,.08f,.12f);
                Color bottom=preset<2?new Color(.02f,.04f,.08f):new Color(.3f,.08f,.2f);
                for(int i=0;i<9;i++)PutSkyColor(key,points,i,i<2?top:i<4?bottom:Color.Lerp(top,bottom,.5f));
                points[0]=1;key[20]=1;
                if(preset==0)for(int i=0;i<9;i++)PutSkyColor(key,points,i,top);
            });
        }
        internal static void SetSkyColorTransition(List<byte[]> records,int index,bool blend)
        {
            if(index<0||index+1>=records.Count||ChartDocument.I(records[index+1],0)<=ChartDocument.I(records[index],0))
                throw new InvalidOperationException("请选择有后续关键帧的天空颜色帧。");
            records[index][20]=(byte)(blend?1:0);
        }
        void DrawSkyColorTransition(List<byte[]> records)
        {
            int index=skyColorSelection;
            if(index<0||index>=records.Count)return;
            bool hasNext=index+1<records.Count&&ChartDocument.I(records[index+1],0)>ChartDocument.I(records[index],0);
            using(new UiDraw.DisabledScope(!hasNext))
            {
                UiDraw.BeginChangeCheck();
                int mode=UiLayout.Popup("到下一帧",records[index][20]!=0?1:0,new[]{"保持后切换","渐变过渡"});
                if(UiDraw.EndChangeCheck()&&hasNext)
                    Change(()=>{
                        var points=ChartTables.BackgroundPoints(doc,records);
                        SetSkyColorTransition(records,index,mode==1);
                        doc.Sections[8]=ChartTables.Write(records,22);
                        ChartTables.WriteExtension(doc,1,points,21);
                    });
            }
            if(!hasNext)return;
            int start=ChartDocument.I(records[index],0),end=ChartDocument.I(records[index+1],0);
            GUILayout.Label(FormatTime(start)+" → "+FormatTime(end)+"  "+((end-start)/1000d).ToString("0.###")+" 秒",UiStyles.miniLabel);
            var strip=GUILayoutUtility.GetRect(100,16,GUILayout.ExpandWidth(true));
            for(int i=0;i<48;i++)
            {
                float amount=records[index][20]!=0?i/47f:0;
                Color tint=Native.StageColorBackground.NativeBlend((Color32)SkyColor(records[index],null,0),
                    (Color32)SkyColor(records[index+1],null,0),amount);
                tint.a=1;
                UiDraw.DrawRect(new Rect(strip.x+i*strip.width/48,strip.y,strip.width/48+1,strip.height),tint);
            }
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("预览起点"))SeekAnimation(start);
                if(GUILayout.Button("预览中间"))SeekAnimation((start+end)*.5);
                if(GUILayout.Button("预览终点"))SeekAnimation(end);
            }
        }
        void DrawSkyInspector()
        {
            GUILayout.Space(8);
            if(doc.Sky!=null&&doc.Sky.Frames.Count>0)
            {
                UiLayout.HelpBox("此工程含旧版全景/频谱预览扩展，一代谱面不支持。清除后可按原版格式导出。",MessageType.Warning);
                if(GUILayout.Button("清除旧版预览扩展"))Change(()=>doc.Sky.Frames.Clear());
            }
            var records=ChartTables.Read(doc.Sections[8],22);
            UiLayout.SectionHeader("天空颜色",UiStyles.Sky);
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("纯色"))SkyPreset(0);
                if(GUILayout.Button("双色"))SkyPreset(1);
                if(GUILayout.Button("九点渐变"))SkyPreset(2);
            }
            if(GUILayout.Button("在播放头添加关键帧"))AddSkyColor();
            if(records.Count==0){GUILayout.Label("尚无天空颜色关键帧",UiStyles.miniLabel);return;}
            skyColorSelection=Mathf.Clamp(skyColorSelection,0,records.Count-1);
            int choice=UiLayout.Popup("当前帧",skyColorSelection,records.Select(r=>FormatTime(ChartDocument.I(r,0))).ToArray());
            if(choice!=skyColorSelection){skyColorSelection=choice;SeekAnimation(ChartDocument.I(records[choice],0));}
            var key=records[skyColorSelection];var points=ChartTables.BackgroundPoints(doc,records)[skyColorSelection];
            DrawSkyColorTransition(records);
            skyColorLayout=GUILayout.Toolbar(skyColorLayout,new[]{"单色","左中右","上中下","九点"},UiStyles.toolbarButton);
            bool nine=points[0]!=0;
            Rect canvas=GUILayoutUtility.GetRect(150,125,GUILayout.ExpandWidth(true));
            for(int y=0;y<10;y++)for(int x=0;x<18;x++)
            {
                float u=x/17f,v=y/9f;
                Color top=Color.Lerp(SkyColor(key,points,0),SkyColor(key,points,1),u);
                Color bottom=Color.Lerp(SkyColor(key,points,2),SkyColor(key,points,3),u);
                Color value=Color.Lerp(top,bottom,v);
                if(nine)
                {
                    top=u<.5f?Color.Lerp(SkyColor(key,points,0),SkyColor(key,points,5),u*2):
                        Color.Lerp(SkyColor(key,points,5),SkyColor(key,points,1),u*2-1);
                    bottom=u<.5f?Color.Lerp(SkyColor(key,points,2),SkyColor(key,points,6),u*2):
                        Color.Lerp(SkyColor(key,points,6),SkyColor(key,points,3),u*2-1);
                    Color middle=u<.5f?Color.Lerp(SkyColor(key,points,7),SkyColor(key,points,4),u*2):
                        Color.Lerp(SkyColor(key,points,4),SkyColor(key,points,8),u*2-1);
                    value=v<.5f?Color.Lerp(top,middle,v*2):Color.Lerp(middle,bottom,v*2-1);
                }
                UiDraw.DrawRect(new Rect(canvas.x+x*canvas.width/18,canvas.y+y*canvas.height/10,canvas.width/18+1,canvas.height/10+1),value);
            }
            Vector2[] positions={new Vector2(.07f,.1f),new Vector2(.93f,.1f),new Vector2(.07f,.9f),new Vector2(.93f,.9f),
                new Vector2(.5f,.5f),new Vector2(.5f,.1f),new Vector2(.5f,.9f),new Vector2(.07f,.5f),new Vector2(.93f,.5f)};
            if(!nine&&skyPoint>3)skyPoint=0;
            for(int i=0;skyColorLayout==3&&i<(nine?9:4);i++)
            {
                Rect swatch=new Rect(canvas.x+positions[i].x*canvas.width-9,canvas.y+positions[i].y*canvas.height-9,18,18);
                if(GUI.Button(swatch,new GUIContent("",skyPointNames[i])))skyPoint=i;
                UiDraw.DrawRect(new Rect(swatch.x+3,swatch.y+3,12,12),SkyColor(key,points,i));
                if(skyPoint==i)DrawBorder(new Rect(swatch.x-2,swatch.y-2,22,22),Color.cyan,2);
            }
            if(skyColorLayout==3)
            {
                UiDraw.BeginChangeCheck();
                Color next=UiLayout.ColorField(skyPointNames[skyPoint],SkyColor(key,points,skyPoint));
                if(UiDraw.EndChangeCheck())EditSkyColor((k,p)=>PutSkyColor(k,p,skyPoint,next));
            }
            else
            {
                string[] labels=skyColorLayout==0?new[]{"颜色"}:skyColorLayout==1?new[]{"左","中","右"}:new[]{"上","中","下"};
                for(int band=0;band<labels.Length;band++)
                {
                    int index=skyColorLayout==0?4:skyColorLayout==1?SkyColumns[band][1]:SkyRows[band][1];
                    UiDraw.BeginChangeCheck();
                    Color next=UiLayout.ColorField(labels[band],SkyColor(key,points,index));
                    if(UiDraw.EndChangeCheck())
                    {int captured=band;EditSkyColor((k,p)=>PutSkyBand(k,p,skyColorLayout,captured,next));}
                }
            }
            Color color=SkyColor(key,points,skyPoint);
            using(new GUILayout.HorizontalScope())
            {
                if(skyColorLayout==3&&GUILayout.Button("应用到全部色点"))EditSkyColor((k,p)=>{for(int i=0;i<9;i++)PutSkyColor(k,p,i,color);});
                if(GUILayout.Button("上下交换"))EditSkyColor((k,p)=>{
                    Color a=SkyColor(k,p,0),b=SkyColor(k,p,1);
                    PutSkyColor(k,p,0,SkyColor(k,p,2));PutSkyColor(k,p,1,SkyColor(k,p,3));PutSkyColor(k,p,2,a);PutSkyColor(k,p,3,b);
                    Color upper=SkyColor(k,p,5);PutSkyColor(k,p,5,SkyColor(k,p,6));PutSkyColor(k,p,6,upper);
                });
                if(GUILayout.Button("左右交换"))EditSkyColor((k,p)=>{
                    for(int row=0;row<3;row++)
                    {
                        int a=SkyColumns[0][row],b=SkyColumns[2][row];
                        Color left=SkyColor(k,p,a);PutSkyColor(k,p,a,SkyColor(k,p,b));PutSkyColor(k,p,b,left);
                    }
                });
            }
            UiDraw.BeginChangeCheck();
            bool grid=UiLayout.Toggle("九点颜色",nine),
                beat=UiLayout.Toggle("随节拍明暗",key[21]!=0);
            if(UiDraw.EndChangeCheck())EditSkyColor((k,p)=>{p[0]=(byte)(grid?1:0);k[21]=(byte)(beat?1:0);});
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("跳到此帧"))SeekAnimation(ChartDocument.I(key,0));
                if(GUILayout.Button("删除此帧"))Change(()=>{
                    var extra=ChartTables.BackgroundPoints(doc,records);records.RemoveAt(skyColorSelection);extra.RemoveAt(skyColorSelection);
                    doc.Sections[8]=ChartTables.Write(records,22);ChartTables.WriteExtension(doc,1,extra,21);skyColorSelection--;
                });
            }
            GUILayout.Space(8);UiLayout.SectionHeader("原版背景律动",UiStyles.Sky);
            var overlays=ChartTables.Read(doc.Sections[6],12);
            int active=overlays.FindLastIndex(k=>ChartDocument.I(k,0)<=AnimationTime);
            int original=active<0?0:ChartDocument.I(overlays[active],4);
            UiDraw.BeginChangeCheck();
            int kind=UiLayout.Popup("样式",Mathf.Clamp(original,0,7),new[]{"关闭","旋转弧线","扩散圆环","方向律动条","脉冲圆环","放射光线","彩色噪声","几何圆环"});
            Color overlayColor=UiLayout.ColorField("律动颜色",active<0?new Color(.3f,.8f,1,.5f):
                new Color32(overlays[active][8],overlays[active][9],overlays[active][10],overlays[active][11]));
            if(UiDraw.EndChangeCheck()&&(modelAutoKey||active>=0))Change(()=>{
                int time=modelAutoKey?AnimationKeyTime:ChartDocument.I(overlays[active],0);
                int index=overlays.FindIndex(k=>ChartDocument.I(k,0)==time);
                var frame=new byte[12];ChartDocument.PutI(frame,0,time);ChartDocument.PutI(frame,4,kind);
                Color32 c=overlayColor;frame[8]=c.r;frame[9]=c.g;frame[10]=c.b;frame[11]=c.a;
                if(index<0)overlays.Add(frame);else overlays[index]=frame;
                doc.Sections[6]=ChartTables.Write(overlays.OrderBy(k=>ChartDocument.I(k,0)).ToList(),12);
            });
            skyAdvanced=UiLayout.Foldout(skyAdvanced,"精确时间");
            if(skyAdvanced)
            {
                UiDraw.BeginChangeCheck();int time=UiLayout.DelayedIntField("时间 (毫秒)",ChartDocument.I(key,0));
                if(UiDraw.EndChangeCheck())EditSkyColor((k,p)=>ChartDocument.PutI(k,0,Math.Max(0,time)));
            }
        }
        SkyFrame CurrentSkyFrame()
        {
            if(doc.Sky==null)doc.Sky=new SkyEnvironment();
            if(skyFrameSelection>=0&&skyFrameSelection<doc.Sky.Frames.Count)return doc.Sky.Frames[skyFrameSelection];
            return doc.Sky.Sample(AnimationTime);
        }
        void EditSkyExtension(Action<SkyFrame> edit,bool insert=false)
        {
            status="一代谱面不支持旧版天空预览扩展，请编辑原版天空颜色。";
        }
        float SkySlider(string label,float value,float min,float max)
        {
            using(new GUILayout.HorizontalScope())
            {
                GUILayout.Label(label,GUILayout.Width(80));
                float changed=GUILayout.HorizontalSlider(value,min,max);
                GUILayout.Label(changed.ToString("0.00"),UiStyles.miniLabel,GUILayout.Width(38));return changed;
            }
        }
        void DrawSkyExtension()
        {
            UiLayout.HelpBox("全景图与音乐频谱保存在编辑工程中；原游戏不读取这两项扩展。原版天空页可直接导出到一代谱面。",MessageType.Info);
            var frame=CurrentSkyFrame();
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("在播放头添加关键帧")){skyFrameSelection=-1;EditSkyExtension(f=>{},true);}
                using(new UiDraw.DisabledScope(doc.Sky.Frames.Count==0))
                    if(GUILayout.Button("删除",GUILayout.Width(44)))Change(()=>{
                        if(skyFrameSelection>=0&&skyFrameSelection<doc.Sky.Frames.Count)doc.Sky.Frames.RemoveAt(skyFrameSelection);
                        skyFrameSelection=-1;
                    });
            }
            if(doc.Sky.Frames.Count>0)
            {
                int index=UiLayout.Popup("当前帧",skyFrameSelection,doc.Sky.Frames.Select(f=>FormatTime(f.Time)).ToArray());
                if(index!=skyFrameSelection&&index>=0){skyFrameSelection=index;SeekAnimation(doc.Sky.Frames[index].Time);}
            }
            UiLayout.SectionHeader("全景天空",UiStyles.Sky);
            UiDraw.BeginChangeCheck();bool enabled=UiLayout.Toggle("显示全景图",frame.Enabled);
            if(UiDraw.EndChangeCheck())EditSkyExtension(f=>f.Enabled=enabled);
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button(string.IsNullOrEmpty(frame.Panorama)?"选择全景图":Path.GetFileName(frame.Panorama)))
                {
                    DesktopDialogs.Defer(()=>{
                    string path=DesktopDialogs.OpenFilePanelWithFilters("选择全景天空图","",new[]{"图片","png,jpg,jpeg"});
                    if(!string.IsNullOrEmpty(path))EditSkyExtension(f=>{f.Panorama=path;f.Enabled=true;});
                    });
                }
                if(!string.IsNullOrEmpty(frame.Panorama)&&GUILayout.Button("清除",GUILayout.Width(44)))EditSkyExtension(f=>{f.Panorama="";f.Enabled=false;});
            }
            UiDraw.BeginChangeCheck();
            float exposure=SkySlider("亮度",frame.Exposure,0,4),rotation=SkySlider("水平旋转",frame.Rotation,-180,180);
            Color tint=UiLayout.ColorField("天空染色",new Color(frame.Red,frame.Green,frame.Blue,frame.Alpha));
            if(UiDraw.EndChangeCheck())EditSkyExtension(f=>{f.Exposure=exposure;f.Rotation=rotation;f.Red=tint.r;f.Green=tint.g;f.Blue=tint.b;f.Alpha=tint.a;});
            GUILayout.Space(8);UiLayout.SectionHeader("音乐频谱",UiStyles.Effects);
            UiDraw.BeginChangeCheck();
            bool spectrum=UiLayout.Toggle("显示频谱",frame.Spectrum);
            int layout=GUILayout.Toolbar(frame.Layout,new[]{"底部","环形","对称"},UiStyles.toolbarButton);
            float gain=SkySlider("灵敏度",frame.Gain,1,100),height=SkySlider("高度",frame.Height,.02f,1.5f);
            float width=SkySlider(layout==1?"半径":"宽度",layout==1?frame.Radius:frame.Width,.05f,1.5f);
            int bands=UiLayout.IntSlider("频段数量",frame.Bands,16,128);
            Color low=UiLayout.ColorField("底色",new Color(frame.SpectrumRed,frame.SpectrumGreen,frame.SpectrumBlue,frame.SpectrumAlpha));
            Color high=UiLayout.ColorField("顶色",new Color(frame.HighRed,frame.HighGreen,frame.HighBlue,frame.SpectrumAlpha));
            bool blend=UiLayout.Toggle("渐变过渡",frame.Interpolate);
            if(UiDraw.EndChangeCheck())EditSkyExtension(f=>{
                f.Spectrum=spectrum;f.Layout=layout;f.Gain=gain;f.Height=height;
                if(layout==1)f.Radius=width;else f.Width=width;f.Bands=bands;f.Interpolate=blend;
                f.SpectrumRed=low.r;f.SpectrumGreen=low.g;f.SpectrumBlue=low.b;f.SpectrumAlpha=low.a;
                f.HighRed=high.r;f.HighGreen=high.g;f.HighBlue=high.b;
            });
            if(!File.Exists(doc.AudioPath)&&GUILayout.Button("选择音乐"))ChooseAudio();
            GUILayout.Label(music?.Playing==true?"音乐频谱输入中":"播放音乐时显示频谱",UiStyles.miniLabel);
            Rect meter=GUILayoutUtility.GetRect(100,38,GUILayout.ExpandWidth(true));
            UiDraw.DrawRect(meter,new Color(.08f,.09f,.1f));
            if(music!=null)for(int i=0;i<64;i++)
            {
                float value=Mathf.Clamp01(Math.Max(music.Spectrum[i*2],music.Spectrum[i*2+1])*frame.Gain);
                UiDraw.DrawRect(new Rect(meter.x+i*meter.width/64,meter.yMax-value*meter.height,meter.width/64-1,value*meter.height),Color.Lerp(low,high,value));
            }
            UiDraw.BeginChangeCheck();int time=UiLayout.DelayedIntField("帧时间 (毫秒)",frame.Time);
            if(UiDraw.EndChangeCheck())EditSkyExtension(f=>f.Time=Math.Max(0,time));
        }
    }
}
