using System;
using System.IO;
using System.Linq;
using GCEditor;

static class OsuImportRegression
{
    static int checks;
    static string output;
    static void Check(bool ok,string label)
    {if(!ok)throw new Exception(label);checks++;Console.WriteLine("PASS "+label);}
    static void Fails(Action action,string label)
    {bool failed=false;try{action();}catch(InvalidDataException){failed=true;}Check(failed,label);}
    static string Write(string name,string text)
    {string path=Path.Combine(output,name);File.WriteAllText(path,text);return path;}
    const string Mania="osu file format v14\n[General]\nMode:3\nAudioFilename:music.wav\n{lead}"+
        "[Metadata]\nTitle:Offset regression\nVersion:4K\n[Difficulty]\nCircleSize:4\n"+
        "[TimingPoints]\n250,500,4,2,1,80,1,0\n1500,400,4,2,1,80,1,0\n"+
        "[HitObjects]\n64,192,1000,1,0,0:0:0:0:\n448,192,1000,1,0,0:0:0:0:\n"+
        "192,192,1250,128,0,2250:0:0:0:0:\n";
    static int Main(string[] args)
    {
        try
        {
            output=Path.GetFullPath(args[0]);Directory.CreateDirectory(output);
            File.WriteAllBytes(Path.Combine(output,"music.wav"),new byte[0]);
            var baseline=OsuImport.Load(Write("baseline.osu",Mania.Replace("{lead}","")));
            Check(baseline.AudioOffset==0&&baseline.Notes[0].Time==1000,"missing lead-in preserves original audio clock");
            Check(baseline.BeatGridOffset==250&&Math.Abs(baseline.Time(0)-250)<.001&&
                Math.Abs(baseline.Beat(750)-1)<.001,"first osu timing offset anchors snapping instead of song zero");
            Check(baseline.Notes[0].Time==baseline.Notes[1].Time&&baseline.Notes[0].Lane==0&&baseline.Notes[1].Lane==3,
                "mania simultaneous notes and columns retained");
            var doc=OsuImport.Load(Write("delayed.osu",Mania.Replace("{lead}","AudioLeadIn:750\nPreviewTime:12345\n")));
            Check(doc.AudioOffset==750,"osu AudioLeadIn imported as editor audio offset");
            Check(doc.BeatGridOffset==1000&&Math.Abs(doc.Time(0)-1000)<.001&&Math.Abs(doc.Beat(1000))<.001,
                "lead-in shifts both audio delay and beat grid origin");
            foreach(double at in new[]{0d,500d,1000d,2000d,2250d,3000d})
                Check(Math.Abs(doc.Time(doc.Beat(at))-at)<.001,"beat grid conversion remains inverse through BPM changes "+at);
            Check(doc.Notes.Select(n=>n.Time-doc.AudioOffset).SequenceEqual(baseline.Notes.Select(n=>n.Time)),
                "all notes stay aligned to original audio");
            Check(doc.Tempos.Where(t=>t.Time>0).Select(t=>t.Time-doc.AudioOffset).SequenceEqual(new[]{250d,1500d}),
                "timing point offsets and BPM changes receive same pre-roll");
            Check(doc.Tempos[0].Time==0&&doc.Tempos[0].Bpm==120,"initial tempo at zero remains valid");
            Check(Math.Abs(doc.NoteEnd(doc.Notes[2])-doc.AudioOffset-2250)<.001,"hold end across tempo change stays aligned");
            Check(doc.Notes[2].Duration==baseline.Notes[2].Duration,"pre-roll does not change hold length");
            Check(doc.AudioPath==Path.Combine(output,"music.wav"),"music association preserved");
            Check(doc.Length-baseline.Length==750&&doc.Rail[1].Time==doc.Length,"length and default rail include pre-roll");
            Check(doc.Validate().All(s=>!s.StartsWith("错误")),"delayed import passes chart validation");
            Check(doc.ImportSummary.Contains("750"),"import summary reports delay");
            var workspace=ChartDocument.Restore(doc.Snapshot());
            Check(workspace.AudioOffset==750&&workspace.Notes[2].Time==2000&&workspace.Tempos.Last().Time==2250,
                "workspace roundtrip preserves delay notes and timing");
            Check(workspace.BeatGridOffset==1000&&workspace.Time(0)==1000,"workspace retains imported beat grid offset");
            string nativePath=Write("delayed.bytes","");
            File.WriteAllBytes(nativePath,doc.SerializeChart());
            var native=ChartDocument.Load(nativePath);
            Check(native.Notes[0].Time==1750&&Math.Abs(native.NoteEnd(native.Notes[2])-3000)<.001,
                "native chart export retains shifted starts and hold end");
            var negative=OsuImport.Load(Write("negative.osu",Mania.Replace("{lead}","AudioLeadIn:750\n")
                .Replace(",1000,",",-100,").Replace(",1250,",",100,")));
            Check(negative.AudioOffset==750&&negative.Notes.Min(n=>n.Time)==650,
                "negative note normalization does not double-add pre-roll");
            var larger=OsuImport.Load(Write("earlier.osu",Mania.Replace("{lead}","AudioLeadIn:50\n")
                .Replace(",1000,",",-100,").Replace(",1250,",",100,")));
            Check(larger.AudioOffset==100&&larger.Notes.Min(n=>n.Time)==0,"negative notes extend pre-roll only when necessary");
            var fraction=OsuImport.Load(Write("fraction.osu",Mania.Replace("{lead}","AudioLeadIn:12.5\n")));
            Check(fraction.AudioOffset==12.5&&fraction.Notes[0].Time==1012.5,"fractional millisecond offset is retained in workspace");
            foreach(string value in new[]{"-1","NaN","Infinity","600001","oops"})
                Fails(()=>OsuImport.Load(Write("invalid.osu",Mania.Replace("{lead}","AudioLeadIn:"+value+"\n"))),
                    "invalid lead-in rejected: "+value);
            string taiko="osu file format v14\n[General]\nMode:1\nAudioFilename:music.wav\nAudioLeadIn:400\n"+
                "[Difficulty]\nSliderMultiplier:1.4\n[TimingPoints]\n0,500,4,2,1,80,1,0\n500,-50,4,2,1,80,0,0\n"+
                "[HitObjects]\n256,192,1000,1,0\n256,192,1500,1,12\n"+
                "256,192,2000,2,0,L|356:192,2,140\n256,192,3000,8,0,4000\n";
            var t=OsuImport.Load(Write("taiko.osu",taiko));
            Check(t.AudioOffset==400&&t.Notes.Select(n=>n.Type).SequenceEqual(new[]{1,9,5,4}),
                "taiko delay and native note conversions retained");
            Check(Math.Abs(t.NoteEnd(t.Notes[2])-t.AudioOffset-2500)<.001&&
                Math.Abs(t.NoteEnd(t.Notes[3])-t.AudioOffset-4000)<.001,"taiko roll and spinner lengths stay audio aligned");
            Check(t.Validate().All(s=>!s.StartsWith("错误")),"taiko delayed import validates");
            Console.WriteLine("SUMMARY checks="+checks+" failures=0");return 0;
        }
        catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
