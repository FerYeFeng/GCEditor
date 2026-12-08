using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace GCEditor
{
    internal static partial class ChartToolEditing
    {
        static readonly string[] ModelChannels={"visible","position","scale","rotation","color"};
        static JObject PresentationCapabilities()=>new JObject{
            ["modelFields"]=new JArray("model","scene","parent","position","rotation","scale","boneRotation","color","wireframe","beatModulation","ignoreEndFade"),
            ["edit_models"]="{kind,indices:[0,1],fields:{position:[x,y,z],color:[r,g,b,a]}}",
            ["add_models"]="{kind,models:[{model:'existing model name',position:[x,y,z],scale:[1,1,1]}]}",
            ["delete_models"]="{kind,indices:[0,1]}",
            ["model_keys"]="{kind,indices:[0],channel:'position|rotation|scale|color|visible',keys:[{timeMs:1000,value:[x,y,z],blend:1,loop:false}],deleteTimes:[2000]}；已有帧可只改 loop/blend，未传值保持。",
            ["camera_keys"]="{kind,keys:[{timeMs:1000,mode:0,blend:1,orbit:[50,0,0],offset:[0,0,0],perspective:true,target:[0,0,0],eye:[0,0,50],roll:0}],deleteTimes:[2000]}",
            ["cameraModes"]=new JArray("0跟随轨道","1固定轨道目标","2保持先前镜头","3固定轨道机位","4固定机位和目标","5固定机位","6固定目标"),
            ["blendModes"]=new JArray("0立即切换","1插值","2轨道参数插值（镜头）/原生模式2（物体）"),
            ["sky_colors"]="{kind,keys:[{timeMs:1000,layout:'solid|columns|rows|points',colors:[[255,0,0,255]],interpolate:true,beat:false}],deleteTimes:[2000]}；solid 1色，columns 左中右3色，rows 上中下3色，points 左上/右上/左下/右下/中心/上中/下中/左中/右中9色。原游戏天空颜色使用此操作。",
            ["skyCompatibility"]="sky_colors 使用一代既有的四点/九点颜色表。全景图/频谱扩展不属于一代谱面，已禁止编辑；旧工程可用 clear_preview_extensions 清除。",
            ["coordinates"]="模型及镜头参数均为谱面原生坐标；物体动画 position/rotation 为相对基础变换的偏移，scale 为倍率；color 为 0..255 RGBA；镜头 orbit 为距离/水平角/俯仰角。",
            ["keyRules"]="新增时间点需 recording=true；已有时间点可直接修改；未传字段保持；deleteTimes 只删除列出的时间。物体 indices 以当前快照为准，批量删除自动倒序。"};

        internal static JObject DescribePresentation(ChartDocument doc)
        {
            var stage=StageDocument.Read(doc);
            var props=new JArray();
            for(int i=0;i<stage.Props.Count;i++)
            {
                var p=stage.Props[i];
                var keys=new JObject();
                for(int ch=0;ch<5;ch++)keys[ModelChannels[ch]]=new JArray(p.Keys[ch].Select(k=>new JObject{
                    ["timeMs"]=ChartDocument.I(k,0),["blend"]=k[5],["loop"]=k[4]!=0,
                    ["value"]=ch==0?(JToken)new JValue(k[6]!=0):ch==4?
                        new JArray(k[6],k[7],k[8],k[9]):JsonVector(ReadVector(k,6))}));
                Color32 color=p.Color;
                props.Add(new JObject{["index"]=i,["model"]=p.Model>=0&&p.Model<stage.Models.Count?stage.Models[p.Model]:"",
                    ["scene"]=p.Scene>=0&&p.Scene<stage.Scenes.Count?stage.Scenes[p.Scene]:"",
                    ["parent"]=p.Parent,["position"]=JsonVector(p.Vector(11)),["rotation"]=JsonVector(p.Vector(35)),
                    ["scale"]=JsonVector(p.Vector(23)),["boneRotation"]=JsonVector(p.Vector(63)),["color"]=new JArray(color.r,color.g,color.b,color.a),
                    ["wireframe"]=p.Header[8]!=0,["beatModulation"]=p.Header[9]!=0,["ignoreEndFade"]=p.Header[10]!=0,
                    ["keys"]=keys});
            }
            var sky=ChartTables.Read(doc.Sections[8],22);var skyPoints=ChartTables.BackgroundPoints(doc,sky);
            var timing=new JArray();
            for(int source=0;source<(doc.ExtensionBytes==null?1:2);source++)
            {
                var tables=NoteTimingDocument.Read(doc,source==1);
                for(int channel=0;channel<4;channel++)
                    timing.Add(new JObject{["extension"]=source==1,["table"]=channel,
                        ["keys"]=new JArray(tables.Tables[channel].Select(k=>new JObject{
                            ["timeMs"]=ChartDocument.I(k,0),["mode"]=ChartDocument.I(k,4),["value"]=ChartDocument.F(k,8)}))});
            }
            int styleAt=doc.Sections[0].Length-25;
            return new JObject{["models"]=new JArray(stage.Models),["scenes"]=new JArray(stage.Scenes),["objects"]=props,
                ["timing"]=timing,
                ["style"]=new JObject{["durationSeconds"]=ChartDocument.F(doc.Sections[0],0),
                    ["timing"]=ChartDocument.F(doc.Sections[0],4),["fadeSeconds"]=ChartDocument.F(doc.Sections[0],8),
                    ["value"]=ChartDocument.F(doc.Sections[0],styleAt),["visibleBeats"]=ChartDocument.F(doc.Sections[0],styleAt+4),
                    ["pastColor"]=ReadColor(doc.Sections[0],styleAt+8),["futureColor"]=ReadColor(doc.Sections[0],styleAt+12)},
                ["events"]=new JObject{
                    ["visibility"]=new JArray(ChartTables.Read(doc.Sections[1],8).Select(k=>new JObject{
                        ["timeMs"]=ChartDocument.I(k,0),["beats"]=ChartDocument.F(k,4)})),
                    ["screen"]=new JArray(ChartTables.Read(doc.Sections[6],12).Select(k=>new JObject{
                        ["timeMs"]=ChartDocument.I(k,0),["style"]=ChartDocument.I(k,4),["color"]=ReadColor(k,8)})),
                    ["particles"]=new JArray(ChartTables.Read(doc.Sections[5],44).Select(k=>new JObject{
                        ["timeMs"]=ChartDocument.I(k,0),["type"]=ChartDocument.I(k,4),["distribution"]=ChartDocument.I(k,8),
                        ["program"]=ChartDocument.I(k,12),["color"]=ReadColor(k,16),["velocity"]=JsonVector(ReadVector(k,20)),
                        ["intervalBeats"]=ChartDocument.F(k,32),["lifeBeats"]=ChartDocument.F(k,36),["spacing"]=ChartDocument.I(k,40)}))},
                ["skyColors"]=new JArray(sky.Select((k,i)=>new JObject{
                    ["timeMs"]=ChartDocument.I(k,0),["interpolate"]=k[20]!=0,["beat"]=k[21]!=0,["ninePoints"]=skyPoints[i][0]!=0,
                    ["colors"]=new JArray(Enumerable.Range(0,9).Select(p=>{
                        var bytes=p<4?k:skyPoints[i];int at=p<4?4+p*4:1+(p-4)*4;
                        return new JArray(bytes[at],bytes[at+1],bytes[at+2],bytes[at+3]);}))})),
                ["camera"]=new JArray(ChartTables.Read(doc.Sections[4],59).Select(k=>new JObject{
                    ["timeMs"]=ChartDocument.I(k,0),["mode"]=k[4],["blend"]=k[5],["orbit"]=JsonVector(ReadVector(k,6)),
                    ["offset"]=JsonVector(ReadVector(k,18)),["perspective"]=k[30]!=0,["target"]=JsonVector(ReadVector(k,31)),
                    ["eye"]=JsonVector(ReadVector(k,43)),["roll"]=ChartDocument.F(k,55)})),
                ["sky"]=JToken.FromObject(doc.Sky,Serializer)};
        }
        static JArray ReadColor(byte[] bytes,int at)=>new JArray(bytes[at],bytes[at+1],bytes[at+2],bytes[at+3]);
        static JArray JsonVector(Vector3 v)=>new JArray(v.x,v.y,v.z);
        static Vector3 ReadVector(byte[] bytes,int at)=>new Vector3(ChartDocument.F(bytes,at),ChartDocument.F(bytes,at+4),ChartDocument.F(bytes,at+8));
        static void WriteVector(byte[] bytes,int at,JToken value)
        {var v=Vector(value);ChartDocument.PutF(bytes,at,v.x);ChartDocument.PutF(bytes,at+4,v.y);ChartDocument.PutF(bytes,at+8,v.z);}
        static bool Boolean(JToken value)
        {if(value?.Type!=JTokenType.Boolean)throw new InvalidDataException("开关必须为 true 或 false。");return (bool)value;}
        static byte[] Rgba(JToken value)
        {
            var a=Array(value);if(a.Count!=4)throw new InvalidDataException("颜色需要四个 0–255 RGBA 整数。");
            return a.Select(x=>(byte)Integer(x,"color",0,255)).ToArray();
        }
        static int[] Indices(JToken value,int count)
        {
            var a=Array(value);
            if(a.Count<1||a.Count>10000)throw new InvalidDataException("请选择 1–10000 个物体。");
            var result=a.Select(v=>Integer(v,"index",0,count-1)).ToArray();
            if(result.Distinct().Count()!=result.Length)throw new InvalidDataException("物体索引不能重复。");
            return result;
        }
        static IEnumerable<int> DeleteTimes(JObject op)=>op["deleteTimes"]==null?Enumerable.Empty<int>():
            Array(op["deleteTimes"]).Select(t=>Integer(t,"deleteTimes"));
        static void ModelFields(StageDocument stage,StageDocument.Prop prop,JObject fields)
        {
            Fields(fields,new[]{"model","scene","parent","position","rotation","scale","boneRotation","color","wireframe","beatModulation","ignoreEndFade"});
            foreach(var f in new[]{("position",11),("scale",23),("rotation",35),("boneRotation",63)})
                if(fields[f.Item1]!=null)prop.Vector(f.Item2,Vector(fields[f.Item1]));
            if(fields["color"]!=null){var c=Rgba(fields["color"]);prop.Color=new Color32(c[0],c[1],c[2],c[3]);}
            foreach(var f in new[]{("wireframe",8),("beatModulation",9),("ignoreEndFade",10)})
                if(fields[f.Item1]!=null)prop.Header[f.Item2]=Boolean(fields[f.Item1])?(byte)1:(byte)0;
            foreach(string name in new[]{"model","scene"})
            {
                if(fields[name]==null)continue;
                string resource=Text(fields[name]);var names=name=="model"?stage.Models:stage.Scenes;
                int index=resource==""?-1:names.FindIndex(n=>n.Equals(resource,StringComparison.OrdinalIgnoreCase));
                if(index<0&&resource!="")throw new InvalidDataException("当前谱面资源表没有："+resource);
                if(name=="model")prop.Model=index;else prop.Scene=index;
            }
            if(fields["parent"]!=null)prop.Parent=Integer(fields["parent"],"parent",-1,stage.Props.Count-1);
        }
        static void CheckModelParents(StageDocument stage)
        {
            for(int i=0;i<stage.Props.Count;i++)
                if(!stage.CanParent(i,stage.Props[i].Parent))throw new InvalidDataException("物体分组不能循环引用。");
        }
        static void RequireKey(bool exists,bool recording)
        {if(!exists&&!recording)throw new InvalidDataException("新增动画关键帧需要开启录制；修改已有帧不需要。");}
        static void ApplyEditorOperation(ChartDocument doc,JObject op,string kind,bool recording)
        {
            if(kind=="chart_settings")
            {
                Fields(op,new[]{"kind","fields","style"});
                if(op["fields"]!=null)
                {
                    var fields=Object(op["fields"]);
                    Fields(fields,typeof(ChartDocument).GetFields().Where(f=>!f.IsStatic&&
                        f.FieldType!=typeof(byte[])&&f.FieldType!=typeof(byte[][])&&
                        f.Name!="SourcePath"&&f.Name!="SavePath"&&f.Name!="ImportedAssets"&&f.Name!="Sky").Select(f=>f.Name));
                    var snapshot=JObject.Parse(doc.Snapshot());
                    foreach(var p in fields.Properties())snapshot[p.Name]=p.Value.DeepClone();
                    var replacement=ChartDocument.Restore(snapshot.ToString());
                    Validate(doc,replacement,recording);
                    foreach(var p in fields.Properties())typeof(ChartDocument).GetField(p.Name).SetValue(doc,
                        typeof(ChartDocument).GetField(p.Name).GetValue(replacement));
                }
                if(op["style"]!=null)
                {
                    var style=Object(op["style"]);
                    Fields(style,new[]{"durationSeconds","timing","fadeSeconds","value","visibleBeats","pastColor","futureColor"});
                    var bytes=doc.Sections[0];int at=bytes.Length-25;
                    foreach(var f in new[]{("durationSeconds",0),("timing",4),("fadeSeconds",8),("value",at),("visibleBeats",at+4)})
                        if(style[f.Item1]!=null)ChartDocument.PutF(bytes,f.Item2,(float)Number(style[f.Item1],f.Item1,0,1000000));
                    foreach(var f in new[]{("pastColor",at+8),("futureColor",at+12)})
                        if(style[f.Item1]!=null)Buffer.BlockCopy(Rgba(style[f.Item1]),0,bytes,f.Item2,4);
                }
                return;
            }
            if(kind=="tempo_keys"||kind=="rail_speeds")
            {
                Fields(op,kind=="tempo_keys"?new[]{"kind","keys","deleteTimes","retimeRailBeats"}:new[]{"kind","keys","deleteTimes","bake"});
                var previousTempos=doc.Tempos.Select(t=>t.Clone()).ToArray();
                var remove=new HashSet<int>(DeleteTimes(op));
                if(kind=="tempo_keys")doc.Tempos.RemoveAll(k=>remove.Contains((int)k.Time));
                else doc.RailSpeeds.RemoveAll(k=>remove.Contains(k.Time));
                foreach(var value in op["keys"]==null?new JArray():Array(op["keys"]))
                {
                    var key=Object(value);string field=kind=="tempo_keys"?"bpm":"speed";
                    Fields(key,new[]{"timeMs",field});int time=Integer(key["timeMs"],"timeMs");
                    double n=Number(key[field],field,.0001,100000);
                    if(kind=="tempo_keys")
                    {doc.Tempos.RemoveAll(k=>k.Time==time);doc.Tempos.Add(new Tempo{Time=time,Bpm=n});}
                    else
                    {doc.RailSpeeds.RemoveAll(k=>k.Time==time);doc.RailSpeeds.Add(new RailSpeedPoint{Time=time,Speed=n});}
                }
                if(kind=="tempo_keys")
                {
                    doc.Tempos=doc.Tempos.OrderBy(k=>k.Time).ToList();
                    if(doc.Tempos.Count==0||doc.Tempos[0].Time!=0)throw new InvalidDataException("BPM表必须保留0毫秒的初始速度。");
                    if(op["retimeRailBeats"]==null?doc.RailFollowsBpm:Boolean(op["retimeRailBeats"]))
                        ChartEditing.RetimeRailForTempo(doc,previousTempos);
                }
                else
                {doc.RailSpeeds=doc.RailSpeeds.OrderBy(k=>k.Time).ToList();if(op["bake"]!=null&&Boolean(op["bake"]))ChartEditing.BakeRailSpeeds(doc);}
                return;
            }
            bool isTiming=kind=="timing_keys",extension=isTiming&&op["extension"]!=null&&Boolean(op["extension"]);
            Fields(op,isTiming?new[]{"kind","extension","table","keys","deleteTimes"}:new[]{"kind","table","keys","deleteTimes"});
            int channel=isTiming?Integer(op["table"],"table",0,3):-1;
            string table=isTiming?"":Text(op["table"]);
            int section=table=="visibility"?1:table=="particles"?5:table=="screen"?6:-1;
            if(!isTiming&&section<0)throw new InvalidDataException("未知事件表："+table);
            int stride=isTiming?12:section==1?8:section==5?44:12;
            if(extension)NoteTimingDocument.EnableExtension(doc);
            var timing=isTiming?NoteTimingDocument.Read(doc,extension):null;
            var frames=isTiming?timing.Tables[channel]:ChartTables.Read(doc.Sections[section],stride);
            var deleted=new HashSet<int>(DeleteTimes(op));frames.RemoveAll(k=>deleted.Contains(ChartDocument.I(k,0)));
            foreach(var value in op["keys"]==null?new JArray():Array(op["keys"]))
            {
                var key=Object(value);
                Fields(key,isTiming?new[]{"timeMs","mode","value"}:section==1?new[]{"timeMs","beats"}:
                    section==6?new[]{"timeMs","style","color"}:new[]{"timeMs","type","distribution","program","color","velocity","intervalBeats","lifeBeats","spacing"});
                int time=Integer(key["timeMs"],"timeMs"),index=frames.FindIndex(k=>ChartDocument.I(k,0)==time);
                RequireKey(index>=0,recording);
                var previous=index>=0?frames[index]:frames.OrderBy(k=>ChartDocument.I(k,0)).LastOrDefault(k=>ChartDocument.I(k,0)<time);
                byte[] bytes=previous==null?new byte[stride]:(byte[])previous.Clone();
                if(previous==null)
                {
                    if(isTiming)ChartDocument.PutF(bytes,8,.5f);
                    else if(section==1)ChartDocument.PutF(bytes,4,8);
                    else if(section==6)for(int c=8;c<12;c++)bytes[c]=255;
                    else
                    {
                        ChartDocument.PutI(bytes,8,1);ChartDocument.PutI(bytes,12,36);
                        for(int c=16;c<20;c++)bytes[c]=255;
                        ChartDocument.PutF(bytes,32,.25f);ChartDocument.PutF(bytes,36,4);ChartDocument.PutI(bytes,40,64);
                    }
                }
                ChartDocument.PutI(bytes,0,time);
                if(isTiming)
                {
                    if(key["mode"]!=null)ChartDocument.PutI(bytes,4,Integer(key["mode"],"mode",0,2));
                    if(key["value"]!=null)ChartDocument.PutF(bytes,8,(float)Number(key["value"],"value",0,1000000));
                }
                else if(section==1)
                {if(key["beats"]!=null)ChartDocument.PutF(bytes,4,(float)Number(key["beats"],"beats",0,1024));}
                else if(section==6)
                {
                    if(key["style"]!=null)ChartDocument.PutI(bytes,4,Integer(key["style"],"style",0,7));
                    if(key["color"]!=null)Buffer.BlockCopy(Rgba(key["color"]),0,bytes,8,4);
                }
                else
                {
                    foreach(var f in new[]{("type",4),("distribution",8),("program",12),("spacing",40)})
                        if(key[f.Item1]!=null)ChartDocument.PutI(bytes,f.Item2,Integer(key[f.Item1],f.Item1,0,f.Item1=="distribution"?3:int.MaxValue));
                    foreach(var f in new[]{("intervalBeats",32),("lifeBeats",36)})
                        if(key[f.Item1]!=null)ChartDocument.PutF(bytes,f.Item2,(float)Number(key[f.Item1],f.Item1,0,1000000));
                    if(key["velocity"]!=null)WriteVector(bytes,20,key["velocity"]);
                    if(key["color"]!=null)Buffer.BlockCopy(Rgba(key["color"]),0,bytes,16,4);
                }
                if(index>=0)frames[index]=bytes;else frames.Add(bytes);
            }
            frames.Sort((a,b)=>ChartDocument.I(a,0).CompareTo(ChartDocument.I(b,0)));
            if(isTiming)timing.Save(doc,extension);else doc.Sections[section]=ChartTables.Write(frames,stride);
        }
        static bool ApplyPresentation(ChartDocument doc,JObject op,string kind,bool recording)
        {
            if(kind=="edit_models"||kind=="add_models"||kind=="delete_models"||kind=="model_keys")
            {
                bool parenting=kind=="edit_models"&&op["fields"] is JObject fields&&fields["parent"]!=null||
                    kind=="add_models"&&op["models"] is JArray entries&&entries.OfType<JObject>().Any(e=>e["parent"]!=null);
                if(parenting)ChartTables.EnsureDirectory(doc);
                var stage=StageDocument.Read(doc);
                if(kind=="add_models")
                {
                    Fields(op,new[]{"kind","models"});var models=Array(op["models"]);
                    if(models.Count<1||models.Count>4096)throw new InvalidDataException("每批新增 1–4096 个物体。");
                    foreach(var value in models)
                    {
                        var prop=new StageDocument.Prop{Model=-1,Scene=-1,Color=Color.white};prop.Vector(23,Vector3.one);
                        ModelFields(stage,prop,Object(value));stage.Props.Add(prop);
                    }
                }
                else
                {
                    int[] indices=Indices(op["indices"],stage.Props.Count);
                    if(kind=="delete_models")
                    {Fields(op,new[]{"kind","indices"});foreach(int i in indices.OrderByDescending(v=>v))stage.Remove(i);}
                    else if(kind=="edit_models")
                    {Fields(op,new[]{"kind","indices","fields"});foreach(int i in indices)ModelFields(stage,stage.Props[i],Object(op["fields"]));}
                    else
                    {
                        Fields(op,new[]{"kind","indices","channel","keys","deleteTimes"});
                        int channel=System.Array.IndexOf(ModelChannels,Text(op["channel"]));
                        if(channel<0)throw new InvalidDataException("未知物体动画通道。");
                        foreach(int i in indices)
                        {
                            var p=stage.Props[i];var times=new HashSet<int>(DeleteTimes(op));
                            p.Keys[channel].RemoveAll(k=>times.Contains(ChartDocument.I(k,0)));
                            foreach(var value in op["keys"]==null?new JArray():Array(op["keys"]))
                            {
                                var key=Object(value);Fields(key,new[]{"timeMs","value","blend","loop"});
                                int time=Integer(key["timeMs"],"timeMs");
                                var previous=p.Keys[channel].FirstOrDefault(k=>ChartDocument.I(k,0)==time);
                                RequireKey(previous!=null,recording);
                                byte[] bytes=previous==null?StageDocument.Key(channel,time,p):(byte[])previous.Clone();
                                if(previous==null&&key["value"]==null)throw new InvalidDataException("新增物体动画帧需要 value。");
                                if(key["value"]!=null)
                                {
                                    if(channel==0)bytes[6]=Boolean(key["value"])?(byte)1:(byte)0;
                                    else if(channel==4)Buffer.BlockCopy(Rgba(key["value"]),0,bytes,6,4);
                                    else WriteVector(bytes,6,key["value"]);
                                }
                                if(key["loop"]!=null)bytes[4]=Boolean(key["loop"])?(byte)1:(byte)0;
                                if(key["blend"]!=null)bytes[5]=(byte)Integer(key["blend"],"blend",0,2);
                                StageDocument.UpsertKey(p,channel,bytes);
                                // Upsert preserves existing interpolation; explicit AI changes override it.
                                var written=p.Keys[channel].First(k=>ChartDocument.I(k,0)==time);
                                if(key["blend"]!=null)written[5]=bytes[5];
                                if(key["loop"]!=null)written[4]=bytes[4];
                            }
                        }
                    }
                }
                CheckModelParents(stage);stage.Save(doc);return true;
            }
            if(kind=="camera_keys")
            {
                Fields(op,new[]{"kind","keys","deleteTimes"});
                var frames=ChartTables.Read(doc.Sections[4],59);var remove=new HashSet<int>(DeleteTimes(op));
                frames.RemoveAll(k=>remove.Contains(ChartDocument.I(k,0)));
                foreach(var value in op["keys"]==null?new JArray():Array(op["keys"]))
                {
                    var key=Object(value);Fields(key,new[]{"timeMs","mode","blend","orbit","offset","perspective","target","eye","roll"});
                    int time=Integer(key["timeMs"],"timeMs");
                    var previous=frames.FirstOrDefault(k=>ChartDocument.I(k,0)==time);
                    RequireKey(previous!=null,recording);
                    var basis=previous??frames.LastOrDefault(k=>ChartDocument.I(k,0)<time);
                    byte[] bytes=basis==null?new byte[59]:(byte[])basis.Clone();
                    if(basis==null){ChartDocument.PutF(bytes,6,50);bytes[30]=1;bytes[5]=1;}
                    foreach(var f in new[]{("orbit",6),("offset",18),("target",31),("eye",43)})
                        if(key[f.Item1]!=null)WriteVector(bytes,f.Item2,key[f.Item1]);
                    if(ChartDocument.F(bytes,6)<=0)throw new InvalidDataException("镜头距离必须大于零。");
                    if(key["mode"]!=null)bytes[4]=(byte)Integer(key["mode"],"mode",0,6);
                    if(key["blend"]!=null)bytes[5]=(byte)Integer(key["blend"],"blend",0,2);
                    if(key["perspective"]!=null)bytes[30]=Boolean(key["perspective"])?(byte)1:(byte)0;
                    if(key["roll"]!=null)ChartDocument.PutF(bytes,55,(float)Number(key["roll"],"roll"));
                    CameraEditing.Upsert(frames,bytes,time);
                }
                doc.Sections[4]=ChartTables.Write(frames,59);return true;
            }
            if(kind=="sky_colors")
            {
                Fields(op,new[]{"kind","keys","deleteTimes"});
                var frames=ChartTables.Read(doc.Sections[8],22);var points=ChartTables.BackgroundPoints(doc,frames);
                var remove=new HashSet<int>(DeleteTimes(op));
                for(int i=frames.Count-1;i>=0;i--)
                    if(remove.Contains(ChartDocument.I(frames[i],0))){frames.RemoveAt(i);points.RemoveAt(i);}
                foreach(var value in op["keys"]==null?new JArray():Array(op["keys"]))
                {
                    var key=Object(value);Fields(key,new[]{"timeMs","layout","colors","interpolate","beat"});
                    int time=Integer(key["timeMs"],"timeMs"),index=frames.FindIndex(k=>ChartDocument.I(k,0)==time);
                    RequireKey(index>=0,recording);
                    if(index<0)
                    {
                        int previous=frames.FindLastIndex(k=>ChartDocument.I(k,0)<time);
                        var frame=previous<0?new byte[22]:(byte[])frames[previous].Clone();
                        if(previous<0){for(int p=4;p<20;p++)frame[p]=255;frame[20]=1;}
                        ChartDocument.PutI(frame,0,time);frames.Add(frame);
                        points.Add(ChartTables.NewBackgroundPoints(frame,previous<0?null:points[previous]));
                        index=frames.Count-1;
                    }
                    var target=frames[index];var extra=points[index];
                    if(key["colors"]!=null)
                    {
                        string layout=key["layout"]==null?"solid":Text(key["layout"]);var colors=Array(key["colors"]);
                        int expected=layout=="solid"?1:layout=="columns"||layout=="rows"?3:layout=="points"?9:0;
                        if(expected==0||colors.Count!=expected)throw new InvalidDataException("天空排列与颜色数量不符。");
                        for(int band=0;band<colors.Count;band++)
                        {
                            var rgba=Rgba(colors[band]);
                            var indices=layout=="solid"?Enumerable.Range(0,9):layout=="columns"?GCEditorScene.SkyColumns[band]:
                                layout=="rows"?GCEditorScene.SkyRows[band]:new[]{band};
                            foreach(int p in indices)
                            {var bytes=p<4?target:extra;int at=p<4?4+p*4:1+(p-4)*4;Buffer.BlockCopy(rgba,0,bytes,at,4);}
                        }
                        if(layout!="solid")extra[0]=1;
                    }
                    if(key["interpolate"]!=null)target[20]=Boolean(key["interpolate"])?(byte)1:(byte)0;
                    if(key["beat"]!=null)target[21]=Boolean(key["beat"])?(byte)1:(byte)0;
                }
                var order=Enumerable.Range(0,frames.Count).OrderBy(i=>ChartDocument.I(frames[i],0)).ToArray();
                doc.Sections[8]=ChartTables.Write(order.Select(i=>frames[i]).ToList(),22);
                ChartTables.WriteExtension(doc,1,order.Select(i=>points[i]).ToList(),21);return true;
            }
            if(kind=="sky_keys")
            {
                Fields(op,new[]{"kind","keys","deleteTimes"});
                var remove=new HashSet<int>(DeleteTimes(op));doc.Sky.Frames.RemoveAll(k=>remove.Contains(k.Time));
                foreach(var value in op["keys"]==null?new JArray():Array(op["keys"]))
                {
                    var key=Object(value);
                    Fields(key,typeof(SkyFrame).GetFields().Select(f=>f.Name).Where(n=>n!="Id"));
                    int time=Integer(key["Time"],"Time");
                    var previous=doc.Sky.Frames.FirstOrDefault(k=>k.Time==time);RequireKey(previous!=null,recording);
                    var json=JObject.FromObject(previous??new SkyFrame(),Serializer);
                    foreach(var field in key.Properties())json[field.Name]=field.Value;
                    foreach(var field in typeof(SkyFrame).GetFields())
                    {
                        if(field.FieldType==typeof(float))
                            Number(json[field.Name],field.Name,-1000000,1000000);
                        else if(field.FieldType==typeof(bool))Boolean(json[field.Name]);
                    }
                    Integer(json["Layout"],"Layout",0,2);
                    Integer(json["Bands"],"Bands",1,512);
                    var next=json.ToObject<SkyFrame>(Serializer);
                    if(previous!=null)doc.Sky.Frames.Remove(previous);
                    doc.Sky.Frames.Add(next);
                }
                doc.Sky.Frames=doc.Sky.Frames.OrderBy(f=>f.Time).ToList();return true;
            }
            return false;
        }
    }
}
