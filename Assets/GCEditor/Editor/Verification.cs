using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace GCEditor
{
    public static class Verification
    {
        static readonly List<string> results=new List<string>();
        static int failures;
        static void Assert(bool condition,string label)
        {
            results.Add((condition?"PASS ":"FAIL ")+label);
            if(!condition)failures++;
        }
        [MenuItem("GCEditor/运行验证")]
        public static void Run()
        {
            try
            {
                results.Clear();failures=0;
                string output=Path.GetFullPath(Path.Combine(Application.dataPath,"../Logs/Verification"));
                Directory.CreateDirectory(output);
                var d=ChartDocument.New();
                d.Tempos.Add(new Tempo{Time=10000,Bpm=180});
                Assert(Math.Abs(d.Time(d.Beat(14567))-14567)<.001,"tempo conversion across BPM change");
                for(int i=0;i<16;i++)d.Notes.Add(new Note{Time=1000+i*1000,Type=i,Duration=2,Yaw=i*22.5});
                d.Rail.Add(new RailPoint{Time=180000,Position=new Vector3(1,2,3)});
                d.Length=180000;
                string file=Path.Combine(output,"new.bytes");
                d.Export(file);
                var loaded=ChartDocument.Load(file);
                Assert(loaded.Notes.Count==16&&loaded.Tempos.Count==2&&loaded.Rail.Count==3,"new chart export and import");
                CheckNative(ChartDocument.Read(file));
                string gzip=Path.Combine(output,"compressed.dat.gz");d.Export(gzip);
                Assert(ChartDocument.Read(gzip).SequenceEqual(ChartDocument.Read(file)),"gzip export");
                var restored=ChartDocument.Restore(d.Snapshot());
                Assert(restored.Rail[2].Position==new Vector3(1,2,3)&&restored.SerializeChart().SequenceEqual(d.SerializeChart()),"workspace recovery preserves vectors and binary");
                bool guarded=false;
                try{ChartDocument.GuardOutput(ChartDocument.ProtectedRoot+@"\Assets\blocked.bytes");}catch(IOException){guarded=true;}
                Assert(guarded,"game project write protection");
                guarded=false;
                try{ChartDocument.GuardOutput(ChartDocument.ProtectedRoot+@"\..\GrooveCoaster\blocked.bytes");}catch(IOException){guarded=true;}
                Assert(guarded,"normalized path write protection");
                d.Notes[0].Time=-1;
                Assert(d.Validate().Any(x=>x.StartsWith("错误")),"reject negative note time");
                d.Notes[0].Time=1000;
                d.Tempos[0].Bpm=0;
                Assert(d.Validate().Any(x=>x.StartsWith("错误")),"reject zero BPM");
                string root=Path.Combine(ChartDocument.ProtectedRoot,@"Assets\StreamingAssets\GrooveCoaster");
                int roundtrip=0, edited=0, extension=0;
                foreach(string catalog in Directory.GetFiles(root,"catalog*.json"))
                {
                    var json=JObject.Parse(File.ReadAllText(catalog));
                    foreach(JObject song in (JArray)json["songs"]??new JArray())
                    {
                        var charts=((JArray)song["charts"]??new JArray()).OfType<JObject>()
                            .Select(c=>(string)c["file"]).Where(p=>p!=null&&(p.EndsWith(".bytes")||p.EndsWith(".dat")||p.EndsWith(".dat.gz"))).ToArray();
                        if(charts.Length==0)continue;
                        // Include easiest and hardest charts across every library song.
                        foreach(string relative in new[]{charts[0],charts[charts.Length-1]}.Distinct())
                        {
                            string path=Path.Combine(root,relative);if(!File.Exists(path))continue;
                            try
                            {
                                var chart=ChartDocument.Load(path);
                                byte[] original=ChartDocument.Read(path), encoded=chart.SerializeChart();
                                if(!original.SequenceEqual(encoded))
                                {
                                    int first=Enumerable.Range(0,Math.Min(original.Length,encoded.Length)).FirstOrDefault(i=>original[i]!=encoded[i]);
                                    Assert(false,"roundtrip "+relative+" first difference "+first+" lengths "+original.Length+"/"+encoded.Length);
                                }
                                else roundtrip++;
                                if(chart.ExtensionBytes!=null)
                                {
                                    byte[] ex=chart.SerializeExtension();
                                    if(!chart.ExtensionBytes.SequenceEqual(ex))
                                    {
                                        int diff=Enumerable.Range(0,Math.Min(ex.Length,chart.ExtensionBytes.Length)).FirstOrDefault(i=>ex[i]!=chart.ExtensionBytes[i]);
                                        Assert(false,"extension exact roundtrip "+relative+" difference "+diff);
                                    }
                                    extension++;
                                }
                                CheckNative(encoded);
                                if(chart.Notes.Count>0)
                                {
                                    chart.Notes[0].Time+=1;
                                    chart.Notes.Add(new Note{Time=chart.Length-500,Type=1});
                                    byte[] changed=chart.SerializeChart();CheckNative(changed);
                                    int noteStart=ChartDocument.I(changed,12);
                                    Assert(ChartDocument.I(changed,noteStart+4)==chart.Notes.Count(n=>!n.Extension),"edited note count "+relative);
                                    if(chart.Header.Length>=52 && ChartDocument.I(original,44)!=0)
                                    {
                                        int a=ChartDocument.I(original,44),b=ChartDocument.I(changed,44);
                                        Assert(original.Skip(a).SequenceEqual(changed.Skip(b)),"relocated trailing directory "+relative);
                                    }
                                    edited++;
                                }
                            }
                            catch(Exception e){Assert(false,relative+": "+e.Message);}
                        }
                    }
                }
                results.Add($"SUMMARY exact={roundtrip} edited={edited} extension={extension} failures={failures}");
                Assert(roundtrip>20,"sample size");
            }
            catch(Exception e){Assert(false,e.ToString());}
            string report=Path.GetFullPath(Path.Combine(Application.dataPath,"../Logs/verification.txt"));
            File.WriteAllLines(report,results);
            Debug.Log("GCEDITOR_VERIFICATION "+report+" failures="+failures);
            if(Application.isBatchMode)EditorApplication.Exit(failures==0?0:1);
        }
        static void CheckNative(byte[] bytes)
        {
            int header=ChartDocument.I(bytes,0),previous=header;
            if(header!=44&&header!=52)throw new InvalidDataException("header");
            for(int i=0;i<10;i++)
            {
                int p=ChartDocument.I(bytes,i*4);
                if(p<previous||p>bytes.Length)throw new InvalidDataException("section offset "+i);
                previous=p;
            }
            int notes=ChartDocument.I(bytes,12),end=ChartDocument.I(bytes,16);
            if(8L+ChartDocument.I(bytes,notes+4)*99L!=end-notes)throw new InvalidDataException("note count");
            int rail=ChartDocument.I(bytes,8);
            if(4L+ChartDocument.I(bytes,rail)*16L!=notes-rail)throw new InvalidDataException("rail count");
            foreach(var table in new[]{Tuple.Create(16,59),Tuple.Create(20,44),Tuple.Create(24,12),Tuple.Create(32,22)})
            {
                int a=ChartDocument.I(bytes,table.Item1),b=ChartDocument.I(bytes,table.Item1+4);
                if(a==b)continue;
                if(4L+ChartDocument.I(bytes,a)*table.Item2!=b-a)throw new InvalidDataException("stage table "+table.Item1);
            }
        }
        public static void Launch()
        {
            SceneEntry.Open();
        }
        public static void Special()
        {
            string root=Path.Combine(ChartDocument.ProtectedRoot,@"Assets\StreamingAssets\GrooveCoaster");
            var path=Directory.GetFiles(root,"sw_sepia_easy_1.bytes",SearchOption.AllDirectories).First();
            var d=ChartDocument.Load(path);
            File.WriteAllText(Path.GetFullPath(Path.Combine(Application.dataPath,"../Logs/special.txt")),
                string.Join("\n",d.Validate())+"\n"+d.Rail.Count+" points\n"+d.SerializeChart().SequenceEqual(ChartDocument.Read(path)));
            if(Application.isBatchMode)EditorApplication.Exit(0);
        }
    }
}
