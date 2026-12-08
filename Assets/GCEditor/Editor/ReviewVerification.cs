using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace GCEditor
{
    public static class ReviewVerification
    {
        public static void BuildAndRender()
        {
            NativeVerification.Run();
            string nativeReport=Path.GetFullPath(Path.Combine(Application.dataPath,"../Logs/NativeVerification/report.txt"));
            if(File.ReadAllLines(nativeReport).Any(line=>line.StartsWith("FAIL ")))
            {EditorApplication.Exit(1);return;}
            BuildPlayer.Build();
            string buildReport=Path.GetFullPath(Path.Combine(Application.dataPath,"../Logs/player-build.txt"));
            EditorApplication.Exit(File.ReadAllText(buildReport).StartsWith("Succeeded")?0:1);
        }
        [MenuItem("GCEditor/验证本轮修复")]
        public static void Run()
        {
            var lines=new List<string>();int failures=0;
            Action<bool,string> check=(ok,label)=>{lines.Add((ok?"PASS ":"FAIL ")+label);if(!ok)failures++;};
            try
            {
                foreach(string invalid in new[]{"{}","{\"Rail\":null}","{\"Notes\":[null]}"})
                {
                    bool rejected=false;try{ChartDocument.Restore(invalid);}catch(InvalidDataException){rejected=true;}
                    check(rejected,"incomplete workspace fails with a recoverable data error");
                }
                AudioImportVerification.Verify(check,Path.GetFullPath(Path.Combine(Application.dataPath,"../Logs/AudioImportVerification")));
            }
            catch(Exception error){check(false,error.ToString());}
            try
            {
                string output=Path.GetFullPath(Path.Combine(Application.dataPath,"../Logs/ReviewExport"));
                Directory.CreateDirectory(output);
                var duplicateTempo=ChartDocument.New();duplicateTempo.Tempos.Add(new Tempo());
                string duplicatePath=Path.Combine(output,"duplicate-tempo.bytes");duplicateTempo.Export(duplicatePath);
                var duplicateLoaded=ChartDocument.Load(duplicatePath);
                check(duplicateLoaded.Tempos.Count==2&&duplicateLoaded.SerializeChart().SequenceEqual(ChartDocument.Read(duplicatePath)),
                    "identical native BPM records remain exportable and byte exact");
                duplicateTempo.Tempos[1].Bpm=180;
                check(duplicateTempo.Validate().Any(line=>line.StartsWith("错误")),"conflicting BPM values at the same time remain rejected");
                foreach(string suffix in new[]{"_ext","_clip"})
                {
                    string path=Path.Combine(output,"conflict"+suffix+".bytes");
                    var document=ChartDocument.New();
                    document.ImportedAssets["probe.bin"]=new byte[]{1,2,3};
                    File.WriteAllBytes(path,new byte[]{4,5,6});
                    File.WriteAllBytes(ChartDocument.Stem(path)+suffix+".bytes",new byte[]{7,8,9});
                    string manifest=path+".gcassets";File.WriteAllText(manifest,"keep");
                    bool rejected=false;
                    try{document.Export(path);}catch(IOException){rejected=true;}
                    check(rejected&&File.ReadAllBytes(path).SequenceEqual(new byte[]{4,5,6})&&File.ReadAllText(manifest)=="keep"&&
                        !File.Exists(Path.Combine(path+".assets","probe.bin")),"stale "+suffix+" sidecar rejects export before changing chart or resources");
                }
                var data=DataFeatureVerification.Verify(Path.Combine(ChartDocument.ProtectedRoot,@"Assets\StreamingAssets\GrooveCoaster"),
                    Path.GetFullPath(Path.Combine(Application.dataPath,"../Logs/ReviewFeatures")));
                lines.AddRange(data);failures+=data.Count(l=>l.StartsWith("FAIL "));
            }
            catch(Exception error){check(false,error.ToString());}
            lines.Add("REVIEW failures="+failures);
            File.WriteAllLines(Path.GetFullPath(Path.Combine(Application.dataPath,"../Logs/review-results.txt")),lines);
            Debug.Log(lines.Last());
            if(Application.isBatchMode)
            {
                if(failures==0)Verification.Run();
                else EditorApplication.Exit(1);
            }
        }
    }
}
