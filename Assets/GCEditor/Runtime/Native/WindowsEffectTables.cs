using System;
using System.Collections.Generic;
using System.IO;

namespace GCEditor.Native
{
    internal static class WindowsNoteTexture
    {
        internal static int Offset(int slot,int reference)=>reference-(slot==6?1:14);
        internal static int Reference(int slot,int table,int programBase)=>table-programBase+(slot==6?1:14);
        internal static int Program(byte[] note,int slot)
        {
            if(slot==6)return 3;
            int Read(int offset)=>unchecked((short)ChartDocument.U16(note,offset));
            if(slot==16)return Read(18);
            int alternate=Read(12);
            return alternate>=0?alternate:Read(10);
        }
    }
    readonly struct WindowsEffectRecord
    {
        public readonly byte[] Bytes;

        public WindowsEffectRecord(byte[] bytes)
        {
            Bytes = bytes;
        }

        public int Length => Bytes.Length;

        public ushort FirstWord => Length >= 2 ? Word(0) : (ushort)0;

        public byte Byte(int index)
        {
            if ((uint)index >= (uint)Bytes.Length) throw new IndexOutOfRangeException();
            return Bytes[index];
        }

        public ushort Word(int index)
        {
            int offset = index * 2;
            if (offset + 2 > Bytes.Length) throw new IndexOutOfRangeException();
            return (ushort)((Bytes[offset] << 8) | Bytes[offset + 1]);
        }

        public IEnumerable<ushort> Words
        {
            get
            {
                for (int i = 0; i + 1 < Bytes.Length; i += 2)
                    yield return (ushort)((Bytes[i] << 8) | Bytes[i + 1]);
            }
        }
    }

    sealed class WindowsIndexedTable
    {
        readonly WindowsEffectRecord[] records;

        WindowsIndexedTable(WindowsEffectRecord[] records)
        {
            this.records = records;
        }

        public int Count => records.Length;
        public WindowsEffectRecord this[int index] => records[index];

        public IEnumerable<WindowsEffectRecord> Records
        {
            get
            {
                for (int i = 0; i < records.Length; i++) yield return records[i];
            }
        }

        public static WindowsIndexedTable Read(byte[] data)
        {
            if (data.Length < 6) throw new InvalidDataException("Invalid Windows effect table.");
            int count = U16(data, 4);
            if (6L + count * 4 > data.Length)
                throw new InvalidDataException("Invalid Windows effect offsets.");
            var records = new WindowsEffectRecord[count];
            for (int i = 0; i < count; i++)
            {
                int start = I32(data, 6 + i * 4);
                int end = i + 1 < count ? I32(data, 6 + (i + 1) * 4) : data.Length;
                if (start < 0 || end < start || end > data.Length)
                    throw new InvalidDataException("Invalid Windows effect record range.");
                var bytes = new byte[end - start];
                Buffer.BlockCopy(data, start, bytes, 0, bytes.Length);
                records[i] = new WindowsEffectRecord(bytes);
            }
            return new WindowsIndexedTable(records);
        }

        static int I32(byte[] data, int offset) =>
            (data[offset] << 24) | (data[offset + 1] << 16) |
            (data[offset + 2] << 8) | data[offset + 3];

        static int U16(byte[] data, int offset) => (data[offset] << 8) | data[offset + 1];
    }

    sealed class WindowsEffectTables
    {
        public readonly WindowsIndexedTable Data;
        public readonly WindowsIndexedTable Fect;
        public readonly WindowsIndexedTable CData;

        public WindowsEffectTables(string root)
        {
            string directory = Path.Combine(root, "EffectData");
            Data = WindowsIndexedTable.Read(File.ReadAllBytes(Path.Combine(directory, "data.dat")));
            Fect = WindowsIndexedTable.Read(File.ReadAllBytes(Path.Combine(directory, "fect.dat")));
            CData = WindowsIndexedTable.Read(File.ReadAllBytes(Path.Combine(directory, "cdata.dat")));
        }

        public WindowsEffectTables(WindowsArchive archive)
        {
            Data = WindowsIndexedTable.Read(archive.Get("data.dat"));
            Fect = WindowsIndexedTable.Read(archive.Get("fect.dat"));
            CData = WindowsIndexedTable.Read(archive.Get("cdata.dat"));
        }

