using System;
using System.IO;
using Newtonsoft.Json.Linq;

namespace GCEditor
{
    internal static class McpPreview
    {
        internal static void Size(JObject args,double aspect,out int width,out int height)
        {
            int Dimension(string name)
            {
                if(args[name]==null)return 0;
                if(args[name].Type!=JTokenType.Integer)throw new InvalidDataException(name+" 必须为整数。");
                return (int)ChartToolEditing.Number(args[name],name,64,2048);
            }
            width=Dimension("width");height=Dimension("height");
            if(double.IsNaN(aspect)||double.IsInfinity(aspect)||aspect<=0)aspect=16d/9;
            if(width==0&&height==0)
            {
                width=aspect>=1?1280:Math.Max(64,(int)Math.Round(1280*aspect));
                height=aspect>=1?Math.Max(64,(int)Math.Round(1280/aspect)):1280;
            }
            else if(width==0)width=Math.Max(64,Math.Min(2048,(int)Math.Round(height*aspect)));
            else if(height==0)height=Math.Max(64,Math.Min(2048,(int)Math.Round(width/aspect)));
            if((long)width*height>4194304)throw new InvalidDataException("截图最多 4194304 像素。");
        }
        internal static string Destination(JObject args)
        {
            if(args["overwrite"]!=null&&args["overwrite"].Type!=JTokenType.Boolean)
                throw new InvalidDataException("overwrite 必须为布尔开关。");
            if(args["path"]==null)return null;
            string path=args["path"].Type==JTokenType.String?(string)args["path"]:"";
            if(!Path.IsPathRooted(path)||!path.EndsWith(".png",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("截图文件使用 PNG 绝对路径。");
            path=Path.GetFullPath(path);ChartDocument.GuardOutput(path);
            if(Directory.Exists(path)||File.Exists(path)&&!((bool?)args["overwrite"]??false))
                throw new IOException("截图输出已存在；覆盖前请显式设置 overwrite:true。");
            return path;
        }
        internal static JObject Result(byte[] png,int width,int height,string path,JObject state)
        {
            if(png==null||png.Length<8||png[0]!=137||png[1]!=80||png[2]!=78||png[3]!=71)
                throw new InvalidDataException("未生成有效PNG截图。");
            if(png.Length>8*1024*1024)throw new InvalidDataException("截图超过8MB，请降低分辨率。");
            if(path!=null)ChartDocument.AtomicWrite(path,png);
            return new JObject{["width"]=width,["height"]=height,["path"]=path,["state"]=state,
                ["image"]=new JObject{["mimeType"]="image/png",["data"]=Convert.ToBase64String(png)}};
        }
    }
}
