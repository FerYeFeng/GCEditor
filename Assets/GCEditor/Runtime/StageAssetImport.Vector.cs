using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace GCEditor
{
    static partial class StageAssetImport
    {
        internal static bool[] ColorMask(Color32[] pixels,int width,int height,Color32 color,float tolerance)
        {
            if(width<1||height<1||pixels==null||pixels.Length!=(long)width*height||
                float.IsNaN(tolerance)||tolerance<0||tolerance>1)
                throw new InvalidDataException("图片尺寸或颜色容差无效");
            var mask=new bool[pixels.Length];double limit=tolerance*tolerance*3*255*255;
            for(int i=0;i<pixels.Length;i++)
            {
                var p=pixels[i];int r=p.r-color.r,g=p.g-color.g,b=p.b-color.b;
                mask[i]=p.a>=16&&r*r+g*g+b*b<=limit;
            }
            return mask;
        }
        internal static Result VectorImage(bool[] mask,int width,int height,float worldWidth,string name)
        {
            if(width<1||height<1||width>1024||height>1024||mask==null||mask.Length!=(long)width*height||
                worldWidth<=0||float.IsNaN(worldWidth)||float.IsInfinity(worldWidth))
                throw new InvalidDataException("矢量网格尺寸无效");
            var positions=new List<Vector3>();var surface=new Surface();
            var vertices=new Dictionary<(int,int),int>();
            int Vertex(int x,int y)
            {
                if(vertices.TryGetValue((x,y),out int index))return index;
                index=positions.Count;vertices.Add((x,y),index);
                positions.Add(new Vector3((x-width*.5f)*worldWidth/width,(y-height*.5f)*worldWidth/width,0));
                return index;
            }
            void Face(int x,int right,int bottom,int top)
            {
                int a=Vertex(x,bottom),b=Vertex(right,bottom),c=Vertex(right,top),d=Vertex(x,top);
                surface.Faces.Add(new[]{new Corner{Position=a},new Corner{Position=b},new Corner{Position=c}});
                surface.Faces.Add(new[]{new Corner{Position=a},new Corner{Position=c},new Corner{Position=d}});
            }
            // Merge identical horizontal runs vertically. Holes and disconnected color islands remain empty.
            var runs=new Dictionary<(int,int),int>();
            for(int y=0;y<=height;y++)
            {
                var current=new Dictionary<(int,int),int>();
                if(y<height)for(int x=0;x<width;)
                {
                    if(!mask[y*width+x]){x++;continue;}
                    int start=x;while(x<width&&mask[y*width+x])x++;
                    current[(start,x)]=runs.TryGetValue((start,x),out int bottom)?bottom:y;
                }
                foreach(var run in runs)
                    if(!current.ContainsKey(run.Key))Face(run.Key.Item1,run.Key.Item2,run.Value,y);
                runs=current;
            }
            if(surface.Faces.Count==0)throw new InvalidDataException("没有提取到颜色，请重新取色或增加容差");
            var result=new Result{Name=AssetName(name+"_矢量")};
            result.Files[result.Name+".tumo"]=Encode(positions,new[]{surface});
            return result;
        }
        internal static byte[] MeshObj(byte[] data)
        {
            Native.StageBackground.ModelTextureNames(data);
            var reader=new Native.StageReader(data);var text=new StringBuilder("# GCEditor mesh\n");
            int offset=1,groups=reader.Count(12);
            for(int group=0;group<groups;group++)
            {
                int textures=reader.Count(1);for(int i=0;i<textures;i++)reader.String();
                int count=reader.Count(12);
                var lines=new HashSet<long>();
                void AddLine(int a,int b)
                {
                    if(a<0||b<0||a>=count||b>=count)throw new InvalidDataException("网格边索引越界");
                    if(a!=b)lines.Add(((long)Math.Min(a,b)<<32)|(uint)Math.Max(a,b));
                }
                for(int i=0;i<count;i++)
                {
                    var v=reader.Vector();
                    text.AppendFormat(Invariant,"v {0:R} {1:R} {2:R}\n",v.x,v.y,v.z);
                }
                reader.Skip(32);int batches=reader.Count(16);
                for(int batch=0;batch<batches;batch++)
                {
                    reader.Int();reader.Int();reader.Int();int faces=reader.Count(4);
                    for(int face=0;face<faces;face++)
                    {
                        int countFace=reader.Count(12);
                        if(countFace<2)throw new InvalidDataException("网格面顶点不足");
                        var faceIndices=new int[countFace];
                        for(int i=0;i<countFace;i++)
                        {
                            int index=reader.Int();reader.Skip(8);
                            if(index<0||index>=count)throw new InvalidDataException("网格索引越界");
                            faceIndices[i]=index;
                        }
                        if(countFace==2)AddLine(faceIndices[0],faceIndices[1]);
                        else
                        {
                            text.Append("f");
                            foreach(int index in faceIndices)text.Append(' ').Append(index+offset);
                            text.Append('\n');
                        }
                    }
                }
                int edges=reader.Count(8);
                for(int i=0;i<edges;i++)
                {
                    int a=reader.Int(),b=reader.Int();
                    AddLine(a,b);
                }
                foreach(long edge in lines)
                    text.Append("l ").Append((int)(edge>>32)+offset).Append(' ').Append((int)edge+offset).Append('\n');
                int bones=reader.Count(61);
                for(int i=0;i<bones;i++)
                {reader.String();reader.Int();int children=reader.Count(4);reader.Skip(children*4);int weights=reader.Count(8);reader.Skip(weights*8);reader.Skip(48);}
                offset+=count;
            }
            return Encoding.UTF8.GetBytes(text.ToString());
        }
    }
}
