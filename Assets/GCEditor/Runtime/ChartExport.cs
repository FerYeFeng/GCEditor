using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace GCEditor
{
    internal static class ChartExport
    {
        internal static readonly string[] Difficulties={"easy","normal","hard","mas"};
        static readonly Regex NativeName=new Regex(@"^sw_(.+)_(easy|normal|hard|mas)_([12])$",RegexOptions.IgnoreCase);
        internal static string Difficulty(string value)
        {
            value=(value??"normal").ToLowerInvariant();
            if(value=="master")value="mas";
            if(!Difficulties.Contains(value))throw new InvalidDataException("难度为 easy、normal、hard、mas（MASTER）。");
            return value;
        }
        internal static string SongId(string value)
        {
            value=(value??"").Trim();
            if(string.IsNullOrEmpty(value)||value=="."||value==".."||value.IndexOfAny(Path.GetInvalidFileNameChars())>=0||
                value.Contains("/")||value.Contains("\\"))
                throw new InvalidDataException("曲目 ID 不能为空或包含路径字符。");
            return value;
        }
        internal static bool Parse(string path,out string song,out string difficulty,out int variant)
        {
            var match=NativeName.Match(Path.GetFileName(ChartDocument.Stem(path)));
            song=match.Success?match.Groups[1].Value:"";
            difficulty=match.Success?match.Groups[2].Value.ToLowerInvariant():"normal";
            variant=match.Success?int.Parse(match.Groups[3].Value):1;
            return match.Success;
        }
        internal static void Infer(ChartDocument doc)
        {
            if(Parse(doc.SourcePath,out string song,out string difficulty,out int variant))
            {doc.ExportSongId=song;doc.ExportDifficulty=difficulty;doc.ExportVariant=variant;}
        }
        internal static string DefaultName(ChartDocument doc)
        {
            string song=doc.ExportSongId;
            if(string.IsNullOrWhiteSpace(song))
            {
                song=doc.Title;
                if(Parse(song+".bytes",out string id,out _,out _))song=id;
                song=new string((song??"chart").Where(c=>!Path.GetInvalidFileNameChars().Contains(c)&&c!='/'&&c!='\\').ToArray());
                if(string.IsNullOrWhiteSpace(song))song="chart";
            }
            return "sw_"+SongId(song)+"_"+Difficulty(doc.ExportDifficulty)+"_"+Variant(doc.ExportVariant);
        }
        static int Variant(int value)
        {if(value!=1&&value!=2)throw new InvalidDataException("谱面版本为 1 或 2。");return value;}
        internal static string ResolvePath(ChartDocument doc,string path,JObject options=null)
        {
            if(!Path.IsPathRooted(path))throw new InvalidDataException("请提供绝对文件路径。");
            string suffix=path.EndsWith(".dat.gz",StringComparison.OrdinalIgnoreCase)?".dat.gz":
                path.EndsWith(".bytes",StringComparison.OrdinalIgnoreCase)?".bytes":
                path.EndsWith(".dat",StringComparison.OrdinalIgnoreCase)?".dat":
                throw new InvalidDataException("导出使用 .bytes、.dat 或 .dat.gz 后缀。");
            bool parsed=Parse(path,out string song,out string difficulty,out int variant);
            if(!parsed){song=Path.GetFileName(ChartDocument.Stem(path));difficulty=doc.ExportDifficulty;variant=doc.ExportVariant;}
            if(options?["songId"]!=null)song=options["songId"].Type==JTokenType.String?(string)options["songId"]:
                throw new InvalidDataException("songId 必须为字符串。");
            if(options?["difficulty"]!=null)difficulty=options["difficulty"].Type==JTokenType.String?(string)options["difficulty"]:
                throw new InvalidDataException("difficulty 必须为字符串。");
            if(options?["variant"]!=null)
            {
                if(options["variant"].Type!=JTokenType.Integer)throw new InvalidDataException("variant 必须为整数。");
                variant=Variant((int)options["variant"]);
            }
            return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path),
                "sw_"+SongId(song)+"_"+Difficulty(difficulty)+"_"+Variant(variant)+suffix));
        }
        internal static byte[] Clip(ChartDocument doc)
        {
            int props=StageDocument.Read(doc).Props.Count;
            if(double.IsNaN(doc.Length)||double.IsInfinity(doc.Length)||doc.Length<0)
                throw new InvalidDataException("谱面时长无效。");
            int frames=checked((int)Math.Ceiling(doc.Length*60/1000));
            long size=8L+(long)props*frames;
            if(size>128*1024*1024)throw new InvalidDataException("裁剪可见性表过大，请缩短谱面或减少物体。");
            if(doc.Clip!=null&&doc.Clip.Length>=8&&ChartDocument.I(doc.Clip,0)==props)
            {
                int originalFrames=ChartDocument.I(doc.Clip,4);
                if(originalFrames>=0&&8L+(long)props*originalFrames==doc.Clip.Length&&
                    (originalFrames==frames||doc.Length.Equals(doc.OriginalLength)))return doc.Clip;
            }
            // Native clip layout: object count, 60 Hz frame count, object/frame visibility bytes.
            // All-visible is a conservative fallback; native visibility animation still applies.
            var clip=new byte[(int)size];ChartDocument.PutI(clip,0,props);ChartDocument.PutI(clip,4,frames);
            for(int i=8;i<clip.Length;i++)clip[i]=1;
            return clip;
        }
        internal static JObject Write(ChartDocument doc,string requested,JObject options,Func<byte[]> offsetAudio=null)
        {
            options=options??new JObject();
            bool Flag(string name,bool fallback)
            {
                if(options[name]==null)return fallback;
                if(options[name].Type!=JTokenType.Boolean)throw new InvalidDataException(name+" 必须为布尔开关。");
                return (bool)options[name];
            }
            bool audio=Flag("includeAudio",true),overwrite=Flag("overwrite",false);
            string path=ResolvePath(doc,requested,options);ChartDocument.GuardOutput(path);
            string stem=ChartDocument.Stem(path),suffix=path.Substring(stem.Length);
            Parse(path,out string song,out string difficulty,out int variant);
            byte[] audioBytes=null;string audioPath=null;
            if(audio&&!doc.SilentEditing&&!string.IsNullOrEmpty(doc.AudioPath))
            {
                SceneUI.ImportFileTypes.Require(doc.AudioPath,SceneUI.ImportFileTypes.Audio,"音乐文件");
                if(!File.Exists(doc.AudioPath))throw new FileNotFoundException("关联音乐不存在，未导出。",doc.AudioPath);
                bool bake=Math.Abs(doc.AudioOffset)>.001;
                audioPath=Path.Combine(Path.GetDirectoryName(path),song+(bake?".wav":Path.GetExtension(doc.AudioPath).ToLowerInvariant()));
                ChartDocument.GuardOutput(audioPath);
                if(bake)audioBytes=offsetAudio?.Invoke()??throw new InvalidOperationException("音乐偏移需要已加载的音频才能烘焙，请等待音乐读取完成。");
                else audioBytes=File.ReadAllBytes(doc.AudioPath);
            }
            var outputs=new[]{path,stem+"_clip"+suffix,stem+"_ext"+suffix,path+".gcassets",path+".assets",audioPath}
                .Where(p=>p!=null).ToArray();
            foreach(string output in outputs)
            {
                ChartDocument.GuardOutput(output);
                if(Directory.Exists(output)&&output!=path+".assets")throw new IOException("输出路径被目录占用："+output);
                if(!overwrite&&(File.Exists(output)||Directory.Exists(output)))
                {
                    if(output==audioPath&&File.Exists(output)&&File.ReadAllBytes(output).SequenceEqual(audioBytes))continue;
                    throw new IOException("输出已存在；覆盖前请显式设置 overwrite:true："+output);
                }
            }
            // Companions are built on a copy; exporting must not add events to the open chart.
            var working=ChartDocument.Restore(doc.Snapshot());
            working.Clip=Clip(working);NoteTimingDocument.EnableExtension(working);
            working.SerializeChart();working.SerializeExtension();
            working.Export(path);
            if(audioBytes!=null)ChartDocument.AtomicWrite(audioPath,audioBytes);
            return new JObject{["path"]=path,["clipPath"]=stem+"_clip"+suffix,["extPath"]=stem+"_ext"+suffix,
                ["audioPath"]=audioPath,["difficulty"]=difficulty,["variant"]=variant,["songId"]=song,
                ["audioOffsetBaked"]=audioBytes!=null&&Math.Abs(doc.AudioOffset)>.001};
        }
    }
}
