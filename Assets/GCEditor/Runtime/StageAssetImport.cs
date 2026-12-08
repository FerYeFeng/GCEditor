using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace GCEditor
{
    static partial class StageAssetImport
    {
        internal sealed class Result
        {
            public string Name;
            public readonly Dictionary<string,byte[]> Files=new Dictionary<string,byte[]>();
        }
        struct Corner
        {
            public int Position;
            public Vector2 UV;
        }
        sealed class Surface
        {
            public string Material,Texture;
            public readonly List<Corner[]> Faces=new List<Corner[]>();
        }
        static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
        static string[] Words(string line)=>line.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
        static float Number(string text)
        {
            float value=float.Parse(text,NumberStyles.Float,Invariant);
            if(float.IsNaN(value)||float.IsInfinity(value))throw new InvalidDataException("模型含无效坐标");
            return value;
        }
        static string AssetName(string path)=>Path.GetFileNameWithoutExtension(path).Substring(0,Math.Min(32,Path.GetFileNameWithoutExtension(path).Length))+"_"+Guid.NewGuid().ToString("N").Substring(0,12);
        sealed class ModelEdge
        {
            public int A,B;
            public readonly List<Vector3> Normals=new List<Vector3>();
        }
        internal static Result Framework(byte[] data,string name,bool structural,float angle)
        {
            Native.StageBackground.ModelTextureNames(data);
            if(float.IsNaN(angle)||float.IsInfinity(angle)||angle<0||angle>180)throw new InvalidDataException("折角必须在 0 到 180 度之间");
            var reader=new Native.StageReader(data);
            var positions=new List<Vector3>();var surface=new Surface();
            int groups=reader.Count(12);
            for(int group=0;group<groups;group++)
            {
                int textures=reader.Count(1);for(int i=0;i<textures;i++)reader.String();
                int count=reader.Count(12),offset=positions.Count;
                for(int i=0;i<count;i++)
                {
                    var v=reader.Vector();
                    if(float.IsNaN(v.x)||float.IsInfinity(v.x)||float.IsNaN(v.y)||float.IsInfinity(v.y)||float.IsNaN(v.z)||float.IsInfinity(v.z))
                        throw new InvalidDataException("模型含无效坐标");
                    positions.Add(v);
                }
                reader.Skip(32);
                var edges=new Dictionary<long,ModelEdge>();
                Action<int,int,Vector3?> add=(a,b,normal)=>{
                    if(a==b)return;
                    if(a<0||b<0||a>=count||b>=count)throw new InvalidDataException("模型线段索引越界");
                    int low=Math.Min(a,b),high=Math.Max(a,b);long key=((long)low<<32)|(uint)high;
                    if(!edges.TryGetValue(key,out var edge)){edge=new ModelEdge{A=low+offset,B=high+offset};edges.Add(key,edge);}
                    if(normal.HasValue)edge.Normals.Add(normal.Value);
                };
                int batches=reader.Count(16);
                for(int batch=0;batch<batches;batch++)
                {
                    reader.Int();reader.Int();reader.Int();int faces=reader.Count(4);
                    for(int face=0;face<faces;face++)
                    {
                        int n=reader.Count(12);var indices=new int[n];
                        for(int i=0;i<n;i++){indices[i]=reader.Int();reader.Skip(8);}
                        for(int i=0;i<n;i++)if(indices[i]<0||indices[i]>=count)throw new InvalidDataException("模型顶点索引越界");
                        Vector3 normal=Vector3.zero;
                        for(int i=0;i<n&&n>2;i++)normal+=Vector3.Cross(positions[offset+indices[i]],positions[offset+indices[(i+1)%n]]);
                        normal.Normalize();
                        for(int i=0;i<n;i++)add(indices[i],indices[(i+1)%n],n>2?(Vector3?)normal:null);
                    }
                }
                int edgeCount=reader.Count(8);
                for(int i=0;i<edgeCount;i++)add(reader.Int(),reader.Int(),null);
                foreach(var edge in edges.Values)
                {
                    bool keep=!structural||edge.Normals.Count!=2||
                        Vector3.Angle(edge.Normals[0],edge.Normals[1])>=angle;
                    if(keep)surface.Faces.Add(new[]{new Corner{Position=edge.A},new Corner{Position=edge.B}});
                }
                int bones=reader.Count(61);
                for(int i=0;i<bones;i++)
                {reader.String();reader.Int();int children=reader.Count(4);reader.Skip(children*4);int weights=reader.Count(8);reader.Skip(weights*8);reader.Skip(48);}
            }
            if(surface.Faces.Count==0)throw new InvalidDataException("没有可提取的线框，请降低折角或选择全部边");
            var result=new Result{Name=AssetName(name+"_线框")};
            result.Files[result.Name+".tumo"]=Encode(positions,new[]{surface});return result;
        }
        internal static Result Model(string path)
        {
            SceneUI.ImportFileTypes.Require(path,SceneUI.ImportFileTypes.Model,"模型");
            if(new FileInfo(path).Length>64L*1024*1024)throw new InvalidDataException("模型超过 64 MB，请先简化模型");
            if(Path.GetExtension(path).Equals(".tumo",StringComparison.OrdinalIgnoreCase))
            {
                var native=new Result{Name=AssetName(path)};
                byte[] bytes=File.ReadAllBytes(path);
                var replacements=new Dictionary<string,string>();
                foreach(string texture in Native.StageBackground.ModelTextureNames(bytes))
                {
                    string target=native.Name+"_tex"+replacements.Count;
                    replacements.Add(texture,target);
                    string atx=Path.Combine(Path.GetDirectoryName(path),texture+".atx");
                    string png=Path.Combine(Path.GetDirectoryName(path),texture+".png");
                    string bntx=Path.Combine(Path.GetDirectoryName(path),texture+".bntx");
                    if(File.Exists(atx))native.Files[target+".atx"]=File.ReadAllBytes(atx);
                    else if(File.Exists(png))native.Files[target+".png"]=ReadImage(png);
                    else if(File.Exists(bntx))native.Files[target+".bntx"]=File.ReadAllBytes(bntx);
                    else throw new FileNotFoundException("缺少模型贴图："+texture);
                }
                native.Files.Add(native.Name+".tumo",Native.StageBackground.RenameModelTextures(bytes,replacements));
                return native;
            }
            if(!Path.GetExtension(path).Equals(".obj",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请选择 OBJ 或 TUMO 模型");
            var result=new Result{Name=AssetName(path)};
            var positions=new List<Vector3>();
            var uvs=new List<Vector2>();
            var surfaces=new List<Surface>();
            var materials=new Dictionary<string,string>();
            var current=new Surface();surfaces.Add(current);
            int lineNumber=0,faceVertices=0;
            foreach(string raw in File.ReadLines(path))
            {
                lineNumber++;
                string line=raw.Split('#')[0].Trim();
                var words=Words(line);if(words.Length==0)continue;
                try
                {
                    switch(words[0])
                    {
                        case "v":
                            if(words.Length<4)throw new FormatException();
                            positions.Add(new Vector3(Number(words[1]),Number(words[2]),Number(words[3])));
                            if(positions.Count>1000000)throw new InvalidDataException("模型顶点过多，请先简化");
                            break;
                        case "vt":
                            if(words.Length<3)throw new FormatException();
                            uvs.Add(new Vector2(Number(words[1]),Number(words[2])));break;
                        case "mtllib":
                            ReadMaterials(Path.Combine(Path.GetDirectoryName(path),line.Substring(6).Trim().Trim('"')),materials);break;
                        case "usemtl":
                            current=new Surface{Material=line.Substring(6).Trim()};surfaces.Add(current);break;
                        case "f":
                            if(words.Length<4||words.Length>4097)throw new InvalidDataException("面必须至少有三个顶点，最多4096个");
                            var corners=new Corner[words.Length-1];
                            for(int i=1;i<words.Length;i++)
                            {
                                var indices=words[i].Split('/');
                                corners[i-1]=new Corner{Position=Index(indices[0],positions.Count),
                                    UV=indices.Length>1&&indices[1].Length>0?uvs[Index(indices[1],uvs.Count)]:Vector2.zero};
                            }
                            faceVertices+=corners.Length;
                            if(faceVertices>3000000)throw new InvalidDataException("模型面过多，请先简化");
                            current.Faces.AddRange(Triangulate(corners,positions));break;
                    }
                }
                catch(Exception ex) when(ex is FormatException||ex is IndexOutOfRangeException||ex is ArgumentOutOfRangeException)
                {throw new InvalidDataException("OBJ 第 "+lineNumber+" 行格式无效",ex);}
            }
            surfaces.RemoveAll(s=>s.Faces.Count==0);
            if(surfaces.Count==0)throw new InvalidDataException("模型没有可显示的面");
            foreach(var surface in surfaces)
            {
                if(surface.Material==null||!materials.TryGetValue(surface.Material,out string texture))continue;
                surface.Texture=result.Name+"_贴图"+result.Files.Count;
                result.Files[surface.Texture+".png"]=ReadImage(texture);
            }
            result.Files[result.Name+".tumo"]=Encode(positions,surfaces);
            return result;
        }
        static int Index(string text,int count)
        {
            int value=int.Parse(text,Invariant);
            int index=value>0?value-1:count+value;
            if(value==0||index<0||index>=count)throw new InvalidDataException("OBJ 顶点或贴图坐标索引越界");
            return index;
        }
        static void ReadMaterials(string path,Dictionary<string,string> materials)
        {
            if(!File.Exists(path))throw new FileNotFoundException("找不到模型材质文件",path);
            string name=null;
            foreach(string raw in File.ReadLines(path))
            {
                string line=raw.Trim();
                if(line.StartsWith("newmtl "))name=line.Substring(7).Trim();
                if(name==null||!line.StartsWith("map_Kd "))continue;
                string texture=line.Substring(7).Trim().Trim('"');
                if(texture.StartsWith("-"))throw new InvalidDataException("贴图包含未支持的 MTL 参数，请将 map_Kd 改为图片路径");
                materials[name]=Path.Combine(Path.GetDirectoryName(path),texture);
            }
        }
        static float Cross(Vector2 a,Vector2 b,Vector2 c)=>(b.x-a.x)*(c.y-a.y)-(b.y-a.y)*(c.x-a.x);
        static IEnumerable<Corner[]> Triangulate(Corner[] corners,List<Vector3> positions)
        {
            // Project onto the dominant plane, then clip ears to retain concave OBJ faces.
            Vector3 normal=Vector3.zero;
            for(int i=0;i<corners.Length;i++)
            {
                var a=positions[corners[i].Position];var b=positions[corners[(i+1)%corners.Length].Position];
                normal+=new Vector3((a.y-b.y)*(a.z+b.z),(a.z-b.z)*(a.x+b.x),(a.x-b.x)*(a.y+b.y));
            }
            int axis=Math.Abs(normal.x)>Math.Abs(normal.y)?0:1;
            if(Math.Abs(normal.z)>Math.Abs(normal[axis]))axis=2;
            var points=corners.Select(c=>{var p=positions[c.Position];return axis==0?new Vector2(p.y,p.z):axis==1?new Vector2(p.x,p.z):new Vector2(p.x,p.y);}).ToArray();
            float area=0;
            for(int i=0;i<points.Length;i++)area+=points[i].x*points[(i+1)%points.Length].y-points[(i+1)%points.Length].x*points[i].y;
            if(Math.Abs(area)<1e-10f)throw new InvalidDataException("模型含退化的面");
            float sign=area>0?1:-1;
            var remaining=Enumerable.Range(0,corners.Length).ToList();
            while(remaining.Count>3)
            {
                bool clipped=false;
                for(int j=0;j<remaining.Count;j++)
                {
                    int a=remaining[(j+remaining.Count-1)%remaining.Count],b=remaining[j],c=remaining[(j+1)%remaining.Count];
                    if(Cross(points[a],points[b],points[c])*sign<=1e-10f)continue;
                    if(remaining.Any(p=>p!=a&&p!=b&&p!=c&&Cross(points[a],points[b],points[p])*sign>=0&&
                        Cross(points[b],points[c],points[p])*sign>=0&&Cross(points[c],points[a],points[p])*sign>=0))continue;
                    yield return new[]{corners[a],corners[b],corners[c]};
                    remaining.RemoveAt(j);clipped=true;break;
                }
                if(!clipped)throw new InvalidDataException("模型含自交或重复顶点的面，请先在建模软件中三角化");
            }
            yield return remaining.Select(i=>corners[i]).ToArray();
        }
        internal static Result Image(string path,float width)
        {
            byte[] png=ReadImage(path,out int pixelWidth,out int pixelHeight);
            var result=new Result{Name=AssetName(path)};
            result.Files[result.Name+".png"]=png;
            result.Files[result.Name+".tumo"]=ImageModel(result.Name,pixelWidth,pixelHeight,width);
            return result;
        }
        internal static byte[] ImageModel(string name,int pixelWidth,int pixelHeight,float width)
        {
            if(width<=0||float.IsNaN(width)||float.IsInfinity(width))throw new InvalidDataException("图片宽度必须大于零");
            if(pixelWidth<=0||pixelHeight<=0)throw new InvalidDataException("图片尺寸无效");
            float height=width*pixelHeight/pixelWidth;
            var surface=new Surface{Texture=name};
            var positions=new List<Vector3>{new Vector3(-width/2,-height/2,0),new Vector3(width/2,-height/2,0),
                new Vector3(width/2,height/2,0),new Vector3(-width/2,height/2,0)};
            surface.Faces.Add(new[]{new Corner{Position=0,UV=new Vector2(0,0)},new Corner{Position=1,UV=new Vector2(1,0)},
                new Corner{Position=2,UV=new Vector2(1,1)},new Corner{Position=3,UV=new Vector2(0,1)}});
            return Encode(positions,new[]{surface});
        }
        static byte[] ReadImage(string path)=>ReadImage(path,out _,out _);
        static byte[] ReadImage(string path,out int width,out int height)
        {
            if(new FileInfo(path).Length>32L*1024*1024)throw new InvalidDataException("图片超过 32 MB");
            var texture=new Texture2D(2,2,TextureFormat.RGBA32,false);
            try
            {
                if(!texture.LoadImage(File.ReadAllBytes(path)))throw new InvalidDataException("图片格式不支持，请选择 PNG 或 JPG");
                width=texture.width;height=texture.height;
                if(width>8192||height>8192)throw new InvalidDataException("图片尺寸超过 8192，请先缩小");
                return texture.EncodeToPNG();
            }
            finally {UnityEngine.Object.DestroyImmediate(texture);}
        }
        static byte[] Encode(IList<Vector3> positions,IList<Surface> surfaces)
        {
            using(var stream=new MemoryStream())
            {
                Action<int> integer=v=>{var b=new byte[4];ChartDocument.PutI(b,0,v);stream.Write(b,0,4);};
                Action<float> number=v=>integer(BitConverter.SingleToInt32Bits(v));
                var textures=surfaces.Where(s=>s.Texture!=null).Select(s=>s.Texture).Distinct().ToList();
                integer(1);integer(textures.Count);
                foreach(string texture in textures)
                {byte[] b=Encoding.UTF8.GetBytes(texture);if(b.Length>255)throw new InvalidDataException("贴图名过长");stream.WriteByte((byte)b.Length);stream.Write(b,0,b.Length);}
                integer(positions.Count);
                foreach(var p in positions){number(p.x);number(p.y);number(p.z);}
                stream.Write(new byte[32],0,32);
                integer(surfaces.Count);
                foreach(var surface in surfaces)
                {
                    integer(0);integer(surface.Texture==null?-1:textures.IndexOf(surface.Texture));
                    integer(surface.Faces.Sum(f=>f.Length));integer(surface.Faces.Count);
                    foreach(var face in surface.Faces)
                    {
                        integer(face.Length);
                        foreach(var c in face){integer(c.Position);number(c.UV.x);number(1-c.UV.y);}
                    }
                }
                var edges=new HashSet<long>();
                foreach(var surface in surfaces)foreach(var face in surface.Faces)
                    for(int i=0;i<face.Length;i++)
                    {
                        int a=face[i].Position,b=face[(i+1)%face.Length].Position;
                        edges.Add(((long)Math.Min(a,b)<<32)|(uint)Math.Max(a,b));
                    }
                integer(edges.Count);
                foreach(long edge in edges){integer((int)(edge>>32));integer((int)edge);}
                integer(0);return stream.ToArray();
            }
        }
    }
}
