using System;
using System.IO;
using System.Linq;
using System.Reflection;
using GCEditor;
using Newtonsoft.Json.Linq;
using UnityEngine;

static class ChartAiRegression
{
    static readonly Type Editing=typeof(ChartDocument).Assembly.GetType("GCEditor.ChartToolEditing",true);
    static int checks;static string output;
    static ChartDocument Apply(ChartDocument doc,JArray operations,bool recording=false)
    {
        try{return (ChartDocument)Editing.GetMethod("Apply",BindingFlags.NonPublic|BindingFlags.Static)
            .Invoke(null,new object[]{doc,operations,recording});}
        catch(TargetInvocationException e){throw e.InnerException;}
    }
    static JArray Ops(params JObject[] operations)=>new JArray(operations);
    static JObject Json(string value)=>JObject.Parse(value);
    static void Check(bool ok,string label)
    {if(!ok)throw new Exception(label);checks++;Console.WriteLine("PASS "+label);}
    static void Fails(Action action,string label)
    {bool failed=false;try{action();}catch{failed=true;}Check(failed,label);}
    static JObject Update(string id,JObject fields)=>new JObject{["kind"]="update_notes",["ids"]=new JArray(id),["fields"]=fields};
    static JObject Shape(string shape)=>new JObject{["kind"]="generate_rail",["shape"]=shape,["startMs"]=0,["endMs"]=8000,
        ["radiusX"]=20,["radiusY"]=10};
    static ChartDocument Start()
    {
        var doc=ChartDocument.New();var note=new Note{Time=1000,Duration=1};note.Raw=doc.Record(note);
        doc.Notes.Add(note);return doc;
    }
    static JObject Presentation(ChartDocument doc)=>(JObject)Editing.GetMethod("DescribePresentation",BindingFlags.Static|BindingFlags.NonPublic)
        .Invoke(null,new object[]{doc});
    static void NaturalEditing()
    {
        var doc=Start();
        doc.Rail=new System.Collections.Generic.List<RailPoint>{
            new RailPoint{Time=0,Position=new Vector3(0,2,3)},new RailPoint{Time=18729,Position=new Vector3(10,20,30)},
            new RailPoint{Time=19890,Position=new Vector3(40,50,60)},new RailPoint{Time=25000,Position=new Vector3(100,60,90)}};
        var operation=Json("{'kind':'generate_rail','shape':'helix','startMs':18729,'endMs':19890,'turns':3,'radiusX':8}");
        var next=Apply(doc,Ops(operation));
        Check(next.Rail.First(p=>p.Time==18729).Position==doc.Rail[1].Position&&
            next.Rail.First(p=>p.Time==19890).Position==doc.Rail[2].Position,"natural helix anchored to requested original nodes");
        Check(next.Rail.First().Position==doc.Rail.First().Position&&next.Rail.Last().Position==doc.Rail.Last().Position&&
            next.Notes[0].Time==doc.Notes[0].Time,"helix preserves outside rail and all note times");
        var samples=next.Rail.Where(p=>p.Time>=18729&&p.Time<=19890).ToArray();
        var lengths=samples.Zip(samples.Skip(1),(a,b)=>(double)Vector3.Distance(a.Position,b.Position)).ToArray();
        double total=lengths.Sum(),distance=0,maxTimeError=0;
        for(int i=1;i<samples.Length;i++)
        {distance+=lengths[i-1];maxTimeError=Math.Max(maxTimeError,Math.Abs(samples[i].Time-(18729+1161*distance/total)));}
        Check(maxTimeError<=.501,"helix uniform distance timing within native half-millisecond rounding");
        Check(samples.Any(p=>Vector3.Cross(p.Position-doc.Rail[1].Position,doc.Rail[2].Position-doc.Rail[1].Position).magnitude>10),
            "helix actually leaves endpoint chord");
        var bytes=next.SerializeChart();string file=Path.Combine(output,"anchored-helix.bytes");File.WriteAllBytes(file,bytes);
        var loaded=ChartDocument.Load(file);
        Check(loaded.Rail.First(p=>p.Time==18729).Position==doc.Rail[1].Position&&loaded.Rail.Last().Time==25000,
            "anchored helix exports and reloads in native chart format");
        operation["startMs"]=18000;operation["endMs"]=20000;
        Check(Apply(doc,Ops(operation)).Rail.Any(p=>p.Time==18000),"helix endpoints interpolate between existing records");
        operation["endMs"]=26000;
        Fails(()=>Apply(doc,Ops(operation)),"helix range outside current rail rejected");
        operation["endMs"]=19890;operation["startMs"]=18729;operation["turns"]=-3;
        Check(Apply(doc,Ops(operation)).Rail.Count>100,"negative turns support reverse spiral");
        operation["turns"]=0;Fails(()=>Apply(doc,Ops(operation)),"zero spiral turns rejected");

        var stageType=typeof(ChartDocument).Assembly.GetType("GCEditor.StageDocument",true);
        object stage=stageType.GetMethod("Read").Invoke(null,new object[]{doc});
        ((System.Collections.IList)stageType.GetField("Models").GetValue(stage)).Add("Cube");
        ((System.Collections.IList)stageType.GetField("Scenes").GetValue(stage)).Add("Stage");
        stageType.GetMethod("Save").Invoke(stage,new object[]{doc});
        var models=Apply(doc,Ops(Json("{'kind':'add_models','models':["+
            "{'model':'Cube','scene':'Stage','position':[10,20,30],'scale':[2,3,4],'rotation':[0,45,0],'color':[40,80,220,255]},"+
            "{'model':'Cube'}]}")));
        var readable=Presentation(models);
        Check((int)readable["objects"][0]["color"][2]==220&&(int)readable["objects"][0]["position"][1]==20,
            "AI models base color and native transforms persisted");
        var parented=Apply(models,Ops(Json("{'kind':'edit_models','indices':[1],'fields':{'parent':0,'wireframe':true}}")));
        Check((int)Presentation(parented)["objects"][1]["parent"]==0&&(bool)Presentation(parented)["objects"][1]["wireframe"],
            "AI parent table created and survives stage save");
        Fails(()=>Apply(parented,Ops(Json("{'kind':'edit_models','indices':[0],'fields':{'parent':1}}"))),"AI model parent cycle rejected");
        Fails(()=>Apply(models,Ops(Json("{'kind':'add_models','models':[{'model':'Missing'}]}"))),"AI cannot invent missing model resources");
        foreach(string channel in new[]{"visible","position","scale","rotation","color"})
        {
            var key=Json("{'kind':'model_keys','indices':[1],'channel':'"+channel+"','keys':[{'timeMs':1000,'blend':1}]}");
            key["keys"][0]["value"]=channel=="visible"?(JToken)new JValue(false):
                channel=="color"?new JArray(100,150,200,255):new JArray(2,3,4);
            Fails(()=>Apply(models,Ops(key)),"new "+channel+" keys blocked without recording");
            var animated=Apply(models,Ops(key),true);
            Check(Presentation(animated)["objects"][1]["keys"][channel].Count()==1,"native model animation "+channel+" written");
            Check(Presentation(Apply(animated,Ops(key)))["objects"][1]["keys"][channel].Count()==1,
                "existing "+channel+" frame editable without recording");
            var deleted=Apply(animated,Ops(Json("{'kind':'delete_models','indices':[0]}")));
            Check(Presentation(deleted)["objects"].Count()==1,"deleting earlier object retains later "+channel+" animation without recording");
        }
        var camera=Json("{'kind':'camera_keys','keys':[{'timeMs':1234,'orbit':[70,45,20],'offset':[2,3,4],"+
            "'mode':0,'perspective':false,'roll':10}]}");
        Fails(()=>Apply(models,Ops(camera)),"new AI camera frame needs recording");
        var cameras=Apply(models,Ops(camera),true);
        Check(Presentation(cameras)["camera"].Any(k=>(int)k["timeMs"]==1234&&!(bool)k["perspective"]),
            "AI camera native lens mode and key time");
        camera["keys"][0]["roll"]=30;
        Check((int)Presentation(Apply(cameras,Ops(camera)))["camera"].First(k=>(int)k["timeMs"]==1234)["roll"]==30,
            "existing camera frame edits without recording");
        var sky=Json("{'kind':'sky_keys','keys':[{'Time':0,'Red':1,'Green':0,'Blue':0},"+
            "{'Time':1000,'Red':0,'Green':0,'Blue':1}]}");
        Fails(()=>Apply(models,Ops(sky)),"non-native sky extension rejected without recording");
        Fails(()=>Apply(models,Ops(sky),true),"non-native sky extension rejected even with recording");
        var colors=Json("{'kind':'sky_colors','keys':[{'timeMs':4321,'layout':'columns','colors':"+
            "[[255,0,0,255],[0,255,0,255],[0,0,255,255]],'interpolate':true}]}");
        Fails(()=>Apply(models,Ops(colors)),"native sky colors respect recording");
        var skyColors=Presentation(Apply(models,Ops(colors),true))["skyColors"].First(k=>(int)k["timeMs"]==4321);
        Check((int)skyColors["colors"][0][0]==255&&(int)skyColors["colors"][4][1]==255&&
            (int)skyColors["colors"][1][2]==255&&(bool)skyColors["interpolate"],"native left middle right sky colors and transition saved");
        var fit=typeof(ChartDocument).Assembly.GetType("GCEditor.ViewportInput",true).GetMethod("FitAspect",BindingFlags.Static|BindingFlags.NonPublic);
        foreach(var area in new[]{new Rect(23,42,1400,700),new Rect(23,42,400,800)})
        for(int mode=0;mode<=4;mode++)
        {
            var rect=(Rect)fit.Invoke(null,new object[]{area,mode});float ratio=mode==1?16f/9:mode==2?4f/3:mode==3?3f/4:9f/16;
            Check(rect.width<=area.width+.01&&rect.height<=area.height+.01&&Vector2.Distance(rect.center,area.center)<.01&&
                (mode==0?rect==area:Math.Abs(rect.width/rect.height-ratio)<.0001),"preview ratio fits centered viewport "+mode+" "+area.width);
        }
    }
    static void AiProtocolAndCoverage()
    {
        foreach(double bpm in new[]{90d,120d,240d})
        {
            var doc=Start();doc.BeatGridOffset=250;doc.Tempos[0].Bpm=bpm;
            doc.Tempos.Add(new Tempo{Time=5000,Bpm=180});
            doc.Notes.Clear();
            foreach(double beat in new[]{43.999,44,48,56,59.999,60})
            {
                var note=new Note{Time=doc.Time(beat),Appear=1};note.Raw=doc.Record(note);doc.Notes.Add(note);
            }
            string snapshot=doc.Snapshot();
            var changed=Apply(doc,Ops(Json("{'kind':'update_notes','range':{'startMeasure':12,'endMeasure':15},"+
                "'fields':{'Yaw':0,'Pitch':0,'Movement':{'enabled':true,'distance':20,'durationSeconds':2}}}")));
            for(int i=0;i<6;i++)
            {
                var n=changed.Notes[i];var bytes=changed.Record(n);bool inside=i>0&&i<5;
                Check((bytes[37]!=0)==inside,"measure range boundaries across tempo and offset "+bpm+" "+i);
                if(inside)
                {
                    Check(n.Appear>=6&&ChartDocument.F(bytes,25)==20&&n.Time==doc.Notes[i].Time,
                        "2 second movement grows appearance without moving note "+bpm+" "+i);
                    var timing=typeof(ChartDocument).Assembly.GetType("GCEditor.NoteMovementTiming",true);
                    var window=timing.GetMethod("Read",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{changed,n});
                    double seconds=(double)window.GetType().GetProperty("Seconds",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(window);
                    Check(Math.Abs(seconds-2)<.017,"movement exact seconds using native frame timing "+bpm+" "+i);
                }
                else Check(Convert.ToBase64String(bytes)==Convert.ToBase64String(doc.Record(doc.Notes[i])),
                    "notes outside requested measures byte-identical "+bpm+" "+i);
            }
            Check(doc.Snapshot()==snapshot,"measure edit preserves original workspace "+bpm);
            Fails(()=>Apply(doc,Ops(Json("{'kind':'update_notes','range':{'startMeasure':12,'endMeasure':15},"+
                "'fields':{'Movement':{'durationSeconds':2,'speed':10}}}"))),"conflicting movement duration speed rejected");
            var filtered=Apply(doc,Ops(Json("{'kind':'delete_notes','range':{'startMeasure':12,'endMeasure':15,'types':[1],'hidden':false}}")));
            Check(filtered.Notes.Count==2,"batch delete uses same range and type filters");
        }
        var basis=Start();string before=basis.Snapshot();
        var oscillating=Apply(basis,Ops(Update(basis.Notes[0].Id,Json("{'Movement':{'enabled':true,'mode':'oscillate',"+
            "'oscillations':4,'amplitude':2,'distance':20,'durationSeconds':0.5}}"))));
        var movement=oscillating.Record(oscillating.Notes[0]);
        Check(ChartDocument.I(movement,63)==4&&ChartDocument.F(movement,67)==2,"named oscillation settings use original game fields");
        var approach=Apply(oscillating,Ops(Update(basis.Notes[0].Id,Json("{'Movement':{'mode':'approach'}}"))));
        Check(ChartDocument.I(approach.Record(approach.Notes[0]),63)==0,"switching movement mode clears oscillation");
        Fails(()=>Apply(basis,Ops(Update(basis.Notes[0].Id,Json("{'Movement':{'mode':'approach','oscillations':4}}")))),
            "contradictory oscillation settings reject whole batch");
        Fails(()=>Apply(basis,Ops(Update(basis.Notes[0].Id,Json("{'Movement':{'enabled':true,'durationSeconds':2}}")))),
            "native motion cannot start before beginning of song");
        var curve=Apply(basis,Ops(Json("{'kind':'rail_curve','startMs':0,'endMs':120000,'bend':[0,20,0],'segments':32}")));
        Check(curve.Rail[0].Time==0&&curve.Rail.Last().Time==120000&&
            curve.Rail[0].Position==basis.Rail[0].Position&&curve.Rail.Last().Position==basis.Rail.Last().Position&&
            curve.Notes[0].Time==1000,"AI curve retains both anchors and note times");
        var speedsInCurve=curve.Rail.Zip(curve.Rail.Skip(1),(a,b)=>
            Vector3.Distance(a.Position,b.Position)/(b.Time-a.Time)).ToArray();
        Check(speedsInCurve.Max()/speedsInCurve.Min()<1.002,"AI curve defaults to uniform native distance timing");
        var pathCurve=Path.Combine(output,"ai-curve.bytes");File.WriteAllBytes(pathCurve,curve.SerializeChart());
        Check(ChartDocument.Load(pathCurve).Rail.Count==curve.Rail.Count,"AI curve native chart roundtrip");
        var curvature=Apply(basis,Ops(Json("{'kind':'rail_curve','startMs':0,'endMs':120000,'curvature':0.02,'segments':32}")));
        Check(curvature.Rail.Any(p=>Math.Abs(p.Position.y)>1),"AI supports parameterized curvature");
        Fails(()=>Apply(basis,Ops(Json("{'kind':'rail_curve','startMs':1,'endMs':120000,'bend':[0,20,0]}"))),
            "AI curve cannot guess absent anchors");
        foreach(var spec in new[]{
            Json("{'kind':'event_keys','table':'visibility','keys':[{'timeMs':2000,'beats':6}]}"),
            Json("{'kind':'event_keys','table':'screen','keys':[{'timeMs':2000,'style':3,'color':[20,40,60,128]}]}"),
            Json("{'kind':'event_keys','table':'particles','keys':[{'timeMs':2000,'type':1,'distribution':2,'program':36,"+
                "'velocity':[1,2,3],'color':[20,40,60,128],'intervalBeats':0.25,'lifeBeats':8,'spacing':32}]}")})
        {
            Fails(()=>Apply(basis,Ops(spec)),"event insertion requires recording "+spec["table"]);
            var changed=Apply(basis,Ops(spec),true);var table=(string)spec["table"];
            var readable=Presentation(changed)["events"][table][0];
            Check((int)readable["timeMs"]==2000,"AI event readable roundtrip "+table);
            if(table=="particles")Check((float)readable["velocity"][2]==3&&(float)readable["lifeBeats"]==8&&
                (int)readable["color"][3]==128,"particle native vector color and timing");
            spec["keys"][0]["timeMs"]=2000;
            Check(Apply(changed,Ops(spec))!=null,"existing event edits without recording "+table);
            var delete=Json("{'kind':'event_keys','table':'"+table+"','deleteTimes':[2000]}");
            Check(!Presentation(Apply(changed,Ops(delete)))["events"][table].Any(),"event deletion "+table);
            var path=Path.Combine(output,"events-"+table+".bytes");File.WriteAllBytes(path,changed.SerializeChart());
            Check(JToken.DeepEquals(Presentation(ChartDocument.Load(path))["events"][table],Presentation(changed)["events"][table]),
                "AI event exports and loads native bytes "+table);
        }
        for(int source=0;source<2;source++)
        for(int channel=0;channel<4;channel++)
        {
            var key=Json("{'kind':'timing_keys','extension':"+(source==1?"true":"false")+
                ",'table':"+channel+",'keys':[{'timeMs':2000,'mode':1,'value':100}]}");
            Fails(()=>Apply(basis,Ops(key)),"timing insert requires recording "+source+" "+channel);
            var result=Apply(basis,Ops(key),true);
            var table=Presentation(result)["timing"].First(t=>(bool)t["extension"]==(source==1)&&(int)t["table"]==channel);
            Check(table["keys"].Any(k=>(int)k["timeMs"]==2000&&(int)k["mode"]==1&&(float)k["value"]==100),
                "all native timing channels supported "+source+" "+channel);
            Check(Apply(result,Ops(key))!=null,"existing timing editable "+source+" "+channel);
        }
        var settings=Apply(basis,Ops(Json("{'kind':'chart_settings','fields':{'Title':'AI test','AudioOffset':125,'BeatGridOffset':250},"+
            "'style':{'visibleBeats':6,'pastColor':[20,40,60,128],'futureColor':[80,100,120,255]}}")));
        Check(settings.Title=="AI test"&&settings.AudioOffset==125&&(int)Presentation(settings)["style"]["pastColor"][2]==60&&
            (float)Presentation(settings)["style"]["visibleBeats"]==6,"chart metadata and native style editable without byte guessing");
        var tempo=Apply(basis,Ops(Json("{'kind':'tempo_keys','keys':[{'timeMs':1000,'bpm':150}]}")));
        Check(tempo.Tempos.Count==2&&tempo.Tempos[1].Bpm==150&&tempo.Notes[0].Time==1000,"tempo editing retains note milliseconds");
        Fails(()=>Apply(basis,Ops(Json("{'kind':'tempo_keys','deleteTimes':[0]}"))),"initial tempo cannot be deleted");
        var speeds=Apply(basis,Ops(Json("{'kind':'rail_speeds','keys':[{'timeMs':0,'speed':4}],'bake':false}")));
        Check(speeds.RailSpeeds.Count==1&&speeds.RailSpeeds[0].Speed==4&&speeds.Rail.Last().Time==basis.Rail.Last().Time,
            "rail speed lane independent of explicit baking");
        var speedCurve=Apply(speeds,Ops(Json("{'kind':'rail_curve','startMs':0,'endMs':120000,'bend':[0,20,0],'speedMode':'speedTrack'}")));
        Check(speedCurve.RailSpeeds.Count==1&&speedCurve.RailSpeeds[0].Speed==4,"AI curve supports explicit speed track baking");
        Check(basis.Snapshot()==before,"all failed and successful AI operations leave source workspace unchanged");
        var capabilities=(JObject)Editing.GetMethod("Capabilities",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,null);
        Check(capabilities["presentation"]["skyFields"]==null&&
            capabilities["presentation"]["cameraModes"].Count()==7&&capabilities["event_keys"]!=null&&
            capabilities["Movement"]["durationSeconds"]!=null,"AI advertises native sky camera event and movement parameters only");
    }
    static int Main(string[] args)
    {
        try
        {
            output=Path.GetFullPath(args[0]);Directory.CreateDirectory(output);
            var doc=Start();string snapshot=doc.Snapshot(),id=doc.Notes[0].Id;
            foreach(int type in new[]{1,9,2,3,5,4,10,15,11})
            {
                var next=Apply(doc,Ops(Update(id,new JObject{["Type"]=type,["Duration"]=2})));
                Check(next.Notes[0].Type==type&&next.Record(next.Notes[0])[4]==type,"native note type "+type);
                Check(doc.Snapshot()==snapshot&&next.Notes[0].Id==id,"type edit atomic copy and stable ID "+type);
            }
            var changed=Apply(doc,Ops(Update(id,Json("{'Color':[40,80,220,180],'Time':1500,'Duration':3,'Appear':6,"+
                "'Yaw':45,'Pitch':15,'Hidden':true,'Movement':{'enabled':true,'distance':8,'waitBeats':1,'earlyBeats':0.5},"+
                "'Resources':[1,14,4,-1,-1,-1,-1,0,-1]}"))));
            var raw=changed.Record(changed.Notes[0]);
            Check(raw[55]==40&&raw[56]==80&&raw[57]==220&&raw[58]==180,"RGBA edit native bytes");
            Check(ChartDocument.I(raw,0)==1500&&ChartDocument.F(raw,39)==6&&ChartDocument.F(raw,51)==3,
                "time appearance and duration native bytes");
            Check(raw[37]==1&&ChartDocument.F(raw,25)==8&&ChartDocument.F(raw,43)==1&&ChartDocument.F(raw,47)==.5,
                "all named movement parameters written");
            Check(ChartDocument.F(raw,29)==45&&ChartDocument.F(raw,33)==15&&raw[5]==1,"native angles and hidden hit");
            Check(raw[12]==255&&raw[13]==255&&raw[6]==0&&raw[7]==1,"resource slot big endian encoding");
            changed=Apply(doc,Ops(Update(id,Json("{'rawWrites':["+
                "{'offset':25,'type':'float32','value':12},{'offset':29,'type':'float32','value':90},"+
                "{'offset':0,'type':'int32','value':2000},{'offset':6,'type':'int16be','value':35},"+
                "{'offset':98,'type':'byte','value':77}]}"))));
            Check(changed.Notes[0].Time==2000&&changed.Notes[0].Yaw==90&&changed.Notes[0].Raw[98]==77&&
                ChartDocument.F(changed.Notes[0].Raw,25)==12,"raw writes synchronize high level fields and preserve unknown byte");
            Fails(()=>Apply(doc,Ops(Update(id,Json("{'rawWrites':[{'offset':98,'type':'float32','value':1}]}")))),
                "raw write out of bounds rejected");
            Fails(()=>Apply(doc,Ops(Update(id,Json("{'Id':'replace'}")))),"stable ID cannot be changed");
            foreach(int hiddenType in new[]{1,9,2,3,5,4,10,15,11})
            {
                var hidden=Apply(doc,Ops(Update(id,new JObject{["Type"]=hiddenType,["Hidden"]=true,["Duration"]=2})));
                Check(hidden.Notes[0].Hidden&&hidden.Notes[0].Type==hiddenType&&hidden.Record(hidden.Notes[0])[5]==1,
                    "editable native note supports hidden flag "+hiddenType);
            }
            var imported=Start();imported.Notes[0].Type=2;imported.Notes[0].Hidden=true;
            imported.Notes[0].Raw[4]=2;imported.Notes[0].Raw[5]=2;
            var importedEdit=Apply(imported,Ops(Update(imported.Notes[0].Id,Json("{'Color':[90,80,70,255]}"))));
            Check(importedEdit.Notes[0].Type==2&&importedEdit.Notes[0].Raw[5]==2,
                "AI edits preserve original hidden slide flag two");
            string bbkk=Path.Combine(ChartDocument.ProtectedRoot,@"Assets\StreamingAssets\GrooveCoaster\曲库\基础曲包\B.B.K.K.B.K.K");
            foreach(var file in Directory.GetFiles(bbkk,"*.bytes").Where(p=>!p.EndsWith("_ext.bytes")&&!p.EndsWith("_clip.bytes")))
            {
                var chart=ChartDocument.Load(file);
                Check(!chart.Validate().Any(e=>e.StartsWith("错误")&&e.Contains("隐藏")),
                    "BBKK original hidden records validate "+Path.GetFileName(file));
                var originalNote=chart.Notes.First(n=>n.Time==11294);
                Check(originalNote.Type==9&&originalNote.Hidden&&chart.Record(originalNote).SequenceEqual(originalNote.Raw),
                    "BBKK 11294ms dual hit flag two roundtrip "+Path.GetFileName(file));
                var bytes=chart.SerializeChart();
                int start=ChartDocument.I(bytes,12);
                var main=chart.Notes.Where(n=>!n.Extension).ToArray();
                for(int i=0;i<main.Length;i++)
                    if(main[i].Hidden)
                        Check(bytes.Skip(start+8+i*99).Take(99).SequenceEqual(main[i].Raw),
                            "BBKK native export preserves hidden bytes "+Path.GetFileName(file)+" "+main[i].Time);
            }
            Fails(()=>Apply(doc,Ops(Update(id,Json("{'Type':3,'Duration':0}")))),"hold zero length rejected");
            Fails(()=>Apply(doc,Ops(Update(id,Json("{'UnknownOption':true}")))),"unknown note field rejected");
            Fails(()=>Apply(doc,Ops(Update(id,Json("{'Raw':'AA=='}")))),"short raw record rejected");
            var hold=Apply(doc,Ops(Update(id,Json("{'Type':3,'Yaw':180}"))));
            var slideHold=Apply(hold,Ops(Update(id,Json("{'Type':10}"))));
            Check(slideHold.Notes[0].Yaw==0,"hold to slide hold default placeholder angle zero");
            var ext=Apply(doc,Ops(Update(id,Json("{'Extension':true}"))));
            Check(ext.ExtensionBytes!=null&&ext.SerializeExtension()!=null&&ext.Notes[0].Extension,
                "extension note enables native extension container");
            var two=Apply(doc,Ops(Json("{'kind':'add_notes','notes':[{'Time':2000,'Type':1},{'Time':3000,'Type':3,'Duration':2}]}")));
            Check(two.Notes.Count==3&&two.Notes.Select(n=>n.Id).Distinct().Count()==3,"batch addition generates unique IDs");
            var mixed=Apply(two,Ops(new JObject{["kind"]="update_notes",["ids"]=new JArray(two.Notes.Select(n=>n.Id)),
                ["fields"]=Json("{'Appear':8,'Color':[255,20,80,255]}")}));
            Check(mixed.Notes.All(n=>n.Appear==8&&n.Raw[56]==20),"mixed note types can be edited in one batch");
            Fails(()=>Apply(doc,Ops(Json("{'kind':'add_notes','notes':["+
                "{'Time':5000,'Type':11},{'Time':5000,'Type':2}]}"))),"dual slide already occupies two arrows");
            Fails(()=>Apply(doc,Ops(Update(id,Json("{'Color':[1,2,3,4]}")),Update("missing",Json("{'Type':3}")))),
                "failure in later operation rejects full batch");
            Check(doc.Snapshot()==snapshot,"failed batch preserves original complete workspace");
            var removed=Apply(two,Ops(new JObject{["kind"]="delete_notes",["ids"]=new JArray(two.Notes[1].Id,two.Notes[2].Id)}));
            Check(removed.Notes.Count==1&&two.Notes.Count==3,"batch deletion on isolated copy");
            foreach(string shape in new[]{"circle","ellipse","star","polygon","arc","helix","line"})
            {
                var rail=Apply(doc,Ops(Shape(shape)));
                Check(rail.Rail.Count>2&&rail.Rail[0].Time==0&&rail.Rail.Any(p=>p.Time==8000)&&rail.Rail.Last().Time==120000,
                    "generated shape interval and outside rail retained "+shape);
                Check(rail.Notes[0].Time==1000&&rail.RailSpeeds.Count==0,"native shape preserves note timing "+shape);
                string path=Path.Combine(output,shape+".bytes");File.WriteAllBytes(path,rail.SerializeChart());
                var loaded=ChartDocument.Load(path);
                Check(loaded.Rail.Count==rail.Rail.Count&&loaded.Notes[0].Time==1000,"shape native game format roundtrip "+shape);
                if(shape=="circle"||shape=="ellipse"||shape=="star"||shape=="polygon")
                    Check(Vector3.Distance(rail.Rail[0].Position,rail.Rail.First(p=>p.Time==8000).Position)<.0001,"closed shape "+shape);
                if(shape=="ellipse")
                {
                    var samples=rail.Rail.Where(p=>p.Time<=8000).ToArray();
                    Check(samples.All(p=>Math.Abs(p.Position.x*p.Position.x/400+p.Position.y*p.Position.y/100-1)<.0001),
                        "ellipse points use both radii");
                    var speeds=samples.Zip(samples.Skip(1),(a,b)=>Vector3.Distance(a.Position,b.Position)/(b.Time-a.Time)).ToArray();
                    Check(speeds.Max()/speeds.Min()<1.05,"ellipse timing is uniform by distance rather than angle");
                }
                if(shape=="star")Check(rail.Rail.Take(11).All(p=>p.EditorKey)&&rail.Rail.Count(p=>p.Time<=8000)==11,
                    "star retains exactly five outer and five inner corners plus closure");
            }
            var oriented=Shape("circle");oriented["planeRight"]=new JArray(0,0,1);oriented["planeUp"]=new JArray(0,1,0);
            var sphere=Apply(doc,Ops(oriented));
            Check(sphere.Rail.Where(p=>p.Time<=8000).All(p=>Math.Abs(p.Position.x)<.0001),"fixed 3D drawing plane respected");
            var bad=Shape("circle");bad["planeUp"]=new JArray(1,0,0);
            Fails(()=>Apply(doc,Ops(bad)),"parallel plane directions rejected");
            var shortShape=Shape("ellipse");shortShape["endMs"]=20;
            Fails(()=>Apply(doc,Ops(shortShape)),"undersampled time range rejected");
            var native=Apply(doc,Ops(Json("{'kind':'replace_rail','points':["+
                "{'Time':0,'Position':[0,0,0]},{'Time':2000,'Position':[10,0,0]}]}")));
            Check(native.Rail.Count==2&&native.Rail[1].Time==2000&&native.Rail[1].Position.x==10,
                "arbitrary replacement path native timing");
            Fails(()=>Apply(doc,Ops(Json("{'kind':'replace_rail','points':["+
                "{'Time':1000,'Position':[0,0,0]},{'Time':0,'Position':[10,0,0]}]}"))),"reversed node times rejected");
            var info=Apply(doc,Ops(Json("{'kind':'patch_chart','fields':{'AudioOffset':125,'BeatGridOffset':250}}")));
            Check(info.AudioOffset==125&&info.BeatGridOffset==250,"full workspace patch supports editor chart metadata");
            Fails(()=>Apply(doc,Ops(Json("{'kind':'patch_chart','fields':{'SavePath':'elsewhere'}}"))),"AI cannot redirect save path");
            Fails(()=>Apply(doc,Ops(Json("{'kind':'patch_chart','fields':{'Sky':{'Frames':[{'Time':1000}]}}}"))),
                "recording off rejects new sky frame");
            Fails(()=>Apply(doc,Ops(Json("{'kind':'patch_chart','fields':{'Sky':{'Frames':[{'Time':1000}]}}}")),true),
                "workspace patch cannot add non-native sky definitions");
            var shifted=Start();shifted.BeatGridOffset=250;
            ChartEditing.Shift(shifted,shifted.Notes,-100);
            Check(shifted.Notes[0].Time==0,"beat offset does not prevent moving notes to song start");
            NaturalEditing();
            AiProtocolAndCoverage();
            Console.WriteLine("SUMMARY checks="+checks+" failures=0");return 0;
        }
        catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
