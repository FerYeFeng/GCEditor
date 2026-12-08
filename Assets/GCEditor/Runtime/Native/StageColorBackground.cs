using System;
using System.IO;
using UnityEngine;

namespace GCEditor.Native
{
    sealed class StageColorBackground : IDisposable
    {
        readonly struct Key
        {
            public readonly int Time;
            public readonly int Order;
            public readonly Color32[] Colors;
            public readonly bool Interpolate, Modulate, NinePoint;

            public Key(int time, int order, Color32[] colors, bool interpolate, bool modulate,
                bool ninePoint = false)
            {
                Time = time;
                Order = order;
                Colors = colors;
                Interpolate = interpolate;
                Modulate = modulate;
                NinePoint = ninePoint;
            }
        }

        readonly Key[] keys;
        readonly (int time, int bpm)[] tempos;
        readonly Mesh mesh;
        readonly Material material;
        readonly GameObject root;
        internal GameObject Root=>root;
        readonly MeshRenderer renderer;
        readonly Color32[] colors = new Color32[4];
        readonly Color32[] gridColors = new Color32[9];
        bool gridMesh;

        static readonly Vector3[] QuadVertices =
        {
            new Vector3(-1, 1, 0), new Vector3(1, 1, 0),
            new Vector3(-1, -1, 0), new Vector3(1, -1, 0)
        };
        // Switch 0x6dbf8..0x6dd54: corners, center, top midpoint,
        // bottom midpoint, left midpoint, right midpoint.
        static readonly Vector3[] GridVertices =
        {
            new Vector3(-1, 1, 0), new Vector3(1, 1, 0),
            new Vector3(-1, -1, 0), new Vector3(1, -1, 0),
            new Vector3(0, 0, 0), new Vector3(0, 1, 0),
            new Vector3(0, -1, 0), new Vector3(-1, 0, 0), new Vector3(1, 0, 0)
        };
        static readonly int[] QuadTriangles = { 0, 1, 2, 2, 1, 3 };
        static readonly int[] GridTriangles =
        {
            7, 0, 4, 4, 0, 5,
            5, 4, 1, 1, 4, 8,
            7, 2, 4, 4, 2, 6,
            6, 4, 3, 3, 4, 8
        };

        public int KeyCount => keys.Length;

        public StageColorBackground(Chart chart, Transform parent)
        {
            tempos = ReadTempos(chart);
            var header = new StageReader(chart.Data, 32);
            int start = header.Int(), end = header.Int();
            var reader = new StageReader(chart.Data, start);
            int count = reader.Count(22);
            if (start + 4L + 22L * count != end)
                throw new InvalidDataException("Invalid background color table length.");
            keys = new Key[count];
            for (int i = 0; i < count; i++)
            {
                int time = reader.Int();
                var corners = new Color32[9];
                for (int corner = 0; corner < 4; corner++)
                    corners[corner] = new Color32(reader.Byte(), reader.Byte(), reader.Byte(), reader.Byte());
                byte interpolate = reader.Byte(), modulate = reader.Byte();
                if (interpolate > 1 || modulate > 1)
                    throw new InvalidDataException("Unknown background color flags.");
                keys[i] = new Key(time, i, corners, interpolate != 0, modulate != 0);
            }
            ReadExtendedColors(chart);
            // Extremegrv charts put a late key before time zero. Preserve file
            // order for equal timestamps while indexing the timeline by time.
            Array.Sort(keys, (a, b) => a.Time != b.Time
                ? a.Time.CompareTo(b.Time) : a.Order.CompareTo(b.Order));
            Shader shader = Shader.Find("GrooveCoaster/Stage Background Color");
            if (!shader) throw new InvalidDataException("Background color shader is not imported.");
            material = new Material(shader);
            mesh = new Mesh { name = "Background color quad" };
            mesh.vertices = QuadVertices;
            mesh.triangles = QuadTriangles;
            mesh.colors32 = colors;
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 10000f);
            mesh.MarkDynamic();
            root = new GameObject("Chart background colors");
            root.transform.SetParent(parent, false);
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        void ReadExtendedColors(Chart chart)
        {
            if (chart.HeaderSize < 52) return;
            int directory = new StageReader(chart.Data, 44).Int();
            if (directory == 0) return;
            if (directory < chart.HeaderSize || directory > chart.Data.Length - 8)
                throw new InvalidDataException("Invalid background extension directory.");
            int offset = new StageReader(chart.Data, directory + 4).Int();
            if (offset < 0 || offset > chart.Data.Length - directory - 4)
                throw new InvalidDataException("Invalid background extension offset.");
            var reader = new StageReader(chart.Data, directory + offset);
            // Switch 0x4e108 skips a stale extension when its count differs.
            if (reader.Int() != keys.Length) return;
            if (keys.Length > (chart.Data.Length - reader.Position) / 21)
                throw new InvalidDataException("Truncated nine-point background colors.");
            for (int i = 0; i < keys.Length; i++)
            {
                bool enabled = reader.Byte() != 0;
                var key = keys[i];
                for (int point = 4; point < 9; point++)
                    key.Colors[point] = new Color32(reader.Byte(), reader.Byte(), reader.Byte(), reader.Byte());
                keys[i] = new Key(key.Time, key.Order, key.Colors, key.Interpolate, key.Modulate, enabled);
            }
        }

