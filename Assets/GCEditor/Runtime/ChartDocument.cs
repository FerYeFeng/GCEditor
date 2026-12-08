using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace GCEditor
{
    [Serializable] public sealed class Tempo
    {
        public double Time, Bpm = 120;
        public Tempo Clone() => (Tempo)MemberwiseClone();
    }
    [Serializable] public sealed class RailPoint
    {
        public double Time;
        public Vector3 Position;
        public byte[] Raw;
        public bool SpeedSample;
        public bool CurveSample,CurveSegment,CurveRecovered;
        public bool EditorKey;
        public float CurveT;
        public Vector3 CurveBend,CurveOffset;
    }
    [Serializable] public sealed class RailSpeedPoint
    {
        public int Time;
        public double Speed=2;
        public RailSpeedPoint Clone()=>(RailSpeedPoint)MemberwiseClone();
    }
    [Serializable] public sealed class Note
    {
        public string Id = Guid.NewGuid().ToString("N");
        public double Time, Duration, Yaw, Pitch, Appear = 4;
        public bool HasMovementDirection;
        public double MovementYaw,MovementPitch;
        public bool MovementAlongSlideAngle=true,MovementFreePlane;
        public Vector3 MovementPlaneRight=Vector3.right,MovementPlaneUp=Vector3.up;
        public int Type = 1, Lane, Direction, Direction2;
        public bool Hidden, Extension;
        [JsonIgnore] public bool HiddenType=>Hidden||Type==7||Type==8;
        public byte[] Raw;
        public Note Clone()
        {
            var n = (Note)MemberwiseClone();
            n.Id = Guid.NewGuid().ToString("N");
            n.Raw = Raw == null ? null : (byte[])Raw.Clone();
            return n;
        }
    }

    public sealed class ChartDocument
    {
        public const string ProtectedRoot = @"E:\UnityProject\GrooveCoaster";
        public string Title = "未命名谱面", AudioPath = "", SourcePath = "", SavePath = "";
        public string ExportSongId="",ExportDifficulty="normal";
        public int ExportVariant=1;
        public string ModelDirectory = "";
        public string ImportSummary = "";
        public Dictionary<string,byte[]> ImportedAssets=new Dictionary<string,byte[]>();
        public float GuideLength=112;
        public float GuideRadius=28;
        public Color32 MeasureColor=new Color32(255,255,255,245),BeatColor=new Color32(255,65,80,220),
            EighthColor=new Color32(65,145,255,210),SixteenthColor=new Color32(255,158,45,200),
            SubdivisionColor=new Color32(180,100,255,190);
        public bool SilentEditing;
        public double AudioOffset, Length = 120000, OriginalLength = 120000;
        public double BeatGridOffset;
        public List<Note> Notes = new List<Note>();
        public Note BrushTemplate;
        public double DefaultNoteAppear=4;
        public Color32[] DefaultNoteColors=NotePalette.Create();
        public bool BrushUsesCustomColor;
        public SkyEnvironment Sky=new SkyEnvironment();
        public List<Tempo> Tempos = new List<Tempo> { new Tempo() };
        public List<RailPoint> Rail = new List<RailPoint>();
        public List<RailSpeedPoint> RailSpeeds=new List<RailSpeedPoint>();
        public bool RailFollowsBpm=true;
        public bool RailMovementPlane;
        public Vector3 RailMovementPlaneRight=Vector3.right,RailMovementPlaneUp=Vector3.up;
        public byte[] Header, Clip, ExtensionBytes;
        public byte[][] Sections;
        public int ExtensionRecordsStart;
        public static readonly string[] LegacyNames = { "空", "单击", "滑动", "长按", "摇动", "连打", "回旋", "隐藏单击", "隐藏单击二", "双击", "滑动长按", "双向滑动", "转向", "旋转", "结束", "双击长按" };
        public string[] Names => LegacyNames;
        public bool Sustained(Note n) => n.Type == 3 || n.Type == 4 || n.Type == 5 || n.Type == 10 || n.Type == 15;

        public static void GuardOutput(string path)
        {
            string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
            string game = Path.GetFullPath(ProtectedRoot).TrimEnd(Path.DirectorySeparatorChar);
            if (full.Equals(game, StringComparison.OrdinalIgnoreCase) ||
                full.StartsWith(game + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new IOException("游戏工程为只读区域，请保存到 GCEditor/Charts 或其他目录。");
        }
        public static byte[] Read(string path)
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length > 2 && bytes[0] == 31 && bytes[1] == 139)
                using (var stream = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress))
                using (var output = new MemoryStream()) { stream.CopyTo(output); return output.ToArray(); }
            return bytes;
        }
        public static void AtomicWrite(string path, byte[] bytes)
        {
            GuardOutput(path);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            string temp = path + ".tmp";
            File.WriteAllBytes(temp, bytes);
            if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
            else File.Move(temp, path);
        }
        public static byte[] Encode(string path, byte[] bytes)
        {
            if (!path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)) return bytes;
            using (var output = new MemoryStream())
            {
                using (var stream = new GZipStream(output, System.IO.Compression.CompressionLevel.Optimal, true)) stream.Write(bytes, 0, bytes.Length);
                return output.ToArray();
            }
        }
        public static ChartDocument New()
        {
            var d = new ChartDocument();
            d.Rail.Add(new RailPoint{EditorKey=true});
            d.Rail.Add(new RailPoint { Time = 120000, Position = new Vector3(0, 0, 240),EditorKey=true });
            d.RailSpeeds.Add(new RailSpeedPoint());
            d.Header = new byte[44];
            d.Sections = Enumerable.Range(0, 10).Select(_ => new byte[0]).ToArray();
            d.Sections[0] = new byte[14];
            d.Sections[1] = new byte[4];
            d.Sections[2] = new byte[4];
            d.Sections[3] = new byte[8];
            d.Sections[4] = new byte[63];
            PutI(d.Sections[4],0,1);
            PutF(d.Sections[4],10,35);
            PutF(d.Sections[4],18,30);
            d.Sections[4][34]=1;
            d.Sections[8] = new byte[4];
            d.Sections[9] = new byte[12];
            PutF(d.Sections[0],0,120);
            PutF(d.Sections[0],8,120);
            NoteTimingDocument.Read(d).Save(d);
            ChartTables.EnsureDirectory(d);
            return d;
        }
        public static ChartDocument Load(string path)
        {
            var bytes = Read(path);
            var d = new ChartDocument { SourcePath = Path.GetFullPath(path), Title = Path.GetFileNameWithoutExtension(path) };
            ChartExport.Infer(d);
            string assetsPath=path+".gcassets";
            if(File.Exists(assetsPath))d.ImportedAssets=JsonConvert.DeserializeObject<Dictionary<string,byte[]>>(File.ReadAllText(assetsPath))
                ??new Dictionary<string,byte[]>();
            d.Tempos.Clear();
            {
                if (bytes.Length < 44 || (I(bytes, 0) != 44 && I(bytes, 0) != 52)) throw new InvalidDataException("不是受支持的二进制谱面。");
                int size = I(bytes, 0);
                d.Header = bytes.Take(size).ToArray();
                d.Sections = new byte[10][];
                for (int i = 0; i < 10; i++)
                {
                    int a = I(bytes, i * 4), b = i == 9 ? bytes.Length : I(bytes, (i + 1) * 4);
                    if (a < size || b < a || b > bytes.Length) throw new InvalidDataException("谱面数据块偏移无效。");
                    d.Sections[i] = bytes.Skip(a).Take(b - a).ToArray();
                }
                var tempo = d.Sections[0];
                int count = U16(tempo, 12);
                for (int i = 0; i < count; i++) d.Tempos.Add(new Tempo { Time = I(tempo, 14 + i * 8), Bpm = I(tempo, 18 + i * 8) });
                var rail = d.Sections[2];
                count = I(rail, 0);
                if (count < 0 || 4L + count * 16L != rail.Length) throw new InvalidDataException("轨迹数据长度无效。");
                for (int i = 0; i < count; i++)
                {
                    int p = 4 + i * 16;
                    d.Rail.Add(new RailPoint { Time = I(rail, p), Position = new Vector3(F(rail, p + 4), F(rail, p + 8), F(rail, p + 12)),Raw=rail.Skip(p).Take(16).ToArray() });
                }
                d.ReadNotes(d.Sections[3], 8, I(d.Sections[3], 4), false);
                string stem = Stem(path), suffix = path.Substring(stem.Length);
                if (File.Exists(stem + "_clip" + suffix)) d.Clip = Read(stem + "_clip" + suffix);
                if (File.Exists(stem + "_ext" + suffix))
                {
                    d.ExtensionBytes = Read(stem + "_ext" + suffix);
                    var ext = d.ExtensionBytes;
                    if (ext.Length < 6 || ext[0] != 2 || ext[5] != 1) throw new InvalidDataException("不支持的扩展谱面。");
                    int p = 6;
                    for (int i = 0; i < 4; i++) { int n = U16(ext, p); p += 2 + n * 12; }
                    d.ExtensionRecordsStart = p + 8;
                    d.ReadNotes(ext, p + 8, I(ext, p + 4), true);
                }
                double nativeEnd=F(d.Sections[0],8)*1000;
                d.Length = Math.Max(double.IsNaN(nativeEnd)||double.IsInfinity(nativeEnd)?0:nativeEnd,
                    Math.Max(d.Notes.Select(n => n.Time + 1000).DefaultIfEmpty(0).Max(),d.Rail.Select(p => p.Time).DefaultIfEmpty(0).Max()));
                d.Length=Math.Max(1000,d.Length);
            }
            if (d.Tempos.Count == 0) d.Tempos.Add(new Tempo());
            d.Tempos.Sort((a,b) => a.Time.CompareTo(b.Time));
            d.Length=Math.Max(d.Length,d.Notes.Select(n=>d.NoteEnd(n)).DefaultIfEmpty(0).Max());
            d.OriginalLength=d.Length;
            ChartEditing.RecoverRailCurves(d.Rail);
            return d;
        }
        void ReadNotes(byte[] data, int start, int count, bool extension)
        {
            if (count < 0 || start + count * 99L > data.Length) throw new InvalidDataException("音符记录长度无效。");
            for (int i = 0; i < count; i++)
            {
                int p = start + i * 99;
                Notes.Add(new Note { Time = I(data, p), Type = data[p + 4], Hidden = data[p + 5] != 0,
                    Yaw = F(data, p + 29), Pitch = F(data, p + 33), Appear = F(data, p + 39),
                    Duration = F(data, p + 51), Raw = data.Skip(p).Take(99).ToArray(), Extension = extension });
            }
        }
        public static string Stem(string path) => path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(path)))
            : Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path));
        public double Beat(double time)
            =>UnshiftedBeat(time)-(BeatGridOffset==0?0:UnshiftedBeat(BeatGridOffset));
        double UnshiftedBeat(double time)
        {
            double beat = 0, previous = 0, bpm = Tempos[0].Bpm;
            foreach (var t in Tempos.OrderBy(x => x.Time))
            {
                if (t.Time > time) break;
                beat += (t.Time - previous) * bpm / 60000;
                previous = t.Time; bpm = t.Bpm;
            }
            return beat + (time - previous) * bpm / 60000;
        }
        public double Time(double beat)
        {
            if(BeatGridOffset!=0)beat+=UnshiftedBeat(BeatGridOffset);
            double b = 0, previous = 0, bpm = Tempos[0].Bpm;
            foreach (var t in Tempos.OrderBy(x => x.Time))
            {
                double next = b + (t.Time - previous) * bpm / 60000;
                if (next > beat) break;
                b = next; previous = t.Time; bpm = t.Bpm;
            }
            return previous + (beat - b) * 60000 / bpm;
        }
        public double NoteEnd(Note n)
        {
            if (!Sustained(n)) return n.Time;
            var tempo = Tempos.Where(t => t.Time <= n.Time).LastOrDefault() ?? Tempos[0];
            return n.Time + n.Duration * 60000 / tempo.Bpm;
        }
        public List<string> Validate()
        {
            var errors = new List<string>();
            if (Tempos.Count == 0 || Tempos.Count > 32767) errors.Add("错误：BPM 表数量无效。");
            foreach (var t in Tempos)
                if (!Finite(t.Time) || t.Time < 0 || !Finite(t.Bpm) || t.Bpm <= 0 || t.Bpm != Math.Round(t.Bpm))
                    errors.Add("错误：BPM 必须有效且为正数；二进制格式只支持整数 BPM。");
            foreach(var group in Tempos.GroupBy(t=>t.Time).Where(g=>g.Count()>1))
                errors.Add(group.Select(t=>t.Bpm).Distinct().Count()>1?
                    "错误：同一时间存在不同的 BPM。":"提示：同一时间存在重复的相同 BPM，原始记录将保留。");
            if (Tempos.Count > 0 && Tempos.Min(t => t.Time) != 0) errors.Add("错误：第一个 BPM 必须位于 0 ms。");
            if (!Finite(Length) || Length <= 0) errors.Add("错误：谱面时长必须大于 0。");
            if(!Finite(BeatGridOffset))errors.Add("错误：小节起点必须为有效时间。");
            if(RailSpeeds.Count>0&&(RailSpeeds[0].Time!=0||RailSpeeds.Any(k=>k.Time<0||!Finite(k.Speed)||k.Speed<=0)||
                RailSpeeds.Select(k=>k.Time).Distinct().Count()!=RailSpeeds.Count||
                !RailSpeeds.Select(k=>k.Time).SequenceEqual(RailSpeeds.Select(k=>k.Time).OrderBy(t=>t))))
                errors.Add("错误：速度轨道需要零时刻初始速度、正数速度和递增且不重复的时间。");
            foreach (var n in Notes)
            {
                if (!Finite(n.Time) || n.Time < 0 || n.Time > int.MaxValue || n.Type < 0 || n.Type >= Names.Length ||
                    !Finite(n.Duration) || n.Duration < 0 || !Finite(n.Appear) || !Finite(n.Yaw) || !Finite(n.Pitch) ||
                    n.HasMovementDirection&&(!Finite(n.MovementYaw)||!Finite(n.MovementPitch)))
                    errors.Add("错误：音符参数无效 " + n.Id);
                if(n.MovementFreePlane&&(!Finite(n.MovementPlaneRight.x)||!Finite(n.MovementPlaneRight.y)||
                    !Finite(n.MovementPlaneRight.z)||!Finite(n.MovementPlaneUp.x)||!Finite(n.MovementPlaneUp.y)||
                    !Finite(n.MovementPlaneUp.z)||Vector3.Cross(n.MovementPlaneRight,n.MovementPlaneUp).sqrMagnitude<.000001f))
                    errors.Add("错误：音符移动平面无效 "+n.Id);
                if (Sustained(n) && n.Duration <= 0) errors.Add("错误：长音符长度必须大于 0，位置 " + n.Time.ToString("F0"));
                if(n.Hidden&&!ChartEditing.CanHideNote(n)&&!ChartEditing.PreservesNativeHidden(n))
                    errors.Add("错误：该控制记录不能新设为隐藏音符，位置 "+n.Time.ToString("0")+" ms。");
                if (n.Time > Length || NoteEnd(n) > Length) errors.Add("错误：音符超出谱面时长，位置 " + n.Time.ToString("F0"));
            }
            foreach (var p in Rail)
                if (!Finite(p.Time) || !Finite(p.Position.x) || !Finite(p.Position.y) || !Finite(p.Position.z))
                {
                    bool original=p.Raw!=null&&p.Position.x.Equals(F(p.Raw,4))&&p.Position.y.Equals(F(p.Raw,8))&&p.Position.z.Equals(F(p.Raw,12));
                    errors.Add((original?"提示：原谱面含无效轨迹坐标，原始数据将保留。":"错误：轨迹点参数无效，时间 "+p.Time+"，位置 "+p.Position));
                }
            foreach(var group in ChartEditing.ConflictingNoteGroups(Notes))
                errors.Add("提示：重复音符冲突，位置 "+Math.Round(group[0].Time)+" ms，共 "+group.Length+" 个；合法双滑不计入冲突。");
            foreach(var group in ChartEditing.SlideCounts(Notes).Where(p=>p.Value>2))
                errors.Add("提示：同一时刻最多两个滑动箭头，位置 "+group.Key+" ms，共 "+group.Value+" 个。");
            return errors;
        }
        static bool Finite(double n) => !double.IsNaN(n) && !double.IsInfinity(n);
        public byte[] SerializeChart()
        {
            var errors = Validate().Where(x => x.StartsWith("错误")).ToArray();
            if (errors.Length > 0) throw new InvalidDataException(string.Join("\n", errors.Take(10)));
            var sections = Sections.Select(x => (byte[])x.Clone()).ToArray();
            if(Length!=OriginalLength)
            {PutF(sections[0],0,(float)(Length/1000));PutF(sections[0],8,(float)(Length/1000));}
            int oldCount = U16(sections[0], 12);
            var tempoTail = sections[0].Skip(14 + oldCount * 8).ToArray();
            using (var s = new MemoryStream())
            {
                s.Write(sections[0],0,12); Write16(s,Tempos.Count);
                foreach (var t in Tempos.OrderBy(x => x.Time)) { WriteI(s,(int)Math.Round(t.Time)); WriteI(s,(int)t.Bpm); }
                s.Write(tempoTail,0,tempoTail.Length); sections[0] = s.ToArray();
            }
            using (var s = new MemoryStream())
            {
                WriteI(s,Rail.Count);
                foreach (var p in Rail)
                {
                    var record=p.Raw==null?new byte[16]:(byte[])p.Raw.Clone();
                    PutI(record,0,(int)Math.Round(p.Time));
                    float[] coordinates={p.Position.x,p.Position.y,p.Position.z};
                    for(int axis=0;axis<3;axis++)
                        if(p.Raw==null||!coordinates[axis].Equals(F(p.Raw,4+axis*4)))PutF(record,4+axis*4,coordinates[axis]);
                    s.Write(record,0,16);
                }
                sections[2] = s.ToArray();
            }
            using (var s = new MemoryStream())
            {
                s.Write(sections[3],0,4); var notes = Notes.Where(n => !n.Extension).OrderBy(n => n.Time).ToArray();
                WriteI(s,notes.Length); foreach (var n in notes) { var b = Record(n); s.Write(b,0,b.Length); }
                sections[3] = s.ToArray();
            }
            var header = (byte[])Header.Clone(); int cursor = header.Length;
            for (int i = 0; i < 10; i++) { PutI(header,i*4,cursor); cursor += sections[i].Length; }
            if(header.Length>=52 && I(Header,44)!=0)
            {
                int directory=I(Header,44);
                for(int i=9;i>=0;i--)
                    if(directory>=I(Header,i*4))
                    { PutI(header,44,directory+I(header,i*4)-I(Header,i*4));break; }
            }
            using (var s = new MemoryStream()) { s.Write(header,0,header.Length); foreach (var b in sections) s.Write(b,0,b.Length); return s.ToArray(); }
        }
        public byte[] SerializeExtension()
        {
            if (ExtensionBytes == null) return null;
            using (var s = new MemoryStream())
            {
                s.Write(ExtensionBytes,0,ExtensionRecordsStart - 4);
                var notes = Notes.Where(n => n.Extension).OrderBy(n => n.Time).ToArray();
                WriteI(s,notes.Length); foreach (var n in notes) { var b = Record(n); s.Write(b,0,b.Length); }
                int firstEnd=(int)s.Length;
                int originalEnd=5+I(ExtensionBytes,1);
                s.Write(ExtensionBytes,originalEnd,ExtensionBytes.Length-originalEnd);
                byte[] result = s.ToArray(); PutI(result,1,firstEnd - 5); return result;
            }
        }
        public byte[] Record(Note n)
        {
            var raw=n.Raw;
            var b=new byte[99];
            if(raw==null||raw.Length<99)
            {
                for (int i = 6; i <= 22; i += 2) { b[i] = 255; b[i+1] = 255; }
                PutI(b,55,unchecked((int)0xffffffff));
                PutI(b,59,unchecked((int)0xffffffff));
            }
            if(raw!=null)Array.Copy(raw,b,Math.Min(raw.Length,b.Length));
            if(!NotePlacement.SupportsMovement(n.Type)&&(raw==null||raw.Length<38||raw[4]!=n.Type))
                b[37]=0;
            if(raw!=null&&raw.Length<59)PutI(b,55,unchecked((int)0xffffffff));
            if(raw!=null&&raw.Length<63)PutI(b,59,unchecked((int)0xffffffff));
            if(raw==null||raw.Length<24||n.Type!=raw[4])
            {
                short[][] resources={
                    new short[]{1,14,4,-1,-1,-1,-1,0,-1},
                    new short[]{1,14,4,-1,-1,-1,-1,0,-1},
                    new short[]{10,14,4,22,-1,19,17,0,-1},
                    new short[]{9,21,4,25,-1,18,16,2,-1},
                    new short[]{11,20,4,24,-1,20,18,0,-1},
                    new short[]{12,21,10,22,-1,21,19,1,-1},
                    new short[]{1,14,4,-1,-1,-1,-1,0,-1},
                    new short[]{1,14,4,-1,-1,-1,-1,0,-1},
                    new short[]{1,14,4,-1,-1,-1,-1,0,-1},
                    new short[]{32,15,4,-1,-1,-1,-1,0,-1},
                    new short[]{35,21,4,26,-1,18,16,2,-1},
                    new short[]{36,14,4,22,-1,19,17,0,-1},
                    new short[]{1,14,4,-1,-1,-1,-1,0,-1},
                    new short[]{1,14,4,-1,-1,-1,-1,0,-1},
                    new short[]{1,14,4,-1,-1,-1,-1,0,-1},
                    new short[]{37,21,10,24,-1,18,16,2,-1}};
                var resource=resources[Mathf.Clamp(n.Type,0,15)];
                for(int i=0;i<resource.Length;i++){b[6+i*2]=(byte)(resource[i]>>8);b[7+i*2]=(byte)resource[i];}
            }
            PutI(b,0,(int)Math.Round(n.Time)); b[4] = (byte)n.Type;
            if(raw==null||raw.Length<6||n.Hidden!=(raw[5]!=0))b[5] = n.Hidden ? (byte)1 : (byte)0;
            bool movement=(n.HasMovementDirection||n.MovementFreePlane)&&!NotePlacement.Directional(n.Type);
            var direction=movement?ChartEditing.NoteMovementVector(n):Vector3.zero;
            PutF(b,29,(float)(movement?(Math.Atan2(direction.x,-direction.z)*180/Math.PI+360)%360:n.Yaw));
            PutF(b,33,(float)(movement?Math.Atan2(direction.y,Math.Sqrt(direction.x*direction.x+direction.z*direction.z))*180/Math.PI:n.Pitch));
            PutF(b,39,(float)n.Appear); PutF(b,51,(float)n.Duration);
            return b;
        }
        public void Export(string path)
        {
            GuardOutput(path);
            if(Sky!=null&&Sky.Frames.Any(f=>f.Enabled||f.Spectrum||!string.IsNullOrEmpty(f.Panorama)))
                throw new InvalidDataException("工程包含旧版编辑器的全景/频谱预览扩展，一代谱面不支持。请先在 MCP 的 gc_clear_preview_extensions 清除，再导出；原版天空颜色不受影响。");
            var excess=ChartEditing.SlideCounts(Notes).FirstOrDefault(p=>p.Value>2);
            if(excess.Value>2)
                throw new InvalidDataException("同一时刻最多两个滑动箭头，位置 "+excess.Key+" ms，共 "+excess.Value+" 个。");
            foreach(var note in Notes)
                if(note.Hidden&&!ChartEditing.CanHideNote(note)&&!ChartEditing.PreservesNativeHidden(note))
                    throw new InvalidDataException("该控制记录不能新设为隐藏音符，位置 "+note.Time.ToString("0")+" ms。");
            foreach(var note in Notes)
                if(ChartEditing.HasUnexportableNoteMovement(note))
                    throw new InvalidDataException("一代谱面无法分别保存滑动箭头与音符移动方向（"+note.Time.ToString("0")+" ms）。请先保存编辑工程；导出前需将两种方向统一，或将移动距离设为 0。");
            string stem = Stem(path), suffix = path.Substring(stem.Length);
            byte[] main = SerializeChart(), ext = SerializeExtension();
            // Reject stale sidecars before writing any companion resources.
            if(ext==null&&File.Exists(stem+"_ext"+suffix))
                throw new IOException("目标已有其他扩展谱面，请改用新的文件名。");
            if(Clip==null&&File.Exists(stem+"_clip"+suffix))
                throw new IOException("目标已有其他裁剪数据，请改用新的文件名。");
            if(ImportedAssets.Count>0)
            {
                foreach(var asset in ImportedAssets)
                {
                    if(asset.Key!=Path.GetFileName(asset.Key))throw new InvalidDataException("导入资源文件名无效");
                    GuardOutput(Path.Combine(path+".assets",asset.Key));
                }
                foreach(var asset in ImportedAssets)AtomicWrite(Path.Combine(path+".assets",asset.Key),asset.Value);
                AtomicWrite(path+".gcassets",Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(ImportedAssets)));
            }
            else if(File.Exists(path+".gcassets"))
                AtomicWrite(path+".gcassets",Encoding.UTF8.GetBytes("{}"));
            // Build and validate all data before touching the destination.
            if (Clip != null) AtomicWrite(stem + "_clip" + suffix,Encode(path,Clip));
            if (ext != null) AtomicWrite(stem + "_ext" + suffix,Encode(path,ext));
            AtomicWrite(path,Encode(path,main));
        }
        public string Snapshot()
        {
            return JsonConvert.SerializeObject(this, new VectorConverter());
        }
        internal ChartDocument CopyForEventEdit()
        {
            var copy=(ChartDocument)MemberwiseClone();
            copy.Header=(byte[])Header.Clone();copy.Sections=(byte[][])Sections.Clone();
            copy.Tempos=Tempos.Select(t=>t.Clone()).ToList();
            copy.Rail=Rail.Select(p=>new RailPoint{Time=p.Time,Position=p.Position,Raw=p.Raw,SpeedSample=p.SpeedSample,
                CurveSample=p.CurveSample,CurveSegment=p.CurveSegment,CurveRecovered=p.CurveRecovered,CurveT=p.CurveT,CurveBend=p.CurveBend,
                EditorKey=p.EditorKey,CurveOffset=p.CurveOffset}).ToList();
            copy.RailSpeeds=RailSpeeds.Select(p=>p.Clone()).ToList();
            copy.Sky=new SkyEnvironment{Frames=Sky==null?new List<SkyFrame>():Sky.Frames.Select(f=>f.Copy()).ToList()};
            return copy;
        }
        public static ChartDocument Restore(string json)
        {
            var saved=JObject.Parse(json);
            var document=saved.ToObject<ChartDocument>(JsonSerializer.Create(
                new JsonSerializerSettings { ObjectCreationHandling=ObjectCreationHandling.Replace, Converters={new VectorConverter()} }));
            if(document==null||document.Header==null||document.Sections==null||document.Sections.Length!=10||
                document.Sections.Any(section=>section==null)||document.Notes==null||document.Notes.Any(note=>note==null)||
                document.Rail==null||document.Rail.Any(point=>point==null)||document.Tempos==null||
                document.Tempos.Count==0||document.Tempos.Any(tempo=>tempo==null)||document.RailSpeeds==null||
                document.RailSpeeds.Any(point=>point==null)||document.ImportedAssets==null||document.Sky==null||
                document.Sky.Frames==null||document.Sky.Frames.Any(frame=>frame==null))
                throw new InvalidDataException("编辑工程缺少有效的谱面数据，请使用备份或自动恢复副本。");
            if(saved["EighthColor"]==null)
            {
                if(document.MeasureColor.Equals(new Color32(255,191,64,245)))
                    document.MeasureColor=new Color32(255,255,255,245);
                if(document.BeatColor.Equals(new Color32(76,211,230,210)))
                    document.BeatColor=new Color32(255,65,80,220);
                if(document.SubdivisionColor.Equals(new Color32(165,149,224,150)))
                    document.SubdivisionColor=new Color32(180,100,255,190);
            }
            if(document.DefaultNoteColors==null||document.DefaultNoteColors.Length!=16)document.DefaultNoteColors=NotePalette.Create();
            if(saved["DefaultNoteColors"]==null&&document.BrushTemplate!=null)document.BrushUsesCustomColor=true;
            if(saved["ExportDifficulty"]==null)ChartExport.Infer(document);
            ChartEditing.RecoverRailCurves(document.Rail);
            return document;
        }
        public static double V(JObject o, string name, double fallback = 0) => o?[name]?.Type == JTokenType.Null ? fallback : (double?)o?[name] ?? fallback;
        public static int I(byte[] b,int p)
        {
            if (p < 0 || p + 4 > b.Length) throw new InvalidDataException("数据被截断。");
            return (b[p]<<24)|(b[p+1]<<16)|(b[p+2]<<8)|b[p+3];
        }
        public static int U16(byte[] b,int p)
        {
            if (p < 0 || p + 2 > b.Length) throw new InvalidDataException("数据被截断。");
            return b[p]*256+b[p+1];
        }
        public static float F(byte[] b,int p) => BitConverter.Int32BitsToSingle(I(b,p));
        public static void PutI(byte[] b,int p,int v) { b[p]=(byte)(v>>24); b[p+1]=(byte)(v>>16); b[p+2]=(byte)(v>>8); b[p+3]=(byte)v; }
        public static void PutF(byte[] b,int p,float v) => PutI(b,p,BitConverter.SingleToInt32Bits(v));
        static void WriteI(Stream s,int v) { var b=new byte[4]; PutI(b,0,v); s.Write(b,0,4); }
        static void WriteF(Stream s,float v) => WriteI(s,BitConverter.SingleToInt32Bits(v));
        static void Write16(Stream s,int v) { s.WriteByte((byte)(v>>8)); s.WriteByte((byte)v); }
    }
    sealed class VectorConverter : JsonConverter
    {
        public override bool CanConvert(Type t) => t == typeof(Vector3);
        public override void WriteJson(JsonWriter w, object value, JsonSerializer s)
        {
            var v = (Vector3)value;
            w.WriteStartArray(); w.WriteValue(v.x); w.WriteValue(v.y); w.WriteValue(v.z); w.WriteEndArray();
        }
        public override object ReadJson(JsonReader r, Type t, object v, JsonSerializer s)
        {
            var a = JArray.Load(r); return new Vector3((float)a[0],(float)a[1],(float)a[2]);
        }
    }
}
