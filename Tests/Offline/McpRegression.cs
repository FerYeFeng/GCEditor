using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using GCEditor;
using GCEditor.Native;
using Newtonsoft.Json.Linq;
using UnityEngine;

// Runs the production transport, data model, editing, and file operations without a Unity window.
static class McpRegression
{
    static int checks;
    static void Check(bool ok,string label)
    {if(!ok)throw new Exception(label);checks++;Console.WriteLine("PASS "+label);}
    static void Fails(Action action,string label)
    {bool failed=false;try{action();}catch{failed=true;}Check(failed,label);}
    static JObject Json(string json)=>JObject.Parse(json);
    static int Port()
    {
        var socket=new TcpListener(IPAddress.Loopback,0);socket.Start();
        int port=((IPEndPoint)socket.LocalEndpoint).Port;socket.Stop();return port;
    }
    sealed class Host : IDisposable
    {
        internal ChartDocument Document=ChartDocument.New();
        internal int Revision,MainThread=Thread.CurrentThread.ManagedThreadId,Commits;
        internal bool Recording,Busy,Dirty;
        internal string Id=Guid.NewGuid().ToString("N"),Token=Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N");
        internal McpChartTools Tools;
        internal readonly Dictionary<string,byte[]> Library=new Dictionary<string,byte[]>();
        internal McpServer Server;
        internal int ListenPort;
        readonly Stack<string> undo=new Stack<string>(),redo=new Stack<string>();
        internal Host()
        {
            var note=new Note{Time=1000,Duration=1};note.Raw=Document.Record(note);Document.Notes.Add(note);
            var stage=StageDocument.Read(Document);stage.Models.Add("Cube");stage.Save(Document);
            Tools=new McpChartTools{Document=()=>Document,State=State,Busy=()=>Busy,Recording=()=>Recording,
                Guidelines=()=>File.ReadAllText(Path.Combine("Assets","StreamingAssets","Mcp","chart-guidelines.md")),
                CapturePreview=args=>{
                    McpPreview.Size(args,16d/9,out int width,out int height);
                    // Transport fixture only; Unity rendering is not exercised by this host.
                    return McpPreview.Result(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a5WQAAAAASUVORK5CYII="),
                        1,1,McpPreview.Destination(args),State());
                },
                Commit=(next,count)=>{
                    Check(Thread.CurrentThread.ManagedThreadId==MainThread,"mutation executed on main thread");
                    undo.Push(Document.Snapshot());redo.Clear();Document=next;Revision++;Commits++;Dirty=true;
                },Control=Control,ModelCatalog=()=>Library.Keys.Where(n=>n.EndsWith(".tumo")).Select(Path.GetFileNameWithoutExtension).ToArray(),
                ModelResource=name=>Library.TryGetValue(name,out var bytes)?bytes:throw new FileNotFoundException(name),
                VisualCatalog=category=>new JArray(10,20,30)};
        }
        internal JObject State()=>new JObject{["documentId"]=Id,["revision"]=Revision,
            ["recording"]=Recording,["dirty"]=Dirty,["noteCount"]=Document.Notes.Count,["sessions"]=Server?.Sessions??0};
        internal JObject Guard(JObject args=null)
        {args=args??new JObject();args["documentId"]=Id;args["expectedRevision"]=Revision;return args;}
        JToken Control(string name,JObject args)
        {
            if(name=="chart_save"){McpDocumentFiles.Save(Document,args);Dirty=false;}
            else if(name=="chart_export")
            {var exported=McpDocumentFiles.Export(Document,args);exported["state"]=State();return exported;}
            else if(name=="chart_open"||name=="chart_new"||name=="chart_import_osu"||
                name=="editor_control"&&(string)args["action"]=="new")
            {
                Document=McpDocumentFiles.Replace(name,args,Dirty);Id=Guid.NewGuid().ToString("N");Revision++;
                undo.Clear();redo.Clear();Recording=false;
                Dirty=name=="chart_new"||name=="editor_control"||!string.IsNullOrEmpty(Document.ImportSummary);
            }
            else switch((string)args["action"])
            {
                case "recording":Recording=(bool)args["enabled"];break;
                case "pause":Busy=false;break;
                case "undo":redo.Push(Document.Snapshot());Document=ChartDocument.Restore(undo.Pop());Revision++;Dirty=true;break;
                case "redo":undo.Push(Document.Snapshot());Document=ChartDocument.Restore(redo.Pop());Revision++;Dirty=true;break;
                default:throw new InvalidDataException("Unsupported offline control.");
            }
            return new JObject{["success"]=true,["state"]=State()};
        }
        internal void Start(int port=0)
        {ListenPort=port==0?Port():port;Server=new McpServer(McpChartTools.Tools(),Token);Server.Start(ListenPort);}
        public void Dispose()=>Server?.Dispose();
    }
    static void DataChecks(string output)
    {
        DocumentLifecycleChecks(output);
        SceneAssetChecks(output);
        ModelPickingChecks();
        FileTypeChecks(output);
        CameraKeyChecks();
        DisplayAndTextureChecks();
        NoteMovementAuthoringChecks(output);
        ExportChecks(output);
        using(var host=new Host())
        {
            string guidelineSnapshot=host.Document.Snapshot();
            var guide=host.Tools.Execute("chart_guidelines",new JObject());
            Check(((string)guide["text"]).Contains("## 5. 交付验收")&&
                ((string)guide["text"]).Contains("GC4MAX"),"MCP returns complete bundled user guideline document");
            Check(((string)guide["policy"]).Contains("不授予额外操作权限"),
                "guidelines identified as reference material with format and authority boundaries");
            Check((string)host.Tools.Execute("chart_info",new JObject())["guidelines"]?["tool"]=="chart_guidelines",
                "chart info advertises discoverable guideline tool");
            host.Busy=true;
            Check((string)host.Tools.Execute("chart_guidelines",new JObject())["text"]==(string)guide["text"]&&
                host.Document.Snapshot()==guidelineSnapshot&&host.Commits==0,"guidelines readable while playing without mutating chart");
        }
        var native=ChartDocument.New();native.RailSpeeds.Clear();
        native.Rail=new List<RailPoint>{new RailPoint{Time=0,Position=Vector3.zero},
            new RailPoint{Time=1000,Position=new Vector3(2,0,0)},
            new RailPoint{Time=2000,Position=new Vector3(4,0,0)},
            new RailPoint{Time=3000,Position=new Vector3(8,0,0)},
            new RailPoint{Time=4000,Position=new Vector3(8,0,0)}};
        string before=native.Snapshot();
        var speeds=ChartEditing.ReadNativeRailSpeeds(native.Rail);
        Check(speeds.Count==3&&speeds[0].Speed==2&&speeds[1].Time==2000&&speeds[1].Speed==4&&
            speeds[2].Speed==0,"native speed changes and stationary interval read exactly");
        Check(before==native.Snapshot(),"native speed inspection never changes chart");
        Check(ChartEditing.SpeedAt(native,2500)==4&&ChartEditing.SpeedAt(native,3500)==0,"current native speed sampled by time");
        var speedEdited=ChartDocument.Restore(native.Snapshot());
        ChartEditing.SetNativeRailSpeed(speedEdited,0,4);
        Check(speedEdited.Rail[1].Time==500&&speedEdited.Rail[2].Time==1000&&
            speedEdited.Rail[3].Time==2000&&speedEdited.Rail[4].Time==3000&&speedEdited.RailSpeeds.Count==0,
            "native speed edit retimes chosen interval and preserves later speeds and pause duration");
        native.Tempos=new List<Tempo>{new Tempo{Time=0,Bpm=120}};
        var old=native.Tempos.Select(t=>t.Clone()).ToArray();native.Tempos[0].Bpm=240;
        ChartEditing.RetimeRailForTempo(native,old);
        Check(native.Rail[2].Time==1000&&native.Rail[4].Time==2000&&native.Rail[2].Position.x==4,
            "BPM retimes rail beats while preserving geometry");
        var bad=ChartDocument.New();bad.Rail[1].Time=1;var prior=bad.Tempos.Select(t=>t.Clone()).ToArray();
        bad.Tempos[0].Bpm=100000;
        Fails(()=>ChartEditing.RetimeRailForTempo(bad,prior),"BPM rounding cannot collapse distinct nodes");
        var scene=(ChartScene)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(ChartScene));
        Check(scene.AvatarSeconds(1)==1,"normal actor sampling uses song time");
        typeof(ChartScene).GetField("animationSeconds",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(scene,(double?)7.5);
        Check(scene.AvatarSeconds(1)==7.5,"animation scrubbing moves actor and following camera to preview time");
        var fresh=ChartDocument.New();
        Check(Math.Abs(ChartDocument.F(fresh.Sections[0],fresh.Sections[0].Length-21)-8)<.001,
            "new chart rail visible time defaults to eight beats");
        string configPath=Path.Combine(output,"mcp-settings.json");
        var config=new McpConfiguration{Enabled=true,Port=Port(),Mode=1};config.Save(configPath);
        var restored=McpConfiguration.Load(configPath);
        Check(restored.Enabled&&restored.Port==config.Port&&restored.Mode==1&&restored.Token==config.Token,
            "enabled mode port and stable secret survive restart");
        using(var server=new McpServer(McpChartTools.Tools(),restored.Token))
        {
            if(restored.Enabled)server.Start(restored.Port);
            Check(server.Running,"persisted enabled configuration starts listener");
            server.Dispose();Check(!server.Running,"server shutdown releases listener");
        }
        using(var restart=new McpServer(McpChartTools.Tools(),config.Token))
        {restart.Start(config.Port);Check(restart.Running,"same local port can restart");}
        restored.Enabled=false;restored.Save(configPath);
        Check(!McpConfiguration.Load(configPath).Enabled,"explicit stopped state persists");
        for(int mode=0;mode<2;mode++)for(int client=0;client<4;client++)
        {
            config.Mode=mode;string text=config.ClientConfig(client,@"C:\GCEditor\gceditor-mcp.exe");
            bool stdio=mode==1||client==2;
            if(client==0)Check(text.Contains("[mcp_servers.gceditor]")&&text.Contains(stdio?"command =":"url ="),
                "Codex config "+mode);
            else
            {
                var entry=JObject.Parse(text)["mcpServers"]["gceditor"];
                Check(stdio?entry["command"]!=null&&entry["env"]!=null:entry["url"]!=null&&entry["headers"]!=null,
                    "client config "+client+" mode "+mode);
            }
        }
        using(var host=new Host())
        {
            string id=host.Document.Notes[0].Id;
            var edit=host.Guard(Json("{'fields':{'Type':9,'Color':[255,40,80,255]}}"));edit["ids"]=new JArray(id);
            host.Tools.Execute("gc_update_notes",edit);
            Check(host.Document.Notes[0].Type==9&&host.Document.Record(host.Document.Notes[0])[56]==40,"MCP note type and color use production editor operations");
            Fails(()=>host.Tools.Execute("gc_update_notes",edit),"stale revision cannot overwrite newer changes");
            var badId=host.Guard((JObject)edit.DeepClone());badId["documentId"]="old";
            Fails(()=>host.Tools.Execute("gc_update_notes",badId),"old document session rejected");
            string snapshot=host.Document.Snapshot();int revision=host.Revision;
            var batch=host.Guard(new JObject{["operations"]=new JArray(
                new JObject{["kind"]="update_notes",["ids"]=new JArray(id),["fields"]=Json("{'Type':1}")},
                new JObject{["kind"]="delete_notes",["ids"]=new JArray("missing")})});
            Fails(()=>host.Tools.Execute("chart_apply",batch),"invalid batch is rejected atomically");
            Check(host.Document.Snapshot()==snapshot&&host.Revision==revision,"failed batch leaves data and revision intact");
            host.Busy=true;
            Fails(()=>host.Tools.Execute("gc_update_notes",host.Guard((JObject)edit.DeepClone())),"manual gesture or playback blocks remote writes");
            host.Tools.Execute("editor_control",host.Guard(Json("{'action':'pause'}")));
            Check(!host.Busy,"pause is available when playback is busy");
            Fails(()=>host.Tools.Execute("gc_camera_keys",host.Guard(Json("{'keys':[{'timeMs':1234,'roll':20}]}"))),
                "new camera animation blocked with recording disabled");
            host.Tools.Execute("editor_control",host.Guard(Json("{'action':'recording','enabled':true}")));
            host.Tools.Execute("gc_camera_keys",host.Guard(Json("{'keys':[{'timeMs':1234,'roll':20}]}")));
            Check(ChartTables.Read(host.Document.Sections[4],59).Any(k=>ChartDocument.I(k,0)==1234),"recorded camera frame stored in native table");
            var query=host.Tools.Execute("chart_query",Json("{'category':'notes','offset':0,'limit':1}"));
            Check((int)query["total"]==1&&(string)query["items"][0]["id"]==id,"paged notes expose stable IDs");
            foreach(string category in new[]{"rail","models","camera","sky","skyColors","events","timing","tempos","speeds","style","resources"})
                Check(host.Tools.Execute("chart_query",new JObject{["category"]=category})!=null,"read category "+category);
            string workspace=Path.Combine(output,"chart.gcedit"),export=Path.Combine(output,"chart.bytes");
            var save=host.Guard(new JObject{["path"]=workspace,["overwrite"]=true});
            host.Tools.Execute("chart_save",save);
            Check(File.Exists(workspace)&&!host.Dirty&&McpDocumentFiles.Open(save).Notes[0].Type==9,"production workspace save and reopen");
            export=(string)host.Tools.Execute("chart_export",host.Guard(new JObject{["path"]=export,["overwrite"]=true}))["path"];
            Check(ChartDocument.Load(export).Notes[0].Type==9,"production export can be read by native chart parser");
            Fails(()=>McpDocumentFiles.Save(host.Document,new JObject{["path"]=workspace}),"save never overwrites by default");
            Fails(()=>McpDocumentFiles.Save(host.Document,new JObject{["path"]=Path.Combine(ChartDocument.ProtectedRoot,"mcp-test.gcedit")}),
                "MCP cannot write into original game project");
            Fails(()=>McpDocumentFiles.Save(host.Document,Json("{'path':'relative.gcedit'}")),"relative save path rejected");
        }
        Check(McpChartTools.Tools().Count==34,"production operations, service, asset, guideline and preview tools advertised");
        SkyChecks(output);
        CurveChecks(output);
    }
    static void ExportChecks(string output)
    {
        string folder=Path.Combine(output,"native-export-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        var doc=ChartDocument.New();
        doc.Length=2000;doc.Rail[1].Time=2000;
        doc.ExportSongId="song";doc.ExportDifficulty="hard";
        Check(ChartExport.DefaultName(doc)=="sw_song_hard_1","new native export name includes difficulty and default variant one");
        foreach(string difficulty in new[]{"easy","normal","hard","mas","master"})
            Check(ChartExport.ResolvePath(doc,Path.Combine(folder,"song.bytes"),new JObject{["difficulty"]=difficulty,["variant"]=2})
                .EndsWith("sw_song_"+(difficulty=="master"?"mas":difficulty)+"_2.bytes"),"native difficulty name "+difficulty);
        foreach(string suffix in new[]{".bytes",".dat",".dat.gz"})
        {
            string snapshot=doc.Snapshot();
            var result=ChartExport.Write(doc,Path.Combine(folder,"song"+suffix),new JObject{["overwrite"]=true});
            string path=(string)result["path"];
            Check(File.Exists(path)&&File.Exists((string)result["clipPath"])&&File.Exists((string)result["extPath"]),
                "main clip and extension emitted for "+suffix);
            var loaded=ChartDocument.Load(path);
            Check(loaded.ExtensionBytes!=null&&loaded.Clip!=null&&loaded.ExportDifficulty=="hard"&&loaded.ExportVariant==1,
                "generated companions reload through native parser "+suffix);
            Check(doc.Snapshot()==snapshot,"export companions never mutate open document "+suffix);
            Fails(()=>ChartExport.Write(doc,path,null),"export refuses existing files "+suffix);
        }
        var stage=StageDocument.Read(doc);stage.Models.Add("Cube");
        stage.Props.Add(new StageDocument.Prop{Model=0});stage.Save(doc);
        var clip=ChartExport.Clip(doc);
        Check(ChartDocument.I(clip,0)==1&&ChartDocument.I(clip,4)==120&&clip.Length==128&&clip.Skip(8).All(b=>b==1),
            "new clip uses native big endian object and frame counts plus visible flags");
        clip[8]=0;doc.Clip=clip;
        Check(ChartExport.Clip(doc).SequenceEqual(clip),"matching original clip visibility flags preserved");
        doc.Clip=new byte[8];ChartDocument.PutI(doc.Clip,0,1);ChartDocument.PutI(doc.Clip,4,4);
        Check(ChartExport.Clip(doc).Length==128,"malformed imported clip rebuilt instead of emitted");
        var extended=new Note{Type=9,Time=1000,Duration=1,Extension=true};
        extended.Raw=doc.Record(extended);doc.Notes.Add(extended);
        var extResult=ChartExport.Write(doc,Path.Combine(folder,"extension.bytes"),new JObject{["overwrite"]=true});
        var extLoaded=ChartDocument.Load((string)extResult["path"]);
        Check(extLoaded.Notes.Any(n=>n.Extension&&n.Type==9&&n.Time==1000),
            "generated ext companion retains extension note records");
        Check(NoteTimingDocument.Read(extLoaded,true).Tables[1].Count==1,
            "generated ext companion contains native default timing table");
        Check(Math.Abs(extLoaded.Length-doc.Length)<1,"new export retains native chart duration");
        Check(ChartExport.DefaultName(extLoaded)=="sw_extension_hard_1","native filename metadata inferred on load");
        Check(ChartDocument.Restore(extLoaded.Snapshot()).ExportDifficulty=="hard","export metadata survives workspace roundtrip");
        doc.AudioPath=Path.Combine(folder,"source.ogg");File.WriteAllBytes(doc.AudioPath,new byte[]{79,103,103,83,1,2,3});
        var audioResult=ChartExport.Write(doc,Path.Combine(folder,"audio.bytes"),new JObject{["overwrite"]=true});
        Check(Path.GetFileName((string)audioResult["audioPath"])=="audio.ogg"&&
            File.ReadAllBytes((string)audioResult["audioPath"]).SequenceEqual(File.ReadAllBytes(doc.AudioPath)),
            "associated music exported by default with original bytes and native song name");
        ChartExport.Write(doc,Path.Combine(folder,"sw_audio_easy_1.bytes"),new JObject{["overwrite"]=true});
        Check((string)ChartExport.Write(doc,Path.Combine(folder,"sw_audio_normal_2.bytes"),null)["audioPath"]==(string)audioResult["audioPath"],
            "different difficulties share identical existing song audio without overwrite permission");
        string noAudio=Path.Combine(folder,"mute.bytes");
        Check((string)ChartExport.Write(doc,noAudio,new JObject{["overwrite"]=true,["includeAudio"]=false})["audioPath"]==null,
            "explicit includeAudio false omits music");
        doc.AudioOffset=200;
        Fails(()=>ChartExport.Write(doc,Path.Combine(folder,"offset.bytes"),new JObject{["overwrite"]=true}),
            "audio offset cannot silently export unsynchronized source music");
        Check(!File.Exists(Path.Combine(folder,"sw_offset_hard_1.bytes")),"offset failure occurs before chart write");
        var offset=ChartExport.Write(doc,Path.Combine(folder,"offset.bytes"),new JObject{["overwrite"]=true},()=>new byte[]{82,73,70,70});
        Check(((string)offset["audioPath"]).EndsWith("offset.wav")&&(bool)offset["audioOffsetBaked"],
            "offset export uses runtime audio baking callback and WAV name");
        doc.AudioPath=Path.Combine(folder,"missing.ogg");doc.AudioOffset=0;
        Fails(()=>ChartExport.Write(doc,Path.Combine(folder,"missing.bytes"),new JObject{["overwrite"]=true}),
            "missing associated music fails before writing chart");
        Fails(()=>ChartExport.ResolvePath(doc,"relative.bytes"),"native export rejects relative path");
        Fails(()=>ChartExport.ResolvePath(doc,Path.Combine(folder,"x.bytes"),new JObject{["variant"]=3}),"native export rejects unsupported variant");
        Fails(()=>ChartExport.ResolvePath(doc,Path.Combine(folder,"x.bytes"),new JObject{["songId"]="../x"}),"native song ID cannot escape directory");
        Fails(()=>ChartExport.Write(doc,Path.Combine(ChartDocument.ProtectedRoot,"song.bytes"),null),"native export protects original game");
        McpPreview.Size(new JObject(),16d/9,out int width,out int height);
        Check(width==1280&&height==720,"MCP default screenshot follows viewport aspect");
        McpPreview.Size(new JObject{["height"]=640},.75,out width,out height);
        Check(width==480&&height==640,"MCP portrait screenshot dimension inferred");
        Fails(()=>McpPreview.Size(new JObject{["width"]=1},1,out _,out _),"screenshot rejects tiny dimensions");
        Fails(()=>McpPreview.Size(new JObject{["width"]=64.5},1,out _,out _),"screenshot rejects fractional dimensions");
        Fails(()=>McpPreview.Destination(new JObject{["path"]="relative.png"}),"screenshot requires absolute path");
        using(var host=new Host())
        {
            string before=host.Document.Snapshot();host.Busy=true;
            var image=host.Tools.Execute("editor_screenshot",new JObject{["width"]=640});
            Check((string)image["image"]["mimeType"]=="image/png"&&before==host.Document.Snapshot()&&host.Commits==0,
                "read-only screenshot protocol fixture available while playing without chart changes");
        }
    }
    static void SceneAssetChecks(string output)
    {
        string obj=Path.Combine(output,"scene-triangle.obj");
        File.WriteAllText(obj,"v 0 0 0\nv 2 0 0\nv 0 2 0\nf 1 2 3\n");
        var mask=StageAssetImport.ColorMask(new[]{new Color32(255,0,0,255),new Color32(255,0,0,0),
            new Color32(0,0,255,255),new Color32(255,0,0,255)},2,2,new Color32(255,0,0,255),0);
        Check(mask.SequenceEqual(new[]{true,false,false,true}),"image color extraction respects target color and transparency");
        var vector=StageAssetImport.VectorImage(mask,2,2,20,"mcp-image");
        Check(StageAssetImport.MeshObj(vector.Files[vector.Name+".tumo"]).Length>0,
            "image mask converts to real native planar mesh with exportable geometry");
        Fails(()=>StageAssetImport.VectorImage(new bool[4],2,2,20,"empty"),"empty color mask cannot create invisible mesh");
        using(var host=new Host())
        {
            var imported=host.Tools.Execute("scene_assets",host.Guard(new JObject{
                ["action"]="import_model",["path"]=obj,["fields"]=Json("{position:[12,8,4],rotation:[0,45,0],scale:[2,2,2],color:[80,120,240,255],boneRotation:[1,2,3]}")}));
            string name=(string)imported["model"];var stage=StageDocument.Read(host.Document);
            Check(stage.Props.Count==1&&stage.Models[stage.Props[0].Model]==name&&stage.Props[0].Vector(11).x==12,
                "MCP imports real OBJ, registers resource and places model");
            Check(stage.Props[0].Vector(63).y==2&&stage.Props[0].Vector(35).y==45&&
                ((Color32)stage.Props[0].Color).b==240,"model bone rotation and base appearance use native fields");
            Check((int)imported["addedIndices"][0]==0&&host.Document.ImportedAssets.ContainsKey(name+".tumo"),
                "import returns usable object indices and self-contained native resource");
            var catalog=host.Tools.Execute("scene_catalog",new JObject{["search"]=name});
            Check((int)catalog["total"]==1&&(int)catalog["items"][0]["modelIndices"][0]==0,
                "model catalog includes imported models and scene instances");
            var visual=host.Tools.Execute("scene_catalog",Json("{category:'effect_programs',offset:1,limit:1}"));
            Check((int)visual["items"][0]==20&&(int)visual["nextOffset"]==2,"visual resource catalog supports pagination");
            host.Tools.Execute("editor_control",host.Guard(Json("{action:'undo'}")));
            Check(host.Document.ImportedAssets.Count==0&&StageDocument.Read(host.Document).Props.Count==0,
                "undo removes imported model and scene instance together");
            host.Tools.Execute("editor_control",host.Guard(Json("{action:'redo'}")));
            Fails(()=>host.Tools.Execute("scene_assets",host.Guard(new JObject{["action"]="import_model",["path"]=obj,["place"]=false,["fields"]=new JObject()})),
                "library-only import rejects ignored placement settings");
            host.Tools.Execute("gc_add_models",host.Guard(Json("{models:[{model:'',position:[10,0,0]},{model:'"+name+"',parent:1,position:[2,0,0]}]}")));
            stage=StageDocument.Read(host.Document);
            Check(stage.Props[2].Parent==1,"MCP scene construction creates group and child with native hierarchy");
            host.Tools.Execute("scene_assets",host.Guard(Json("{action:'scene_names',sceneAction:'add',name:'First'}")));
            host.Tools.Execute("scene_assets",host.Guard(Json("{action:'scene_names',sceneAction:'add',name:'Second'}")));
            host.Tools.Execute("gc_edit_models",host.Guard(Json("{indices:[0],fields:{scene:'First'}}")));
            host.Tools.Execute("gc_edit_models",host.Guard(Json("{indices:[2],fields:{scene:'Second'}}")));
            host.Tools.Execute("scene_assets",host.Guard(Json("{action:'scene_names',sceneAction:'rename',sceneIndex:1,name:'Stage'}")));
            Check(StageDocument.Read(host.Document).Scenes[1]=="Stage","scene names can be created and renamed");
            host.Tools.Execute("scene_assets",host.Guard(Json("{action:'scene_names',sceneAction:'delete',sceneIndex:0}")));
            stage=StageDocument.Read(host.Document);
            Check(stage.Props[0].Scene==-1&&stage.Props[2].Scene==0&&stage.Scenes[0]=="Stage",
                "deleting scene name remaps all native object scene references");
            Fails(()=>host.Tools.Execute("scene_assets",host.Guard(Json("{action:'scene_names',sceneAction:'add',name:'stage'}"))),
                "scene name table rejects ambiguous duplicates");
            Fails(()=>host.Tools.Execute("gc_model_keys",host.Guard(Json("{indices:[0],channel:'position',keys:[{timeMs:1000,value:[1,2,3]}]}"))),
                "model animation cannot add keys without recording");
            host.Tools.Execute("editor_control",host.Guard(Json("{action:'recording',enabled:true}")));
            host.Tools.Execute("chart_apply",host.Guard(Json("{operations:["+
                "{kind:'model_keys',indices:[0],channel:'position',keys:[{timeMs:1000,value:[1,2,3],blend:1,loop:true},{timeMs:2000,value:[4,5,6]}]},"+
                "{kind:'model_keys',indices:[0],channel:'rotation',keys:[{timeMs:1000,value:[0,90,0]}]},"+
                "{kind:'model_keys',indices:[0],channel:'scale',keys:[{timeMs:1000,value:[2,2,2]}]},"+
                "{kind:'model_keys',indices:[0],channel:'color',keys:[{timeMs:1000,value:[10,80,240,255]}]},"+
                "{kind:'model_keys',indices:[0],channel:'visible',keys:[{timeMs:1000,value:false,blend:0}]}]}")));
            var models=host.Tools.Execute("chart_query",Json("{category:'models'}"));
            Check((bool)models["items"][0]["keys"]["position"][0]["loop"]&&
                (int)models["items"][0]["boneRotation"][2]==3,"model query returns loop flag and bone rotation");
            Check(stage.Props[2].Parent==1&&StageDocument.Read(host.Document).Props[0].Keys.All(k=>k.Count>0),
                "all five native animation channels authored through MCP");
            host.Tools.Execute("editor_control",host.Guard(Json("{action:'recording',enabled:false}")));
            host.Tools.Execute("gc_model_keys",host.Guard(Json("{indices:[0],channel:'position',keys:[{timeMs:1000,loop:false,blend:2}]}")));
            stage=StageDocument.Read(host.Document);var key=stage.Props[0].Keys[1][0];
            Check(key[4]==0&&key[5]==2&&ChartDocument.F(key,6)==1,"existing animation flags edit without changing value or recording");
            string before=host.Document.Snapshot();
            Fails(()=>host.Tools.Execute("scene_assets",host.Guard(Json("{action:'copy_animation',sourceIndex:0,indices:[2]}"))),
                "animation copy respects recording guard");
            Check(host.Document.Snapshot()==before,"failed animation copy leaves entire chart unchanged");
            host.Tools.Execute("editor_control",host.Guard(Json("{action:'recording',enabled:true}")));
            host.Tools.Execute("scene_assets",host.Guard(Json("{action:'copy_animation',sourceIndex:0,indices:[2],offsetMs:500}")));
            stage=StageDocument.Read(host.Document);
            Check(ChartDocument.I(stage.Props[2].Keys[1][0],0)==1500&&stage.Props[2].Keys.All(k=>k.Count>0),
                "copy animation reuses all native channels at requested time offset");
            var duplicate=host.Tools.Execute("scene_assets",host.Guard(Json("{action:'duplicate_models',indices:[1],offset:[20,0,0]}")));
            stage=StageDocument.Read(host.Document);
            Check(stage.Props.Count==5&&stage.Props[4].Parent==3&&stage.Props[3].Vector(11).x==30&&stage.Props[4].Vector(11).x==2,
                "scene duplication remaps hierarchy and offsets root once");
            Check(stage.Props[4].Keys[1][0].SequenceEqual(stage.Props[2].Keys[1][0])&&
                (int)duplicate["mapping"][1]["index"]==4,"duplicated animation bytes and returned source mappings preserved");
            host.Tools.Execute("editor_control",host.Guard(Json("{action:'recording',enabled:false}")));
            Fails(()=>host.Tools.Execute("scene_assets",host.Guard(Json("{action:'duplicate_models',indices:[0]}"))),
                "duplicating animated model requires recording for new object keys");
            host.Tools.Execute("scene_assets",host.Guard(Json("{action:'copy_animation',sourceIndex:0,indices:[0],replace:true}")));
            Check(StageDocument.Read(host.Document).Props[0].Keys[1][0][5]==2,
                "replacing existing animation at same times remains allowed without recording");
            host.Tools.Execute("editor_control",host.Guard(Json("{action:'recording',enabled:true}")));
            before=host.Document.Snapshot();
            Fails(()=>host.Tools.Execute("scene_assets",host.Guard(Json("{action:'copy_animation',sourceIndex:0,indices:[2,99],replace:true}"))),
                "batch animation rejects invalid target");
            Check(before==host.Document.Snapshot(),"invalid batch cannot clear valid target animation");
            Fails(()=>host.Tools.Execute("scene_assets",host.Guard(Json("{action:'copy_animation',sourceIndex:0,indices:[2],offsetMs:-2000}"))),
                "negative shifted key times rejected");
            Fails(()=>host.Tools.Execute("gc_edit_models",host.Guard(Json("{indices:[1],fields:{parent:2}}"))),
                "scene parenting rejects cycles");
            var oldKeys=stage.Props[0].Keys.SelectMany(k=>k).SelectMany(k=>k).ToArray();
            host.Tools.Execute("scene_assets",host.Guard(Json("{action:'convert_models',indices:[0],structural:false}")));
            stage=StageDocument.Read(host.Document);
            Check(stage.Props[0].Header[8]==1&&stage.Props[0].Keys.SelectMany(k=>k).SelectMany(k=>k).SequenceEqual(oldKeys)&&
                stage.Props[0].Vector(11).x==12,"convert to mesh preserves animation timestamps and placement");
            string exports=Path.Combine(output,"scene-assets-export");
            var exported=host.Tools.Execute("scene_assets",host.Guard(new JObject{["action"]="export_mesh",["indices"]=new JArray(0),["path"]=exports,["overwrite"]=true}));
            Check(File.ReadAllText((string)exported["files"][0]).Contains("l "),"MCP exports actual wire geometry as OBJ");
            Fails(()=>host.Tools.Execute("scene_assets",host.Guard(new JObject{["action"]="export_mesh",["indices"]=new JArray(0),["path"]=exports})),
                "model export never overwrites implicitly");
            Fails(()=>host.Tools.Execute("scene_assets",host.Guard(new JObject{["action"]="export_mesh",["indices"]=new JArray(0),["path"]=ChartDocument.ProtectedRoot})),
                "model export protects original game project");
            exported=host.Tools.Execute("scene_assets",host.Guard(new JObject{["action"]="export_assets",["indices"]=new JArray(2),["path"]=exports,["overwrite"]=true}));
            Check(StageAssetImport.Model((string)exported["files"][0]).Files.Count>0,"extracted native model can be imported again");
            host.Library["library.tumo"]=host.Document.ImportedAssets[name+".tumo"];
            var reused=host.Tools.Execute("scene_assets",host.Guard(Json("{action:'reuse_model',name:'library',fields:{position:[30,0,0]}}")));
            Check((string)reused["model"]=="library"&&host.Document.ImportedAssets.ContainsKey("library.tumo"),
                "model library reuse embeds resource and creates reusable scene object");
            host.Tools.Execute("scene_assets",host.Guard(new JObject{["action"]="import_model",["path"]=obj,["place"]=false}));
            Check(StageDocument.Read(host.Document).Props.Count==6,"library-only import creates no scene object");
            string workspace=Path.Combine(output,"scene-assets.gcedit"),native=Path.Combine(output,"scene-assets.bytes");
            host.Tools.Execute("chart_save",host.Guard(new JObject{["path"]=workspace,["overwrite"]=true}));
            native=(string)host.Tools.Execute("chart_export",host.Guard(new JObject{["path"]=native,["overwrite"]=true}))["path"];
            var reloaded=ChartDocument.Load(native);var restored=ChartDocument.Restore(File.ReadAllText(workspace));
            Check(StageDocument.Read(reloaded).Props[4].Parent==3&&StageDocument.Read(reloaded).Props[2].Keys[1].Count==2,
                "native export reload preserves assembled hierarchy and animation");
            Check(restored.ImportedAssets.Keys.SequenceEqual(host.Document.ImportedAssets.Keys)&&
                StageDocument.Read(restored).Props[0].Keys[1][0][5]==2,"workspace reload retains imported resources and interpolation");
            before=host.Document.Snapshot();
            Fails(()=>host.Tools.Execute("scene_assets",host.Guard(Json("{action:'reuse_model',name:'../escape'}"))),"resource names reject path traversal");
            Fails(()=>host.Tools.Execute("scene_assets",host.Guard(Json("{action:'import_model',path:'relative.obj'}"))),"model import requires absolute path");
            Fails(()=>host.Tools.Execute("scene_assets",host.Guard(Json("{action:'import_image',path:'missing.png',color:[255,0,0,255]}"))),"image import rejects missing file before allocating texture");
            Check(before==host.Document.Snapshot(),"failed asset operations preserve saved chart and resources");
        }
    }
    static void DocumentLifecycleChecks(string output)
    {
        using(var host=new Host())
        {
            var args=Json("{settings:{title:'MCP new',bpm:150,lengthSeconds:180,audioOffsetMs:750,noteAppearBeats:6,railSpeed:3,noteSpeed:8,movingNotes:true}}");
            string id=host.Id;host.Tools.Execute("chart_new",host.Guard(args));
            Check(host.Id!=id&&host.Dirty&&!host.Recording&&host.Document.Notes.Count==0,"new chart resets session and recording and starts unsaved");
            Check(host.Document.Title=="MCP new"&&host.Document.Tempos[0].Bpm==150&&host.Document.Length==180000&&
                host.Document.AudioOffset==750&&host.Document.DefaultNoteAppear==6&&host.Document.RailSpeeds[0].Speed==3&&
                host.Document.BrushTemplate.Raw[37]==1,"MCP new applies UI initialization parameters");
            Check(host.Document.SilentEditing&&host.Document.AudioPath=="","new chart without music enables silent editing");
            string snapshot=host.Document.Snapshot();id=host.Id;
            Fails(()=>host.Tools.Execute("chart_new",host.Guard()),"new chart protects unsaved changes");
            Fails(()=>host.Tools.Execute("chart_new",host.Guard(Json("{discardUnsaved:true,settings:{bpm:0}}"))),
                "invalid new settings rejected before replacing current chart");
            Fails(()=>host.Tools.Execute("chart_new",host.Guard(Json("{discardUnsaved:true,settings:{typo:123}}"))),
                "unknown new settings cannot be silently ignored");
            Check(host.Id==id&&host.Document.Snapshot()==snapshot,"failed replacement preserves chart and session");
            var stateArgs=host.Guard(Json("{keys:[{timeMs:0,bpm:180},{timeMs:2000,bpm:120}],retimeRailBeats:false}"));
            host.Tools.Execute("gc_tempo_keys",stateArgs);
            Check(host.Document.Tempos.Count==2&&host.Document.Tempos[0].Bpm==180,"MCP supports initial and changing BPM");
            host.Tools.Execute("gc_chart_settings",host.Guard(Json("{fields:{Title:'Configured',AudioOffset:300,BeatGridOffset:250,DefaultNoteAppear:8},style:{visibleBeats:8}}")));
            Check(host.Document.Title=="Configured"&&host.Document.AudioOffset==300&&host.Document.BeatGridOffset==250&&
                host.Document.DefaultNoteAppear==8,"MCP edits chart title audio/grid offsets and note defaults");
            string osu=Path.Combine(output,"mcp-import.osu");
            File.WriteAllText(osu,"osu file format v14\n[General]\nMode:3\nAudioLeadIn:750\nAudioFilename:missing.mp3\n"+
                "[Metadata]\nTitle:Imported\nVersion:4K\n[Difficulty]\nCircleSize:4\n"+
                "[TimingPoints]\n250,500,4,2,1,80,1,0\n1500,400,4,2,1,80,1,0\n"+
                "[HitObjects]\n64,192,1000,1,0,0:0:0:0:\n192,192,1250,128,0,2250:0:0:0:0:\n");
            Fails(()=>host.Tools.Execute("chart_import_osu",host.Guard(new JObject{["path"]=osu,["discardUnsaved"]=true})),
                "missing osu music requires explicit silent editing or replacement audio");
            var importedArgs=new JObject{["path"]=osu,["discardUnsaved"]=true,["silentEditing"]=true};
            id=host.Id;host.Tools.Execute("chart_import_osu",host.Guard(importedArgs));
            Check(host.Id!=id&&host.Dirty&&host.Document.Notes.Count==2&&host.Document.Notes[1].Type==3,
                "osu MCP import replaces session and keeps hold notes unsaved");
            Check(host.Document.AudioOffset==750&&host.Document.BeatGridOffset==1000&&
                host.Document.Notes[0].Time==1750&&host.Document.Tempos.Last().Time==2250&&host.Document.Tempos.Last().Bpm==150,
                "osu MCP import preserves lead-in beat origin tempo changes and note timing");
            Check(host.Document.SilentEditing&&host.Document.AudioPath=="","osu explicit silent import does not retain missing audio");
            host.Tools.Execute("chart_open",host.Guard(importedArgs));
            Check(host.Document.Notes.Count==2&&host.Dirty,"general chart_open also routes osu through production importer");
            string audio=Path.Combine(output,"mcp-import.wav");File.WriteAllBytes(audio,Array.Empty<byte>());
            importedArgs.Remove("silentEditing");importedArgs["audioPath"]=audio;
            host.Tools.Execute("chart_import_osu",host.Guard(importedArgs));
            Check(host.Document.AudioPath==audio&&!host.Document.SilentEditing,"osu import accepts explicit replacement audio");
            var changedAudio=McpDocumentFiles.WithAudio(host.Document,Json("{silentEditing:true}"));
            Check(changedAudio.SilentEditing&&changedAudio.AudioPath==""&&host.Document.AudioPath==audio,
                "changing audio association works on isolated undoable document");
            changedAudio=McpDocumentFiles.WithAudio(changedAudio,new JObject{["audioPath"]=audio});
            Check(!changedAudio.SilentEditing&&changedAudio.AudioPath==audio,"music association can be restored without replacing chart");
            Fails(()=>McpDocumentFiles.WithAudio(host.Document,Json("{audioPath:'relative.ogg'}")),"audio replacement requires existing absolute path");
            Fails(()=>McpDocumentFiles.WithAudio(host.Document,new JObject{["audioPath"]=osu}),"audio replacement enforces supported file types");
            host.Tools.Execute("editor_control",host.Guard(Json("{action:'new',discardUnsaved:true}")));
            Check(host.Document.Notes.Count==0&&host.Dirty,"legacy editor_control new uses same guarded creation path");
        }
    }
    static void ModelPickingChecks()
    {
        foreach(bool topOrigin in new[]{false,true})
        foreach(var viewport in new[]{
            new Rect(0,0,1920,1080),new Rect(294,165,1180,790),
            new Rect(740,110,480,854),new Rect(126,370,960,540)})
        {
            var raster=SelectionViewport.RasterRect(viewport,1440,topOrigin);
            var firstPixel=SelectionViewport.MaskUv(new Vector2(raster.x,raster.y),raster);
            var opposite=SelectionViewport.MaskUv(new Vector2(raster.x+raster.z,raster.y+raster.w),raster);
            Check(firstPixel==Vector2.zero&&opposite==Vector2.one,
                "selection mask viewport bounds match raster orientation "+topOrigin+" "+viewport);
            var sample=SelectionViewport.MaskUv(new Vector2(raster.x+viewport.width*.2f,
                raster.y+viewport.height*.73f),raster);
            Check(Math.Abs(sample.x-.2f)<1e-6&&Math.Abs(sample.y-.73f)<1e-6,
                "selection composite preserves asymmetric position in offset and portrait viewports "+topOrigin);
            Check(Math.Abs(raster.y-(topOrigin?1440-viewport.yMax:viewport.y))<1e-6,
                "selection raster origin uses actual target height "+topOrigin);
        }
        Vector3 a=new Vector3(-2,0,0),b=new Vector3(2,0,0);
        var vertices=new[]{a,a,b,b,new Vector3(0,2,0)};
        var wire=new[]{new Vector4(b.x,b.y,b.z,-2),new Vector4(b.x,b.y,b.z,2),
            new Vector4(a.x,a.y,a.z,-2),new Vector4(a.x,a.y,a.z,2),Vector4.zero};
        var mesh=ScenePicking.MeshData(vertices,new[]{0,1,2,0,2,3},wire,Array.Empty<int>());
        Check(mesh.Triangles.Length==0&&mesh.Segments.Length==1&&mesh.Segments[0].a==a&&mesh.Segments[0].b==b,
            "shader-expanded wire triangles produce one selectable center segment");
        mesh=ScenePicking.MeshData(vertices,new[]{0,1,2,0,2,3,0,2,4},wire,new[]{2,0});
        Check(mesh.Triangles.SequenceEqual(new[]{0,2,4})&&mesh.Segments.Length==1,
            "mixed face and wire meshes preserve face picking and deduplicate reversed lines");
        mesh=ScenePicking.MeshData(vertices,new[]{0,2,4},Array.Empty<Vector4>(),new[]{0,2,2,0,0,0});
        Check(mesh.Triangles.Length==3&&mesh.Segments.Length==1,
            "ordinary meshes and unexpanded line topology remain selectable");
        Vector3 screenA=new Vector3(100,100,10),screenB=new Vector3(200,100,30);
        Check(ScenePicking.ScreenSegment(new Vector2(150,106),screenA,screenB,7,true,out float along)&&
            Math.Abs(along-.25f)<.00001f,"thin model lines allow seven-pixel hit tolerance with perspective-correct depth");
        Check(ScenePicking.ScreenSegment(new Vector2(150,106),screenA,screenB,7,false,out along)&&
            Math.Abs(along-.5f)<.00001f,"orthographic wire picking uses linear depth");
        Check(!ScenePicking.ScreenSegment(new Vector2(150,108),screenA,screenB,7,true,out _)&&
            !ScenePicking.ScreenSegment(new Vector2(150,130),screenA,screenB,7,true,out _),
            "empty space inside a wire model bounding box does not count as a hit");
        Check(ScenePicking.ScreenSegment(new Vector2(94,100),screenA,screenB,7,true,out along)&&along==0&&
            !ScenePicking.ScreenSegment(new Vector2(90,100),screenA,screenB,7,true,out _),
            "wire endpoints have bounded clickable padding");
        Check(!ScenePicking.ScreenSegment(new Vector2(150,100),new Vector3(100,100,-1),screenB,7,true,out _),
            "unclipped segments behind the camera cannot be selected");
        Check(ScenePicking.ScreenSegment(new Vector2(104,100),screenA,screenA,7,true,out along)&&along==0,
            "end-on wire segments can still be clicked");
    }
    static void FileTypeChecks(string output)
    {
        Check(new[]{"song.bytes","song.dat","song.bytes.gz","song.DAT.GZ","song.gcedit","song.osu"}
            .All(p=>GCEditor.SceneUI.ImportFileTypes.Accepts(p,GCEditor.SceneUI.ImportFileTypes.Chart)),
            "chart import accepts only named chart formats including compound gzip suffixes");
        Check(new[]{"song.gz","song.zip","song.dat.gz.exe","song.gcedit.json","song.txt",""}
            .All(p=>!GCEditor.SceneUI.ImportFileTypes.Accepts(p,GCEditor.SceneUI.ImportFileTypes.Chart)),
            "chart import rejects arbitrary gzip archives and disguised file suffixes");
        Check(new[]{"music.OGG","music.wav","music.mp3"}
            .All(p=>GCEditor.SceneUI.ImportFileTypes.Accepts(p,GCEditor.SceneUI.ImportFileTypes.Audio))&&
            !GCEditor.SceneUI.ImportFileTypes.Accepts("music.mp4",GCEditor.SceneUI.ImportFileTypes.Audio),
            "audio picker whitelist matches supported audio formats case insensitively");
        Check(new[]{"image.png","image.JPG","image.jpeg"}
            .All(p=>GCEditor.SceneUI.ImportFileTypes.Accepts(p,GCEditor.SceneUI.ImportFileTypes.Image))&&
            !GCEditor.SceneUI.ImportFileTypes.Accepts("image.svg",GCEditor.SceneUI.ImportFileTypes.Image),
            "image picker accepts PNG and JPEG and excludes vector files");
        Check(new[]{"model.obj","model.TUMO"}
            .All(p=>GCEditor.SceneUI.ImportFileTypes.Accepts(p,GCEditor.SceneUI.ImportFileTypes.Model))&&
            !GCEditor.SceneUI.ImportFileTypes.Accepts("model.fbx",GCEditor.SceneUI.ImportFileTypes.Model),
            "model picker excludes formats without runtime importers");
        var document=ChartDocument.New();string before=document.Snapshot();
        var setup=NewChartSetup.Read(document);setup.Music="wrong.exe";
        Fails(()=>setup.Apply(document),"manual audio path cannot bypass file type validation");
        Check(before==document.Snapshot(),"rejected music path leaves chart unchanged");
        string invalid=Path.Combine(output,"not-a-chart.gz");File.WriteAllText(invalid,"invalid");
        Fails(()=>McpDocumentFiles.Open(new JObject{["path"]=invalid}),"MCP open also rejects unsupported suffixes");
        Check(GCEditor.SceneUI.ImportFileTypes.Patterns("bytes,dat.gz")=="*.bytes; *.dat.gz",
            "file dialogs display exact supported extensions");
    }
    static void CurveChecks(string output)
    {
        foreach(string function in ChartEditing.CurveFunctions)
        {
            var doc=ChartDocument.New();doc.RailSpeeds.Clear();
            doc.Rail=new List<RailPoint>{new RailPoint{Time=0},new RailPoint{Time=16000,Position=new Vector3(100,0,0)},
                new RailPoint{Time=18000,Position=new Vector3(120,0,0)}};
            var note=new Note{Time=2000};note.Raw=doc.Record(note);doc.Notes.Add(note);
            var settings=new RailCurveSettings{Function=function,Cycles=2,Segments=128,Amplitude=15};
            ChartEditing.ParametricRail(doc,0,1,settings);
            var points=doc.Rail.Where(p=>p.Time<=16000).ToArray();
            Check(points.Length==129&&points[0].Position==Vector3.zero&&points.Last().Position==new Vector3(100,0,0)&&
                doc.Rail.Last().Time==18000&&note.Time==2000,"parameterized curve retains endpoints outside path and note timing "+function);
            double length=0;for(int i=1;i<points.Length;i++)length+=Vector3.Distance(points[i-1].Position,points[i].Position);
            double distance=0,error=0;
            for(int i=1;i<points.Length;i++)
            {distance+=Vector3.Distance(points[i-1].Position,points[i].Position);error=Math.Max(error,Math.Abs(points[i].Time-16000*distance/length));}
            Check(error<=.501,"parametric arc-length timing within half-millisecond "+function);
            Check(points.Any(p=>Math.Abs(p.Position.y)>.01||Math.Abs(p.Position.z)>.01),"function produces non-straight geometry "+function);
            string path=Path.Combine(output,function+".bytes");File.WriteAllBytes(path,doc.SerializeChart());
            var loaded=ChartDocument.Load(path);
            Check(loaded.Rail.Count==130&&loaded.Rail.Zip(doc.Rail,(a,b)=>a.Time==b.Time&&a.Position==b.Position).All(v=>v),
                "function exports through existing native time and position records "+function);
            var before=loaded.Rail.Select(p=>(p.Time,p.Position)).ToArray();
            ChartEditing.RecoverRailCurves(loaded.Rail);
            Check(loaded.Rail.Select(p=>(p.Time,p.Position)).SequenceEqual(before)&&loaded.Rail.Count(ChartEditing.RailKey)<32,
                "native function recognition groups controls without altering samples "+function);
            ChartEditing.RefreshRailCurves(loaded.Rail);
            Check(loaded.Rail.Select((p,i)=>Vector3.Distance(p.Position,before[i].Position)).All(v=>v<.0001),
                "recovered controls preserve exact native curve detail "+function);
        }
        var bad=ChartDocument.New();string snapshot=bad.Snapshot();
        Fails(()=>ChartEditing.ParametricRail(bad,0,1,new RailCurveSettings{Segments=3000}),"excessive function sampling rejected");
        Check(bad.Snapshot()==snapshot,"invalid function preserves original chart");
    }
    static void NoteMovementAuthoringChecks(string output)
    {
        var doc=ChartDocument.New();
        var hit=new Note{Time=1500,Type=1,Appear=4,Duration=1};hit.Raw=doc.Record(hit);hit.Raw[37]=1;
        ChartDocument.PutF(hit.Raw,25,20);doc.Notes.Add(hit);
        ChartEditing.SetWorldMovementAngles(hit,90,30);
        var direction=ChartEditing.NoteMovementVector(hit);
        Check((direction-new Vector3((float)Math.Cos(Math.PI/6),.5f,0)).sqrMagnitude<1e-8f,
            "movement yaw and pitch use fixed world axes");
        hit.MovementFreePlane=true;hit.MovementPlaneRight=Vector3.forward;hit.MovementPlaneUp=Vector3.up;
        ChartEditing.SetWorldMovementAngles(hit,90,30);
        Check(!hit.MovementFreePlane&&(ChartEditing.NoteMovementVector(hit)-direction).sqrMagnitude<1e-8f,
            "world angle edit removes stale view-plane projection");
        var scene=(GCEditorScene)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(GCEditorScene));
        typeof(GCEditorScene).GetField("doc",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(scene,doc);
        object Call(string name,params object[] args)=>typeof(GCEditorScene)
            .GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(scene,args);
        Call("SetNoteMovementEnabled",new[]{hit},false);
        Call("SetNoteMovementEnabled",new[]{hit},true);
        Check((ChartEditing.NoteMovementVector(hit)-direction).sqrMagnitude<1e-8f,
            "enabling movement needs no camera and preserves world vector");
        Check(Math.Abs((double)Call("NoteMovementAngle",hit)-90)<1e-5,
            "movement angle readout is world yaw without a camera");
        doc.BrushTemplate=hit.Clone();
        var placed=(Note)Call("NewNote",2000d,1);
        Check((ChartEditing.NoteMovementVector(placed)-direction).sqrMagnitude<1e-8f,
            "new note copies world pitch and yaw from brush without camera remapping");
        foreach(int type in new[]{3,4,5,10,15})
        {
            var changed=ChartToolEditing.Apply(doc,new JArray(new JObject{
                ["kind"]="update_notes",["ids"]=new JArray(hit.Id),["fields"]=new JObject{["Type"]=type}}),false);
            Check(changed.Record(changed.Notes[0])[37]==0&&!changed.Notes[0].HasMovementDirection,
                "sustained type conversion disables movement "+type);
            var original=hit.Clone();original.Type=type;original.HasMovementDirection=false;
            original.Raw=doc.Record(original);original.Raw[37]=1;
            var legacy=ChartDocument.New();legacy.Notes.Add(original);legacy.BrushTemplate=original.Clone();
            var bytes=legacy.Record(original);
            Check(bytes[37]==1&&original.Raw.SequenceEqual(bytes),
                "loaded sustained movement remains byte-preserved "+type);
            var created=ChartToolEditing.Apply(legacy,new JArray(Json("{'kind':'add_notes','notes':[{'Time':2500}]}")),false);
            Check(created.Record(created.Notes.Last())[37]==0&&created.Record(created.Notes[0])[37]==1,
                "new sustained note never inherits native movement from brush "+type);
            Fails(()=>ChartToolEditing.Apply(legacy,new JArray(new JObject{
                ["kind"]="update_notes",["ids"]=new JArray(original.Id),
                ["fields"]=Json("{'Movement':{'enabled':true,'distance':12}}")}),false),
                "sustained movement authoring rejected "+type);
            var disabled=ChartToolEditing.Apply(legacy,new JArray(new JObject{
                ["kind"]="update_notes",["ids"]=new JArray(original.Id),
                ["fields"]=Json("{'Movement':{'enabled':false}}")}),false);
            Check(disabled.Record(disabled.Notes[0])[37]==0,"legacy sustained movement can be disabled "+type);
        }
        Fails(()=>ChartToolEditing.Apply(doc,new JArray(Json(
            "{'kind':'add_notes','notes':[{'Time':2200,'Type':3,'rawWrites':[{'offset':37,'type':'byte','value':1}]}]}")),false),
            "raw writes cannot bypass sustained movement policy");
        doc.Rail=new List<RailPoint>{
            new RailPoint{Time=0,Position=new Vector3(10,0,0)},
            new RailPoint{Time=1000,Position=new Vector3(0,0,-10)},
            new RailPoint{Time=2000,Position=new Vector3(-10,0,0)}};
        var inside=ChartEditing.RailNormalDirection(doc.Rail,1000,true,0);
        var outside=ChartEditing.RailNormalDirection(doc.Rail,1000,false,0);
        Check((inside-Vector3.back).sqrMagnitude<1e-8f&&(outside-Vector3.forward).sqrMagnitude<1e-8f,
            "curve inner and outer point toward and away from world curvature center");
        var tilted=ChartEditing.RailNormalDirection(doc.Rail,1000,true,90);
        Check(Math.Abs(Vector3.Dot(inside,tilted))<1e-5&&Math.Abs(tilted.y)>.999,
            "rail offset rotates normal about the three-dimensional tangent");
        var innerOp=new JObject{["kind"]="update_notes",["ids"]=new JArray(hit.Id),
            ["fields"]=Json("{'Time':1000,'Movement':{'enabled':true,'distance':-20,'railSide':'inner'}}")};
        var innerDoc=ChartToolEditing.Apply(doc,new JArray(innerOp),false);
        Check((ChartEditing.NoteMovementVector(innerDoc.Notes[0])-inside).sqrMagnitude<1e-8f&&
            ChartDocument.F(innerDoc.Record(innerDoc.Notes[0]),25)==20,"MCP rail side normalizes signed distance and bakes world direction");
        var nativeBytes=innerDoc.Record(innerDoc.Notes[0]);
        var motion=new WindowsNoteMotion(new Chart.Event{Type=1,DirectionFlagsA=1,MotionDistance=20,
            DirectionYaw=ChartDocument.F(nativeBytes,29),DirectionPitch=ChartDocument.F(nativeBytes,33)});
        motion.Sample(Vector3.zero,0,out _,out _,out var start);
        motion.Sample(Vector3.zero,1,out _,out _,out var end);
        Check((start-inside*20).sqrMagnitude<1e-6f&&end.sqrMagnitude<1e-8f,
            "inner preset starts inside and moves into the rail using native motion");
        string path=Path.Combine(output,"world-movement.bytes");innerDoc.Export(path);
        var reread=ChartDocument.Load(path);
        Check((ChartEditing.NoteMovementVector(reread.Notes[0])-inside).sqrMagnitude<1e-8f,
            "rail-relative movement survives native game-format export and reload");
        var worldOp=new JObject{["kind"]="update_notes",["ids"]=new JArray(hit.Id),
            ["fields"]=Json("{'Movement':{'yawDeg':270,'pitchDeg':-30}}")};
        var worldDoc=ChartToolEditing.Apply(doc,new JArray(worldOp),false);
        ChartEditing.WorldMovementAngles(worldDoc.Notes[0],out double yaw,out double pitch);
        Check(Math.Abs(yaw-270)<1e-5&&Math.Abs(pitch+30)<1e-5,"MCP exposes world yaw and pitch");
        Fails(()=>ChartToolEditing.Apply(doc,new JArray(new JObject{["kind"]="update_notes",["ids"]=new JArray(hit.Id),
            ["fields"]=Json("{'Movement':{'yawDeg':0,'railSide':'inner'}}")}),false),"conflicting movement coordinates fail atomically");
        var straight=new List<RailPoint>{
            new RailPoint{Time=0,Position=Vector3.zero},new RailPoint{Time=1000,Position=Vector3.right},
            new RailPoint{Time=2000,Position=Vector3.right},new RailPoint{Time=3000,Position=Vector3.right*2}};
        var normal=ChartEditing.RailNormalDirection(straight,1500,true,0);
        Check(Math.Abs(normal.magnitude-1)<1e-5&&Math.Abs(Vector3.Dot(normal,Vector3.right))<1e-5,
            "straight rail and stationary intervals have stable world perpendicular");
        var tiltedRail=doc.Rail.Select(p=>new RailPoint{Time=p.Time,
            Position=ChartEditing.RailWorld(MovementPlaneGeometry.Rotate(ChartEditing.RailWorld(p.Position),
                new Vector3(1,2,3),57))}).ToList();
        var rotated=ChartEditing.RailNormalDirection(tiltedRail,1000,true,0);
        Check((rotated-MovementPlaneGeometry.Rotate(inside,new Vector3(1,2,3),57)).sqrMagnitude<1e-8f,
            "rail inner direction follows three-dimensional curve rotation independently of view");
        var mixed=ChartDocument.Restore(doc.Snapshot());
        var slide=new Note{Type=2,Time=1200,Duration=1};slide.Raw=mixed.Record(slide);mixed.Notes.Add(slide);
        var mixedEdit=ChartToolEditing.Apply(mixed,new JArray(new JObject{
            ["kind"]="update_notes",["ids"]=new JArray(mixed.Notes.Select(n=>n.Id)),
            ["fields"]=Json("{'Movement':{'yawDeg':135,'pitchDeg':15}}")}),false);
        Check(mixedEdit.Notes.All(n=>{
            ChartEditing.WorldMovementAngles(n,out double y,out double p);
            return Math.Abs(y-135)<1e-5&&Math.Abs(p-15)<1e-5;}),
            "mixed hit and slide selection receives identical world movement direction");
        Fails(()=>ChartEditing.RailNormalDirection(new List<RailPoint>{
            new RailPoint(),new RailPoint{Time=1000}},0,true,0),"zero-length rail rejects side preset");
        var slides=new[]{new Note{Type=2,Time=1000,Yaw=90},new Note{Type=2,Time=1000,Yaw=90}};
        Check(ChartEditing.SeparateSlidePairs(slides,slides,n=>n.Yaw,(n,a)=>n.Yaw=a,
            NotePlacement.DefaultSlidePairAngle)==1&&Math.Abs(slides[0].Yaw-80)<1e-8&&Math.Abs(slides[1].Yaw-100)<1e-8,
            "same-direction slide pair separates twenty degrees around original direction");
        ChartEditing.SetWorldMovementAngles(slides[0],45,20);
        Check(!slides[0].HasMovementDirection&&slides[0].Yaw==45&&Math.Abs(slides[0].Pitch-20)<1e-5,
            "world slide movement remains linked to native arrow direction");
    }
    static void SkyChecks(string output)
    {
        var corners=new byte[22];
        for(int i=4;i<20;i++)corners[i]=(byte)(i*7);
        var defaults=ChartTables.NewBackgroundPoints(corners);
        Check(defaults[0]==1&&ChartTables.DefaultBackgroundPoints(corners)[0]==0,
            "new sky defaults to nine points while imported four-point fallback stays unchanged");
        defaults[1]=247;var copied=ChartTables.NewBackgroundPoints(corners,defaults);copied[1]=123;
        Check(defaults[1]==247&&copied[0]==1,"nine-point creation preserves colors with independent storage");
        var fresh=ChartToolEditing.Apply(ChartDocument.New(),new JArray(Json(
            "{'kind':'sky_colors','keys':[{'timeMs':0,'layout':'solid','colors':[[10,20,30,255]]}]}")),true);
        var freshCorners=ChartTables.Read(fresh.Sections[8],22);
        var freshPoints=ChartTables.BackgroundPoints(fresh,freshCorners);
        Check(freshPoints[0][0]==1&&freshPoints[0][1]==10&&freshPoints[0][2]==20,
            "MCP solid sky creation enables nine-point sampling");
        var source=ChartDocument.New();source.Sky.Frames.Add(new SkyFrame{Enabled=true,Spectrum=true});
        Fails(()=>source.Export(Path.Combine(output,"unsupported.bytes")),"export rejects non-native legacy sky extensions");
        var cleaned=ChartToolEditing.Apply(source,new JArray(Json("{'kind':'clear_preview_extensions'}")),false);
        Check(cleaned.Sky.Frames.Count==0&&source.Sky.Frames.Count==1,"legacy preview cleanup is an isolated undoable edit");
        foreach(bool reverse in new[]{false,true})
        {
            var doc=ChartDocument.New();
            var frames=new List<byte[]>{new byte[22],new byte[22],new byte[22]};
            for(int i=0;i<3;i++)
            {
                ChartDocument.PutI(frames[i],0,i*1000);frames[i][20]=1;
                for(int p=0;p<4;p++){frames[i][4+p*4]=(byte)(p*60);frames[i][5+p*4]=80;frames[i][7+p*4]=255;}
            }
            var points=frames.Select(ChartTables.DefaultBackgroundPoints).ToList();
            points[reverse?0:2][0]=1;
            points[reverse?0:2][1]=255;
            doc.Sections[8]=ChartTables.Write(frames,22);
            ChartTables.WriteExtension(doc,1,points,21);
            var normalized=ChartTables.BackgroundPoints(doc,frames);
            Check(normalized.All(p=>p[0]==1),"mixed four/nine continuous chain uses existing native nine-point mode "+reverse);
            int four=reverse?2:0;
            Check(normalized[four][1]==(frames[four][8]+frames[four][12])/2&&
                normalized[four][5]==(frames[four][4]+frames[four][8])/2,
                "four-point conversion preserves quad diagonal center and edge colors "+reverse);
            Check(normalized[reverse?0:2][1]==255,"authored nine-point center remains unchanged "+reverse);
            string path=Path.Combine(output,"mixed-sky-"+reverse+".bytes");File.WriteAllBytes(path,doc.SerializeChart());
            var loaded=ChartDocument.Load(path);var loadedFrames=ChartTables.Read(loaded.Sections[8],22);
            Check(loaded.Header.Length==52&&loadedFrames.Count==3&&ChartTables.BackgroundPoints(loaded,loadedFrames).All(p=>p[0]==1),
                "four/nine transition roundtrips in existing native directory and 21-byte color records "+reverse);
            Check(frames[0][20]==1&&ChartTables.Read(loaded.Sections[8],22)[0][20]==1,
                "transition retains original native interpolation flag "+reverse);
        }
        var hardFrames=new List<byte[]>{new byte[22],new byte[22]};
        ChartDocument.PutI(hardFrames[1],0,1000);
        var hardPoints=hardFrames.Select(ChartTables.DefaultBackgroundPoints).ToList();hardPoints[1][0]=1;
        Check(!ChartTables.NormalizeBackgroundTransitions(hardFrames,hardPoints)&&hardPoints[0][0]==0,
            "explicit hard cut remains a hard cut");
    }
    static void DisplayAndTextureChecks()
    {
        var doc=ChartDocument.New();doc.Length=60000;
        doc.Tempos=new List<Tempo>{new Tempo{Time=0,Bpm=120},new Tempo{Time=10000,Bpm=240}};
        ViewportFocus.DisplayWindow(doc,11000,0,1,1,out double from,out double to);
        Check(from==0&&to==60000,"all display covers entire chart");
        ViewportFocus.DisplayWindow(doc,11000,2,99,99,out from,out to);
        Check(Math.Abs(from-doc.Time(doc.Beat(11000)-2))<.001&&Math.Abs(to-doc.Time(doc.Beat(11000)+8))<.001,
            "preset is eight beats ahead and two behind instead of a symmetric range");
        ViewportFocus.DisplayWindow(doc,9500,2,0,0,out from,out to);
        Check(Math.Abs(to-doc.Time(doc.Beat(9500)+8))<.001,"display preset follows tempo changes");
        ViewportFocus.DisplayWindow(doc,11000,3,0,3,out from,out to);
        Check(from==11000&&Math.Abs(to-doc.Time(doc.Beat(11000)+3))<.001,"custom display permits zero rear range");
        ViewportFocus.DisplayWindow(doc,0,2,0,0,out from,out to);
        Check(from==0&&to<=doc.Length,"display is clamped at chart start");
        ChartEditing.SetRailVisibilityDefault(doc,8);ChartEditing.SetRailVisibility(doc,10000,3);
        ViewportFocus.DisplayWindow(doc,11000,1,99,99,out from,out to);
        Check(Math.Abs(to-doc.Time(doc.Beat(11000)+3))<.001,"game display follows native visibility events");
        var scene=(ChartScene)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(ChartScene));
        typeof(ChartScene).GetField("document",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(scene,doc);
        scene.SetDisplayWindow(true,9000,13000);
        scene.RailWindow(11,out int first,out int last);
        Check(first==9000&&last==13000,"rail and beat guides use display window updated for animation preview");
        scene.SetDisplayWindow(false,0,doc.Length);
        scene.RailWindow(11,out first,out last);
        Check(first==0&&last==60000,"all display restores complete rail after a limited preview");
        var ui=(GCEditorScene)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(GCEditorScene));
        void Set(string name,object value)=>typeof(GCEditorScene).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(ui,value);
        Set("doc",doc);Set("cursor",1000d);Set("editModels",true);Set("animationInitialized",true);
        Set("animationPreview",true);Set("showEventTimeline",true);Set("displayRangeMode",2);
        Set("animationClock",new AnimationTransport{Time=11000});
        object[] window={0d,0d};
        typeof(GCEditorScene).GetMethod("DisplayWindow",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(ui,window);
        ViewportFocus.DisplayWindow(doc,11000,2,0,0,out from,out to);
        Check((double)window[0]==from&&(double)window[1]==to,"object animation scrubbing drives the actual viewport display window");
        Check((double)typeof(GCEditorScene).GetField("cursor",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(ui)==1000,
            "object preview does not seek the song transport");
        string root=Path.Combine("Assets","StreamingAssets","GrooveCoaster","WindowsData");
        using(var archive=WindowsArchive.Read(Path.Combine(root,"Effect.aar")))
        using(var skin=WindowsArchive.Read(Path.Combine(root,"Skin.aar")))
        {
            var tables=new WindowsEffectTables(archive);
            var uv=WindowsIndexedTable.Read(skin.Get("0001_uv.dat"));
            int bodyBase=tables.SpriteTable(3);
            Check(bodyBase!=0,"bundled native body program has nonzero atlas base");
            bool bodyMatches=true;int tested=0;
            for(int id=0;id<uv.Count;id++)
            {
                int reference=WindowsNoteTexture.Reference(6,id,bodyBase);
                if(reference<0||reference>short.MaxValue)continue;
                bodyMatches&=tables.SpriteTable(3,WindowsNoteTexture.Offset(6,reference))==id;tested++;
            }
            Check(bodyMatches&&tested>0,"every offered body thumbnail maps to the same native texture after selection");
            foreach(int slot in new[]{8,16})
            {
                bool matches=true;int programs=0;
                for(int program=0;program<tables.Fect.Count;program++)
                {
                    int basis;
                    try{basis=tables.SpriteTable(program);}catch(InvalidDataException){continue;}
                    for(int id=0;id<uv.Count;id++)
                    {
                        int reference=WindowsNoteTexture.Reference(slot,id,basis);
                        if(reference<0||reference>short.MaxValue)continue;
                        matches&=tables.SpriteTable(program,WindowsNoteTexture.Offset(slot,reference))==id;
                    }
                    programs++;
                }
                Check(matches&&programs>0,"effect thumbnail mapping follows native program and texture bias for slot "+slot);
            }
        }
        var raw=doc.Record(new Note{Type=1});
        raw[10]=0;raw[11]=6;raw[12]=255;raw[13]=255;raw[18]=0;raw[19]=9;
        Check(WindowsNoteTexture.Program(raw,6)==3&&WindowsNoteTexture.Program(raw,8)==6&&
            WindowsNoteTexture.Program(raw,16)==9,"texture browser uses body hit and trail programs separately");
        raw[12]=0;raw[13]=7;
        Check(WindowsNoteTexture.Program(raw,8)==7,"hit texture preview honors alternate effect program");
    }
    static void CameraKeyChecks()
    {
        var view=CameraEditing.CaptureView(new Vector3(12,8,-30),new Vector3(12,8,10),Vector3.up,false,1500);
        Check(view.Length==59&&ChartDocument.I(view,0)==1500&&view[4]==4&&view[30]==1,
            "captured free view uses existing fixed perspective camera record");
        Check(ChartDocument.F(view,43)==12&&ChartDocument.F(view,47)==8&&ChartDocument.F(view,51)==30&&
            ChartDocument.F(view,31)==12&&ChartDocument.F(view,35)==8&&ChartDocument.F(view,39)==-10&&
            ChartDocument.F(view,6)==40,"free camera eye and target convert to native coordinates");
        Check(Math.Abs(ChartDocument.F(view,55))<.001,"upright captured camera has no artificial roll");
        var rolled=CameraEditing.CaptureView(Vector3.zero,Vector3.forward,Vector3.right,true,2500);
        Check(rolled[30]==0&&Math.Abs(ChartDocument.F(rolled,55)-90)<.001,
            "camera capture preserves orthographic flag and roll");
        Fails(()=>CameraEditing.CaptureView(Vector3.one,Vector3.one,Vector3.up,false,0),
            "camera capture rejects coincident eye and target");
        var capturedFrames=new List<byte[]>{view};
        CameraEditing.Upsert(capturedFrames,rolled,1500);
        Check(capturedFrames.Count==1&&ReferenceEquals(capturedFrames[0],rolled)&&ChartDocument.I(rolled,0)==1500,
            "recording current free view updates an existing frame without duplication");
        var capturedDoc=ChartDocument.New();capturedDoc.Sections[4]=ChartTables.Write(capturedFrames,59);
        var roundtrip=ChartTables.Read(ChartDocument.Restore(capturedDoc.Snapshot()).Sections[4],59);
        Check(roundtrip.Count==1&&roundtrip[0].SequenceEqual(rolled),
            "captured camera record survives workspace save without custom chart fields");
        var initial=new byte[59];initial[5]=1;initial[30]=1;ChartDocument.PutF(initial,6,50);
        Check(CameraEditing.ChangedChannels(initial,null)==127,"initial camera frame initializes all channel lanes");
        var frame=(byte[])initial.Clone();ChartDocument.PutI(frame,0,2000);
        Check(CameraEditing.ChangedChannels(frame,initial)==0,"timestamp-only camera frame creates no redundant channel diamonds");
        int[] offsets={6,43,31,55,30,4,5};
        for(int lane=0;lane<offsets.Length;lane++)
        {
            var basis=(byte[])initial.Clone();if(lane==1||lane==2)basis[4]=4;
            frame=(byte[])basis.Clone();
            if(lane>=4)frame[offsets[lane]]=(byte)(basis[offsets[lane]]==0?1:0);
            else ChartDocument.PutF(frame,offsets[lane],ChartDocument.F(frame,offsets[lane])+10);
            Check(CameraEditing.ChangedChannels(frame,basis)==(1<<lane),"only edited camera lane marked "+lane);
        }
        frame=(byte[])initial.Clone();ChartDocument.PutF(frame,43,123);ChartDocument.PutF(frame,31,456);
        Check(CameraEditing.ChangedChannels(frame,initial)==0,"inactive fixed-pose fields do not clutter following-camera lanes");
        frame=(byte[])initial.Clone();ChartDocument.PutF(frame,6,50.000004f);
        Check(CameraEditing.ChangedChannels(frame,initial)==0,"camera float roundoff does not create channel diamonds");
        Check(ChartDocument.I(initial,0)==0&&ChartDocument.F(initial,6)==50,"camera lane inspection preserves native bytes");
        var prop=new StageDocument.Prop();
        var position=StageDocument.Key(1,0,prop);prop.Keys[1].Add(position);
        var copy=(byte[])position.Clone();ChartDocument.PutI(copy,0,1000);
        Check(!StageDocument.KeyChanged(prop,1,copy),"unchanged property skipped when inserting model transform keys");
        ChartDocument.PutF(copy,6,10);
        Check(StageDocument.KeyChanged(prop,1,copy),"changed model property produces a key");
        Check(StageDocument.KeyChanged(prop,3,StageDocument.Key(3,1000,prop)),"empty model channel allows an initial key");
        copy=(byte[])position.Clone();copy[5]=0;
        Check(StageDocument.KeyChanged(prop,1,copy),"animation interpolation edits remain meaningful");
    }
    static int Main(string[] args)
    {
        try
        {
            if(args.Length>=2&&args[0]=="--serve")
            {
                string fixture=Path.GetFullPath(args[1]);Directory.CreateDirectory(Path.GetDirectoryName(fixture));
                using(var host=new Host())
                {
                    host.Start();
                    File.WriteAllText(fixture,new JObject{["url"]="http://127.0.0.1:"+host.ListenPort+"/mcp/",
                        ["token"]=host.Token,["noteId"]=host.Document.Notes[0].Id,["stopPath"]=fixture+".stop"}.ToString());
                    Console.WriteLine("READY MCP integration host");
                    var timeout=DateTime.UtcNow.AddMinutes(4);
                    while(!File.Exists(fixture+".stop")&&DateTime.UtcNow<timeout)
                    {host.Server.Drain(host.Tools.Execute,2);Thread.Sleep(3);}
                }
                return 0;
            }
            string output=Path.GetFullPath(args.Length>0?args[0]:"Temp/OfflineMcp/data");Directory.CreateDirectory(output);
            DataChecks(output);Console.WriteLine("SUMMARY checks="+checks+" failures=0");return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