        public bool Sample(double seconds, Color32[] result, float brightness = float.NaN)
        {
            if (result == null || (result.Length != 4 && result.Length != 9))
                throw new ArgumentException("Four corners or nine background points are required.", nameof(result));
            return Sample(seconds, result, out _, brightness);
        }

        bool Sample(double seconds, Color32[] result, out bool ninePoint, float brightness = float.NaN)
        {
            ninePoint = false;
            double time = seconds * 1000.0;
            if (float.IsNaN(brightness)) brightness = BeatBrightness(seconds);
            int first = 0, last = keys.Length;
            while (first < last)
            {
                int middle = first + (last - first) / 2;
                if (keys[middle].Time <= time) first = middle + 1;
                else last = middle;
            }
            if (first == 0) return false;
            int index = first - 1;
            var key = keys[index];
            ninePoint = key.NinePoint;
            bool interpolate = key.Interpolate && index + 1 < keys.Length;
            float blend = interpolate ? Mathf.Clamp01((float)((time - key.Time) /
                Math.Max(1, keys[index + 1].Time - key.Time))) : 0f;
            for (int corner = 0; corner < result.Length; corner++)
            {
                Color32 current = key.Modulate ? Modulate(key.Colors[corner], brightness) : key.Colors[corner];
                if (interpolate)
                {
                    Color32 next = key.Modulate
                        ? Modulate(keys[index + 1].Colors[corner], brightness)
                        : keys[index + 1].Colors[corner];
                    current = NativeBlend(current, next, blend);
                }
                // Switch 0x4d7bc/0x4e148 and 0x6d83c discard authored alpha.
                current.a = 255;
                result[corner] = current;
            }
            return true;
        }

        // gcst.exe 0x70D4C0 -> field 0x5C -> 0x702872.
        internal float BeatBrightness(double seconds)
            => BeatPulse(tempos, seconds) * 0.25f + 0.5f;

        internal static (int time, int bpm)[] ReadTempos(Chart chart)
        {
            var header = new StageReader(chart.Data);
            var reader = new StageReader(chart.Data, header.Int() + 12);
            int count = reader.Byte() << 8 | reader.Byte();
            var result = new (int, int)[count];
            for (int i = 0; i < count; i++) result[i] = (reader.Int(), reader.Int());
            return result;
        }

        internal static float BeatPulse((int time, int bpm)[] tempos, double seconds)
            => Mathf.Abs(BeatPhase(tempos, seconds) % 2000 - 1000) * .001f;

        // 0x70D5B6 truncates the phase before modulo; field 0x60 drives arrows.
        internal static float BeatAdvance((int time, int bpm)[] tempos, double seconds)
            => (BeatPhase(tempos, seconds) % 2000) * .0005f;

        // Native gameplay field 0x68 is a descending sawtooth, unlike field 0x5C.
        internal static float BeatDecay((int time, int bpm)[] tempos, double seconds)
            => 1f - BeatAdvance(tempos, seconds);

