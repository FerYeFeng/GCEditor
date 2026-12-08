using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace GCEditor
{
    static class ChartTables
    {
        public static List<byte[]> Read(byte[] bytes,int stride)
        {
            if(bytes.Length==0)return new List<byte[]>();
            int count=ChartDocument.I(bytes,0);
            if(count<0||4L+(long)count*stride!=bytes.Length)throw new InvalidDataException("关键帧表长度无效。");
            return Enumerable.Range(0,count).Select(i=>bytes.Skip(4+i*stride).Take(stride).ToArray()).ToList();
        }
        public static byte[] Write(List<byte[]> records,int stride)
        {
            if(records.Any(r=>r==null||r.Length!=stride))throw new InvalidDataException("关键帧记录长度无效。");
            var bytes=new byte[checked(4+records.Count*stride)];
            ChartDocument.PutI(bytes,0,records.Count);
            for(int i=0;i<records.Count;i++)Array.Copy(records[i],0,bytes,4+i*stride,stride);
            return bytes;
        }
        public static int DirectoryOffset(ChartDocument doc)
        {
            if(doc.Header.Length<52||ChartDocument.I(doc.Header,44)==0)return -1;
            int relative=ChartDocument.I(doc.Header,44)-ChartDocument.I(doc.Header,36);
            if(relative<0||relative>doc.Sections[9].Length-12)throw new InvalidDataException("扩展目录位置无效。");
            return relative;
        }
        public static void EnsureDirectory(ChartDocument doc)
        {
            if(DirectoryOffset(doc)>=0)return;
            byte[] header=new byte[52];Array.Copy(doc.Header,header,Math.Min(doc.Header.Length,header.Length));
            doc.Header=header;
            int start=header.Length;
            for(int i=0;i<10;i++){ChartDocument.PutI(header,i*4,start);start+=doc.Sections[i].Length;}
            int relative=doc.Sections[9].Length;
            var data=doc.Sections[9];Array.Resize(ref data,data.Length+24);
            ChartDocument.PutI(data,relative,12);
            ChartDocument.PutI(data,relative+4,16);
            ChartDocument.PutI(data,relative+8,20);
            doc.Sections[9]=data;
            ChartDocument.PutI(header,44,ChartDocument.I(header,36)+relative);
            ChartDocument.PutI(header,48,Math.Max(0x29cf,ChartDocument.I(header,48)));
        }
        static int TableOffset(ChartDocument doc,int slot)
        {
            int directory=DirectoryOffset(doc);
            if(directory<0)return -1;
            int relative=ChartDocument.I(doc.Sections[9],directory+slot*4);
            long offset=(long)directory+relative;
            if(relative<0||offset>doc.Sections[9].Length-4)throw new InvalidDataException("扩展表位置无效。");
            return (int)offset;
        }
        public static List<byte[]> Extension(ChartDocument doc,int slot,int stride)
        {
            int offset=TableOffset(doc,slot);
            if(offset<0)return new List<byte[]>();
            byte[] bytes=doc.Sections[9];int count=ChartDocument.I(bytes,offset);
            if(count<0||offset+4L+(long)count*stride>bytes.Length)throw new InvalidDataException("扩展表长度无效。");
            return Enumerable.Range(0,count).Select(i=>bytes.Skip(offset+4+i*stride).Take(stride).ToArray()).ToList();
        }
        public static void WriteExtension(ChartDocument doc,int slot,List<byte[]> records,int stride)
        {
            if(slot==1&&stride==21)
            {
                records=records.Select(r=>(byte[])r.Clone()).ToList();
                NormalizeBackgroundTransitions(Read(doc.Sections[8],22),records);
            }
            EnsureDirectory(doc);
            int directory=DirectoryOffset(doc),offset=TableOffset(doc,slot);
            byte[] table=Write(records,stride),bytes=(byte[])doc.Sections[9].Clone();
            int previous=ChartDocument.I(bytes,offset);
            if(previous!=records.Count||offset+table.Length>bytes.Length)
            {
                offset=bytes.Length;Array.Resize(ref bytes,checked(bytes.Length+table.Length));
                ChartDocument.PutI(bytes,directory+slot*4,offset-directory);
            }
            Array.Copy(table,0,bytes,offset,table.Length);doc.Sections[9]=bytes;
        }
        public static List<byte[]> BackgroundPoints(ChartDocument doc,List<byte[]> corners)
        {
            var points=Extension(doc,1,21);
            if(points.Count==corners.Count)return points;
            return corners.Select(DefaultBackgroundPoints).ToList();
        }
        public static byte[] DefaultBackgroundPoints(byte[] corners)
        {
            var result=new byte[21];
            int[][] groups={new[]{0,1,2,3},new[]{0,1},new[]{2,3},new[]{0,2},new[]{1,3}};
            for(int i=0;i<groups.Length;i++)
                for(int channel=0;channel<4;channel++)
                    result[1+i*4+channel]=(byte)(groups[i].Sum(c=>corners[4+c*4+channel])/groups[i].Length);
            return result;
        }
        public static byte[] NewBackgroundPoints(byte[] corners,byte[] previous=null)
        {
            var points=previous==null?DefaultBackgroundPoints(corners):(byte[])previous.Clone();
            if(points[0]!=0)return points;
            points[0]=1;
            int[][] pairs={new[]{1,2},new[]{0,1},new[]{2,3},new[]{0,2},new[]{1,3}};
            for(int p=0;p<5;p++)for(int c=0;c<4;c++)
                points[1+p*4+c]=(byte)((corners[4+pairs[p][0]*4+c]+corners[4+pairs[p][1]*4+c])/2);
            return points;
        }
        // Keep the original quad's diagonal (top-right to bottom-left) when subdividing.
        internal static bool NormalizeBackgroundTransitions(IList<byte[]> frames,IList<byte[]> points)
        {
            if(frames.Count!=points.Count)return false;
            var nine=points.Select(p=>p[0]!=0).ToArray();
            var order=Enumerable.Range(0,frames.Count).OrderBy(i=>ChartDocument.I(frames[i],0)).ToArray();
            for(int at=0;at<order.Length;)
            {
                int end=at;
                while(end+1<order.Length&&frames[order[end]][20]!=0&&
                    ChartDocument.I(frames[order[end+1]],0)>ChartDocument.I(frames[order[end]],0))end++;
                if(Enumerable.Range(at,end-at+1).Any(i=>nine[order[i]]))
                    for(int i=at;i<=end;i++)nine[order[i]]=true;
                at=end+1;
            }
            bool changed=false;
            int[][] pairs={new[]{1,2},new[]{0,1},new[]{2,3},new[]{0,2},new[]{1,3}};
            for(int i=0;i<frames.Count;i++)
            {
                if(!nine[i]||points[i][0]!=0)continue;
                points[i][0]=1;changed=true;
                for(int p=0;p<5;p++)for(int c=0;c<4;c++)
                    points[i][1+p*4+c]=(byte)((frames[i][4+pairs[p][0]*4+c]+frames[i][4+pairs[p][1]*4+c])/2);
            }
            return changed;
        }
    }

    sealed class NoteTimingDocument
    {
        public readonly List<byte[]>[] Tables=Enumerable.Range(0,4).Select(_=>new List<byte[]>()).ToArray();
        byte[] suffix;
        public static NoteTimingDocument Read(ChartDocument doc,bool extension=false)
        {
            var result=new NoteTimingDocument();
            byte[] bytes=extension?doc.ExtensionBytes:doc.Sections[0];
            if(bytes==null)throw new InvalidDataException("没有扩展音符表。");
            int offset=extension?6:14+ChartDocument.U16(bytes,12)*8;
            if(offset==bytes.Length)
            {
                for(int i=1;i<=2;i++){var key=new byte[12];ChartDocument.PutF(key,8,.5f);result.Tables[i].Add(key);}
                result.suffix=DefaultStyle();return result;
            }
            for(int table=0;table<4;table++)
            {
                int count=ChartDocument.U16(bytes,offset);offset+=2;
                if(count>32767||offset+12L*count>bytes.Length)throw new InvalidDataException("音符时间表无效。");
                for(int i=0;i<count;i++){result.Tables[table].Add(bytes.Skip(offset).Take(12).ToArray());offset+=12;}
            }
            result.suffix=extension?Array.Empty<byte>():bytes.Skip(offset).ToArray();
            return result;
        }
        public static byte[] DefaultStyle()
        {
            var style=new byte[25];ChartDocument.PutF(style,4,8);
            for(int i=8;i<16;i++)style[i]=255;
            return style;
        }
        public void Save(ChartDocument doc,bool extension=false)
        {
            using(var stream=new MemoryStream())
            {
                byte[] bytes=extension?doc.ExtensionBytes:doc.Sections[0];
                int prefix=extension?6:14+ChartDocument.U16(bytes,12)*8;
                stream.Write(bytes,0,prefix);
                foreach(var table in Tables)
                {
                    if(table.Count>32767)throw new InvalidDataException("音符时间表最多 32767 帧。");
                    stream.WriteByte((byte)(table.Count>>8));stream.WriteByte((byte)table.Count);
                    foreach(var key in table)stream.Write(key,0,12);
                }
                if(extension)
                {
                    int notesStart=doc.ExtensionRecordsStart-8;
                    if(notesStart<6||notesStart>bytes.Length)throw new InvalidDataException("扩展音符起点无效。");
                    int newStart=(int)stream.Length+8;
                    stream.Write(bytes,notesStart,bytes.Length-notesStart);
                    byte[] next=stream.ToArray();
                    int delta=newStart-doc.ExtensionRecordsStart;
                    ChartDocument.PutI(next,1,ChartDocument.I(bytes,1)+delta);
                    doc.ExtensionRecordsStart=newStart;doc.ExtensionBytes=next;
                }
                else
                {stream.Write(suffix,0,suffix.Length);doc.Sections[0]=stream.ToArray();}
            }
        }
        public static void EnableExtension(ChartDocument doc)
        {
            if(doc.ExtensionBytes!=null)return;
            // Tag, block length, format, four empty timing tables, note header.
            var bytes=new byte[22];bytes[0]=2;bytes[5]=1;
            ChartDocument.PutI(bytes,1,17);
            doc.ExtensionBytes=bytes;doc.ExtensionRecordsStart=22;
            var timing=Read(doc,true);
            for(int i=1;i<=2;i++){var key=new byte[12];ChartDocument.PutF(key,8,.5f);timing.Tables[i].Add(key);}
            timing.Save(doc,true);
        }
    }
}
