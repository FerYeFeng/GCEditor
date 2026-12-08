using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace GCEditor.Native
{
    public sealed partial class Chart
    {
        public struct Event
        {
            public int Milliseconds;
            public byte Type;
            public byte OriginalType;
            public bool Hidden;
            public bool HiddenType=>Hidden||Type==7||Type==8||OriginalType==7||OriginalType==8;
            internal bool WindowsTiming;
            public short BodyTexture, EffectTexture, EffectProgram, AlternateEffectProgram;
            public short Resource14, Resource16, Resource18, Resource20, Resource22;
            public float DirectionYaw, DirectionPitch;
            public byte DirectionFlagsA, DirectionFlagsB;
            public float MotionDistance, AppearBeats, MotionStartBeats, MotionEndBeats, MotionAmplitude;
            public float BeatMilliseconds;
            public float RingStartMilliseconds, RingEndMilliseconds;
            public float EarlyWindowMilliseconds, LateWindowMilliseconds;
            public int ParameterA, ParameterB, ParameterC, ParameterD, ParameterE;
            public int RecordOffset;
            public int NativeType, NativeIndex;
            public sbyte RequiredSide;
            public bool FutureNote, HasSecondDirection;
            public byte DualSlidePart;
            public float ScreenDirection, SecondScreenDirection;
            public float AuthoredAppearMilliseconds;
            public float DurationBeats;
            public double DurationSeconds;
            public bool Sustained => Type == 3 || Type == 4 || Type == 5 || Type == 10 || Type == 15;
            public double EndSeconds => Seconds + DurationSeconds;
            public double Seconds => Milliseconds / 1000.0;
        }

        public struct TrackPoint
        {
            public int Milliseconds;
            public float X, Y, Z;
        }

        TrackPoint[] track;
        internal int TrackInterpolationEnd { get; private set; }

        public TrackPoint[] Track
        {
            get => track;
            private set
            {
                track = value;
                TrackInterpolationEnd = track.Length - 1;
                int terminal = TrackInterpolationEnd;
                if (terminal < 2 || track[terminal].Milliseconds >= track[terminal - 1].Milliseconds)
                    return;
                // A terminal position can be timestamped before the last timed samples.
                for (int i = 1; i < terminal; i++)
                    if (track[i].Milliseconds < track[i - 1].Milliseconds) return;
                if (track[terminal].Milliseconds <= track[0].Milliseconds) return;
                while (TrackInterpolationEnd > 0 &&
                    track[TrackInterpolationEnd - 1].Milliseconds >= track[terminal].Milliseconds)
                    TrackInterpolationEnd--;
            }
        }
        public string[] StageModels { get; private set; }
        public int StageEventsOffset { get; private set; }
        public const int RecordSize = 99;
        public Event[] Events { get; private set; }
        public byte[] Data { get; private set; }
        public byte[] ClipData { get; private set; }
        public byte[] ExtensionData { get; private set; }
        public int HeaderSize => Data != null && Data.Length >= 4 ? BigEndian(Data, 0) : 0;
        public int Version => HeaderSize >= 52 ? BigEndian(Data, 48) : 0;
        internal bool UsesWindowsTiming { get; private set; }

        public static Chart Load(string path)
            => LoadLegacy(path);

        internal static Chart Preview(byte[] data, byte[] clip, byte[] extension)
        {
            var chart = Parse(data);
            chart.ClipData = clip;
            chart.ExtensionData = extension;
            if (extension != null) chart.ReadExtensionNotes();
            return chart;
        }

        internal static Chart LoadLegacy(string path)
        {
            string stem = path.EndsWith(".dat.gz", StringComparison.OrdinalIgnoreCase)
                ? path.Substring(0, path.Length - 7)
                : Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileNameWithoutExtension(path));
            string suffix = path.Substring(stem.Length);
            var chart = Parse(Read(path));
            string clip = stem + "_clip" + suffix;
            string extension = stem + "_ext" + suffix;
            if (File.Exists(clip)) chart.ClipData = Read(clip);
            if (File.Exists(extension))
            {
                chart.ExtensionData = Read(extension);
                chart.ReadExtensionNotes();
            }
            chart.UsesWindowsTiming = string.Equals(Path.GetFileName(Path.GetDirectoryName(path)),
                "WindowsCharts", StringComparison.OrdinalIgnoreCase);
            if (chart.UsesWindowsTiming)
                for (int i = 0; i < chart.Events.Length; i++) chart.Events[i].WindowsTiming = true;
            return chart;
        }

        static byte[] Read(string path)
        {
            using (var file = File.OpenRead(path))
            {
                bool compressed = file.ReadByte() == 0x1f && file.ReadByte() == 0x8b;
                file.Position = 0;
                using (var decoded = new MemoryStream())
                {
                    if (compressed)
                        using (var gzip = new GZipStream(file, CompressionMode.Decompress))
                            gzip.CopyTo(decoded);
                    else file.CopyTo(decoded);
                    return decoded.ToArray();
                }
            }
        }

        static int BigEndian(byte[] data, int offset)
        {
            return (data[offset] << 24) | (data[offset + 1] << 16)
                 | (data[offset + 2] << 8) | data[offset + 3];
        }

        static float Float(byte[] data, int offset) =>
            BitConverter.Int32BitsToSingle(BigEndian(data, offset));

        static short BigEndianShort(byte[] data, int offset) =>
            unchecked((short)((data[offset] << 8) | data[offset + 1]));

        internal static Event ReadEvent(byte[] data, int offset, float beat, int recordOffset)
        {
            var entry = new Event
            {
                Milliseconds = BigEndian(data, offset),
                Type = data[offset + 5] != 0 ? (byte)1 : data[offset + 4],
                OriginalType = data[offset + 4], Hidden = data[offset + 5] != 0,
                BodyTexture = BigEndianShort(data, offset + 6),
                EffectTexture = BigEndianShort(data, offset + 8),
                EffectProgram = BigEndianShort(data, offset + 10),
                AlternateEffectProgram = BigEndianShort(data, offset + 12),
                Resource14 = BigEndianShort(data, offset + 14),
                Resource16 = BigEndianShort(data, offset + 16),
                Resource18 = BigEndianShort(data, offset + 18),
                Resource20 = BigEndianShort(data, offset + 20),
                Resource22 = BigEndianShort(data, offset + 22),
                DirectionYaw = Float(data, offset + 29), DirectionPitch = Float(data, offset + 33),
                MotionDistance = Float(data, offset + 25), AppearBeats = Float(data, offset + 39),
                MotionStartBeats = Float(data, offset + 43), MotionEndBeats = Float(data, offset + 47),
                MotionAmplitude = Float(data, offset + 67), BeatMilliseconds = beat,
                DirectionFlagsA = data[offset + 37], DirectionFlagsB = data[offset + 38],
                ParameterA = BigEndian(data, offset + 55), ParameterB = BigEndian(data, offset + 59),
                ParameterC = BigEndian(data, offset + 63), ParameterD = BigEndian(data, offset + 71),
                ParameterE = BigEndian(data, offset + 95), RecordOffset = recordOffset,
                DurationBeats = Float(data, offset + 51)
            };
            if (entry.Sustained && beat > 0 && entry.DurationBeats > 0 && !float.IsInfinity(entry.DurationBeats))
                entry.DurationSeconds = entry.DurationBeats * beat / 1000.0;
            return entry;
        }

        static Event ApplyNoteTiming(Event entry, TimingKey[][] tables, float interval)
        {
            float lead = tables == null ? entry.BeatMilliseconds * .5f : NoteTiming(tables[1], entry, interval);
            float after = tables == null ? entry.BeatMilliseconds * .5f : NoteTiming(tables[2], entry, interval);
            float slideGrace = entry.Type == 2 ? entry.BeatMilliseconds * .2f : 0;
            entry.EarlyWindowMilliseconds = lead + slideGrace;
            entry.LateWindowMilliseconds = after + slideGrace;
            ApplyApproachTiming(ref entry, lead, after);
            return entry;
        }

        static void ApplyApproachTiming(ref Event entry, float lead, float after)
        {
            float slideGrace = entry.Type == 2 ? entry.BeatMilliseconds * .2f : 0;
            entry.RingStartMilliseconds = entry.Milliseconds - lead - slideGrace;
            entry.RingEndMilliseconds = entry.Sustained ? (float)(entry.EndSeconds * 1000) :
                entry.Milliseconds + after + slideGrace;
        }

        void ReadExtensionNotes()
        {
            byte[] data = ExtensionData;
            if (data.Length < 6 || data[0] != 2)
                throw new InvalidDataException("Unsupported chart extension note block.");
            int size = BigEndian(data, 1);
            if (size < 1 || size > data.Length - 5 || data[5] != 1)
                throw new InvalidDataException("Invalid chart extension note block.");
            int end = 5 + size, cursor = 6;
            var timings = ReadNoteTimings(data, ref cursor, end);
            if (cursor > end - 8) throw new InvalidDataException("Missing extension note table.");
            int count = BigEndian(data, cursor + 4);
            cursor += 8;
            if (count < 0 || cursor + (long)count * RecordSize != end)
                throw new InvalidDataException("Invalid extension note table.");
            if (count == 0) return;
            int header = HeaderSize, tempoCount = BigEndianShort(Data, header + 12), tempo = 0;
            var extra = new Event[count];
            for (int i = 0; i < count; i++)
            {
                int offset = cursor + i * RecordSize, time = BigEndian(data, offset);
                while (tempo + 1 < tempoCount && BigEndian(Data, header + 14 + (tempo + 1) * 8) <= time) tempo++;
                int bpm = tempoCount > 0 ? BigEndian(Data, header + 18 + tempo * 8) : 0;
                // Main offsets are positive; extension offsets retain a separate, stable identity.
                extra[i] = ReadEvent(data, offset, bpm > 0 ? 60000f / bpm : 500, -offset - 1);
            }
            var merged = new List<Event>(Events.Length + count);
            merged.AddRange(Events);
            for (int i = 0; i < count; i++)
                merged.Add(ApplyNoteTiming(extra[i], timings, i + 1 < count
                    ? extra[i + 1].Milliseconds - extra[i].Milliseconds : extra[i].BeatMilliseconds * 2));
            merged.Sort((a, b) =>
            {
                int time = a.Milliseconds.CompareTo(b.Milliseconds);
                if (time != 0) return time;
                int source = (a.RecordOffset < 0).CompareTo(b.RecordOffset < 0);
                return source != 0 ? source : Math.Abs(a.RecordOffset).CompareTo(Math.Abs(b.RecordOffset));
            });
            Events = merged.ToArray();
        }

        readonly struct TimingKey
        {
            public readonly int Time, Mode;
            public readonly float Value;
            public TimingKey(int time, int mode, float value)
            { Time = time; Mode = mode; Value = value; }
        }

        static TimingKey[][] ReadNoteTimings(byte[] data, int cursor, int end)
            => ReadNoteTimings(data, ref cursor, end);

        static TimingKey[][] ReadNoteTimings(byte[] data, ref int cursor, int end)
        {
            var tables = new TimingKey[4][];
            for (int table = 0; table < tables.Length; table++)
            {
                // Minimal generated practice charts have no timing/style tail.
                if (cursor == end && table == 0) return null;
                if (cursor > end - 2) throw new InvalidDataException("Truncated note timing table.");
                int count = BigEndianShort(data, cursor);
                cursor += 2;
                if (count < 0 || cursor + count * 12L > end)
                    throw new InvalidDataException("Invalid note timing table.");
                tables[table] = new TimingKey[count];
                for (int i = 0; i < count; i++, cursor += 12)
                    tables[table][i] = new TimingKey(BigEndian(data, cursor),
                        BigEndian(data, cursor + 4), Float(data, cursor + 8));
            }
            return tables;
        }

        static float NoteTiming(TimingKey[] keys, Event note, float nextInterval)
        {
            if (keys.Length == 0) return 0;
            int index = 0;
            while (index + 1 < keys.Length && keys[index + 1].Time <= note.Milliseconds) index++;
            var key = keys[index];
            return key.Mode == 1 ? key.Value : key.Mode == 2 ? nextInterval :
                key.Value * note.BeatMilliseconds;
        }

        static TrackPoint[] ParseTrack(byte[] data, int start, int end)
        {
            if (end - start < 4) throw new InvalidDataException("Missing track table.");
            int count = BigEndian(data, start);
            if (count < 0 || (long)count * 16 != end - start - 4)
                throw new InvalidDataException("Invalid track table length.");
            var points = new TrackPoint[count];
            for (int i = 0; i < count; i++)
            {
                int offset = start + 4 + i * 16;
                points[i] = new TrackPoint
                {
                    Milliseconds = BigEndian(data, offset),
                    X = Float(data, offset + 4),
                    Y = Float(data, offset + 8),
                    Z = Float(data, offset + 12)
                };
            }
            return points;
        }

        public static Chart Parse(byte[] data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (data.Length < 44 || (BigEndian(data, 0) != 44 && BigEndian(data, 0) != 52))
                throw new InvalidDataException("Expected a Groove Coaster main chart.");
            int previous = BigEndian(data, 0);
            if (previous > data.Length) throw new InvalidDataException("Truncated chart header.");
            for (int i = 0; i < 10; i++)
            {
                int offset = BigEndian(data, i * 4);
                if (offset < previous || offset > data.Length)
                    throw new InvalidDataException("Invalid chart section offset.");
                previous = offset;
            }

            int start = BigEndian(data, 12);
            int end = BigEndian(data, 16);
            if (end - start < 8) throw new InvalidDataException("Missing event table.");
            int count = BigEndian(data, start + 4);
            if (count < 0 || (long)count * RecordSize != end - start - 8)
                throw new InvalidDataException("Invalid event table length.");
            int header = BigEndian(data, 0);
            int headerEnd = BigEndian(data, 4);
            if (headerEnd - header < 14) throw new InvalidDataException("Missing tempo table.");
            int tempoCount = data[header + 12] * 256 + data[header + 13];
            if ((long)tempoCount * 8 > headerEnd - header - 14)
                throw new InvalidDataException("Invalid tempo table.");
            var events = new Event[count];
            int tempoIndex = 0;
            int bpm = tempoCount > 0 ? BigEndian(data, header + 18) : 0;
            for (int i = 0; i < count; i++)
            {
                int offset = start + 8 + i * RecordSize;
                int time = BigEndian(data, offset);
                while (tempoIndex + 1 < tempoCount &&
                    BigEndian(data, header + 14 + (tempoIndex + 1) * 8) <= time)
                {
                    tempoIndex++;
                    bpm = BigEndian(data, header + 18 + tempoIndex * 8);
                }
                float duration = Float(data, offset + 51);
                var entry = ReadEvent(data, offset, bpm > 0 ? 60000f / bpm : 500f, offset);
                if (entry.Sustained && bpm > 0 && duration > 0 && !float.IsInfinity(duration))
                    entry.DurationSeconds = duration * 60.0 / bpm;
                events[i] = entry;

            }
            var timingTables = ReadNoteTimings(data, header + 14 + tempoCount * 8, headerEnd);
            for (int i = 0; i < events.Length; i++)
            {
                var entry = events[i];
                float interval = i + 1 < events.Length
                    ? events[i + 1].Milliseconds - entry.Milliseconds : entry.BeatMilliseconds * 2;
                events[i] = ApplyNoteTiming(entry, timingTables, interval);
            }
            int cursor = BigEndian(data, 36);
            if (cursor > data.Length - 4) throw new InvalidDataException("Missing stage model table.");
            int modelCount = BigEndian(data, cursor);
            cursor += 4;
            if (modelCount < 0 || modelCount > data.Length - cursor)
                throw new InvalidDataException("Invalid stage model count.");
            var modelNames = new string[modelCount];
            for (int i = 0; i < modelCount; i++)
            {
                if (cursor >= data.Length) throw new InvalidDataException("Truncated stage model name.");
                int size = data[cursor++];
                if (size > data.Length - cursor) throw new InvalidDataException("Truncated stage model name.");
                modelNames[i] = System.Text.Encoding.UTF8.GetString(data, cursor, size);
                cursor += size;
            }

            return new Chart
            {
                Data = data,
                Events = events,
                Track = ParseTrack(data, BigEndian(data, 8), start),
                StageModels = modelNames,
                StageEventsOffset = cursor
            };
        }
    }
}
