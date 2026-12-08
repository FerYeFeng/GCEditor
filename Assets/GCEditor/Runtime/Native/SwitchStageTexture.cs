using System;
using System.Buffers.Binary;
using System.IO;
using UnityEngine;

namespace GCEditor.Native
{
    static class SwitchStageTexture
    {
        internal static Texture2D Decode(byte[] data)
        {
            byte[] pixels = ReadBaseLevel(data, out int width, out int height, out TextureFormat format);
            if (!SystemInfo.SupportsTextureFormat(format))
                throw new InvalidDataException("Unsupported stage texture format on this GPU: " + format);
            var texture = new Texture2D(width, height, format, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            texture.LoadRawTextureData(pixels);
            texture.Apply(false, true);
            return texture;
        }

        internal static byte[] ReadBaseLevel(byte[] data, out int width, out int height, out TextureFormat format)
        {
            ReadOnlySpan<byte> bytes = data;
            if (bytes.Length < 56 || U32(bytes, 0) != 0x58544e42 || U32(bytes, 32) != 0x2020584e ||
                U32(bytes, 36) != 1 || bytes[12] != 0xff || bytes[13] != 0xfe)
                throw new InvalidDataException("Expected a single Switch BNTX texture.");

            int info = Offset(bytes, Offset(bytes, 40));
            if (info > bytes.Length - 120 || U32(bytes, info) != 0x49545242 ||
                bytes[info + 17] != 2 || bytes[info + 20] != 0 || bytes[info + 21] != 0 ||
                U32(bytes, info + 44) != 1 || U32(bytes, info + 48) != 1 ||
                U32(bytes, info + 88) != 0x05040302)
                throw new InvalidDataException("Unsupported Switch stage texture layout.");

            width = checked((int)U32(bytes, info + 36));
            height = checked((int)U32(bytes, info + 40));
            uint encoding = U32(bytes, info + 28);
            uint heightShift = U32(bytes, info + 52);
            if (width <= 0 || height <= 0 || width > 16384 || height > 16384 || heightShift > 5 ||
                (encoding != 0x0b01 && encoding != 0x2001))
                throw new InvalidDataException("Unsupported Switch stage texture encoding or dimensions.");

            bool compressed = encoding == 0x2001;
            format = compressed ? TextureFormat.BC7 : TextureFormat.RGBA32;
            int rowBytes = compressed ? ((width + 3) / 4) * 16 : width * 4;
            int rows = compressed ? (height + 3) / 4 : height;
            int blockHeight = 1 << (int)heightShift;
            int pitch = (rowBytes + 63) / 64;
            int start = Offset(bytes, Offset(bytes, info + 112));
            uint size = U32(bytes, info + 80);
            if (size > bytes.Length - start || (long)rowBytes * rows > size)
                throw new InvalidDataException("Truncated Switch stage texture.");
            var output = new byte[rowBytes * rows];

            // A Tegra block-linear surface stores rows in 64-byte by 8-row GOBs.
            int end = start + (int)size;
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < rowBytes; x += 16)
                {
                    int address = start + (y / (8 * blockHeight) * pitch + x / 64) * 512 * blockHeight +
                        y % (8 * blockHeight) / 8 * 512 + x % 64 / 32 * 256 + y % 8 / 2 * 64 +
                        x % 32 / 16 * 32 + y % 2 * 16;
                    int count = Math.Min(16, rowBytes - x);
                    if (address < start || address > end - count)
                        throw new InvalidDataException("Invalid Switch stage texture block address.");
                    bytes.Slice(address, count).CopyTo(output.AsSpan(y * rowBytes + x, count));
                }
            return output;
        }

        static uint U32(ReadOnlySpan<byte> bytes, int offset)
            => BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset, 4));

        static int Offset(ReadOnlySpan<byte> bytes, int field)
        {
            if (field < 0 || field > bytes.Length - 8)
                throw new InvalidDataException("Truncated Switch texture pointer.");
            ulong value = BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(field, 8));
            if (value >= (ulong)bytes.Length) throw new InvalidDataException("Invalid Switch texture pointer.");
            return (int)value;
        }
    }
}
