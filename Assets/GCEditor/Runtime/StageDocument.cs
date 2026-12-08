using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace GCEditor
{
    // Keep unedited records and trailing extension tables byte exact.
    sealed class StageDocument
    {
        internal sealed class Prop
        {
            public byte[] Header=new byte[75];
            public List<byte[]>[] Keys=Enumerable.Range(0,5).Select(_=>new List<byte[]>()).ToArray();
            public int Parent=-1;
            public int Model {get=>ChartDocument.I(Header,0);set=>ChartDocument.PutI(Header,0,value);}
            public int Scene {get=>ChartDocument.I(Header,4);set=>ChartDocument.PutI(Header,4,value);}
            public Vector3 Vector(int offset)=>new Vector3(ChartDocument.F(Header,offset),ChartDocument.F(Header,offset+4),ChartDocument.F(Header,offset+8));
            public void Vector(int offset,Vector3 value)
            { ChartDocument.PutF(Header,offset,value.x);ChartDocument.PutF(Header,offset+4,value.y);ChartDocument.PutF(Header,offset+8,value.z); }
            public Color Color {get=>new Color(ChartDocument.F(Header,47),ChartDocument.F(Header,51),ChartDocument.F(Header,55),ChartDocument.F(Header,59));
                set {ChartDocument.PutF(Header,47,value.r);ChartDocument.PutF(Header,51,value.g);ChartDocument.PutF(Header,55,value.b);ChartDocument.PutF(Header,59,value.a);} }
            public Prop Clone()=>new Prop{Header=(byte[])Header.Clone(),Keys=Keys.Select(k=>k.Select(b=>(byte[])b.Clone()).ToList()).ToArray(),Parent=Parent};
        }
        public readonly List<string> Models=new List<string>(),Scenes=new List<string>();
        public readonly List<Prop> Props=new List<Prop>();
        public static readonly int[] Strides={7,18,18,18,10};
        byte[] tail;
        int prefixLength,directory=-1,parentTable=-1;
        int[] originalParents;
        public bool SupportsParents=>directory>=0;

        public static StageDocument Read(ChartDocument doc)
        {
            var result=new StageDocument();
            byte[] bytes=doc.Sections[9];
            using(var stream=new MemoryStream(bytes,false))
            {
                ReadNames(stream,result.Models);ReadNames(stream,result.Scenes);
                int count=ReadInt(stream);
                if(count<0||count>(stream.Length-stream.Position)/95)throw new InvalidDataException("背景物件表无效");
                for(int i=0;i<count;i++)
                {
                    var prop=new Prop{Header=ReadBytes(stream,75)};
                    for(int ch=0;ch<5;ch++)
                    {
                        int keys=ReadInt(stream);
                        if(keys<0||keys>(stream.Length-stream.Position)/Strides[ch])throw new InvalidDataException("背景关键帧表无效");
                        for(int j=0;j<keys;j++)prop.Keys[ch].Add(ReadBytes(stream,Strides[ch]));
                    }
                    result.Props.Add(prop);
                }
                result.prefixLength=(int)stream.Position;
                result.tail=ReadBytes(stream,(int)(stream.Length-stream.Position));
            }
            if(doc.Header.Length>=52&&ChartDocument.I(doc.Header,48)>=0x29cf&&ChartDocument.I(doc.Header,44)>0)
            {
                int dir=ChartDocument.I(doc.Header,44)-ChartDocument.I(doc.Header,36)-result.prefixLength;
                if(dir>=0&&dir+12<=result.tail.Length)
                {
                    result.directory=dir;
                    int parents=dir+ChartDocument.I(result.tail,dir+8);
                    if(parents>=0&&parents+4<=result.tail.Length&&ChartDocument.I(result.tail,parents)==result.Props.Count&&
                        parents+4L+2L*result.Props.Count<=result.tail.Length)
                    {
                        result.parentTable=parents;
                        for(int i=0;i<result.Props.Count;i++)result.Props[i].Parent=unchecked((short)ChartDocument.U16(result.tail,parents+4+i*2));
                    }
                }
            }
            result.originalParents=result.Props.Select(p=>p.Parent).ToArray();
            return result;
        }
        public void Save(ChartDocument doc)
        {
            byte[] prefix;
            using(var stream=new MemoryStream())
            {
                WriteNames(stream,Models);WriteNames(stream,Scenes);WriteInt(stream,Props.Count);
                foreach(var p in Props)
                {
                    stream.Write(p.Header,0,75);
                    foreach(var channel in p.Keys)
                    {
                        WriteInt(stream,channel.Count);
                        foreach(var key in channel)stream.Write(key,0,key.Length);
                    }
                }
                prefix=stream.ToArray();
            }
            var nextTail=(byte[])tail.Clone();
            bool parentsChanged=!Props.Select(p=>p.Parent).SequenceEqual(originalParents);
            if(parentsChanged&&directory>=0)
            {
                int target=parentTable;
                if(target<0||Props.Count!=originalParents.Length)
                {
                    target=nextTail.Length;
                    Array.Resize(ref nextTail,nextTail.Length+4+Props.Count*2);
                    ChartDocument.PutI(nextTail,directory+8,target-directory);
                }
                ChartDocument.PutI(nextTail,target,Props.Count);
                for(int i=0;i<Props.Count;i++)
                {
                    int parent=Props[i].Parent;
                    nextTail[target+4+i*2]=(byte)(parent>>8);nextTail[target+5+i*2]=(byte)parent;
                }
            }
            if(doc.Header.Length>=52&&ChartDocument.I(doc.Header,44)>0)
                ChartDocument.PutI(doc.Header,44,ChartDocument.I(doc.Header,44)+prefix.Length-prefixLength);
            doc.Sections[9]=prefix.Concat(nextTail).ToArray();
        }
        public bool CanParent(int child,int parent)
        {
            var visited=new HashSet<int>{child};
            while(parent>=0&&parent<Props.Count)
            {if(!visited.Add(parent))return false;parent=Props[parent].Parent;}
            return true;
        }
        public void Remove(int index)
        {
            int replacement=Props[index].Parent;
            Props.RemoveAt(index);
            foreach(var p in Props)
            {
                if(p.Parent==index)p.Parent=replacement;
                if(p.Parent>index)p.Parent--;
            }
        }
        public static byte[] Key(int channel,int time,Prop prop)
        {
            var key=new byte[Strides[channel]];
            ChartDocument.PutI(key,0,time);key[5]=1;
            if(channel==0)key[6]=1;
            else if(channel==4)
            {Color32 c=prop.Color;key[6]=c.r;key[7]=c.g;key[8]=c.b;key[9]=c.a;}
            else if(channel==2){ChartDocument.PutF(key,6,1);ChartDocument.PutF(key,10,1);ChartDocument.PutF(key,14,1);}
            return key;
        }
        internal static int UpsertKey(Prop prop,int channel,byte[] value)
        {
            int time=ChartDocument.I(value,0);
            var existing=prop.Keys[channel].FirstOrDefault(k=>ChartDocument.I(k,0)==time);
            var key=(byte[])value.Clone();
            if(existing!=null){key[4]=existing[4];key[5]=existing[5];}
            if(channel==0)key[5]=0;
            prop.Keys[channel]=KeyframeEditing.Apply(prop.Keys[channel],new[]{-1},new[]{key},false,true);
            return prop.Keys[channel].IndexOf(key);
        }
        internal static bool KeyChanged(Prop prop,int channel,byte[] value)
        {
            int time=ChartDocument.I(value,0);
            var previous=prop.Keys[channel].Where(k=>ChartDocument.I(k,0)<=time)
                .OrderBy(k=>ChartDocument.I(k,0)).LastOrDefault();
            if(previous==null)return true;
            // Flags and values matter; timestamps alone do not make a new property value.
            for(int i=4;i<value.Length;i++)if(previous[i]!=value[i])return true;
            return false;
        }
        static int ReadInt(Stream stream)=>ChartDocument.I(ReadBytes(stream,4),0);
        static byte[] ReadBytes(Stream stream,int size)
        {var b=new byte[size];if(stream.Read(b,0,size)!=size)throw new EndOfStreamException();return b;}
        static void WriteInt(Stream stream,int value)
        {var b=new byte[4];ChartDocument.PutI(b,0,value);stream.Write(b,0,4);}
        static void ReadNames(Stream stream,List<string> names)
        {
            int count=ReadInt(stream);
            if(count<0||count>stream.Length-stream.Position)throw new InvalidDataException("背景资源表无效");
            for(int i=0;i<count;i++){int size=stream.ReadByte();if(size<0)throw new EndOfStreamException();names.Add(Encoding.UTF8.GetString(ReadBytes(stream,size)));}
        }
        static void WriteNames(Stream stream,List<string> names)
        {
            WriteInt(stream,names.Count);
            foreach(string name in names)
            {var b=Encoding.UTF8.GetBytes(name);if(b.Length>255)throw new InvalidDataException("资源名过长");stream.WriteByte((byte)b.Length);stream.Write(b,0,b.Length);}
        }
    }
}
