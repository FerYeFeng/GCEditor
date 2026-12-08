using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace GCEditor
{
    public static class DataFeatureVerification
    {
        [MenuItem("GCEditor/验证编辑字段与数据保留")]
        public static void Run()
        {
            string root=Path.Combine(ChartDocument.ProtectedRoot,@"Assets\StreamingAssets\GrooveCoaster");
            string output=Path.GetFullPath(Path.Combine(Application.dataPath,"../Logs/FeatureVerification"));
            var report=Verify(root,output);
            File.WriteAllLines(Path.Combine(output,"report.txt"),report);
            Debug.Log(report.Last());
        }
        public static List<string> Verify(string libraryRoot,string output)
        {
            ChartDocument.GuardOutput(output);Directory.CreateDirectory(output);
            var report=new List<string>();int failures=0,exact=0,timing=0,stages=0;
            Action<bool,string> check=(passed,label)=>{if(!passed)failures++;report.Add((passed?"PASS ":"FAIL ")+label);};
            var fixtures=new List<string>();
            foreach(string catalog in Directory.GetFiles(libraryRoot,"catalog*.json").Where(p=>p.IndexOf("future",StringComparison.OrdinalIgnoreCase)<0))
                foreach(var song in JObject.Parse(File.ReadAllText(catalog))["songs"])
                {
                    var paths=song["charts"].Select(c=>(string)c["file"]).Where(p=>p!=null).ToArray();
                    fixtures.AddRange(new[]{paths.FirstOrDefault(),paths.LastOrDefault()}.Where(p=>p!=null)
                        .Distinct().Select(p=>Path.Combine(libraryRoot,p)).Where(File.Exists));
                }
            foreach(string path in fixtures.Distinct(StringComparer.OrdinalIgnoreCase))
                try
                {
                    var document=ChartDocument.Load(path);byte[] original=ChartDocument.Read(path);
                    check(original.SequenceEqual(document.SerializeChart()),"chart exact "+Path.GetFileName(path));exact++;
                    var mainTiming=NoteTimingDocument.Read(document);mainTiming.Save(document);
                    check(original.SequenceEqual(document.SerializeChart()),"main timing exact "+Path.GetFileName(path));
                    if(document.ExtensionBytes!=null)
                    {
                        byte[] originalExtension=(byte[])document.ExtensionBytes.Clone();
                        NoteTimingDocument.Read(document,true).Save(document,true);
                        check(originalExtension.SequenceEqual(document.SerializeExtension()),"extension timing exact "+Path.GetFileName(path));
                    }
                    timing++;
                    var scene=StageDocument.Read(document);scene.Save(document);
                    check(original.SequenceEqual(document.SerializeChart()),"stage after timing exact "+Path.GetFileName(path));stages++;
                }
                catch(Exception error){check(false,Path.GetFileName(path)+" "+error.Message);}
            try
            {
                check(typeof(GCEditorScene).BaseType==typeof(MonoBehaviour),"editor application is a scene MonoBehaviour");
                check(!typeof(GCEditorScene).Assembly.GetReferencedAssemblies().Any(a=>a.Name.StartsWith("UnityEditor",StringComparison.Ordinal)),
                    "runtime assembly has no UnityEditor references");
                var document=ChartDocument.New();
                var note=new Note{Time=3000,Type=2,Duration=1,Yaw=90,Pitch=15};
                note.Raw=document.Record(note);
                note.Raw[55]=255;note.Raw[56]=72;note.Raw[57]=36;note.Raw[58]=180;
                note.Raw[37]=1;ChartDocument.PutF(note.Raw,25,12);ChartDocument.PutI(note.Raw,63,2);ChartDocument.PutF(note.Raw,67,1);
                for(int offset=75;offset<=91;offset+=4)ChartDocument.PutI(note.Raw,offset,unchecked((int)0x7fc01234)+offset);
                document.Notes.Add(note);
                var camera=ChartTables.Read(document.Sections[4],59);
                var next=(byte[])camera[0].Clone();ChartDocument.PutI(next,0,4000);next[4]=4;next[5]=1;
                ChartDocument.PutF(next,31,8);ChartDocument.PutF(next,43,20);ChartDocument.PutF(next,47,25);ChartDocument.PutF(next,55,30);
                camera.Add(next);document.Sections[4]=ChartTables.Write(camera,59);
                var backgrounds=new List<byte[]>();
                for(int i=0;i<2;i++)
                {
                    var key=new byte[22];ChartDocument.PutI(key,0,1000+i*2000);key[20]=1;
                    for(int p=4;p<20;p++)key[p]=(byte)(p*7+i);
                    backgrounds.Add(key);
                }
                document.Sections[8]=ChartTables.Write(backgrounds,22);
                var points=backgrounds.Select(ChartTables.DefaultBackgroundPoints).ToList();
                points[0][0]=1;points[0][1]=212;
                ChartTables.WriteExtension(document,1,points,21);
                var stage=StageDocument.Read(document);
                stage.Models.Add("feature_probe");
                for(int i=0;i<2;i++)
                {
                    var prop=new StageDocument.Prop{Model=0,Scene=-1,Parent=i==1?0:-1,Color=Color.white};
                    prop.Vector(23,Vector3.one);prop.Vector(11,new Vector3(i*3,2,4));
                    for(int channel=0;channel<5;channel++)
                    {
                        var key=StageDocument.Key(channel,2500,prop);
                        prop.Keys[channel].Add(key);
                    }
                    stage.Props.Add(prop);
                }
                stage.Save(document);
                var timingEdit=NoteTimingDocument.Read(document);
                var timingKey=new byte[12];ChartDocument.PutI(timingKey,0,1500);ChartDocument.PutI(timingKey,4,1);ChartDocument.PutF(timingKey,8,95);
                timingEdit.Tables[1].Add(timingKey);timingEdit.Save(document);
                NoteTimingDocument.EnableExtension(document);
                var extra=new Note{Time=5000,Type=9,Extension=true};document.Notes.Add(extra);
                var extraTiming=NoteTimingDocument.Read(document,true);extraTiming.Tables[2].Add((byte[])timingKey.Clone());extraTiming.Save(document,true);
                byte[] expected=document.SerializeChart(),expectedExtension=document.SerializeExtension();
                string file=Path.Combine(output,"all-fields.bytes");document.Export(file);
                var loaded=ChartDocument.Load(file);
                check(expected.SequenceEqual(loaded.SerializeChart()),"combined fields export and reopen");
                check(expectedExtension.SequenceEqual(loaded.SerializeExtension()),"extension timing resize retains notes and blocks");
                check(loaded.Notes.Count==2&&loaded.Notes.Count(n=>n.Extension)==1,"main and extension notes stay separate");
                var parsed=Native.Chart.Preview(loaded.SerializeChart(),loaded.Clip,loaded.SerializeExtension());
                var native=parsed.Events.First(e=>e.Milliseconds==3000);
                check(unchecked((uint)native.ParameterA)==0xff4824b4,"authored note RGBA survives");
                check(native.MotionDistance==12&&native.ParameterC==2&&native.MotionAmplitude==1&&native.DirectionFlagsA==1,"note movement fields survive");
                check(Math.Abs(native.EarlyWindowMilliseconds-(95+native.BeatMilliseconds*.2f))<.001f,"millisecond timing window preserves native slide grace");
                check(document.Record(note).Skip(75).Take(20).SequenceEqual(loaded.Record(loaded.Notes.First(n=>!n.Extension)).Skip(75).Take(20)),"unparsed note bits stay exact");
                var reloadedCamera=ChartTables.Read(loaded.Sections[4],59);
                check(reloadedCamera[1].SequenceEqual(next),"camera pose, mode, transition and roll survive");
                var reloadedStage=StageDocument.Read(loaded);
                check(reloadedStage.SupportsParents&&reloadedStage.Props[1].Parent==0&&reloadedStage.Props[1].Keys.All(k=>k.Count==1),"model hierarchy and all five animation channels survive");
                check(ChartTables.Extension(loaded,1,21)[0].SequenceEqual(points[0]),"nine-point colors survive model and timing table growth");
                reloadedStage.Remove(0);reloadedStage.Save(loaded);
                loaded.Export(Path.Combine(output,"removed-parent.bytes"));
                var removed=ChartDocument.Load(Path.Combine(output,"removed-parent.bytes"));
                check(StageDocument.Read(removed).Props.Single().Parent==-1,"deleting a parent fixes child index");
                check(ChartTables.Extension(removed,1,21)[0].SequenceEqual(points[0]),"background extension survives parent table shrink");
                var snapshot=ChartDocument.Restore(document.Snapshot());
                check(snapshot.SerializeChart().SequenceEqual(expected)&&snapshot.SerializeExtension().SequenceEqual(expectedExtension),"workspace retains all editing fields");
                document.Sky.Frames.Add(new SkyFrame{Time=1000,Enabled=true,Spectrum=true,Rotation=170,Exposure=1,Panorama="sky.png"});
                document.Sky.Frames.Add(new SkyFrame{Time=3000,Enabled=true,Spectrum=true,Rotation=-170,Exposure=3,Panorama="other.png"});
                var midpoint=document.Sky.Sample(2000);
                check(Math.Abs(midpoint.Rotation-180)<.001&&Math.Abs(midpoint.Exposure-2)<.001&&midpoint.Panorama=="sky.png",
                    "sky interpolates shortest rotation without blending discrete textures");
                check(!document.Sky.Sample(0).Enabled,"sky extension remains off before its first frame");
                document.SilentEditing=true;
                var skySnapshot=ChartDocument.Restore(document.Snapshot());
                check(skySnapshot.Sky.Snapshot()==document.Sky.Snapshot()&&skySnapshot.SilentEditing,
                    "sky, spectrum and silent editing survive workspace recovery");
                check(document.SerializeChart().SequenceEqual(expected)&&document.SerializeExtension().SequenceEqual(expectedExtension),
                    "editor sky extensions never alter first-generation binary data");
                var history=new RecentDocuments();
                for(int i=0;i<24;i++)history.Remember(Path.Combine(output,"recent-"+i+".bytes"),"music-"+i+".ogg","title "+i,false,i*100);
                history.Remember(Path.Combine(output,"recent-10.bytes"),"updated.wav","updated",false,1234);
                string historyPath=Path.Combine(output,"recent-documents.json");history.Save(historyPath);
                var historyLoaded=RecentDocuments.Load(historyPath);
                check(historyLoaded.Items.Count==20&&historyLoaded.Items[0].Music=="updated.wav"&&historyLoaded.Items[0].Cursor==1234&&
                    historyLoaded.Items.Count(i=>i.Path.EndsWith("recent-10.bytes"))==1,"recent files persist pairs, cursor, deduplication and twenty-file limit");
                VerifyConveniences(check);
                bool protectedWrite=false;
                try{ChartDocument.GuardOutput(Path.Combine(ChartDocument.ProtectedRoot,"forbidden.bytes"));}catch(IOException){protectedWrite=true;}
                check(protectedWrite,"game project output protection");
            }
            catch(Exception error){check(false,error.ToString());}
            report.Add("SUMMARY exact="+exact+" timing="+timing+" stages="+stages+" failures="+failures);
            return report;
        }
        static void VerifyConveniences(Action<bool,string> check)
        {
            var document=ChartDocument.New();
            document.Tempos.Add(new Tempo{Time=2000,Bpm=240});
            check(ChartEditing.SnapTime(document,1700,4)==2000&&ChartEditing.SnapTime(document,2600,4)==3000&&
                ChartEditing.SnapTime(document,1000,4)==2000,"bar snapping is tempo-aware and midpoint ties move forward");
            check(ChartEditing.SnapTime(document,2120,.25)==2125,"subdivision snapping remains available across BPM changes");
            int[] supported={1,9,2,3,5,4,10,15};
            int[] textures={1,32,10,9,12,11,35,37};
            string[] labels={"单击","双击","滑动","长按","连打","摇动","滑动长按","双击长按"};
            check(supported.Select((type,index)=>document.Names[type]==labels[index]&&
                ChartDocument.U16(document.Record(new Note{Type=type}),6)==textures[index]).All(v=>v),
                "eight requested note names use their matching original texture references");
            var tap=new Note{Time=250,Type=2,Yaw=45,Pitch=15};
            tap.Raw=document.Record(tap);tap.Raw[55]=31;tap.Raw[77]=193;
            var hold=new Note{Time=750,Type=3,Duration=2,Extension=true};
            document.Notes.AddRange(new[]{tap,hold});
            var copies=ChartEditing.Repeat(document,new[]{tap,hold},1);
            check(copies.Count==2&&Math.Abs(copies[0].Time-2125)<.001&&Math.Abs(copies[1].Time-2375)<.001,
                "repeat uses bar-aligned beat spacing across BPM changes");
            check(copies[0].Id!=tap.Id&&!ReferenceEquals(copies[0].Raw,tap.Raw)&&copies[0].Raw[55]==31&&copies[0].Raw[77]==193&&
                copies[1].Extension&&copies[1].Duration==2&&Math.Abs(document.NoteEnd(copies[1])-2875)<.001,
                "repeat retains independent raw styles, extension ownership and native hold beats");
            check(ChartEditing.Repeat(document,new[]{tap,hold},1).Count==0,"repeat skips byte-identical notes at the destination");
            ChartEditing.Shift(document,copies,-100);
            check(Math.Abs(copies[0].Time)<.001&&Math.Abs(document.Beat(copies[1].Time)-1)<.001,
                "moving a group before zero clamps the whole group and preserves its rhythm");
            copies[0].Time=document.Time(.33);copies[1].Time=document.Time(1.66);
            ChartEditing.Quantize(document,copies,4);
            check(Math.Abs(document.Beat(copies[0].Time)-.25)<.001&&Math.Abs(document.Beat(copies[1].Time)-1.75)<.001&&copies[1].Duration==2,
                "quantize handles subdivision without changing native hold length");
            byte[] original=document.Record(tap);
            ChartEditing.MirrorHorizontal(new[]{tap});ChartEditing.MirrorHorizontal(new[]{tap});
            check(original.SequenceEqual(document.Record(tap)),"double direction mirror exactly restores custom note bytes");
            var boundary=ChartDocument.New();
            var endpoints=new[]{new Note{Time=0},new Note{Time=2000}};
            boundary.Notes.AddRange(endpoints);
            check(ChartEditing.Repeat(boundary,endpoints,1).Min(n=>n.Time)==4000,
                "a note on the next bar boundary keeps repetition from overlapping the source");
            var rails=new List<RailPoint>{
                new RailPoint{Time=0,Position=Vector3.zero,Raw=new byte[16]},
                new RailPoint{Time=100,Position=new Vector3(9,8,7),Raw=new byte[16]},
                new RailPoint{Time=1000,Position=new Vector3(10,0,0),Raw=new byte[16]}};
            rails[1].Raw[3]=125;
            ChartEditing.ShapeRail(rails,0,2,false);
            check(rails[0].Position==Vector3.zero&&rails[2].Position==new Vector3(10,0,0)&&
                Vector3.Distance(rails[1].Position,new Vector3(1,0,0))<.0001f&&rails[1].Time==100&&rails[1].Raw[3]==125,
                "straighten respects nonuniform timestamps, endpoints and native records");
            rails[1].Position=new Vector3(1,8,0);
            ChartEditing.ShapeRail(rails,2,0,true);
            check(Vector3.Distance(rails[1].Position,new Vector3(1,4,0))<.0001f&&rails[0].Position==Vector3.zero&&
                rails[2].Position==new Vector3(10,0,0),"smooth works in reversed selection order and fixes endpoints");
            var midpoint=ChartEditing.InsertMidpoint(rails,1);
            check(midpoint!=null&&midpoint.Time==550&&midpoint.Position==new Vector3(5.5f,2,0)&&rails.Count==4,
                "rail midpoint splits the actual neighboring interval");
            rails[2].Time=50;
            Vector3 before=rails[1].Position;
            ChartEditing.ShapeRail(rails,0,3,false);
            check(!ChartEditing.RailRange(rails,0,3)&&rails[1].Position==before,
                "rail shaping refuses nonmonotonic imported terminal ranges");
            var speedDoc=ChartDocument.New();
            speedDoc.Rail=new List<RailPoint>{
                new RailPoint{Time=0,Position=Vector3.zero},
                new RailPoint{Time=1000,Position=new Vector3(10,0,0)},
                new RailPoint{Time=3000,Position=new Vector3(10,20,0)},
                new RailPoint{Time=4000,Position=new Vector3(20,20,0)}};
            speedDoc.Notes.Add(new Note{Time=1750,Type=15,Duration=2});
            speedDoc.Notes[0].Raw=speedDoc.Record(speedDoc.Notes[0]);
            byte[] noteBefore=speedDoc.Record(speedDoc.Notes[0]);
            byte[] cameraBefore=(byte[])speedDoc.Sections[4].Clone();
            check(Math.Abs(ChartEditing.RailSpeed(speedDoc.Rail,0,2)-10)<.001,"rail speed is actual path length over elapsed seconds");
            ChartEditing.SetRailSpeed(speedDoc,0,2,20,false,false);
            check(speedDoc.Rail[1].Position==new Vector3(20,0,0)&&speedDoc.Rail[2].Position==new Vector3(20,40,0)&&
                speedDoc.Rail[3].Position==new Vector3(30,40,0)&&speedDoc.Rail[2].Time==3000&&
                speedDoc.Record(speedDoc.Notes[0]).SequenceEqual(noteBefore)&&speedDoc.Sections[4].SequenceEqual(cameraBefore),
                "distance speed edit preserves timing, translates later geometry and leaves notes and camera intact");
            var timeSpeed=ChartDocument.Restore(speedDoc.Snapshot());
            ChartEditing.SetRailSpeed(timeSpeed,0,2,40,true,false);
            check(timeSpeed.Rail[1].Time==500&&timeSpeed.Rail[2].Time==1500&&timeSpeed.Rail[3].Time==2500&&
                timeSpeed.Rail[2].Position==new Vector3(20,40,0)&&timeSpeed.Record(timeSpeed.Notes[0]).SequenceEqual(noteBefore),
                "time speed edit preserves shape and note times while shifting subsequent rail nodes");
            var uniform=ChartDocument.Restore(speedDoc.Snapshot());
            uniform.Rail[1].Time=2000;
            ChartEditing.SetRailSpeed(uniform,0,2,20,false,true);
            check(Math.Abs(ChartEditing.RailSpeed(uniform.Rail,0,1)-20)<.001&&
                Math.Abs(ChartEditing.RailSpeed(uniform.Rail,1,2)-20)<.001,
                "uniform distance edit assigns each segment the requested speed");
            var uniformTime=ChartDocument.Restore(speedDoc.Snapshot());
            uniformTime.Rail[1].Time=2000;
            ChartEditing.SetRailSpeed(uniformTime,0,2,20,true,true);
            check(uniformTime.Rail[1].Time==1000&&uniformTime.Rail[2].Time==3000,"uniform timing edit follows segment length");
            var stopped=ChartDocument.Restore(speedDoc.Snapshot());
            ChartEditing.SetRailSpeed(stopped,0,2,0,false,false);
            check(stopped.Rail[2].Position==Vector3.zero&&stopped.Rail[3].Position==new Vector3(10,0,0),
                "zero distance speed creates a timed pause and keeps the following segment intact");
            var invalid=ChartDocument.Restore(speedDoc.Snapshot());
            invalid.Rail[2].Position=invalid.Rail[1].Position;
            string unchanged=invalid.Snapshot();bool rejected=false;
            try{ChartEditing.SetRailSpeed(invalid,0,2,10,false,true);}catch(InvalidOperationException){rejected=true;}
            check(rejected&&unchanged==invalid.Snapshot(),"undefined pause direction fails atomically without partial edits");
            invalid.Rail[3].Time=2500;unchanged=invalid.Snapshot();rejected=false;
            try{ChartEditing.SetRailSpeed(invalid,0,1,10,true,false);}catch(InvalidOperationException){rejected=true;}
            check(rejected&&unchanged==invalid.Snapshot(),"speed retiming protects nonmonotonic native terminal records");
        }
    }
}
