using System;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace GCEditor
{
    internal static class McpDocumentFiles
    {
        internal static ChartDocument Replace(string name,JObject args,bool dirty)
        {
            if(args["discardUnsaved"]!=null&&args["discardUnsaved"].Type!=JTokenType.Boolean)
                throw new InvalidDataException("discardUnsaved 必须为布尔开关。");
            if(dirty&&!(bool)(args["discardUnsaved"]??false))
                throw new InvalidOperationException("当前有未保存修改，请先保存或明确设置 discardUnsaved:true。");
            return name=="chart_new"||name=="editor_control"?Create(args):Open(args,name=="chart_import_osu");
        }
        internal static ChartDocument Create(JObject args)
        {
            var setup=new NewChartSetup();
            if(args["settings"]!=null)
            {
                var values=args["settings"] as JObject??throw new InvalidDataException("settings 必须为对象。");
                foreach(var field in values.Properties())
                    switch(field.Name)
                    {
                        case "title":
                            if(field.Value.Type!=JTokenType.String)throw new InvalidDataException("title 必须为字符串。");
                            setup.Title=(string)field.Value;break;
                        case "bpm":setup.Bpm=ChartToolEditing.Number(field.Value,field.Name,1,10000);break;
                        case "audioOffsetMs":setup.Offset=ChartToolEditing.Number(field.Value,field.Name,-600000,600000);break;
                        case "lengthSeconds":setup.LengthSeconds=ChartToolEditing.Number(field.Value,field.Name,1,86400);break;
                        case "noteAppearBeats":setup.AppearBeats=ChartToolEditing.Number(field.Value,field.Name,.001,256);break;
                        case "railSpeed":setup.RailSpeed=ChartToolEditing.Number(field.Value,field.Name,.001,10000);break;
                        case "noteSpeed":setup.NoteSpeed=ChartToolEditing.Number(field.Value,field.Name,.001,10000);break;
                        case "movingNotes":
                            if(field.Value.Type!=JTokenType.Boolean)throw new InvalidDataException("movingNotes 必须为布尔开关。");
                            setup.MovingNotes=(bool)field.Value;break;
                        default:throw new InvalidDataException("未知新建参数："+field.Name);
                    }
            }
            var doc=setup.Create();ApplyAudio(doc,args);
            return doc;
        }
        internal static ChartDocument WithAudio(ChartDocument doc,JObject args)
        {
            var working=ChartDocument.Restore(doc.Snapshot());ApplyAudio(working,args);return working;
        }
        static void ApplyAudio(ChartDocument doc,JObject args)
        {
            if(args["audioPath"]!=null)
            {
                if(args["audioPath"].Type!=JTokenType.String)throw new InvalidDataException("audioPath 必须是字符串。");
                doc.AudioPath=(string)args["audioPath"];
            }
            if(args["silentEditing"]!=null)
            {
                if(args["silentEditing"].Type!=JTokenType.Boolean)throw new InvalidDataException("silentEditing 必须为布尔开关。");
                doc.SilentEditing=(bool)args["silentEditing"];
                if(doc.SilentEditing){doc.AudioPath="";return;}
            }
            else if(args["audioPath"]!=null)doc.SilentEditing=string.IsNullOrEmpty(doc.AudioPath);
            if(string.IsNullOrEmpty(doc.AudioPath))
            {
                if(!doc.SilentEditing)throw new InvalidDataException("找不到关联音乐，请指定 audioPath 或 silentEditing:true。");
                return;
            }
            SceneUI.ImportFileTypes.Require(doc.AudioPath,SceneUI.ImportFileTypes.Audio,"音乐文件");
            if(!Path.IsPathRooted(doc.AudioPath)||!File.Exists(doc.AudioPath))
                throw new FileNotFoundException("请提供存在的音乐绝对路径，或设置 silentEditing:true。");
            doc.AudioPath=Path.GetFullPath(doc.AudioPath);doc.SilentEditing=false;
        }
        internal static string OutputPath(JObject args,bool workspace)
        {
            string path=args["path"]?.Type==JTokenType.String?(string)args["path"]:"";
            if(!Path.IsPathRooted(path))throw new InvalidDataException("请提供绝对文件路径。");
            path=Path.GetFullPath(path);ChartDocument.GuardOutput(path);
            if(workspace&&!path.EndsWith(".gcedit",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("编辑工程使用 .gcedit 后缀。");
            if(!workspace&&!new[]{".bytes",".dat",".dat.gz"}.Any(s=>path.EndsWith(s,StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("导出使用 .bytes、.dat 或 .dat.gz 后缀。");
            if(args["overwrite"]!=null&&args["overwrite"].Type!=JTokenType.Boolean)
                throw new InvalidDataException("overwrite 必须为布尔开关。");
            bool overwrite=(bool?)args["overwrite"]??false;
            string stem=ChartDocument.Stem(path),suffix=path.Substring(stem.Length);
            if(!overwrite&&(File.Exists(path)||!workspace&&
                new[]{stem+"_ext"+suffix,stem+"_clip"+suffix,path+".gcassets",path+".assets"}.Any(p=>File.Exists(p)||Directory.Exists(p))))
                throw new IOException("输出已存在；覆盖前请显式设置 overwrite:true。");
            return path;
        }
        internal static void Save(ChartDocument doc,JObject args)
        {
            string path=OutputPath(args,true),previous=doc.SavePath;
            try{doc.SavePath=path;ChartDocument.AtomicWrite(path,Encoding.UTF8.GetBytes(doc.Snapshot()));}
            catch{doc.SavePath=previous;throw;}
        }
        internal static JObject Export(ChartDocument doc,JObject args,Func<byte[]> offsetAudio=null)
            =>ChartExport.Write(doc,args["path"]?.Type==JTokenType.String?(string)args["path"]:"",args,offsetAudio);
        internal static ChartDocument Open(JObject args,bool osuOnly=false)
        {
            string path=args["path"]?.Type==JTokenType.String?(string)args["path"]:"";
            if(!Path.IsPathRooted(path)||!File.Exists(path))throw new FileNotFoundException("谱面绝对路径无效。");
            bool workspace=path.EndsWith(".gcedit",StringComparison.OrdinalIgnoreCase);
            SceneUI.ImportFileTypes.Require(path,osuOnly?"osu":SceneUI.ImportFileTypes.Chart,"谱面文件");
            bool osu=path.EndsWith(".osu",StringComparison.OrdinalIgnoreCase);
            var doc=workspace?ChartDocument.Restore(File.ReadAllText(path)):osu?OsuImport.Load(path):ChartDocument.Load(path);
            if(workspace)doc.SavePath=path;
            if(osu||args["audioPath"]!=null||args["silentEditing"]!=null)ApplyAudio(doc,args);
            return doc;
        }
    }
}