        static int BeatPhase((int time, int bpm)[] tempos, double seconds)
        {
            if (tempos.Length == 0) return 0;
            int time = (int)(seconds * 1000.0);
            int index = 0;
            while (index + 1 < tempos.Length && tempos[index + 1].time <= time) index++;
            if (tempos[index].bpm <= 0) return 0;
            float beatLength = 60000f / tempos[index].bpm;
            int phase = (int)((time - tempos[index].time) * (1f / beatLength) * 2000f);
            return phase;
        }

        // gcst.exe 0x71D580/0x71D6F0: hue, saturation and value are truncated
        // to integers before converting back, so RGB multiplication differs.
        internal static Color32 Modulate(Color32 color, float brightness)
            => ModulateHsv(color, brightness, 1);

        internal static Color32 ModulateHsv(Color32 color, float brightness, float saturationFactor)
        {
            int r = color.r, g = color.g, b = color.b;
            int maximum = Math.Max(r, Math.Max(g, b));
            int minimum = Math.Min(r, Math.Min(g, b));
            int delta = maximum - minimum;
            float hue = 0;
            if (delta != 0)
            {
                float inverse = 1f / delta;
                if (g == maximum)
                    hue = b == minimum ? ((maximum - r) * inverse + 1f) * 60f
                        : (b - minimum) * inverse * 60f + 120f;
                else if (b == maximum)
                    hue = r == minimum ? (maximum - g) * inverse * 60f + 180f
                        : (r - minimum) * inverse * 60f + 240f;
                else
                    hue = b == minimum ? (g - minimum) * inverse * 60f
                        : (maximum - b) * inverse * 60f + 300f;
            }
            float saturation = (maximum == 0 ? 0 : delta * 255f / maximum) * saturationFactor;
            int value = (int)(maximum * brightness);
            if (saturation == 0)
            {
                byte gray = (byte)Mathf.Clamp(value, 0, 255);
                return new Color32(gray, gray, gray, color.a);
            }
            int h = (int)hue;
            int chroma = (int)saturation * value / 255;
            int low = value - chroma;
            int ramp = chroma * (h % 60) / 60;
            if (h < 60) { r = value; g = low + ramp; b = low; }
            else if (h < 120) { r = value - ramp; g = value; b = low; }
            else if (h < 180) { r = low; g = value; b = low + ramp; }
            else if (h < 240) { r = low; g = value - ramp; b = value; }
            else if (h < 300) { r = low + ramp; g = low; b = value; }
            else { r = value; g = low; b = value - ramp; }
            return new Color32((byte)Mathf.Clamp(r, 0, 255),
                (byte)Mathf.Clamp(g, 0, 255), (byte)Mathf.Clamp(b, 0, 255), color.a);
        }

        // gcst.exe 0x71DA00 uses this asymmetric weight, not Color.Lerp.
        internal static Color32 NativeBlend(Color32 from, Color32 to, float amount)
        {
            float weight = Mathf.Max(0.75f - amount, 0f) * 1.3333333730697632f;
            return new Color32(
                (byte)Mathf.Min(255, (int)(from.r * weight + to.r * amount)),
                (byte)Mathf.Min(255, (int)(from.g * weight + to.g * amount)),
                (byte)Mathf.Min(255, (int)(from.b * weight + to.b * amount)),
                (byte)Mathf.Min(255, (int)(from.a * weight + to.a * amount)));
        }

        public void Update(Camera camera, double seconds,float brightness=1)
        {
            root.transform.position = camera.transform.position;
            renderer.enabled = Sample(seconds, gridColors, out bool ninePoint);
            if (!renderer.enabled) return;
            if(brightness!=1)
                for(int i=0;i<gridColors.Length;i++)gridColors[i]=ViewportFocus.Dim(gridColors[i],brightness);
            if (gridMesh != ninePoint)
            {
                mesh.Clear();
                mesh.vertices = ninePoint ? GridVertices : QuadVertices;
                mesh.triangles = ninePoint ? GridTriangles : QuadTriangles;
                mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 10000f);
                gridMesh = ninePoint;
            }
            if (ninePoint) mesh.colors32 = gridColors;
            else
            {
                Array.Copy(gridColors, colors, 4);
                mesh.colors32 = colors;
            }
        }

        public void Dispose()
        {
            if (root) UnityEngine.Object.DestroyImmediate(root);
            if (mesh) UnityEngine.Object.DestroyImmediate(mesh);
            if (material) UnityEngine.Object.DestroyImmediate(material);
        }
    }
}