        public WindowsEffectProgram ReadProgram(int index, bool counter = false)
        {
            WindowsIndexedTable table = counter ? CData : Fect;
            if (index < 0 || index >= table.Count)
                throw new ArgumentOutOfRangeException(nameof(index));
            WindowsEffectRecord record = table[index];
            return WindowsEffectProgram.Parse(index, record, counter);
        }
        readonly Dictionary<(int id,bool common),bool> previewSupport=new Dictionary<(int,bool),bool>();
        internal bool CanPreviewProgram(int id,bool common=false)
        {
            if(previewSupport.TryGetValue((id,common),out bool supported))return supported;
            return CanPreviewProgram(id,common,new HashSet<int>());
        }
        bool CanPreviewProgram(int id,bool common,HashSet<int> path)
        {
            if(previewSupport.TryGetValue((id,common),out bool supported))return supported;
            if(!path.Add(id))return false;
            try
            {
                foreach(var layer in ReadProgram(id,common).Layers)
                {
                    if(layer.Type!=0&&layer.Type!=2&&layer.Type!=5)return previewSupport[(id,common)]=false;
                    if(layer.Type==5&&!CanPreviewProgram(layer.Reference,common,path))return previewSupport[(id,common)]=false;
                    foreach(var channel in layer.Channels)
                        for(int i=0;i+1<channel.Keys.Length;i++)if(channel.Keys[i].Mode>1)return previewSupport[(id,common)]=false;
                }
                return previewSupport[(id,common)]=true;
            }
            catch(Exception error) when(error is InvalidDataException||error is ArgumentOutOfRangeException)
            {return previewSupport[(id,common)]=false;}
            finally{path.Remove(id);}
        }
        readonly Dictionary<int,int> spriteTables=new Dictionary<int,int>();
        readonly Dictionary<int,float> spriteRotations=new Dictionary<int,float>();
        internal float SpriteRotation(int program)
        {
            if(spriteRotations.TryGetValue(program,out float angle))return angle;
            foreach(var layer in ReadProgram(program).Layers)
                if(layer.Type==2&&layer.Reference>=0)
                {
                    var value=new float[1];
                    layer.Channels[4].Evaluate(0,value);
                    spriteRotations[program]=value[0];return value[0];
                }
            throw new InvalidDataException("特效程序没有可用的音符贴图。");
        }
        public int SpriteTable(int program,int textureOffset=0)
        {
            if(spriteTables.TryGetValue(program,out int cached))return cached+textureOffset;
            foreach(var layer in ReadProgram(program).Layers)
                if(layer.Type==2&&layer.Reference>=0){spriteTables[program]=layer.Reference;return layer.Reference+textureOffset;}
            throw new InvalidDataException("特效程序没有可用的音符贴图。");
        }
    }

    readonly struct WindowsEffectKey
    {
        public readonly ushort Frame;
        public readonly byte Mode;
        public readonly byte[] Payload;

        public WindowsEffectKey(ushort frame, byte mode, byte[] payload)
        {
            Frame = frame;
            Mode = mode;
            Payload = payload;
        }

        public float Float(int index)
        {
            int offset = checked(index * 4);
            if (offset < 0 || offset > Payload.Length - 4)
                throw new ArgumentOutOfRangeException(nameof(index));
            int bits = Payload[offset] << 24 | Payload[offset + 1] << 16 |
                Payload[offset + 2] << 8 | Payload[offset + 3];
            return BitConverter.Int32BitsToSingle(bits);
        }
    }

    sealed class WindowsEffectChannel
    {
        public readonly uint Header;
        public readonly WindowsEffectKey[] Keys;

        public WindowsEffectChannel(uint header, WindowsEffectKey[] keys)
        {
            Header = header;
            Keys = keys;
        }

        // gcst.exe 0x6EA820: repeat [begin, end) only after reaching begin.
        public int LocalFrame(int frame)
            => (int)LocalFrame((float)frame);

        public float LocalFrame(float frame)
        {
            int begin = (int)(Header >> 16);
            int end = (int)(Header & 0xffff);
            return end > begin && frame >= begin
                ? begin + (frame - begin) % (end - begin) : frame;
        }

