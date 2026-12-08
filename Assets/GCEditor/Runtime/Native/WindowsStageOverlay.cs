using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace GCEditor.Native
{
    // Chart header +24; gcst.exe 0x7036C3 selects the procedural screen layer.
    sealed class WindowsStageOverlay : IDisposable
    {
        internal struct Key
        {
            public int Time, Kind;
            public Color32 Color;
        }

        readonly Key[] keys;
        readonly (int time, int bpm)[] tempos;
        readonly Func<double,Vector3> track;
        readonly float endMilliseconds;
        readonly List<Vector3> vertices = new List<Vector3>(1680);
        readonly List<Color32> colors = new List<Color32>(1680);
        readonly List<int> indices = new List<int>(1680);
        readonly GameObject root;
        internal GameObject Root=>root;
        readonly Mesh mesh;
        readonly MeshRenderer renderer;
        readonly Material material;
        internal int KeyCount => keys.Length;
        internal int SelectedKind { get; private set; }

        public WindowsStageOverlay(Chart chart, Func<double,Vector3> track)
        {
            this.track = track;
            keys = ReadKeys(chart);
            tempos = StageColorBackground.ReadTempos(chart);
            var header = new StageReader(chart.Data);
            endMilliseconds = F(new StageReader(chart.Data,header.Int()+8).Float() * 1000);
            Shader shader = Shader.Find("GrooveCoaster/Stage Screen Overlay");
            if (!shader) throw new InvalidDataException("Screen overlay shader is not imported.");
            material = new Material(shader);
            material.renderQueue=1002;
            mesh = new Mesh { name = "Original procedural screen overlay" };
            mesh.MarkDynamic();
            root = new GameObject("Original screen overlay");
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enabled = false;
        }

        internal static Key[] ReadKeys(Chart chart)
        {
            var header = new StageReader(chart.Data, 24);
            int start = header.Int(), end = header.Int();
            if (start == end) return Array.Empty<Key>();
            var reader = new StageReader(chart.Data, start);
            int count = reader.Count(12);
            if (start + 4L + count * 12L != end)
                throw new InvalidDataException("Invalid screen overlay timeline.");
            var result = new Key[count];
            for (int i = 0; i < count; i++)
            {
                result[i] = new Key { Time = reader.Int(), Kind = reader.Int(),
                    Color = new Color32(reader.Byte(), reader.Byte(), reader.Byte(), reader.Byte()) };
            }
            return result;
        }

        internal static bool Select(Key[] keys, float milliseconds, float beat,
            out int kind, out Color32 color)
        {
            int index = FindKey(keys,(int)milliseconds);
            kind = index < 0 ? 0 : keys[index].Kind;
            color = index < 0 ? default : keys[index].Color;
            if (index < 0) return false;
            float distance = F(milliseconds - keys[index].Time);
            int alpha = color.a;
            if (beat > distance ||
                index < keys.Length - 2 && beat > (distance = F(keys[index + 1].Time - milliseconds)))
                alpha = (int)F(F(distance / beat) * color.a);
            color.a = (byte)Math.Max(0,alpha);
            return kind != 0 && alpha > 0;
        }

        // 0x6F15E0 also accepts Extremegrv's late first key before time zero.
        static int FindKey(Key[] keys,int time)
        {
            int lower = 0, upper = keys.Length;
            for (int guard = 0; upper > lower && guard <= keys.Length; guard++)
            {
                int index = (upper + lower) / 2;
                if (index <= 0) return 0;
                if (index >= keys.Length - 1) return keys[index].Time <= time ? index : index - 1;
                if (keys[index].Time > time) upper = index;
                else if (time < keys[index + 1].Time) return index;
                else if (keys[index].Time < time) lower = index;
                else if (keys[index].Time == keys[index + 1].Time) return index;
            }
            return -1;
        }

        // Force SSE single-precision boundaries on Mono's wider intermediates.
        static float F(float value) => BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(value));
        static uint Random(uint value) => unchecked(value * 0x41c64e6d + 0x3039);
        static int Truncate(float value) => value >= 2147483648f || value < -2147483648f
            ? int.MinValue : (int)value;
        static float Sin(float degrees) => TableSin(F(degrees * 8));
        static float TableSin(float units)
        {
            int index = Truncate(units) % 2880;
            if (index < 0) index += 2880;
            bool negative = index > 1440;
            if (negative) index -= 1440;
            if (index > 720) index = 1440 - index;
            float value = (float)Math.Sin(index * (Math.PI / 1440));
            return negative ? -value : value;
        }
        static Vector3 Polar(float radius, float angle) =>
            new Vector3(F(Sin(F(90 - angle)) * radius), F(Sin(angle) * radius), 0);

        internal static void Geometry(int kind, float milliseconds, float parameter, Color32 color,
            List<Vector3> vertices, List<Color32> colors, float decay = 1)
        {
            vertices.Clear();
            colors.Clear();
            int tick = Truncate(F(milliseconds * .06f));
            switch (kind)
            {
                case 1: Arcs(tick, parameter, color, vertices, colors); break;
                case 2: Rings(tick, parameter, color, vertices, colors); break;
                case 3: DirectionalBars(tick, parameter, decay, color, vertices, colors); break;
                case 4: Pulse(parameter, color, vertices, colors); break;
                case 5: Rays(tick, parameter, color, vertices, colors); break;
                case 6: Noise(tick, color, vertices, colors); break;
                case 7: Shapes(milliseconds, parameter, color, vertices, colors); break;
            }
        }

        static float FixedSin(int units)
        {
            int index = units & 65535;
            bool negative = index >= 32768;
            if (negative) index -= 32768;
            if (index > 16384) index = 32768-index;
            float angle = F(F(F(index*3.1415927410125732f)*2)*.0000152587890625f);
            float value = (float)Math.Sin(angle);
            return negative ? -value : value;
        }

        // 0x70A7A0 retains integer rotation units and the primitive helper's color order.
        static void Shapes(float time,float decay,Color32 color,List<Vector3> vertices,List<Color32> colors)
        {
            color = new Color32(color.b,color.g,color.r,
                (byte)Truncate(F(color.a*F(F(decay+1)*.5f))));
            Span<float> radii = stackalloc float[] {50,90,160,200};
            Span<float> offsets = stackalloc float[] {100,225,305,445};
            Span<float> speeds = stackalloc float[] {1.45f,1.55f,1.5f,1.35f};
            float clock = F(time*10.922666549682617f);
            for(int layer=0;layer<4;layer++)
            {
                float origin = F(offsets[layer]*182.04444885253906f);
                float angle = F(clock+origin);
                int rotation = Truncate(F(angle+(angle < 0 ? -.5f : .5f)));
                ShapeStrip(radii[layer],3.1415927410125732f,rotation,color,vertices,colors);
                if(layer == 0 || layer == 2) continue;
                angle = F(F(clock*speeds[layer])+origin);
                rotation = Truncate(F(angle+(angle < -16384 ? 16383.5f : 16384.5f)));
                ShapeStrip(radii[layer],1.5707963705062866f,rotation,color,vertices,colors);
            }
            color.a = (byte)Truncate(F(color.a*.5f));
            ShapeStrip(70,0,0,color,vertices,colors);
            ShapeStrip(140,0,0,color,vertices,colors);
            ShapeStrip(220,0,0,color,vertices,colors);
            ShapeStrip(F(decay*220),0,0,color,vertices,colors);
        }

        static void ShapeStrip(float radius,float extent,int rotation,Color32 color,
            List<Vector3> vertices,List<Color32> colors)
        {
            bool arc = extent != 0;
            int pairs = arc ? 21 : 41;
            float firstRadius = F(radius+(arc ? 12.5f : -1.5f));
            float lastRadius = F(radius+(arc ? -12.5f : 1.5f));
            float step = arc ? F(extent*.05f) : -.15707963705062866f;
            int halfAngle = rotation/2;
            float qz = FixedSin(halfAngle), qw = FixedSin(halfAngle+16384);
            float cosine = F(1-F(F(qz*qz)*2)), sine = F(F(qw*qz)*2);
            Span<Vector3> strip = stackalloc Vector3[82];
            Span<Color32> tint = stackalloc Color32[82];
            float angle = 0;
            for(int pair=0;pair<pairs;pair++)
            {
                float sin = Mathf.Sin(angle), cos = Mathf.Cos(angle);
                for(int side=0;side<2;side++)
                {
                    float r = side == 0 ? firstRadius : lastRadius;
                    float x = F(r*cos), y = F(r*sin);
                    int index = pair*2+side;
                    strip[index] = new Vector3(F(F(cosine*x)-F(sine*y)),F(F(sine*x)+F(cosine*y)),0);
                    tint[index] = color;
                    if(arc) tint[index].a = (byte)Truncate(F(F((pair+1)*color.a)*.0476190485060215f));
                }
                angle = F(angle+step);
            }
            for(int i=2;i<pairs*2;i++)
            {
                int a = (i&1) == 0 ? i-2 : i-1, b = (i&1) == 0 ? i-1 : i-2;
                vertices.Add(strip[a]); vertices.Add(strip[b]); vertices.Add(strip[i]);
                colors.Add(tint[a]); colors.Add(tint[b]); colors.Add(tint[i]);
            }
        }

        // 0x709440: interpolate two seeded noise fields, then subdivide their arcs.
        static void Noise(int tick,Color32 color,List<Vector3> vertices,List<Color32> colors)
        {
            Span<int> field = stackalloc int[33*3];
            uint first = unchecked((uint)(tick & ~63)), last = unchecked(first+64);
            int phase = (tick & 63)*4;
            for(int segment = 0; segment < 32; segment += 8)
                for(int channel = 0; channel < 3; channel++)
                {
                    first = Random(first);
                    last = Random(last);
                    field[segment*3+channel] = (int)(((first>>24)*(256-phase)+
                        (last>>24)*phase)>>8)-64;
                }
            field.Slice(0,3).CopyTo(field.Slice(32*3,3));
            for(int step = 8; step > 1; step /= 2)
                for(int segment = 0; segment < 32; segment += step)
                    for(int channel = 0; channel < 3; channel++)
                    {
                        first = Random(first);
                        last = Random(last);
                        int value = (int)(((first>>24)*(256-phase)+(last>>24)*phase)>>8)-128;
                        field[(segment+step/2)*3+channel] = value*step*8/32+
                            ((field[segment*3+channel]+field[(segment+step)*3+channel])>>1);
                    }
            for(int segment = 0; segment < 33; segment++)
            {
                int index = segment*3;
                int mean = (field[index]+field[index+1]+field[index+2])/3;
                field[index] = Mathf.Clamp(((mean*color.r/256+field[index]/4)*color.a)>>8,0,255);
                field[index+1] = Mathf.Clamp(((mean*color.g/256+field[index+1]/4)*color.a)>>8,0,255);
                field[index+2] = Mathf.Clamp(((mean*color.b/256+field[index+2]/4)*color.a)>>8,0,255);
            }
            for(int row = 0; row < 2; row++)
                for(int segment = 0; segment < 32; segment++)
                {
                    float inner = row == 0 ? 0 : 200, outer = row == 0 ? 200 : 800;
                    int a = segment*3, b = a+3;
                    var ca = new Color32((byte)field[a],(byte)field[a+1],(byte)field[a+2],255);
                    var cb = new Color32((byte)field[b],(byte)field[b+1],(byte)field[b+2],255);
                    Quad(Polar(inner,segment*11.25f),Polar(inner,((segment+1)&31)*11.25f),
                        Polar(outer,((segment+1)&31)*11.25f),Polar(outer,segment*11.25f),
                        ca,cb,cb,ca,vertices,colors);
                }
            for(int row = 0; row < 8; row++)
                for(int segment = 0; segment < 8; segment++)
                {
                    var ca = new Color32(255,255,255,(byte)(color.a>>row));
                    var cb = new Color32(255,255,255,row == 7 ? (byte)0 : (byte)(color.a>>(row+1)));
                    Quad(Polar(row*30,segment*45),Polar(row*30,((segment+1)&7)*45),
                        Polar((row+1)*30,((segment+1)&7)*45),Polar((row+1)*30,segment*45),
                        ca,ca,cb,cb,vertices,colors);
                }
        }

        // 0x708CF0: a half-beat rail segment, rotated into the camera's XY plane.
        internal static Vector2 TrackDirection(float time, float beat, float end,
            Func<double,Vector3> track, Matrix4x4 worldToCamera)
        {
            float halfBeat = F(beat * .5f);
            float start = Mathf.Max(0,F(Mathf.Min(end,time) - halfBeat));
            float finish = Mathf.Min(end,F(start + halfBeat));
            Vector3 first = worldToCamera.MultiplyVector(track((int)start / 1000.0));
            Vector3 last = worldToCamera.MultiplyVector(track((int)finish / 1000.0));
            Vector2 direction = new Vector2(F(last.x-first.x),F(last.y-first.y));
            float length = Mathf.Sqrt(F(F(direction.x*direction.x)+F(direction.y*direction.y)));
            return length == 0 ? direction : new Vector2(F(direction.x/length),F(direction.y/length));
        }

        internal static Vector3 DirectionalPoint(Vector3 point,Vector2 direction)
        {
            float x = F(F(F(.75f*direction.y)*point.x)+F(F(-50*direction.x)*point.y));
            float y = F(F(F(.75f*direction.x)*point.x)+F(F(50*direction.y)*point.y));
            return new Vector3(F(x+F(800*direction.x)),F(y-F(800*direction.y)),0);
        }

        static void DirectionalBars(int tick,float beat,float decay,Color32 color,
            List<Vector3> vertices,List<Color32> colors)
        {
            float inverse = F(1f/beat);
            Color32 transparent = color;
            transparent.a = 0;
            for (int row = 0; row < 32; row++)
            {
                int step = tick-row;
                uint state = unchecked((uint)(step & ~7));
                for (int j = 0; j < (step & 7); j++) state = Random(state);
                float pulse = F(TableSin(F(F(step*48000f)*inverse))+1);
                float width = F(F(((state>>24)+128)*pulse)*decay);
                Quad(new Vector3(-width,row,0),new Vector3(0,row,0),
                    new Vector3(0,row+1,0),new Vector3(-width,row+1,0),
                    transparent,color,color,transparent,vertices,colors);
                Quad(new Vector3(0,row,0),new Vector3(width,row,0),
                    new Vector3(width,row+1,0),new Vector3(0,row+1,0),
                    color,transparent,transparent,color,vertices,colors);
            }
        }

        static void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d,
            Color32 ca, Color32 cb, Color32 cc, Color32 cd,
            List<Vector3> vertices, List<Color32> colors)
        {
            vertices.Add(a); vertices.Add(b); vertices.Add(c);
            vertices.Add(c); vertices.Add(d); vertices.Add(a);
            colors.Add(ca); colors.Add(cb); colors.Add(cc);
            colors.Add(cc); colors.Add(cd); colors.Add(ca);
        }

        // 0x70C220: nine radial rows, eight bands, sixteen angular segments.
        static void Rings(int tick, float beat, Color32 color,
            List<Vector3> vertices, List<Color32> colors)
        {
            Span<Vector3> points = stackalloc Vector3[9 * 17];
            Span<byte> alpha = stackalloc byte[9 * 17];
            float inverse = F(1f / beat);
            for (int row = 0; row < 9; row++)
            {
                uint state = unchecked((uint)(tick / 4 - row));
                float phase = F(F((float)state * 192000f) * inverse);
                int amplitude = Truncate(F(F(F(TableSin(phase) + 1) * .5f) * color.a));
                for (int segment = 0; segment < 17; segment++)
                {
                    points[row * 17 + segment] = Polar((tick & 3) + row * 4, (segment & 15) * 22.5f);
                    if (segment == 16) alpha[row * 17 + segment] = alpha[row * 17];
                    else
                    {
                        state = Random(state);
                        alpha[row * 17 + segment] = (byte)(((state >> 24) * amplitude) >> 8);
                    }
                }
            }
            alpha.Slice(0,17).Clear();
            for (int row = 0; row < 8; row++)
                for (int segment = 0; segment < 16; segment++)
                {
                    int a = row * 17 + segment, b = a + 1, c = b + 17, d = a + 17;
                    Color32 ca = color, cb = color, cc = color, cd = color;
                    ca.a = alpha[a]; cb.a = alpha[b]; cc.a = alpha[c]; cd.a = alpha[d];
                    Quad(points[a], points[b], points[c], points[d], ca, cb, cc, cd, vertices, colors);
                }
        }

        // 0x70BBB0: three moving rings and a center fan with opposing alpha.
        static void Pulse(float decay, Color32 color, List<Vector3> vertices, List<Color32> colors)
        {
            Color32 transparent = color, opaque = color;
            transparent.a = 0;
            opaque.a = (byte)Truncate(F(Sin(F(decay * 90)) * color.a));
            float offset = F(F(1 - decay) * 128);
            for (int ring = 0; ring < 4; ring++)
            {
                float inner = ring < 3 ? F(F(ring * 32 + offset) * 1.75f) : 256;
                float outer = ring < 3 ? F(inner + 14) : 0;
                for (int segment = 0; segment < 32; segment++)
                {
                    float a = segment * 11.25f, b = ((segment + 1) & 31) * 11.25f;
                    Quad(Polar(inner,a), Polar(inner,b), Polar(outer,b), Polar(outer,a),
                        transparent,transparent,opaque,opaque,vertices,colors);
                }
            }
        }

        // 0x70B4A0: deterministic opposing arc pairs, with a transparent inner edge.
        static void Arcs(int tick, float beat, Color32 color, List<Vector3> vertices, List<Color32> colors)
        {
            int phase = tick & 3, seed = tick / 4;
            float inverse = F(1f / beat);
            Color32 transparent = color;
            transparent.a = 0;
            for (int row = 0; row < 16; row++)
            {
                int step = seed - row;
                uint state = unchecked((uint)(step & ~7));
                for (int j = 0; j < (step & 7); j++) state = Random(state);
                int extent = Truncate(F((state >> 27) * TableSin(F(F((float)step * 192000) * inverse))));
                int lower = Math.Max(-4, 1 - extent), upper = Math.Min(4, extent);
                float inner = phase + row * 4, outer = F(inner + 4);
                for (int strip = lower; strip < upper; strip++)
                    for (int opposite = 0; opposite < 2; opposite++)
                    {
                        float angle = F(F(step * 11.25f + (strip & 15) * 22.5f) + opposite * 180f);
                        float sin = Sin(angle), cos = Sin(F(90 - angle));
                        float sx = F(sin * .4f), cx = F(cos * .4f);
                        Quad(new Vector3(F(F(cos * inner) + sx),F(F(sin * inner) - cx),0),
                            new Vector3(F(F(cos * inner) - sx),F(F(sin * inner) + cx),0),
                            new Vector3(F(F(cos * outer) - sx),F(F(sin * outer) + cx),0),
                            new Vector3(F(F(cos * outer) + sx),F(F(sin * outer) - cx),0),
                            transparent,transparent,color,color,vertices,colors);
                    }
            }
        }

        // 0x70AD90: thirty-two rays with four cross sections and three alpha bands.
        static void Rays(int tick, float decay, Color32 color, List<Vector3> vertices, List<Color32> colors)
        {
            uint state = unchecked((uint)tick);
            Span<Vector3> left = stackalloc Vector3[4];
            Span<Vector3> right = stackalloc Vector3[4];
            for (int ray = 0; ray < 32; ray++)
            {
                state = Random(state);
                int size = Truncate(F((state >> 24) * decay)) & ~15;
                float sin = Sin(ray * 11.25f), cos = Sin(F(90 - ray * 11.25f));
                for (int section = 0; section < 4; section++)
                {
                    float radius = section == 0 ? 60 : section == 1 ? 120 :
                        F(F(size * .625f) + (section == 2 ? 80 : 120));
                    float width = section == 0 ? 4.5f : section == 1 ? 9 :
                        F(F(size * .046875f) + (section == 2 ? 9 : 13.5f));
                    float sideX = F(sin * width), sideY = F(cos * width);
                    float centerX = section < 2 ? F(cos * radius) : F(F(cos * radius) * 1.5f);
                    float centerY = section < 2 ? F(sin * radius) : F(F(sin * radius) * 1.5f);
                    left[section] = new Vector3(F(centerX + sideX),F(centerY - sideY),0);
                    right[section] = new Vector3(F(centerX - sideX),F(centerY + sideY),0);
                }
                for (int section = 0; section < 3; section++)
                {
                    Color32 start = color, end = color;
                    if (section == 0) start.a = 0;
                    if (section == 2) end.a = 0;
                    Quad(left[section],right[section],right[section+1],left[section+1],
                        start,start,end,end,vertices,colors);
                }
            }
        }

        public void Update(Camera camera, double seconds)
        {
            // Vertices are clip-space; keep the culling bounds at the live camera.
            root.transform.position = camera.transform.position;
            float time = (float)(seconds * 1000);
            float beat = 500;
            for (int i = 0; i < tempos.Length && tempos[i].time <= (int)time; i++)
                if (tempos[i].bpm > 0) beat = 60000f / tempos[i].bpm;
            if (!Select(keys,time,beat,out int kind,out Color32 color))
            {
                SelectedKind = 0;
                renderer.enabled = false;
                return;
            }
            SelectedKind = kind;
            // Native selector 0 is alpha blending; kind 6 uses selector 1 (additive).
            material.SetInt("_DstBlend",kind == 6 ? (int)UnityEngine.Rendering.BlendMode.One :
                (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            Geometry(kind,time,kind == 4 || kind == 5 || kind == 7 ? StageColorBackground.BeatDecay(tempos,seconds) : beat,
                color,vertices,colors,StageColorBackground.BeatDecay(tempos,seconds));
            renderer.enabled = vertices.Count > 0;
            if (!renderer.enabled) return;
            float aspect = (float)Mathf.Max(1, camera.pixelWidth) / Mathf.Max(1, camera.pixelHeight);
            float coverage = ViewportCoverage(kind, aspect);
            float scale = (kind == 1 ? 12.5f : kind == 2 ? 25 : 1) * coverage;
            float horizontalUnits = 640 * aspect;
            float angle = F(time * .00017453292093705386f);
            float sin = kind == 5 ? Mathf.Sin(angle) : 0, cos = kind == 5 ? Mathf.Cos(angle) : 1;
            Vector2 direction = kind == 3 ? TrackDirection(time,beat,endMilliseconds,track,
                camera.worldToCameraMatrix) : Vector2.zero;
            for (int i = 0; i < vertices.Count; i++)
            {
                if (kind == 3)
                {
                    Vector3 point = DirectionalPoint(vertices[i], direction) * coverage;
                    vertices[i] = new Vector3(point.x / horizontalUnits, -point.y / 640, 0);
                    continue;
                }
                Vector3 p = vertices[i] * scale;
                vertices[i] = new Vector3((cos * p.x - sin * p.y) / horizontalUnits,
                    -(sin * p.x + cos * p.y) / 640, 0);
            }
            indices.Clear();
            for (int i = 0; i < vertices.Count; i++) indices.Add(i);
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices,0);
            mesh.bounds = new Bounds(Vector3.zero,Vector3.one * 100000);
        }

        internal static float ViewportCoverage(int kind, float aspect)
        {
            // The native background layers were authored for a 720x1280 viewport.
            // Cover a wider viewport by its diagonal, preserving circular geometry
            // and the angular spacing of rays rather than stretching their X axis.
            if (kind == 4 || kind == 7 || kind == 0) return 1;
            const float referenceAspect = 720f / 1280f;
            float liveAspect = Mathf.Max(.001f, aspect);
            // Rays are a compact burst. Preserve their horizontal reach as
            // the viewport widens, using the same scale on both axes.
            if (kind == 5) return Mathf.Max(1, liveAspect / referenceAspect);
            return Mathf.Max(1, Mathf.Sqrt((1 + liveAspect * liveAspect) /
                (1 + referenceAspect * referenceAspect)));
        }

        public void Dispose()
        {
            if (root) { root.SetActive(false); UnityEngine.Object.DestroyImmediate(root); }
            if (mesh) UnityEngine.Object.DestroyImmediate(mesh);
            if (material) UnityEngine.Object.DestroyImmediate(material);
        }
    }
}
