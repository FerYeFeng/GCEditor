using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using UnityEditor;
using UnityEngine;

namespace GCEditor
{
    public static class AudioImportVerification
    {
        public static void RunAndBuild(){RunInternal(true);}
        [MenuItem("GCEditor/验证 FMOD 与 osu 导入")]
        public static void Run(){RunInternal(false);}
        static void RunInternal(bool build)
        {
            var lines=new List<string>();int failures=0;
            Action<bool,string> check=(ok,message)=>{lines.Add((ok?"PASS ":"FAIL ")+message);if(!ok)failures++;};
            string output=Path.GetFullPath(Path.Combine(Application.dataPath,"../Logs/AudioImportVerification"));
            try{Verify(check,output);}catch(Exception error){check(false,error.ToString());}
            lines.Add("SUMMARY failures="+failures);Directory.CreateDirectory(output);
            File.WriteAllLines(Path.Combine(output,"report.txt"),lines);Debug.Log(lines.Last());
            if(build&&failures==0)
            {
                EffectCoverageVerification.Run();
                VerifyUnsupportedPreview();
                BuildPlayer.Build();
                if(!File.ReadAllText(Path.GetFullPath(Path.Combine(Application.dataPath,"../Logs/player-build.txt"))).StartsWith("Succeeded"))failures++;
            }
            if(Application.isBatchMode)EditorApplication.Exit(failures==0?0:1);
        }
        public static void Verify(Action<bool,string> check,string output)
        {
            Directory.CreateDirectory(output);
            string wave=Path.Combine(output,"测试 music.wav");WriteWave(wave);
            using(var audio=new AudioPreview(null,true))
            {
                check(audio.Error=="","FMOD native library initializes with 256 x 3 DSP buffers");
                audio.Seek(1250);Thread.Sleep(20);check(audio.Milliseconds==1250,"paused DSP transport remains at seek position");
                Load(audio,wave);
                check(audio.Error==""&&audio.Clip!=null&&audio.Clip.samples==70001&&audio.Clip.channels==2&&audio.Clip.frequency==48000,
                    "FMOD decodes Unicode stereo WAV and exposes correct sample metadata");
                var clip=audio.Clip;
                check(audio.Peaks!=null&&Math.Abs(audio.Peaks[0]-.25f)<.001&&Math.Abs(audio.Peaks[4095]-.9f)<.001,
                    "FMOD chunked waveform retains first and partial-tail stereo samples");
                check(audio.Peaks.Skip(1).Take(4094).All(v=>v==0),"PCM final read does not wrap into middle waveform bins");
                var bake=typeof(GCEditorScene).GetMethod("BakeOffset",BindingFlags.NonPublic|BindingFlags.Static);
                var positive=(byte[])bake.Invoke(null,new object[]{clip,100d});
                var negative=(byte[])bake.Invoke(null,new object[]{clip,-50d});
                check(BitConverter.ToInt32(positive,40)==(70001+4800)*4&&BitConverter.ToInt32(negative,40)==(70001-2400)*4,
                    "offset song-pack WAV export pads and trims FMOD PCM correctly");
                audio.SetHits(new[]{100d,150d,500d,900d});audio.Play(100,1,.5f);
                check(audio.Playing&&audio.Error==""&&audio.ScheduledHits==3,"note hits are queued on DSP clock before their frame time");
                Thread.Sleep(80);audio.Tick();double position=audio.Milliseconds;
                check(position>100&&position<400,"music transport follows the FMOD DSP clock");
                audio.Pause();double stopped=audio.Milliseconds;Thread.Sleep(20);audio.Tick();
                check(!audio.Playing&&audio.Milliseconds==stopped,"pause stops music, pending hits, and transport clock");
                audio.Play(-200,.5f,.5f);check(audio.Playing&&audio.Error=="","negative pre-roll and playback speed schedule without clamped music start");audio.Pause();
                var gameObject=new GameObject("FMOD restore regression");gameObject.SetActive(false);
                try
                {
                    var scene=gameObject.AddComponent<GCEditorScene>();var document=ChartDocument.New();document.AudioPath=wave;
                    const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
                    typeof(GCEditorScene).GetField("music",flags).SetValue(scene,audio);
                    typeof(GCEditorScene).GetField("doc",flags).SetValue(scene,document);
                    typeof(GCEditorScene).GetMethod("SyncRestoredAudio",flags).Invoke(scene,null);
                    check(ReferenceEquals(clip,audio.Clip),"undo unrelated edits reuses FMOD decoded music");
                    document.SilentEditing=true;typeof(GCEditorScene).GetMethod("SyncRestoredAudio",flags).Invoke(scene,null);
                    check(audio.Clip==null&&audio.Peaks==null&&!audio.Loading,"silent restore releases native sound and waveform");
                }
                finally{UnityEngine.Object.DestroyImmediate(gameObject);}
                Load(audio,wave);check(audio.Clip!=null&&audio.Error=="","FMOD reload works after disposal");
                foreach(string extension in new[]{"mp3","ogg"})
                {
                    string compressed=Path.Combine(output,"tone."+extension);
                    if(!File.Exists(compressed))continue;
                    Load(audio,compressed);audio.SpectrumEnabled=true;audio.Play(300,1,.25f);
                    Thread.Sleep(150);audio.Tick();
                    check(audio.Error==""&&audio.Clip.length>1.9&&audio.Spectrum.Any(value=>value>0),
                        "FMOD "+extension+" decoding, playback and reusable FFT spectrum work");
                    audio.Pause();
                }
                audio.MetronomeEnabled=true;audio.HitSound=false;
                audio.SetMetronome(new[]{100d,150d,500d},new[]{true,false,true});audio.Play(100,1,.5f);
                check(audio.Error==""&&audio.ScheduledBeats==3,"metronome schedules beats on DSP clock independently of disabled note hits");
                audio.Pause();double pausedBeatTime=audio.Milliseconds;Thread.Sleep(20);audio.Tick();
                check(!audio.Playing&&audio.Milliseconds==pausedBeatTime,"pause also stops future metronome voices");
                audio.Load(Path.Combine(output,"missing.ogg"));check(audio.Clip==null&&!audio.Loading&&audio.Error!="","missing audio clears old sound and reports an error");
            }
            var setup=new NewChartSetup{Bpm=160,Offset=75,LengthSeconds=90,AppearBeats=6,RailSpeed=3,
                MovingNotes=true,NoteSpeed=8};
            setup.NoteColors[1]=new Color32(10,40,220,180);
            var created=setup.Create();var saved=ChartDocument.Restore(created.Snapshot());
            check(saved.Tempos[0].Bpm==160&&saved.AudioOffset==75&&saved.DefaultNoteAppear==6&&saved.RailSpeeds[0].Speed==3,
                "new chart BPM, offset, default appearance and rail speed survive workspace save");
            check(saved.BrushTemplate.Raw[55]==10&&saved.BrushTemplate.Raw[58]==180&&saved.BrushTemplate.Raw[37]==1&&
                Math.Abs(ChartDocument.F(saved.BrushTemplate.Raw,25)-18)<.001,"default colour and approach speed produce the configured note brush");
            var holder=new GameObject("Default note regression");holder.SetActive(false);
            try
            {
                var scene=holder.AddComponent<GCEditorScene>();
                typeof(GCEditorScene).GetField("doc",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(scene,saved);
                var added=(Note)typeof(GCEditorScene).GetMethod("NewNote",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(scene,new object[]{500d,1});
                check(added.Appear==6&&added.Raw[55]==10,"newly placed notes use saved per-chart appearance and colour defaults");
                var expected=NotePalette.Create();
                bool correct=true;
                foreach(int type in new[]{9,3,4,5,15})
                {
                    var typed=(Note)typeof(GCEditorScene).GetMethod("NewNote",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(scene,new object[]{500d,type});
                    correct&=typed.Raw[55]==expected[type].r&&typed.Raw[56]==expected[type].g&&typed.Raw[57]==expected[type].b;
                }
                check(correct,"default colours are independently applied for double, hold, spiral hold, repeat and double hold notes");
                saved.DefaultNoteAppear=8;saved.BrushTemplate.Appear=2;
                var next=(Note)typeof(GCEditorScene).GetMethod("NewNote",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(scene,new object[]{1000d,1});
                check(next.Appear==8&&added.Appear==6,"sampling a brush or changing the default does not rewrite existing note appearance");
            }
            finally{UnityEngine.Object.DestroyImmediate(holder);}
            var beatDoc=ChartDocument.New();beatDoc.AudioOffset=75;beatDoc.Length=4000;beatDoc.Tempos.Add(new Tempo{Time=2000,Bpm=240});
            var pattern=BeatMetronome.Pattern(beatDoc);
            check(pattern.times.Take(6).SequenceEqual(new[]{-75d,425d,925d,1425d,1925d,2175d})&&
                pattern.accents[0]&&pattern.accents[4]&&!pattern.accents[1],"metronome follows BPM changes, audio offset and first-beat accents");
            var cameraDoc=ChartDocument.New();var keys=ChartTables.Read(cameraDoc.Sections[4],59);
            var cameraKey=(byte[])keys[0].Clone();cameraKey[5]=2;cameraKey[30]=1;
            Vector3 anchorPoint=new Vector3(2,3,4),targetOffset=new Vector3(1,2,3),orbitSettings=new Vector3(20,30,45);
            CameraEditing.Pose(cameraKey,anchorPoint,targetOffset,orbitSettings,10,true);
            CameraEditing.Upsert(keys,cameraKey,1000);
            var authored=new NativeCamera(ChartTables.Write(new List<byte[]>{cameraKey},59),time=>anchorPoint);
            authored.Sample(1,out var eye,out var target,out var up,out var perspective);
            var roundtrip=CameraEditing.Orbit(eye,target);
            check(Vector3.Distance(roundtrip,orbitSettings)<.001f&&Vector3.Distance(target,anchorPoint+targetOffset)<.001f,
                "simple camera distance and angles produce the expected native fixed pose");
            check(cameraKey[5]==2&&cameraKey[30]==1,"simple camera edits preserve projection and existing transition bytes");
            CameraEditing.Upsert(keys,(byte[])cameraKey.Clone(),1000);
            check(keys.Count==2&&keys.Count(key=>ChartDocument.I(key,0)==1000)==1,"camera edits upsert one key per time instead of duplicating frames");
            var following=(byte[])cameraKey.Clone();CameraEditing.Pose(following,anchorPoint,targetOffset,orbitSettings,0,false);
            var followCamera=new NativeCamera(ChartTables.Write(new List<byte[]>{following},59),time=>new Vector3((float)time,0,0));
            followCamera.Sample(2,out eye,out target,out up,out perspective);
            check(Vector3.Distance(target,new Vector3(2,0,0)+targetOffset)<.001f,"simple follow mode remains attached to the moving rail anchor");
            cameraDoc.Sections[4]=ChartTables.Write(keys,59);string cameraFile=Path.Combine(output,"simple-camera.bytes");cameraDoc.Export(cameraFile);
            check(ChartDocument.Load(cameraFile).Sections[4].SequenceEqual(cameraDoc.Sections[4]),"simplified camera keyframes survive native export and reload");
            // mania: preserve simultaneous keys and a hold spanning a BPM change.
            string mania=Path.Combine(output,"mania.osu");
            File.WriteAllText(mania,"osu file format v14\n[General]\nMode:3\nAudioFilename:测试 music.wav\n[Metadata]\nTitleUnicode:测试谱面\nVersion:4K\n[Difficulty]\nCircleSize:4\n[TimingPoints]\n0,500,4,2,1,80,1,0\n1500,400,4,2,1,80,1,0\n[HitObjects]\n64,192,1000,1,0,0:0:0:0:\n448,192,1000,1,0,0:0:0:0:\n192,192,1250,128,0,2250:0:0:0:0:\n");
            var m=OsuImport.Load(mania);
            check(m.Notes.Count==3&&m.Notes[0].Time==m.Notes[1].Time&&m.Notes[0].Lane==0&&m.Notes[1].Lane==3,
                "mania simultaneous notes and 4K lane identity are preserved");
            check(m.Notes[2].Type==3&&Math.Abs(m.NoteEnd(m.Notes[2])-2250)<.001,"mania hold keeps its exact end across BPM changes");
            check(m.AudioPath==wave&&m.Tempos.Count==2&&m.Tempos[1].Bpm==150,"osu metadata, Unicode audio path and BPM changes load");
            string exported=Path.Combine(output,"mania.bytes");m.Export(exported);var reread=ChartDocument.Load(exported);
            check(reread.Notes.Count==3&&Math.Abs(reread.NoteEnd(reread.Notes[2])-2250)<.001,"converted mania chart exports and reloads natively");
            var workspace=ChartDocument.Restore(m.Snapshot());
            check(workspace.Notes[1].Lane==3&&workspace.ImportSummary==m.ImportSummary,"workspace preserves source lane identity and conversion notice");
            string taiko=Path.Combine(output,"taiko.osu");
            File.WriteAllText(taiko,"osu file format v14\n[General]\nMode:1\nAudioFilename:测试 music.wav\n[Difficulty]\nCircleSize:4.5\nSliderMultiplier:1.4\n[TimingPoints]\n0,500,4,2,1,80,1,0\n500,-50,4,2,1,80,0,0\n[HitObjects]\n256,192,1000,1,0\n256,192,1500,1,12\n256,192,2000,2,0,L|356:192,2,140\n256,192,3000,8,0,4000\n");
            var t=OsuImport.Load(taiko);
            check(t.Notes.Select(n=>n.Type).SequenceEqual(new[]{1,9,5,4}),"taiko normal/strong hits, drumroll and spinner map to GC types");
            check(t.Notes[1].Lane==1&&t.Notes[1].Raw[57]>t.Notes[1].Raw[55],"taiko rim and centre hit colours remain distinct");
            check(Math.Abs(t.NoteEnd(t.Notes[2])-2500)<.001,"taiko drumroll duration includes repeats and inherited slider velocity");
            t.Export(Path.Combine(output,"taiko.bytes"));check(t.Validate().All(v=>!v.StartsWith("错误")),"converted taiko chart passes native validation");
            string bad=Path.Combine(output,"unsupported.osu");File.WriteAllText(bad,File.ReadAllText(taiko).Replace("Mode:1","Mode:0"));
            bool rejected=false;try{OsuImport.Load(bad);}catch(InvalidDataException){rejected=true;}
            check(rejected,"unsupported osu mode fails explicitly without replacing an open chart");
            File.WriteAllText(bad,File.ReadAllText(mania).Replace("2250:0", "1000:0"));rejected=false;
            try{OsuImport.Load(bad);}catch(InvalidDataException){rejected=true;}
            check(rejected,"malformed mania hold is rejected");
            File.WriteAllText(bad,File.ReadAllText(mania).Replace(",1000,",",-100,").Replace(",1250,",",100,"));
            var shifted=OsuImport.Load(bad);
            check(shifted.AudioOffset==100&&shifted.Notes.Min(n=>n.Time)==0,"negative osu note times shift with matching audio offset");
        }
        static void VerifyUnsupportedPreview()
        {
            var document=ChartDocument.New();var key=new byte[44];
            ChartDocument.PutI(key,8,1);ChartDocument.PutI(key,12,0);
            for(int i=16;i<20;i++)key[i]=255;
            ChartDocument.PutF(key,32,.25f);ChartDocument.PutF(key,36,4);ChartDocument.PutI(key,40,64);
            document.Sections[5]=ChartTables.Write(new List<byte[]>{key},44);
            byte[] original=(byte[])document.Sections[5].Clone();
            using(var preview=new ChartScene())
            {
                preview.Ensure(document,Path.Combine(Application.streamingAssetsPath,"GrooveCoaster"),1);
                preview.Update(.75,16f/9);
                bool passed=preview.Error==null&&!string.IsNullOrEmpty(preview.Warning)&&original.SequenceEqual(document.Sections[5]);
                File.WriteAllText(Path.GetFullPath(Path.Combine(Application.dataPath,"../Logs/unsupported-preview-regression.txt")),
                    (passed?"PASS ":"FAIL ")+"unsupported particle program leaves the rest of the scene usable and preserves native bytes\n"+
                    "warning="+preview.Warning+" error="+preview.Error);
                if(!passed)throw new InvalidDataException("Unsupported particle preview isolation failed: "+preview.Error);
            }
        }
        static void Load(AudioPreview audio,string path)
        {
            audio.Load(path);var deadline=DateTime.UtcNow.AddSeconds(10);
            while((audio.Loading||audio.Peaks==null)&&audio.Error==""&&DateTime.UtcNow<deadline){audio.Tick();Thread.Sleep(2);}
            if(audio.Clip==null||audio.Peaks==null)throw new IOException("FMOD load/waveform failed: "+audio.Error);
        }
        static void WriteWave(string path)
        {
            const int frames=70001,channels=2,rate=48000;
            using(var stream=File.Create(path))using(var writer=new BinaryWriter(stream))
            {
                writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));writer.Write(36+frames*channels*2);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));writer.Write(16);writer.Write((short)1);
                writer.Write((short)channels);writer.Write(rate);writer.Write(rate*channels*2);writer.Write((short)(channels*2));writer.Write((short)16);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("data"));writer.Write(frames*channels*2);
                for(int i=0;i<frames*channels;i++)writer.Write((short)(i==0?8192:i==frames*channels-1?29491:0));
            }
        }
    }
}
