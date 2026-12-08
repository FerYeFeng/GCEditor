using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace GCEditor.Native
{
    sealed class StageReader
    {
        readonly byte[] data;
        public int Position { get; private set; }
        public StageReader(byte[] data, int offset = 0) { this.data = data; Position = offset; }
        public byte Byte() { if (Position >= data.Length) throw new EndOfStreamException(); return data[Position++]; }
        public int Int() => Byte() << 24 | Byte() << 16 | Byte() << 8 | Byte();
        public float Float() => BitConverter.Int32BitsToSingle(Int());
        public Vector3 Vector() => new Vector3(Float(), Float(), Float());
        public string String()
        {
            int count = Byte();
            if (count > data.Length - Position) throw new EndOfStreamException();
            string value = Encoding.UTF8.GetString(data, Position, count);
            Position += count;
            return value;
        }
        public void Skip(int bytes) { if (bytes < 0 || bytes > data.Length - Position) throw new EndOfStreamException(); Position += bytes; }
        public int Count(int stride)
        {
            int count = Int();
            if (count < 0 || count > (data.Length - Position) / stride)
                throw new InvalidDataException("Invalid stage table count.");
            return count;
        }
    }

    sealed partial class StageBackground : IDisposable
    {
        struct Key<T>
        {
            public int Time;
            public bool Loop, Interpolate;
            public T Value;
        }

        sealed class Prop
        {
            public Transform Transform;
            public MeshRenderer Renderer;
            public Material[] OpaqueSurfaces, TransparentSurfaces;
            public bool UsingTransparentSurfaces;
            public Prop Parent;
            public int Index;
            public int Model;
            public int SceneIndex;
            public bool Wireframe, Modulate, IgnoreEndFade;
            public Color InitialColor;
            public Vector3 BoneRotation;
            public Key<Color>[] Colors;
            public Vector3 Position, Scale, Rotation;
            public Key<bool>[] Visibility;
            public Key<Vector3>[][] Motion;
            public TransformPose Pose, ParentPose;
            public Color LastTint;
            public bool HasTint, HasVisibility, LastVisible;
        }

        struct TransformPose
        {
            bool initialized;
            Vector3 position, scale;
            Quaternion rotation;

            public void Apply(Transform target, Vector3 nextPosition, Vector3 nextScale, Quaternion nextRotation)
            {
                if (!initialized || !position.Equals(nextPosition)) target.localPosition = nextPosition;
                if (!initialized || !scale.Equals(nextScale)) target.localScale = nextScale;
                if (!initialized || !rotation.Equals(nextRotation)) target.localRotation = nextRotation;
                position = nextPosition; scale = nextScale; rotation = nextRotation;
                initialized = true;
            }
        }

        readonly GameObject root = new GameObject("Original stage models");
        readonly List<Prop> props = new List<Prop>();
        readonly Dictionary<int, Mesh> meshes = new Dictionary<int, Mesh>();
        readonly Dictionary<int, Material[]> textureBindings = new Dictionary<int, Material[]>();
        readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();
        readonly Dictionary<string, Material> texturedMaterials = new Dictionary<string, Material>();
        readonly Material material;
        readonly Material transparentMaterial;
        readonly Material additiveMaterial;
        readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
        readonly (int time, int bpm)[] tempos;
        readonly double endMilliseconds;
        public int ModelCount { get; private set; }
        internal GameObject Root => root;
        internal Transform PropTransform(int index) => index >= 0 && index < props.Count ? props[index].Transform : null;
        internal IEnumerable<MeshRenderer> SelectionRenderers(int index)
        {
            foreach(var prop in props)
            {
                if(!prop.Renderer)continue;
                for(var ancestor=prop;ancestor!=null;ancestor=ancestor.Parent)
                    if(ancestor.Index==index){yield return prop.Renderer;break;}
            }
        }
        internal int PropIndex(GameObject instance)
        {
            for(int i=0;i<props.Count;i++)
                if(instance==props[i].Transform.gameObject)return i;
            return -1;
        }

        readonly WindowsArchive windowsModels;
        readonly string[] fallbackModelDirectories;
        readonly string[] sceneNames;
        readonly string[] modelNames;
        bool hadEditorFilter;
        readonly IDictionary<string,byte[]> importedAssets;
        readonly string modelDirectory;

        public StageBackground(Chart chart, string modelDirectory,
            WindowsArchive windowsModels = null, string[] fallbackModelDirectories = null,
            IDictionary<string,byte[]> importedAssets = null)
        {
            this.modelDirectory=modelDirectory;
            this.importedAssets=importedAssets;
            modelNames=(string[])chart.StageModels.Clone();
            this.windowsModels = windowsModels;
            this.fallbackModelDirectories = fallbackModelDirectories;
            tempos = StageColorBackground.ReadTempos(chart);
            var chartHeader = new StageReader(chart.Data);
            endMilliseconds = new StageReader(chart.Data, chartHeader.Int() + 8).Float() * 1000.0;
            root.transform.localScale = new Vector3(1, 1, -1);
            Shader opaqueShader = Shader.Find("GrooveCoaster/Stage Vertex Color");
            Shader transparentShader = Shader.Find("GrooveCoaster/Stage Vertex Color Transparent");
            Shader additiveShader = Shader.Find("GrooveCoaster/Stage Vertex Color Additive");
            if (!opaqueShader || !transparentShader || !additiveShader)
                throw new InvalidDataException("Stage shaders are not imported yet.");
            material = new Material(opaqueShader);
            transparentMaterial = new Material(transparentShader);
            additiveMaterial = new Material(additiveShader);
            try
            {
                var reader = new StageReader(chart.Data, chart.StageEventsOffset);
                int sceneCount = reader.Count(1);
                sceneNames = new string[sceneCount];
                for (int i = 0; i < sceneCount; i++) sceneNames[i] = reader.String();
                int propCount = reader.Count(95);
                for (int i = 0; i < propCount; i++)
                {
                    int model = reader.Int();
                    int scene = reader.Int();
                    var blendByte = reader.Byte();
                    var depthByte = reader.Byte();
                    var effectByte = reader.Byte();
                    var prop = new Prop { Position = reader.Vector(), Scale = reader.Vector(), Rotation = reader.Vector() };
                    prop.SceneIndex = scene;
                    prop.Wireframe = blendByte != 0;
                    prop.Modulate = depthByte != 0;
                    prop.IgnoreEndFade = effectByte != 0;
                    prop.InitialColor = new Color(reader.Float(), reader.Float(), reader.Float(), reader.Float());
                    prop.BoneRotation = reader.Vector();
                    prop.Visibility = new Key<bool>[reader.Count(7)];
                    for (int j = 0; j < prop.Visibility.Length; j++)
                    {
                        int time = reader.Int();
                        bool loop = reader.Byte() != 0, interpolate = reader.Byte() != 0;
                        prop.Visibility[j] = new Key<bool> { Time = time, Loop = loop,
                            Interpolate = interpolate, Value = reader.Byte() != 0 };
                    }
                    prop.Motion = new Key<Vector3>[3][];
                    for (int j = 0; j < prop.Motion.Length; j++)
                    {
                        var frames = new Key<Vector3>[reader.Count(18)];
                        for (int k = 0; k < frames.Length; k++)
                        {
                            int time = reader.Int();
                            bool loop = reader.Byte() != 0, interpolate = reader.Byte() != 0;
                            frames[k] = new Key<Vector3> { Time = time, Loop = loop,
                                Interpolate = interpolate, Value = reader.Vector() };
                        }
                        prop.Motion[j] = frames;
                    }
                    prop.Colors = new Key<Color>[reader.Count(10)];
                    for (int j = 0; j < prop.Colors.Length; j++)
                    {
                        int time = reader.Int();
                        bool loop = reader.Byte() != 0, interpolate = reader.Byte() != 0;
                        prop.Colors[j] = new Key<Color> { Time = time, Loop = loop,
                            Interpolate = interpolate,
                            Value = new Color32(reader.Byte(), reader.Byte(), reader.Byte(), reader.Byte()) };
                    }
                    var instance = new GameObject(model >= 0 && model < chart.StageModels.Length
                        ? chart.StageModels[model] : "Stage animation group " + i);
                    instance.transform.SetParent(root.transform, false);
                    prop.Transform = instance.transform;
                    prop.Index=i;
                    prop.Model=model;
                    props.Add(prop);
                    if (model < 0 || model >= chart.StageModels.Length) continue;
                    int meshKey = model * 2 + (prop.Wireframe ? 1 : 0);
                    if (!meshes.TryGetValue(meshKey, out Mesh mesh))
                    {
                        string name = chart.StageModels[model];
                        if (name != Path.GetFileName(name)) continue;
                        string[] bindings = null;
                        try
                        {
                            mesh = ReadModelData(ReadResource(modelDirectory, name + ".tumo"),
                                prop.Wireframe, out bindings);
                            if (mesh) ExpandWireModel(mesh);
                        }
                        catch (Exception error) when (error is IOException || error is InvalidDataException ||
                            error is UnauthorizedAccessException)
                        {
                            Debug.LogWarning("Stage model " + name + ": " + error.Message);
                            mesh = null;
                        }
                        meshes.Add(meshKey, mesh);
                        if (mesh)
                        {
                            var surfaces = new Material[bindings.Length];
                            for (int surface = 0; surface < bindings.Length; surface++)
                            {
                                if (bindings[surface] == null) continue;
                                surfaces[surface] = LoadTexturedMaterial(bindings[surface], modelDirectory);
                                if (!surfaces[surface])
                                    mesh.SetIndices(Array.Empty<int>(), mesh.GetTopology(surface), surface, false);
                            }
                            textureBindings.Add(meshKey, surfaces);
                        }
                    }
                    if (!mesh) continue;
                    instance.AddComponent<MeshFilter>().sharedMesh = mesh;
                    prop.Renderer = instance.AddComponent<MeshRenderer>();
                    prop.OpaqueSurfaces = new Material[mesh.subMeshCount];
                    prop.TransparentSurfaces = new Material[mesh.subMeshCount];
                    var surfaceTextures = textureBindings[meshKey];
                    for (int surface = 0; surface < mesh.subMeshCount; surface++)
                    {
                        Material textured = surfaceTextures[surface];
                        prop.OpaqueSurfaces[surface] = textured ? textured : material;
                        prop.TransparentSurfaces[surface] = textured ? textured : transparentMaterial;
                    }
                    prop.Renderer.sharedMaterials = prop.OpaqueSurfaces;
                    ModelCount++;
                }
                ReadParents(chart);
            }
            catch { Dispose(); throw; }
        }

        void ReadParents(Chart chart)
        {
            // Windows 0x6f37eb: version >= 0x29cf adds signed-short parent
            // indices in the third table of the chart's trailing directory.
            if (chart.HeaderSize < 52) return;
            var header = new StageReader(chart.Data, 44);
            int directory = header.Int(), version = header.Int();
            if (version < 0x29cf || directory == 0) return;
            if (directory < 52 || directory > chart.Data.Length - 12)
                throw new InvalidDataException("Invalid stage extension directory.");
            var table = new StageReader(chart.Data, directory + 8);
            int offset = table.Int();
            if (offset < 0 || offset > chart.Data.Length - directory - 4)
                throw new InvalidDataException("Invalid stage parent table offset.");
            table = new StageReader(chart.Data, directory + offset);
            int count = table.Int();
            // 0x6f381e skips stale extension tables when their object count
            // differs. Six installed Windows charts retain such older tables.
            if (count != props.Count) return;
            if (count < 0 || count > (chart.Data.Length - table.Position) / 2)
                throw new InvalidDataException("Truncated stage parent table.");
            for (int i = 0; i < count; i++)
            {
                int parent = unchecked((short)(table.Byte() << 8 | table.Byte()));
                if (parent < 0) continue;
                if (parent >= count || parent == i)
                    throw new InvalidDataException("Invalid stage parent index.");
                props[i].Parent = props[parent];
            }
            foreach (var prop in props)
            {
                int depth = 0;
                for (var ancestor = prop.Parent; ancestor != null; ancestor = ancestor.Parent)
                    if (++depth >= count)
                        throw new InvalidDataException("Cyclic stage parent references.");
            }
            // The native draw path composes the immediate parent's authored
            // matrix once. Keep that matrix on a separate anchor, so visibility
            // and any further parent relationship do not propagate implicitly.
            foreach (var prop in props)
            {
                if (prop.Parent == null || !prop.Renderer) continue;
                var anchor = new GameObject("Stage parent transform");
                anchor.transform.SetParent(root.transform, false);
                prop.Transform.SetParent(anchor.transform, false);
            }
        }

        static Mesh ReadModel(byte[] data)
            => ReadModelGeometry(data, false);

        static Mesh ReadModelGeometry(byte[] data, bool wireframe)
            => ReadModelData(data, wireframe, out _);

        internal static void ExpandWireModel(Mesh source)
        {
            bool hasLines = false, hasFaces = false;
            for (int surface = 0; surface < source.subMeshCount; surface++)
            {
                if (source.GetTopology(surface) == MeshTopology.Lines) hasLines = true;
                else hasFaces = true;
            }
            if (!hasLines) return;

            Vector3[] sourceVertices = source.vertices;
            Color32[] sourceColors = source.colors32;
            var positions = new List<Vector3>();
            var colors = new List<Color32>();
            var uv = new List<Vector2>();
            var oppositeEndpoints = new List<Vector4>();
            var surfaces = new int[source.subMeshCount][];
            var topologies = new MeshTopology[surfaces.Length];
            if (hasFaces)
            {
                // Keep face indices and UVs intact; only append vertices for thick lines.
                positions.AddRange(sourceVertices);
                source.GetUVs(0, uv);
                for (int i = 0; i < sourceVertices.Length; i++)
                {
                    colors.Add(sourceColors.Length > 0 ? sourceColors[i] : new Color32(255, 255, 255, 255));
                    oppositeEndpoints.Add(Vector4.zero);
                }
            }
            bool hasUv = uv.Count == positions.Count && uv.Count > 0;
            void Corner(int vertex, Vector3 opposite, float side)
            {
                positions.Add(sourceVertices[vertex]);
                colors.Add(sourceColors.Length > 0 ? sourceColors[vertex] : new Color32(255, 255, 255, 255));
                if (hasUv) uv.Add(uv[vertex]);
                oppositeEndpoints.Add(new Vector4(opposite.x, opposite.y, opposite.z, side));
            }
            int faceVertexCount = positions.Count;
            for (int submesh = 0; submesh < source.subMeshCount; submesh++)
            {
                var lines = source.GetIndices(submesh);
                var topology = source.GetTopology(submesh);
                if (topology != MeshTopology.Lines)
                {
                    topologies[submesh] = topology;
                    surfaces[submesh] = lines;
                    continue;
                }
                topologies[submesh] = MeshTopology.Triangles;
                var indices = new List<int>();
                for (int i = 0; i + 1 < lines.Length; i += 2)
                {
                    int from = lines[i], to = lines[i + 1];
                    if (sourceVertices[from].Equals(sourceVertices[to])) continue;
                    int first = positions.Count;
                    Corner(from, sourceVertices[to], -2);
                    Corner(from, sourceVertices[to], 2);
                    Corner(to, sourceVertices[from], -2);
                    Corner(to, sourceVertices[from], 2);
                    indices.Add(first); indices.Add(first + 1); indices.Add(first + 2);
                    indices.Add(first); indices.Add(first + 2); indices.Add(first + 3);
                }
                surfaces[submesh] = indices.ToArray();
            }
            if (positions.Count == faceVertexCount) return;
            source.Clear(false);
            source.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            source.SetVertices(positions);
            source.SetColors(colors);
            if (hasUv) source.SetUVs(0, uv);
            source.SetUVs(1, oppositeEndpoints);
            source.subMeshCount = surfaces.Length;
            for (int i = 0; i < surfaces.Length; i++) source.SetIndices(surfaces[i], topologies[i], i, false);
            source.RecalculateBounds();
        }

        string FindSwitchResource(string modelDirectory, string name)
        {
            string path = Path.Combine(modelDirectory, name);
            if (File.Exists(path)) return path;
            foreach (string directory in fallbackModelDirectories ?? Array.Empty<string>())
            {
                path = Path.Combine(directory, name);
                if (File.Exists(path)) return path;
            }
            return null;
        }

        byte[] ReadResource(string modelDirectory, string name)
        {
            if (name != Path.GetFileName(name))
                throw new InvalidDataException("Invalid stage resource name.");
            if(importedAssets!=null&&importedAssets.TryGetValue(name,out var imported))return imported;
            string switchPath = FindSwitchResource(modelDirectory, name);
            if (switchPath != null) return File.ReadAllBytes(switchPath);
            if (windowsModels != null &&
                windowsModels.TryGet(name, out byte[] bytes))
                return bytes;
            if (fallbackModelDirectories != null)
                throw new FileNotFoundException("Switch stage resource was not found.", name);
            return File.ReadAllBytes(Path.Combine(modelDirectory, name));
        }

        Material LoadTexturedMaterial(string name, string modelDirectory)
        {
            if (texturedMaterials.TryGetValue(name, out Material surface)) return surface;
            try
            {
                if (name != Path.GetFileName(name)) throw new InvalidDataException("Invalid stage texture name.");
                string switchPath = FindSwitchResource(modelDirectory, name + ".bntx");
                bool importedSwitch=importedAssets!=null&&importedAssets.TryGetValue(name+".bntx",out _);
                Texture2D texture;
                if(importedAssets!=null&&importedAssets.TryGetValue(name+".png",out var png))
                {
                    texture=new Texture2D(2,2,TextureFormat.RGBA32,false);
                    if(!texture.LoadImage(png)){DestroyResource(texture);throw new InvalidDataException("图片解码失败");}
                    texture.wrapMode=TextureWrapMode.Clamp;
                }
                else texture = importedSwitch||switchPath != null
                    ? SwitchStageTexture.Decode(importedSwitch?importedAssets[name+".bntx"]:File.ReadAllBytes(switchPath))
                    : WindowsEffectCatalog.DecodeAtx(ReadResource(modelDirectory, name + ".atx"));
                texture.name = name;
                textures.Add(name, texture);
                surface = new Material(transparentMaterial) { name = name, mainTexture = texture };
                // BNTX retains top-down rows, unlike the decoded ATX texture.
                if (importedSwitch||switchPath != null)
                {
                    surface.mainTextureScale = new Vector2(1, -1);
                    surface.mainTextureOffset = new Vector2(0, 1);
                }
            }
            catch (Exception error) when (error is IOException || error is InvalidDataException ||
                error is UnauthorizedAccessException || error is OverflowException)
            {
                Debug.LogWarning("Stage texture " + name + ": " + error.Message);
            }
            texturedMaterials.Add(name, surface);
            return surface;
        }

        internal static string[] ModelTextureNames(byte[] data)
            =>ScanModelTextureNames(data,null);
        internal static byte[] RenameModelTextures(byte[] data,IDictionary<string,string> replacements)
        {
            var ranges=new List<(int start,int length,string value)>();
            ScanModelTextureNames(data,ranges);
            using(var stream=new MemoryStream())
            {
                int cursor=0;
                foreach(var range in ranges)
                {
                    stream.Write(data,cursor,range.start-cursor);
                    string value=replacements.TryGetValue(range.value,out var replacement)?replacement:range.value;
                    byte[] text=Encoding.UTF8.GetBytes(value);
                    if(text.Length>255)throw new InvalidDataException("模型贴图名过长");
                    stream.WriteByte((byte)text.Length);stream.Write(text,0,text.Length);
                    cursor=range.start+range.length;
                }
                stream.Write(data,cursor,data.Length-cursor);
                return stream.ToArray();
            }
        }
        static string[] ScanModelTextureNames(byte[] data,List<(int start,int length,string value)> ranges)
        {
            var reader=new StageReader(data);var names=new HashSet<string>();
            int groups=reader.Count(12);
            for(int group=0;group<groups;group++)
            {
                int textures=reader.Count(1);
                for(int i=0;i<textures;i++)
                {
                    int start=reader.Position;string name=reader.String();
                    ranges?.Add((start,reader.Position-start,name));
                    if(string.IsNullOrWhiteSpace(name)||name!=Path.GetFileName(name))throw new InvalidDataException("模型贴图名无效");
                    names.Add(name);
                }
                int vertices=reader.Count(12);reader.Skip(vertices*12);reader.Skip(32);
                int batches=reader.Count(16);
                for(int batch=0;batch<batches;batch++)
                {
                    int draw=reader.Int(),texture=reader.Int(),rendered=reader.Int();
                    if(draw<0||draw>1||texture< -1||texture>=textures||rendered<0)throw new InvalidDataException("模型面数据无效");
                    int faces=reader.Count(4);
                    for(int face=0;face<faces;face++)
                    {
                        int count=reader.Count(12);
                        for(int v=0;v<count;v++)
                        {
                            int index=reader.Int();
                            if(index<0||index>=vertices)throw new InvalidDataException("模型顶点索引越界");
                            reader.Skip(8);
                        }
                    }
                }
                int edges=reader.Count(8);reader.Skip(edges*8);
                int bones=reader.Count(61);
                for(int bone=0;bone<bones;bone++)
                {
                    reader.String();reader.Int();int children=reader.Count(4);reader.Skip(children*4);
                    int weights=reader.Count(8);reader.Skip(weights*8);reader.Skip(48);
                }
            }
            if(reader.Position!=data.Length)throw new InvalidDataException("模型尾部数据无效");
            return new List<string>(names).ToArray();
        }
        static Mesh ReadModelData(byte[] data, bool wireframe, out string[] textureNames)
        {
            var reader = new StageReader(data);
            int groups = reader.Count(12);
            var vertices = new List<Vector3>();
            var colors = new List<Color32>();
            var uvs = new List<Vector2>();
            var surfaces = new List<int[]>();
            var topologies = new List<MeshTopology>();
            var bindings = new List<string>();
            var edges = new List<int>();
            for (int group = 0; group < groups; group++)
            {
                int textureCount = reader.Count(1);
                var groupTextures = new string[textureCount];
                for (int i = 0; i < textureCount; i++) groupTextures[i] = reader.String();
                int count = reader.Count(12);
                var positions = new Vector3[count];
                for (int i = 0; i < count; i++)
                    positions[i] = reader.Vector();
                reader.Skip(32);
                int batches = reader.Count(16);
                for (int batch = 0; batch < batches; batch++)
                {
                    int drawType = reader.Int();
                    int textureIndex = reader.Int();
                    int renderedVertices = reader.Int();
                    if (drawType < 0 || drawType > 1 || renderedVertices < 0 ||
                        textureIndex < -1 || textureIndex >= textureCount)
                        throw new InvalidDataException("Invalid model draw batch.");
                    var triangles = new List<int>();
                    var lines = new List<int>();
                    int faces = reader.Count(4);
                    for (int i = 0; i < faces; i++)
                    {
                        var indices = new int[reader.Count(12)];
                        for (int j = 0; j < indices.Length; j++)
                        {
                            int vertex = reader.Int();
                            if (vertex < 0 || vertex >= count) throw new InvalidDataException("Invalid model vertex index.");
                            indices[j] = vertices.Count;
                            vertices.Add(positions[vertex]);
                            float u = reader.Float(), v = reader.Float();
                            uvs.Add(new Vector2(u, textureIndex >= 0 ? 1 - v : v));
                            colors.Add(Color.white);
                        }
                        if (!wireframe && indices.Length == 2)
                            lines.AddRange(indices);
                        for (int j = 1; !wireframe && j + 1 < indices.Length; j++)
                        {
                            triangles.Add(indices[0]); triangles.Add(indices[j + 1]); triangles.Add(indices[j]);
                        }
                    }
                    string textureName = textureIndex < 0 ? null : groupTextures[textureIndex];
                    if (triangles.Count > 0)
                    {
                        surfaces.Add(triangles.ToArray());
                        topologies.Add(MeshTopology.Triangles);
                        bindings.Add(textureName);
                    }
                    if (lines.Count > 0)
                    {
                        surfaces.Add(lines.ToArray());
                        topologies.Add(MeshTopology.Lines);
                        bindings.Add(null);
                    }
                }
                int edgeStart = vertices.Count;
                if (wireframe)
                    for (int i = 0; i < count; i++)
                    {
                        vertices.Add(positions[i]);
                        colors.Add(Color.white);
                        uvs.Add(Vector2.zero);
                    }
                int edgeCount = reader.Count(8);
                for (int edge = 0; edge < edgeCount; edge++)
                {
                    int a = reader.Int(), b = reader.Int();
                    if (a < 0 || a >= count || b < 0 || b >= count)
                        throw new InvalidDataException("Invalid model edge index.");
                    if (wireframe)
                    {
                        edges.Add(edgeStart + a);
                        edges.Add(edgeStart + b);
                    }
                }
                // 0x7199ac: this is a bone table, not vertex colors.
                int boneCount = reader.Count(61);
                for (int bone = 0; bone < boneCount; bone++)
                {
                    reader.String();
                    reader.Int();
                    int children = reader.Count(4);
                    reader.Skip(children * 4);
                    int weights = reader.Count(8);
                    reader.Skip(weights * 8);
                    reader.Skip(12 * 4);
                }
            }
            if (edges.Count > 0)
            {
                surfaces.Add(edges.ToArray());
                topologies.Add(MeshTopology.Lines);
                bindings.Add(null);
            }
            if (reader.Position != data.Length)
                throw new InvalidDataException("Unconsumed model data.");
            textureNames = bindings.ToArray();
            if (surfaces.Count == 0) return null;
            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = surfaces.Count;
            for (int i = 0; i < surfaces.Count; i++)
                mesh.SetIndices(surfaces[i], topologies[i], i);
            if (!topologies.Contains(MeshTopology.Lines)) mesh.RecalculateNormals();
            return mesh;
        }

        // Windows 0x6ed7e0: adjacent loop markers delimit a repeating interval;
        // interpolation is enabled by the current key, not the destination.
        static int Locate<T>(Key<T>[] frames, ref double time, out float amount)
        {
            time = Math.Truncate(time);
            amount = 0;
            int index = frames.Length - 1;
            while (index >= 0 && frames[index].Time > time) index--;
            if (index > 0 && frames[index].Loop && frames[index - 1].Loop)
            {
                int end = index, start = index;
                while (end + 1 < frames.Length && frames[end + 1].Loop) end++;
                while (start > 0 && frames[start - 1].Loop) start--;
                int duration = frames[end].Time - frames[start].Time;
                if (duration > 0)
                    time = frames[start].Time + (time - frames[start].Time) % duration;
                index = frames.Length - 1;
                while (index >= 0 && frames[index].Time > time) index--;
            }
            if (index >= 0 && index + 1 < frames.Length && frames[index].Interpolate)
            {
                int duration = frames[index + 1].Time - frames[index].Time;
                if (duration > 0) amount = (float)((time - frames[index].Time) / duration);
            }
            return index;
        }

        static Vector3 Sample(Key<Vector3>[] frames, double time, Vector3 initial)
        {
            int index = Locate(frames, ref time, out float amount);
            if (index < 0) return initial;
            return amount > 0 ? Vector3.LerpUnclamped(frames[index].Value, frames[index + 1].Value, amount)
                : frames[index].Value;
        }

        static Color SampleColor(Key<Color>[] frames, double time, Color initial)
        {
            int index = Locate(frames, ref time, out float amount);
            if (index < 0) return initial;
            return amount > 0 ? Color.LerpUnclamped(frames[index].Value, frames[index + 1].Value, amount)
                : frames[index].Value;
        }

        // 0x701d20 -> 0x7143a0: authored X is yaw, authored Y is
        // negative pitch, followed by roll. The native matrix uses row vectors.
        internal static Quaternion NativeRotation(Vector3 angles)
        {
            float a = -angles.y * Mathf.Deg2Rad * 0.5f;
            float b = angles.x * Mathf.Deg2Rad * 0.5f;
            float c = angles.z * Mathf.Deg2Rad * 0.5f;
            float sa = Mathf.Sin(a), ca = Mathf.Cos(a);
            float sb = Mathf.Sin(b), cb = Mathf.Cos(b);
            float sc = Mathf.Sin(c), cc = Mathf.Cos(c);
            return new Quaternion(sc * ca * sb + sa * cc * cb,
                cc * ca * sb - sc * sa * cb,
                sc * ca * cb - sa * cc * sb,
                sc * sa * sb + cc * ca * cb);
        }

        static Vector3 NativeScale(Vector3 initial, Vector3 animated)
        {
            // The native helper skips the initial scale matrix when all
            // three authored components are exactly zero.
            if (initial.x == 0 && initial.y == 0 && initial.z == 0) initial = Vector3.one;
            return Vector3.Scale(initial, animated);
        }

        static Color ModulateColor(Color tint, float pulse)
        {
            var rgb = new Color32(
                (byte)Mathf.Clamp((int)(tint.r * 255f), 0, 255),
                (byte)Mathf.Clamp((int)(tint.g * 255f), 0, 255),
                (byte)Mathf.Clamp((int)(tint.b * 255f), 0, 255), 255);
            Color result = StageColorBackground.ModulateHsv(rgb, pulse * 0.4f + 0.6f,
                (pulse + 1) * 0.5f);
            result.a = tint.a;
            return result;
        }

        static float EndFade(double time, double end)
            => Mathf.Clamp01(1 - (float)Math.Max(0, time - end) * 0.01f);

        internal bool RefreshDocument(StageDocument scene)
        {
            if(scene.Props.Count!=props.Count||scene.Models.Count!=modelNames.Length||scene.Scenes.Count!=sceneNames.Length)return false;
            for(int i=0;i<modelNames.Length;i++)if(scene.Models[i]!=modelNames[i])return false;
            for(int i=0;i<sceneNames.Length;i++)if(scene.Scenes[i]!=sceneNames[i])return false;
            for(int i=0;i<props.Count;i++)
            {
                var source=scene.Props[i];var target=props[i];
                if(source.Model!=target.Model||source.Parent!=(target.Parent?.Index??-1)||(source.Header[8]!=0)!=target.Wireframe)return false;
            }
            for(int i=0;i<props.Count;i++)
            {
                var source=scene.Props[i];var target=props[i];
                target.Position=source.Vector(11);target.Scale=source.Vector(23);target.Rotation=source.Vector(35);
                target.SceneIndex=source.Scene;target.InitialColor=source.Color;target.BoneRotation=source.Vector(63);
                target.Modulate=source.Header[9]!=0;target.IgnoreEndFade=source.Header[10]!=0;
                target.Visibility=ReadEditorKeys(source.Keys[0],b=>b[6]!=0);
                target.Colors=ReadEditorKeys(source.Keys[4],b=>(Color)new Color32(b[6],b[7],b[8],b[9]));
                for(int channel=0;channel<3;channel++)
                    target.Motion[channel]=ReadEditorKeys(source.Keys[channel+1],
                        b=>new Vector3(ChartDocument.F(b,6),ChartDocument.F(b,10),ChartDocument.F(b,14)));
            }
            return true;
        }
        static Key<T>[] ReadEditorKeys<T>(List<byte[]> bytes,Func<byte[],T> read)
        {
            var result=new Key<T>[bytes.Count];
            for(int i=0;i<result.Length;i++)
            {
                byte[] b=bytes[i];
                result[i]=new Key<T>{Time=ChartDocument.I(b,0),Loop=b[4]!=0,Interpolate=b[5]!=0,Value=read(b)};
            }
            return result;
        }
        internal void SetEditorVisibility(ISet<int> hidden,ISet<int> isolated)
        {
            bool filtering=hidden!=null&&hidden.Count>0||isolated!=null&&isolated.Count>0;
            if(!filtering&&!hadEditorFilter)return;
            hadEditorFilter=filtering;
            foreach(var prop in props)
            {
                if(!prop.Renderer)continue;
                bool hide=false,include=isolated==null||isolated.Count==0;
                for(var ancestor=prop;ancestor!=null;ancestor=ancestor.Parent)
                {
                    if(hidden!=null&&hidden.Contains(ancestor.Index))hide=true;
                    if(isolated!=null&&isolated.Contains(ancestor.Index))include=true;
                }
                bool value=hide||!include;
                if(prop.Renderer.forceRenderingOff!=value)prop.Renderer.forceRenderingOff=value;
            }
        }
        internal static double PreviewSeconds(int index,double songSeconds,double? animationSeconds,ISet<int> selection)
            =>animationSeconds??songSeconds;
        public void Update(double seconds,double? animationSeconds=null,ISet<int> selection=null,float brightness=1)
        {
            foreach (var prop in props)
            {
                double sampleSeconds=PreviewSeconds(prop.Index,seconds,animationSeconds,selection);
                double time=sampleSeconds*1000;
                float pulse=StageColorBackground.BeatPulse(tempos,sampleSeconds);
                float endFade=EndFade(time,endMilliseconds);
                prop.Pose.Apply(prop.Transform, prop.Position + Sample(prop.Motion[0], time, Vector3.zero),
                    NativeScale(prop.Scale, Sample(prop.Motion[1], time, Vector3.one)),
                    NativeRotation(prop.Rotation) * NativeRotation(Sample(prop.Motion[2], time, Vector3.zero)));
                if (prop.Parent != null && prop.Renderer)
                {
                    var parent = prop.Parent;
                    var anchor = prop.Transform.parent;
                    double parentTime=PreviewSeconds(parent.Index,seconds,animationSeconds,selection)*1000;
                    prop.ParentPose.Apply(anchor, parent.Position + Sample(parent.Motion[0], parentTime, Vector3.zero),
                        NativeScale(parent.Scale, Sample(parent.Motion[1], parentTime, Vector3.one)),
                        NativeRotation(parent.Rotation) * NativeRotation(Sample(parent.Motion[2], parentTime, Vector3.zero)));
                }
                if (!prop.Renderer) continue;
                double visibilityTime = time;
                int keyIndex = Locate(prop.Visibility, ref visibilityTime, out _);
                float visibility = keyIndex < 0 || prop.Visibility[keyIndex].Value ? 1 : 0;
                int next = keyIndex + 1;
                if (keyIndex >= 0 && next < prop.Visibility.Length && prop.Visibility[next].Interpolate &&
                    prop.Visibility[next].Value != (visibility > 0))
                {
                    float fade = Mathf.Clamp01((float)((prop.Visibility[next].Time - visibilityTime) / 250));
                    visibility = prop.Visibility[next].Value ? 1 - fade : fade;
                }
                Color tint = SampleColor(prop.Colors, time, prop.InitialColor);
                if (prop.Parent != null)
                    tint *= SampleColor(prop.Parent.Colors, PreviewSeconds(prop.Parent.Index,seconds,animationSeconds,selection)*1000, prop.Parent.InitialColor);
                tint.a *= visibility;
                if (!prop.IgnoreEndFade) tint.a *= endFade;
                if (prop.Modulate) tint = ModulateColor(tint, pulse);
                tint=ViewportFocus.Dim(tint,brightness);
                bool visible = tint.a > 0;
                if (!prop.HasVisibility || prop.LastVisible != visible)
                {
                    prop.Renderer.enabled = visible;
                    prop.LastVisible = visible;
                    prop.HasVisibility = true;
                }
                if (!visible) continue;
                bool transparent = tint.a < 0.999f;
                if (prop.UsingTransparentSurfaces != transparent)
                {
                    prop.Renderer.sharedMaterials = transparent
                        ? prop.TransparentSurfaces : prop.OpaqueSurfaces;
                    prop.UsingTransparentSurfaces = transparent;
                }
                if (!prop.HasTint || !prop.LastTint.Equals(tint))
                {
                    properties.SetColor("_Color", tint);
                    prop.Renderer.SetPropertyBlock(properties);
                    prop.LastTint = tint;
                    prop.HasTint = true;
                }
            }
        }

        internal void PreviewBase(int index,Vector3 position,Vector3 scale,Vector3 rotation,double seconds)
        {
            if(index<0||index>=props.Count)return;
            var prop=props[index];
            prop.Pose.Apply(prop.Transform,position+Sample(prop.Motion[0],seconds*1000,Vector3.zero),
                NativeScale(scale,Sample(prop.Motion[1],seconds*1000,Vector3.one)),
                NativeRotation(rotation)*NativeRotation(Sample(prop.Motion[2],seconds*1000,Vector3.zero)));
            // Children render beneath independent native parent anchors, not this Transform.
            foreach(var child in props)
            {
                if(child.Parent!=prop||!child.Renderer)continue;
                child.ParentPose.Apply(child.Transform.parent,position+Sample(prop.Motion[0],seconds*1000,Vector3.zero),
                    NativeScale(scale,Sample(prop.Motion[1],seconds*1000,Vector3.one)),
                    NativeRotation(rotation)*NativeRotation(Sample(prop.Motion[2],seconds*1000,Vector3.zero)));
            }
        }
        internal Vector3 MotionValue(int index,int channel,double seconds)
            =>Sample(props[index].Motion[channel],seconds*1000,channel==1?Vector3.one:Vector3.zero);
        internal Color ColorValue(int index,double seconds)
            =>SampleColor(props[index].Colors,seconds*1000,props[index].InitialColor);
        internal bool VisibilityValue(int index,double seconds)
        {
            double time=seconds*1000;var frames=props[index].Visibility;
            int key=Locate(frames,ref time,out _);
            return key<0||frames[key].Value;
        }

        public void Dispose()
        {
            DestroyResource(root);
            foreach (Mesh mesh in meshes.Values) DestroyResource(mesh);
            foreach (Material surface in texturedMaterials.Values) DestroyResource(surface);
            foreach (Texture2D texture in textures.Values) DestroyResource(texture);
            DestroyResource(material);
            DestroyResource(transparentMaterial);
            DestroyResource(additiveMaterial);
        }

        static void DestroyResource(UnityEngine.Object resource)
        {
            if (!resource) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(resource);
            else UnityEngine.Object.DestroyImmediate(resource);
        }
    }
}
