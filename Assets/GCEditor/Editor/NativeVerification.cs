using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace GCEditor
{
    [InitializeOnLoad]
    static class NativeVerification
    {
        static NativeVerification()
        {
            string request=Path.GetFullPath(Path.Combine(Application.dataPath,"../UserSettings/native-verify.request"));
            if(File.Exists(request)){File.Delete(request);EditorApplication.delayCall+=Run;}
        }
        [MenuItem("GCEditor/验证原版场景")]
        internal static void Run()
        {
            var lines=new List<string>();int failures=0,exact=0,edited=0;
            Action<bool,string> check=(ok,message)=>{if(!ok)failures++;lines.Add((ok?"PASS ":"FAIL ")+message);};
            string root=Path.Combine(ChartDocument.ProtectedRoot,@"Assets\StreamingAssets\GrooveCoaster");
            string output=Path.GetFullPath(Path.Combine(Application.dataPath,"../Logs/NativeVerification"));Directory.CreateDirectory(output);
            var paths=new List<string>();
            try
            {
                foreach(string catalog in Directory.GetFiles(root,"catalog*.json").Where(p=>p.IndexOf("future",StringComparison.OrdinalIgnoreCase)<0))
                    foreach(var song in JObject.Parse(File.ReadAllText(catalog))["songs"])
                    {
                        var files=song["charts"].Select(c=>(string)c["file"]).Where(f=>f!=null).ToArray();
                        foreach(string file in new[]{files.FirstOrDefault(),files.LastOrDefault()}.Where(f=>f!=null).Distinct())
                        {
                            string path=Path.Combine(root,file);if(!File.Exists(path))continue;
                            try
                            {
                                var d=ChartDocument.Load(path);byte[] original=d.SerializeChart();
                                var s=StageDocument.Read(d);s.Save(d);
                                check(original.SequenceEqual(d.SerializeChart()),"stage exact "+file);exact++;
                                if(s.Props.Count==0)continue;
                                s=StageDocument.Read(d);s.Props[0].Vector(11,s.Props[0].Vector(11)+new Vector3(1,2,3));
                                s.Props.Add(s.Props[0].Clone());s.Props.Last().Parent=s.SupportsParents?0:-1;
                                s.Props.Last().Keys[1].Add(StageDocument.Key(1,1234,s.Props.Last()));
                                s.Models.Add("GCEditor_roundtrip_probe");s.Save(d);
                                byte[] changed=d.SerializeChart();
                                var native=Native.Chart.Preview(changed,d.Clip,d.SerializeExtension());
                                var reloaded=ChartDocument.Restore(d.Snapshot());
                                var reread=StageDocument.Read(reloaded);
                                check(reread.Props.Count==s.Props.Count&&reread.Props[0].Vector(11)==s.Props[0].Vector(11)&&
                                    reread.Models.Last()=="GCEditor_roundtrip_probe","stage changed "+file);
                                reread.Remove(reread.Props.Count-1);reread.Save(reloaded);
                                check(StageDocument.Read(reloaded).Props.Count==s.Props.Count-1,"stage removal "+file);
                                edited++;
                                if(paths.Count<3&&!paths.Any(p=>Path.GetDirectoryName(p)==Path.GetDirectoryName(path)))paths.Add(path);
                            }
                            catch(Exception error){check(false,file+" "+error.Message);}
                        }
                    }
                for(int type=1;type<=15;type++)
                {
                    var d=ChartDocument.New();var n=new Note{Type=type,Time=2000,Duration=1};d.Notes.Add(n);
                    check(ChartDocument.I(d.Record(n),55)==-1,"new note visible tint "+type);
                }
                foreach(string path in paths.Distinct().Take(3))
                {
                    var d=ChartDocument.Load(path);
                    using(var preview=new ChartScene())
                    {
                        preview.Ensure(d,root,1);check(preview.Error==null,"native preview load "+Path.GetFileName(path)+" "+preview.Error);
                        if(preview.Error!=null)continue;
                        double time=d.Notes.First(n=>n.Time>10000).Time/1000-.15;
                        preview.Update(time,16f/9);
                        var image=preview.Capture(1280,720);
                        var pixels=image.GetPixels32();
                        int distinct=pixels.Where((p,i)=>i%113==0).Select(p=>(p.r<<16)|(p.g<<8)|p.b).Distinct().Count();
                        check(distinct>8,"render has content "+distinct+" "+preview.Diagnostics());
                        File.WriteAllBytes(Path.Combine(output,Path.GetFileNameWithoutExtension(path)+".png"),image.EncodeToPNG());
                        UnityEngine.Object.DestroyImmediate(image);
                    }
                }
            }
            catch(Exception error){check(false,error.ToString());}
            lines.Add("SUMMARY exact="+exact+" edited="+edited+" failures="+failures);
            File.WriteAllLines(Path.Combine(output,"report.txt"),lines);
            Debug.Log("GCEDITOR_NATIVE_VERIFICATION exact="+exact+" edited="+edited+" failures="+failures);
        }
    }
}
