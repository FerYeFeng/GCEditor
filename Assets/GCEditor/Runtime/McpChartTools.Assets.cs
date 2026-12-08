using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace GCEditor
{
    internal sealed partial class McpChartTools
    {
        internal Func<string[]> ModelCatalog;
        internal Func<string,byte[]> ModelResource;
        internal Func<string,JArray> VisualCatalog;
        static readonly string[] AssetActions={"import_model","import_image","reuse_model","convert_models",
            "duplicate_models","copy_animation","scene_names","export_mesh","export_assets"};
        static readonly string[] AnimationChannels={"visible","position","scale","rotation","color"};
        static void AddAssetTools(Action<string,string,JObject,bool> add)
        {
            add("scene_catalog","查询可复用模型、音符贴图、特效程序和粒子程序目录。模型包含当前资源库、资源目录和已导入模型，返回资源名称及物体索引；用 scene_assets/reuse_model 后 gc_add_models 可反复摆放。",
                Schema(new JObject{["category"]=new JObject{["type"]="string",["enum"]=new JArray("models","note_textures","effect_programs","particle_programs")},
                    ["search"]=Property("string","模型按名称包含匹配。"),
                    ["offset"]=Property("integer","起点，默认0。"),["limit"]=Property("integer","每页1～200，默认100。")}),true);
            add("scene_assets","模型与场景资源操作。import_model 导入 OBJ/TUMO 及贴图；import_image 按指定颜色提取图片为平面模型；reuse_model 复用模型库；"+
                "前三项默认创建物体，place:false 仅入库，fields 使用 chart_info.presentation.modelFields（原生坐标、RGBA 0..255）。"+
                "convert_models 将物体变成网格/轮廓，保留动画和时间。duplicate_models 复制物体及子层级/动画，offset 为基础位置偏移。"+
                "copy_animation 从 sourceIndex 复制通道到 indices，offsetMs 为时间偏移，replace 默认false合并；增加任何动画帧必须开启录制。"+
                "scene_names 管理原生场景名表，sceneAction:add/rename/delete；rename/delete 指定 sceneIndex，add/rename 指定 name。"+
                "export_mesh/export_assets 导出所选模型为OBJ/原生模型及贴图。文档修改均可撤销，导出文件不参与撤销。",
                Schema(Guarded(new JObject{
                    ["action"]=new JObject{["type"]="string",["enum"]=new JArray(AssetActions)},
                    ["path"]=Property("string","导入文件绝对路径；导出时为目录绝对路径。"),
                    ["name"]=Property("string","reuse_model 的模型库资源名，不含后缀。"),
                    ["place"]=Property("boolean","导入/复用时创建物体，默认true。"),
                    ["fields"]=Property("object","摆放的基础变换、颜色、父级、骨骼旋转等；model 由导入结果决定。"),
                    ["indices"]=new JObject{["type"]="array",["items"]=new JObject{["type"]="integer"},["minItems"]=1,["maxItems"]=4096},
                    ["structural"]=Property("boolean","convert_models:true轮廓，false全部网格边，默认false。"),
                    ["angle"]=Property("number","轮廓折角阈值，0～180度，默认25。"),
                    ["includeChildren"]=Property("boolean","复制子层级，默认true；子物体随新父级移动。"),
                    ["offset"]=new JObject{["type"]="array",["items"]=new JObject{["type"]="number"},["minItems"]=3,["maxItems"]=3},
                    ["sourceIndex"]=Property("integer","copy_animation 源物体索引。"),
                    ["sceneAction"]=new JObject{["type"]="string",["enum"]=new JArray("add","rename","delete")},
                    ["sceneIndex"]=Property("integer","原生场景名表索引，查询 chart_query/resources。"),
                    ["channels"]=new JObject{["type"]="array",["items"]=new JObject{["type"]="string",
                        ["enum"]=new JArray(AnimationChannels)},["description"]="动画通道，默认全部。"},
                    ["offsetMs"]=Property("integer","复制动画的时间偏移，不能使关键帧时间为负。"),
                    ["replace"]=Property("boolean","先清空目标所选通道，默认false。"),
                    ["color"]=new JObject{["type"]="array",["items"]=new JObject{["type"]="integer"},["minItems"]=4,["maxItems"]=4,
                        ["description"]="图片提取目标色 RGBA 0..255，必填。"},
                    ["tolerance"]=Property("number","图片取色容差0～0.5，默认0.12。"),
                    ["resolution"]=Property("integer","图片提取采样上限64～512，默认256。"),
                    ["worldWidth"]=Property("number","图片转模型宽度，默认20。"),
                    ["overwrite"]=Property("boolean","允许覆盖导出文件，默认false。")
                }),"documentId","expectedRevision","action"),false);
        }
        static string ResourceName(string name)
        {
            if(string.IsNullOrWhiteSpace(name)||name!=Path.GetFileName(name)||name=="."||name==".."||
                name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
                throw new InvalidDataException("模型资源名称必须是文件名，不能包含目录。");
            return name;
        }
        byte[] ReadAsset(ChartDocument doc,string name)
        {
            ResourceName(name);
            if(doc.ImportedAssets.TryGetValue(name,out var bytes))return bytes;
            if(ModelResource==null)throw new FileNotFoundException("找不到模型资源："+name);
            return ModelResource(name)??throw new FileNotFoundException("找不到模型资源："+name);
        }
        JToken AssetCatalog(ChartDocument doc,JObject args)
        {
            int offset=AssetInteger(args,"offset",0,0,1000000),limit=AssetInteger(args,"limit",100,1,200);
            string search=args["search"]==null?"":AssetText(args,"search");
            string category=args["category"]==null?"models":AssetText(args,"category");
            if(category!="models")
            {
                if(!new[]{"note_textures","effect_programs","particle_programs"}.Contains(category))
                    throw new InvalidDataException("未知资源目录类别。");
                if(args["search"]!=null)throw new InvalidDataException("search 仅用于模型名称。");
                var entries=VisualCatalog?.Invoke(category)??throw new InvalidOperationException("预览资源目录尚未就绪。");
                return new JObject{["state"]=State(),["total"]=entries.Count,["offset"]=offset,
                    ["items"]=new JArray(entries.Skip(offset).Take(limit)),
                    ["nextOffset"]=offset+limit<entries.Count?(JToken)(offset+limit):JValue.CreateNull()};
            }
            var stage=StageDocument.Read(doc);
            var names=(ModelCatalog?.Invoke()??new string[0]).Concat(stage.Models)
                .Concat(doc.ImportedAssets.Keys.Where(n=>n.EndsWith(".tumo",StringComparison.OrdinalIgnoreCase))
                    .Select(Path.GetFileNameWithoutExtension))
                .Distinct(StringComparer.OrdinalIgnoreCase).Where(n=>n.IndexOf(search,StringComparison.OrdinalIgnoreCase)>=0)
                .OrderBy(n=>n,StringComparer.OrdinalIgnoreCase).ToArray();
            return new JObject{["state"]=State(),["total"]=names.Length,["offset"]=offset,
                ["items"]=new JArray(names.Skip(offset).Take(limit).Select(n=>new JObject{
                    ["name"]=n,["imported"]=doc.ImportedAssets.ContainsKey(n+".tumo"),
                    ["modelIndices"]=new JArray(stage.Props.Select((p,i)=>new{p,i}).Where(v=>
                        v.p.Model>=0&&v.p.Model<stage.Models.Count&&stage.Models[v.p.Model].Equals(n,StringComparison.OrdinalIgnoreCase)).Select(v=>v.i))})),
                ["nextOffset"]=offset+limit<names.Length?(JToken)(offset+limit):JValue.CreateNull()};
        }
        static string AssetText(JObject args,string name)
            =>args[name]?.Type==JTokenType.String?(string)args[name]:throw new InvalidDataException(name+" 必须为字符串。");
        static bool AssetBool(JObject args,string name,bool fallback=false)
            =>args[name]==null?fallback:args[name].Type==JTokenType.Boolean?(bool)args[name]:
                throw new InvalidDataException(name+" 必须为布尔开关。");
        static int AssetInteger(JObject args,string name,int fallback,int min,int max)
        {
            if(args[name]==null)return fallback;
            double value=ChartToolEditing.Number(args[name],name,min,max);
            if(value!=Math.Truncate(value))throw new InvalidDataException(name+" 必须为整数。");
            return (int)value;
        }
        static int[] AssetIndices(JObject args,int count)
        {
            var array=args["indices"] as JArray??throw new InvalidDataException("indices 必须为数组。");
            if(array.Count<1||array.Count>4096)throw new InvalidDataException("请选择1～4096个物体。");
            var indices=array.Select(t=>AssetInteger(new JObject{["i"]=t.DeepClone()},"i",-1,0,count-1)).ToArray();
            if(indices.Distinct().Count()!=indices.Length)throw new InvalidDataException("物体索引不能重复。");
            return indices;
        }
        static string AssetPath(JObject args,bool file)
        {
            string path=AssetText(args,"path");
            if(!Path.IsPathRooted(path)||file&&!File.Exists(path))throw new FileNotFoundException("需要存在的文件绝对路径。");
            return Path.GetFullPath(path);
        }
        static void StoreAsset(ChartDocument doc,StageAssetImport.Result asset)
        {
            ResourceName(asset.Name);
            foreach(var file in asset.Files)
            {
                ResourceName(file.Key);
                if(doc.ImportedAssets.TryGetValue(file.Key,out var previous)&&!previous.SequenceEqual(file.Value))
                    throw new InvalidDataException("已有不同内容的同名资源："+file.Key);
            }
            foreach(var file in asset.Files)doc.ImportedAssets[file.Key]=file.Value;
        }
        StageAssetImport.Result ReuseAsset(ChartDocument doc,string name)
        {
            ResourceName(name);var asset=new StageAssetImport.Result{Name=name};
            byte[] model=ReadAsset(doc,name+".tumo");asset.Files.Add(name+".tumo",model);
            foreach(string texture in Native.StageBackground.ModelTextureNames(model))
            {
                bool found=false;
                foreach(string ext in new[]{".png",".atx",".bntx"})
                    try{asset.Files[texture+ext]=ReadAsset(doc,texture+ext);found=true;break;}
                    catch(FileNotFoundException){}
                if(!found)throw new FileNotFoundException("缺少模型贴图："+texture);
            }
            return asset;
        }
        static StageAssetImport.Result ImageAsset(JObject args,string path)
        {
            SceneUI.ImportFileTypes.Require(path,SceneUI.ImportFileTypes.Image,"图片");
            if(new FileInfo(path).Length>32L*1024*1024)throw new InvalidDataException("图片超过32MB。");
            var color=args["color"] as JArray;
            if(color==null||color.Count!=4)throw new InvalidDataException("color 需要四个0～255的RGBA整数。");
            var rgba=color.Select(c=>(byte)AssetInteger(new JObject{["c"]=c.DeepClone()},"c",0,0,255)).ToArray();
            var target=new Color32(rgba[0],rgba[1],rgba[2],rgba[3]);
            int resolution=AssetInteger(args,"resolution",256,64,512);
            float tolerance=(float)(args["tolerance"]==null?.12:ChartToolEditing.Number(args["tolerance"],"tolerance",0,.5));
            float width=(float)(args["worldWidth"]==null?20:ChartToolEditing.Number(args["worldWidth"],"worldWidth",.001,1000000));
            var image=new Texture2D(2,2,TextureFormat.RGBA32,false);
            try
            {
                if(!image.LoadImage(File.ReadAllBytes(path))||image.width>8192||image.height>8192)
                    throw new InvalidDataException("图片无效或超过8192像素。");
                float scale=Math.Min(1,resolution/(float)Math.Max(image.width,image.height));
                int w=Math.Max(1,Mathf.RoundToInt(image.width*scale)),h=Math.Max(1,Mathf.RoundToInt(image.height*scale));
                var pixels=new Color32[w*h];
                for(int y=0;y<h;y++)for(int x=0;x<w;x++)
                    pixels[y*w+x]=image.GetPixelBilinear((x+.5f)/w,(y+.5f)/h);
                return StageAssetImport.VectorImage(StageAssetImport.ColorMask(pixels,w,h,target,tolerance),w,h,width,Path.GetFileNameWithoutExtension(path));
            }
            finally{UnityEngine.Object.DestroyImmediate(image);}
        }
        JToken EditAssets(ChartDocument original,JObject args)
        {
            string action=AssetText(args,"action");
            if(!AssetActions.Contains(action))throw new InvalidDataException("未知模型操作。");
            // Reject misplaced options instead of silently ignoring an AI client's request.
            string[] fields=action=="import_model"?new[]{"path","place","fields"}:
                action=="import_image"?new[]{"path","place","fields","color","tolerance","resolution","worldWidth"}:
                action=="reuse_model"?new[]{"name","place","fields"}:
                action=="convert_models"?new[]{"indices","structural","angle"}:
                action=="duplicate_models"?new[]{"indices","includeChildren","offset"}:
                action=="copy_animation"?new[]{"sourceIndex","indices","channels","offsetMs","replace"}:
                action=="scene_names"?new[]{"sceneAction","sceneIndex","name"}:
                new[]{"indices","path","overwrite"};
            foreach(var p in args.Properties())
                if(!new[]{"action","documentId","expectedRevision"}.Contains(p.Name)&&!fields.Contains(p.Name))
                    throw new InvalidDataException(action+" 不支持参数："+p.Name);
            if(action.StartsWith("export_",StringComparison.Ordinal))return ExportAssets(original,args,action=="export_mesh");
            var working=ChartDocument.Restore(original.Snapshot());var stage=StageDocument.Read(working);
            var result=new JObject{["action"]=action};
            if(action=="import_model"||action=="import_image"||action=="reuse_model")
            {
                var asset=action=="import_model"?StageAssetImport.Model(AssetPath(args,true)):
                    action=="import_image"?ImageAsset(args,AssetPath(args,true)):ReuseAsset(original,AssetText(args,"name"));
                StoreAsset(working,asset);
                if(!stage.Models.Contains(asset.Name,StringComparer.OrdinalIgnoreCase))stage.Models.Add(asset.Name);
                stage.Save(working);
                if(AssetBool(args,"place",true))
                {
                    var modelFields=args["fields"]==null?new JObject():(JObject)(args["fields"] as JObject??
                        throw new InvalidDataException("fields 必须是对象。")).DeepClone();
                    if(modelFields["model"]!=null)throw new InvalidDataException("导入时 model 由导入资源决定。");
                    modelFields["model"]=asset.Name;
                    if(action=="import_image"&&modelFields["color"]==null)modelFields["color"]=args["color"].DeepClone();
                    working=ChartToolEditing.Apply(working,new JArray(new JObject{["kind"]="add_models",["models"]=new JArray(modelFields)}),Recording());
                    result["addedIndices"]=new JArray(stage.Props.Count);
                }
                else if(args["fields"]!=null)throw new InvalidDataException("place:false 时不能设置物体 fields。");
                result["model"]=asset.Name;result["files"]=new JArray(asset.Files.Keys);
            }
            else if(action=="convert_models")
            {
                var indices=AssetIndices(args,stage.Props.Count);bool structural=AssetBool(args,"structural");
                float angle=(float)(args["angle"]==null?25:ChartToolEditing.Number(args["angle"],"angle",0,180));
                var imports=new Dictionary<int,StageAssetImport.Result>();
                foreach(int i in indices)
                {
                    int model=stage.Props[i].Model;
                    if(model<0||model>=stage.Models.Count)throw new InvalidDataException("所选物体没有模型："+i);
                    if(!imports.ContainsKey(model))
                        imports[model]=StageAssetImport.Framework(ReadAsset(original,stage.Models[model]+".tumo"),stage.Models[model],structural,angle);
                }
                foreach(var asset in imports.Values){StoreAsset(working,asset);stage.Models.Add(asset.Name);}
                foreach(int i in indices)
                {stage.Props[i].Model=stage.Models.IndexOf(imports[stage.Props[i].Model].Name);stage.Props[i].Header[8]=1;}
                stage.Save(working);result["indices"]=new JArray(indices);
                result["models"]=new JArray(imports.Values.Select(v=>v.Name));
            }
            else if(action=="duplicate_models")
            {
                var indices=new HashSet<int>(AssetIndices(args,stage.Props.Count));
                if(AssetBool(args,"includeChildren",true))
                    for(int pass=0;pass<stage.Props.Count;pass++)
                    {
                        int count=indices.Count;
                        for(int i=0;i<stage.Props.Count;i++)if(indices.Contains(stage.Props[i].Parent))indices.Add(i);
                        if(count==indices.Count)break;
                    }
                if(indices.Count>4096)throw new InvalidDataException("复制层级不能超过4096个物体。");
                var offset=args["offset"] as JArray??(args["offset"]==null?new JArray(0,0,0):throw new InvalidDataException("offset 需要[x,y,z]。"));
                if(offset.Count!=3)throw new InvalidDataException("offset 需要[x,y,z]。");
                var delta=new Vector3((float)ChartToolEditing.Number(offset[0],"X"),(float)ChartToolEditing.Number(offset[1],"Y"),(float)ChartToolEditing.Number(offset[2],"Z"));
                int countBefore=stage.Props.Count;
                var map=indices.OrderBy(i=>i).Select((i,k)=>new{i,index=countBefore+k}).ToDictionary(v=>v.i,v=>v.index);
                foreach(int i in indices.OrderBy(i=>i))
                {
                    var clone=stage.Props[i].Clone();
                    if(!Recording()&&clone.Keys.Any(k=>k.Count>0))throw new InvalidDataException("复制包含动画的物体需要开启录制。");
                    if(map.TryGetValue(clone.Parent,out int parent))
                    {
                        if(parent>short.MaxValue)throw new InvalidDataException("复制层级超出原生父级索引范围。");
                        clone.Parent=parent;
                    }
                    else clone.Vector(11,clone.Vector(11)+delta);
                    stage.Props.Add(clone);
                }
                stage.Save(working);result["mapping"]=new JArray(map.Select(p=>new JObject{["sourceIndex"]=p.Key,["index"]=p.Value}));
            }
            else if(action=="scene_names")
            {
                string command=AssetText(args,"sceneAction");
                if(!new[]{"add","rename","delete"}.Contains(command))throw new InvalidDataException("未知场景名操作。");
                int index=command=="add"?stage.Scenes.Count:AssetInteger(args,"sceneIndex",-1,0,stage.Scenes.Count-1);
                if(index<0)throw new InvalidDataException("需要 sceneIndex。");
                if(command=="delete")
                {
                    stage.Scenes.RemoveAt(index);
                    foreach(var prop in stage.Props)
                        if(prop.Scene==index)prop.Scene=-1;else if(prop.Scene>index)prop.Scene--;
                }
                else
                {
                    string name=AssetText(args,"name").Trim();
                    if(string.IsNullOrEmpty(name)||System.Text.Encoding.UTF8.GetByteCount(name)>255||
                        stage.Scenes.Where((n,i)=>i!=index).Any(n=>n.Equals(name,StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidDataException("场景名不能为空、重复或超过255个UTF-8字节。");
                    if(command=="add")stage.Scenes.Add(name);else stage.Scenes[index]=name;
                }
                stage.Save(working);result["scenes"]=new JArray(stage.Scenes);
            }
            else
            {
                int source=AssetInteger(args,"sourceIndex",-1,0,stage.Props.Count-1);
                if(source<0)throw new InvalidDataException("需要 sourceIndex。");
                var indices=AssetIndices(args,stage.Props.Count);
                var channels=args["channels"]==null?new JArray(AnimationChannels):args["channels"] as JArray??
                    throw new InvalidDataException("channels 必须为数组。");
                if(channels.Count<1||channels.Count>5||channels.Any(c=>c.Type!=JTokenType.String||!AnimationChannels.Contains((string)c))||
                    channels.Values<string>().Distinct().Count()!=channels.Count)throw new InvalidDataException("动画通道无效或重复。");
                int offset=AssetInteger(args,"offsetMs",0,-int.MaxValue,int.MaxValue);
                bool replace=AssetBool(args,"replace");
                var copied=channels.Values<string>().Select(c=>Array.IndexOf(AnimationChannels,c)).ToDictionary(ch=>ch,
                    ch=>stage.Props[source].Keys[ch].Select(k=>(byte[])k.Clone()).ToArray());
                foreach(int i in indices)foreach(var channel in copied)
                {
                    var keys=stage.Props[i].Keys[channel.Key];
                    var previousTimes=new HashSet<int>(keys.Select(k=>ChartDocument.I(k,0)));
                    if(replace)keys.Clear();
                    foreach(var bytes in channel.Value)
                    {
                        long time=(long)ChartDocument.I(bytes,0)+offset;
                        if(time<0||time>int.MaxValue)throw new InvalidDataException("复制后动画时间越界。");
                        int at=keys.FindIndex(k=>ChartDocument.I(k,0)==time);
                        if(!previousTimes.Contains((int)time)&&!Recording())throw new InvalidDataException("新增动画关键帧需要开启录制。");
                        var key=(byte[])bytes.Clone();ChartDocument.PutI(key,0,(int)time);
                        if(at<0)keys.Add(key);else keys[at]=key;
                    }
                    keys.Sort((a,b)=>ChartDocument.I(a,0).CompareTo(ChartDocument.I(b,0)));
                }
                stage.Save(working);result["indices"]=new JArray(indices);
            }
            ChartToolEditing.Validate(original,working,true);
            Commit(working,1);result["applied"]=true;result["state"]=State();return result;
        }
        JToken ExportAssets(ChartDocument doc,JObject args,bool mesh)
        {
            var stage=StageDocument.Read(doc);var indices=AssetIndices(args,stage.Props.Count);
            var files=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach(int i in indices)
            {
                int model=stage.Props[i].Model;
                if(model<0||model>=stage.Models.Count)throw new InvalidDataException("所选物体没有模型："+i);
                string name=ResourceName(stage.Models[model]);
                if(mesh)files[name+".obj"]=StageAssetImport.MeshObj(ReadAsset(doc,name+".tumo"));
                else foreach(var file in ReuseAsset(doc,name).Files)files[file.Key]=file.Value;
            }
            string folder=AssetPath(args,false);bool overwrite=AssetBool(args,"overwrite");
            var paths=files.Keys.ToDictionary(n=>n,n=>Path.Combine(folder,ResourceName(n)));
            foreach(string path in paths.Values)
            {
                ChartDocument.GuardOutput(path);
                if(Directory.Exists(path)||!overwrite&&File.Exists(path))throw new IOException("输出已存在："+path);
            }
            foreach(var file in files)ChartDocument.AtomicWrite(paths[file.Key],file.Value);
            return new JObject{["exported"]=true,["files"]=new JArray(paths.Values),["state"]=State()};
        }
    }
}