        // gcst.exe 0x6EA3F0: before the first key, return its values but
        // report inactive. Mode belongs to the preceding key.
        public bool Evaluate(float frame, float[] values)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            if (Keys.Length == 0) return false;
            frame = LocalFrame(frame);
            int first = 0, last = Keys.Length;
            while (first < last)
            {
                int middle = first + (last - first) / 2;
                if (Keys[middle].Frame <= frame) first = middle + 1;
                else last = middle;
            }
            int index = first - 1;
            WindowsEffectKey key = Keys[Math.Max(0, index)];
            if (values.Length * 4 != key.Payload.Length)
                throw new ArgumentException("Effect channel component count mismatch.", nameof(values));
            bool interpolate = index >= 0 && index + 1 < Keys.Length && key.Mode == 1;
            if (index >= 0 && index + 1 < Keys.Length && key.Mode > 1)
                throw new NotSupportedException("Unsupported native effect interpolation " + key.Mode);
            for (int i = 0; i < values.Length; i++)
            {
                float value = key.Float(i);
                if (interpolate)
                {
                    WindowsEffectKey following = Keys[index + 1];
                    value += (following.Float(i) - value) * (frame - key.Frame) /
                        (following.Frame - key.Frame);
                }
                values[i] = value;
            }
            return index >= 0;
        }
    }

    sealed class WindowsEffectLayer
    {
        public readonly byte Type, FlagsA, FlagsB;
        public readonly short Reference;
        public readonly WindowsEffectChannel[] Channels;

        public WindowsEffectLayer(byte type, short reference, byte flagsA,
            byte flagsB, WindowsEffectChannel[] channels)
        {
            Type = type;
            Reference = reference;
            FlagsA = flagsA;
            FlagsB = flagsB;
            Channels = channels;
        }
    }

    sealed class WindowsEffectProgram
    {
        static readonly int[] FirstStrides = { 7, 3, 31, 19, 45, 15, 11 };
        static readonly int[] OtherStrides = { 0, 15, 19, 11, 7 };
        public int Id { get; private set; }
        public bool CounterProgram { get; private set; }
        public int DurationFrames { get; private set; }
        public WindowsEffectLayer[] Layers { get; private set; }
        public byte[] Raw { get; private set; }

        public static WindowsEffectProgram Parse(
            int id, WindowsEffectRecord record, bool counter)
        {
            if (record.Length < 3) throw new InvalidDataException("Truncated effect program.");
            byte[] data = (byte[])record.Bytes.Clone();
            int count = data[2];
            int headerLength = 3 + 2 * count;
            if (headerLength > data.Length)
                throw new InvalidDataException("Truncated effect layer offsets.");
            var program = new WindowsEffectProgram
            {
                Id = id,
                CounterProgram = counter,
                DurationFrames = U16(data, 0),
                Layers = new WindowsEffectLayer[count],
                Raw = data
            };
            for (int i = 0; i < count; i++)
            {
                int start = U16(data, 3 + 2 * i);
                int end = i + 1 < count ? U16(data, 5 + 2 * i) : data.Length;
                if (start < headerLength || end > data.Length || end - start < 15 ||
                    (i == 0 && start != headerLength))
                    throw new InvalidDataException("Invalid effect layer range.");
                var channels = new WindowsEffectChannel[5];
                for (int channel = 0; channel < channels.Length; channel++)
                {
                    int from = start + U16(data, start + 5 + 2 * channel);
                    int to = channel < 4
                        ? start + U16(data, start + 7 + 2 * channel) : end;
                    if (from < start + 15 || to > end || to - from < 6 ||
                        (channel == 0 && from != start + 15))
                        throw new InvalidDataException("Invalid effect channel range.");
                    int keys = U16(data, from);
                    int payloadLength = to - from - 6;
                    int stride = keys > 0 ? payloadLength / keys : 0;
                    if ((keys == 0 && payloadLength != 0) ||
                        (keys > 0 && (payloadLength % keys != 0 ||
                            stride < 3 || (stride - 3) % 4 != 0)))
                        throw new InvalidDataException("Invalid effect key layout.");
                    // Native stride tables at 0x7CF760 and 0x7CF730.
                    byte layerType = data[start];
                    if (layerType >= FirstStrides.Length ||
                        (keys > 0 && stride != (channel == 0
                            ? FirstStrides[layerType] : OtherStrides[channel])))
                        throw new InvalidDataException("Unexpected native effect key stride.");
                    uint header = (uint)(data[from + 2] << 24 |
                        data[from + 3] << 16 | data[from + 4] << 8 | data[from + 5]);
                    var frames = new WindowsEffectKey[keys];
                    for (int key = 0; key < keys; key++)
                    {
                        int cursor = from + 6 + key * stride;
                        ushort frame = U16(data, cursor);
                        if (key > 0 && frame < frames[key - 1].Frame)
                            throw new InvalidDataException("Unsorted effect keyframes.");
                        var payload = new byte[stride - 3];
                        Buffer.BlockCopy(data, cursor + 3, payload, 0, payload.Length);
                        frames[key] = new WindowsEffectKey(frame, data[cursor + 2], payload);
                    }
                    channels[channel] = new WindowsEffectChannel(header, frames);
                }
                program.Layers[i] = new WindowsEffectLayer(data[start],
                    unchecked((short)U16(data, start + 1)), data[start + 3],
                    data[start + 4], channels);
            }
            return program;
        }

        static ushort U16(byte[] data, int offset) =>
            (ushort)(data[offset] << 8 | data[offset + 1]);
    }
}
