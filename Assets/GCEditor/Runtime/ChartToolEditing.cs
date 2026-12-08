using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace GCEditor
{
    // Uses the same workspace serializer and native records as the editor; never writes a game file.
    internal static partial class ChartToolEditing
    {
        static readonly JsonSerializer Serializer=JsonSerializer.Create(new JsonSerializerSettings{
            ObjectCreationHandling=ObjectCreationHandling.Replace,Converters={new VectorConverter()}});
        static readonly HashSet<string> NoteFields=new HashSet<string>(typeof(Note).GetFields(BindingFlags.Public|BindingFlags.Instance)
            .Select(f=>f.Name).Where(n=>n!="Id"));
        internal static JObject Capabilities()=>new JObject{
            ["operations"]=new JArray("update_notes","add_notes","delete_notes","replace_rail","generate_rail","patch_chart",
                "edit_models","add_models","delete_models","model_keys","camera_keys","sky_colors",
                "event_keys","timing_keys","chart_settings","rail_speeds","tempo_keys","rail_curve","clear_preview_extensions"),
            ["clear_preview_extensions"]="清除旧工程中的全景/频谱预览扩展；不修改原版天空颜色。无需录制，可撤销。",
            ["rail_curve"]="{kind:'rail_curve',startMs:1000,endMs:5000,function:'sine',amplitude:10,cycles:2,phaseDeg:0,planeUp:[0,1,0],planeDeg:0,segments:128,uniform:true,speedMode:'native'}；function可选 quadratic（默认，bend/curvature）、bezier（control1/control2为两控制点相对三等分点的世界偏移）、sine、cosine、wave（secondaryAmplitude/harmonic）、helix（amplitude/secondaryAmplitude为两个轴半径）、catenary（shape悬链系数）、power（shape指数）。均保持两端位置与时间，按弧长匀速，可uniform:false；原版轨迹节点导出，不新增定义。",
            ["update_notes"]="{kind:'update_notes',ids:['当前音符ID'],fields:{Type:1,Yaw:0,Pitch:0,Movement:{enabled:true,distance:20,durationSeconds:2}}}；或用 range:{startMeasure:12,endMeasure:15} 替代 ids；也支持 startMs/endMs（左闭右开）。range 可加 types:[1,9]、hidden:true 过滤。小节按编辑器每小节4拍、BeatGridOffset、BPM变化计算，编号从1开始。",
            ["delete_notes"]="{kind:'delete_notes',ids:[...]} 或 {kind:'delete_notes',range:{startMeasure:12,endMeasure:15}}",
            ["add_notes"]="{kind:'add_notes',notes:[{Time:1000,Type:1,Appear:4,Duration:1,Color:[255,255,255,255]}]}；支持 update_notes 相同的全部音符字段。",
            ["replace_rail"]="{kind:'replace_rail',points:[{Time:0,Position:[0,0,0],EditorKey:true},{Time:1000,Position:[10,0,0],EditorKey:true}],speedMode:'native'}；替换完整轨迹，保留未修改节点及其元数据。局部形状优先 generate_rail。",
            ["rail_speeds"]="{kind:'rail_speeds',keys:[{timeMs:1000,speed:2}],deleteTimes:[2000],bake:true}；bake按现有轨迹距离重新计算时间；false只修改速度轨。",
            ["tempo_keys"]="{kind:'tempo_keys',keys:[{timeMs:0,bpm:120}],deleteTimes:[],retimeRailBeats:true}；默认遵循RailFollowsBpm，保持轨迹节点拍位重算轨迹时间并切回原生速度；音符毫秒时间不变。false仅修改BPM和小节网格。",
            ["chart_settings"]="{kind:'chart_settings',fields:{Title:'曲名',AudioOffset:0,BeatGridOffset:0,DefaultNoteAppear:4},style:{durationSeconds:120,timing:0,fadeSeconds:1,value:0,visibleBeats:8,pastColor:[255,255,255,255],futureColor:[255,255,255,255]}}；fields可用workspaceFields（文件路径和二进制块除外），按实际快照格式。",
            ["event_keys"]="{kind:'event_keys',table:'visibility|particles|screen',keys:[{timeMs:1000,...}],deleteTimes:[]}；visibility:beats；screen:style(0..7),color(RGBA)；particles:type,distribution(0..3),program,color,velocity:[x,y,z],intervalBeats,lifeBeats,spacing。未传字段保持。",
            ["timing_keys"]="{kind:'timing_keys',extension:false,table:1,keys:[{timeMs:0,mode:0,value:0.5}],deleteTimes:[]}；table=0..3，1提前判定/2延后判定；mode=0拍/1毫秒/2下一音符间隔；0和3保留原生含义，不猜测。扩展表按需启用。",
            ["presentation"]=PresentationCapabilities(),
            ["noteFields"]=new JArray(NoteFields.OrderBy(s=>s)),
            ["extraNoteFields"]=new JArray("Color","Resources","Movement","rawWrites"),
            ["Movement"]=new JObject{["enabled"]="bool",["distance"]="有符号距离",["waitBeats"]="出现后等待拍数",
                ["earlyBeats"]="判定前结束拍数",["mode"]="approach偏移接近/oscillate往返摆动",["oscillations"]="往返次数0..1024，0关闭摆动",
                ["amplitude"]="摆动幅度",["speed"]="单位/秒",["durationSeconds"]="移动秒数，60帧精度；超出可用时段自动增加Appear；不能同时指定speed或waitBeats。隐藏音符无此原生移动时段。长按、摇动、连打、滑动长按、双击长按禁止新设移动，保留原谱已有数据。",
                ["yawDeg"]="世界水平角，0朝世界-Z、90朝+X，与摄像头无关",["pitchDeg"]="世界仰角，-90..90",
                ["railSide"]="inner/outer；按音符位置的轨迹曲率设置起始偏移侧，沿法线移入轨迹；直线使用世界上轴叉乘切线作为内侧",
                ["railOffsetDeg"]="沿轨迹切线旋转法线的角度，默认0；需配合railSide；不可同时指定yawDeg/pitchDeg。结果保存为原生方向，滑动箭头同步。"},
            ["shapes"]=new JArray("circle","ellipse","star","polygon","arc","helix","line"),
            ["generate_rail"]="{kind:'generate_rail',shape:'helix',startMs:18729,endMs:19890,anchorEndpoints:true,turns:3,radiusX:10,speedMode:'native'}；helix 默认连接当前区间两端，半径向两端收拢；保留区间外轨迹和音符时间。segments 可选，planeUp 可指定螺旋朝向。其他形状使用 center、radiusX/radiusY、planeRight/planeUp、rotationDeg。",
            ["noteTypes"]=new JObject{["1"]="单击",["9"]="双击",["2"]="滑动",["3"]="长按",["5"]="连打",
                ["4"]="摇动",["10"]="滑动长按",["15"]="双击长按",["11"]="双向滑动"},
            ["nativeNoteLayout"]=new JObject{
                ["recordBytes"]=99,["timeMs"]="0:int32",["type"]="4:byte",["hidden"]="5:byte",
                ["resourceSlots"]="6..23:int16 big endian",["movementDistance"]="25:float32",
                ["yaw"]="29:float32",["pitch"]="33:float32",["movementEnabled"]="37:byte",
                ["appearBeats"]="39:float32",["movementWaitBeats"]="43:float32",
                ["movementEarlyBeats"]="47:float32",["durationBeats"]="51:float32",
                ["color"]="55..58:RGBA bytes",
                ["oscillations"]="63:int32",["oscillationAmplitude"]="67:float32",
                ["resourceNames"]=new JArray("主体纹理","效果纹理","效果程序","替代程序","保留资源14","持续尾迹纹理","持续尾迹程序","散射模式","保留资源22"),
                ["remainingBytes"]="保留 Raw 中原版字节；按当前原版格式编辑，不假设未知字段含义"},
            ["workspaceFields"]=new JArray(typeof(ChartDocument).GetFields(BindingFlags.Public|BindingFlags.Instance)
                .Where(f=>!f.IsStatic).Select(f=>f.Name).Where(n=>n!="SourcePath"&&n!="SavePath"&&n!="Sky")),
            ["units"]="时间毫秒，长度/提前量拍，角度度；Position 为谱面原生坐标",
            ["recording"]="增加镜头、物体、天空或其他演出关键帧需在编辑器开启录制；修改已有帧无需录制"};

        internal static JArray DescribeNotes(ChartDocument doc)=>new JArray(doc.Notes.Select(n=>{
            var bytes=doc.Record(n);
            return new JObject{["id"]=n.Id,["timeMs"]=n.Time,["measure"]=Math.Floor(doc.Beat(n.Time)/4)+1,
                ["beat"]=doc.Beat(n.Time),["type"]=n.Type,["hidden"]=n.HiddenType,["extension"]=n.Extension,
                ["yaw"]=ChartDocument.F(bytes,29),["pitch"]=ChartDocument.F(bytes,33),
                ["appearBeats"]=n.Appear,["durationBeats"]=n.Duration,
                ["color"]=new JArray(bytes[55],bytes[56],bytes[57],bytes[58]),
                ["resources"]=new JArray(Enumerable.Range(0,9).Select(i=>(short)((bytes[6+i*2]<<8)|bytes[7+i*2]))),
                ["movement"]=new JObject{["enabled"]=bytes[37]!=0,["distance"]=ChartDocument.F(bytes,25),
                    ["waitBeats"]=ChartDocument.F(bytes,43),["earlyBeats"]=ChartDocument.F(bytes,47),
                    ["mode"]=ChartDocument.I(bytes,63)>0?"oscillate":"approach",
                    ["oscillations"]=ChartDocument.I(bytes,63),["amplitude"]=ChartDocument.F(bytes,67),
                    ["durationSeconds"]=NoteMovementTiming.Read(doc,n).Seconds}};
        }));

        internal static double Number(JToken value,string name,double min=-1000000,double max=1000000)
        {
            if(value==null||(value.Type!=JTokenType.Integer&&value.Type!=JTokenType.Float))
                throw new InvalidDataException(name+" 必须是数值。");
            double n=(double)value;
            if(double.IsNaN(n)||double.IsInfinity(n)||n<min||n>max)throw new InvalidDataException(name+" 超出范围。");
            return n;
        }
        static int Integer(JToken value,string name,int min=0,int max=int.MaxValue)
        {
            double n=Number(value,name,min,max);
            if(n!=Math.Truncate(n))throw new InvalidDataException(name+" 必须是整数。");
            return (int)n;
        }
        static JObject Object(JToken value)=>value as JObject??throw new InvalidDataException("需要 JSON 对象。");
        static JArray Array(JToken value)=>value as JArray??throw new InvalidDataException("需要 JSON 数组。");
        static string Text(JToken value)=>value?.Type==JTokenType.String?(string)value:throw new InvalidDataException("需要字符串。");
        static void Fields(JObject value,IEnumerable<string> allowed)
        {
            foreach(var p in value.Properties())if(!allowed.Contains(p.Name))throw new InvalidDataException("不支持字段："+p.Name);
        }
        static Vector3 Vector(JToken value)
        {
            var array=Array(value);if(array.Count!=3)throw new InvalidDataException("坐标需要 [x,y,z]。");
            return new Vector3((float)Number(array[0],"X"),(float)Number(array[1],"Y"),(float)Number(array[2],"Z"));
        }
        internal static ChartDocument Apply(ChartDocument original,JArray operations,bool recording)
        {
            if(operations.Count<1||operations.Count>256)throw new InvalidDataException("每批操作数量为 1–256。");
            var working=ChartDocument.Restore(original.Snapshot());
            foreach(var item in operations)
            {
                var op=Object(item);string kind=Text(op["kind"]);
                if(kind=="sky_keys")throw new InvalidDataException("一代谱面不支持全景/频谱扩展，请使用 sky_colors 编辑原版天空颜色。");
                switch(kind)
                {
                    case "clear_preview_extensions":
                        Fields(op,new[]{"kind"});working.Sky.Frames.Clear();break;
                    case "update_notes":
                    {
                        Fields(op,new[]{"kind","ids","range","fields"});
                        var ids=SelectNotes(working,op);var fields=Object(op["fields"]);
                        foreach(string id in ids)
                        {
                            int index=working.Notes.FindIndex(n=>n.Id==id);
                            if(index<0)throw new InvalidDataException("音符已不存在："+id);
                            working.Notes[index]=PatchNote(working,working.Notes[index],fields);
                        }
                        break;
                    }
                    case "add_notes":
                    {
                        Fields(op,new[]{"kind","notes"});
                        var notes=Array(op["notes"]);
                        if(notes.Count<1||notes.Count>4096)throw new InvalidDataException("每次新增 1–4096 个音符。");
                        foreach(var entry in notes)
                        {
                            var fields=Object(entry);
                            if(fields["Time"]==null)throw new InvalidDataException("新增音符必须指定 Time。");
                            var basis=working.BrushTemplate?.Clone()??new Note{Duration=1};
                            basis.Appear=working.DefaultNoteAppear;
                            if(!NotePlacement.SupportsMovement(basis.Type))
                            {
                                basis.Raw=working.Record(basis);basis.Raw[37]=0;
                                basis.HasMovementDirection=basis.MovementFreePlane=false;
                            }
                            var note=PatchNote(working,basis,fields);note.Id=Guid.NewGuid().ToString("N");
                            working.Notes.Add(note);
                        }
                        break;
                    }
                    case "delete_notes":
                        Fields(op,new[]{"kind","ids","range"});
                        var remove=SelectNotes(working,op);
                        if(remove.Any(id=>!working.Notes.Any(n=>n.Id==id)))throw new InvalidDataException("有音符已不存在。");
                        working.Notes.RemoveAll(n=>remove.Contains(n.Id));
                        break;
                    case "replace_rail":
                    {
                        Fields(op,new[]{"kind","points","speedMode"});
                        var points=Array(op["points"]);
                        if(points.Count<2||points.Count>100000)throw new InvalidDataException("轨迹需要 2–100000 个节点。");
                        working.Rail=points.ToObject<List<RailPoint>>(Serializer);
                        SetSpeedMode(working,op);
                        break;
                    }
                    case "generate_rail":GenerateRail(working,op);break;
                    case "rail_curve":EditRailCurve(working,op);break;
                    case "event_keys":case "timing_keys":case "chart_settings":case "rail_speeds":case "tempo_keys":
                        ApplyEditorOperation(working,op,kind,recording);break;
                    case "patch_chart":
                    {
                        Fields(op,new[]{"kind","fields"});
                        var fields=Object(op["fields"]);
                        Fields(fields,typeof(ChartDocument).GetFields(BindingFlags.Public|BindingFlags.Instance)
                            .Where(f=>!f.IsStatic).Select(f=>f.Name).Where(s=>s!="SourcePath"&&s!="SavePath"&&s!="Sky"));
                        var json=JObject.Parse(working.Snapshot());
                        foreach(var p in fields.Properties())json[p.Name]=p.Value.DeepClone();
                        var patched=ChartDocument.Restore(json.ToString(Formatting.None));
                        Validate(working,patched,recording);
                        working=patched;
                        break;
                    }
                    default:
                        if(!ApplyPresentation(working,op,kind,recording))throw new InvalidDataException("未知操作："+kind);
                        break;
                }
            }
            working.SourcePath=original.SourcePath;working.SavePath=original.SavePath;
            if(working.Notes.Any(n=>n.Extension))NoteTimingDocument.EnableExtension(working);
            working.Length=Math.Max(working.Length,working.Notes.Select(n=>working.NoteEnd(n)+1000).DefaultIfEmpty(1000).Max());
            // Dedicated key operations enforce recording before each insertion. Whole-workspace
            // patches are checked above, before object deletion can change subsequent indices.
            Validate(original,working,true);
            return working;
        }
        static HashSet<string> Ids(JToken token)
        {
            var array=Array(token);if(array.Count<1||array.Count>100000)throw new InvalidDataException("需要非空的音符 ID 列表。");
            var ids=new HashSet<string>(array.Select(Text));
            if(ids.Count!=array.Count)throw new InvalidDataException("音符 ID 不可重复。");
            return ids;
        }
        static HashSet<string> SelectNotes(ChartDocument doc,JObject op)
        {
            if((op["ids"]!=null)==(op["range"]!=null))
                throw new InvalidDataException("音符操作必须指定 ids 或 range，不能同时指定。");
            if(op["ids"]!=null)return Ids(op["ids"]);
            var range=Object(op["range"]);Fields(range,new[]{"startMeasure","endMeasure","startMs","endMs","types","hidden"});
            bool measures=range["startMeasure"]!=null||range["endMeasure"]!=null;
            if(measures&&(range["startMs"]!=null||range["endMs"]!=null))throw new InvalidDataException("不能混用小节和毫秒范围。");
            double start,end;
            if(measures)
            {
                int first=Integer(range["startMeasure"],"startMeasure",1,1000000),
                    last=Integer(range["endMeasure"],"endMeasure",first,1000000);
                start=doc.Time((first-1)*4d);end=doc.Time(last*4d);
            }
            else
            {
                start=Number(range["startMs"],"startMs",0,int.MaxValue);
                end=Number(range["endMs"],"endMs",start,int.MaxValue);
                if(end<=start)throw new InvalidDataException("音符范围结束时间必须晚于开始。");
            }
            var types=range["types"]==null?null:new HashSet<int>(Array(range["types"]).Select(t=>Integer(t,"types",0,15)));
            bool? hidden=range["hidden"]==null?(bool?)null:Boolean(range["hidden"]);
            var ids=new HashSet<string>(doc.Notes.Where(n=>n.Time>=start&&n.Time<end&&
                (types==null||types.Contains(n.Type))&&(!hidden.HasValue||n.HiddenType==hidden.Value)).Select(n=>n.Id));
            if(ids.Count==0)throw new InvalidDataException("指定范围内没有匹配的音符，当前谱面未修改。");
            return ids;
        }
        static Note PatchNote(ChartDocument document,Note source,JObject fields)
        {
            Fields(fields,NoteFields.Concat(new[]{"Color","Resources","Movement","rawWrites"}));
            var json=JObject.FromObject(source,Serializer);
            foreach(var p in fields.Properties().Where(p=>NoteFields.Contains(p.Name)))json[p.Name]=p.Value.DeepClone();
            var note=json.ToObject<Note>(Serializer);note.Id=source.Id;
            bool typeChanged=note.Type!=source.Type;
            if(note.Type<0||note.Type>15)throw new InvalidDataException("一代音符类型必须是 0–15。");
            if(note.Type==7||note.Type==8){note.Type=1;note.Hidden=true;}
            if(typeChanged&&!ChartEditing.CanHideNote(note)&&fields["Hidden"]==null)note.Hidden=false;
            if(typeChanged&&!NotePlacement.SupportsMovement(note.Type))
                note.HasMovementDirection=note.MovementFreePlane=false;
            if(fields["Yaw"]!=null||fields["Pitch"]!=null||source.Type==3&&note.Type==10)
            {
                var original=document.Record(source);
                if(fields["Yaw"]==null)note.Yaw=ChartDocument.F(original,29);
                if(fields["Pitch"]==null)note.Pitch=ChartDocument.F(original,33);
                note.HasMovementDirection=note.MovementFreePlane=false;
                if(source.Type==3&&note.Type==10&&fields["Yaw"]==null)note.Yaw=0;
            }
            if(note.Raw!=null&&note.Raw.Length!=99)throw new InvalidDataException("Raw 必须为 99 字节原生音符记录。");
            note.Raw=document.Record(note);
            if(typeChanged&&fields["Color"]==null&&fields["Raw"]==null)
                NotePalette.Apply(note,(document.DefaultNoteColors??NotePalette.Create())[note.Type]);
            if(fields["Color"]!=null)
            {
                var color=Array(fields["Color"]);if(color.Count!=4)throw new InvalidDataException("Color 需要 RGBA 四个 0–255 整数。");
                for(int i=0;i<4;i++)note.Raw[55+i]=(byte)Integer(color[i],"Color",0,255);
            }
            if(fields["Resources"]!=null)
            {
                var slots=Array(fields["Resources"]);if(slots.Count!=9)throw new InvalidDataException("Resources 需要九个原版资源索引。");
                for(int i=0;i<9;i++)
                {
                    int value=Integer(slots[i],"Resources",short.MinValue,short.MaxValue);
                    note.Raw[6+i*2]=(byte)(value>>8);note.Raw[7+i*2]=(byte)value;
                }
            }
            if(fields["Movement"]!=null)
            {
                var movement=Object(fields["Movement"]);Fields(movement,new[]{"enabled","distance","waitBeats","earlyBeats","speed","durationSeconds",
                    "mode","oscillations","amplitude","yawDeg","pitchDeg","railSide","railOffsetDeg"});
                if(!NotePlacement.SupportsMovement(note.Type)&&movement.Properties().Any(p=>
                    p.Name!="enabled"||p.Value.Type!=JTokenType.Boolean||(bool)p.Value))
                    throw new InvalidDataException("长按、摇动、连打、滑动长按、双击长按不支持新设移动；只能关闭已有移动。");
                if(movement["railSide"]!=null&&(movement["yawDeg"]!=null||movement["pitchDeg"]!=null))
                    throw new InvalidDataException("轨迹内外侧和世界角度不能同时指定。");
                if(movement["railOffsetDeg"]!=null&&movement["railSide"]==null)
                    throw new InvalidDataException("railOffsetDeg 需要指定 railSide。");
                if(movement["yawDeg"]!=null||movement["pitchDeg"]!=null)
                {
                    ChartEditing.WorldMovementAngles(note,out double yaw,out double pitch);
                    ChartEditing.SetWorldMovementAngles(note,
                        movement["yawDeg"]==null?yaw:Number(movement["yawDeg"],"yawDeg",-36000,36000),
                        movement["pitchDeg"]==null?pitch:Number(movement["pitchDeg"],"pitchDeg",-90,90));
                }
                if(movement["durationSeconds"]!=null&&(movement["speed"]!=null||movement["waitBeats"]!=null))
                    throw new InvalidDataException("移动秒数不能同时与 speed 或 waitBeats 指定。");
                if(movement["enabled"]!=null)
                {
                    if(movement["enabled"].Type!=JTokenType.Boolean)throw new InvalidDataException("enabled 必须为开关。");
                    note.Raw[37]=(bool)movement["enabled"]?(note.Raw[37]==0?(byte)1:note.Raw[37]):(byte)0;
                }
                if(movement["mode"]!=null)
                {
                    string mode=Text(movement["mode"]);
                    if(mode!="approach"&&mode!="oscillate")throw new InvalidDataException("移动方式为 approach 或 oscillate。");
                    if(mode=="approach")ChartDocument.PutI(note.Raw,63,0);
                    else
                    {
                        if(ChartDocument.I(note.Raw,63)<=0)ChartDocument.PutI(note.Raw,63,2);
                        if(Math.Abs(ChartDocument.F(note.Raw,67))<.0001)ChartDocument.PutF(note.Raw,67,1);
                    }
                    if(movement["oscillations"]!=null&&(mode=="approach"?Integer(movement["oscillations"],"oscillations",0,1024)!=0:
                        Integer(movement["oscillations"],"oscillations",0,1024)==0))
                        throw new InvalidDataException("移动方式和往返次数冲突。");
                }
                if(movement["oscillations"]!=null)ChartDocument.PutI(note.Raw,63,Integer(movement["oscillations"],"oscillations",0,1024));
                if(movement["amplitude"]!=null)ChartDocument.PutF(note.Raw,67,(float)Number(movement["amplitude"],"amplitude",0,100000));
                foreach(var setting in new[]{("distance",25),("waitBeats",43),("earlyBeats",47)})
                    if(movement[setting.Item1]!=null)ChartDocument.PutF(note.Raw,setting.Item2,
                        (float)Number(movement[setting.Item1],setting.Item1,setting.Item2==25?-100000:0,100000));
                if(movement["railSide"]!=null)
                {
                    string side=Text(movement["railSide"]);
                    if(side!="inner"&&side!="outer")throw new InvalidDataException("railSide 必须为 inner 或 outer。");
                    ChartEditing.SetRailNormalMovement(document,note,side=="inner",
                        movement["railOffsetDeg"]==null?0:Number(movement["railOffsetDeg"],"railOffsetDeg",-36000,36000));
                }
                if(movement["speed"]!=null&&!NoteMovementTiming.SetSpeed(document,note,Number(movement["speed"],"speed",0,100000)))
                    throw new InvalidDataException("该音符没有可用移动时段，无法设置速度。");
                if(movement["durationSeconds"]!=null)
                {
                    double seconds=Number(movement["durationSeconds"],"durationSeconds",1d/60,3600);
                    var window=NoteMovementTiming.Read(document,note);
                    if(!window.Timed)throw new InvalidDataException("位于 "+note.Time+" ms 的音符没有可编辑的移动时段（隐藏类型、持续类音符或未开启移动），不能设置移动秒数。");
                    if(Math.Round(seconds*60)>window.EndFrame)
                        throw new InvalidDataException("位于 "+note.Time+" ms 的音符在曲目起点后没有足够时间容纳 "+
                            seconds+" 秒移动；请缩短移动时长或调整音符时间。当前谱面未修改。");
                    double missing=Math.Round(seconds*60)-(window.EndFrame-window.AppearFrame);
                    if(missing>0)
                    {
                        note.Appear+=missing*1000/60/window.BeatMilliseconds+.01;
                        note.Raw=document.Record(note);
                    }
                    if(!NoteMovementTiming.SetDuration(document,note,seconds)||
                        Math.Abs(NoteMovementTiming.Read(document,note).Seconds-seconds)>1d/60+.00001)
                        throw new InvalidDataException("无法按原版时序设置移动秒数，当前谱面未修改。");
                }
            }
            if(fields["rawWrites"]!=null)
            {
                var writes=Array(fields["rawWrites"]);
                if(writes.Count>128)throw new InvalidDataException("原生字段写入过多。");
                foreach(var item in writes)
                {
                    var write=Object(item);Fields(write,new[]{"offset","type","value"});
                    int offset=Integer(write["offset"],"offset",0,98);
                    string type=Text(write["type"]);byte[] bytes;
                    switch(type)
                    {
                        case "byte":bytes=new[]{(byte)Integer(write["value"],"value",0,255)};break;
                        case "int16be":
                            int n=Integer(write["value"],"value",short.MinValue,short.MaxValue);
                            bytes=new[]{(byte)(n>>8),(byte)n};break;
                        case "int32":bytes=new byte[4];ChartDocument.PutI(bytes,0,Integer(write["value"],"value",int.MinValue,int.MaxValue));break;
                        case "float32":bytes=new byte[4];ChartDocument.PutF(bytes,0,(float)Number(write["value"],"value",-1e20,1e20));break;
                        default:throw new InvalidDataException("原生字段支持 byte、int16be、int32、float32。");
                    }
                    if(offset+bytes.Length>99)throw new InvalidDataException("写入超出原生音符记录。");
                    Buffer.BlockCopy(bytes,0,note.Raw,offset,bytes.Length);
                }
                note.Time=ChartDocument.I(note.Raw,0);note.Type=note.Raw[4];note.Hidden=note.Raw[5]!=0;
                note.Yaw=ChartDocument.F(note.Raw,29);note.Pitch=ChartDocument.F(note.Raw,33);
                note.Appear=ChartDocument.F(note.Raw,39);note.Duration=ChartDocument.F(note.Raw,51);
                note.HasMovementDirection=note.MovementFreePlane=false;
            }
            return note;
        }
        static void SetSpeedMode(ChartDocument doc,JObject op)
        {
            string mode=op["speedMode"]==null?"native":Text(op["speedMode"]);
            if(mode=="native")doc.RailSpeeds.Clear();
            else if(mode=="speedTrack")ChartEditing.BakeRailSpeeds(doc);
            else throw new InvalidDataException("speedMode 为 native（保留时间）或 speedTrack（按速度轨重算时间）。");
        }
        static void EditRailCurve(ChartDocument doc,JObject op)
        {
            Fields(op,new[]{"kind","startMs","endMs","bend","curvature","segments","uniform","speedMode",
                "function","amplitude","cycles","phaseDeg","secondaryAmplitude","harmonic","shape","planeUp","planeDeg","control1","control2"});
            int start=Integer(op["startMs"],"startMs"),end=Integer(op["endMs"],"endMs",start+1);
            int first=doc.Rail.FindIndex(p=>p.Time==start),last=doc.Rail.FindIndex(p=>p.Time==end);
            if(first<0||last<=first)throw new InvalidDataException("曲线两端必须为已有且时间递增的轨迹节点。");
            string function=op["function"]==null?"quadratic":Text(op["function"]);
            if(function!="quadratic")
            {
                var settings=new RailCurveSettings{Function=function};
                if(op["amplitude"]!=null)settings.Amplitude=Number(op["amplitude"],"amplitude",-100000,100000);
                if(op["cycles"]!=null)settings.Cycles=Number(op["cycles"],"cycles",-64,64);
                if(op["phaseDeg"]!=null)settings.PhaseDegrees=Number(op["phaseDeg"],"phaseDeg",-36000,36000);
                if(op["secondaryAmplitude"]!=null)settings.SecondaryAmplitude=Number(op["secondaryAmplitude"],"secondaryAmplitude",-100000,100000);
                if(op["harmonic"]!=null)settings.Harmonic=Number(op["harmonic"],"harmonic",1,16);
                if(op["shape"]!=null)settings.Shape=Number(op["shape"],"shape",.1,8);
                if(op["planeDeg"]!=null)settings.PlaneDegrees=Number(op["planeDeg"],"planeDeg",-36000,36000);
                if(op["planeUp"]!=null)settings.PlaneUp=Vector(op["planeUp"]);
                if(op["control1"]!=null)settings.Control1=Vector(op["control1"]);
                if(op["control2"]!=null)settings.Control2=Vector(op["control2"]);
                if(op["segments"]!=null)settings.Segments=Integer(op["segments"],"segments",8,2048);
                if(op["uniform"]!=null)settings.Uniform=Boolean(op["uniform"]);
                ChartEditing.ParametricRail(doc,first,last,settings);SetSpeedMode(doc,op);return;
            }
            var bend=op["bend"]==null?doc.Rail[first].CurveBend:Vector(op["bend"]);
            if(op["curvature"]!=null)bend=ChartEditing.RailCurvatureBend(doc.Rail[first].Position,doc.Rail[last].Position,bend,
                (float)Number(op["curvature"],"curvature",0,100000));
            var a=doc.Rail[first];var b=doc.Rail[last];
            ChartEditing.CurveRail(doc.Rail,first,last,bend,op["segments"]==null?64:Integer(op["segments"],"segments",2,256));
            if(op["uniform"]==null||Boolean(op["uniform"]))
            {
                last=doc.Rail.IndexOf(b);var distances=new double[last-first+1];
                for(int i=first+1;i<=last;i++)distances[i-first]=distances[i-first-1]+Vector3.Distance(doc.Rail[i-1].Position,doc.Rail[i].Position);
                double total=distances.Last();if(total<.000001)throw new InvalidDataException("曲线没有有效长度。");
                double previous=start;
                for(int i=first+1;i<=last;i++)
                {
                    double time=Math.Round(start+(end-start)*distances[i-first]/total);
                    if(time<=previous)throw new InvalidDataException("曲线采样不足一毫秒，请减少分段。");
                    doc.Rail[i].Time=time;previous=time;
                }
                a.Time=start;b.Time=end;
            }
            SetSpeedMode(doc,op);
        }
        static void GenerateRail(ChartDocument doc,JObject op)
        {
            Fields(op,new[]{"kind","shape","startMs","endMs","center","radiusX","radiusY","rotationDeg",
                "planeRight","planeUp","segments","points","innerRatio","turns","height","sweepDeg","speedMode","anchorEndpoints"});
            string shape=Text(op["shape"]);
            if(!new[]{"circle","ellipse","star","polygon","arc","helix","line"}.Contains(shape))throw new InvalidDataException("不支持该形状。");
            double start=Number(op["startMs"],"startMs",0,int.MaxValue),end=Number(op["endMs"],"endMs",0,int.MaxValue);
            if(end-start<2)throw new InvalidDataException("形状时间范围过短。");
            Vector3 center=op["center"]==null?Vector3.zero:Vector(op["center"]);
            Vector3 right=op["planeRight"]==null?Vector3.right:Vector(op["planeRight"]);
            Vector3 up=op["planeUp"]==null?Vector3.up:Vector(op["planeUp"]);
            if(right.sqrMagnitude<1e-8||up.sqrMagnitude<1e-8||Vector3.Cross(right,up).sqrMagnitude<1e-8)
                throw new InvalidDataException("绘制平面需要两个不平行的方向。");
            right.Normalize();up=(up-right*Vector3.Dot(up,right)).normalized;
            Vector3 normal=Vector3.Cross(right,up).normalized;
            double rx=op["radiusX"]==null?20:Number(op["radiusX"],"radiusX",.001,100000);
            double ry=shape=="circle"?rx:op["radiusY"]==null?rx:Number(op["radiusY"],"radiusY",.001,100000);
            int corners=op["points"]==null?5:Integer(op["points"],"points",3,64);
            int count=shape=="star"?corners*2:shape=="polygon"?corners:shape=="line"?1:
                op["segments"]==null?128:Integer(op["segments"],"segments",8,2048);
            if(end-start<count)throw new InvalidDataException("每段至少需要一毫秒，请延长时间或减少分段。");
            double inner=op["innerRatio"]==null?.4:Number(op["innerRatio"],"innerRatio",.01,.99);
            double turns=op["turns"]==null?1:Number(op["turns"],"turns",-64,64);
            if(Math.Abs(turns)<.01)throw new InvalidDataException("螺旋圈数不能为零。");
            double rotation=(op["rotationDeg"]==null?0:Number(op["rotationDeg"],"rotationDeg",-36000,36000))*Math.PI/180;
            double sweep=(shape=="arc"?(op["sweepDeg"]==null?180:Number(op["sweepDeg"],"sweepDeg",-360,360)):360)*Math.PI/180;
            double height=op["height"]==null?20:Number(op["height"],"height",-100000,100000);
            bool anchored=op["anchorEndpoints"]==null?shape=="helix"&&op["center"]==null:Boolean(op["anchorEndpoints"]);
            if(anchored&&shape!="helix")throw new InvalidDataException("端点连接目前用于螺旋轨迹。");
            Vector3 first=Vector3.zero,last=Vector3.zero;
            if(anchored)
            {
                first=RailPosition(doc,start);last=RailPosition(doc,end);
                Vector3 axis=(last-first).normalized;
                if(axis.sqrMagnitude<1e-8)throw new InvalidDataException("螺旋两端重合，请使用圆形轨迹或选择不同端点。");
                var reference=op["planeUp"]==null?Vector3.up:Vector(op["planeUp"]);
                if(reference.sqrMagnitude<1e-8)throw new InvalidDataException("螺旋朝向不能为空。");
                if(Vector3.Cross(axis,reference).sqrMagnitude<1e-8)
                    reference=Math.Abs(axis.x)<.9f?Vector3.right:Vector3.forward;
                right=Vector3.Cross(axis,reference).normalized;
                up=Vector3.Cross(axis,right).normalized;
                if(op["segments"]==null)count=Math.Min(2048,Math.Max(128,(int)Math.Ceiling(Math.Abs(turns)*48)));
                if(end-start<count)throw new InvalidDataException("时间范围不足，请减少螺旋圈数或分段。");
            }
            var positions=new List<Vector3>();
            for(int i=0;i<=count;i++)
            {
                double t=(double)i/count,angle=rotation+sweep*t*(shape=="helix"?turns:1);
                double radius=shape=="star"&&i%2==1?inner:1;
                Vector3 p=shape=="line"?center+right*(float)(rx*t):center+
                    right*(float)(Math.Cos(angle)*rx*radius)+up*(float)(Math.Sin(angle)*ry*radius);
                if(shape=="helix")p+=normal*(float)(height*t);
                if(anchored)
                {
                    double envelope=Math.Sin(Math.PI*t);
                    p=Vector3.Lerp(first,last,(float)t)+right*(float)(Math.Cos(angle)*rx*envelope)+
                        up*(float)(Math.Sin(angle)*ry*envelope);
                    if(i==0)p=first;else if(i==count)p=last;
                }
                positions.Add(p);
            }
            if(shape!="arc"&&shape!="helix"&&shape!="line")positions[count]=positions[0];
            var distances=new double[positions.Count];
            for(int i=1;i<positions.Count;i++)distances[i]=distances[i-1]+Vector3.Distance(positions[i-1],positions[i]);
            double length=distances.Last();if(length<.000001)throw new InvalidDataException("形状没有有效长度。");
            var generated=new List<RailPoint>();
            for(int i=0;i<positions.Count;i++)
                generated.Add(new RailPoint{Position=positions[i],Time=Math.Round(start+(end-start)*distances[i]/length),
                    EditorKey=shape=="star"||shape=="polygon"||shape=="line"});
            if(generated.Zip(generated.Skip(1),(a,b)=>b.Time<=a.Time).Any(v=>v))
                throw new InvalidDataException("分段时间不足一毫秒，请减少分段。");
            // Keep both sides and all notes in place. The caller explicitly replaces this inclusive interval.
            int valid=0;
            while(valid<doc.Rail.Count)
            {
                var p=doc.Rail[valid];
                if(p.Time<0||double.IsNaN(p.Time)||double.IsInfinity(p.Time)||
                    valid>0&&p.Time<doc.Rail[valid-1].Time||
                    float.IsNaN(p.Position.x)||float.IsInfinity(p.Position.x)||float.IsNaN(p.Position.y)||
                    float.IsInfinity(p.Position.y)||float.IsNaN(p.Position.z)||float.IsInfinity(p.Position.z))break;
                valid++;
            }
            var path=doc.Rail.Take(valid).ToArray();var suffix=doc.Rail.Skip(valid).ToArray();
            doc.Rail=path.Where(p=>p.Time<start).Concat(generated).Concat(path.Where(p=>p.Time>end)).Concat(suffix).ToList();
            ChartEditing.RecoverRailCurves(doc.Rail);
            SetSpeedMode(doc,op);doc.Length=Math.Max(doc.Length,end);
        }
        static Vector3 RailPosition(ChartDocument doc,double time)
        {
            for(int i=0;i<doc.Rail.Count;i++)
            {
                var point=doc.Rail[i];
                if(point.Time<0||double.IsNaN(point.Time)||double.IsInfinity(point.Time)||
                    i>0&&point.Time<doc.Rail[i-1].Time)break;
                if(point.Time==time)return point.Position;
                if(i>0&&doc.Rail[i-1].Time<time&&point.Time>time)
                    return Vector3.Lerp(doc.Rail[i-1].Position,point.Position,
                        (float)((time-doc.Rail[i-1].Time)/(point.Time-doc.Rail[i-1].Time)));
            }
            throw new InvalidDataException("生成区间必须位于已有轨迹范围内，请检查起止毫秒。");
        }
        internal static void Validate(ChartDocument before,ChartDocument after,bool recording)
        {
            ChartExport.Difficulty(after.ExportDifficulty);
            if(after.ExportVariant!=1&&after.ExportVariant!=2)throw new InvalidDataException("谱面版本为 1 或 2。");
            if(!string.IsNullOrEmpty(after.ExportSongId))ChartExport.SongId(after.ExportSongId);
            if(after.Notes.Count>1000000||after.Rail.Count<2||after.Rail.Count>1000000)throw new InvalidDataException("谱面对象数量无效。");
            if(after.Notes.Any(n=>string.IsNullOrEmpty(n.Id))||after.Notes.Select(n=>n.Id).Distinct().Count()!=after.Notes.Count)
                throw new InvalidDataException("音符 ID 缺失或重复。");
            if(!ChartEditing.SlideCapacityFits(after.Notes,ChartEditing.SlideCounts(before.Notes)))
                throw new InvalidDataException("同时最多两个滑动箭头；滑动长按不支持双向。");
            var existing=new HashSet<string>(before.Validate().Where(s=>s.StartsWith("错误")));
            var errors=after.Validate().Where(s=>s.StartsWith("错误")&&!existing.Contains(s)).Take(8).ToArray();
            if(errors.Length>0)throw new InvalidDataException(string.Join("\n",errors));
            bool Original(RailPoint point)=>point.Raw!=null&&before.Rail.Any(p=>p.Raw!=null&&
                p.Raw.SequenceEqual(point.Raw)&&p.Time.Equals(point.Time)&&
                p.Position.x.Equals(point.Position.x)&&p.Position.y.Equals(point.Position.y)&&p.Position.z.Equals(point.Position.z));
            if(after.Rail.Any(p=>p.Time<0&&!Original(p))||
                after.Rail.Zip(after.Rail.Skip(1),(a,b)=>b.Time<a.Time&&!(Original(a)&&Original(b))).Any(v=>v))
                throw new InvalidDataException("轨迹时间必须递增，不能为负。");
            var originals=before.Notes.ToDictionary(n=>n.Id);
            foreach(var note in after.Notes)
            {
                var bytes=after.Record(note);
                if(!NotePlacement.SupportsMovement(note.Type)&&bytes[37]!=0&&
                    (!originals.TryGetValue(note.Id,out var old)||old.Type!=note.Type||before.Record(old)[37]!=bytes[37]))
                    throw new InvalidDataException("持续类音符不支持新设移动，位置 "+note.Time+" ms。");
                foreach(int offset in new[]{25,29,33,39,43,47,51})
                {
                    float value=ChartDocument.F(bytes,offset);
                    if(float.IsNaN(value)||float.IsInfinity(value))throw new InvalidDataException("音符包含无效原生浮点字段。");
                }
            }
            if(!recording)
            {
                foreach(var pair in new[]{(1,8),(4,59),(5,44),(6,12),(8,22)})
                    if(ChartTables.Read(after.Sections[pair.Item1],pair.Item2).Any(k=>
                        !ChartTables.Read(before.Sections[pair.Item1],pair.Item2).Any(p=>ChartDocument.I(p,0)==ChartDocument.I(k,0))))
                        throw new InvalidDataException("请在编辑器开启录制后再新增演出关键帧。");
                var oldStage=StageDocument.Read(before);var newStage=StageDocument.Read(after);
                for(int p=0;p<newStage.Props.Count;p++)
                for(int ch=0;ch<5;ch++)
                    if(newStage.Props[p].Keys[ch].Any(k=>p>=oldStage.Props.Count||
                        !oldStage.Props[p].Keys[ch].Any(b=>ChartDocument.I(b,0)==ChartDocument.I(k,0))))
                        throw new InvalidDataException("请开启录制后再新增物体动画帧。");
                if(after.Sky.Frames.Any(k=>!before.Sky.Frames.Any(b=>b.Time==k.Time)))
                    throw new InvalidDataException("请开启录制后再新增天空帧。");
            }
            // Validate the same serializer used by game export without writing any output.
            after.SerializeChart();after.SerializeExtension();StageDocument.Read(after);
            foreach(var table in new[]{(1,8),(4,59),(5,44),(6,12),(8,22)})
                ChartTables.Read(after.Sections[table.Item1],table.Item2);
            NoteTimingDocument.Read(after);
            if(after.ExtensionBytes!=null)NoteTimingDocument.Read(after,true);
        }
    }
}
