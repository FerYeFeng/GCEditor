using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace GCEditor.Native
{
    sealed class WindowsArchive : IDisposable
    {
        sealed class Entry
        {
            byte[] data;
            bool decoded;

            public Entry(byte[] payload) { data = payload; }

            public byte[] Read()
            {
                if (!decoded)
                {
                    data = Decode(data);
                    decoded = true;
                }
                return data;
            }
        }

        readonly Dictionary<string, Entry> files = new Dictionary<string, Entry>(
            StringComparer.OrdinalIgnoreCase);

        WindowsArchive(byte[] data)
        {
            if (data.Length < 16 || Encoding.ASCII.GetString(data, 0, 4) != "ALAR")
                throw new InvalidDataException("Not an ALAR archive.");
            int count = U16(data, 6);
            for (int i = 0; i < count; i++)
            {
                int entry = 16 + i * 16;
                if (entry + 16 > data.Length) throw new InvalidDataException("Truncated ALAR table.");
                uint offset = U32(data, entry + 4);
                uint size = U32(data, entry + 8);
                if (offset > data.Length || size > data.Length - offset || offset < 34)
                    throw new InvalidDataException("Invalid ALAR entry.");
                int nameStart = (int)offset - 34;
                int nameEnd = nameStart;
                while (nameEnd < offset && data[nameEnd] != 0) nameEnd++;
                string name = Encoding.ASCII.GetString(data, nameStart, nameEnd - nameStart);
                byte[] payload = new byte[size];
                Buffer.BlockCopy(data, (int)offset, payload, 0, (int)size);
                Add(name, payload);
            }
        }

        void Add(string name, byte[] payload)
        {
            var entry = new Entry(payload);
            files[name] = entry;

            // Compatibility names used by the existing Unity effect reader.
            // These aliases are not separate archive entries.
            if (name.StartsWith("img", StringComparison.OrdinalIgnoreCase) &&
                name.EndsWith(".atx", StringComparison.OrdinalIgnoreCase))
            {
                string number = name.Substring(3, name.Length - 7);
                files["g" + number + ".atx"] = entry;
            }
            else if (string.Equals(name, "uvdata.dat", StringComparison.OrdinalIgnoreCase))
                files["data.dat"] = entry;
            else if (string.Equals(name, "effect.dat", StringComparison.OrdinalIgnoreCase))
                files["fect.dat"] = entry;
            else if (string.Equals(name, "efcdata.dat", StringComparison.OrdinalIgnoreCase))
                files["cdata.dat"] = entry;
        }

        public static WindowsArchive Read(string path) =>
            new WindowsArchive(File.ReadAllBytes(path));

        public bool TryGet(string name, out byte[] data)
        {
            if (files.TryGetValue(name, out var entry))
            {
                data = entry.Read();
                return true;
            }
            data = null;
            return false;
        }

        public byte[] Get(string name)
        {
            if (!TryGet(name, out byte[] data))
                throw new FileNotFoundException("Missing ALAR entry.", name);
            return data;
        }

        public IEnumerable<string> Names => files.Keys;

        public void Dispose()
        {
            files.Clear();
        }

        static byte[] Decode(byte[] data)
        {
            if (data.Length < 4 || Encoding.ASCII.GetString(data, 0, 4) != "ALLZ")
                return data;
            int lengthBits = data[5];
            int offsetBits = data[6];
            int literalBits = data[7];
            int size = checked((int)U32(data, 8));
            var reader = new BitReader(data, 12);
            var output = new List<byte>(size);
            if (data[4] == 0) reader.Read(1);
            AppendLiteral(output, data, reader, reader.ReadNumber(literalBits) + 1);
            while (output.Count < size)
            {
                int offset = reader.ReadNumber(offsetBits) + 1;
                int count = reader.ReadNumber(lengthBits) + 3;
                if (output.Count + count >= size)
                {
                    Repeat(output, offset, count);
                    break;
                }
                if (reader.Read(1) != 0)
                {
                    Repeat(output, offset, count);
                    continue;
                }
                int literalCount = reader.ReadNumber(literalBits) + 1;
                if (output.Count + count + literalCount >= size)
                {
                    Repeat(output, offset, count);
                    AppendLiteral(output, data, reader, literalCount);
                    break;
                }
                byte[] literal = ReadLiteral(data, reader, literalCount);
                int nextOffset = reader.ReadNumber(offsetBits) + 1;
                int nextCount = reader.ReadNumber(lengthBits) + 3;
                Repeat(output, offset, count);
                output.AddRange(literal);
                while (true)
                {
                    offset = nextOffset;
                    count = nextCount;
                    if (output.Count + count >= size)
                    {
                        Repeat(output, offset, count);
                        break;
                    }
                    if (reader.Read(1) != 0)
                    {
                        nextOffset = reader.ReadNumber(offsetBits) + 1;
                        nextCount = reader.ReadNumber(lengthBits) + 3;
                        Repeat(output, offset, count);
                        continue;
                    }
                    literalCount = reader.ReadNumber(literalBits) + 1;
                    if (output.Count + count + literalCount >= size)
                    {
                        Repeat(output, offset, count);
                        AppendLiteral(output, data, reader, literalCount);
                        break;
                    }
                    literal = ReadLiteral(data, reader, literalCount);
                    nextOffset = reader.ReadNumber(offsetBits) + 1;
                    nextCount = reader.ReadNumber(lengthBits) + 3;
                    Repeat(output, offset, count);
                    output.AddRange(literal);
                }
                break;
            }
            if (output.Count != size) throw new InvalidDataException("Invalid ALLZ stream.");
            return output.ToArray();
        }

        static byte[] ReadLiteral(byte[] data, BitReader reader, int count)
        {
            if (reader.BytePosition + count > data.Length)
                throw new InvalidDataException("Truncated ALLZ literal.");
            byte[] result = new byte[count];
            Buffer.BlockCopy(data, reader.BytePosition, result, 0, count);
            reader.SkipBytes(count);
            return result;
        }

        static void AppendLiteral(List<byte> output, byte[] data, BitReader reader, int count) =>
            output.AddRange(ReadLiteral(data, reader, count));

        static void Repeat(List<byte> output, int offset, int count)
        {
            if (offset <= 0 || offset > output.Count)
                throw new InvalidDataException("Invalid ALLZ back-reference.");
            for (int i = 0; i < count; i++)
                output.Add(output[output.Count - offset]);
        }

        static uint U32(byte[] data, int offset) =>
            (uint)(data[offset] | data[offset + 1] << 8 |
                   data[offset + 2] << 16 | data[offset + 3] << 24);

        static int U16(byte[] data, int offset) => data[offset] | data[offset + 1] << 8;

        sealed class BitReader
        {
            readonly byte[] data;
            int cursor, bits, available;

            public int BytePosition => cursor;

            public BitReader(byte[] data, int cursor)
            {
                this.data = data;
                this.cursor = cursor;
            }

            public int Read(int count)
            {
                while (available < count)
                {
                    if (cursor >= data.Length) throw new InvalidDataException("Truncated ALLZ bits.");
                    bits |= data[cursor++] << available;
                    available += 8;
                }
                int value = bits & ((1 << count) - 1);
                bits >>= count;
                available -= count;
                return value;
            }

            public int ReadNumber(int baseBits)
            {
                int width = baseBits;
                while (Read(1) != 0)
                {
                    if (++width > 32) throw new InvalidDataException("Invalid ALLZ number.");
                }
                return Read(width) + ((1 << (width - baseBits)) - 1) * (1 << baseBits);
            }

            public void SkipBytes(int count)
            {
                cursor += count;
                if (cursor > data.Length) throw new InvalidDataException("Truncated ALLZ literal.");
            }
        }
    }
}
