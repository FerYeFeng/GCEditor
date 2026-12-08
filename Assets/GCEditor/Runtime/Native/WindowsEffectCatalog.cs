using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace GCEditor.Native
{
    // Names and values match the mark types exposed by the Windows executable.
    public enum WindowsMarkType
    {
        None = 0,
        Normal = 1,
        Flick = 2,
        Hold = 3,
        Scratch = 4,
        Beat = 5,
        MerryGoRound = 6,
        Hidden = 7,
        Hidden2 = 8,
        Critical = 9,
        SlideHold = 10,
        SlideCounter = 11,
        Turn = 12,
        Spin = 13,
        Finish = 14,
        DualHold = 15
    }

    readonly struct WindowsEffectRegion
    {
        public readonly int Atlas;
        public readonly RectInt Rectangle;

        public WindowsEffectRegion(int atlas, RectInt rectangle)
        {
            Atlas = atlas;
            Rectangle = rectangle;
        }
    }

    sealed class WindowsEffectCatalog : IDisposable
    {
        readonly string root;
        readonly WindowsArchive archive;
        readonly bool skin;
        readonly string skinImage;
        readonly Dictionary<int, WindowsEffectRegion[]> regions =
            new Dictionary<int, WindowsEffectRegion[]>();
        readonly Dictionary<int, Texture2D> atlases = new Dictionary<int, Texture2D>();
        readonly Dictionary<int, Sprite[]> sprites = new Dictionary<int, Sprite[]>();
        internal IEnumerable<int> TextureIndices=>regions.Keys;

        public WindowsEffectCatalog(string streamingRoot)
        {
            root = streamingRoot;
            archive = null;
            ParseDataTable(Path.Combine(root, "EffectData", "data.dat"));
        }

        void ParseDataTable(string path)
        {
            ParseDataTable(File.ReadAllBytes(path));
        }

        public WindowsEffectCatalog(WindowsArchive source)
        {
            root = null;
            archive = source;
            ParseDataTable(archive.Get("data.dat"));
        }

        public WindowsEffectCatalog(WindowsArchive source, int skinId)
        {
            archive = source;
            skin = true;
            skinImage = skinId.ToString("D4") + "_img.atx";
            ParseDataTable(archive.Get(skinId.ToString("D4") + "_uv.dat"));
        }

        public WindowsEffectCatalog(WindowsArchive source, string image, string uv)
            : this(source.Get(uv), DecodeAtx(source.Get(image)))
        {
        }

        public WindowsEffectCatalog(string imagePath, string uvPath)
            : this(File.ReadAllBytes(uvPath), LoadAvatarTexture(imagePath))
        {
        }

        static Texture2D LoadAvatarTexture(string path)
        {
            var image = new Texture2D(2, 2, TextureFormat.RGBA32, false)
            { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point };
            if (image.LoadImage(File.ReadAllBytes(path), true)) return image;
            UnityEngine.Object.Destroy(image);
            throw new InvalidDataException("Invalid native avatar texture: " + path);
        }

        WindowsEffectCatalog(byte[] data, Texture2D texture)
        {
            if (data.Length < 4) throw new InvalidDataException("Truncated avatar UV table.");
            int count = I32(data, 0);
            if (count <= 0 || 4L + count * 8L != data.Length)
                throw new InvalidDataException("Invalid avatar UV table length.");
            var frames = new Sprite[count];
            // TuneAvatar TextureNoNear is set for the default pixel avatar.
            texture.filterMode = FilterMode.Point;
            atlases.Add(0, texture);
            for (int i = 0; i < count; i++)
            {
                int offset = 4 + i * 8;
                int x = U16(data, offset), y = U16(data, offset + 2);
                int width = U16(data, offset + 4), height = U16(data, offset + 6);
                if (width <= 0 || height <= 0 || x + width > texture.width ||
                    y + height > texture.height)
                    throw new InvalidDataException("Avatar UV rectangle outside texture.");
                frames[i] = Sprite.Create(texture,
                    new Rect(x, texture.height - y - height, width, height),
                    new Vector2(.5f, .5f), 100f);
            }
            sprites.Add(0, frames);
        }

        void ParseDataTable(byte[] data)
        {
            int count = U16(data, 4);
            for (int i = 0; i < count; i++)
            {
                int offset = I32(data, 6 + i * 4);
                int end = i + 1 < count ? I32(data, 6 + (i + 1) * 4) : data.Length;
                if (end - offset < 4) throw new InvalidDataException("Invalid effect data record.");
                int atlas = U16(data, offset);
                int frameCount = U16(data, offset + 2);
                if (end - offset != 4 + frameCount * 8)
                    throw new InvalidDataException("Invalid effect frame table length.");
                var table = new WindowsEffectRegion[frameCount];
                for (int frame = 0; frame < frameCount; frame++)
                {
                    int p = offset + 4 + frame * 8;
                    int x = U16(data, p);
                    int y = U16(data, p + 2);
                    int width = U16(data, p + 4);
                    int height = U16(data, p + 6);
                    table[frame] = new WindowsEffectRegion(
                        atlas, new RectInt(x, y, width, height));
                }
                regions[i] = table;
            }
        }

        public Sprite[] LoadFrames(int table)
        {
            if (sprites.TryGetValue(table, out Sprite[] cached)) return cached;
            if (!regions.TryGetValue(table, out WindowsEffectRegion[] tableRegions))
                throw new KeyNotFoundException("Unknown Windows effect table " + table);
            var result = new Sprite[tableRegions.Length];
            for (int i = 0; i < tableRegions.Length; i++)
            {
                WindowsEffectRegion region = tableRegions[i];
                Texture2D texture = LoadAtlas(region.Atlas);
                RectInt r = region.Rectangle;
                // Skin atlas slots 0/1 use doubled images with logical half-size UVs.
                // The numbered skin image occupies slot 2 (gcst.exe 0x6E2D64).
                int density = skin && region.Atlas < 2 ? 2 : 1;
                var rect = new Rect(r.x * density, texture.height - (r.y + r.height) * density,
                    r.width * density, r.height * density);
                if (rect.xMin < 0 || rect.yMin < 0 || rect.xMax > texture.width ||
                    rect.yMax > texture.height || rect.width <= 0 || rect.height <= 0)
                    throw new InvalidDataException("Effect region outside atlas: table " + table + ", frame " + i);
                result[i] = Sprite.Create(texture, rect, new Vector2(0.5f, 0.5f), 100f * density);
            }
            sprites.Add(table, result);
            return result;
        }

        public bool TryLoadFrames(int table, out Sprite[] result)
        {
            try
            {
                result = LoadFrames(table);
                return true;
            }
            catch (Exception)
            {
                result = null;
                return false;
            }
        }

        Texture2D LoadAtlas(int atlas)
        {
            if (atlases.TryGetValue(atlas, out Texture2D texture)) return texture;
            if (archive != null)
            {
                string name = skin ? atlas == 0 ? "common_big.atx" :
                    atlas == 1 ? "common2_big.atx" :
                    atlas == 2 ? skinImage :
                    throw new InvalidDataException("Unknown skin atlas " + atlas)
                    : "g" + atlas + ".atx";
                texture = DecodeAtx(archive.Get(name));
                atlases.Add(atlas, texture);
                return texture;
            }
            string path = Path.Combine(root, "EffectAtlases", "g" + atlas + ".png");
            if (!File.Exists(path))
                throw new FileNotFoundException("Missing Windows effect atlas.", path);
            texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            if (!texture.LoadImage(File.ReadAllBytes(path), true))
                throw new InvalidDataException(path);
            atlases.Add(atlas, texture);
            return texture;
        }

        internal static Texture2D DecodeAtx(byte[] data)
        {
            int start = -1;
            for (int i = 0; i + 4 <= data.Length; i++)
                if (data[i] == 'A' && data[i + 1] == 'L' &&
                    data[i + 2] == 'I' && data[i + 3] == 'G')
                {
                    start = i;
                    break;
                }
            if (start < 0 || start + 32 > data.Length)
                throw new InvalidDataException("Invalid ALTX image.");
            int width = Little32(data, start + 16);
            int height = Little32(data, start + 20);
            string mode = System.Text.Encoding.ASCII.GetString(data, start + 8, 4);
            bool fourBit = mode == "PAL4";
            bool indexed = mode == "PAL8" || fourBit;
            string channels = indexed
                ? System.Text.Encoding.ASCII.GetString(data, start + 12, 4) : mode;
            if (channels != "RGBA" && channels != "BGRA")
                throw new InvalidDataException("Unsupported ALIG pixel format " + mode);
            if (width <= 0 || height <= 0)
                throw new InvalidDataException("Invalid ALTX dimensions.");
            int pixelCount = checked(width * height);
            int length = checked(pixelCount * 4);
            int relativeOffset = Little32(data, start + 28);
            int minimumOffset = indexed ? 32 + (fourBit ? 16 : 256) * 4 : 32;
            int storedPixels = fourBit ? (pixelCount + 1) / 2 : pixelCount;
            if (relativeOffset < minimumOffset ||
                (long)start + relativeOffset + (indexed ? storedPixels : length) > data.Length)
                throw new InvalidDataException("Invalid ALIG pixel payload.");
            int source = checked(start + relativeOffset);
            var pixels = new byte[length];
            // ALIG scanlines start at the top; Unity raw textures start at the bottom.
            int rowBytes = checked(width * 4);
            for (int row = 0; row < height; row++)
            {
                int destination = (height - row - 1) * rowBytes;
                if (!indexed)
                    Buffer.BlockCopy(data, source + row * rowBytes, pixels, destination, rowBytes);
                else
                    for (int column = 0; column < width; column++)
                    {
                        int pixel = row * width + column;
                        int entry = fourBit
                            ? (data[source + pixel / 2] >> ((pixel & 1) * 4)) & 15
                            : data[source + pixel];
                        int palette = start + 32 + entry * 4;
                        Buffer.BlockCopy(data, palette, pixels, destination + column * 4, 4);
                    }
            }
            if (channels == "BGRA")
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    byte b = pixels[i];
                    pixels[i] = pixels[i + 2];
                    pixels[i + 2] = b;
                }
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            texture.LoadRawTextureData(pixels);
            texture.Apply(false, false);
            return texture;
        }

        static int I32(byte[] data, int offset) =>
            (data[offset] << 24) | (data[offset + 1] << 16) |
            (data[offset + 2] << 8) | data[offset + 3];

        static int U16(byte[] data, int offset) => (data[offset] << 8) | data[offset + 1];

        static int Little32(byte[] data, int offset) =>
            data[offset] | data[offset + 1] << 8 |
            data[offset + 2] << 16 | data[offset + 3] << 24;

        public void Dispose()
        {
            foreach (Sprite[] table in sprites.Values)
                foreach (Sprite sprite in table)
                    Release(sprite);
            foreach (Texture2D texture in atlases.Values)
                Release(texture);
            sprites.Clear();
            atlases.Clear();
        }

        static void Release(UnityEngine.Object value)
        {
            if (!value) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(value);
            else UnityEngine.Object.DestroyImmediate(value);
        }
    }

}
