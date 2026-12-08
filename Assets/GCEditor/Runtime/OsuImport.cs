using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace GCEditor
{
    // osu file format: https://osu.ppy.sh/wiki/en/Client/File_formats/osu_(file_format)
    public static class OsuImport
    {
        sealed class Timing {public double Time,Beat;public bool Red;public int Line;}
        sealed class Hit {public string[] Fields;public double Time;public int Line;}
        static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
        static double Number(string value,int line)
        {
            if(!double.TryParse(value,NumberStyles.Float,Invariant,out double result)||double.IsNaN(result)||double.IsInfinity(result))
                throw new InvalidDataException("osu 第 "+line+" 行包含无效数值。");
            return result;
        }
        static int Integer(string value,int line)
        {
            double number=Number(value,line);
            if(number!=Math.Truncate(number)||number<int.MinValue||number>int.MaxValue)
                throw new InvalidDataException("osu 第 "+line+" 行需要有效整数。");
            return (int)number;
        }
        public static string FindAudio(string path)
        {
            string section="";
            foreach(string raw in File.ReadLines(path))
            {
                string line=raw.Trim();
                if(line.StartsWith("[")){section=line;continue;}
                if(section!="[General]")continue;
                int colon=line.IndexOf(':');
                if(colon<0||line.Substring(0,colon).Trim()!="AudioFilename")continue;
                string relative=line.Substring(colon+1).Trim().Trim('"').Replace('\\',Path.DirectorySeparatorChar);
                return string.IsNullOrEmpty(relative)?"":Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)),relative));
            }
            return "";
        }
        public static ChartDocument Load(string path)
        {
            var general=new Dictionary<string,string>();var metadata=new Dictionary<string,string>();var difficulty=new Dictionary<string,string>();
            var timing=new List<Timing>();var hits=new List<Hit>();
            string section="";int lineNumber=0;bool header=false;
            foreach(string raw in File.ReadLines(path))
            {
                lineNumber++;string line=raw.Trim().TrimStart('\ufeff');
                if(line.Length==0||line.StartsWith("//"))continue;
                if(!header)
                {
                    if(!line.StartsWith("osu file format v",StringComparison.Ordinal))throw new InvalidDataException("不是有效的 .osu 谱面。");
                    header=true;continue;
                }
                if(line.StartsWith("[")&&line.EndsWith("]")){section=line;continue;}
                if(section=="[General]"||section=="[Metadata]"||section=="[Difficulty]")
                {
                    int colon=line.IndexOf(':');if(colon<0)continue;
                    var values=section=="[General]"?general:section=="[Metadata]"?metadata:difficulty;
                    values[line.Substring(0,colon).Trim()]=line.Substring(colon+1).Trim();continue;
                }
                var fields=line.Split(',');
                if(section=="[TimingPoints]")
                {
                    if(fields.Length<2)throw new InvalidDataException("osu 第 "+lineNumber+" 行节奏点不完整。");
                    double beat=Number(fields[1],lineNumber);
                    bool red=fields.Length<7?beat>0:Integer(fields[6],lineNumber)==1;
                    if(beat==0||(red&&beat<=0)||(!red&&beat>=0))throw new InvalidDataException("osu 第 "+lineNumber+" 行节奏点无效。");
                    timing.Add(new Timing{Time=Number(fields[0],lineNumber),Beat=beat,Red=red,Line=lineNumber});
                }
                if(section=="[HitObjects]")
                {
                    if(fields.Length<5)throw new InvalidDataException("osu 第 "+lineNumber+" 行音符不完整。");
                    hits.Add(new Hit{Fields=fields,Time=Number(fields[2],lineNumber),Line=lineNumber});
                }
            }
            string Value(Dictionary<string,string> values,string name,string fallback="")=>values.TryGetValue(name,out var value)?value:fallback;
            int mode=Integer(Value(general,"Mode","0"),0);
            if(mode!=1&&mode!=3)throw new InvalidDataException("目前支持 osu!mania 和 osu!taiko 原生谱面，请选择对应模式的 .osu 文件。");
            if(hits.Count==0)throw new InvalidDataException("osu 谱面没有音符。");
            timing=timing.OrderBy(t=>t.Time).ThenBy(t=>t.Line).ToList();
            var redPoints=timing.Where(t=>t.Red).ToList();
            if(redPoints.Count==0)throw new InvalidDataException("osu 谱面缺少 BPM 节奏点。");
            var document=ChartDocument.New();
            double leadIn=Number(Value(general,"AudioLeadIn","0"),0);
            if(leadIn<0||leadIn>600000)throw new InvalidDataException("osu 音频前置延迟必须在 0–600000 ms 内。");
            // osu object/timing timestamps are relative to audio. Apply the pre-roll once to all tracks.
            double shift=Math.Max(leadIn,Math.Max(0,-hits.Min(h=>h.Time)));
            document.AudioOffset=shift;
            document.BeatGridOffset=redPoints[0].Time+shift;
            document.SourcePath=Path.GetFullPath(path);document.AudioPath=FindAudio(path);
            document.Title=Value(metadata,"TitleUnicode",Value(metadata,"Title",Path.GetFileNameWithoutExtension(path)))+
                " ["+Value(metadata,"Version",mode==3?"mania":"taiko")+"]";
            double Bpm(double beat)=>Math.Max(1,Math.Round(60000/beat));
            var initial=redPoints.LastOrDefault(t=>t.Time+shift<=0)??redPoints[0];
            document.Tempos.Clear();document.Tempos.Add(new Tempo{Time=0,Bpm=Bpm(initial.Beat)});
            foreach(var group in redPoints.Where(t=>t.Time+shift>0).GroupBy(t=>Math.Round(t.Time+shift)).OrderBy(g=>g.Key))
                document.Tempos.Add(new Tempo{Time=group.Key,Bpm=Bpm(group.Last().Beat)});
            int columns=mode==3?Integer(Value(difficulty,"CircleSize","4"),0):0;
            if(mode==3&&(columns<1||columns>18))throw new InvalidDataException("mania 键数必须为 1–18。");
            double multiplier=Number(Value(difficulty,"SliderMultiplier","1.4"),0);
            if(multiplier<=0)throw new InvalidDataException("osu 滑条速度必须大于零。");
            double beatLength=redPoints[0].Beat,sv=1,lastEnd=0;int timingIndex=0;
            foreach(var hit in hits.OrderBy(h=>h.Time))
            {
                while(timingIndex<timing.Count&&timing[timingIndex].Time<=hit.Time)
                {
                    var point=timing[timingIndex++];
                    if(point.Red){beatLength=point.Beat;sv=1;}else sv=Math.Max(.1,Math.Min(10,-100/point.Beat));
                }
                var f=hit.Fields;int bits=Integer(f[3],hit.Line),sound=Integer(f[4],hit.Line);
                double end=hit.Time;int type=1,lane=0;bool rim=(sound&(2|8))!=0,strong=(sound&4)!=0;
                if(mode==3)
                {
                    lane=Math.Max(0,Math.Min(columns-1,(int)Math.Floor(Number(f[0],hit.Line)*columns/512)));
                    if((bits&128)!=0)
                    {
                        if(f.Length<6)throw new InvalidDataException("mania 长按缺少结束时间，第 "+hit.Line+" 行。");
                        end=Number(f[5].Split(':')[0],hit.Line);type=3;
                    }
                    else if((bits&1)==0)throw new InvalidDataException("mania 包含不支持的音符，第 "+hit.Line+" 行。");
                }
                else if((bits&2)!=0)
                {
                    if(f.Length<8)throw new InvalidDataException("taiko 连打缺少长度，第 "+hit.Line+" 行。");
                    int spans=Integer(f[6],hit.Line);double distance=Number(f[7],hit.Line);
                    if(spans<1||distance<=0)throw new InvalidDataException("taiko 连打长度无效，第 "+hit.Line+" 行。");
                    end=hit.Time+distance*spans/(multiplier*100*sv)*beatLength;type=5;
                }
                else if((bits&8)!=0)
                {
                    if(f.Length<6)throw new InvalidDataException("taiko 转盘缺少结束时间，第 "+hit.Line+" 行。");
                    end=Number(f[5],hit.Line);type=4;
                }
                else if((bits&1)!=0){type=strong?9:1;lane=rim?1:0;}
                else throw new InvalidDataException("taiko 包含不支持的音符，第 "+hit.Line+" 行。");
                if(end<hit.Time||end+shift>int.MaxValue||hit.Time+shift>int.MaxValue||(type!=1&&type!=9&&end==hit.Time))
                    throw new InvalidDataException("osu 音符结束时间无效，第 "+hit.Line+" 行。");
                double time=hit.Time+shift;
                double gcBpm=(document.Tempos.LastOrDefault(t=>t.Time<=time)??document.Tempos[0]).Bpm;
                var note=new Note{Time=time,Type=type,Lane=lane,Duration=(end-hit.Time)*gcBpm/60000};
                if(mode==1)
                {
                    note.Raw=document.Record(note);
                    var color=rim?new Color32(70,175,255,255):new Color32(255,80,80,255);
                    note.Raw[55]=color.r;note.Raw[56]=color.g;note.Raw[57]=color.b;note.Raw[58]=color.a;
                }
                document.Notes.Add(note);lastEnd=Math.Max(lastEnd,end+shift);
            }
            document.Length=Math.Max(1000,lastEnd+2000);
            document.Rail[1].Time=document.Length;document.Rail[1].Position=new Vector3(0,0,(float)(document.Length*.002));
            string modeName=mode==3?"mania":"taiko";
            document.ImportSummary="osu!"+modeName+"："+document.Notes.Count+" 个音符。"+
                (mode==3?"键位与多键和弦已保留，和弦需整理为 GC 可玩编排。":"红蓝鼓点、大音符、连打与转盘已转换。")+
                "音频前置延迟 "+leadIn.ToString("0.###",Invariant)+" ms 已同步，编辑器音乐偏移 "+
                shift.ToString("0.###",Invariant)+" ms。"+
                "小节起点 "+document.BeatGridOffset.ToString("0.###",Invariant)+" ms。"+
                "BPM 按一代格式取整；音符起止时间保留。音效采样和故事板未导入。";
            return document;
        }
    }
}
